using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace Hospital.Billing
{
    /// <summary>
    /// A set of billing rules. The patches decide WHEN a patient is charged; the active ruleset decides HOW MUCH.
    ///
    /// The virtual bodies below are the rules of "Hospital (Fork) 3.0.x" and are what <see cref="OriginalRuleset"/> uses.
    ///
    /// Extension rules (saves and settings depend on them):
    /// - Never edit the body of an existing base method after release. A new ruleset overrides what it changes.
    /// - A new hook gets a neutral default (0 / no-op / pass-through), so older rulesets inherit it unchanged.
    /// - All hooks take a <see cref="BillingContext"/>; new inputs are new context fields, not new parameters.
    /// - A ruleset is never removed and its <see cref="Id"/> never changes.
    /// </summary>
    public abstract class BillingRuleset
    {
        /// <summary>Saved in the mod settings. Never changes.</summary>
        public abstract string Id { get; }

        /// <summary>Translation key of the name shown in the settings ("Original", later "Billing vX.X").</summary>
        public abstract string LabelKey { get; }

        public string Label => LabelKey.Translate();

        /// <summary>Experimental rulesets are listed and usable in dev mode only; without dev mode the saved choice falls back to Original.</summary>
        public virtual bool Experimental => false;

        /// <summary>Price of one tend with medicine (context: Pawn, Item = the medicine).</summary>
        public virtual float PriceTend(BillingContext c)
        {
            Thing medicine = c.Item;
            return Mathf.Clamp(medicine.MarketValue * 1.2f, 0, 70);
        }

        /// <summary>Price of one fed meal (context: Pawn, Item = the food).</summary>
        public virtual float PriceFeed(BillingContext c)
        {
            Thing food = c.Item;
            return Mathf.Clamp(food.MarketValue * 1.1f, 0, 70);
        }

        /// <summary>Price of a completed medical bill (context: Pawn, Recipe).</summary>
        public virtual float PriceSurgery(BillingContext c)
        {
            Pawn pawn = c.Pawn;
            RecipeDef recipe = c.Recipe;

            float timeCost = 0;
            if (recipe.skillRequirements != null)
            {
                var medSkill = recipe.skillRequirements
                    .Find(requirement => requirement.skill == SkillDefOf.Medicine);
                timeCost = (recipe.workAmount / 100f) * (medSkill?.minLevel ?? 0f);
            }

            float materialCost = 0;
            if (recipe.ingredients != null)
            {
                foreach (IngredientCount ingredientCount in recipe.ingredients)
                {
                    materialCost += IngredientCost(ingredientCount, pawn);
                }
            }

            float surgeryBill = Mathf.Clamp(timeCost, 0, 100) + Mathf.Clamp(materialCost, 0, 3000);

            // A completed surgery is never free. A recipe that asks for no medicine skill and
            // no priced ingredient - which happens with modded surgeries - used to bill 0, and
            // a patient who owes nothing walks out having cost us the operation for free.
            if (surgeryBill <= 0f) surgeryBill = Mathf.Clamp(recipe.workAmount / 100f, 10f, 100f);

            return surgeryBill;
        }

        /// <summary>
        /// Price one ingredient line of a recipe.
        ///
        /// Only fixed ingredients (a filter naming exactly one thingDef, e.g. a bionic arm) used
        /// to be counted, so any recipe whose ingredients are a choice - "any advanced component",
        /// modded material options - contributed nothing at all. Those are priced from the
        /// cheapest thing the recipe would accept, which is what a patient could reasonably be
        /// charged for. Counts are honoured too; previously a recipe eating 4 of something was
        /// billed as if it ate 1.
        /// </summary>
        protected float IngredientCost(IngredientCount ingredientCount, Pawn pawn)
        {
            if (ingredientCount?.filter == null) return 0f;

            float count = Mathf.Max(ingredientCount.GetBaseCount(), 1f);

            if (ingredientCount.IsFixedIngredient)
            {
                return ingredientCount.FixedIngredient.BaseMarketValue * count;
            }

            // Medicine is charged at the patient's medical care level rather than market value,
            // so the player is paid for the quality of care they chose to give.
            if (ingredientCount.filter.categories != null && ingredientCount.filter.categories.Contains("Medicine"))
            {
                int medCare = pawn.playerSettings != null ? (int)pawn.playerSettings.medCare : 0;
                return count * (medCare * 15.0f);
            }

            float cheapest = 0f;
            foreach (ThingDef allowed in ingredientCount.filter.AllowedThingDefs)
            {
                if (cheapest <= 0f || allowed.BaseMarketValue < cheapest) cheapest = allowed.BaseMarketValue;
            }
            return cheapest * count;
        }

        /// <summary>Price of one dose given by IV Drug Infuser (context: ItemDef).</summary>
        public virtual float PriceInfusion(BillingContext c)
        {
            ThingDef def = c.ItemDef;
            return def.IsMedicine
                ? Mathf.Clamp(def.BaseMarketValue * 1.2f, 0, 70)
                : Mathf.Max(def.BaseMarketValue, 10f);
        }

        /// <summary>The bill a new patient starts with (context: Pawn, PatientData; no hospital yet).</summary>
        public virtual float BaseFee(BillingContext c)
        {
            return 10;
        }

        /// <summary>Highest total a bill can reach.</summary>
        public virtual float BillCap(BillingContext c)
        {
            return HospitalMod.Settings.EffectiveMaxPatientBill;
        }

        /// <summary>What happens to the bill when a surgery failed (context: PatientData).</summary>
        public virtual void OnSurgeryFailed(BillingContext c)
        {
            c.PatientData.Bill = 0f;
        }

        /// <summary>Silver the patient is expected to pay (shown in the patient table); not clamped.</summary>
        public virtual float Payout(BillingContext c)
        {
            return c.PatientData.Bill * HospitalMod.Settings.SilverMultiplier;
        }

        /// <summary>Silver really paid when the patient leaves: the expected payout limited to this range.</summary>
        public virtual float FinalPayout(BillingContext c, float payout)
        {
            return Mathf.Clamp(payout, 0, HospitalMod.Settings.EffectiveMaxPatientBill);
        }

        /// <summary>Goodwill the patient's faction gains when the patient leaves (context: Pawn, PatientData).</summary>
        public virtual int Goodwill(BillingContext c)
        {
            Pawn pawn = c.Pawn;
            PatientData patientData = c.PatientData;
            if (pawn.needs?.mood == null) return 0;
            float score = Utilities.PatientUtility.Score(pawn, patientData);
            int baseGoodwill;
            if (score > 0.9f) baseGoodwill = 5;
            else if (score > 0.8f) baseGoodwill = 4;
            else if (score > 0.7f) baseGoodwill = 3;
            else if (score > 0.6f) baseGoodwill = 2;
            else if (pawn.needs.mood.curLevelInt > pawn.mindState.mentalBreaker.BreakThresholdMinor) baseGoodwill = 1; // ok stay
            else if (pawn.needs.mood.curLevelInt < pawn.mindState.mentalBreaker.BreakThresholdMajor) return -1; // very unhappy stay
            else return 0;
            // scale positive goodwill by the configurable difficulty multiplier
            return Mathf.RoundToInt(baseGoodwill * HospitalMod.Settings.GoodwillGainMultiplier);
        }
    }
}

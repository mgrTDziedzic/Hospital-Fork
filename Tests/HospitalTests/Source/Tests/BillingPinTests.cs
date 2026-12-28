using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hospital;
using Hospital.Patches;
using Hospital.Utilities;
using RimWorld;
using UnityEngine;
using Verse;

namespace HospitalTests
{
    // Pin tests for the billing numbers of "Hospital (Fork) 3.0.x" (the "Original" billing ruleset).
    // They were written BEFORE the billing rulesets refactor and must keep passing unchanged afterwards.
    // Expected values are literals or independent formulas, never read back from the code under test.
    public static class BillingPinTests
    {
        private const float Tol = 0.01f;

        internal static void AssertBill(float expected, float actual, string what)
        {
            Assert.True(Math.Abs(expected - actual) < Tol, what + ": expected " + expected + " but was " + actual);
        }

        // Medicine is priced by medical care level (HerbalOrWorse = 2, NormalOrWorse = 3, Best = 4), so the patient needs playerSettings.
        private static void SetMedCare(TestContext ctx, Pawn patient, MedicalCareCategory care)
        {
            var old = patient.playerSettings;
            if (patient.playerSettings == null) patient.playerSettings = new Pawn_PlayerSettings(patient);
            var oldCare = patient.playerSettings.medCare;
            patient.playerSettings.medCare = care;
            ctx.OnCleanup(() => { if (old == null) patient.playerSettings = null; else patient.playerSettings.medCare = oldCare; });
        }

        private static RecipeDef Recipe(float workAmount, int medicineSkill, params IngredientCount[] ingredients)
        {
            var recipe = new RecipeDef { defName = "HospitalPinRecipe", label = "pin recipe", workAmount = workAmount };
            if (medicineSkill > 0) recipe.skillRequirements = new List<SkillRequirement> { new SkillRequirement { skill = SkillDefOf.Medicine, minLevel = medicineSkill } };
            if (ingredients.Length > 0) recipe.ingredients = ingredients.ToList();
            return recipe;
        }

        private static IngredientCount Fixed(ThingDef def, float count)
        {
            var ing = new IngredientCount();
            ing.filter.SetAllow(def, true);
            ing.SetBaseCount(count);
            return ing;
        }

        private static IngredientCount Choice(float count, params ThingDef[] defs)
        {
            var ing = new IngredientCount();
            foreach (var d in defs) ing.filter.SetAllow(d, true);
            ing.SetBaseCount(count);
            return ing;
        }

        private static IngredientCount MedicineCategory(float count)
        {
            var ing = Choice(count, ThingDefOf.MedicineHerbal, ThingDefOf.MedicineIndustrial);
            var field = typeof(ThingFilter).GetField("categories", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field, "ThingFilter.categories not found");
            field.SetValue(ing.filter, new List<string> { "Medicine" });
            return ing;
        }

        // Bills the recipe through the surgery entry point on a fresh patient and returns the resulting bill.
        private static float SurgeryBill(TestContext ctx, RecipeDef recipe, MedicalCareCategory care = MedicalCareCategory.Best)
        {
            var patient = VanillaCompatTests.Visitor(ctx, false);
            SetMedCare(ctx, patient, care);
            var data = VanillaCompatTests.Register(ctx, patient);
            Billing_Surgery_Patch.BillingHelper.BillForSurgery(patient, recipe);
            return data.Bill;
        }

        // Given: a registered patient with a tendable wound and a colonist doctor.
        // When:  the tend patch runs with herbal, industrial and ultratech medicine, then with ultratech temporarily worth 100.
        // Then:  each tend adds clamp(medicine market value * 1.2, 0, 70); a medicine whose value is raised for the test (ultratech set to 100, restored afterwards) is capped at 70.
        [HospitalTest("Bill1: tending bills clamp(medicine market value * 1.2, 0, 70)")]
        public static void TendBillPinned(TestContext ctx)
        {
            var doctor = VanillaCompatTests.Colonist(ctx);
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient);
            patient.TakeDamage(new DamageInfo(DamageDefOf.Cut, 8f, 999f, -1f, null, patient.RaceProps.body.corePart));
            Assert.True(patient.health.HasHediffsNeedingTend(), "precondition: wound needs tending");

            foreach (var def in new[] { ThingDefOf.MedicineHerbal, ThingDefOf.MedicineIndustrial, ThingDefOf.MedicineUltratech })
            {
                var medicine = (Medicine)ctx.Track(ThingMaker.MakeThing(def));
                float before = data.Bill;
                Billing_Tend_Patch.BillPatientsForMedicine.Prefix(doctor, patient, medicine);
                AssertBill(Mathf.Clamp(medicine.MarketValue * 1.2f, 0f, 70f), data.Bill - before, "tend " + def.defName);
            }
            // Vanilla ultratech is worth 50 (60 after the factor), below the cap, so the cap is tested with a temporarily raised base value.
            var ultraDef = ThingDefOf.MedicineUltratech;
            float originalValue = ultraDef.GetStatValueAbstract(StatDefOf.MarketValue);
            try
            {
                ultraDef.SetStatBaseValue(StatDefOf.MarketValue, 100f);
                StatDefOf.MarketValue.Worker.TryClearCache();
                var rich = (Medicine)ctx.Track(ThingMaker.MakeThing(ultraDef));
                Assert.True(rich.MarketValue * 1.2f > 70f, "precondition: raised value * 1.2 exceeds the cap");
                float b = data.Bill;
                Billing_Tend_Patch.BillPatientsForMedicine.Prefix(doctor, patient, rich);
                AssertBill(70f, data.Bill - b, "a medicine worth more than the cap is capped at 70");
            }
            finally
            {
                ultraDef.SetStatBaseValue(StatDefOf.MarketValue, originalValue);
                StatDefOf.MarketValue.Worker.TryClearCache();
            }
        }

        // Given: a patient and a recipe with only Medicine skill 5 and work amount 1000.
        // When:  the surgery is billed.
        // Then:  the bill is 1000 / 100 * 5 = 50 (time cost only).
        [HospitalTest("Bill2: surgery time cost is workAmount / 100 * medicine skill")]
        public static void SurgeryTimeCost(TestContext ctx)
        {
            AssertBill(50f, SurgeryBill(ctx, Recipe(1000f, 5)), "time cost");
        }

        // Given: recipes with time costs above 100 and with fixed ingredients (silver x20, gold x400).
        // When:  they are billed.
        // Then:  time cost is clamped at 100; a fixed ingredient costs base market value * count (silver 1 * 20 = 20);
        //        the material total is clamped at 3000 (gold 10 * 400 = 4000 -> 3000).
        [HospitalTest("Bill3: fixed ingredient priced by base market value x count; time cost 100 and materials 3000 clamps")]
        public static void SurgeryFixedIngredient(TestContext ctx)
        {
            Assert.Equal(1f, ThingDefOf.Silver.BaseMarketValue, "precondition: silver value");
            var gold = ThingDefOf.Gold;
            Assert.Equal(10f, gold.BaseMarketValue, "precondition: gold value");
            AssertBill(20f + 50f, SurgeryBill(ctx, Recipe(1000f, 5, Fixed(ThingDefOf.Silver, 20f))), "silver x20 + time 50");
            AssertBill(100f + 20f, SurgeryBill(ctx, Recipe(4000f, 5, Fixed(ThingDefOf.Silver, 20f))), "time cost clamp 100");
            AssertBill(3000f + 50f, SurgeryBill(ctx, Recipe(1000f, 5, Fixed(gold, 400f))), "material clamp 3000");
        }

        // Given: a recipe whose ingredient is a choice between silver (1) and gold (10), count 5.
        // When:  it is billed.
        // Then:  the cheapest allowed thing is used: 1 * 5 = 5 (plus time cost 50).
        [HospitalTest("Bill4: choice ingredient is priced from the cheapest allowed thing")]
        public static void SurgeryChoiceIngredient(TestContext ctx)
        {
            AssertBill(5f + 50f, SurgeryBill(ctx, Recipe(1000f, 5, Choice(5f, ThingDefOf.Gold, ThingDefOf.Silver))), "cheapest of silver/gold x5");
        }

        // Given: a recipe asking for 2 medicine of any kind (category Medicine) and each medical care level.
        // When:  it is billed.
        // Then:  medicine is charged at count * medCare * 15: herbal 2 -> 60, normal 3 -> 90, best 4 -> 120 (plus time 50).
        [HospitalTest("Bill5: medicine ingredient is priced count * medical care level * 15")]
        public static void SurgeryMedicineIngredient(TestContext ctx)
        {
            AssertBill(60f + 50f, SurgeryBill(ctx, Recipe(1000f, 5, MedicineCategory(2f)), MedicalCareCategory.HerbalOrWorse), "herbal");
            AssertBill(90f + 50f, SurgeryBill(ctx, Recipe(1000f, 5, MedicineCategory(2f)), MedicalCareCategory.NormalOrWorse), "normal");
            AssertBill(120f + 50f, SurgeryBill(ctx, Recipe(1000f, 5, MedicineCategory(2f)), MedicalCareCategory.Best), "best");
        }

        // Given: modded-style recipes with no skill requirement and no ingredients.
        // When:  they are billed.
        // Then:  a completed surgery is never free: clamp(workAmount / 100, 10, 100) (500 -> 10 min, 3000 -> 30, 20000 -> 100).
        [HospitalTest("Bill6: a recipe without cost is billed clamp(workAmount / 100, 10, 100)")]
        public static void SurgeryMinimum(TestContext ctx)
        {
            AssertBill(10f, SurgeryBill(ctx, Recipe(500f, 0)), "minimum");
            AssertBill(30f, SurgeryBill(ctx, Recipe(3000f, 0)), "workAmount 3000");
            AssertBill(100f, SurgeryBill(ctx, Recipe(20000f, 0)), "maximum");
        }

        // Given: MaxPatientBill 4000 and a patient with bill 3990.
        // When:  100 is added through AddToBill and through AddSurgeryBill; then a negative amount is added.
        // Then:  the bill is capped at 4000 and never drops below 0.
        [HospitalTest("Bill7: the bill is clamped to 0..4000 by both add paths")]
        public static void BillCap(TestContext ctx)
        {
            PinMaxBill(ctx, 4000);
            var hospital = VanillaCompatTests.HospitalOf(ctx);
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient, 3990f);
            patient.AddToBill(hospital, 100f);
            AssertBill(4000f, data.Bill, "AddToBill cap");
            data.Bill = 3990f;
            hospital.AddSurgeryBill(patient, 100f);
            AssertBill(4000f, data.Bill, "AddSurgeryBill cap");
            patient.AddToBill(hospital, -5000f);
            AssertBill(0f, data.Bill, "floor");
        }

        // Given: a registered patient with bill 50 and a failed surgery.
        // When:  HospitalMapComponent.SurgeryFailed runs.
        // Then:  the bill is 0 and SurgeryFailedTick is the current tick.
        [HospitalTest("Bill8: a failed surgery resets the bill to 0")]
        public static void FailedSurgeryResets(TestContext ctx)
        {
            VanillaCompatTests.ProtectGoodwill(ctx);
            int oldPenalty = HospitalMod.Settings.SurgeryFailGoodwillPenalty;
            HospitalMod.Settings.SurgeryFailGoodwillPenalty = 0;
            ctx.OnCleanup(() => HospitalMod.Settings.SurgeryFailGoodwillPenalty = oldPenalty);
            var hospital = VanillaCompatTests.HospitalOf(ctx);
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient, 50f);
            hospital.SurgeryFailed(patient);
            AssertBill(0f, data.Bill, "bill after failed surgery");
            Assert.Equal(Find.TickManager.TicksGame, data.SurgeryFailedTick, "SurgeryFailedTick");
        }

        // Given: MaxPatientBill 10000 and a patient with bill 9990.
        // When:  100 is added through AddToBill and through AddSurgeryBill.
        // Then:  the bill is capped at 10000 (the MaxPatientBill setting), not at 4000.
        [HospitalTest("Bill7b: the bill cap follows the MaxPatientBill setting")]
        public static void BillCapSetting(TestContext ctx)
        {
            PinMaxBill(ctx, 10000);
            var hospital = VanillaCompatTests.HospitalOf(ctx);
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient, 9990f);
            patient.AddToBill(hospital, 100f);
            AssertBill(10000f, data.Bill, "AddToBill cap");
            data.Bill = 9990f;
            hospital.AddSurgeryBill(patient, 100f);
            AssertBill(10000f, data.Bill, "AddSurgeryBill cap");
            data.Bill = 5000f;
            patient.AddToBill(hospital, 100f);
            AssertBill(5100f, data.Bill, "no cap below the limit");
        }

        // Given: MaxPatientBill Unlimited, SilverMultiplier 1 and a registered patient with bill 9990.
        // When:  100 is added through AddToBill and through AddSurgeryBill, then the patient leaves (PatientLeaves).
        // Then:  the bill is 10190 and 10190 silver is placed.
        [HospitalTest("Bill7c: an Unlimited maximum bill limits neither the bill nor the payout")]
        public static void BillUnlimited(TestContext ctx)
        {
            VanillaCompatTests.ProtectGoodwill(ctx);
            PinMaxBill(ctx, Settings.UnlimitedPatientBill);
            var settings = HospitalMod.Settings;
            float oldMultiplier = settings.SilverMultiplier;
            settings.SilverMultiplier = 1f;
            ctx.OnCleanup(() => settings.SilverMultiplier = oldMultiplier);
            var hospital = VanillaCompatTests.HospitalOf(ctx);
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient, 9990f);
            patient.AddToBill(hospital, 100f);
            AssertBill(10090f, data.Bill, "AddToBill above 10000");
            hospital.AddSurgeryBill(patient, 100f);
            AssertBill(10190f, data.Bill, "AddSurgeryBill above 10000");

            var before = new HashSet<Thing>(ctx.Map.listerThings.ThingsOfDef(ThingDefOf.Silver));
            float silverBefore = SilverOnMap(ctx.Map);
            hospital.PatientLeaves(patient);
            foreach (var t in ctx.Map.listerThings.ThingsOfDef(ThingDefOf.Silver).ToList())
            {
                var thing = t;
                if (!before.Contains(thing)) ctx.OnCleanup(() => { if (!thing.Destroyed) thing.Destroy(); });
            }
            AssertBill(10190f, SilverOnMap(ctx.Map) - silverBefore, "payout above 10000");
        }

        private static void PinMaxBill(TestContext ctx, int value)
        {
            var settings = HospitalMod.Settings;
            int old = settings.MaxPatientBill;
            settings.MaxPatientBill = value;
            ctx.OnCleanup(() => settings.MaxPatientBill = old);
        }

        // Given: a patient with bill 100 and SilverMultiplier 0.5, 1 and 2.
        // When:  the expected payout is calculated.
        // Then:  it is 50, 100 and 200.
        [HospitalTest("Bill9: payout is bill * SilverMultiplier")]
        public static void PayoutMultiplier(TestContext ctx)
        {
            var settings = HospitalMod.Settings;
            float old = settings.SilverMultiplier;
            ctx.OnCleanup(() => settings.SilverMultiplier = old);
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient, 100f);
            settings.SilverMultiplier = 0.5f;
            AssertBill(50f, PatientUtility.CalculateSilverToReceive(patient, data), "x0.5");
            settings.SilverMultiplier = 1f;
            AssertBill(100f, PatientUtility.CalculateSilverToReceive(patient, data), "x1");
            settings.SilverMultiplier = 2f;
            AssertBill(200f, PatientUtility.CalculateSilverToReceive(patient, data), "x2");
        }

        private static float SilverOnMap(Map map)
        {
            return map.listerThings.ThingsOfDef(ThingDefOf.Silver).Sum(t => (float)t.stackCount);
        }

        // Given: MaxPatientBill 4000, a registered patient with bill 100 (multiplier 0.5, 1, 2) and one with bill 3000 (multiplier 2).
        // When:  the patient leaves (PatientLeaves).
        // Then:  the silver placed is 50, 100, 200, and 4000 for the large bill (payout clamped at 4000).
        [HospitalTest("Bill10: PatientLeaves places bill * multiplier silver, clamped at 4000")]
        public static void PatientLeavesPayout(TestContext ctx)
        {
            VanillaCompatTests.ProtectGoodwill(ctx);
            PinMaxBill(ctx, 4000);
            var settings = HospitalMod.Settings;
            float old = settings.SilverMultiplier;
            ctx.OnCleanup(() => settings.SilverMultiplier = old);
            var hospital = VanillaCompatTests.HospitalOf(ctx);

            float Leave(float bill, float mult)
            {
                settings.SilverMultiplier = mult;
                var patient = VanillaCompatTests.Visitor(ctx, false);
                VanillaCompatTests.Register(ctx, patient, bill);
                var before = new HashSet<Thing>(ctx.Map.listerThings.ThingsOfDef(ThingDefOf.Silver));
                float silverBefore = SilverOnMap(ctx.Map);
                hospital.PatientLeaves(patient);
                foreach (var t in ctx.Map.listerThings.ThingsOfDef(ThingDefOf.Silver).ToList())
                {
                    var thing = t;
                    if (!before.Contains(thing)) ctx.OnCleanup(() => { if (!thing.Destroyed) thing.Destroy(); });
                }
                return SilverOnMap(ctx.Map) - silverBefore;
            }

            AssertBill(50f, Leave(100f, 0.5f), "x0.5");
            AssertBill(100f, Leave(100f, 1f), "x1");
            AssertBill(200f, Leave(100f, 2f), "x2");
            AssertBill(4000f, Leave(3000f, 2f), "clamp 4000");
        }

        // Given: a patient whose mood rose by 1.0, 0.2429, 0.2143 and 0.1857 since arrival (score 3.5, 0.85, 0.75, 0.65).
        // When:  goodwill is calculated with GoodwillGainMultiplier 1 and 2.
        // Then:  base goodwill is 5, 4, 3 and 2 (x multiplier, rounded).
        [HospitalTest("Bill11: goodwill by patient rating band, scaled by GoodwillGainMultiplier")]
        public static void GoodwillBands(TestContext ctx)
        {
            var settings = HospitalMod.Settings;
            float old = settings.GoodwillGainMultiplier;
            ctx.OnCleanup(() => settings.GoodwillGainMultiplier = old);
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient);
            Assert.NotNull(patient.needs?.mood, "precondition: patient has a mood need");
            float mood = patient.needs.mood.CurInstantLevel;

            var bands = new[] { (delta: 1.0f, goodwill: 5), (delta: 0.2429f, goodwill: 4), (delta: 0.2143f, goodwill: 3), (delta: 0.1857f, goodwill: 2) };
            foreach (var mult in new[] { 1f, 2f })
            {
                settings.GoodwillGainMultiplier = mult;
                foreach (var band in bands)
                {
                    data.InitialMood = mood - band.delta;
                    Assert.Equal(Mathf.RoundToInt(band.goodwill * mult), PatientUtility.CalculateGoodwillToGain(patient, data), "goodwill band " + band.goodwill + " x" + mult);
                }
            }
        }

        // Given: new patients of each wound kind and a disease patient.
        // When:  the arrival injury code sets up the patient data.
        // Then:  the starting bill (base fee) is 10.
        [HospitalTest("Bill12: the base fee of a new wound or disease patient is 10")]
        public static void BaseFee(TestContext ctx)
        {
            var hospital = VanillaCompatTests.HospitalOf(ctx);
            var actions = new List<(string, Action<Pawn, PatientData>)>
            {
                ("wounds", WoundsUtility.AddRandomWounds),
                ("gunshot", WoundsUtility.AddGunshotWounds),
                ("bruises", WoundsUtility.AddBruisesWounds),
                ("burn", WoundsUtility.AddBurnWounds),
            };
            foreach (var (name, action) in actions)
            {
                var pawn = VanillaCompatTests.Visitor(ctx, false);
                var data = new PatientData(Find.TickManager.TicksGame, 0f, 0.5f, PatientType.Wounds);
                action(pawn, data);
                AssertBill(10f, data.Bill, "base fee " + name);
            }
            var sick = VanillaCompatTests.Visitor(ctx, false);
            var diseaseData = new PatientData(Find.TickManager.TicksGame, 0f, 0.5f, PatientType.Disease);
            bool fellBack = DiseaseUtility.AddRandomDisease(sick, diseaseData, hospital);
            if (!fellBack) AssertBill(10f, diseaseData.Bill, "base fee disease");
        }

        // Given: the IV Drug Infuser price helper.
        // When:  the price of a medicine and of a non-medicine drug is asked.
        // Then:  medicine = clamp(base value * 1.2, 0, 70), other = max(base value, 10).
        [HospitalTest("Bill13: IV Drug Infuser price rule (medicine: tend rule, other: administer rule)", RequiresMod = global::Hospital.Compat.SupportedMods.IVDrugInfuser)]
        public static void InfuserPrice(TestContext ctx)
        {
            var med = ThingDefOf.MedicineHerbal;
            AssertBill(Mathf.Clamp(med.BaseMarketValue * 1.2f, 0f, 70f), global::Hospital.Compat.IVDrugInfuserCompat.PriceOf(med), "medicine");
            var drug = DefDatabase<ThingDef>.GetNamed("Beer");
            AssertBill(Mathf.Max(drug.BaseMarketValue, 10f), global::Hospital.Compat.IVDrugInfuserCompat.PriceOf(drug), "drug");
        }
    }
}

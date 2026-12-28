using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace Hospital.Utilities;

// "Default surgeries": recipes the player picked in Hospital Policies. Every arriving patient gets a bill for each
// of them when the surgery applies (right condition, a colonist who can do it, ingredients in stock).
// Nothing is prepared on the patient. The bills sit behind the "Administer drug" bills and before the main surgery.
public static class DefaultSurgeryUtility
{
        // Default surgeries are added only while the patient has fewer than this many bills. Vanilla's bill stack holds
        // 15 (BillStack.MaxCount); the rest stays free for "Administer drug" bills (DrugUtility.ScheduleFor also stops at
        // MaxCount and re-queues drugs as slots free up). The count includes the main surgery and bills already there.
        public const int MaxTotalBillsForDefaults = 10;

        // Treatments the player can choose from: surgeries that remove a bad hediff, plus the treatments other
        // mods register (Reconstructive Surgery scar recipes) and Plasteel Surgery's supported elective recipes
        // (Increase Beauty, Boost Immunity, Laryngoplasty). Never vanilla installs, recipes that add hediffs or
        // aggression cures.
        public static IEnumerable<RecipeDef> CandidateDefaultSurgeries()
        {
                var result = ThingDefOf.Human.AllRecipes.Where(IsTreatmentCandidate).ToList();
                foreach (var recipe in Compat.ReconstructiveSurgeryCompat.TreatmentRecipes)
                        if (!result.Contains(recipe)) result.Add(recipe);
                foreach (var recipe in Compat.PlasteelCompat.ElectiveRecipes)
                        if (!result.Contains(recipe)) result.Add(recipe);
                return result;
        }

        public static bool IsTreatmentCandidate(RecipeDef recipe)
        {
                return recipe.IsSurgery
                       && !recipe.isViolation
                       && recipe.removesHediff != null
                       && recipe.removesHediff.isBad
                       && !SurgeryUtility.IsAggressionSurgery(recipe)
                       && SurgeryUtility.IsAssignableByName(recipe);
        }

        // Arrival hook: an exception in an unknown modded worker must not break the arrival.
        public static void TryAddDefaultSurgeries(Pawn pawn, PatientData data, HospitalMapComponent hospital)
        {
                try
                {
                        AddDefaultSurgeries(pawn, data, hospital);
                }
                catch (Exception e)
                {
                        Log.Message("[Hospital] default surgeries skipped for " + pawn?.LabelShort + " (" + e.GetType().Name + ": " + e.Message + ")");
                }
        }

        // Why a default surgery gets no bill (first failing check wins). The checks run in this order in
        // AddDefaultSurgeries, which uses the same methods, so the diagnostic cannot drift from the real decision.
        public enum Rejection { None, NotCandidate, Research, Skill, Ingredients, Incompletable, NoPart, Duplicate, Stock, Full }

        // Checks that need only the pawn and the colony (no bills).
        private static Rejection RecipeRejection(Pawn pawn, RecipeDef recipe, List<RecipeDef> candidates)
        {
                if (recipe == null || !candidates.Contains(recipe)) return Rejection.NotCandidate;
                return FeasibilityRejection(pawn, recipe);
        }

        // Research, a colonist with the skill, ingredients and the worker's CompletableEver (no candidate list, no bills).
        // Also used for Auto Surgery Policy orders on patients.
        public static Rejection FeasibilityRejection(Pawn pawn, RecipeDef recipe)
        {
                if (!recipe.AvailableNow) return Rejection.Research;
                var map = SurgeryUtility.MapStageRejection(pawn.Map, recipe);
                if (map == SurgeryUtility.SurgeryFilter.Skill) return Rejection.Skill;
                if (map != SurgeryUtility.SurgeryFilter.None) return Rejection.Ingredients;
                if (recipe.Worker is Recipe_Surgery surgery && !surgery.CompletableEver(pawn)) return Rejection.Incompletable;
                return Rejection.None;
        }

        // Parts (null = whole body) the worker offers on the pawn as it is.
        private static List<BodyPartRecord> PartsFor(Pawn pawn, RecipeDef recipe)
        {
                var parts = new List<BodyPartRecord>();
                if (recipe.targetsBodyPart)
                {
                        foreach (var part in recipe.Worker.GetPartsToApplyOn(pawn, recipe).Distinct())
                                if (recipe.Worker.AvailableOnNow(pawn, part)) parts.Add(part);
                }
                else if (recipe.Worker.AvailableOnNow(pawn)) parts.Add(null);
                return parts;
        }

        // Diagnostic: the first check that stops this recipe from getting a bill on the pawn now (None = a bill would be added).
        public static Rejection RejectionReason(Pawn pawn, HospitalMapComponent hospital, RecipeDef recipe)
        {
                var reason = RecipeRejection(pawn, recipe, CandidateDefaultSurgeries().ToList());
                if (reason != Rejection.None) return reason;
                var parts = PartsFor(pawn, recipe);
                if (parts.Count == 0) return Rejection.NoPart;
                if (pawn.health.surgeryBills.Count >= MaxTotalBillsForDefaults) return Rejection.Full;
                var open = parts.Where(p => !HasBill(pawn, recipe, p)).ToList();
                if (open.Count == 0) return Rejection.Duplicate;
                return HasEnoughStock(pawn, hospital, recipe) ? Rejection.None : Rejection.Stock;
        }

        // Adds the default surgeries that apply to the pawn. Returns the number of bills added.
        public static int AddDefaultSurgeries(Pawn pawn, PatientData data, HospitalMapComponent hospital)
        {
                if (pawn?.Map == null || hospital == null || hospital.DefaultSurgeries.Count == 0) return 0;
                var candidates = CandidateDefaultSurgeries().ToList();
                var stack = pawn.health.surgeryBills;
                int added = 0;
                foreach (var recipe in hospital.DefaultSurgeries.ToList())
                {
                        if (RecipeRejection(pawn, recipe, candidates) != Rejection.None) continue;
                        foreach (var part in PartsFor(pawn, recipe))
                        {
                                if (stack.Count >= MaxTotalBillsForDefaults) break;
                                if (HasBill(pawn, recipe, part)) continue;
                                if (!HasEnoughStock(pawn, hospital, recipe)) break;
                                var bill = SurgeryUtility.CreatePatientBill(pawn, recipe, part);
                                SurgeryUtility.MoveAfterAdministerBills(pawn, bill, added);
                                added++;
                                if (Prefs.DevMode) Log.Message("[Hospital] default surgery " + recipe.defName + " on " + (part?.Label ?? "whole body") + " for " + pawn.LabelShort);
                        }
                }
                return added;
        }

        // Ingredient quantity check (vanilla PotentiallyMissingIngredients only checks that something exists).
        // The stock must cover this bill plus the bills already queued on this patient and on the other active patients.
        private static bool HasEnoughStock(Pawn pawn, HospitalMapComponent hospital, RecipeDef recipe)
        {
                return HasEnoughStock(StockThings(pawn.Map), recipe, QueuedRecipes(pawn, hospital));
        }

        // The recipes of the bills queued on this patient and on the other active patients.
        public static List<RecipeDef> QueuedRecipes(Pawn pawn, HospitalMapComponent hospital)
        {
                var queued = new List<RecipeDef>();
                foreach (var bill in pawn.health.surgeryBills.Bills) if (bill.recipe != null) queued.Add(bill.recipe);
                foreach (var other in hospital.ActivePatientsList())
                {
                        if (other == pawn || other?.health?.surgeryBills == null) continue;
                        foreach (var bill in other.health.surgeryBills.Bills) if (bill.recipe != null) queued.Add(bill.recipe);
                }
                return queued;
        }

        // Spawned, haulable, not forbidden things of the map (the pool the colonists draw ingredients from).
        public static List<Thing> StockThings(Map map)
        {
                var result = new List<Thing>();
                var all = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver);
                for (int i = 0; i < all.Count; i++)
                {
                        var thing = all[i];
                        if (thing.Spawned && !thing.IsForbidden(Faction.OfPlayer)) result.Add(thing);
                }
                return result;
        }

        // Units of the stock that fit the ingredient (its filter and the recipe's fixed filter, so e.g. herbal medicine
        // is excluded where the recipe disallows it; a fixed ingredient ignores the recipe filter like vanilla).
        public static int CountStock(IEnumerable<Thing> stock, IngredientCount ingredient, RecipeDef recipe)
        {
                int total = 0;
                foreach (var thing in stock)
                        if (Fits(thing, ingredient, recipe)) total += thing.stackCount;
                return total;
        }

        private static bool Fits(Thing thing, IngredientCount ingredient, RecipeDef recipe)
        {
                return ingredient.filter.Allows(thing) && (ingredient.IsFixedIngredient || recipe.fixedIngredientFilter.Allows(thing));
        }

        // Pure core. Approximation: per ingredient, demand = its count + the count of every ingredient of the queued
        // recipes that accepts at least one of the stock things this ingredient accepts. Overlapping but different
        // filters are therefore counted in full (can over-count: a queued bill that could use other stock) and
        // ingredients are not allocated jointly. Counts use IngredientCount.CountFor (units), rounded up.
        public static bool HasEnoughStock(IReadOnlyCollection<Thing> stock, RecipeDef recipe, IEnumerable<RecipeDef> queued)
        {
                var queuedList = queued.ToList();
                foreach (var ingredient in recipe.ingredients)
                {
                        var matching = stock.Where(t => Fits(t, ingredient, recipe)).ToList();
                        int have = matching.Sum(t => t.stackCount);
                        double need = ingredient.CountFor(recipe);
                        foreach (var other in queuedList)
                                foreach (var otherIngredient in other.ingredients)
                                        if (matching.Any(t => Fits(t, otherIngredient, other))) need += otherIngredient.CountFor(other);
                        if (have < Math.Ceiling(need - 1e-4)) return false;
                }
                return true;
        }

        private static bool HasBill(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
                return pawn.health.surgeryBills.Bills.OfType<Bill_Medical>().Any(b => b.recipe == recipe && b.Part == part);
        }
}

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
        // mods register (Reconstructive Surgery scar recipes). Never installs, recipes that add hediffs or
        // aggression cures.
        public static IEnumerable<RecipeDef> CandidateDefaultSurgeries()
        {
                var result = ThingDefOf.Human.AllRecipes.Where(IsTreatmentCandidate).ToList();
                foreach (var recipe in Compat.ReconstructiveSurgeryCompat.TreatmentRecipes)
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

        // Adds the default surgeries that apply to the pawn. Returns the number of bills added.
        public static int AddDefaultSurgeries(Pawn pawn, PatientData data, HospitalMapComponent hospital)
        {
                if (pawn?.Map == null || hospital == null || hospital.DefaultSurgeries.Count == 0) return 0;
                var candidates = CandidateDefaultSurgeries().ToList();
                var stack = pawn.health.surgeryBills;
                int added = 0;
                foreach (var recipe in hospital.DefaultSurgeries.ToList())
                {
                        if (recipe == null || !candidates.Contains(recipe)) continue;
                        if (!recipe.AvailableNow) continue;
                        if (SurgeryUtility.MapStageRejection(pawn.Map, recipe) != SurgeryUtility.SurgeryFilter.None) continue;
                        if (recipe.Worker is Recipe_Surgery surgery && !surgery.CompletableEver(pawn)) continue;

                        var parts = new List<BodyPartRecord>();
                        if (recipe.targetsBodyPart)
                        {
                                foreach (var part in recipe.Worker.GetPartsToApplyOn(pawn, recipe).Distinct())
                                        if (recipe.Worker.AvailableOnNow(pawn, part)) parts.Add(part);
                        }
                        else if (recipe.Worker.AvailableOnNow(pawn)) parts.Add(null);

                        foreach (var part in parts)
                        {
                                if (stack.Count >= MaxTotalBillsForDefaults) break;
                                if (HasBill(pawn, recipe, part)) continue;
                                var bill = SurgeryUtility.CreatePatientBill(pawn, recipe, part);
                                SurgeryUtility.MoveAfterAdministerBills(pawn, bill, added);
                                added++;
                                if (Prefs.DevMode) Log.Message("[Hospital] default surgery " + recipe.defName + " on " + (part?.Label ?? "whole body") + " for " + pawn.LabelShort);
                        }
                }
                return added;
        }

        private static bool HasBill(Pawn pawn, RecipeDef recipe, BodyPartRecord part)
        {
                return pawn.health.surgeryBills.Bills.OfType<Bill_Medical>().Any(b => b.recipe == recipe && b.Part == part);
        }
}

using System.Collections.Generic;
using System.Linq;
using Hospital.Billing;
using HarmonyLib;
using Hospital.Utilities;
using RimWorld;
using UnityEngine;
using Verse;

namespace Hospital.Patches;












public class Billing_Surgery_Patch
{
    /// <summary>
    /// Bill patients for any completed medical bill (surgery, implant install, natural
    /// transplant, administered ingestible, ...).
    ///
    /// Previously this hooked three specific recipe worker classes
    /// (Recipe_InstallArtificialBodyPart / Recipe_InstallNaturalBodyPart /
    /// Recipe_AdministerIngestible), so any modded surgery or implant that uses its own
    /// worker class was never billed and the patient paid 0 silver. Hooking the generic
    /// bill-completion callback instead bills every medical bill regardless of the recipe's
    /// worker class, which covers modded content (Integrated Implants, More Injuries, ...).
    /// </summary>
    [HarmonyPatch(typeof(Bill), nameof(Bill.Notify_IterationCompleted))]
    public class BillPatientsForMedicalBill
    {
        // Capture the patient in the prefix: Notify_IterationCompleted may delete the bill from
        // its stack before returning, after which billStack.billGiver is no longer reachable.
        [HarmonyPrefix]
        public static void Prefix(Bill __instance, out Pawn __state)
        {
            __state = null;
            if (__instance is Bill_Medical && __instance.billStack?.billGiver is Pawn pawn)
            {
                __state = pawn;
            }
        }

        [HarmonyPostfix]
        public static void Postfix(Bill __instance, Pawn __state)
        {
            if (__state == null) return;
            // Vanilla completes the bill even after a failed surgery; the failed attempt is not billed
            // (the failure and the completion happen in the same tick).
            if (__state.IsPatient(out var hospital) && hospital.GetPatientData(__state, out var data))
            {
                if (data.SurgeryFailedTick == Find.TickManager.TicksGame) return;
                // The drug was really given: the policy's frequency counts from now.
                if (DrugUtility.IsAdministerBill(__instance))
                {
                    var drug = DrugUtility.DrugOf(__instance.recipe);
                    if (drug != null) data.LastDrugTick[drug] = Find.TickManager.TicksGame;
                }
            }
            BillingHelper.BillForSurgery(__state, __instance);
        }
    }

    /// <summary>
    /// Helper class to avoid code duplication in surgery billing
    /// </summary>
    public static class BillingHelper
    {
        public static void BillForSurgery(Pawn pawn, Bill bill)
        {
            BillForSurgery(pawn, bill?.recipe);
        }

        public static void BillForSurgery(Pawn pawn, RecipeDef recipe)
        {
            if (!pawn.IsPatient(out var hospital) || !hospital.GetPatientData(pawn, out var patientData)) return;
            if (recipe == null) return;

            var context = new BillingContext(pawn, patientData, hospital) { Recipe = recipe };
            float surgeryBill = BillingRulesets.Active.PriceSurgery(context);
            float? compared = BillingRulesets.ComparePrice(ruleset => ruleset.PriceSurgery(context));

            hospital.AddSurgeryBill(pawn, surgeryBill, Prefs.DevMode ? "medical bill: " + recipe.label : null, compared);

            // Only the cure surgery settles the pending flag; other medical bills (drugs, extra operations) do not.
            if (recipe == patientData.CureRecipe) patientData.HasPendingSurgeryBill = false;
        }

    }

    /// <summary>
    /// Clear pending surgery flag when bill is manually removed (note this method also is called after a surgery)
    /// </summary>
    [HarmonyPatch(typeof(BillStack), nameof(BillStack.Delete))]
    public class ClearPendingSurgeryOnBillRemoval
    {
        [HarmonyPrefix]
        public static void Prefix(BillStack __instance, Bill bill)
        {
            // Check if this is a surgery bill on a patient pawn
            if (bill is Bill_Medical && __instance.billGiver is Pawn pawn)
            {
                if (pawn.IsPatient(out var hospital) && hospital.GetPatientData(pawn, out var patientData))
                {
                    // Clear the pending flag so patient can be dismissed (only when the cure bill goes;
                    // deleting a drug bill or another operation leaves the cure pending)
                    if (bill.recipe == patientData.CureRecipe) patientData.HasPendingSurgeryBill = false;
                }
            }
        }
    }
}

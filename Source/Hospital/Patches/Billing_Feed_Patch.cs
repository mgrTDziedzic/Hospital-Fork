using Hospital.Billing;
using HarmonyLib;
using Hospital.Utilities;
using RimWorld;
using UnityEngine;
using Verse.AI;

namespace Hospital.Patches;

public class Billing_Feed_Patch
{
    /// <summary>
    /// Bill patients for tending medicine
    /// </summary>
    [HarmonyPatch(typeof(JobDriver_FoodFeedPatient), nameof(JobDriver_FoodFeedPatient.MakeNewToils))]
    public class BillPatientsForFood
    {
        [HarmonyPostfix]
        public static void Postfix(JobDriver_FoodFeedPatient __instance)
        {
            __instance.AddFinishAction(
            (condition) =>
            {
                // Finish actions run for every end condition; bill only a meal that was really fed.
                if (condition != JobCondition.Succeeded || __instance.Food == null) return;
                HospitalMapComponent hospital;
                if (__instance.Deliveree.IsPatient(out hospital))
                {
                    var context = new BillingContext(__instance.Deliveree, null, hospital) { Item = __instance.Food };
                    __instance.Deliveree.AddToBill(hospital, ruleset => ruleset.PriceFeed(context),
                        Verse.Prefs.DevMode ? "meal: " + __instance.Food.def.label : null);
                }
            });
        }
    }
}
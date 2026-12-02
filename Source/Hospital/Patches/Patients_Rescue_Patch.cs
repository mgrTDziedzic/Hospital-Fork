using Hospital.Utilities;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace Hospital.Patches;

/// <summary>
/// Colonists (Doctor work, WorkGiver_RescueDowned) and Rescue-trained animals (JobGiver_RescueNearby) carry downed
/// patients to a bed like they do for colonists. Patients belong to another faction, which vanilla only allows for a
/// forced (manual) Rescue order. The bed is chosen by Patients_BedFinder_Patch (RestUtility.FindBedFor).
/// </summary>
public class Patients_Rescue_Patch
{
    // Same checks as vanilla CanRescueNow, minus the faction comparison, for registered patients and player rescuers.
    [HarmonyPatch(typeof(HealthAIUtility), nameof(HealthAIUtility.CanRescueNow))]
    public class CanRescueNowPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result, Pawn rescuer, Pawn patient, bool forced)
        {
            if (__result || forced) return;
            if (rescuer == null || patient == null) return;
            if (rescuer.Faction == null || !rescuer.Faction.IsPlayer || patient.Faction == rescuer.Faction) return;
            if (patient.Map == null || !patient.IsPatient(out _)) return;
            __result = CanRescuePatientNow(rescuer, patient);
        }

        public static bool CanRescuePatientNow(Pawn rescuer, Pawn patient)
        {
            return HealthAIUtility.WantsToBeRescued(patient)
                   && !patient.IsForbidden(rescuer)
                   && !GenAI.EnemyIsNear(patient, 25f)
                   && rescuer.CanReserveAndReach(patient, PathEndMode.OnCell, Danger.Deadly, 1, -1, null, false);
        }
    }

    // Vanilla skips the work giver unless a downed pawn of the worker's own faction is out of bed.
    [HarmonyPatch(typeof(WorkGiver_RescueDowned), "ShouldSkip")]
    public class ShouldSkipPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result, Pawn pawn)
        {
            if (!__result || pawn?.Map == null || pawn.Faction == null || !pawn.Faction.IsPlayer) return;
            var hospital = PatientUtility.HospitalOf(pawn.Map);
            if (hospital?.Patients == null || hospital.Patients.Count == 0) return;
            foreach (var patient in hospital.Patients.Keys)
            {
                if (patient.Spawned && patient.Map == pawn.Map && patient.Downed && !patient.InBed())
                {
                    __result = false;
                    return;
                }
            }
        }
    }
}

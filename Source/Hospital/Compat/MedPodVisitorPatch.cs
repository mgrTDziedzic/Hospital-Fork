using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace Hospital.Compat;

// MedPod and visiting traders / visitors (known issue KI3).
// MedPod's JobGiver_PatientGoToMedPod sits above the lord duties in the Humanlike think tree, and a pod can hold one
// pawn at a time. A guest-allowed pod therefore made a trade caravan walk to it one pawn at a time, from its far
// chill spot, while the stay timer ran, hunger and exhaustion built up, and pawns kept going to the pod while the
// caravan tried to leave. Rules (all only for the vanilla lord jobs LordJob_TradeWithColony / LordJob_VisitColony
// unless noted):
//   A (all lords) no new pod trip while leaving.
//   B/B2 no trip when tired or hungry (queue: stricter hunger).
//   C no trip when the time left on the stay is shorter than the trip.
//   D the timed departure waits (capped) for a pawn lying in a MedPod.
//   E trips and the queue only during the stay toil (the one with a timed exit).
//   F carriers and chattel do not follow the trader to the pod.
//   G no trading with a trader lying in a MedPod.
//   Queue: pawns wait next to a busy pod instead of going back to the chill spot (JobDriver_WaitForMedPod).
// MedPod is found by reflection (no assembly reference). All patches are made at startup, only when MedPod is
// active. MedPodCompat.Startup logs the detection; this class logs one info line only if the visitor handling
// cannot start, or is switched off after an exception, and then falls back to vanilla MedPod behaviour.
public static class MedPodVisitorPatch
{
    private static bool failed;
    private static bool infoLogged;
    private static bool trader; // the CanTradeNow patch is only applied when the private field was found

    private static MethodInfo mValidBedForUserType, mShouldSeekRest, mCareCategory, mValidRace, mValidXenotype, mBlockHediffs, mBlockTraits;
    private static FieldInfo fAborted, fDisallowedRaces, fDisallowedXenotypes, fBlockingHediffs, fBlockingTraits;
    private static AccessTools.FieldRef<Pawn_TraderTracker, Pawn> traderPawn;

    public static bool Enabled { get; private set; }

    // Called once at startup (HospitalMod).
    public static void Startup()
    {
        var key = SupportedMods.MedPod;
        if (!SupportedMods.IsActive(key)) return;
        var label = SupportedMods.DisplayName(key) + " (" + SupportedMods.ActiveId(key) + ")";
        try
        {
            var giver = AccessTools.TypeByName("MedPod.JobGiver_PatientGoToMedPod")?.GetMethod("TryGiveJob", AccessTools.all);
            var rest = AccessTools.TypeByName("MedPod.MedPodRestUtility");
            var health = AccessTools.TypeByName("MedPod.MedPodHealthAIUtility");
            var bed = AccessTools.TypeByName("MedPod.Building_BedMedPod");
            if (giver == null || rest == null || health == null || bed == null) { Disabled(label); return; }

            mValidBedForUserType = rest.GetMethod("IsValidBedForUserType", BindingFlags.Public | BindingFlags.Static);
            mShouldSeekRest = health.GetMethod("ShouldSeekMedPodRest", BindingFlags.Public | BindingFlags.Static);
            mCareCategory = health.GetMethod("HasAllowedMedicalCareCategory", BindingFlags.Public | BindingFlags.Static);
            mValidRace = health.GetMethod("IsValidRaceForMedPod", BindingFlags.Public | BindingFlags.Static);
            mValidXenotype = health.GetMethod("IsValidXenotypeForMedPod", BindingFlags.Public | BindingFlags.Static);
            mBlockHediffs = health.GetMethod("HasUsageBlockingHediffs", BindingFlags.Public | BindingFlags.Static);
            mBlockTraits = health.GetMethod("HasUsageBlockingTraits", BindingFlags.Public | BindingFlags.Static);
            fAborted = bed.GetField("Aborted", AccessTools.all);
            fDisallowedRaces = bed.GetField("DisallowedRaces", AccessTools.all);
            fDisallowedXenotypes = bed.GetField("DisallowedXenotypes", AccessTools.all);
            fBlockingHediffs = bed.GetField("UsageBlockingHediffs", AccessTools.all);
            fBlockingTraits = bed.GetField("UsageBlockingTraits", AccessTools.all);
            if (new object[] { mValidBedForUserType, mShouldSeekRest, mCareCategory, mValidRace, mValidXenotype, mBlockHediffs, mBlockTraits,
                    fAborted, fDisallowedRaces, fDisallowedXenotypes, fBlockingHediffs, fBlockingTraits }.Any(o => o == null))
            {
                Disabled(label);
                return;
            }

            var checkSignal = AccessTools.Method(typeof(Transition), "CheckSignal");
            var follow = AccessTools.Method(typeof(JobGiver_AIFollowPawn), "TryGiveJob");
            var canTrade = AccessTools.PropertyGetter(typeof(Pawn_TraderTracker), "CanTradeNow");
            if (checkSignal == null || follow == null) { Disabled(label); return; }
            try { traderPawn = AccessTools.FieldRefAccess<Pawn_TraderTracker, Pawn>("pawn"); } catch { traderPawn = null; }
            trader = canTrade != null && traderPawn != null;

            var harmony = HospitalMod.harmonyInstance;
            harmony.Patch(giver,
                prefix: new HarmonyMethod(typeof(MedPodVisitorPatch), nameof(GiverPrefix)),
                postfix: new HarmonyMethod(typeof(MedPodVisitorPatch), nameof(GiverPostfix)));
            harmony.Patch(checkSignal, prefix: new HarmonyMethod(typeof(MedPodVisitorPatch), nameof(CheckSignalPrefix)));
            harmony.Patch(follow, prefix: new HarmonyMethod(typeof(MedPodVisitorPatch), nameof(FollowPrefix)));
            if (trader) harmony.Patch(canTrade, postfix: new HarmonyMethod(typeof(MedPodVisitorPatch), nameof(CanTradePostfix)));
            Enabled = true;
        }
        catch (Exception e)
        {
            Disabled(label + " (" + e.GetType().Name + ")");
        }
    }

    private static void Disabled(string label)
    {
        failed = true;
        Log.Message("[Hospital] " + label + " detected, but its API differs: visitor handling for MedPod disabled");
    }

    // A patch threw: one info line, then every patch passes through (vanilla / MedPod behaviour).
    private static void Fail(Exception e)
    {
        failed = true;
        if (infoLogged) return;
        infoLogged = true;
        Log.Message("[Hospital] MedPod visitor handling switched off after an error: " + e.GetType().Name + " " + e.Message);
    }

    // ---------- lord helpers ----------

    public static bool IsVisitorLord(Lord lord)
    {
        var type = lord?.LordJob?.GetType();
        return type == typeof(LordJob_TradeWithColony) || type == typeof(LordJob_VisitColony);
    }

    private static bool IsExitToil(Lord lord, LordToil toil)
    {
        if (toil == null) return false;
        if (toil is LordToil_ExitMap || toil is LordToil_ExitMapAndEscortCarriers || toil is LordToil_ExitMapTraderFighting
            || toil is LordToil_ExitMapAndDefendSelf || toil is LordToil_ExitMapRandom || toil is LordToil_ExitMapNear) return true;
        // Visitors leave through their exit subgraph (a Travel toil to the exit, then ExitMap).
        return lord?.LordJob is LordJob_VisitColony visit && visit.exitSubgraph != null && visit.exitSubgraph.lordToils.Contains(toil);
    }

    private static bool IsLeaving(Pawn pawn, Lord lord)
    {
        var defName = pawn.mindState?.duty?.def?.defName;
        if (defName != null && defName.StartsWith("ExitMap", StringComparison.Ordinal)) return true;
        return lord != null && IsExitToil(lord, lord.CurLordToil);
    }

    // Ticks left on the timed transition from the current toil to an exit toil (the stay timer), or null if the
    // current toil has none (travelling in, attacked caravan, leaving).
    public static int? TimedExitTicksLeft(Lord lord)
    {
        var cur = lord.CurLordToil;
        var graph = lord.Graph;
        if (cur == null || graph == null) return null;
        int? best = null;
        foreach (var transition in graph.transitions)
        {
            if (!transition.sources.Contains(cur) || !IsExitToil(lord, transition.target)) continue;
            foreach (var trigger in transition.triggers)
            {
                if (trigger is Trigger_TicksPassed timed && (!best.HasValue || timed.TicksLeft < best.Value)) best = timed.TicksLeft;
            }
        }
        return best;
    }

    private static bool InMedPod(Pawn pawn)
    {
        var bed = pawn.CurrentBed();
        return bed != null && MedPodCompat.IsMedPodBed(bed.def);
    }

    private static bool AtPod(Pawn pawn)
    {
        var def = pawn.CurJob?.def;
        if (def != null && (def == HospitalDefOf.Hospital_WaitForMedPod || def.defName == "PatientGoToMedPod")) return true;
        return InMedPod(pawn);
    }

    private static RestCategory RestOf(Pawn pawn) => pawn.needs?.rest?.CurCategory ?? RestCategory.Rested;
    private static HungerCategory FoodOf(Pawn pawn) => pawn.needs?.food?.CurCategory ?? HungerCategory.Fed;

    private static List<Building_Bed> MedPodBeds(Map map)
    {
        var list = new List<Building_Bed>();
        foreach (var thing in map.listerThings.ThingsInGroup(ThingRequestGroup.Bed))
        {
            if (thing is Building_Bed bed && bed.Medical && bed.Spawned && MedPodCompat.IsMedPodBed(bed.def)) list.Add(bed);
        }
        return list;
    }

    // ---------- MedPod's job giver ----------

    // Rules A, B, C, E. __state = true: blocked here, so the postfix must not start a queue.
    public static bool GiverPrefix(Pawn pawn, ref Job __result, out bool __state)
    {
        __state = false;
        if (failed) return true;
        try
        {
            if (pawn == null || !pawn.Spawned || pawn.Map == null || InMedPod(pawn)) return true;
            var lord = pawn.GetLord();
            var block = IsLeaving(pawn, lord);
            if (!block && IsVisitorLord(lord))
            {
                var estimate = 0;
                var beds = MedPodBeds(pawn.Map);
                if (beds.Count > 0)
                {
                    var nearest = beds.Min(b => pawn.Position.DistanceTo(b.Position));
                    estimate = MedPodVisitorRules.EstimateTripTicks(nearest, pawn.TicksPerMoveCardinal, 0);
                }
                block = !MedPodVisitorRules.AllowTrip(false, TimedExitTicksLeft(lord), RestOf(pawn), FoodOf(pawn), estimate);
            }
            if (!block) return true;
            __state = true;
            __result = null;
            return false;
        }
        catch (Exception e)
        {
            Fail(e);
            return true;
        }
    }

    // The queue: no free pod for this visitor, so wait next to a busy one.
    public static void GiverPostfix(Pawn pawn, ref Job __result, bool __state)
    {
        if (failed || __state || __result != null) return;
        try
        {
            if (pawn == null || !pawn.Spawned || pawn.Map == null || InMedPod(pawn)) return;
            var lord = pawn.GetLord();
            if (!IsVisitorLord(lord) || IsLeaving(pawn, lord)) return;
            var ticksLeft = TimedExitTicksLeft(lord);
            var rest = RestOf(pawn);
            var food = FoodOf(pawn);
            if (!MedPodVisitorRules.AllowQueue(false, ticksLeft, rest, food, 0)) return; // cheap pre-check

            var map = pawn.Map;
            var waiting = new List<Pawn>();
            foreach (var other in map.mapPawns.AllPawnsSpawned)
            {
                if (other != pawn && other.CurJob?.def == HospitalDefOf.Hospital_WaitForMedPod) waiting.Add(other);
            }
            foreach (var pod in MedPodBeds(map).OrderBy(b => pawn.Position.DistanceTo(b.Position)))
            {
                var ahead = waiting.Count(w => w.CurJob.targetA.Thing == pod);
                if (ahead >= MedPodVisitorRules.MaxQueuePerPod) continue;
                var estimate = MedPodVisitorRules.EstimateTripTicks(pawn.Position.DistanceTo(pod.Position), pawn.TicksPerMoveCardinal, ahead + 1);
                if (!MedPodVisitorRules.AllowQueue(false, ticksLeft, rest, food, estimate)) continue;
                if (!IsQueueablePod(pod, pawn)) continue;
                var job = MakeWaitJob(pawn, pod);
                if (job == null) continue;
                __result = job;
                return;
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private static Job MakeWaitJob(Pawn pawn, Building_Bed pod)
    {
        var current = pawn.CurJob;
        LocalTargetInfo cell;
        if (current != null && current.def == HospitalDefOf.Hospital_WaitForMedPod && current.targetA.Thing == pod && current.targetB.IsValid)
        {
            cell = current.targetB; // already on its way / waiting: keep the spot
        }
        else
        {
            var rect = pod.OccupiedRect().ExpandedBy(1);
            var map = pod.Map;
            if (!CellFinder.TryFindRandomReachableNearbyCell(pod.Position, map, 5f, TraverseParms.For(pawn), c =>
                {
                    if (!c.Standable(map) || rect.Contains(c) || c.IsForbidden(pawn)) return false;
                    foreach (var t in c.GetThingList(map))
                        if (t.def.defName.Contains("InvisibleBlocker")) return false;
                    return true;
                }, null, out var found)) return null;
            cell = found;
        }
        var job = JobMaker.MakeJob(HospitalDefOf.Hospital_WaitForMedPod, pod, cell);
        job.expiryInterval = 120;
        job.checkOverrideOnExpire = true;
        job.locomotionUrgency = LocomotionUrgency.Jog;
        return job;
    }

    private static bool Call(MethodInfo method, params object[] args) => (bool)method.Invoke(null, args);

    // The checks of MedPodRestUtility.IsValidMedPodFor, except that the pod must be reserved or occupied
    // (a free pod is MedPod's own business). The MedPod statics are called by reflection.
    private static bool IsQueueablePod(Building_Bed pod, Pawn pawn)
    {
        var power = pod.GetComp<CompPowerTrader>();
        if (power != null && !power.PowerOn) return false;
        if (pod.IsForbidden(pawn) || pawn.CanReserve(pod)) return false;
        if (!pawn.CanReach(pod, PathEndMode.OnCell, Danger.Deadly)) return false;
        if (pod.Map.designationManager.DesignationOn(pod, DesignationDefOf.Deconstruct) != null) return false;
        if (!RestUtility.CanUseBedEver(pawn, pod.def)) return false;
        if (pod.IsBurning() || pod.IsBrokenDown()) return false;
        if (!Call(mValidBedForUserType, pod, pawn)) return false;
        if (!Call(mShouldSeekRest, pawn, pod)) return false;
        if (!Call(mCareCategory, pawn)) return false;
        if (!Call(mValidRace, pawn, fDisallowedRaces.GetValue(pod))) return false;
        if (!Call(mValidXenotype, pawn, fDisallowedXenotypes.GetValue(pod))) return false;
        if (Call(mBlockHediffs, pawn, fBlockingHediffs.GetValue(pod))) return false;
        if (Call(mBlockTraits, pawn, fBlockingTraits.GetValue(pod))) return false;
        if ((bool)fAborted.GetValue(pod)) return false;
        return true;
    }

    // ---------- rule D: the stay timer waits for a patient in the pod ----------

    public static bool CheckSignalPrefix(Transition __instance, Lord lord, TriggerSignal signal, ref bool __result)
    {
        if (failed || signal.type != TriggerSignalType.Tick) return true;
        try
        {
            if (!IsVisitorLord(lord)) return true;
            var cur = lord.CurLordToil;
            if (cur == null || IsExitToil(lord, cur) || !IsExitToil(lord, __instance.target)) return true;
            // Only the plain timed departure: every trigger is a timer and one has run out.
            var due = false;
            foreach (var trigger in __instance.triggers)
            {
                if (!(trigger is Trigger_TicksPassed timed)) return true;
                if (timed.TicksLeft == 0) due = true;
            }
            if (!due) return true;
            var inPod = false;
            foreach (var p in lord.ownedPawns)
            {
                if (p.Spawned && InMedPod(p)) { inPod = true; break; }
            }
            if (!inPod) return true;
            var comp = HospitalGameComponent.Instance;
            if (comp == null) return true;
            var held = comp.MedPodHeld(lord.loadID);
            if (held >= MedPodVisitorRules.MaxHoldTicks) return true;
            comp.SetMedPodHeld(lord.loadID, held + 1);
            __result = false; // the timer does not advance while held, so the transition fires right after discharge
            return false;
        }
        catch (Exception e)
        {
            Fail(e);
            return true;
        }
    }

    // ---------- rule F: carriers and chattel do not follow the trader to the pod ----------

    public static bool FollowPrefix(JobGiver_AIFollowPawn __instance, Pawn pawn, ref Job __result)
    {
        if (failed || !(__instance is JobGiver_AIFollowEscortee)) return true;
        try
        {
            if (pawn == null || !pawn.Spawned) return true;
            var lord = pawn.GetLord();
            if (!IsVisitorLord(lord)) return true;
            var followee = pawn.mindState?.duty?.focus.Thing as Pawn;
            if (followee == null || !followee.Spawned || !AtPod(followee)) return true;
            var data = lord.CurLordToil?.data as LordToilData_DefendPoint;
            if (data == null || !data.defendPoint.IsValid) return true;
            var job = WanderNear(pawn, data.defendPoint);
            if (job == null) return true;
            __result = job;
            return false;
        }
        catch (Exception e)
        {
            Fail(e);
            return true;
        }
    }

    // Like the guards' Defend duty: alternate between short walks and short waits near the caravan spot.
    private static Job WanderNear(Pawn pawn, IntVec3 spot)
    {
        var moving = pawn.CurJob != null && pawn.CurJob.def == JobDefOf.GotoWander;
        var wait = pawn.mindState.nextMoveOrderIsWait;
        if (!moving) pawn.mindState.nextMoveOrderIsWait = !wait;
        if (wait && !moving)
        {
            var pause = JobMaker.MakeJob(JobDefOf.Wait_Wander);
            pause.expiryInterval = new IntRange(125, 200).RandomInRange;
            pause.checkOverrideOnExpire = true;
            return pause;
        }
        if (!CellFinder.TryRandomClosewalkCellNear(spot, pawn.Map, 8, out var cell, c => !c.IsForbidden(pawn))) return null;
        var job = JobMaker.MakeJob(JobDefOf.GotoWander, cell);
        job.locomotionUrgency = LocomotionUrgency.Walk;
        job.expiryInterval = 120;
        job.checkOverrideOnExpire = true;
        return job;
    }

    // ---------- rule G: no trading with a trader lying in a MedPod ----------

    public static void CanTradePostfix(Pawn_TraderTracker __instance, ref bool __result)
    {
        if (!__result || failed) return;
        try
        {
            var pawn = traderPawn(__instance);
            if (pawn != null && pawn.Spawned && InMedPod(pawn)) __result = false;
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }
}

// The decisions as pure functions (no game state), so they can be tested.
public static class MedPodVisitorRules
{
    // Rest category from which a visitor does not go to a pod (Tired, VeryTired, Exhausted).
    public const RestCategory RestBlockFrom = RestCategory.Tired;
    // Treatment trip: short, so only urgent hunger blocks it. Queue: waiting is long, so any hunger blocks it
    // (the wait job comes from MedPod's node, above the duty, which would otherwise keep the pawn from eating).
    public const HungerCategory TripHungerBlockFrom = HungerCategory.UrgentlyHungry;
    public const HungerCategory QueueHungerBlockFrom = HungerCategory.Hungry;
    public const int TreatmentMarginTicks = 1500;
    public const float PathFactor = 1.3f;
    public const int MaxQueuePerPod = 3;
    // Longest a lord's departure waits for a patient in a pod (guards against a pod that never discharges).
    public const int MaxHoldTicks = 2500;

    // There and back, with the straight-line distance padded for the path, plus treatment time for this pawn and
    // for everybody ahead of it.
    public static int EstimateTripTicks(float distanceCells, float ticksPerCell, int queuedAhead)
    {
        return (int)(2f * distanceCells * ticksPerCell * PathFactor) + TreatmentMarginTicks * (1 + queuedAhead);
    }

    // ticksLeft = time left on the stay timer, null = no timed exit from the current toil (not in the stay: block).
    public static bool AllowTrip(bool leaving, int? ticksLeft, RestCategory rest, HungerCategory food, int estimateTicks)
    {
        if (leaving || !ticksLeft.HasValue) return false;
        if (rest >= RestBlockFrom || food >= TripHungerBlockFrom) return false;
        return ticksLeft.Value >= estimateTicks;
    }

    public static bool AllowQueue(bool leaving, int? ticksLeft, RestCategory rest, HungerCategory food, int estimateTicks)
    {
        if (leaving || !ticksLeft.HasValue) return false;
        if (rest >= RestBlockFrom || food >= QueueHungerBlockFrom) return false;
        return ticksLeft.Value >= estimateTicks;
    }
}

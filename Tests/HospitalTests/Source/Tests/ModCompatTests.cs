using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hospital;
using HarmonyLib;
using Hospital.Compat;
using Hospital.Utilities;
using RimWorld;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace HospitalTests
{
    // MedPod detection (by thing class, not defName) and the central mod-def filters (exact prefixes).
    public static class ModCompatTests
    {
        private static ThingDef FirstMedPodBed()
        {
            return DefDatabase<ThingDef>.AllDefsListForReading.FirstOrDefault(d => d.IsBed && MedPodCompat.IsMedPodBed(d));
        }

        // Given: MedPod active. When: a MedPod bed is made. Then: IsMedPodBed is true; the new comp has Hospital and Surgery off.
        [HospitalTest("MP1: a MedPod bed is detected by class; a new one starts as a normal bed without surgery", RequiresMod = SupportedMods.MedPod)]
        public static void MedPodBedDetected(TestContext ctx)
        {
            var def = FirstMedPodBed();
            Assert.NotNull(def, "no bed def with thing class MedPod.Building_BedMedPod");
            Assert.True(MedPodCompat.IsMedPodBed(def), "IsMedPodBed false for " + def.defName);

            var thing = ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
            var comp = thing.TryGetComp<CompHospitalBed>();
            Assert.NotNull(comp, "MedPod bed has no CompHospitalBed");
            Assert.False(comp.Hospital, "a new MedPod bed must not be in hospital mode");
            Assert.False(comp.Surgery, "a new MedPod bed must not be a surgery bed");
        }

        // Given: MedPod active and the visitor handling started (KI3).
        // When:  the Harmony patch info of the MedPod job giver and of the vanilla targets is read.
        // Then:  each carries a Hospital patch (the giver prefix and postfix, lord transition check, escort follow, trade check).
        [HospitalTest("MP4: the MedPod visitor patches are applied (job giver, lord transition, escort follow, trade check)", RequiresMod = SupportedMods.MedPod)]
        public static void VisitorPatchesApplied(TestContext ctx)
        {
            Assert.True(MedPodVisitorPatch.Enabled, "MedPodVisitorPatch is not enabled (see the info line in the log)");
            var giver = AccessTools.TypeByName("MedPod.JobGiver_PatientGoToMedPod")?.GetMethod("TryGiveJob", AccessTools.all);
            Assert.NotNull(giver, "MedPod job giver not found");
            var targets = new List<(string name, MethodBase method, bool needsPrefix, bool needsPostfix)>
            {
                ("MedPod JobGiver_PatientGoToMedPod.TryGiveJob", giver, true, true),
                ("Transition.CheckSignal", AccessTools.Method(typeof(Transition), "CheckSignal"), true, false),
                ("JobGiver_AIFollowPawn.TryGiveJob", AccessTools.Method(typeof(JobGiver_AIFollowPawn), "TryGiveJob"), true, false),
                ("Pawn_TraderTracker.CanTradeNow", AccessTools.PropertyGetter(typeof(Pawn_TraderTracker), "CanTradeNow"), false, true),
            };
            var bad = new List<string>();
            foreach (var t in targets)
            {
                var info = t.method == null ? null : Harmony.GetPatchInfo(t.method);
                var id = HospitalMod.harmonyInstance.Id;
                if (info == null || (t.needsPrefix && !info.Prefixes.Any(p => p.owner == id)) || (t.needsPostfix && !info.Postfixes.Any(p => p.owner == id))) bad.Add(t.name);
            }
            Assert.True(bad.Count == 0, "not patched by Hospital: " + string.Join(", ", bad));
        }

        // Given: stay toil with 20000 ticks left, rested and fed pawn, a trip estimate of 3000.
        // When:  the rules are asked about a trip and about joining the queue.
        // Then:  both are allowed.
        [HospitalTest("MP5: MedPod visitor rules allow a trip and the queue for a rested, fed visitor with time left", RequiresMod = SupportedMods.MedPod)]
        public static void VisitorRulesAllow(TestContext ctx)
        {
            Assert.True(MedPodVisitorRules.AllowTrip(false, 20000, RestCategory.Rested, HungerCategory.Fed, 3000), "trip");
            Assert.True(MedPodVisitorRules.AllowQueue(false, 20000, RestCategory.Rested, HungerCategory.Fed, 3000), "queue");
        }

        // Given: a visitor lord that is leaving (rule A) or has no timed exit from its current toil (rule E: travelling in, attacked caravan).
        // When:  the rules are asked about a trip and the queue.
        // Then:  both are refused, even for a rested, fed pawn with plenty of time.
        [HospitalTest("MP6: MedPod visitor rules refuse trips and queue while leaving or outside the stay toil", RequiresMod = SupportedMods.MedPod)]
        public static void VisitorRulesLeavingAndNoStay(TestContext ctx)
        {
            Assert.False(MedPodVisitorRules.AllowTrip(true, 20000, RestCategory.Rested, HungerCategory.Fed, 0), "trip while leaving");
            Assert.False(MedPodVisitorRules.AllowQueue(true, 20000, RestCategory.Rested, HungerCategory.Fed, 0), "queue while leaving");
            Assert.False(MedPodVisitorRules.AllowTrip(false, null, RestCategory.Rested, HungerCategory.Fed, 0), "trip without timed exit");
            Assert.False(MedPodVisitorRules.AllowQueue(false, null, RestCategory.Rested, HungerCategory.Fed, 0), "queue without timed exit");
        }

        // Given: tired or very hungry pawns (rule B), a Hungry pawn (rule B2), and a time budget shorter than the trip (rule C).
        // When:  the rules are asked about a trip and the queue.
        // Then:  Tired and UrgentlyHungry block both; Hungry blocks only the queue; too little time blocks both; exactly enough time passes.
        [HospitalTest("MP7: MedPod visitor rules by rest, hunger and time budget (trip vs queue thresholds)", RequiresMod = SupportedMods.MedPod)]
        public static void VisitorRulesNeedsAndBudget(TestContext ctx)
        {
            Assert.False(MedPodVisitorRules.AllowTrip(false, 20000, RestCategory.Tired, HungerCategory.Fed, 0), "trip, Tired");
            Assert.False(MedPodVisitorRules.AllowQueue(false, 20000, RestCategory.Tired, HungerCategory.Fed, 0), "queue, Tired");
            Assert.False(MedPodVisitorRules.AllowTrip(false, 20000, RestCategory.Rested, HungerCategory.UrgentlyHungry, 0), "trip, UrgentlyHungry");
            Assert.False(MedPodVisitorRules.AllowQueue(false, 20000, RestCategory.Rested, HungerCategory.UrgentlyHungry, 0), "queue, UrgentlyHungry");
            Assert.True(MedPodVisitorRules.AllowTrip(false, 20000, RestCategory.Rested, HungerCategory.Hungry, 0), "trip, Hungry");
            Assert.False(MedPodVisitorRules.AllowQueue(false, 20000, RestCategory.Rested, HungerCategory.Hungry, 0), "queue, Hungry");
            Assert.False(MedPodVisitorRules.AllowTrip(false, 2999, RestCategory.Rested, HungerCategory.Fed, 3000), "trip, too little time");
            Assert.False(MedPodVisitorRules.AllowQueue(false, 0, RestCategory.Rested, HungerCategory.Fed, 3000), "queue, no time left (hold)");
            Assert.True(MedPodVisitorRules.AllowTrip(false, 3000, RestCategory.Rested, HungerCategory.Fed, 3000), "trip, exactly enough time");
        }

        // Given: the trip estimate. When: it is computed for 0 and 2 pawns ahead. Then: it grows by one treatment margin per pawn ahead and includes the round trip.
        [HospitalTest("MP8: MedPod visitor trip estimate = round trip with path padding + treatment margin per pawn ahead", RequiresMod = SupportedMods.MedPod)]
        public static void VisitorTripEstimate(TestContext ctx)
        {
            var none = MedPodVisitorRules.EstimateTripTicks(10f, 13f, 0);
            var two = MedPodVisitorRules.EstimateTripTicks(10f, 13f, 2);
            Assert.Equal((int)(2f * 10f * 13f * MedPodVisitorRules.PathFactor) + MedPodVisitorRules.TreatmentMarginTicks, none, "no queue");
            Assert.Equal(none + 2 * MedPodVisitorRules.TreatmentMarginTicks, two, "two ahead");
        }

        // Given: vanilla beds (and a null def). Then: never treated as MedPods, with or without the mod.
        [HospitalTest("MP2: vanilla beds are not MedPod beds")]
        public static void VanillaBedNotMedPod(TestContext ctx)
        {
            Assert.False(MedPodCompat.IsMedPodBed(ThingDefOf.Bed), "Bed");
            var hospitalBed = DefDatabase<ThingDef>.GetNamedSilentFail("HospitalBed");
            if (hospitalBed != null) Assert.False(MedPodCompat.IsMedPodBed(hospitalBed), "HospitalBed");
            Assert.False(MedPodCompat.IsMedPodBed(null), "null");
        }

        private static bool HasNode(ThinkNode node, string typeName, int depth = 0)
        {
            if (node == null || depth > 20) return false;
            if (node.GetType().FullName == typeName) return true;
            return node.subNodes != null && node.subNodes.Any(n => HasNode(n, typeName, depth + 1));
        }

        // Given: MedPod active. Then: the Patient duty think tree holds MedPod's patient job giver
        // (Patches/MedPod.xml applied through MayRequireAnyOf).
        [HospitalTest("MP3: the Patient duty think tree contains JobGiver_PatientGoToMedPod", RequiresMod = SupportedMods.MedPod)]
        public static void ThinkTreePatched(TestContext ctx)
        {
            var duty = DefDatabase<DutyDef>.GetNamed("Patient");
            Assert.True(HasNode(duty.thinkNode, "MedPod.JobGiver_PatientGoToMedPod"), "JobGiver_PatientGoToMedPod missing from the Patient duty");
        }

        private static T Make<T>(string defName) where T : Def, new()
        {
            return new T { defName = defName };
        }

        // Given: synthetic defs. Then: exact prefixes match, similar names do not.
        [HospitalTest("FLT1: ModDefFilters match exact prefixes (VREA_, GR_, VDE) and not look-alike names")]
        public static void FilterPrefixes(TestContext ctx)
        {
            Assert.True(ModDefFilters.IsAndroidDef(Make<RecipeDef>("VREA_RemoveArtificialPart")), "VREA_ recipe");
            Assert.True(ModDefFilters.IsAndroidDef(Make<FactionDef>("VREA_AndroidAwakenedUtopia")), "VREA_ faction");
            Assert.False(ModDefFilters.IsAndroidDef(Make<FactionDef>("MyVREAThing")), "MyVREAThing");
            Assert.False(ModDefFilters.IsAndroidDef(Make<FactionDef>("vrea_lower")), "lower case is not a match");

            Assert.True(ModDefFilters.IsExcludedSurgery(Make<RecipeDef>("GR_InstallBearClaws")), "GR_ recipe");
            Assert.True(ModDefFilters.IsExcludedSurgery(Make<RecipeDef>("VREA_RemoveArtificialPart")), "VREA_ recipe is an excluded surgery");
            foreach (var name in new[] { "InstallUpgradedArm", "InstallIntegratedPart", "RegrowLimb", "GraftSkin" })
                Assert.False(ModDefFilters.IsExcludedSurgery(Make<RecipeDef>(name)), name + " must not be excluded");

            Assert.True(ModDefFilters.IsExcludedDisease(Make<HediffDef>("GR_ChickenRimPox")), "GR_ disease");
            Assert.True(ModDefFilters.IsExcludedDisease(Make<HediffDef>("VDE_SeparationSickness")), "VDE disease");
            Assert.False(ModDefFilters.IsExcludedDisease(Make<HediffDef>("Flu")), "Flu");
            Assert.False(ModDefFilters.IsExcludedDisease(Make<HediffDef>("Gangrene")), "Gangrene (contains 'gr')");
        }

        // The assignment filter as it was before the prefix change, for vanilla recipes only (no mod terms matter there).
        private static bool OldAccepted(RecipeDef recipe)
        {
            var n = recipe.defName.ToLower();
            return recipe.IsSurgery && !recipe.isViolation && !n.Contains("abasia") && !n.Contains("coma") && !n.Contains("remove")
                   && !n.Contains("anesthetize") && !n.Contains("blood") && !n.Contains("admin") && !n.Contains("rib") && !n.Contains("harvest")
                   && !recipe.defName.ToUpper().Contains("VREA") && !recipe.defName.ToUpper().Contains("GR");
        }

        // Given: every recipe of the loaded game. When: the merged name predicate runs (IsBlacklistableSurgery).
        // Then: nothing the old filter accepted is rejected now (the new filter may only accept more), except the intentional exclusions listed in the test.
        [HospitalTest("FLT2: the merged surgery name filter still accepts every recipe the old filter accepted")]
        public static void MergedSurgeryFilterNoRegression(TestContext ctx)
        {
            // Exclusions added on purpose after the old filter: Reconstructive Surgery's planner recipe is never a patient surgery.
            var intentional = new HashSet<string> { ModDefFilters.FullReconstructionDefName };
            var rejected = DefDatabase<RecipeDef>.AllDefsListForReading
                // Aggression surgeries (CureScaria) were accepted by the old filter but are now deliberately rejected
                // unless the aggressive patients challenge is on, so they are not regressions.
                .Where(r => OldAccepted(r) && !SurgeryUtility.IsAggressionSurgery(r) && !SurgeryUtility.IsBlacklistableSurgery(r) && !intentional.Contains(r.defName)).Select(r => r.defName).ToList();
            Assert.True(rejected.Count == 0, "newly rejected recipes: " + string.Join(", ", rejected));
        }
    }
}

using System.Linq;
using System.Reflection;
using Hospital;
using Hospital.Patches;
using Hospital.Utilities;
using RimWorld;
using Verse;
using Verse.AI;

namespace HospitalTests
{
    // Downed patients are carried to a hospital bed by Doctor colonists (WorkGiver_RescueDowned) and Rescue-trained animals
    // (JobGiver_RescueNearby). Patients_Rescue_Patch lets vanilla CanRescueNow / ShouldSkip accept registered patients.
    // Vanilla stays unchanged for everyone else (non-patients of other factions, non-player rescuers).
    // Tests that expect a rescue skip silently when an enemy is within 25 cells of the patient (vanilla rule).
    public static class RescueTests
    {
        // ---------- helpers ----------

        // A registered, spawned, downed patient (visitor faction) lying on the ground.
        private static Pawn DownedPatient(TestContext ctx)
        {
            var patient = VanillaCompatTests.Visitor(ctx, false);
            VanillaCompatTests.Register(ctx, patient);
            Down(patient);
            return patient;
        }

        private static void Down(Pawn pawn)
        {
            VanillaCompatTests.Down(pawn);
            Assert.False(pawn.InBed(), "precondition: downed pawn is in a bed");
        }

        // Two hospital beds near the map centre, so the pick is not trivial.
        private static void MakeHospitalBeds(TestContext ctx)
        {
            for (int i = 0; i < 2; i++)
            {
                var (bed, comp) = HospitalRegressionTests.MakeBed(ctx);
                bed.Medical = true;
                comp.Hospital = true;
                Assert.True(bed.Medical, "precondition: test bed is not medical");
            }
        }

        // The bed Hospital would pick for this patient from every valid hospital bed on the map.
        private static Building_Bed ExpectedBed(Pawn patient, Pawn rescuer)
        {
            var candidates = patient.Map.listerBuildings.AllBuildingsColonistOfClass<Building_Bed>()
                .Where(b => b.Medical && b.GetComp<CompHospitalBed>() is CompHospitalBed c && c.Hospital
                            && RestUtility.IsValidBedFor(b, patient, rescuer, checkSocialProperness: false))
                .ToList();
            Assert.True(candidates.Count >= 2, "precondition: test beds are not valid for the patient (" + candidates.Count + " candidates)");
            return Patients_BedFinder_Patch.SelectBed(candidates, patient);
        }

        private static WorkGiver_Scanner RescueGiver()
        {
            var giver = DefDatabase<WorkGiverDef>.GetNamed("DoctorRescue").Worker as WorkGiver_Scanner;
            Assert.NotNull(giver, "DoctorRescue work giver not found");
            return giver;
        }

        // ---------- CanRescueNow ----------

        // Given: a colonist and a registered downed patient (visitor faction).
        // When:  HealthAIUtility.CanRescueNow runs without force (as WorkGiver_RescueDowned does).
        // Then:  it returns true.
        [HospitalTest("Rescue1: a player colonist may rescue a downed registered patient without a forced order")]
        public static void ColonistCanRescuePatient(TestContext ctx)
        {
            var colonist = VanillaCompatTests.Colonist(ctx);
            var patient = DownedPatient(ctx);
            if (GenAI.EnemyIsNear(patient, 25f)) return;
            Assert.True(HealthAIUtility.CanRescueNow(colonist, patient, false), "colonist cannot rescue the downed patient");
        }

        // Given: a colonist, a downed visitor that is NOT registered, a downed registered patient and a rescuer from a hostile non-player faction.
        // When:  CanRescueNow runs without force.
        // Then:  the non-patient stays false (vanilla) and a non-player rescuer may not rescue the patient.
        [HospitalTest("Rescue2: CanRescueNow stays false for downed non-patient guests and for non-player rescuers")]
        public static void CanRescueNowUnchangedForOthers(TestContext ctx)
        {
            var colonist = VanillaCompatTests.Colonist(ctx);
            var guest = VanillaCompatTests.Visitor(ctx, false);
            Down(guest);
            Assert.False(guest.IsPatient(out _), "precondition: guest is registered");
            Assert.False(HealthAIUtility.CanRescueNow(colonist, guest, false), "downed non-patient visitor became rescuable");

            var patient = DownedPatient(ctx);
            var other = VanillaCompatTests.Visitor(ctx, true);
            Assert.True(other.Faction != patient.Faction, "precondition: rescuer shares the patient's faction");
            Assert.False(other.Faction.IsPlayer, "precondition: rescuer is a player pawn");
            Assert.False(HealthAIUtility.CanRescueNow(other, patient, false), "a non-player pawn can rescue a patient of another faction");
        }

        // ---------- WorkGiver_RescueDowned ----------

        // Given: a colonist and a registered downed patient lying out of bed.
        // When:  WorkGiver_RescueDowned.ShouldSkip is evaluated for the colonist.
        // Then:  it is false (the work giver is not skipped).
        [HospitalTest("Rescue3: WorkGiver_RescueDowned.ShouldSkip is false while a downed patient is out of bed")]
        public static void ShouldSkipFalseForDownedPatient(TestContext ctx)
        {
            var colonist = VanillaCompatTests.Colonist(ctx);
            DownedPatient(ctx);
            Assert.False(RescueGiver().ShouldSkip(colonist, false), "work giver is skipped although a downed patient is out of bed");
        }

        // Given: a colonist, a downed registered patient and two hospital beds.
        // When:  DoctorRescue HasJobOnThing / JobOnThing run for the colonist and the patient.
        // Then:  a Rescue job targets the patient (A) and the bed SelectBed picks (B).
        [HospitalTest("Rescue4: Doctor rescue job carries the downed patient to the need-best hospital bed")]
        public static void WorkGiverJobTargetsBestBed(TestContext ctx)
        {
            MakeHospitalBeds(ctx);
            var colonist = VanillaCompatTests.Colonist(ctx);
            var patient = DownedPatient(ctx);
            if (GenAI.EnemyIsNear(patient, 25f)) return;
            var giver = RescueGiver();

            var expected = ExpectedBed(patient, colonist);
            Assert.True(giver.HasJobOnThing(colonist, patient, false), "no rescue job offered for the downed patient");
            var job = giver.JobOnThing(colonist, patient, false);
            Assert.NotNull(job, "JobOnThing returned null");
            Assert.True(job.def == JobDefOf.Rescue, "job is " + job.def.defName + ", expected Rescue");
            Assert.True(job.targetA.Thing == patient, "job target A is not the patient");
            Assert.True(job.targetB.Thing == expected, "job target B is " + (job.targetB.Thing?.ThingID ?? "null") + ", expected " + expected.ThingID);
        }

        // ---------- JobGiver_RescueNearby (animals) ----------

        // Given: a player-owned animal that learned Rescue next to a downed registered patient, and two hospital beds.
        // When:  JobGiver_RescueNearby.TryGiveJob runs for the animal (via reflection; the think tree needs a running game).
        // Then:  a Rescue job targets the patient and the bed SelectBed picks.
        [HospitalTest("Rescue5: a Rescue-trained animal gets a job to carry a downed patient to the need-best hospital bed")]
        public static void AnimalRescuesPatient(TestContext ctx)
        {
            MakeHospitalBeds(ctx);
            var patient = DownedPatient(ctx);
            if (GenAI.EnemyIsNear(patient, 25f)) return;

            var kind = DefDatabase<PawnKindDef>.GetNamedSilentFail("Husky");
            var rescue = DefDatabase<TrainableDef>.GetNamedSilentFail("Rescue");
            Assert.NotNull(kind, "animal kind Husky missing");
            Assert.NotNull(rescue, "trainable Rescue missing");
            var animal = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, Faction.OfPlayer, PawnGenerationContext.NonPlayer, -1, forceGenerateNewPawn: true));
            ctx.Track(animal);
            animal.training.Train(rescue, null, true);
            Assert.True(animal.training.HasLearned(rescue), "precondition: animal did not learn Rescue");
            GenSpawn.Spawn(animal, CellFinder.RandomClosewalkCellNear(patient.Position, patient.Map, 4), patient.Map);

            var expected = ExpectedBed(patient, animal);
            var giver = new JobGiver_RescueNearby();
            typeof(JobGiver_RescueNearby).GetField("radius", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(giver, 75f);
            var tryGive = typeof(JobGiver_RescueNearby).GetMethod("TryGiveJob", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(tryGive, "JobGiver_RescueNearby.TryGiveJob not found");
            var job = (Job)tryGive.Invoke(giver, new object[] { animal });
            Assert.NotNull(job, "the animal got no rescue job");
            Assert.True(job.def == JobDefOf.Rescue, "job is " + job.def.defName + ", expected Rescue");
            Assert.True(job.targetA.Thing == patient, "job target A is not the patient (another downed pawn on the map may be closer)");
            Assert.True(job.targetB.Thing == expected, "job target B is " + (job.targetB.Thing?.ThingID ?? "null") + ", expected " + expected.ThingID);
        }
    }
}

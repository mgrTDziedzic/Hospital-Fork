using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hospital;
using Hospital.Compat;
using Hospital.Utilities;
using RimWorld;
using Verse;

namespace HospitalTests
{
    // Default surgeries (Hospital Policies): bills added to arriving patients, behind the Administer bills and before
    // the main surgery (DefaultSurgeryUtility.AddDefaultSurgeries). Tests call it for ONE test pawn.
    // They need a colonist with the Medicine skill and the ingredients for ExciseCarcinoma in the test save.
    public static class DefaultSurgeryTests
    {
        private const string ExciseName = "ExciseCarcinoma";
        private const string CarcinomaName = "Carcinoma";

        private static HospitalMapComponent Hospital(TestContext ctx, params RecipeDef[] defaults)
        {
            var hospital = ctx.Map.GetComponent<HospitalMapComponent>();
            Assert.NotNull(hospital, "map has no HospitalMapComponent");
            var saved = hospital.DefaultSurgeries;
            var savedAll = hospital.DrugsAllPatients;
            bool savedTeetotal = hospital.DrugsAllTeetotal;
            ctx.OnCleanup(() => { hospital.DefaultSurgeries = saved; hospital.DrugsAllPatients = savedAll; hospital.DrugsAllTeetotal = savedTeetotal; });
            hospital.DefaultSurgeries = new List<RecipeDef>(defaults);
            return hospital;
        }

        private static RecipeDef Excise()
        {
            var recipe = DefDatabase<RecipeDef>.GetNamedSilentFail(ExciseName);
            Assert.NotNull(recipe, "RecipeDef " + ExciseName + " not found");
            return recipe;
        }

        private static void AddCarcinoma(Pawn pawn, BodyPartDef partDef)
        {
            var def = DefDatabase<HediffDef>.GetNamedSilentFail(CarcinomaName);
            Assert.NotNull(def, "HediffDef " + CarcinomaName + " not found");
            var part = pawn.RaceProps.body.GetPartsWithDef(partDef).First();
            pawn.health.AddHediff(HediffMaker.MakeHediff(def, pawn, part), part);
        }

        private static Pawn Patient(TestContext ctx)
        {
            var pawn = HospitalRegressionTests.MakePawn(ctx, Faction.OfPlayer, true);
            Assert.True(pawn.Spawned, "test pawn not spawned");
            pawn.story.traits.allTraits.Clear();
            return pawn;
        }

        private static void RequireColonyCanDo(TestContext ctx, RecipeDef recipe)
        {
            Assert.Equal(SurgeryUtility.SurgeryFilter.None, SurgeryUtility.MapStageRejection(ctx.Map, recipe),
                "precondition: a colonist with the skill and the ingredients for " + recipe.defName + " must exist in the test save");
        }

        private static List<Bill_Medical> Bills(Pawn pawn) => pawn.health.surgeryBills.Bills.OfType<Bill_Medical>().ToList();

        // Given: ExciseCarcinoma is a default surgery; one pawn has Carcinoma, another is healthy.
        // When:  default surgeries are added to both.
        // Then:  the pawn with Carcinoma gets one Excise bill on the carcinoma part; the healthy pawn gets none.
        [HospitalTest("DefSurg1: a default surgery is added only to a patient that has the condition")]
        public static void AddedOnlyWhenApplicable(TestContext ctx)
        {
            var recipe = Excise();
            RequireColonyCanDo(ctx, recipe);
            var hospital = Hospital(ctx, recipe);
            var sick = Patient(ctx);
            AddCarcinoma(sick, BodyPartDefOf.Torso);
            var healthy = Patient(ctx);

            Assert.Equal(1, DefaultSurgeryUtility.AddDefaultSurgeries(sick, null, hospital), "bills added to the sick pawn");
            var bills = Bills(sick);
            Assert.Equal(1, bills.Count, "bills on the sick pawn");
            Assert.True(bills[0].recipe == recipe && bills[0].Part?.def == BodyPartDefOf.Torso, "bill is Excise on the torso");
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(healthy, null, hospital), "bills added to the healthy pawn");
            Assert.Equal(0, healthy.health.surgeryBills.Count, "bills on the healthy pawn");
        }

        // Given: a wounded registered patient with an Administer bill (first) and a main surgery bill; Excise is a default; the patient has Carcinoma.
        // When:  default surgeries are added; then a drug policy schedules another drug (DrugUtility.ScheduleFor).
        // Then:  order is [administer, default, main]; the new drug bill goes to the very front.
        [HospitalTest("DefSurg2: default bills go behind Administer bills and before the main surgery; later drug bills stay in front")]
        public static void BillOrder(TestContext ctx)
        {
            var recipe = Excise();
            RequireColonyCanDo(ctx, recipe);
            var hospital = Hospital(ctx, recipe);
            var tea = DefDatabase<ThingDef>.GetNamedSilentFail("PsychiteTea");
            var beer = DefDatabase<ThingDef>.GetNamedSilentFail("Beer");
            Assert.NotNull(tea, "ThingDef PsychiteTea not found");
            Assert.NotNull(beer, "ThingDef Beer not found");
            var adminTea = DrugUtility.AdministerRecipeFor(tea);
            var adminBeer = DrugUtility.AdministerRecipeFor(beer);
            Assert.NotNull(adminTea, "no Administer recipe for PsychiteTea");
            Assert.NotNull(adminBeer, "no Administer recipe for Beer");
            var main = DefDatabase<RecipeDef>.GetNamedSilentFail("InstallPegLeg");
            Assert.NotNull(main, "RecipeDef InstallPegLeg not found");

            var pawn = Patient(ctx);
            var cut = HediffMaker.MakeHediff(HediffDefOf.Cut, pawn, pawn.RaceProps.body.GetPartsWithDef(BodyPartDefOf.Torso).First());
            cut.Severity = 2f;
            pawn.health.AddHediff(cut, cut.Part);
            AddCarcinoma(pawn, DefDatabase<BodyPartDef>.GetNamed("Liver"));
            var data = new PatientData(Find.TickManager.TicksGame, 0f, 0.5f, PatientType.Wounds);
            hospital.Patients.Add(pawn, data);
            ctx.OnCleanup(() => hospital.Patients.Remove(pawn));

            var leg = pawn.RaceProps.body.GetPartsWithDef(BodyPartDefOf.Leg).First();
            SurgeryUtility.CreatePatientBill(pawn, main, leg);
            var admin = SurgeryUtility.CreatePatientBill(pawn, adminTea, null);
            pawn.health.surgeryBills.Bills.Remove(admin);
            pawn.health.surgeryBills.Bills.Insert(0, admin);

            Assert.Equal(1, DefaultSurgeryUtility.AddDefaultSurgeries(pawn, data, hospital), "default bills added");
            var order = pawn.health.surgeryBills.Bills.Select(b => b.recipe).ToList();
            Assert.Equal(3, order.Count, "bill count");
            Assert.True(order[0] == adminTea && order[1] == recipe && order[2] == main,
                "order is [administer, default, main], got " + string.Join(", ", order.Select(r => r.defName)));

            var policy = Current.Game.drugPolicyDatabase.MakeNewDrugPolicy();
            ctx.OnCleanup(() => Current.Game.drugPolicyDatabase.TryDelete(policy));
            for (int i = 0; i < policy.Count; i++) policy[i].allowScheduled = false;
            var entry = policy[beer];
            entry.allowScheduled = true; entry.daysFrequency = 1f; entry.onlyIfMoodBelow = 1f; entry.onlyIfJoyBelow = 1f;
            hospital.DrugsAllPatients = policy;
            hospital.DrugsAllTeetotal = true; // the test pawn has no traits, but do not depend on it
            Assert.True(DrugUtility.ScheduleFor(hospital, pawn, data, Find.TickManager.TicksGame) >= 1, "precondition: a drug bill was scheduled");
            Assert.True(pawn.health.surgeryBills.Bills[0].recipe == adminBeer, "the new drug bill is first");
            Assert.True(pawn.health.surgeryBills.Bills.Any(b => b.recipe == recipe), "default bill still present");
        }

        // Given: Excise is a default and the pawn has Carcinoma, but nobody can do the surgery (skill requirement raised) or the ingredients are missing.
        // When:  default surgeries are added.
        // Then:  no bill is added in either case.
        [HospitalTest("DefSurg3: a default surgery is skipped when no colonist has the skill or the ingredients are missing")]
        public static void SkippedWithoutSkillOrIngredients(TestContext ctx)
        {
            var recipe = Excise();
            RequireColonyCanDo(ctx, recipe);
            var hospital = Hospital(ctx, recipe);
            var pawn = Patient(ctx);
            AddCarcinoma(pawn, BodyPartDefOf.Torso);

            var oldSkills = recipe.skillRequirements;
            ctx.OnCleanup(() => recipe.skillRequirements = oldSkills);
            recipe.skillRequirements = new List<SkillRequirement> { new SkillRequirement { skill = SkillDefOf.Medicine, minLevel = 21 } };
            Assert.Equal(SurgeryUtility.SurgeryFilter.Skill, SurgeryUtility.MapStageRejection(ctx.Map, recipe), "precondition: skill requirement now impossible");
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(pawn, null, hospital), "bills without skill");
            recipe.skillRequirements = oldSkills;
            RequireColonyCanDo(ctx, recipe);

            var oldIngredients = recipe.ingredients;
            ctx.OnCleanup(() => recipe.ingredients = oldIngredients);
            // PotentiallyMissingIngredients only looks for ANY matching thing on the map (not the count), so the extra
            // ingredient must be an item that has no thing on this map at all.
            var absent = DefDatabase<ThingDef>.AllDefs.FirstOrDefault(d => d.category == ThingCategory.Item && d.EverHaulable
                && !d.IsCorpse && !d.thingCategories.NullOrEmpty() && ctx.Map.listerThings.ThingsOfDef(d).Count == 0);
            Assert.NotNull(absent, "precondition: no item def without a thing on the test map found");
            var impossible = new IngredientCount();
            impossible.filter.SetAllow(absent, true);
            impossible.SetBaseCount(1f);
            recipe.ingredients = new List<IngredientCount>(oldIngredients) { impossible };
            Assert.Equal(SurgeryUtility.SurgeryFilter.Ingredients, SurgeryUtility.MapStageRejection(ctx.Map, recipe), "precondition: ingredients now missing");
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(pawn, null, hospital), "bills without ingredients");
            Assert.Equal(0, pawn.health.surgeryBills.Count, "no bill on the pawn");
        }

        // Given: Excise is a default; (a) the pawn already has the same Excise bill on the same part (the main cure); (b) a pawn has Carcinoma on four parts; (c) the same with 8 other bills already on the pawn.
        // When:  default surgeries are added (twice for b and c).
        // Then:  (a) no duplicate bill; (b) 4 Excise bills (no cap per recipe), the second call adds nothing; (c) 2 bills are added, the total is exactly MaxTotalBillsForDefaults (10), the second call adds nothing.
        [HospitalTest("DefSurg4: no duplicate of the main cure bill; defaults stop at 10 bills in total")]
        public static void NoDuplicateAndCap(TestContext ctx)
        {
            var recipe = Excise();
            RequireColonyCanDo(ctx, recipe);
            var hospital = Hospital(ctx, recipe);

            var cured = Patient(ctx);
            AddCarcinoma(cured, BodyPartDefOf.Torso);
            SurgeryUtility.CreatePatientBill(cured, recipe, cured.RaceProps.body.GetPartsWithDef(BodyPartDefOf.Torso).First());
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(cured, null, hospital), "bills added next to the main cure");
            Assert.Equal(1, cured.health.surgeryBills.Count, "still one bill");

            var partDefs = new[] { BodyPartDefOf.Torso, DefDatabase<BodyPartDef>.GetNamed("Liver"), DefDatabase<BodyPartDef>.GetNamed("Stomach"), BodyPartDefOf.Heart };
            var many = Patient(ctx);
            foreach (var def in partDefs) AddCarcinoma(many, def);
            Assert.Equal(4, DefaultSurgeryUtility.AddDefaultSurgeries(many, null, hospital), "bills added (no cap per recipe)");
            Assert.Equal(4, many.health.surgeryBills.Count, "4 bills");
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(many, null, hospital), "second call adds nothing");
            Assert.Equal(4, many.health.surgeryBills.Count, "still 4 bills");

            // Excise offers only a few parts, so fill the stack with other bills to reach the total cap.
            var filler = DefDatabase<RecipeDef>.AllDefs.First(r => r != recipe && r.IsSurgery);
            var full = Patient(ctx);
            for (int i = 0; i < DefaultSurgeryUtility.MaxTotalBillsForDefaults - 2; i++) SurgeryUtility.CreatePatientBill(full, filler, null);
            foreach (var def in partDefs) AddCarcinoma(full, def);
            Assert.Equal(2, DefaultSurgeryUtility.AddDefaultSurgeries(full, null, hospital), "bills added up to the total cap");
            Assert.Equal(DefaultSurgeryUtility.MaxTotalBillsForDefaults, full.health.surgeryBills.Count, "total is the cap");
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(full, null, hospital), "second call adds nothing");
            Assert.Equal(DefaultSurgeryUtility.MaxTotalBillsForDefaults, full.health.surgeryBills.Count, "still the cap");
        }

        // Given: the candidate list of default surgeries.
        // When:  it is inspected.
        // Then:  it holds ExciseCarcinoma; it holds no install recipe, no "remove" recipe, no aggression cure, no recipe that adds a hediff, and never FullReconstruction.
        [HospitalTest("DefSurg5: candidates are treatments only (no installs, Remove*, aggression cures, FullReconstruction)")]
        public static void CandidateList(TestContext ctx)
        {
            var list = DefaultSurgeryUtility.CandidateDefaultSurgeries().ToList();
            Assert.True(list.Contains(Excise()), "ExciseCarcinoma is a candidate");
            Assert.True(list.All(r => r.workerClass != typeof(Recipe_InstallArtificialBodyPart) && r.workerClass != typeof(Recipe_InstallNaturalBodyPart)), "no install recipes");
            Assert.True(list.All(r => !r.defName.ToLower().Contains("remove")), "no Remove* recipes");
            Assert.True(list.All(r => !SurgeryUtility.IsAggressionSurgery(r)), "no aggression cures");
            Assert.True(list.All(r => r.addsHediff == null), "no recipe adds a hediff");
            Assert.True(list.All(r => r.defName != ModDefFilters.FullReconstructionDefName), "no FullReconstruction");
            Assert.True(list.Distinct().Count() == list.Count, "no duplicates");
        }

        // Given: a map component with two default surgeries, saved to a temp file with the Scribe and loaded back; then a null entry is put in the list.
        // When:  EnsureValidSettings runs (as on load).
        // Then:  the saved list loads in the same order; a null entry is dropped; a missing list becomes an empty one.
        [HospitalTest("DefSurg6: the default list survives a Scribe round trip; null entries are dropped")]
        public static void ScribeRoundTrip(TestContext ctx)
        {
            var excise = Excise();
            // Any second recipe will do: the round trip only stores defs (Core alone may have a single treatment candidate).
            var other = DefDatabase<RecipeDef>.AllDefs.First(r => r != excise);
            var comp = new HospitalMapComponent(ctx.Map);
            comp.DefaultSurgeries = new List<RecipeDef> { excise, other };

            string path = Path.Combine(Path.GetTempPath(), "hospital_defsurg_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                Scribe.saver.InitSaving(path, "root");
                try
                {
                    Scribe_Deep.Look(ref comp, "comp", ctx.Map);
                    Scribe.saver.FinalizeSaving();
                }
                catch { Scribe.saver.ForceStop(); throw; }

                HospitalMapComponent loaded = null;
                Scribe.loader.InitLoading(path);
                try
                {
                    Scribe_Deep.Look(ref loaded, "comp", ctx.Map);
                    Scribe.loader.FinalizeLoading();
                }
                catch { Scribe.loader.ForceStop(); throw; }

                Assert.NotNull(loaded, "component not loaded");
                Assert.Equal(2, loaded.DefaultSurgeries.Count, "loaded entries");
                Assert.True(loaded.DefaultSurgeries[0] == excise && loaded.DefaultSurgeries[1] == other, "entries and order kept");

                loaded.DefaultSurgeries.Add(null);
                loaded.EnsureValidSettings();
                Assert.Equal(2, loaded.DefaultSurgeries.Count, "null entry dropped");
                loaded.DefaultSurgeries = null;
                loaded.EnsureValidSettings();
                Assert.NotNull(loaded.DefaultSurgeries, "missing list replaced");
                Assert.Equal(0, loaded.DefaultSurgeries.Count, "missing list is empty");
            }
            finally
            {
                try { File.Delete(path); } catch { }
            }
        }

        // Given: Reconstructive Surgery loaded; ReviseScar is a default; a pawn has a permanent Cut on the torso (an outside part).
        // When:  default surgeries are added; the surgery filters are checked for FullReconstruction.
        // Then:  one ReviseScar bill is on the torso; ReviseScar is a candidate; FullReconstruction is neither a default candidate nor in the random surgery list.
        [HospitalTest("DefSurg7: Reconstructive Surgery - ReviseScar default gets a bill on a scarred part; FullReconstruction is never used", RequiresMod = SupportedMods.ReconstructiveSurgery)]
        public static void ReconstructiveSurgeryScar(TestContext ctx)
        {
            var revise = DefDatabase<RecipeDef>.GetNamedSilentFail("ReviseScar");
            Assert.NotNull(revise, "RecipeDef ReviseScar not found");
            Assert.True(ReconstructiveSurgeryCompat.TreatmentRecipes.Contains(revise), "ReviseScar is registered as a treatment");
            Assert.True(DefaultSurgeryUtility.CandidateDefaultSurgeries().Contains(revise), "ReviseScar is a candidate");
            RequireColonyCanDo(ctx, revise);
            var hospital = Hospital(ctx, revise);

            var pawn = Patient(ctx);
            var part = pawn.RaceProps.body.GetPartsWithDef(BodyPartDefOf.Torso).First();
            var cut = (Hediff_Injury)HediffMaker.MakeHediff(HediffDefOf.Cut, pawn, part);
            cut.Severity = 2f;
            pawn.health.AddHediff(cut, part);
            var permanent = cut.TryGetComp<HediffComp_GetsPermanent>();
            Assert.NotNull(permanent, "Cut has no GetsPermanent comp");
            permanent.IsPermanent = true;

            Assert.Equal(1, DefaultSurgeryUtility.AddDefaultSurgeries(pawn, null, hospital), "bills added");
            var bills = Bills(pawn);
            Assert.True(bills.Count == 1 && bills[0].recipe == revise && bills[0].Part == part, "ReviseScar bill on the torso");

            var full = DefDatabase<RecipeDef>.GetNamedSilentFail(ModDefFilters.FullReconstructionDefName);
            Assert.NotNull(full, "RecipeDef FullReconstruction not found");
            Assert.False(DefaultSurgeryUtility.CandidateDefaultSurgeries().Contains(full), "FullReconstruction is not a default candidate");
            Assert.False(SurgeryUtility.CandidateSurgeries(true).Contains(full), "FullReconstruction is not in the random surgery list");
            Assert.True(ModDefFilters.IsExcludedSurgery(full), "FullReconstruction is excluded");
        }
    }
}

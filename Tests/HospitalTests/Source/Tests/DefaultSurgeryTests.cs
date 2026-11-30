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
            var research = recipe.researchPrerequisite;
            Assert.True(recipe.AvailableNow, "precondition: " + recipe.defName + " is not available now"
                + (research != null && !research.IsFinished ? " (research " + research.defName + " is not finished: " + research.ProgressReal + "/" + research.baseCost + ")" : ""));
            Assert.Equal(SurgeryUtility.SurgeryFilter.None, SurgeryUtility.MapStageRejection(ctx.Map, recipe),
                "precondition: a colonist with the skill and the ingredients for " + recipe.defName + " must exist in the test save");
        }

        // Names the first check that stopped a default surgery (same checks as AddDefaultSurgeries).
        private static string Why(Pawn pawn, HospitalMapComponent hospital, RecipeDef recipe)
        {
            return recipe.defName + " rejected by " + DefaultSurgeryUtility.RejectionReason(pawn, hospital, recipe);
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
        // Then:  it holds ExciseCarcinoma; it holds no install recipe (recipes registered by PlasteelCompat excepted), no "remove" recipe, no aggression cure, no recipe that adds a hediff, and never FullReconstruction.
        [HospitalTest("DefSurg5: candidates are treatments only (no installs, Remove*, aggression cures, FullReconstruction)")]
        public static void CandidateList(TestContext ctx)
        {
            var list = DefaultSurgeryUtility.CandidateDefaultSurgeries().ToList();
            Assert.True(list.Contains(Excise()), "ExciseCarcinoma is a candidate");
            // Plasteel's beauty workers derive from Recipe_InstallArtificialBodyPart; compat-registered recipes are the only exception.
            var compat = PlasteelCompat.ElectiveRecipes;
            Assert.True(list.All(r => compat.Contains(r) || (r.workerClass != typeof(Recipe_InstallArtificialBodyPart) && r.workerClass != typeof(Recipe_InstallNaturalBodyPart))), "no install recipes");
            Assert.True(list.All(r => !r.defName.ToLower().Contains("remove")), "no Remove* recipes");
            Assert.True(list.All(r => !SurgeryUtility.IsAggressionSurgery(r)), "no aggression cures");
            Assert.True(list.All(r => compat.Contains(r) || r.addsHediff == null), "no recipe adds a hediff");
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
            ctx.ClearDefaultPolicies();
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

        // ---------- ingredient quantity ----------

        private static IngredientCount FirstIngredient(RecipeDef recipe)
        {
            Assert.True(!recipe.ingredients.NullOrEmpty(), recipe.defName + " has no ingredients");
            return recipe.ingredients[0];
        }

        // Given: Excise is a default and a pawn has Carcinoma; the first ingredient count is raised above what the map holds of it.
        // When:  default surgeries are added; then the count is restored and they are added again.
        // Then:  no bill with too little stock (HasEnoughStock is false too); one bill after the restore.
        [HospitalTest("DefSurg8: a default surgery is skipped when the stock is below the needed count")]
        public static void QuantityBelowStock(TestContext ctx)
        {
            var recipe = Excise();
            RequireColonyCanDo(ctx, recipe);
            var hospital = Hospital(ctx, recipe);
            var ingredient = FirstIngredient(recipe);
            int stock = DefaultSurgeryUtility.CountStock(DefaultSurgeryUtility.StockThings(ctx.Map), ingredient, recipe);
            Assert.True(stock >= 1, "precondition: the map holds the first ingredient of " + recipe.defName);
            float old = ingredient.GetBaseCount();
            ctx.OnCleanup(() => ingredient.SetBaseCount(old));

            var pawn = Patient(ctx);
            AddCarcinoma(pawn, BodyPartDefOf.Torso);
            ingredient.SetBaseCount(stock + 1);
            Assert.Equal(SurgeryUtility.SurgeryFilter.None, SurgeryUtility.MapStageRejection(ctx.Map, recipe), "precondition: vanilla check still passes (it does not count)");
            Assert.False(DefaultSurgeryUtility.HasEnoughStock(DefaultSurgeryUtility.StockThings(ctx.Map), recipe, new List<RecipeDef>()), "HasEnoughStock with too little stock");
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(pawn, null, hospital), "bills added with too little stock");

            ingredient.SetBaseCount(old);
            Assert.Equal(1, DefaultSurgeryUtility.AddDefaultSurgeries(pawn, null, hospital), "bills added with enough stock");
        }

        // Given: stock covers one Excise bill but not two (count = stock / 2 + 1); a registered patient already has an Excise bill; another pawn has Carcinoma.
        // When:  default surgeries are added to the second pawn; then the first patient is dismissed and it is repeated.
        // Then:  no bill while the other patient's bill is queued; one bill once that patient is dismissed (not active).
        [HospitalTest("DefSurg9: bills queued on another active patient count against the stock")]
        public static void QuantityCountsOtherPatients(TestContext ctx)
        {
            var recipe = Excise();
            RequireColonyCanDo(ctx, recipe);
            var hospital = Hospital(ctx, recipe);
            var ingredient = FirstIngredient(recipe);
            int stock = DefaultSurgeryUtility.CountStock(DefaultSurgeryUtility.StockThings(ctx.Map), ingredient, recipe);
            Assert.True(stock >= 1, "precondition: the map holds the first ingredient of " + recipe.defName);
            float old = ingredient.GetBaseCount();
            ctx.OnCleanup(() => ingredient.SetBaseCount(old));
            ingredient.SetBaseCount(stock / 2 + 1);

            var first = Patient(ctx);
            var data = new PatientData(Find.TickManager.TicksGame, 0f, 0.5f, PatientType.Wounds);
            hospital.Patients.Add(first, data);
            ctx.OnCleanup(() => hospital.Patients.Remove(first));
            SurgeryUtility.CreatePatientBill(first, recipe, first.RaceProps.body.GetPartsWithDef(BodyPartDefOf.Torso).First());

            var second = Patient(ctx);
            AddCarcinoma(second, BodyPartDefOf.Torso);
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(second, null, hospital), "bills added while the other patient's bill is queued");
            data.Dismissed = true;
            Assert.Equal(1, DefaultSurgeryUtility.AddDefaultSurgeries(second, null, hospital), "bills added once the other patient is dismissed");
        }

        // ---------- Plasteel Surgery electives ----------

        private static RecipeDef Plasteel(string defName)
        {
            var recipe = DefDatabase<RecipeDef>.GetNamedSilentFail(defName);
            Assert.NotNull(recipe, "RecipeDef " + defName + " not found");
            Assert.True(PlasteelCompat.ElectiveRecipes.Contains(recipe), defName + " is registered by PlasteelCompat");
            Assert.True(DefaultSurgeryUtility.CandidateDefaultSurgeries().Contains(recipe), defName + " is a candidate");
            return recipe;
        }

        private static void SetTrait(Pawn pawn, string traitName, int degree)
        {
            var def = DefDatabase<TraitDef>.GetNamedSilentFail(traitName);
            Assert.NotNull(def, "TraitDef " + traitName + " not found");
            pawn.story.traits.allTraits.RemoveAll(t => t.def == def);
            if (degree != 0) pawn.story.traits.allTraits.Add(new Trait(def, degree));
        }

        // Given: Plasteel Surgery loaded (research is marked finished for the test and restored); the three Increase Beauty recipes are defaults; pawns have Beauty -2, -1, 0, +1, +2.
        // When:  default surgeries are added to each.
        // Then:  -2 gets Adv, -1 gets Basic, 0 gets Mid, +1 gets Adv, +2 gets nothing; the Beauty trait is not changed.
        [HospitalTest("DefSurg10: Plasteel Increase Beauty defaults match the current Beauty degree and never change it", RequiresMod = SupportedMods.PlasteelSurgery)]
        public static void PlasteelBeauty(TestContext ctx)
        {
            var basic = Plasteel("PS_IncreaseBeautyBasic");
            var mid = Plasteel("PS_IncreaseBeautyMid");
            var adv = Plasteel("PS_IncreaseBeautyAdv");
            foreach (var r in new[] { basic, mid, adv }) { TestResearch.EnsureFinished(ctx, r); RequireColonyCanDo(ctx, r); }
            var hospital = Hospital(ctx, basic, mid, adv);
            var expected = new Dictionary<int, RecipeDef> { { -2, adv }, { -1, basic }, { 0, mid }, { 1, adv }, { 2, null } };
            foreach (var pair in expected)
            {
                var pawn = Patient(ctx);
                SetTrait(pawn, "Beauty", pair.Key);
                int added = DefaultSurgeryUtility.AddDefaultSurgeries(pawn, null, hospital);
                var bills = Bills(pawn);
                if (pair.Value == null)
                    Assert.True(added == 0 && bills.Count == 0, "Beauty +2: no bill, got " + string.Join(", ", bills.Select(b => b.recipe.defName)));
                else
                    Assert.True(added == 1 && bills.Count == 1 && bills[0].recipe == pair.Value,
                        "Beauty " + pair.Key + ": expected " + pair.Value.defName + ", got " + string.Join(", ", bills.Select(b => b.recipe.defName))
                        + " (" + Why(pawn, hospital, pair.Value) + ")");
                var beauty = pawn.story.traits.allTraits.FirstOrDefault(t => t.def.defName == "Beauty");
                Assert.Equal(pair.Key, beauty?.Degree ?? 0, "Beauty degree after defaults");
            }
        }

        // Given: Plasteel Surgery loaded; Boost Immunity is a default; pawns have no Immunity trait, Immunity -1, Immunity +1.
        // When:  default surgeries are added to each.
        // Then:  the first two get one bill; the +1 pawn gets none.
        [HospitalTest("DefSurg11: Plasteel Boost Immunity default is added for no trait and Immunity -1, not for +1", RequiresMod = SupportedMods.PlasteelSurgery)]
        public static void PlasteelImmunity(TestContext ctx)
        {
            var boost = Plasteel("PS_Recipes_Surgery_ImmunityBoost");
            TestResearch.EnsureFinished(ctx, boost);
            RequireColonyCanDo(ctx, boost);
            var hospital = Hospital(ctx, boost);
            foreach (var pair in new[] { (0, 1), (-1, 1), (1, 0) })
            {
                var pawn = Patient(ctx);
                SetTrait(pawn, "Immunity", pair.Item1);
                Assert.Equal(pair.Item2, DefaultSurgeryUtility.AddDefaultSurgeries(pawn, null, hospital), "bills added with Immunity " + pair.Item1 + " (" + Why(pawn, hospital, boost) + ")");
                Assert.Equal(pair.Item2, pawn.health.surgeryBills.Count, "bill count with Immunity " + pair.Item1);
            }
        }

        // Given: Plasteel Surgery loaded; Laryngoplasty and Increase Beauty Basic are defaults; pawns have no voice trait, Annoying voice, Creepy breathing; one with a trait and a main Laryngoplasty bill; one with Beauty -1 and a main Increase Beauty Basic bill.
        // When:  default surgeries are added to each.
        // Then:  no bill and no new trait without a trait; one bill for each trait; no duplicate next to the main Laryngoplasty bill or the main Increase Beauty bill.
        [HospitalTest("DefSurg12: Plasteel Laryngoplasty default needs the trait already; no duplicate next to a main surgery", RequiresMod = SupportedMods.PlasteelSurgery)]
        public static void PlasteelLaryngoplastyAndDuplicates(TestContext ctx)
        {
            var laryn = Plasteel("PS_Recipes_Surgery_Laryngoplasty");
            var basic = Plasteel("PS_IncreaseBeautyBasic");
            TestResearch.EnsureFinished(ctx, laryn);
            TestResearch.EnsureFinished(ctx, basic);
            RequireColonyCanDo(ctx, laryn);
            RequireColonyCanDo(ctx, basic);
            var hospital = Hospital(ctx, laryn, basic);

            var none = Patient(ctx);
            SetTrait(none, "Beauty", 2);
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(none, null, hospital), "bills added without a voice trait");
            Assert.False(none.story.traits.allTraits.Any(t => t.def == TraitDefOf.AnnoyingVoice || t.def == TraitDefOf.CreepyBreathing), "no trait was added");

            foreach (var trait in new[] { TraitDefOf.AnnoyingVoice, TraitDefOf.CreepyBreathing })
            {
                var pawn = Patient(ctx);
                SetTrait(pawn, "Beauty", 2);
                pawn.story.traits.allTraits.Add(new Trait(trait, trait.degreeDatas[0].degree));
                Assert.Equal(1, DefaultSurgeryUtility.AddDefaultSurgeries(pawn, null, hospital), "bills added with " + trait.defName + " (" + Why(pawn, hospital, laryn) + ")");
                Assert.True(Bills(pawn).Single().recipe == laryn, "the bill is Laryngoplasty");
            }

            var main = Patient(ctx);
            SetTrait(main, "Beauty", 2);
            main.story.traits.allTraits.Add(new Trait(TraitDefOf.AnnoyingVoice, TraitDefOf.AnnoyingVoice.degreeDatas[0].degree));
            var part = laryn.Worker.GetPartsToApplyOn(main, laryn).First();
            SurgeryUtility.CreatePatientBill(main, laryn, part);
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(main, null, hospital), "bills added next to the main Laryngoplasty");
            Assert.Equal(1, main.health.surgeryBills.Count, "still one bill");

            var beauty = Patient(ctx);
            SetTrait(beauty, "Beauty", -1);
            var beautyPart = basic.Worker.GetPartsToApplyOn(beauty, basic).First();
            SurgeryUtility.CreatePatientBill(beauty, basic, beautyPart);
            Assert.Equal(0, DefaultSurgeryUtility.AddDefaultSurgeries(beauty, null, hospital), "bills added next to the main Increase Beauty");
            Assert.Equal(1, beauty.health.surgeryBills.Count, "still one bill");
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hospital;
using Hospital.Utilities;
using RimWorld;
using Verse;

namespace HospitalTests
{
    // Generated wound, disease and surgery backstories (BackstoryUtility, RulePackDefs Hospital_WoundBackstory / Hospital_DiseaseBackstory / Hospital_SurgeryBackstory).
    public static class BackstoryTests
    {
        private static HediffDef Def(string defName)
        {
            var def = DefDatabase<HediffDef>.GetNamedSilentFail(defName);
            Assert.NotNull(def, "HediffDef " + defName + " not found");
            return def;
        }

        private static Pawn TestPawn(TestContext ctx)
        {
            var pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer));
            return ctx.Track(pawn);
        }

        // Given: lists of (injury def, severity) pairs.
        // When:  BackstoryUtility.Classify runs on them.
        // Then:  the category with the largest severity sum wins; gunshots, burns, crush/bruise/crack (Blunt) and cut/stab/scratch/bite (Sharp) map as planned; no injuries or unknown defs give Generic.
        [HospitalTest("Story1: Classify picks the wound category with the largest severity sum, Generic when there is none")]
        public static void ClassifyPure(TestContext ctx)
        {
            var gunshot = Def("Gunshot"); var burn = Def("Burn"); var crush = Def("Crush"); var bruise = Def("Bruise");
            var cut = Def("Cut"); var stab = Def("Stab"); var scratch = Def("Scratch"); var bite = Def("Bite");
            Assert.Equal(WoundCategory.Generic, BackstoryUtility.Classify(new (HediffDef, float)[0]), "no injuries");
            Assert.Equal(WoundCategory.Gunshot, BackstoryUtility.Classify(new[] { (gunshot, 10f), (cut, 2f) }), "gunshot dominant");
            Assert.Equal(WoundCategory.Burn, BackstoryUtility.Classify(new[] { (burn, 8f), (burn, 3f), (gunshot, 5f) }), "burns dominant (sum 11 > 5)");
            Assert.Equal(WoundCategory.Blunt, BackstoryUtility.Classify(new[] { (crush, 4f), (bruise, 4f), (cut, 5f) }), "crush + bruise (8) > cut (5)");
            Assert.Equal(WoundCategory.Sharp, BackstoryUtility.Classify(new[] { (cut, 2f), (stab, 2f), (scratch, 1f), (bite, 1f), (bruise, 5f) }), "sharp sum 6 > blunt 5");
            Assert.Equal(WoundCategory.Generic, BackstoryUtility.Classify(new[] { (Def("Flu"), 1f) }), "unknown def");
        }

        // Given: a test pawn, every wound and disease category, every surgery category (plus a few part groups with a part label), each with a real recipe or disease def.
        // When:  20 seeds per combination are resolved (backstory and leave line).
        // Then:  both texts are non-empty with no ERR / CANNOT_RESOLVE marker and no unresolved "[" or "]". Nothing else is asserted (wording is checked by hand).
        [HospitalTest("Story2: smoke - wound, disease and surgery backstories and leave lines resolve without grammar errors")]
        public static void TextsResolveSmoke(TestContext ctx)
        {
            var pawn = TestPawn(ctx);
            void Check(string kind, string text, int seed)
            {
                Assert.False(string.IsNullOrWhiteSpace(text), kind + " empty, seed " + seed);
                Assert.False(text.Contains("ERR") || text.Contains("CANNOT_RESOLVE") || text.Contains("[") || text.Contains("]"), kind + " grammar error, seed " + seed + ": " + text);
            }
            for (int i = 1; i <= 20; i++)
            {
                int seed = i * 7919;
                foreach (WoundCategory c in Enum.GetValues(typeof(WoundCategory)))
                {
                    Check("wound " + c, BackstoryUtility.Resolve(pawn, seed, c), seed);
                    Check("wound leave " + c, BackstoryUtility.ResolveLeave(pawn, seed, c), seed);
                }
                foreach (DiseaseCategory c in Enum.GetValues(typeof(DiseaseCategory)))
                    foreach (var disease in new[] { Def("Flu"), null })
                    {
                        Check("disease " + c, BackstoryUtility.Resolve(pawn, seed, c, disease), seed);
                        Check("disease leave " + c, BackstoryUtility.ResolveLeave(pawn, seed, c, disease), seed);
                    }
                foreach (SurgeryCategory c in Enum.GetValues(typeof(SurgeryCategory)))
                    foreach (var recipe in new[] { Recipe("InstallBionicArm"), Recipe("InstallNaturalHeart"), Recipe("ExciseCarcinoma"), null })
                    {
                        Check("surgery " + c, BackstoryUtility.Resolve(pawn, seed, c, recipe), seed);
                        Check("surgery leave " + c, BackstoryUtility.ResolveLeave(pawn, seed, c, recipe), seed);
                    }
                foreach (SurgeryPartGroup g in Enum.GetValues(typeof(SurgeryPartGroup)))
                    foreach (var c in new[] { SurgeryCategory.Prosthetic, SurgeryCategory.Organ, SurgeryCategory.Cure })
                    {
                        Check("surgery " + c + "/" + g, BackstoryUtility.Resolve(pawn, seed, c, Recipe("InstallNaturalLiver"), "liver", g), seed);
                        Check("surgery leave " + c + "/" + g, BackstoryUtility.ResolveLeave(pawn, seed, c, Recipe("InstallNaturalLiver"), "liver", g), seed);
                    }
            }
        }

        // Given: a seed and category.
        // When:  the text is resolved twice, and the next Rand value is compared with and without a Resolve call in between.
        // Then:  the texts are identical (the saved seed gives the same text after loading) and the game's Rand sequence is not disturbed.
        [HospitalTest("Story3: the same seed gives the same text and Resolve leaves the Rand state untouched")]
        public static void DeterministicAndRandSafe(TestContext ctx)
        {
            var pawn = TestPawn(ctx);
            string a = BackstoryUtility.Resolve(pawn, 123456, WoundCategory.Gunshot);
            string b = BackstoryUtility.Resolve(pawn, 123456, WoundCategory.Gunshot);
            Assert.Equal(a, b, "same seed, same category");
            Assert.False(string.IsNullOrEmpty(a), "empty text");

            // Known state: push a seed, read the next value without and with a Resolve call in between.
            Rand.PushState(987654);
            int expected = Rand.Int;
            Rand.PopState();
            Rand.PushState(987654);
            BackstoryUtility.Resolve(pawn, 555, WoundCategory.Burn);
            int actual = Rand.Int;
            Rand.PopState();
            Assert.Equal(expected, actual, "next Rand value changed by Resolve");
        }

        // Given: a PatientData with a backstory seed and wound category.
        // When:  it is saved to a temp file with the Scribe and loaded back; a PatientData without a backstory (old save) also goes through.
        // Then:  seed and category are intact and give the same text; the old-save data has seed 0 and GetBackstory returns "".
        [HospitalTest("Story4: BackstorySeed and BackstoryWound survive save/load; old saves load with seed 0 and no text")]
        public static void RoundTrip(TestContext ctx)
        {
            SetShow(ctx, true);
            var pawn = TestPawn(ctx);
            var data = new PatientData { Type = PatientType.Wounds, BackstorySeed = 424242, BackstoryWound = WoundCategory.Burn.ToString() };
            var loaded = SaveAndLoad(data);
            Assert.Equal(424242, loaded.BackstorySeed, "seed");
            Assert.Equal(WoundCategory.Burn.ToString(), loaded.BackstoryWound, "wound category");
            Assert.Equal(BackstoryUtility.GetBackstory(pawn, data), BackstoryUtility.GetBackstory(pawn, loaded), "text after load");

            var old = SaveAndLoad(new PatientData { Type = PatientType.Wounds });
            Assert.Equal(0, old.BackstorySeed, "old save seed");
            Assert.Equal(string.Empty, BackstoryUtility.GetBackstory(pawn, old), "old save text");
        }

        // Given: the hospital is open with a free bed; wounds, disease and surgery arrivals are forced one by one.
        // When:  PatientArrives fires.
        // Then:  Wounds, Disease and Surgery patients get a backstory seed, a known category and a non-empty text (a disease patient also its disease defName, a surgery patient its recipe defName, a wounds patient neither); a patient whose surgery or disease fell back to wounds gets the wound backstory.
        [HospitalTest("Story5: arrival smoke - Wounds, Disease and Surgery patients get a backstory seed and text")]
        public static void ArrivalAssignsForWoundsAndDisease(TestContext ctx)
        {
            SetShow(ctx, true);
            var wounds = ArrivalTests.FireArrival(ctx, out _, new PatientSpec { Type = PatientType.Wounds, IgnoreRestrictions = true });
            Assert.True(wounds.Count >= 1, "no wounds patient arrived");
            foreach (var pair in wounds)
            {
                Assert.True(pair.Value.Type == PatientType.Wounds, "forced Wounds gave " + pair.Value.Type);
                Assert.True(pair.Value.BackstorySeed != 0, "Wounds patient without backstory seed");
                Assert.True(Enum.TryParse(pair.Value.BackstoryWound, out WoundCategory _), "unknown category " + pair.Value.BackstoryWound);
                Assert.True(string.IsNullOrEmpty(pair.Value.BackstoryDisease), "Wounds patient with a disease defName");
                Assert.False(string.IsNullOrEmpty(BackstoryUtility.GetBackstory(pair.Key, pair.Value)), "empty backstory text");
            }
            var disease = ArrivalTests.FireArrival(ctx, out _, new PatientSpec { Type = PatientType.Disease, IgnoreRestrictions = true });
            Assert.True(disease.Count >= 1, "no disease patient arrived");
            foreach (var pair in disease)
            {
                // A disease that could not be applied falls back to wounds (Type Wounds): then the wound backstory applies.
                Assert.True(pair.Value.BackstorySeed != 0, "Disease/fallback patient without backstory seed");
                Assert.False(string.IsNullOrEmpty(BackstoryUtility.GetBackstory(pair.Key, pair.Value)), "empty backstory text");
                if (pair.Value.Type == PatientType.Disease)
                {
                    Assert.False(string.IsNullOrEmpty(pair.Value.BackstoryDisease), "Disease patient without disease defName");
                    Assert.True(Enum.TryParse(pair.Value.BackstoryWound, out DiseaseCategory _), "unknown disease category " + pair.Value.BackstoryWound);
                }
                else
                {
                    Assert.True(string.IsNullOrEmpty(pair.Value.BackstoryDisease), "fallback wounds patient with a disease defName");
                    Assert.True(Enum.TryParse(pair.Value.BackstoryWound, out WoundCategory _), "unknown wound category " + pair.Value.BackstoryWound);
                }
            }
            var surgery = ArrivalTests.FireArrival(ctx, out _, new PatientSpec { Type = PatientType.Surgery, IgnoreRestrictions = true });
            foreach (var pair in surgery)
            {
                // A surgery that could not be applied falls back to wounds (Type Wounds): then the wound backstory applies.
                Assert.True(pair.Value.BackstorySeed != 0, "Surgery/fallback patient without backstory seed");
                Assert.False(string.IsNullOrEmpty(BackstoryUtility.GetBackstory(pair.Key, pair.Value)), "empty backstory text");
                if (pair.Value.Type == PatientType.Surgery)
                {
                    Assert.False(string.IsNullOrEmpty(pair.Value.BackstorySurgery), "Surgery patient without recipe defName");
                    Assert.True(Enum.TryParse(pair.Value.BackstoryWound, out SurgeryCategory _), "unknown surgery category " + pair.Value.BackstoryWound);
                }
                else
                {
                    Assert.True(string.IsNullOrEmpty(pair.Value.BackstorySurgery), "fallback wounds patient with a recipe defName");
                    Assert.True(Enum.TryParse(pair.Value.BackstoryWound, out WoundCategory _), "unknown wound category " + pair.Value.BackstoryWound);
                }
            }
        }

        // Sets Settings.ShowPatientBackstories for the test and restores the old value on cleanup.
        private static void SetShow(TestContext ctx, bool value)
        {
            bool before = HospitalMod.Settings.ShowPatientBackstories;
            ctx.OnCleanup(() => HospitalMod.Settings.ShowPatientBackstories = before);
            HospitalMod.Settings.ShowPatientBackstories = value;
        }

        // Given: the setting "Show patient backstories" is off.
        // When:  a Wounds arrival is forced and GetBackstory is called; then the setting is turned on.
        // Then:  the seed is still assigned (RNG use must not depend on a per-client setting), GetBackstory is "" while off and non-empty when on.
        [HospitalTest("Story9: with ShowPatientBackstories off the seed is still assigned but GetBackstory returns empty")]
        public static void SettingOffHidesText(TestContext ctx)
        {
            SetShow(ctx, false);
            var wounds = ArrivalTests.FireArrival(ctx, out _, new PatientSpec { Type = PatientType.Wounds, IgnoreRestrictions = true });
            Assert.True(wounds.Count >= 1, "no wounds patient arrived");
            foreach (var pair in wounds.Where(p => p.Value.Type == PatientType.Wounds))
            {
                Assert.True(pair.Value.BackstorySeed != 0, "seed not assigned with the setting off");
                Assert.Equal(string.Empty, BackstoryUtility.GetBackstory(pair.Key, pair.Value), "text while off");
                HospitalMod.Settings.ShowPatientBackstories = true;
                Assert.False(string.IsNullOrEmpty(BackstoryUtility.GetBackstory(pair.Key, pair.Value)), "text after turning on");
                HospitalMod.Settings.ShowPatientBackstories = false;
            }
        }

        // Given: a patient with a seed, then the same seed again, and the Rand state compared with and without resolving.
        // When:  the leave line is resolved twice.
        // Then:  both results are equal and the next Rand value is unchanged by the call.
        [HospitalTest("Story11: the leave line is deterministic and leaves the Rand state untouched")]
        public static void LeaveLineDeterministic(TestContext ctx)
        {
            var pawn = TestPawn(ctx);
            string a = BackstoryUtility.ResolveLeave(pawn, 777777, WoundCategory.Sharp);
            string b = BackstoryUtility.ResolveLeave(pawn, 777777, WoundCategory.Sharp);
            Assert.Equal(a, b, "same seed");
            Assert.False(string.IsNullOrEmpty(a), "empty leave line");

            Rand.PushState(246810);
            int expected = Rand.Int;
            Rand.PopState();
            Rand.PushState(246810);
            BackstoryUtility.ResolveLeave(pawn, 31337, WoundCategory.Burn);
            int actual = Rand.Int;
            Rand.PopState();
            Assert.Equal(expected, actual, "next Rand value changed by ResolveLeave");
        }

        // Given: a wounded PatientData with a seed.
        // When:  GetLeaveLine is called with the setting on, with seed 0, and with the setting off.
        // Then:  it is non-empty and equal to ResolveLeave with the setting on; empty with seed 0 and when the setting is off.
        [HospitalTest("Story12: GetLeaveLine is empty without a seed or with ShowPatientBackstories off")]
        public static void LeaveLineGates(TestContext ctx)
        {
            var pawn = TestPawn(ctx);
            SetShow(ctx, true);
            var data = new PatientData { Type = PatientType.Wounds, BackstorySeed = 13579, BackstoryWound = WoundCategory.Gunshot.ToString() };
            string line = BackstoryUtility.GetLeaveLine(pawn, data);
            Assert.Equal(BackstoryUtility.ResolveLeave(pawn, 13579, WoundCategory.Gunshot), line, "leave line");
            Assert.False(string.IsNullOrEmpty(line), "empty with setting on");
            Assert.Equal(string.Empty, BackstoryUtility.GetLeaveLine(pawn, new PatientData { Type = PatientType.Wounds }), "seed 0");
            HospitalMod.Settings.ShowPatientBackstories = false;
            Assert.Equal(string.Empty, BackstoryUtility.GetLeaveLine(pawn, data), "setting off");
        }

        // Given: disease defNames (vanilla, modded-style names, unknown, null).
        // When:  BackstoryUtility.CategoryOfDisease runs on them.
        // Then:  vanilla diseases map to Respiratory / Insect / Parasite / Mechanites / Infection / Toxic, name fragments catch modded names, anything else gives Generic.
        [HospitalTest("Story13: CategoryOfDisease maps vanilla defNames and name fragments, Generic otherwise")]
        public static void DiseaseClassifyPure(TestContext ctx)
        {
            Assert.Equal(DiseaseCategory.Respiratory, BackstoryUtility.CategoryOfDisease("Flu"), "Flu");
            Assert.Equal(DiseaseCategory.Respiratory, BackstoryUtility.CategoryOfDisease("Plague"), "Plague");
            Assert.Equal(DiseaseCategory.Respiratory, BackstoryUtility.CategoryOfDisease("LungRot"), "LungRot");
            Assert.Equal(DiseaseCategory.Insect, BackstoryUtility.CategoryOfDisease("Malaria"), "Malaria");
            Assert.Equal(DiseaseCategory.Insect, BackstoryUtility.CategoryOfDisease("SleepingSickness"), "SleepingSickness");
            Assert.Equal(DiseaseCategory.Parasite, BackstoryUtility.CategoryOfDisease("GutWorms"), "GutWorms");
            Assert.Equal(DiseaseCategory.Parasite, BackstoryUtility.CategoryOfDisease("MuscleParasites"), "MuscleParasites");
            Assert.Equal(DiseaseCategory.Mechanites, BackstoryUtility.CategoryOfDisease("FibrousMechanites"), "FibrousMechanites");
            Assert.Equal(DiseaseCategory.Mechanites, BackstoryUtility.CategoryOfDisease("SomeMod_SensoryMechanites2"), "mechanite fragment");
            Assert.Equal(DiseaseCategory.Infection, BackstoryUtility.CategoryOfDisease("WoundInfection"), "WoundInfection");
            Assert.Equal(DiseaseCategory.Infection, BackstoryUtility.CategoryOfDisease("ModdedInfectionX"), "infection fragment");
            Assert.Equal(DiseaseCategory.Toxic, BackstoryUtility.CategoryOfDisease("ToxicBuildup"), "ToxicBuildup");
            Assert.Equal(DiseaseCategory.Respiratory, BackstoryUtility.CategoryOfDisease("SuperFlu"), "flu fragment");
            Assert.Equal(DiseaseCategory.Generic, BackstoryUtility.CategoryOfDisease("SomethingElse"), "unknown");
            Assert.Equal(DiseaseCategory.Generic, BackstoryUtility.CategoryOfDisease(null), "null");
            Assert.Equal(DiseaseCategory.Generic, BackstoryUtility.CategoryOfDisease(""), "empty");
        }

        // Given: a PatientData with a disease backstory (seed, category, disease defName), one whose disease def does not exist (mod removed), and a wound PatientData.
        // When:  they are saved with the Scribe and loaded back, and GetBackstory / GetLeaveLine are called.
        // Then:  seed, category and defName survive and give the same text; the unknown def gives a non-empty text with the fallback label and no unresolved symbol; the wound data keeps loading as before with no disease defName.
        [HospitalTest("Story16: disease backstory survives save/load; a missing disease def falls back to a generic label; wound data is unchanged")]
        public static void DiseaseRoundTrip(TestContext ctx)
        {
            SetShow(ctx, true);
            var pawn = TestPawn(ctx);
            var data = new PatientData { Type = PatientType.Disease, BackstorySeed = 515151, BackstoryWound = DiseaseCategory.Respiratory.ToString(), BackstoryDisease = "Flu" };
            var loaded = SaveAndLoad(data);
            Assert.Equal(515151, loaded.BackstorySeed, "seed");
            Assert.Equal(DiseaseCategory.Respiratory.ToString(), loaded.BackstoryWound, "disease category");
            Assert.Equal("Flu", loaded.BackstoryDisease, "disease defName");
            string text = BackstoryUtility.GetBackstory(pawn, loaded);
            Assert.False(string.IsNullOrEmpty(text), "empty text after load");
            Assert.Equal(BackstoryUtility.GetBackstory(pawn, data), text, "text after load");
            Assert.True(text.Contains(Def("Flu").label), "disease label missing: " + text);
            Assert.False(string.IsNullOrEmpty(BackstoryUtility.GetLeaveLine(pawn, loaded)), "empty leave line after load");

            var missing = SaveAndLoad(new PatientData { Type = PatientType.Disease, BackstorySeed = 616161, BackstoryWound = DiseaseCategory.Insect.ToString(), BackstoryDisease = "Hospital_NoSuchDisease" });
            string missingText = BackstoryUtility.GetBackstory(pawn, missing);
            Assert.False(string.IsNullOrEmpty(missingText), "empty text for a missing def");
            Assert.True(missingText.Contains("a mysterious illness"), "fallback label missing: " + missingText);
            Assert.False(missingText.Contains("[") || missingText.Contains("]") || missingText.Contains("ERR"), "grammar error: " + missingText);
            Assert.False(string.IsNullOrEmpty(BackstoryUtility.GetLeaveLine(pawn, missing)), "empty leave line for a missing def");

            var wound = SaveAndLoad(new PatientData { Type = PatientType.Wounds, BackstorySeed = 424242, BackstoryWound = WoundCategory.Burn.ToString() });
            Assert.True(string.IsNullOrEmpty(wound.BackstoryDisease), "wound data with a disease defName");
            Assert.Equal(BackstoryUtility.Resolve(pawn, 424242, WoundCategory.Burn), BackstoryUtility.GetBackstory(pawn, wound), "wound text unchanged");
        }

        // Given: a patient whose disease could not be applied (Type already Wounds) and a Disease patient with a defName.
        // When:  BackstoryUtility.AssignBackstory runs on each.
        // Then:  the fallback patient gets a wound category and no disease defName; the disease patient keeps its defName and gets a disease category.
        [HospitalTest("Story17: AssignBackstory picks wound or disease texts by the final patient type")]
        public static void AssignByType(TestContext ctx)
        {
            var pawn = TestPawn(ctx);
            var fallback = new PatientData { Type = PatientType.Wounds, BackstoryDisease = null };
            BackstoryUtility.AssignBackstory(pawn, fallback);
            Assert.True(fallback.BackstorySeed != 0, "fallback seed");
            Assert.True(Enum.TryParse(fallback.BackstoryWound, out WoundCategory _), "fallback category " + fallback.BackstoryWound);
            Assert.True(string.IsNullOrEmpty(fallback.BackstoryDisease), "fallback disease defName");

            var sick = new PatientData { Type = PatientType.Disease, BackstoryDisease = "Malaria" };
            BackstoryUtility.AssignBackstory(pawn, sick);
            Assert.True(sick.BackstorySeed != 0, "disease seed");
            Assert.Equal(DiseaseCategory.Insect.ToString(), sick.BackstoryWound, "disease category");
            Assert.Equal("Malaria", sick.BackstoryDisease, "disease defName kept");
        }

        // Given: the three backstory rule packs (wound, disease, surgery), read as loaded rules.
        // When:  every r_backstory and r_leave rule is expanded through the sub-rules it uses (e.g. hosp_story_*).
        // Then:  each expansion path contains [activity]: the leave line always mentions the activity, so the backstory must introduce it.
        [HospitalTest("Story23: every r_backstory and r_leave rule of the three packs (incl. the surgery part group pools) contains [activity], directly or through its sub-rules")]
        public static void EveryRuleMentionsActivity(TestContext ctx)
        {
            foreach (var pack in new[] { HospitalDefOf.Hospital_WoundBackstory, HospitalDefOf.Hospital_DiseaseBackstory, HospitalDefOf.Hospital_SurgeryBackstory })
            {
                var byKeyword = new Dictionary<string, List<string>>();
                foreach (var rule in pack.RulesImmediate)
                {
                    if (!(rule is Verse.Grammar.Rule_String)) continue;
                    if (!byKeyword.TryGetValue(rule.keyword, out var list)) byKeyword[rule.keyword] = list = new List<string>();
                    list.Add(rule.Generate());
                }
                foreach (string root in new[] { "r_backstory", "r_leave" })
                {
                    Assert.True(byKeyword.ContainsKey(root), pack.defName + " has no " + root + " rules");
                    foreach (string text in byKeyword[root])
                        Assert.True(RuleMentionsActivity(text, byKeyword, 0), pack.defName + " " + root + " rule without [activity]: " + text);
                }
            }
        }

        private static bool RuleMentionsActivity(string text, Dictionary<string, List<string>> byKeyword, int depth)
        {
            if (text.Contains("[activity]")) return true;
            if (depth > 6) return false;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\[(\w+)\]"))
            {
                if (!byKeyword.TryGetValue(m.Groups[1].Value, out var alternatives)) continue;
                bool all = true;
                foreach (string alt in alternatives) all &= RuleMentionsActivity(alt, byKeyword, depth + 1);
                if (all) return true;
            }
            return false;
        }

        // Given: Core install recipes (bionic arm / eye / heart, natural heart / kidney / liver, peg leg), the matching body part defs, and joywire (an implant).
        // When:  CategoryOfSurgery(recipe, partCanBeAmputated) runs with the part's canSuggestAmputation, and without a part.
        // Then:  a lost limb or head part gives Prosthetic, a part that cannot be amputated or belongs to the heart / liver / kidney / lung / stomach groups gives Organ, whatever the recipe (bionic heart and natural kidney are Organ, bionic arm Prosthetic); a Prosthetic request with an organ group is still rendered as Organ; without a part the worker decides; joywire stays Implant. An Organ text never says anything was lost, a Prosthetic text names the part.
        [HospitalTest("Story24: install recipes get Prosthetic or Organ from the operated part (bionic heart = Organ, bionic arm = Prosthetic)")]
        public static void InstallCategoryFollowsPart(TestContext ctx)
        {
            var heart = DefDatabase<BodyPartDef>.GetNamed("Heart");
            var liver = DefDatabase<BodyPartDef>.GetNamed("Liver");
            var arm = DefDatabase<BodyPartDef>.GetNamed("Arm");
            var eye = DefDatabase<BodyPartDef>.GetNamed("Eye");
            var kidney = DefDatabase<BodyPartDef>.GetNamed("Kidney");
            Assert.False(heart.canSuggestAmputation, "heart cannot be amputated");
            Assert.False(liver.canSuggestAmputation, "liver cannot be amputated");
            Assert.True(arm.canSuggestAmputation && eye.canSuggestAmputation && kidney.canSuggestAmputation, "arm, eye and kidney can be amputated (Core)");

            var bionicHeart = Recipe("InstallBionicHeart");
            Assert.Equal(SurgeryCategory.Organ, BackstoryUtility.CategoryOfSurgery(bionicHeart, heart.canSuggestAmputation), "bionic heart");
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery(bionicHeart), "bionic heart without a part: worker class");
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery(Recipe("InstallBionicArm"), arm.canSuggestAmputation), "bionic arm");
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery(Recipe("InstallBionicEye"), eye.canSuggestAmputation), "bionic eye");
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery(Recipe("InstallPegLeg"), true), "peg leg");
            Assert.Equal(SurgeryCategory.Organ, BackstoryUtility.CategoryOfSurgery(Recipe("InstallNaturalHeart"), heart.canSuggestAmputation), "natural heart");
            Assert.Equal(SurgeryCategory.Organ, BackstoryUtility.CategoryOfSurgery(Recipe("InstallNaturalLiver"), liver.canSuggestAmputation), "natural liver");
            // Kidney, lung and stomach are amputated by the code, but their texts say "failed" (Organ), like heart and liver.
            foreach (var (recipeName, group) in new[] { ("InstallNaturalKidney", SurgeryPartGroup.Kidney), ("InstallNaturalLung", SurgeryPartGroup.Lung), ("InstallBionicStomach", SurgeryPartGroup.Stomach), ("InstallBionicHeart", SurgeryPartGroup.Heart), ("InstallNaturalLiver", SurgeryPartGroup.Liver) })
                Assert.Equal(SurgeryCategory.Organ, BackstoryUtility.CategoryOfSurgery(Recipe(recipeName), BackstoryUtility.PartCountsAsLost(true, group)), recipeName + " amputated, group " + group);
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery(Recipe("InstallBionicArm"), BackstoryUtility.PartCountsAsLost(true, SurgeryPartGroup.Limb)), "limb stays Prosthetic");
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery(Recipe("InstallBionicEye"), BackstoryUtility.PartCountsAsLost(true, SurgeryPartGroup.Head)), "eye stays Prosthetic");
            Assert.Equal(SurgeryCategory.Organ, BackstoryUtility.CategoryOfSurgery(Recipe("InstallNaturalHeart")), "natural heart without a part: worker class");
            Assert.Equal(SurgeryCategory.Implant, BackstoryUtility.CategoryOfSurgery(Recipe("InstallJoywire"), true), "joywire ignores the part");
            Assert.True(BackstoryUtility.IsInstallPartWorker(Recipe("InstallBionicArm").workerClass) && !BackstoryUtility.IsInstallPartWorker(Recipe("InstallJoywire").workerClass), "IsInstallPartWorker");
        }

        // Given: Core body part defs (heart, lung, kidney, liver, stomach, arm, leg, hand, eye, ear, nose, jaw, torso), made-up defs with a kidney, limb or metabolism tag, and one with no tags.
        // When:  BackstoryUtility.PartGroupOf and PartLabel run on them.
        // Then:  Liver / Kidney / Heart / Lung / Stomach / Limb / Head by tag or defName (nose and jaw by defName / tag), everything else and null is Other; the part label of a real kidney is lower case and names the kidney.
        [HospitalTest("Story25: PartGroupOf maps body part defs to Liver / Kidney / Heart / Lung / Stomach / Limb / Head, Other otherwise")]
        public static void PartGroupMapping(TestContext ctx)
        {
            BodyPartDef P(string defName) => DefDatabase<BodyPartDef>.GetNamed(defName);
            Assert.Equal(SurgeryPartGroup.Liver, BackstoryUtility.PartGroupOf(P("Liver")), "Liver");
            Assert.Equal(SurgeryPartGroup.Kidney, BackstoryUtility.PartGroupOf(P("Kidney")), "Kidney");
            Assert.Equal(SurgeryPartGroup.Heart, BackstoryUtility.PartGroupOf(P("Heart")), "Heart");
            Assert.Equal(SurgeryPartGroup.Lung, BackstoryUtility.PartGroupOf(P("Lung")), "Lung");
            Assert.Equal(SurgeryPartGroup.Stomach, BackstoryUtility.PartGroupOf(P("Stomach")), "Stomach");
            foreach (string limb in new[] { "Arm", "Leg", "Hand", "Foot", "Shoulder" })
                Assert.Equal(SurgeryPartGroup.Limb, BackstoryUtility.PartGroupOf(P(limb)), limb);
            foreach (string head in new[] { "Eye", "Ear", "Nose", "Jaw" })
                Assert.Equal(SurgeryPartGroup.Head, BackstoryUtility.PartGroupOf(P(head)), head);
            Assert.Equal(SurgeryPartGroup.Other, BackstoryUtility.PartGroupOf(P("Torso")), "Torso");
            Assert.Equal(SurgeryPartGroup.Other, BackstoryUtility.PartGroupOf(null), "null");
            // Tag mapping with made-up defs (no matching defName).
            var tagged = new BodyPartDef { defName = "ModX_Filter", tags = new List<BodyPartTagDef> { DefDatabase<BodyPartTagDef>.GetNamed("BloodFiltrationKidney") } };
            Assert.Equal(SurgeryPartGroup.Kidney, BackstoryUtility.PartGroupOf(tagged), "kidney tag");
            tagged.tags = new List<BodyPartTagDef> { DefDatabase<BodyPartTagDef>.GetNamed("MovingLimbSegment") };
            Assert.Equal(SurgeryPartGroup.Limb, BackstoryUtility.PartGroupOf(tagged), "limb tag");
            tagged.tags = new List<BodyPartTagDef> { DefDatabase<BodyPartTagDef>.GetNamed("MetabolismSource") };
            Assert.Equal(SurgeryPartGroup.Stomach, BackstoryUtility.PartGroupOf(tagged), "metabolism tag without a liver tag");
            Assert.Equal(SurgeryPartGroup.Other, BackstoryUtility.PartGroupOf(new BodyPartDef { defName = "ModX_Nothing", tags = new List<BodyPartTagDef>() }), "no tags");

            // The label of a real part of a human body: lower case (custom label of the body, e.g. "left kidney").
            var pawn = TestPawn(ctx);
            var kidney = pawn.health.hediffSet.GetNotMissingParts().First(p => p.def.defName == "Kidney");
            string label = BackstoryUtility.PartLabel(kidney);
            Assert.False(string.IsNullOrEmpty(label) || label != label.ToLowerInvariant() || !label.Contains("kidney"), "kidney label: " + label);
            Assert.True(BackstoryUtility.PartLabel(null) == null, "null part label");
        }

        // Given: a surgery PatientData with a seed, category, recipe defName, BackstoryPart and BackstoryPartGroup, and one without part data (old data).
        // When:  they are saved with the Scribe and loaded back, GetBackstory runs, and AssignWoundBackstory runs on the first one.
        // Then:  part and group survive and give the same text as a direct resolve; data without a part gives a valid fallback text; AssignWoundBackstory clears the surgery fields.
        [HospitalTest("Story27: BackstoryPart and BackstoryPartGroup survive save/load, are cleared by the wound backstory, and a missing part falls back")]
        public static void PartFieldsRoundTrip(TestContext ctx)
        {
            SetShow(ctx, true);
            var pawn = TestPawn(ctx);
            var data = new PatientData { Type = PatientType.Surgery, BackstorySeed = 717171, BackstoryWound = SurgeryCategory.Organ.ToString(), BackstorySurgery = "InstallNaturalLiver",
                BackstoryPart = "liver", BackstoryPartGroup = SurgeryPartGroup.Liver.ToString() };
            var loaded = SaveAndLoad(data);
            Assert.Equal("liver", loaded.BackstoryPart, "part");
            Assert.Equal(SurgeryPartGroup.Liver.ToString(), loaded.BackstoryPartGroup, "group");
            string text = BackstoryUtility.GetBackstory(pawn, loaded);
            Assert.False(string.IsNullOrEmpty(text), "empty text after load");
            Assert.Equal(BackstoryUtility.GetBackstory(pawn, data), text, "text after load");
            Assert.Equal(BackstoryUtility.Resolve(pawn, 717171, SurgeryCategory.Organ, Recipe("InstallNaturalLiver"), "liver", SurgeryPartGroup.Liver), text, "text equals the direct resolve");

            var old = SaveAndLoad(new PatientData { Type = PatientType.Surgery, BackstorySeed = 818181, BackstoryWound = SurgeryCategory.Organ.ToString(), BackstorySurgery = "InstallNaturalLiver" });
            Assert.True(string.IsNullOrEmpty(old.BackstoryPart) && string.IsNullOrEmpty(old.BackstoryPartGroup), "old data has no part");
            string oldText = BackstoryUtility.GetBackstory(pawn, old);
            Assert.False(string.IsNullOrEmpty(oldText), "empty text without a part");
            Assert.False(oldText.Contains("[") || oldText.Contains("ERR"), "grammar error without a part: " + oldText);

            BackstoryUtility.AssignWoundBackstory(pawn, data);
            Assert.True(data.BackstoryPart == null && data.BackstoryPartGroup == null && data.BackstorySurgery == null, "wound backstory clears the surgery fields");
        }

        // Given: the surgery rule pack as loaded rules, every r_backstory rule expanded through its sub-rules (all alternatives).
        // When:  the number of [PATIENT_nameDef] on every possible expansion path is counted (minimum and maximum).
        // Then:  every r_backstory rule contains the name exactly once on every path (the pronoun only comes after the name).
        [HospitalTest("Story28: every r_backstory rule of the surgery pack names the patient exactly once on every expansion path")]
        public static void EveryRuleNamesPatientOnce(TestContext ctx)
        {
            var pack = HospitalDefOf.Hospital_SurgeryBackstory;
            var byKeyword = new Dictionary<string, List<string>>();
            foreach (var rule in pack.RulesImmediate)
            {
                if (!(rule is Verse.Grammar.Rule_String)) continue;
                if (!byKeyword.TryGetValue(rule.keyword, out var list)) byKeyword[rule.keyword] = list = new List<string>();
                list.Add(rule.Generate());
            }
            Assert.True(byKeyword.ContainsKey("r_backstory"), "no r_backstory rules");
            var memo = new Dictionary<string, (int min, int max)>();
            var stack = new HashSet<string>();
            var (min, max) = KeywordNameCount("r_backstory", byKeyword, memo, stack);
            Assert.True(min == 1 && max == 1, "some r_backstory rule names the patient " + min + ".." + max + " times (min..max over all rules and paths)");
        }

        // (min, max) names over all alternatives of one keyword; computed once per keyword (linear in the pack size). A cycle fails the test.
        private static (int min, int max) KeywordNameCount(string keyword, Dictionary<string, List<string>> byKeyword, Dictionary<string, (int min, int max)> memo, HashSet<string> stack)
        {
            if (memo.TryGetValue(keyword, out var known)) return known;
            Assert.True(stack.Add(keyword), "rule cycle through " + keyword);
            int altMin = int.MaxValue, altMax = 0;
            foreach (string text in byKeyword[keyword])
            {
                int min = 0, max = 0;
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"\[(\w+)\]"))
                {
                    string symbol = m.Groups[1].Value;
                    if (symbol == "PATIENT_nameDef") { min++; max++; }
                    else if (byKeyword.ContainsKey(symbol))
                    {
                        var (lo, hi) = KeywordNameCount(symbol, byKeyword, memo, stack);
                        min += lo;
                        max += hi;
                    }
                }
                // For r_backstory every rule must be exactly 1 on its own, not only on average over the alternatives.
                if (keyword == "r_backstory") Assert.True(min == 1 && max == 1, "r_backstory rule names the patient " + min + ".." + max + " times: " + text);
                altMin = Math.Min(altMin, min);
                altMax = Math.Max(altMax, max);
            }
            stack.Remove(keyword);
            return memo[keyword] = (altMin, altMax);
        }

        private static RecipeDef Recipe(string defName)
        {
            var def = DefDatabase<RecipeDef>.GetNamedSilentFail(defName);
            Assert.NotNull(def, "RecipeDef " + defName + " not found");
            return def;
        }

        // Given: vanilla surgery recipes, worker class names, modded-style defNames and fake recipes with odd labels.
        // When:  BackstoryUtility.CategoryOfSurgery and SurgeryLabel run on them.
        // Then:  install workers map to Prosthetic / Organ / Implant, remove/cure workers to Cure; Cosmetic only for an Increase beauty name with a beauty worker (Decrease beauty, body types, laryngoplasty, sex change and tattoo are Generic); unknown gives Generic; labels are lower case without a "Prefix:" and fall back to "have an operation".
        [HospitalTest("Story18: CategoryOfSurgery maps worker classes and name fragments, Cosmetic only for Increase beauty, Generic otherwise; SurgeryLabel normalizes recipe labels")]
        public static void SurgeryClassifyPure(TestContext ctx)
        {
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery("Recipe_InstallArtificialBodyPart", "X"), "artificial part");
            Assert.Equal(SurgeryCategory.Organ, BackstoryUtility.CategoryOfSurgery("Recipe_InstallNaturalBodyPart", "X"), "natural part");
            Assert.Equal(SurgeryCategory.Implant, BackstoryUtility.CategoryOfSurgery("Recipe_InstallImplant", "X"), "implant");
            Assert.Equal(SurgeryCategory.Cure, BackstoryUtility.CategoryOfSurgery("Recipe_RemoveHediff", "X"), "remove hediff");
            Assert.Equal(SurgeryCategory.Cosmetic, BackstoryUtility.CategoryOfSurgery("BaseAlterBeauty", "PS_IncreaseBeautyBasic", true), "Increase beauty with a beauty worker");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery("BaseAlterBeauty", "PS_IncreaseBeautyBasic"), "Increase beauty name without a beauty worker");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery("BaseAlterBeauty", "PS_DecreaseBeautyBasic", true), "Decrease beauty is not cosmetic");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery("BaseAlterBeauty", "PS_MakeFat", true), "body type is not cosmetic");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery("PS_Recipes_Surgery_Laryngoplasty", "PS_Recipes_Surgery_Laryngoplasty"), "laryngoplasty");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery("Recipe_AddHediff", "PS_ChangeSex"), "sex change");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery("Recipe_AddHediff", "ModX_Tattoo"), "tattoo");
            Assert.True(BackstoryUtility.IsIncreaseBeautyName("PS_IncreaseBeautyAdv") && !BackstoryUtility.IsIncreaseBeautyName("PS_DecreaseBeautyMid") && !BackstoryUtility.IsIncreaseBeautyName(null), "IsIncreaseBeautyName");
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery("SomeWorker", "ModX_InstallBionicWing"), "bionic by name");
            Assert.Equal(SurgeryCategory.Implant, BackstoryUtility.CategoryOfSurgery(null, "ModX_InstallBrainImplant"), "implant by name");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery("Recipe_AddHediff", "Sterilize"), "sterilize");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery(null, null), "null");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery((RecipeDef)null), "null recipe");
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery(Recipe("InstallBionicArm")), "InstallBionicArm");
            Assert.Equal(SurgeryCategory.Prosthetic, BackstoryUtility.CategoryOfSurgery(Recipe("InstallPegLeg")), "InstallPegLeg");
            Assert.Equal(SurgeryCategory.Organ, BackstoryUtility.CategoryOfSurgery(Recipe("InstallNaturalHeart")), "InstallNaturalHeart");
            Assert.Equal(SurgeryCategory.Implant, BackstoryUtility.CategoryOfSurgery(Recipe("InstallJoywire")), "InstallJoywire");
            Assert.Equal(SurgeryCategory.Cure, BackstoryUtility.CategoryOfSurgery(Recipe("ExciseCarcinoma")), "ExciseCarcinoma");
            Assert.Equal(SurgeryCategory.Generic, BackstoryUtility.CategoryOfSurgery(Recipe("Sterilize")), "Sterilize");

            Assert.Equal("reduce fat", BackstoryUtility.SurgeryLabel(new RecipeDef { label = "Body Mod: Reduce Fat" }), "colon label");
            Assert.Equal("install bionic jaw", BackstoryUtility.SurgeryLabel(new RecipeDef { label = "Install bionic jaw" }), "capital label");
            Assert.Equal("excise carcinoma", BackstoryUtility.SurgeryLabel(Recipe("ExciseCarcinoma")), "plain label");
            Assert.Equal("have an operation", BackstoryUtility.SurgeryLabel(null), "null recipe label");
            Assert.Equal("have an operation", BackstoryUtility.SurgeryLabel(new RecipeDef()), "empty label");
        }

        // Given: a PatientData with a surgery backstory (seed, category, recipe defName), one whose recipe def does not exist (mod removed), and a wound PatientData.
        // When:  they are saved with the Scribe and loaded back, and GetBackstory / GetLeaveLine are called.
        // Then:  seed, category and defName survive and give the same text; the unknown recipe gives a non-empty text with the fallback label and no unresolved symbol; the wound data keeps loading as before with no recipe defName.
        [HospitalTest("Story21: surgery backstory survives save/load; a missing recipe def falls back to a generic label; wound data is unchanged")]
        public static void SurgeryRoundTrip(TestContext ctx)
        {
            SetShow(ctx, true);
            var pawn = TestPawn(ctx);
            var data = new PatientData { Type = PatientType.Surgery, BackstorySeed = 515151, BackstoryWound = SurgeryCategory.Prosthetic.ToString(), BackstorySurgery = "InstallBionicArm" };
            var loaded = SaveAndLoad(data);
            Assert.Equal(515151, loaded.BackstorySeed, "seed");
            Assert.Equal(SurgeryCategory.Prosthetic.ToString(), loaded.BackstoryWound, "surgery category");
            Assert.Equal("InstallBionicArm", loaded.BackstorySurgery, "recipe defName");
            string text = BackstoryUtility.GetBackstory(pawn, loaded);
            Assert.False(string.IsNullOrEmpty(text), "empty text after load");
            Assert.Equal(BackstoryUtility.GetBackstory(pawn, data), text, "text after load");
            var bionicArm = Recipe("InstallBionicArm");
            Assert.True(text.Contains(BackstoryUtility.SurgeryLabel(bionicArm)), "surgery missing: " + text);
            Assert.False(string.IsNullOrEmpty(BackstoryUtility.GetLeaveLine(pawn, loaded)), "empty leave line after load");

            var missing = SaveAndLoad(new PatientData { Type = PatientType.Surgery, BackstorySeed = 616161, BackstoryWound = SurgeryCategory.Organ.ToString(), BackstorySurgery = "Hospital_NoSuchRecipe" });
            string missingText = BackstoryUtility.GetBackstory(pawn, missing);
            Assert.False(string.IsNullOrEmpty(missingText), "empty text for a missing def");
            Assert.True(missingText.Contains("have an operation"), "fallback text missing: " + missingText);
            Assert.False(missingText.Contains("[") || missingText.Contains("]") || missingText.Contains("ERR"), "grammar error: " + missingText);
            Assert.False(string.IsNullOrEmpty(BackstoryUtility.GetLeaveLine(pawn, missing)), "empty leave line for a missing def");

            var wound = SaveAndLoad(new PatientData { Type = PatientType.Wounds, BackstorySeed = 424242, BackstoryWound = WoundCategory.Burn.ToString() });
            Assert.True(string.IsNullOrEmpty(wound.BackstorySurgery), "wound data with a recipe defName");
            Assert.Equal(BackstoryUtility.Resolve(pawn, 424242, WoundCategory.Burn), BackstoryUtility.GetBackstory(pawn, wound), "wound text unchanged");
        }

        // Given: a Surgery patient with a recipe defName, a Surgery patient without one, and a patient whose surgery fell back to wounds (Type Wounds, recipe defName still set).
        // When:  BackstoryUtility.AssignBackstory runs on each.
        // Then:  the surgery patient keeps its defName and gets a surgery category (an install recipe with a known part: Prosthetic when a limb or head part was amputated, Organ when only damaged or when the part is a heart, liver, kidney, lung or stomach); the one without a recipe gets a wound category; the fallback patient gets a wound category and no recipe defName.
        [HospitalTest("Story22: AssignBackstory gives surgery texts to Surgery patients and wound texts after a fallback to wounds")]
        public static void AssignSurgeryByType(TestContext ctx)
        {
            var pawn = TestPawn(ctx);
            var surgery = new PatientData { Type = PatientType.Surgery, BackstorySurgery = "InstallBionicArm" };
            BackstoryUtility.AssignBackstory(pawn, surgery);
            Assert.True(surgery.BackstorySeed != 0, "surgery seed");
            Assert.Equal(SurgeryCategory.Prosthetic.ToString(), surgery.BackstoryWound, "surgery category");
            Assert.Equal("InstallBionicArm", surgery.BackstorySurgery, "recipe defName kept");

            // With a known part the install recipe is classified by what the arrival did to it: amputated = Prosthetic, damaged only = Organ (bionic heart).
            var heartData = new PatientData { Type = PatientType.Surgery, BackstorySurgery = "InstallBionicHeart", BackstoryPart = "heart", BackstoryPartGroup = SurgeryPartGroup.Heart.ToString(), PartMissingAtArrival = false };
            BackstoryUtility.AssignBackstory(pawn, heartData);
            Assert.Equal(SurgeryCategory.Organ.ToString(), heartData.BackstoryWound, "bionic heart with a damaged part");
            var armData = new PatientData { Type = PatientType.Surgery, BackstorySurgery = "InstallBionicArm", BackstoryPart = "left arm", BackstoryPartGroup = SurgeryPartGroup.Limb.ToString(), PartMissingAtArrival = true };
            BackstoryUtility.AssignBackstory(pawn, armData);
            Assert.Equal(SurgeryCategory.Prosthetic.ToString(), armData.BackstoryWound, "bionic arm with an amputated part");

            var kidneyData = new PatientData { Type = PatientType.Surgery, BackstorySurgery = "InstallNaturalKidney", BackstoryPart = "left kidney", BackstoryPartGroup = SurgeryPartGroup.Kidney.ToString(), PartMissingAtArrival = true };
            BackstoryUtility.AssignBackstory(pawn, kidneyData);
            Assert.Equal(SurgeryCategory.Organ.ToString(), kidneyData.BackstoryWound, "amputated kidney is still Organ in the text");

            var none = new PatientData { Type = PatientType.Surgery };
            BackstoryUtility.AssignBackstory(pawn, none);
            Assert.True(none.BackstorySeed != 0, "no-recipe seed");
            Assert.True(Enum.TryParse(none.BackstoryWound, out WoundCategory _), "no-recipe category " + none.BackstoryWound);
            Assert.True(string.IsNullOrEmpty(none.BackstorySurgery), "no-recipe defName");

            var fallback = new PatientData { Type = PatientType.Wounds, BackstorySurgery = "InstallBionicArm" };
            BackstoryUtility.AssignBackstory(pawn, fallback);
            Assert.True(fallback.BackstorySeed != 0, "fallback seed");
            Assert.True(Enum.TryParse(fallback.BackstoryWound, out WoundCategory _), "fallback category " + fallback.BackstoryWound);
            Assert.True(string.IsNullOrEmpty(fallback.BackstorySurgery), "fallback recipe defName");
        }

        private static PatientData SaveAndLoad(PatientData data)
        {
            string path = Path.Combine(Path.GetTempPath(), "hospital_backstorytest_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                Scribe.saver.InitSaving(path, "root");
                try
                {
                    Scribe_Deep.Look(ref data, "data");
                    Scribe.saver.FinalizeSaving();
                }
                catch { Scribe.saver.ForceStop(); throw; }

                PatientData loaded = null;
                Scribe.loader.InitLoading(path);
                try
                {
                    Scribe_Deep.Look(ref loaded, "data");
                    Scribe.loader.FinalizeLoading();
                }
                catch { Scribe.loader.ForceStop(); throw; }
                return loaded;
            }
            finally
            {
                try { File.Delete(path); } catch { }
            }
        }
    }
}

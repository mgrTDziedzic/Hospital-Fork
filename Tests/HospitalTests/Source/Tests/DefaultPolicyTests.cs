using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Hospital;
using RimWorld;
using Verse;

namespace HospitalTests
{
    // Hospital Policies "default for new maps": HospitalPolicyTemplate (ExposeSettings through the Scribe) and
    // HospitalGameComponent. Scratch HospitalMapComponents are never added to a map; the saved default of the test
    // save is cleared for the test and restored afterwards. Written without in-game run; first run may need fixes.
    public static class DefaultPolicyTests
    {
        private static HospitalGameComponent Isolate(TestContext ctx) => ctx.ClearDefaultPolicies();

        private static HospitalMapComponent Scratch(TestContext ctx) => new HospitalMapComponent(ctx.Map);

        private static DrugPolicy NewDrugPolicy(TestContext ctx)
        {
            var db = Current.Game.drugPolicyDatabase;
            var p = db.MakeNewDrugPolicy();
            ctx.OnCleanup(() => db.TryDelete(p));
            return p;
        }

        private static FoodPolicy NewFoodPolicy(TestContext ctx)
        {
            var db = Current.Game.foodRestrictionDatabase;
            var p = db.MakeNewFoodRestriction();
            ctx.OnCleanup(() => db.TryDelete(p));
            return p;
        }

        private static void AssertScribeIdle()
        {
            Assert.True(Scribe.mode == LoadSaveMode.Inactive, "Scribe mode after the template call: " + Scribe.mode);
            Assert.True(Scribe.loader.curXmlParent == null, "loader.curXmlParent not cleared");
            Assert.False(HospitalPolicyTemplate.InTemplate, "template flag left on");
        }

        private static bool SameValue(object a, object b)
        {
            if (a is IList la && b is IList lb)
            {
                if (la.Count != lb.Count) return false;
                for (int i = 0; i < la.Count; i++) if (!Equals(la[i], lb[i])) return false;
                return true;
            }
            return Equals(a, b);
        }

        // Given: a hospital with non-default values in every kind of setting (flags, lists, policies).
        // When:  the settings are captured as a template and applied to another hospital.
        // Then:  the other hospital has equal settings and Scribe is idle again.
        [HospitalTest("Default1: capturing and applying a template copies the settings")]
        public static void TemplateRoundTrip(TestContext ctx)
        {
            Isolate(ctx);
            var a = Scratch(ctx);
            var drug = NewDrugPolicy(ctx);
            var food = NewFoodPolicy(ctx);
            a.openForBusiness = true; a.AcceptSurgery = true; a.AcceptAggressive = true; a.MceAcceptDanger = false;
            a.DrugsInfection = drug; a.DrugsScars = drug; a.PatientFoodPolicy = food;
            a.DrugsAllTeetotal = true; a.DrugsInfectionTeetotal = false;
            a.openingHours[0] = true; a.openingHours[12] = false;
            a.refusedFactions = DefDatabase<FactionDef>.AllDefsListForReading.Take(2).ToList();
            a.DefaultSurgeries = DefDatabase<RecipeDef>.AllDefsListForReading.Skip(5).Take(2).ToList();

            var template = HospitalPolicyTemplate.CaptureFrom(a);
            Assert.NotNull(template, "template");
            Assert.True(!string.IsNullOrEmpty(template.xml), "template xml is empty");
            AssertScribeIdle();

            var b = Scratch(ctx);
            Assert.True(template.ApplyTo(b), "ApplyTo returned false");
            AssertScribeIdle();

            Assert.True(b.openForBusiness && b.AcceptSurgery && b.AcceptAggressive && !b.MceAcceptDanger, "flags");
            Assert.True(b.DrugsAllTeetotal && !b.DrugsInfectionTeetotal, "teetotal flags");
            Assert.True(ReferenceEquals(b.DrugsInfection, drug) && ReferenceEquals(b.DrugsScars, drug), "drug policies");
            Assert.True(b.DrugsAllPatients == null && b.DrugsSurgery == null && b.DrugsInjuries == null, "unset drug policies stay null");
            Assert.True(ReferenceEquals(b.PatientFoodPolicy, food), "food policy");
            Assert.True(b.openingHours[0] && !b.openingHours[12] && b.openingHours.Count == GenDate.HoursPerDay, "opening hours");
            Assert.True(a.refusedFactions.SequenceEqual(b.refusedFactions), "refused factions");
            Assert.True(a.DefaultSurgeries.SequenceEqual(b.DefaultSurgeries), "default surgeries");
            Assert.True(a.refusedOperations.SequenceEqual(b.refusedOperations), "refused operations");
        }

        // Given: every public instance field of HospitalMapComponent except Patients, each set to a non-default value.
        // When:  captured and applied to a fresh hospital.
        // Then:  every field arrives. Fails when a new settings field is not saved in ExposeSettings (or the test
        //        cannot build a value for its type: extend AlternativeValue).
        [HospitalTest("Default2: every public settings field of HospitalMapComponent is covered by ExposeSettings")]
        public static void AllSettingsFieldsCovered(TestContext ctx)
        {
            Isolate(ctx);
            var a = Scratch(ctx);
            var fields = typeof(HospitalMapComponent).GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.Name != nameof(HospitalMapComponent.Patients) && !f.IsInitOnly).ToList();
            Assert.True(fields.Count > 10, "found only " + fields.Count + " fields");
            foreach (var f in fields) f.SetValue(a, AlternativeValue(ctx, f, f.GetValue(a)));

            var template = HospitalPolicyTemplate.CaptureFrom(a);
            Assert.NotNull(template, "template");
            var b = Scratch(ctx);
            Assert.True(template.ApplyTo(b), "ApplyTo returned false");

            var missing = fields.Where(f => !SameValue(f.GetValue(a), f.GetValue(b))).Select(f => f.Name).ToList();
            Assert.True(missing.Count == 0, "fields not carried by the template (add them to HospitalMapComponent.ExposeSettings): " + string.Join(", ", missing));
        }

        private static object AlternativeValue(TestContext ctx, FieldInfo f, object current)
        {
            Type t = f.FieldType;
            if (t == typeof(bool)) return !(bool)current;
            if (t == typeof(int)) return (int)current + 7;
            if (t == typeof(string)) return current + "x";
            if (t == typeof(DrugPolicy)) return NewDrugPolicy(ctx);
            if (t == typeof(FoodPolicy)) return NewFoodPolicy(ctx);
            if (t == typeof(List<bool>)) return ((List<bool>)current).Select(x => !x).ToList();
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>) && typeof(Def).IsAssignableFrom(t.GetGenericArguments()[0]))
            {
                Type defType = t.GetGenericArguments()[0];
                var all = ((IEnumerable)typeof(DefDatabase<>).MakeGenericType(defType)
                    .GetProperty("AllDefsListForReading", BindingFlags.Public | BindingFlags.Static).GetValue(null)).Cast<Def>().ToList();
                var currentList = ((IEnumerable)current).Cast<Def>().ToList();
                var pick = all.Take(2).ToList();
                if (pick.SequenceEqual(currentList)) pick = all.Skip(all.Count - 2).ToList();
                var list = (IList)Activator.CreateInstance(t);
                foreach (var d in pick) list.Add(d);
                return list;
            }
            Assert.Fail("Default2 does not know how to build a value for field " + f.Name + " of type " + t + ": extend AlternativeValue");
            return null;
        }

        // Given: a template whose drug policy and food policy are deleted afterwards.
        // When:  it is applied.
        // Then:  the drug slot is null, the food policy is the default one, others unaffected, no errors (a Log.Error fails the test).
        [HospitalTest("Default3: a deleted drug or food policy gives an empty slot / the default food policy")]
        public static void DeletedPolicies(TestContext ctx)
        {
            Isolate(ctx);
            var a = Scratch(ctx);
            var gone = NewDrugPolicy(ctx);
            var kept = NewDrugPolicy(ctx);
            var goneFood = NewFoodPolicy(ctx);
            a.DrugsInfection = gone; a.DrugsSurgery = kept; a.PatientFoodPolicy = goneFood;
            var template = HospitalPolicyTemplate.CaptureFrom(a);
            Assert.NotNull(template, "template");

            Assert.True(Current.Game.drugPolicyDatabase.TryDelete(gone), "could not delete the drug policy");
            Assert.True(Current.Game.foodRestrictionDatabase.TryDelete(goneFood), "could not delete the food policy");

            var b = Scratch(ctx);
            Assert.True(template.ApplyTo(b), "ApplyTo returned false");
            Assert.True(b.DrugsInfection == null, "deleted drug policy must give null");
            Assert.True(ReferenceEquals(b.DrugsSurgery, kept), "kept drug policy");
            Assert.True(ReferenceEquals(b.PatientFoodPolicy, Current.Game.foodRestrictionDatabase.DefaultFoodRestriction()), "deleted food policy must give the default one");
        }

        // Given: a template naming the drug and food policy with the highest id, both deleted; new policies then take the same ids.
        // When:  the template is applied.
        // Then:  the slots stay empty (null / default food policy), not the newer policies that reuse the id.
        [HospitalTest("Default8: a policy whose id was reused by a newer policy is not picked")]
        public static void ReusedPolicyId(TestContext ctx)
        {
            Isolate(ctx);
            var a = Scratch(ctx);
            var drugDb = Current.Game.drugPolicyDatabase;
            var foodDb = Current.Game.foodRestrictionDatabase;
            var oldDrug = drugDb.MakeNewDrugPolicy();
            var oldFood = foodDb.MakeNewFoodRestriction();
            a.DrugsInfection = oldDrug; a.PatientFoodPolicy = oldFood;
            var template = HospitalPolicyTemplate.CaptureFrom(a);
            Assert.NotNull(template, "template");
            int drugId = oldDrug.id, foodId = oldFood.id;

            Assert.True(drugDb.TryDelete(oldDrug), "could not delete the drug policy");
            Assert.True(foodDb.TryDelete(oldFood), "could not delete the food policy");
            var newDrug = NewDrugPolicy(ctx);
            var newFood = NewFoodPolicy(ctx);
            newDrug.label = "Other drug policy"; newFood.label = "Other food policy";
            Assert.Equal(drugId, newDrug.id, "vanilla no longer reuses drug policy ids: the premise of this test is gone");
            Assert.Equal(foodId, newFood.id, "vanilla no longer reuses food policy ids: the premise of this test is gone");

            var b = Scratch(ctx);
            Assert.True(template.ApplyTo(b), "ApplyTo returned false");
            Assert.True(b.DrugsInfection == null, "a newer drug policy with the same id must not be picked");
            Assert.True(ReferenceEquals(b.PatientFoodPolicy, foodDb.DefaultFoodRestriction()), "a newer food policy with the same id must not be picked");
        }

        // Given: the save has a default.
        // When:  a new map component is created while no Scribe session runs (what a new map does).
        // Then:  it has the default's settings.
        [HospitalTest("Default4: a new map component gets the stored default")]
        public static void NewMapGetsDefault(TestContext ctx)
        {
            var gc = Isolate(ctx);
            var a = Scratch(ctx);
            var drug = NewDrugPolicy(ctx);
            a.openForBusiness = true; a.AcceptDanger = true; a.DrugsScars = drug; a.refusedOperations = new List<RecipeDef>();
            gc.DefaultPolicies = HospitalPolicyTemplate.CaptureFrom(a);
            Assert.NotNull(gc.DefaultPolicies, "default");

            var fresh = Scratch(ctx);
            Assert.True(fresh.openForBusiness && fresh.AcceptDanger, "flags from the default");
            Assert.True(ReferenceEquals(fresh.DrugsScars, drug), "drug policy from the default");
            Assert.Equal(0, fresh.refusedOperations.Count, "refused operations from the default (empty)");
            AssertScribeIdle();
        }

        // Given: the save has no default.
        // When:  a new map component is created.
        // Then:  it has the legacy defaults (closed, default hours, default food policy, default refused recipes, no drug policies).
        [HospitalTest("Default5: without a stored default a new map component keeps the legacy defaults")]
        public static void NoDefaultKeepsLegacy(TestContext ctx)
        {
            Isolate(ctx);
            var h = Scratch(ctx);
            Assert.False(h.openForBusiness || h.AcceptSurgery || h.MassCasualties, "flags");
            Assert.True(h.openingHours.SequenceEqual(HospitalMapComponent.DefaultOpeningHours()), "opening hours");
            Assert.True(h.refusedOperations.SequenceEqual(HospitalMapComponent.DefaultRefusedRecipes()), "refused operations");
            Assert.True(ReferenceEquals(h.PatientFoodPolicy, Current.Game.foodRestrictionDatabase.DefaultFoodRestriction()), "food policy");
            Assert.True(h.DrugsAllPatients == null && h.DrugsInfection == null && h.DrugsSurgery == null && h.DrugsInjuries == null && h.DrugsScars == null, "drug policies");
        }

        // Given: a game component holding a default (and one holding none).
        // When:  saved to a temp file with the Scribe and loaded back.
        // Then:  the XML survives, applying it still works, and a missing default stays null.
        [HospitalTest("Default6: the game component default survives save/load")]
        public static void GameComponentSaveLoad(TestContext ctx)
        {
            Isolate(ctx);
            var a = Scratch(ctx);
            a.openForBusiness = true; a.AcceptDanger = true;
            a.refusedDiseases = DefDatabase<HediffDef>.AllDefsListForReading.Take(2).ToList();
            var withDefault = new HospitalGameComponent(Current.Game) { DefaultPolicies = HospitalPolicyTemplate.CaptureFrom(a) };
            var loaded = RoundTrip(withDefault);
            Assert.NotNull(loaded.DefaultPolicies, "default after load");
            Assert.Equal(withDefault.DefaultPolicies.xml, loaded.DefaultPolicies.xml, "template xml");
            var b = Scratch(ctx);
            Assert.True(loaded.DefaultPolicies.ApplyTo(b), "ApplyTo after load");
            Assert.True(b.openForBusiness && b.AcceptDanger && a.refusedDiseases.SequenceEqual(b.refusedDiseases), "applied settings");

            var loadedEmpty = RoundTrip(new HospitalGameComponent(Current.Game));
            Assert.True(loadedEmpty.DefaultPolicies == null, "no default must load as null");
        }

        // Given: a template with an empty XML string.
        // When:  applied.
        // Then:  false, the hospital is unchanged and Scribe is idle.
        [HospitalTest("Default7: an empty template changes nothing")]
        public static void EmptyTemplate(TestContext ctx)
        {
            Isolate(ctx);
            var h = Scratch(ctx);
            h.openForBusiness = true;
            Assert.False(new HospitalPolicyTemplate().ApplyTo(h), "ApplyTo of an empty template");
            Assert.True(h.openForBusiness, "hospital changed by an empty template");
            AssertScribeIdle();
        }

        private static HospitalGameComponent RoundTrip(HospitalGameComponent comp)
        {
            string path = Path.Combine(Path.GetTempPath(), "hospital_defaultpolicy_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                Scribe.saver.InitSaving(path, "root");
                try
                {
                    Scribe_Deep.Look(ref comp, "comp");
                    Scribe.saver.FinalizeSaving();
                }
                catch { Scribe.saver.ForceStop(); throw; }

                HospitalGameComponent loaded = null;
                Scribe.loader.InitLoading(path);
                try
                {
                    Scribe_Deep.Look(ref loaded, "comp", Current.Game);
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

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Hospital;
using Hospital.Compat;
using Hospital.Utilities;
using RimWorld;
using Verse;

namespace HospitalTests
{
    // Auto Surgery Policy compat (AutoSurgeryPolicyCompat). ASP1-ASP4 test Hospital's limits on patient orders and run
    // without the mod. ASP5-ASP7 need Auto Surgery Policy (reached by reflection) and are skipped without it.
    // The test save needs a colonist with a high Medicine skill. The surgery ingredients (ASP1-ASP4, ASP7) are spawned
    // by the tests and removed afterwards, in amounts above what any case needs, so that a rejection is never caused
    // by missing stock.
    public static class AutoSurgeryPolicyTests
    {
        private const string ModKey = global::Hospital.Compat.SupportedMods.AutoSurgeryPolicy;

        private const int SupplyCopies = 10; // surgeries' worth of each ingredient

        // Spawns unforbidden ingredients for the recipe on free cells; each stack is removed in cleanup.
        private static void Supply(TestContext ctx, RecipeDef recipe)
        {
            var map = ctx.Map;
            foreach (var ingredient in recipe.ingredients)
            {
                var allowed = ingredient.filter.AllowedThingDefs
                    .Where(d => ingredient.IsFixedIngredient || recipe.fixedIngredientFilter.Allows(d)).ToList();
                var def = allowed.FirstOrDefault(d => d == ThingDefOf.MedicineIndustrial || d == ThingDefOf.WoodLog) ?? allowed.FirstOrDefault();
                Assert.NotNull(def, "no usable ingredient def for " + recipe.defName);
                int left = (int)Math.Ceiling(ingredient.CountFor(recipe) * SupplyCopies);
                while (left > 0)
                {
                    Assert.True(CellFinder.TryFindRandomCellNear(map.Center, map, 25,
                            c => c.Standable(map) && !c.Fogged(map) && c.GetFirstItem(map) == null, out var cell),
                        "precondition: no free cell for " + def.defName);
                    var thing = ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null);
                    thing.stackCount = Math.Min(left, def.stackLimit);
                    left -= thing.stackCount;
                    GenSpawn.Spawn(thing, cell, map);
                    ctx.Track(thing);
                    thing.SetForbidden(false, false);
                }
            }
        }

        // The recipe, researched and supplied; a colonist who can do it must be in the save.
        private static RecipeDef Recipe(TestContext ctx, string name)
        {
            var recipe = DefDatabase<RecipeDef>.GetNamedSilentFail(name);
            Assert.NotNull(recipe, "RecipeDef " + name + " not found");
            if (!recipe.AvailableNow) TestResearch.EnsureFinished(ctx, recipe);
            Supply(ctx, recipe);
            var rejection = SurgeryUtility.MapStageRejection(ctx.Map, recipe);
            Assert.True(rejection != SurgeryUtility.SurgeryFilter.Skill,
                "precondition: the test save needs a colonist with the skill for " + name);
            Assert.Equal(SurgeryUtility.SurgeryFilter.None, rejection, "precondition: " + name + " after supplying its ingredients");
            return recipe;
        }

        private static (Pawn, HospitalMapComponent) Patient(TestContext ctx)
        {
            ctx.DisableMultiDoctorFastOperation();
            var pawn = VanillaCompatTests.Visitor(ctx, false);
            VanillaCompatTests.Register(ctx, pawn);
            return (pawn, VanillaCompatTests.HospitalOf(ctx));
        }

        private static BodyPartRecord Part(Pawn pawn, string defName, int index = 0)
        {
            return pawn.RaceProps.body.AllParts.Where(p => p.def.defName == defName).ElementAt(index);
        }

        private static void Carcinoma(Pawn pawn, BodyPartRecord part)
        {
            var def = DefDatabase<HediffDef>.GetNamed("Carcinoma");
            pawn.health.AddHediff(HediffMaker.MakeHediff(def, pawn, part), part);
        }

        private static List<BodyPartRecord> Filter(Pawn pawn, HospitalMapComponent hospital, RecipeDef recipe, params BodyPartRecord[] parts)
        {
            return AutoSurgeryPolicyCompat.FilterParts(pawn, hospital, recipe, parts);
        }

        // Given: a patient with a healthy lung and a kidney with a carcinoma.
        // When:  removal of both is filtered.
        // Then:  the healthy lung (harvest) is rejected, the sick kidney (amputation) is kept.
        [HospitalTest("ASP1: patients keep amputation of a diseased part, organ harvesting is rejected")]
        public static void HarvestRejected(TestContext ctx)
        {
            var recipe = Recipe(ctx, "RemoveBodyPart");
            var (pawn, hospital) = Patient(ctx);
            var lung = Part(pawn, "Lung");
            var kidney = Part(pawn, "Kidney");
            Carcinoma(pawn, kidney);

            var accepted = Filter(pawn, hospital, recipe, lung, kidney);
            Assert.True(accepted.Count == 1 && accepted[0] == kidney, "expected only the kidney, got " + string.Join(", ", accepted.Select(p => p.Label)));
        }

        // Given: a patient with both lungs diseased, and a diseased liver.
        // When:  their removal is filtered.
        // Then:  one lung is accepted (not both), the liver is rejected.
        [HospitalTest("ASP2: the last vital organ of a patient is never removed")]
        public static void VitalOrganKept(TestContext ctx)
        {
            var recipe = Recipe(ctx, "RemoveBodyPart");
            var (pawn, hospital) = Patient(ctx);
            var left = Part(pawn, "Lung");
            var right = Part(pawn, "Lung", 1);
            var liver = Part(pawn, "Liver");
            Carcinoma(pawn, left);
            Carcinoma(pawn, right);
            Carcinoma(pawn, liver);

            Assert.Equal(1, Filter(pawn, hospital, recipe, left, right).Count, "lungs accepted");
            Assert.Equal(0, Filter(pawn, hospital, recipe, liver).Count, "liver accepted");
        }

        // Given: a patient with one healthy leg and one missing leg.
        // When:  peg legs for both are filtered; then the patient gets a bionic leg and the peg leg is filtered again.
        // Then:  only the missing leg is accepted; a peg leg never replaces the bionic leg.
        [HospitalTest("ASP3: a worse part never replaces a healthy or better part of a patient")]
        public static void NoDowngrade(TestContext ctx)
        {
            var recipe = Recipe(ctx, "InstallPegLeg");
            var (pawn, hospital) = Patient(ctx);
            var healthy = Part(pawn, "Leg");
            var missing = Part(pawn, "Leg", 1);
            pawn.health.AddHediff(HediffMaker.MakeHediff(HediffDefOf.MissingBodyPart, pawn, missing), missing);

            var accepted = Filter(pawn, hospital, recipe, healthy, missing);
            Assert.True(accepted.Count == 1 && accepted[0] == missing, "expected only the missing leg, got " + accepted.Count);

            var bionic = DefDatabase<HediffDef>.GetNamed("BionicLeg");
            pawn.health.AddHediff(HediffMaker.MakeHediff(bionic, pawn, healthy), healthy);
            Assert.Equal(0, Filter(pawn, hospital, recipe, healthy).Count, "peg leg over a bionic leg");
        }

        // Given: a patient with one free slot below the bill limit and two diseased lungs/kidneys; an execution recipe.
        // When:  they are filtered, again with a full stack, and after the patient is discharged.
        // Then:  one part, then none; the execution is never allowed.
        [HospitalTest("ASP4: patient orders stop at 10 bills, for discharged patients and for executions")]
        public static void LimitsAndExecution(TestContext ctx)
        {
            var recipe = Recipe(ctx, "RemoveBodyPart");
            var (pawn, hospital) = Patient(ctx);
            var lung = Part(pawn, "Lung");
            var kidney = Part(pawn, "Kidney");
            Carcinoma(pawn, lung);
            Carcinoma(pawn, kidney);
            // Filler bills must not share ingredients with the removal (the stock check counts queued bills).
            var filler = DrugUtility.AdministerRecipeFor(DefDatabase<ThingDef>.GetNamed("Beer"));
            Assert.NotNull(filler, "no Administer recipe for Beer");
            while (pawn.health.surgeryBills.Count < DefaultSurgeryUtility.MaxTotalBillsForDefaults - 1)
                pawn.health.surgeryBills.AddBill(new Bill_Medical(filler, new List<Thing>()));

            Assert.Equal(1, Filter(pawn, hospital, recipe, lung, kidney).Count, "parts with one free slot");
            pawn.health.surgeryBills.AddBill(new Bill_Medical(filler, new List<Thing>()));
            Assert.Equal(0, Filter(pawn, hospital, recipe, lung, kidney).Count, "parts with a full stack");
            pawn.health.surgeryBills.Clear();

            foreach (var execution in DefDatabase<RecipeDef>.AllDefs.Where(r => r.workerClass != null && typeof(Recipe_ExecuteByCut).IsAssignableFrom(r.workerClass)))
                Assert.False(AutoSurgeryPolicyCompat.AllowsNonPart(pawn, hospital, execution), execution.defName + " allowed");

            hospital.Patients[pawn].Dismissed = true;
            Assert.Equal(0, Filter(pawn, hospital, recipe, lung).Count, "parts for a discharged patient");
        }

        // ---- with Auto Surgery Policy ----

        private static Type AspType(string name)
        {
            var type = global::HarmonyLib.AccessTools.TypeByName("AutoSurgeryPolicy." + name);
            Assert.NotNull(type, "AutoSurgeryPolicy." + name + " missing");
            return type;
        }

        private static object Manager()
        {
            var type = AspType("AutoSurgeryManager");
            var manager = Current.Game.components.FirstOrDefault(c => type.IsInstanceOfType(c));
            Assert.NotNull(manager, "AutoSurgeryManager not found");
            return manager;
        }

        private static object Field(object o, string name) => o.GetType().GetField(name).GetValue(o);

        // Adds a policy to the mod's list; removed again, and the map's setting restored, in cleanup.
        private static object AddPolicy(TestContext ctx, int id, string label)
        {
            Assert.True(AutoSurgeryPolicyCompat.Active, "compatibility is not active (see the log line at startup)");
            var list = (IList)Field(Manager(), "policies");
            var policy = Activator.CreateInstance(AspType("SurgeryPolicy"), id, label, false);
            list.Add(policy);
            ctx.OnCleanup(() => list.Remove(policy));

            var hospital = VanillaCompatTests.HospitalOf(ctx);
            int oldId = hospital.AutoSurgeryPolicyId;
            string oldLabel = hospital.AutoSurgeryPolicyLabel;
            ctx.OnCleanup(() => hospital.SetAutoSurgeryPolicySynced(oldId, oldLabel));
            return policy;
        }

        private static List<Pawn> Targets()
        {
            var method = AspType("AutoSurgeryManager").GetMethod("GetTargetPawns");
            return ((IEnumerable<Pawn>)method.Invoke(null, new object[] { false })).ToList();
        }

        private static object EffectivePolicy(Pawn pawn)
        {
            return AspType("AutoSurgeryManager").GetMethod("GetEffectivePolicy").Invoke(Manager(), new object[] { pawn });
        }

        // Given: a map policy. When: it is renamed; then deleted and another policy takes its id.
        // Then:  the rename is followed; after the delete nothing is selected.
        [HospitalTest("ASP5: the map setting follows a renamed policy and drops a deleted one, also when its id is reused", RequiresMod = ModKey)]
        public static void SettingResolves(TestContext ctx)
        {
            var policy = AddPolicy(ctx, 9001, "HospitalTest policy");
            var hospital = VanillaCompatTests.HospitalOf(ctx);
            hospital.SetAutoSurgeryPolicy(policy);
            Assert.True(AutoSurgeryPolicyCompat.Resolve(hospital) == policy, "policy not found");

            policy.GetType().GetField("label").SetValue(policy, "HospitalTest renamed");
            Assert.True(AutoSurgeryPolicyCompat.Resolve(hospital) == policy, "renamed policy not found");
            Assert.Equal("HospitalTest renamed", hospital.AutoSurgeryPolicyLabel);

            ((IList)Field(Manager(), "policies")).Remove(policy);
            AddPolicy(ctx, 9001, "HospitalTest other");
            Assert.True(AutoSurgeryPolicyCompat.Resolve(hospital) == null, "a reused id was taken for the deleted policy");
        }

        // Given: a patient and a colonist. When: no map policy, then one is picked.
        // Then:  the patient is processed only with a policy, once, and gets it; the colonist's policy is unchanged.
        [HospitalTest("ASP6: active patients are processed with the map's policy, only when one is picked", RequiresMod = ModKey)]
        public static void PatientsProcessed(TestContext ctx)
        {
            var policy = AddPolicy(ctx, 9002, "HospitalTest policy");
            var (pawn, hospital) = Patient(ctx);
            var colonist = VanillaCompatTests.Colonist(ctx);
            Assert.True(ctx.Map.IsPlayerHome, "precondition: the test map is a player home map");

            hospital.SetAutoSurgeryPolicy(null);
            Assert.False(Targets().Contains(pawn), "patient processed without a policy");
            var colonistPolicy = EffectivePolicy(colonist);

            hospital.SetAutoSurgeryPolicy(policy);
            Assert.Equal(1, Targets().Count(p => p == pawn), "times the patient is listed");
            Assert.True(EffectivePolicy(pawn) == policy, "patient does not get the map's policy");
            Assert.True(EffectivePolicy(colonist) == colonistPolicy, "colonist's policy changed");

            hospital.Patients[pawn].Dismissed = true;
            Assert.False(Targets().Contains(pawn), "discharged patient still processed");
        }

        // Given: a patient and a removal rule; a "last ordered" entry of the patient.
        // When:  the mod asks for the orderable parts; then the patient leaves.
        // Then:  a healthy organ is not offered; the entry is removed.
        [HospitalTest("ASP7: the mod's own part list is limited for patients and their entries are removed on leaving", RequiresMod = ModKey)]
        public static void PartsLimitedAndForgotten(TestContext ctx)
        {
            var recipe = Recipe(ctx, "RemoveBodyPart");
            var (pawn, hospital) = Patient(ctx);
            var rule = Activator.CreateInstance(AspType("SurgeryRule"));
            rule.GetType().GetField("recipe").SetValue(rule, recipe);
            var sick = Part(pawn, "Kidney");
            Carcinoma(pawn, sick);

            var method = AspType("AutoSurgeryWorker").GetMethod("GetOrderableParts");
            var parts = (List<BodyPartRecord>)method.Invoke(null, new[] { pawn, rule });
            Assert.True(parts.Contains(sick), "diseased kidney not offered");
            Assert.False(parts.Contains(Part(pawn, "Lung")), "healthy lung offered");

            var ticks = (Dictionary<string, int>)Field(Manager(), "lastExecutedTicks");
            string key = pawn.ThingID + "_HospitalTest";
            ticks[key] = 1;
            ctx.OnCleanup(() => ticks.Remove(key));
            hospital.PatientLeftTheMap(pawn);
            Assert.False(ticks.ContainsKey(key), "entry kept after the patient left");
        }
    }
}

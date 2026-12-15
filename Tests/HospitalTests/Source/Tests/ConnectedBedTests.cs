using System;
using System.Linq;
using HarmonyLib;
using Hospital;
using Hospital.Billing;
using Hospital.Compat;
using Hospital.Utilities;
using RimWorld;
using Verse;

namespace HospitalTests
{
    // Connected Bed compat (ConnectedBedCompat): paste fed by the bed without a job is billed. The feed itself
    // (CompBedConnector.FeedOccupant) needs a powered pipe net, so the tests open the compat scope by hand and call
    // Thing.Ingested like the mod does. Skipped (RequiresMod) when Connected Bed is not active.
    public static class ConnectedBedTests
    {
        private const string ModKey = SupportedMods.ConnectedBed;

        private static Thing Meal() => ThingMaker.MakeThing(ThingDefOf.MealNutrientPaste);

        // Given: Connected Bed active, compat started. Then: Hospital patches CompBedConnector.FeedOccupant (scope) and Thing.Ingested.
        [HospitalTest("CB1: the Connected Bed feed method and Thing.Ingested carry Hospital patches", RequiresMod = ModKey)]
        public static void PatchesApplied(TestContext ctx)
        {
            var id = HospitalMod.harmonyInstance.Id;
            var feed = AccessTools.Method(AccessTools.TypeByName("zed_0xff.VNPE.CompBedConnector"), "FeedOccupant");
            Assert.NotNull(feed, "CompBedConnector.FeedOccupant not found");
            var info = Harmony.GetPatchInfo(feed);
            Assert.True(info != null && info.Prefixes.Any(p => p.owner == id), "no Hospital prefix on FeedOccupant");
            var ingested = Harmony.GetPatchInfo(AccessTools.Method(typeof(Thing), "Ingested", new[] { typeof(Pawn), typeof(float) }));
            Assert.True(ingested != null && ingested.Postfixes.Any(p => p.owner == id), "no Hospital postfix on Thing.Ingested");
        }

        // Given: a patient, a nutrient paste meal. When: it is ingested inside the feed scope, and once outside. Then: only the
        //        scoped ingest adds PriceFeed(meal) to the bill.
        [HospitalTest("CB2: paste ingested by a patient inside the Connected Bed scope is billed as a feed, outside it is not", RequiresMod = ModKey)]
        public static void PatientFeedBilled(TestContext ctx)
        {
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient);
            var start = data.Bill;

            Meal().Ingested(patient, 1f);
            Assert.True(Math.Abs(data.Bill - start) < 0.01f, "billed outside the scope");

            var meal = Meal();
            var expected = BillingRulesets.Active.PriceFeed(new BillingContext(patient, data, null) { Item = meal });
            ConnectedBedCompat.ScopePrefix();
            try { meal.Ingested(patient, 1f); }
            finally { ConnectedBedCompat.ScopeFinalizer(); }
            Assert.True(expected > 0f, "feed price is 0");
            Assert.True(Math.Abs(data.Bill - start - expected) < 0.01f, "bill delta " + (data.Bill - start) + " vs " + expected);

            Meal().Ingested(patient, 1f);
            Assert.True(Math.Abs(data.Bill - start - expected) < 0.01f, "scope stayed open");
        }

        // Given: a colonist (not a patient). When: paste is ingested inside the scope. Then: no exception, nothing registered.
        [HospitalTest("CB3: paste ingested by a colonist inside the Connected Bed scope is not billed", RequiresMod = ModKey)]
        public static void ColonistNotBilled(TestContext ctx)
        {
            var colonist = VanillaCompatTests.Colonist(ctx);
            ConnectedBedCompat.ScopePrefix();
            try { Meal().Ingested(colonist, 1f); }
            finally { ConnectedBedCompat.ScopeFinalizer(); }
            Assert.True(!colonist.IsPatient(out _), "colonist became a patient");
        }
    }
}

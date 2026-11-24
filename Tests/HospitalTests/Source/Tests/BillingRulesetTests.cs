using Hospital;
using Hospital.Billing;
using Hospital.Patches;
using RimWorld;
using Verse;

namespace HospitalTests
{
    // Billing ruleset framework: registry, active/compare selection, experimental fallback.
    // The numbers of the Original ruleset are pinned in BillingPinTests.
    public static class BillingRulesetTests
    {
        private class StubRuleset : BillingRuleset
        {
            public bool IsExperimental;
            public override string Id => "HospitalTestStub";
            public override string LabelKey => "HospitalBillingRuleset_Original";
            public override bool Experimental => IsExperimental;
            public override float PriceTend(BillingContext c) { return 77f; }
        }

        // Registers a stub and restores settings, dev mode and the registry afterwards.
        private static StubRuleset UseStub(TestContext ctx, bool experimental)
        {
            var settings = HospitalMod.Settings;
            string oldId = settings.BillingRulesetId;
            string oldCompare = settings.BillingCompareRulesetId;
            bool oldDev = Prefs.DevMode;
            var stub = new StubRuleset { IsExperimental = experimental };
            BillingRulesets.AddForTesting(stub);
            ctx.OnCleanup(() =>
            {
                settings.BillingRulesetId = oldId;
                settings.BillingCompareRulesetId = oldCompare;
                Prefs.DevMode = oldDev;
                BillingRulesets.RemoveForTesting(stub);
            });
            return stub;
        }

        private static float TendDelta(TestContext ctx)
        {
            var doctor = VanillaCompatTests.Colonist(ctx);
            var patient = VanillaCompatTests.Visitor(ctx, false);
            var data = VanillaCompatTests.Register(ctx, patient);
            patient.TakeDamage(new DamageInfo(DamageDefOf.Cut, 8f, 999f, -1f, null, patient.RaceProps.body.corePart));
            Assert.True(patient.health.HasHediffsNeedingTend(), "precondition: wound needs tending");
            var medicine = (Medicine)ctx.Track(ThingMaker.MakeThing(ThingDefOf.MedicineHerbal));
            Billing_Tend_Patch.BillPatientsForMedicine.Prefix(doctor, patient, medicine);
            return data.Bill;
        }

        // Given: the registry. When: Original is looked up and the setting holds "Original", an unknown id or an empty id.
        // Then:  Get returns an OriginalRuleset (null for unknown); Active is Original in all three cases.
        [HospitalTest("BillRules1: registry has Original; an unknown or empty saved id falls back to Original")]
        public static void RegistryAndFallback(TestContext ctx)
        {
            var settings = HospitalMod.Settings;
            string old = settings.BillingRulesetId;
            ctx.OnCleanup(() => settings.BillingRulesetId = old);

            Assert.True(BillingRulesets.Get("Original") is OriginalRuleset, "Get(Original) is not an OriginalRuleset");
            Assert.True(BillingRulesets.Get("NoSuchRuleset") == null, "unknown id must give null from Get");
            Assert.True(System.Linq.Enumerable.Contains(BillingRulesets.All, BillingRulesets.Original), "Original missing from All");

            settings.BillingRulesetId = "Original";
            Assert.True(BillingRulesets.Active == BillingRulesets.Original, "Original id");
            settings.BillingRulesetId = "NoSuchRuleset";
            Assert.True(BillingRulesets.Active == BillingRulesets.Original, "unknown id must fall back to Original");
            settings.BillingRulesetId = "";
            Assert.True(BillingRulesets.Active == BillingRulesets.Original, "empty id must fall back to Original");
        }

        // Given: a registered non-experimental stub ruleset that charges 77 per tend.
        // When:  the setting is switched to it and back.
        // Then:  Active changes immediately and a tend is billed 77, then the Original price again.
        [HospitalTest("BillRules2: switching the setting changes the ruleset used by the next charge")]
        public static void SwitchingChangesActive(TestContext ctx)
        {
            var stub = UseStub(ctx, false);
            var settings = HospitalMod.Settings;
            settings.BillingRulesetId = stub.Id;
            Assert.True(BillingRulesets.Active == stub, "stub is not active");
            BillingPinTests.AssertBill(77f, TendDelta(ctx), "tend under stub");
            settings.BillingRulesetId = "Original";
            Assert.True(BillingRulesets.Active == BillingRulesets.Original, "Original is not active again");
            Assert.True(System.Math.Abs(TendDelta(ctx) - 77f) > 0.01f, "Original tend price equals the stub price");
        }

        // Given: an experimental stub selected in the settings.
        // When:  dev mode is on, then off.
        // Then:  on: it is listed and active. off: it is not listed and Active falls back to Original.
        [HospitalTest("BillRules3: an experimental ruleset needs dev mode (listed and active only then)")]
        public static void ExperimentalNeedsDevMode(TestContext ctx)
        {
            var stub = UseStub(ctx, true);
            HospitalMod.Settings.BillingRulesetId = stub.Id;
            Prefs.DevMode = true;
            Assert.True(BillingRulesets.Active == stub, "experimental ruleset inactive in dev mode");
            Assert.True(System.Linq.Enumerable.Contains(BillingRulesets.Selectable, stub), "experimental ruleset not listed in dev mode");
            Prefs.DevMode = false;
            Assert.True(BillingRulesets.Active == BillingRulesets.Original, "experimental ruleset active without dev mode");
            Assert.False(System.Linq.Enumerable.Contains(BillingRulesets.Selectable, stub), "experimental ruleset listed without dev mode");
        }

        // Given: Original active and a stub (77 per tend) selected as the comparison ruleset in dev mode.
        // When:  a patient is tended.
        // Then:  the bill is the same as without the comparison; the comparison ruleset is reported as Compare only in dev mode.
        [HospitalTest("BillRules4: the comparison ruleset is log-only and never changes a bill")]
        public static void CompareDoesNotChangeBill(TestContext ctx)
        {
            float without = TendDelta(ctx);
            var stub = UseStub(ctx, false);
            var settings = HospitalMod.Settings;
            settings.BillingRulesetId = "Original";
            settings.BillingCompareRulesetId = stub.Id;
            Prefs.DevMode = true;
            Assert.True(BillingRulesets.Compare == stub, "comparison ruleset not reported in dev mode");
            Assert.Equal(without, TendDelta(ctx), "bill changed by the comparison ruleset");
            Prefs.DevMode = false;
            Assert.True(BillingRulesets.Compare == null, "comparison active without dev mode");
            Assert.Equal(without, TendDelta(ctx), "bill changed with dev mode off");
        }
    }
}

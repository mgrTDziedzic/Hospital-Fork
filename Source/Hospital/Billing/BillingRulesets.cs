using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace Hospital.Billing
{
    /// <summary>
    /// Registry of billing rulesets. Rulesets are never removed (settings depend on their ids);
    /// the test hooks below exist only for the test mod.
    /// </summary>
    public static class BillingRulesets
    {
        private static readonly List<BillingRuleset> all = new List<BillingRuleset> { new OriginalRuleset() };
        private static readonly HashSet<string> warned = new HashSet<string>();

        public static IReadOnlyList<BillingRuleset> All => all;

        public static BillingRuleset Original => all[0];

        /// <summary>Rulesets offered in the settings: experimental ones only in dev mode.</summary>
        public static IEnumerable<BillingRuleset> Selectable => all.Where(r => !r.Experimental || Prefs.DevMode);

        /// <summary>The ruleset with this id, or null.</summary>
        public static BillingRuleset Get(string id)
        {
            if (id.NullOrEmpty()) return null;
            for (int i = 0; i < all.Count; i++)
                if (all[i].Id == id) return all[i];
            return null;
        }

        /// <summary>
        /// The ruleset chosen in the settings. Unknown id (e.g. from a newer version): Original, one warning.
        /// Experimental ruleset without dev mode: Original, one info line.
        /// </summary>
        public static BillingRuleset Active
        {
            get
            {
                string id = HospitalMod.Settings?.BillingRulesetId;
                var ruleset = Get(id);
                if (ruleset == null)
                {
                    if (warned.Add("unknown:" + id))
                        Log.Warning("[Hospital] Unknown billing ruleset '" + id + "', using Original.");
                    return Original;
                }
                if (ruleset.Experimental && !Prefs.DevMode)
                {
                    if (warned.Add("experimental:" + id))
                        Log.Message("[Hospital] Billing ruleset '" + id + "' is experimental and needs dev mode, using Original.");
                    return Original;
                }
                return ruleset;
            }
        }

        /// <summary>The dev-only comparison ruleset (log only, never changes a bill); null when off, not in dev mode, unknown or equal to the active one.</summary>
        public static BillingRuleset Compare
        {
            get
            {
                if (!Prefs.DevMode) return null;
                var ruleset = Get(HospitalMod.Settings?.BillingCompareRulesetId);
                return ruleset == null || ruleset == Active ? null : ruleset;
            }
        }

        /// <summary>What the comparison ruleset would charge for the same event; null when no comparison is on.</summary>
        public static float? ComparePrice(Func<BillingRuleset, float> price)
        {
            var other = Compare;
            return other == null ? (float?)null : price(other);
        }

        /// <summary>Sets the starting bill of a new patient from the active ruleset.</summary>
        public static void ApplyBaseFee(Pawn pawn, PatientData data)
        {
            data.Bill = Active.BaseFee(new BillingContext(pawn, data));
        }

        /// <summary>Test hook: adds a ruleset (e.g. an experimental stub). Remove it again with <see cref="RemoveForTesting"/>.</summary>
        public static void AddForTesting(BillingRuleset ruleset)
        {
            if (Get(ruleset.Id) == null) all.Add(ruleset);
            warned.Clear();
        }

        /// <summary>Test hook: removes a ruleset added with <see cref="AddForTesting"/> (never the built-in Original).</summary>
        public static void RemoveForTesting(BillingRuleset ruleset)
        {
            if (ruleset == Original) return;
            all.Remove(ruleset);
            warned.Clear();
        }
    }
}

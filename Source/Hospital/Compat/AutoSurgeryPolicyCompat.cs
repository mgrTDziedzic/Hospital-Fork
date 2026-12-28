using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Hospital.Utilities;
using RimWorld;
using Verse;

namespace Hospital.Compat;

// Auto Surgery Policy (tlupatac.AutoSurgeryPolicy) soft compatibility, by reflection on type names (no assembly reference).
// The mod orders surgeries from its policies for colonists, prisoners and colony animals. With a policy picked in
// Hospital Policies (per map, default none) active patients are processed too:
//   - AutoSurgeryManager.GetTargetPawns(false) also yields those patients,
//   - AutoSurgeryManager.GetEffectivePolicy returns the map's policy for them,
//   - AutoSurgeryWorker.GetOrderableParts / CanOrderNonPartSurgery are limited for patients (see the Filter methods).
// The mod's hourly check, conditions, intervals and pawn status window then include patients.
// Mod absent: nothing happens and nothing is logged. Present: one info line at startup. API changed or an exception:
// one info line, no further patients are processed (the surgery limits stay closed for patients).
public static class AutoSurgeryPolicyCompat
{
    private const string Namespace = "AutoSurgeryPolicy.";

    private static bool enabled, failed;

    private static Type managerType;
    private static FieldInfo policiesField, lastExecutedField, idField, labelField, animalField, recipeField;

    // True when the mod is present and its API matched: the settings row is shown and patients are processed.
    public static bool Active => enabled && !failed;

    // Called once at startup (HospitalMod).
    public static void Startup()
    {
        var key = SupportedMods.AutoSurgeryPolicy;
        if (!SupportedMods.IsActive(key)) return;
        var label = SupportedMods.DisplayName(key) + " (" + SupportedMods.ActiveId(key) + ")";
        try
        {
            managerType = AccessTools.TypeByName(Namespace + "AutoSurgeryManager");
            var policyType = AccessTools.TypeByName(Namespace + "SurgeryPolicy");
            var ruleType = AccessTools.TypeByName(Namespace + "SurgeryRule");
            var workerType = AccessTools.TypeByName(Namespace + "AutoSurgeryWorker");
            if (managerType == null || policyType == null || ruleType == null || workerType == null)
            {
                Log.Message("[Hospital] " + label + " detected, but its API differs: compatibility disabled");
                return;
            }

            const BindingFlags instance = BindingFlags.Public | BindingFlags.Instance;
            const BindingFlags statics = BindingFlags.Public | BindingFlags.Static;
            policiesField = managerType.GetField("policies", instance);
            lastExecutedField = managerType.GetField("lastExecutedTicks", instance);
            idField = policyType.GetField("id", instance);
            labelField = policyType.GetField("label", instance);
            animalField = policyType.GetField("isAnimalPolicy", instance);
            recipeField = ruleType.GetField("recipe", instance);
            var targets = managerType.GetMethod("GetTargetPawns", statics, null, new[] { typeof(bool) }, null);
            var effective = managerType.GetMethod("GetEffectivePolicy", instance, null, new[] { typeof(Pawn) }, null);
            var parts = workerType.GetMethod("GetOrderableParts", statics, null, new[] { typeof(Pawn), ruleType }, null);
            var nonPart = workerType.GetMethod("CanOrderNonPartSurgery", statics, null, new[] { typeof(Pawn), ruleType }, null);

            if (policiesField == null || !typeof(IList).IsAssignableFrom(policiesField.FieldType)
                || lastExecutedField?.FieldType != typeof(Dictionary<string, int>)
                || idField?.FieldType != typeof(int) || labelField?.FieldType != typeof(string)
                || animalField?.FieldType != typeof(bool) || recipeField?.FieldType != typeof(RecipeDef)
                || targets?.ReturnType != typeof(IEnumerable<Pawn>) || effective?.ReturnType != policyType
                || parts?.ReturnType != typeof(List<BodyPartRecord>) || nonPart?.ReturnType != typeof(bool)
                || !Named(targets, "animals") || !Named(effective, "pawn") || !Named(parts, "pawn", "rule") || !Named(nonPart, "pawn", "rule"))
            {
                Log.Message("[Hospital] " + label + " detected, but its API differs: compatibility disabled");
                return;
            }

            // The limits first and the patient list last: patients are never processed without the limits.
            var harmony = HospitalMod.harmonyInstance;
            harmony.Patch(parts, postfix: new HarmonyMethod(typeof(AutoSurgeryPolicyCompat), nameof(OrderablePartsPostfix)));
            harmony.Patch(nonPart, postfix: new HarmonyMethod(typeof(AutoSurgeryPolicyCompat), nameof(NonPartPostfix)));
            harmony.Patch(effective, postfix: new HarmonyMethod(typeof(AutoSurgeryPolicyCompat), nameof(EffectivePolicyPostfix)));
            harmony.Patch(targets, postfix: new HarmonyMethod(typeof(AutoSurgeryPolicyCompat), nameof(TargetPawnsPostfix)));
            enabled = true;
            Log.Message("[Hospital] " + label + " detected, compatibility enabled");
        }
        catch (Exception e)
        {
            Log.Message("[Hospital] " + label + " detected, but compatibility failed to start and is disabled: " + e.GetType().Name);
        }
    }

    // Harmony matches patch arguments by name.
    private static bool Named(MethodInfo method, params string[] names)
    {
        return method.GetParameters().Select(p => p.Name).SequenceEqual(names);
    }

    private static void Fail(Exception e)
    {
        if (failed) return;
        failed = true;
        Log.Message("[Hospital] Auto Surgery Policy compatibility disabled after an error: " + e.GetType().Name);
    }

    // ---- policies ----

    private static object Manager() => Current.Game?.components.FirstOrDefault(c => managerType.IsInstanceOfType(c));

    private static IList AllPolicies()
    {
        var manager = Manager();
        return manager == null ? null : policiesField.GetValue(manager) as IList;
    }

    public static int IdOf(object policy) => (int)idField.GetValue(policy);
    public static string LabelOf(object policy) => (string)labelField.GetValue(policy);

    // The non-animal policies of the save (the choices of the setting).
    public static List<object> PlayerPolicies()
    {
        var result = new List<object>();
        if (!Active) return result;
        try
        {
            var all = AllPolicies();
            if (all == null) return result;
            foreach (var policy in all)
                if (policy != null && !(bool)animalField.GetValue(policy)) result.Add(policy);
        }
        catch (Exception e) { Fail(e); }
        return result;
    }

    // The policy picked for the map's patients, or null. Stored as id + label: the mod gives the id of a deleted
    // policy to the next new one, so both must match. The policy object found is remembered (not saved); as long
    // as it exists a rename only updates the stored label (also done right before saving).
    public static object Resolve(HospitalMapComponent hospital)
    {
        if (!Active || hospital == null || hospital.AutoSurgeryPolicyId < 0) return null;
        try
        {
            var all = AllPolicies();
            if (all == null) return null;
            var known = hospital.AutoSurgeryPolicyInstance;
            if (known != null && all.Contains(known) && IdOf(known) == hospital.AutoSurgeryPolicyId)
            {
                hospital.AutoSurgeryPolicyLabel = LabelOf(known);
                return known;
            }
            hospital.AutoSurgeryPolicyInstance = null;
            foreach (var policy in all)
            {
                if (policy == null || (bool)animalField.GetValue(policy)) continue;
                if (IdOf(policy) != hospital.AutoSurgeryPolicyId || LabelOf(policy) != hospital.AutoSurgeryPolicyLabel) continue;
                hospital.AutoSurgeryPolicyInstance = policy;
                return policy;
            }
        }
        catch (Exception e) { Fail(e); }
        return null;
    }

    // ---- patients ----

    // A registered patient (also discharged) that is not the colony's own pawn or prisoner: the surgery limits apply.
    private static bool IsLimited(Pawn pawn, out HospitalMapComponent hospital)
    {
        hospital = null;
        return pawn != null && !pawn.IsColonist && !pawn.IsPrisonerOfColony && pawn.IsPatient(out hospital);
    }

    // An active, spawned patient: processed by the policies.
    private static bool IsProcessed(Pawn pawn, out HospitalMapComponent hospital)
    {
        return IsLimited(pawn, out hospital) && pawn.Spawned && !pawn.Dead
               && hospital.GetPatientData(pawn, out var data) && !data.Dismissed;
    }

    private static List<Pawn> PatientsToProcess()
    {
        var result = new List<Pawn>();
        try
        {
            foreach (var map in Find.Maps)
            {
                if (!map.IsPlayerHome) continue; // as the mod does for its own pawns
                var hospital = PatientUtility.HospitalOf(map);
                if (hospital == null || Resolve(hospital) == null) continue;
                foreach (var pawn in hospital.Patients.Keys)
                    if (IsProcessed(pawn, out var own) && own == hospital) result.Add(pawn);
            }
        }
        catch (Exception e)
        {
            Fail(e);
            result.Clear();
        }
        return result;
    }

    // ---- patches ----

    public static void TargetPawnsPostfix(bool animals, ref IEnumerable<Pawn> __result)
    {
        if (animals || failed || __result == null) return;
        __result = WithPatients(__result);
    }

    private static IEnumerable<Pawn> WithPatients(IEnumerable<Pawn> original)
    {
        var seen = new HashSet<Pawn>();
        foreach (var pawn in original)
        {
            seen.Add(pawn);
            yield return pawn;
        }
        foreach (var pawn in PatientsToProcess())
            if (seen.Add(pawn)) yield return pawn;
    }

    public static void EffectivePolicyPostfix(Pawn pawn, ref object __result)
    {
        if (failed) return;
        try
        {
            if (!IsProcessed(pawn, out var hospital)) return;
            var policy = Resolve(hospital);
            if (policy != null) __result = policy;
        }
        catch (Exception e) { Fail(e); }
    }

    // The two limit patches stay closed for patients after a failure.
    public static void OrderablePartsPostfix(Pawn pawn, object rule, ref List<BodyPartRecord> __result)
    {
        if (__result == null || __result.Count == 0) return;
        HospitalMapComponent hospital;
        try
        {
            if (!IsLimited(pawn, out hospital)) return;
        }
        catch (Exception e) { Fail(e); return; }
        try
        {
            __result = failed
                ? new List<BodyPartRecord>()
                : FilterParts(pawn, hospital, (RecipeDef)recipeField.GetValue(rule), __result);
        }
        catch (Exception e)
        {
            Fail(e);
            __result = new List<BodyPartRecord>();
        }
    }

    public static void NonPartPostfix(Pawn pawn, object rule, ref bool __result)
    {
        if (!__result) return;
        HospitalMapComponent hospital;
        try
        {
            if (!IsLimited(pawn, out hospital)) return;
        }
        catch (Exception e) { Fail(e); return; }
        try
        {
            __result = !failed && AllowsNonPart(pawn, hospital, (RecipeDef)recipeField.GetValue(rule));
        }
        catch (Exception e)
        {
            Fail(e);
            __result = false;
        }
    }

    // ---- limits for patients (no Auto Surgery Policy types: testable without the mod) ----

    // Surgeries that are never ordered on a patient: violations, executions, hemogen extraction and implant removal.
    public static bool IsBlockedRecipe(RecipeDef recipe)
    {
        if (recipe == null || recipe.isViolation) return true;
        var worker = recipe.Worker;
        return worker is Recipe_ExecuteByCut || worker is Recipe_ExtractHemogen || worker is Recipe_RemoveImplant;
    }

    // Discharged patients, blocked recipes, missing research, skill or ingredients, or a full bill stack.
    private static bool Orderable(Pawn pawn, HospitalMapComponent hospital, RecipeDef recipe)
    {
        return hospital.GetPatientData(pawn, out var data) && !data.Dismissed
               && !IsBlockedRecipe(recipe)
               && pawn.health.surgeryBills.Count < DefaultSurgeryUtility.MaxTotalBillsForDefaults
               && DefaultSurgeryUtility.FeasibilityRejection(pawn, recipe) == DefaultSurgeryUtility.Rejection.None;
    }

    // The parts a patient may get a bill for. The mod orders all returned parts at once, so the list as a whole fits
    // the free bill slots and the stock.
    public static List<BodyPartRecord> FilterParts(Pawn pawn, HospitalMapComponent hospital, RecipeDef recipe, IEnumerable<BodyPartRecord> parts)
    {
        var accepted = new List<BodyPartRecord>();
        if (!Orderable(pawn, hospital, recipe)) return accepted;
        int slots = DefaultSurgeryUtility.MaxTotalBillsForDefaults - pawn.health.surgeryBills.Count;
        var queued = DefaultSurgeryUtility.QueuedRecipes(pawn, hospital);
        var stock = DefaultSurgeryUtility.StockThings(pawn.Map);
        var removed = PartsBeingRemoved(pawn);
        foreach (var part in parts)
        {
            if (accepted.Count >= slots) break;
            if (IsBlockedPart(pawn, recipe, part, removed)) continue;
            if (!DefaultSurgeryUtility.HasEnoughStock(stock, recipe, queued)) break;
            accepted.Add(part);
            queued.Add(recipe);
            if (recipe.Worker is Recipe_RemoveBodyPart) removed.UnionWith(part.GetPartAndAllChildParts());
        }
        return accepted;
    }

    public static bool AllowsNonPart(Pawn pawn, HospitalMapComponent hospital, RecipeDef recipe)
    {
        return Orderable(pawn, hospital, recipe)
               && !recipe.Worker.IsViolationOnPawn(pawn, null, Faction.OfPlayer)
               && DefaultSurgeryUtility.HasEnoughStock(DefaultSurgeryUtility.StockThings(pawn.Map), recipe,
                   DefaultSurgeryUtility.QueuedRecipes(pawn, hospital));
    }

    // Violations, organ harvests, lethal removals and replacements that take a better part from the patient.
    // IsViolationOnPawn alone is not enough: Hospital returns false for patients in the base and install workers
    // (so the player can treat them), so the install rule of vanilla is repeated here.
    private static bool IsBlockedPart(Pawn pawn, RecipeDef recipe, BodyPartRecord part, HashSet<BodyPartRecord> removed)
    {
        var worker = recipe.Worker;
        if (worker.IsViolationOnPawn(pawn, part, Faction.OfPlayer)) return true;
        if (worker is Recipe_RemoveBodyPart)
            return HealthUtility.PartRemovalIntent(pawn, part) == BodyPartRemovalIntent.Harvest || IsLethalRemoval(pawn, part, removed);

        var added = recipe.addsHediff;
        if (worker is Recipe_InstallArtificialBodyPart && added?.hediffClass != null && typeof(Hediff_AddedPart).IsAssignableFrom(added.hediffClass))
        {
            float efficiency = added.addedPartProps?.partEfficiency ?? 1f;
            var current = pawn.health.hediffSet.hediffs.FirstOrDefault(h => h is Hediff_AddedPart && h.Part == part);
            if (current != null) return (current.def.addedPartProps?.partEfficiency ?? 1f) >= efficiency;
            if (added.addedPartProps != null && added.addedPartProps.betterThanNatural) return false;
            return HealthUtility.PartRemovalIntent(pawn, part) == BodyPartRemovalIntent.Harvest;
        }
        return false;
    }

    private static HashSet<BodyPartRecord> PartsBeingRemoved(Pawn pawn)
    {
        var result = new HashSet<BodyPartRecord>();
        foreach (var bill in pawn.health.surgeryBills.Bills.OfType<Bill_Medical>())
            if (bill.Part != null && bill.recipe?.Worker is Recipe_RemoveBodyPart)
                result.UnionWith(bill.Part.GetPartAndAllChildParts());
        return result;
    }

    // Removing the part (after the ones already due for removal) would leave no part of a vital kind.
    private static bool IsLethalRemoval(Pawn pawn, BodyPartRecord part, HashSet<BodyPartRecord> removed)
    {
        var vital = new[]
        {
            BodyPartTagDefOf.ConsciousnessSource, BodyPartTagDefOf.BloodPumpingSource, BodyPartTagDefOf.BloodFiltrationSource,
            BodyPartTagDefOf.BloodFiltrationLiver, BodyPartTagDefOf.BloodFiltrationKidney, BodyPartTagDefOf.BreathingSource,
            BodyPartTagDefOf.BreathingPathway, BodyPartTagDefOf.MetabolismSource
        };
        var gone = new HashSet<BodyPartRecord>(part.GetPartAndAllChildParts());
        var present = pawn.health.hediffSet.GetNotMissingParts().ToList();
        foreach (var tag in vital)
        {
            if (!gone.Any(p => p.def.tags.Contains(tag))) continue;
            if (!present.Any(p => !gone.Contains(p) && !removed.Contains(p) && p.def.tags.Contains(tag))) return true;
        }
        return false;
    }

    // ---- cleanup ----

    // The mod keeps one "last ordered" entry per pawn and rule and never removes them: drop a former patient's.
    public static void ForgetPatient(Pawn pawn)
    {
        if (!Active || pawn == null) return;
        try
        {
            var manager = Manager();
            if (manager == null || !(lastExecutedField.GetValue(manager) is Dictionary<string, int> ticks) || ticks.Count == 0) return;
            string prefix = pawn.ThingID + "_";
            foreach (var key in ticks.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
                ticks.Remove(key);
        }
        catch (Exception e) { Fail(e); }
    }
}

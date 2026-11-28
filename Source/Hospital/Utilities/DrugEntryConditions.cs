using System.Runtime.CompilerServices;
using RimWorld;
using UnityEngine;
using Verse;

namespace Hospital.Utilities;

/// <summary>The three extra conditions an entry of a vanilla drug policy can carry.</summary>
public enum DrugConditionKind
{
    Pain = 0,
    Severity = 1,
    Lead = 2
}

/// <summary>
/// Extra per-entry conditions for vanilla <see cref="DrugPolicyEntry"/> (minimum pain, minimum disease severity,
/// minimum disease lead over immunity). Stored in a side table, saved by a Harmony postfix on the entry's ExposeData
/// (nodes hospital_minPain / hospital_minDiseaseSeverity / hospital_minDiseaseLead, written only when above 0).
/// Inclusive minimum: the drug is allowed when value >= X. 0 = no requirement. Used by patient drug policies
/// (DrugUtility.EntryDue) and by colonists (postfix on Pawn_DrugPolicyTracker.AllowedToTakeScheduledNow).
/// </summary>
public static class DrugEntryConditions
{
    public const string PainNode = "hospital_minPain";
    public const string SeverityNode = "hospital_minDiseaseSeverity";
    public const string LeadNode = "hospital_minDiseaseLead";

    // Float tolerance so a value exactly on the boundary still counts (severity / lethalSeverity is not exact).
    private const float Epsilon = 0.0001f;

    private class Conditions
    {
        public float Pain, Severity, Lead;
        public bool Any => Pain > 0f || Severity > 0f || Lead > 0f;
    }

    private static readonly ConditionalWeakTable<DrugPolicyEntry, Conditions> table = new ConditionalWeakTable<DrugPolicyEntry, Conditions>();

    /// <summary>Whole percents in 0..1 (the stored precision).</summary>
    public static float Sanitize(float value)
    {
        if (float.IsNaN(value)) return 0f;
        return Mathf.Clamp01(Mathf.Round(value * 100f) / 100f);
    }

    public static float Get(DrugPolicyEntry entry, DrugConditionKind kind)
    {
        if (entry == null || !table.TryGetValue(entry, out var c)) return 0f;
        switch (kind)
        {
            case DrugConditionKind.Pain: return c.Pain;
            case DrugConditionKind.Severity: return c.Severity;
            default: return c.Lead;
        }
    }

    public static bool HasAny(DrugPolicyEntry entry) => entry != null && table.TryGetValue(entry, out var c) && c.Any;

    public static void Set(DrugPolicyEntry entry, DrugConditionKind kind, float value)
    {
        if (entry == null) return;
        value = Sanitize(value);
        if (!table.TryGetValue(entry, out var c))
        {
            if (value <= 0f) return;
            c = new Conditions();
            table.Add(entry, c);
        }
        switch (kind)
        {
            case DrugConditionKind.Pain: c.Pain = value; break;
            case DrugConditionKind.Severity: c.Severity = value; break;
            default: c.Lead = value; break;
        }
    }

    public static void SetAll(DrugPolicyEntry entry, float pain, float severity, float lead)
    {
        Set(entry, DrugConditionKind.Pain, pain);
        Set(entry, DrugConditionKind.Severity, severity);
        Set(entry, DrugConditionKind.Lead, lead);
    }

    public static void CopyConditions(DrugPolicyEntry from, DrugPolicyEntry to)
    {
        SetAll(to, Get(from, DrugConditionKind.Pain), Get(from, DrugConditionKind.Severity), Get(from, DrugConditionKind.Lead));
    }

    /// <summary>Are all active conditions of the entry met for this pawn? A condition at 0 is skipped (no requirement).</summary>
    public static bool Met(DrugPolicyEntry entry, Pawn pawn)
    {
        if (entry == null || !table.TryGetValue(entry, out var c) || !c.Any) return true;
        if (pawn?.health?.hediffSet == null) return false;
        if (c.Pain > 0f && pawn.health.hediffSet.PainTotal + Epsilon < c.Pain) return false;
        if (c.Severity > 0f || c.Lead > 0f)
        {
            bool severityOk = c.Severity <= 0f, leadOk = c.Lead <= 0f;
            var hediffs = pawn.health.hediffSet.hediffs;
            for (int i = 0; i < hediffs.Count && !(severityOk && leadOk); i++)
            {
                var hediff = hediffs[i];
                var immunizable = hediff.TryGetComp<HediffComp_Immunizable>();
                if (immunizable == null || immunizable.FullyImmune) continue;
                float severity = NormalizedSeverity(hediff);
                if (severity + Epsilon >= c.Severity) severityOk = true;
                if (severity - immunizable.Immunity + Epsilon >= c.Lead) leadOk = true;
            }
            if (!severityOk || !leadOk) return false;
        }
        return true;
    }

    /// <summary>Severity as a fraction of the level at which the hediff kills (maxSeverity as a fallback, else raw).</summary>
    public static float NormalizedSeverity(Hediff hediff)
    {
        var def = hediff.def;
        float max = def.lethalSeverity > 0f ? def.lethalSeverity : (def.maxSeverity > 0f && def.maxSeverity < 1000f ? def.maxSeverity : 1f);
        return hediff.Severity / max;
    }

    /// <summary>Lines for the tooltip: one per active condition ("Minimum pain: 30%").</summary>
    public static string Describe(DrugPolicyEntry entry)
    {
        var sb = new System.Text.StringBuilder();
        foreach (DrugConditionKind kind in System.Enum.GetValues(typeof(DrugConditionKind)))
        {
            float v = Get(entry, kind);
            if (v <= 0f) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(Label(kind)).Append(": ").Append(v.ToStringPercent());
        }
        return sb.ToString();
    }

    public static string Label(DrugConditionKind kind)
    {
        switch (kind)
        {
            case DrugConditionKind.Pain: return "HospitalCondPain".Translate();
            case DrugConditionKind.Severity: return "HospitalCondSeverity".Translate();
            default: return "HospitalCondLead".Translate();
        }
    }

    public static string Tooltip(DrugConditionKind kind)
    {
        switch (kind)
        {
            case DrugConditionKind.Pain: return "HospitalCondPainTip".Translate();
            case DrugConditionKind.Severity: return "HospitalCondSeverityTip".Translate();
            default: return "HospitalCondLeadTip".Translate();
        }
    }

    /// <summary>The policy that owns this entry, or null.</summary>
    public static DrugPolicy PolicyOf(DrugPolicyEntry entry)
    {
        var db = Current.Game?.drugPolicyDatabase;
        if (db == null || entry == null) return null;
        foreach (var policy in db.AllPolicies)
            for (int i = 0; i < policy.Count; i++)
                if (policy[i] == entry) return policy;
        return null;
    }

    /// <summary>
    /// Multiplayer sync method (plain ints/strings/floats): sets one condition of one entry, found by policy id + drug defName.
    /// </summary>
    public static void SetSynced(int policyId, string drugDefName, int kind, float value)
    {
        var db = Current.Game?.drugPolicyDatabase;
        if (db == null || drugDefName == null || kind < 0 || kind > 2) return;
        DrugPolicy policy = null;
        foreach (var p in db.AllPolicies) if (p.id == policyId) { policy = p; break; }
        var drug = DefDatabase<ThingDef>.GetNamedSilentFail(drugDefName);
        if (policy == null || drug == null) return;
        for (int i = 0; i < policy.Count; i++)
        {
            var entry = policy[i];
            if (entry != null && entry.drug == drug) { Set(entry, (DrugConditionKind)kind, value); return; }
        }
    }

    public static void Edit(DrugPolicy policy, DrugPolicyEntry entry, DrugConditionKind kind, float value)
    {
        if (policy == null || entry?.drug == null) return;
        SetSynced(policy.id, entry.drug.defName, (int)kind, value);
    }
}

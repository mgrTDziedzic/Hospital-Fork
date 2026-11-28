using System;
using System.Reflection;
using HarmonyLib;
using Hospital.Utilities;
using RimWorld;
using UnityEngine;
using Verse;

namespace Hospital.Patches;

// Saves the extra drug-policy conditions with the entry (see DrugEntryConditions). Unknown nodes are ignored by vanilla,
// so removing the mod does not break saves.
[HarmonyPatch(typeof(DrugPolicyEntry), nameof(DrugPolicyEntry.ExposeData))]
public static class DrugPolicyEntry_ExposeData_Patch
{
    public static void Postfix(DrugPolicyEntry __instance)
    {
        float pain = DrugEntryConditions.Get(__instance, DrugConditionKind.Pain);
        float severity = DrugEntryConditions.Get(__instance, DrugConditionKind.Severity);
        float lead = DrugEntryConditions.Get(__instance, DrugConditionKind.Lead);
        Scribe_Values.Look(ref pain, DrugEntryConditions.PainNode, 0f);
        Scribe_Values.Look(ref severity, DrugEntryConditions.SeverityNode, 0f);
        Scribe_Values.Look(ref lead, DrugEntryConditions.LeadNode, 0f);
        if (Scribe.mode == LoadSaveMode.LoadingVars) DrugEntryConditions.SetAll(__instance, pain, severity, lead);
    }
}

[HarmonyPatch(typeof(DrugPolicyEntry), nameof(DrugPolicyEntry.CopyFrom))]
public static class DrugPolicyEntry_CopyFrom_Patch
{
    public static void Postfix(DrugPolicyEntry __instance, DrugPolicyEntry other)
    {
        DrugEntryConditions.CopyConditions(other, __instance);
    }
}

// Colonists: a scheduled drug is also held back while the entry's conditions are not met.
[HarmonyPatch(typeof(Pawn_DrugPolicyTracker), nameof(Pawn_DrugPolicyTracker.AllowedToTakeScheduledNow))]
public static class Pawn_DrugPolicyTracker_AllowedToTakeScheduledNow_Patch
{
    public static void Postfix(Pawn_DrugPolicyTracker __instance, ThingDef thingDef, Pawn ___pawn, ref bool __result)
    {
        if (!__result) return;
        var entry = __instance.CurrentPolicy?[thingDef];
        if (entry != null && !DrugEntryConditions.Met(entry, ___pawn)) __result = false;
    }
}

// Drug policy dialog: a small button on every row with "scheduled" ticked opens the conditions window.
// Vanilla layout has no free column, so the button sits at the right end of the drug name column.
// If the method is missing or changes (other game version), the button is skipped; conditions still work from saved data.
[HarmonyPatch]
public static class Dialog_ManageDrugPolicies_DoEntryRow_Patch
{
    private const float ButtonWidth = 28f;
    private const float ButtonHeight = 20f;
    private static readonly Color ActiveColor = new Color(1f, 0.8f, 0.3f);
    private static bool failed;

    static MethodBase TargetMethod() => AccessTools.Method(typeof(Dialog_ManageDrugPolicies), "DoEntryRow", new[] { typeof(Rect), typeof(DrugPolicyEntry), typeof(int) });

    static bool Prepare(MethodBase original)
    {
        if (original != null) return true;
        if (TargetMethod() != null) return true;
        Log.Message("Hospital: the drug policy dialog differs from the expected layout, condition buttons are off (conditions still apply)");
        return false;
    }

    public static void Postfix(Rect rect, DrugPolicyEntry entry)
    {
        if (failed || entry == null || !entry.allowScheduled) return;
        try
        {
            // same math as Dialog_ManageDrugPolicies.CalculateColumnsWidths
            float nameWidth = (rect.width - 27f - 108f) * 0.25f;
            var button = new Rect(rect.x + 27f + nameWidth - ButtonWidth - 2f, rect.y + (rect.height - ButtonHeight) / 2f, ButtonWidth, ButtonHeight);
            bool active = DrugEntryConditions.HasAny(entry);
            string tip = active
                ? "HospitalCondButtonTipActive".Translate() + "\n" + DrugEntryConditions.Describe(entry)
                : "HospitalCondButtonTip".Translate().ToString();
            var oldColor = GUI.color;
            if (active) GUI.color = ActiveColor;
            bool clicked = Widgets.ButtonText(button, active ? "<b>...</b>" : "...");
            GUI.color = oldColor;
            TooltipHandler.TipRegion(button, tip);
            if (clicked)
            {
                var policy = DrugEntryConditions.PolicyOf(entry);
                if (policy != null) Find.WindowStack.Add(new Dialog_DrugEntryConditions(policy, entry));
            }
        }
        catch (Exception e)
        {
            failed = true;
            Log.Message("Hospital: drug policy condition buttons turned off (" + e.GetType().Name + ")");
        }
    }
}

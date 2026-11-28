using Hospital.Utilities;
using RimWorld;
using UnityEngine;
using Verse;

namespace Hospital;

/// <summary>
/// Popup with the three extra conditions of one drug policy entry. Sliders keep local values while dragged; the change
/// is sent (Multiplayer-synced) when the mouse is released and when the window closes, not every frame.
/// </summary>
public class Dialog_DrugEntryConditions : Window
{
    private readonly DrugPolicy policy;
    private readonly DrugPolicyEntry entry;
    private readonly float[] local = new float[3];
    private readonly float[] committed = new float[3];
    // True when the drug policy manager was open at creation; the popup then closes together with it.
    private readonly bool hadParent;

    public override Vector2 InitialSize => new Vector2(420f, 270f);

    public Dialog_DrugEntryConditions(DrugPolicy policy, DrugPolicyEntry entry)
    {
        this.policy = policy;
        this.entry = entry;
        doCloseX = true;
        // Modal: a click outside closes it (WindowStack.TryRemove -> PreClose -> Commit) and is consumed, so the manager below does not react.
        closeOnClickedOutside = true;
        absorbInputAroundWindow = true;
        forcePause = false;
        hadParent = ParentOpen();
        for (int i = 0; i < 3; i++)
        {
            local[i] = DrugEntryConditions.Get(entry, (DrugConditionKind)i);
            committed[i] = local[i];
        }
    }

    // Selected policy of the manager (protected member of the generic base class), resolved once; null = check skipped.
    private static System.Reflection.PropertyInfo selectedPolicyProp;
    private static bool selectedPolicyResolved;

    private static Window FindParent()
    {
        var windows = Find.WindowStack?.Windows;
        if (windows == null) return null;
        for (int i = 0; i < windows.Count; i++)
            if (windows[i] is Dialog_ManageDrugPolicies) return windows[i];
        return null;
    }

    private static bool ParentOpen() => FindParent() != null;

    /// <summary>False when the manager now shows another policy (or none), or the policy no longer exists.</summary>
    private bool StillSelected(Window parent)
    {
        if (!selectedPolicyResolved)
        {
            selectedPolicyResolved = true;
            selectedPolicyProp = HarmonyLib.AccessTools.Property(typeof(Dialog_ManageDrugPolicies), "SelectedPolicy");
            if (selectedPolicyProp == null || !typeof(DrugPolicy).IsAssignableFrom(selectedPolicyProp.PropertyType))
            {
                selectedPolicyProp = null;
                Log.Message("Hospital: could not read the selected policy of the drug policy manager, the conditions window will not close when the policy changes");
            }
        }
        if (!Current.Game.drugPolicyDatabase.AllPolicies.Contains(policy)) return false;
        if (selectedPolicyProp == null) return true;
        try { return selectedPolicyProp.GetValue(parent, null) == policy; }
        catch { selectedPolicyProp = null; return true; }
    }

    public override void DoWindowContents(Rect inRect)
    {
        // Closing goes through PreClose, which commits pending edits.
        if (hadParent)
        {
            var parent = FindParent();
            if (parent == null || !StillSelected(parent)) { Close(); return; }
        }
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, inRect.width, 32f), "HospitalCondTitle".Translate(entry.drug.LabelCap));
        Text.Font = GameFont.Small;
        float y = 40f;
        for (int i = 0; i < 3; i++)
        {
            var kind = (DrugConditionKind)i;
            var labelRect = new Rect(0f, y, inRect.width, 24f);
            Widgets.Label(labelRect, DrugEntryConditions.Label(kind));
            TooltipHandler.TipRegion(labelRect, DrugEntryConditions.Tooltip(kind));
            string text = local[i] > 0f ? local[i].ToStringPercent() : (string)"HospitalCondNoRequirement".Translate();
            var sliderRect = new Rect(0f, y + 22f, inRect.width, 28f);
            local[i] = Widgets.HorizontalSlider(sliderRect, local[i], 0f, 1f, true, text, null, null, 0.01f);
            TooltipHandler.TipRegion(sliderRect, DrugEntryConditions.Tooltip(kind));
            y += 56f;
        }
        if (Event.current.rawType == EventType.MouseUp) Commit();
    }

    public override void PreClose()
    {
        base.PreClose();
        Commit();
    }

    private void Commit()
    {
        for (int i = 0; i < 3; i++)
        {
            float v = DrugEntryConditions.Sanitize(local[i]);
            if (Mathf.Approximately(v, committed[i])) continue;
            committed[i] = v;
            DrugEntryConditions.Edit(policy, entry, (DrugConditionKind)i, v);
        }
    }
}

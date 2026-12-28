using System.Collections.Generic;
using Hospital.Billing;
using UnityEngine;
using Verse;

namespace Hospital;

public class Settings : ModSettings
{
    public bool ShowMessageAtArrival;
    public bool PreventIncapacitatedArrivals = true;
    // Display only: the backstory is always generated at arrival (MP: settings are per client, RNG use must not depend on them).
    public bool ShowPatientBackstories = true;
    public float SilverMultiplier = 1f;
    // Highest bill (and payout, in silver) of one patient: MinPatientBillLimit..MaxPatientBillLimit or UnlimitedPatientBill.
    public const int MinPatientBillLimit = 1000;
    public const int MaxPatientBillLimit = 10000;
    public const int PatientBillLimitStep = 100;
    public const int UnlimitedPatientBill = int.MaxValue;
    public int MaxPatientBill = 4000;
    // The limit to apply to amounts; billing code reads this, not MaxPatientBill.
    public float EffectiveMaxPatientBill => MaxPatientBill == UnlimitedPatientBill ? float.MaxValue : MaxPatientBill;
    // Id of the billing ruleset (see Billing/BillingRulesets.cs). "Original" = the billing of Hospital (Fork) 3.0.x.
    public string BillingRulesetId = OriginalRuleset.RulesetId;
    // Dev mode only: a second ruleset whose prices are written to the log next to the real ones. Empty = off. Never changes a bill.
    public string BillingCompareRulesetId = "";
    // Shows the cosmetic 3x3 / 5x5 Patient Landing Spot variants in the build menu.
    public bool EnableLandingSpotVariants = true;

    // Difficulty tuning - all defaults reproduce the original hardcoded behaviour.
    public float GoodwillGainMultiplier = 1f;
    public int DeathGoodwillPenalty = 10;
    // false: the death penalty applies only to deaths the player is responsible for (see HospitalMapComponent.PlayerResponsibleForDeath).
    public bool PenalizeNonPlayerDeaths;
    public int SurgeryFailGoodwillPenalty = 1;
    // Hours an aggressive patient stays sedated after arrival (aggressive patients challenge).
    public float SedationHours = 8f;
    // Multiplier on the base patient arrival chance (IncidentScheduler), 1% to 300%.
    public const float MinPatientArrivalRate = 0.01f;
    public const float MaxPatientArrivalRate = 3f;
    public float PatientArrivalRate = 1f;
    public float DiseaseSeverityMultiplier = 1f;
    public float WoundSeverityMultiplier = 1f;

    public override void ExposeData()
    {
        Scribe_Values.Look(ref SilverMultiplier, "silverMultiplier", 1f);
        Scribe_Values.Look(ref MaxPatientBill, "maxPatientBill", 4000);
        Scribe_Values.Look(ref BillingRulesetId, "billingRulesetId", OriginalRuleset.RulesetId);
        Scribe_Values.Look(ref BillingCompareRulesetId, "billingCompareRulesetId", "");
        Scribe_Values.Look(ref EnableLandingSpotVariants, "enableLandingSpotVariants", true);
        Scribe_Values.Look(ref ShowMessageAtArrival, "showMessageAtArrival", false);
        Scribe_Values.Look(ref ShowPatientBackstories, "showPatientBackstories", true);
        Scribe_Values.Look(ref PreventIncapacitatedArrivals, "preventIncapacitatedArrivals", true);
        Scribe_Values.Look(ref GoodwillGainMultiplier, "goodwillGainMultiplier", 1f);
        Scribe_Values.Look(ref DeathGoodwillPenalty, "deathGoodwillPenalty", 10);
        Scribe_Values.Look(ref PenalizeNonPlayerDeaths, "penalizeNonPlayerDeaths", false);
        Scribe_Values.Look(ref SurgeryFailGoodwillPenalty, "surgeryFailGoodwillPenalty", 1);
        Scribe_Values.Look(ref SedationHours, "sedationHours", 8f);
        Scribe_Values.Look(ref PatientArrivalRate, "patientArrivalRate", 1f);
        Scribe_Values.Look(ref DiseaseSeverityMultiplier, "diseaseSeverityMultiplier", 1f);
        Scribe_Values.Look(ref WoundSeverityMultiplier, "woundSeverityMultiplier", 1f);
        base.ExposeData();
    }

    public void DoWindowContents(Rect inRect)
    {
        Listing_Standard listingStandard = new Listing_Standard();
        listingStandard.Begin(inRect);

        listingStandard.CheckboxLabeled("ShowMessageAtArrival".Translate(), ref ShowMessageAtArrival, "ShowMessageAtArrivalTooltip".Translate());
        listingStandard.CheckboxLabeled("ShowPatientBackstories".Translate(), ref ShowPatientBackstories, "ShowPatientBackstoriesTooltip".Translate());
        listingStandard.CheckboxLabeled("PreventIncapacitatedArrivals".Translate(), ref PreventIncapacitatedArrivals, "PreventIncapacitatedArrivalsTooltip".Translate());
        listingStandard.CheckboxLabeled("EnableLandingSpotVariants".Translate(), ref EnableLandingSpotVariants, "EnableLandingSpotVariantsTooltip".Translate());

        listingStandard.GapLine();
        Text.Font = GameFont.Medium;
        listingStandard.Label("EconomySettings".Translate());
        Text.Font = GameFont.Small;

        listingStandard.SliderLabeled("SilverMultiplier".Translate(), ref SilverMultiplier, SilverMultiplier.ToString("0%"), 0f, 2f,
            "SilverMultiplierTooltip".Translate());

        // The slider has one extra position past the highest amount, meaning no limit.
        const int unlimitedPosition = MaxPatientBillLimit + PatientBillLimitStep;
        float billPosition = MaxPatientBill == UnlimitedPatientBill ? unlimitedPosition : Mathf.Min(MaxPatientBill, MaxPatientBillLimit);
        string billText = billPosition > MaxPatientBillLimit ? "HospitalMaxPatientBillUnlimited".Translate().ToString() : billPosition.ToString("0");
        listingStandard.SliderLabeled("MaxPatientBill".Translate(), ref billPosition, billText, MinPatientBillLimit, unlimitedPosition,
            "MaxPatientBillTooltip".Translate());
        int billLimit = Mathf.RoundToInt(billPosition / PatientBillLimitStep) * PatientBillLimitStep;
        MaxPatientBill = billLimit > MaxPatientBillLimit ? UnlimitedPatientBill : Mathf.Max(billLimit, MinPatientBillLimit);

        DoBillingRulesetSettings(listingStandard);

        listingStandard.GapLine();
        Text.Font = GameFont.Medium;
        listingStandard.Label("DifficultySettings".Translate());
        Text.Font = GameFont.Small;

        listingStandard.SliderLabeled("PatientArrivalRate".Translate(), ref PatientArrivalRate, PatientArrivalRate.ToString("0%"), MinPatientArrivalRate, MaxPatientArrivalRate,
            "PatientArrivalRateTooltip".Translate());
        PatientArrivalRate = Mathf.Clamp(Mathf.Round(PatientArrivalRate * 100f) / 100f, MinPatientArrivalRate, MaxPatientArrivalRate);

        listingStandard.SliderLabeled("GoodwillGainMultiplier".Translate(), ref GoodwillGainMultiplier, GoodwillGainMultiplier.ToString("0%"), 0f, 3f,
            "GoodwillGainMultiplierTooltip".Translate());

        float deathPenalty = DeathGoodwillPenalty;
        listingStandard.SliderLabeled("DeathGoodwillPenalty".Translate(), ref deathPenalty, deathPenalty.ToString("0"), 0f, 50f,
            "DeathGoodwillPenaltyTooltip".Translate());
        DeathGoodwillPenalty = Mathf.RoundToInt(deathPenalty);
        listingStandard.CheckboxLabeled("PenalizeNonPlayerDeaths".Translate(), ref PenalizeNonPlayerDeaths, "PenalizeNonPlayerDeathsTooltip".Translate());

        float surgeryFailPenalty = SurgeryFailGoodwillPenalty;
        listingStandard.SliderLabeled("SurgeryFailGoodwillPenalty".Translate(), ref surgeryFailPenalty, surgeryFailPenalty.ToString("0"), 0f, 50f,
            "SurgeryFailGoodwillPenaltyTooltip".Translate());
        SurgeryFailGoodwillPenalty = Mathf.RoundToInt(surgeryFailPenalty);

        listingStandard.SliderLabeled("DiseaseSeverityMultiplier".Translate(), ref DiseaseSeverityMultiplier, DiseaseSeverityMultiplier.ToString("0%"), 0.25f, 2f,
            "DiseaseSeverityMultiplierTooltip".Translate());
        listingStandard.SliderLabeled("WoundSeverityMultiplier".Translate(), ref WoundSeverityMultiplier, WoundSeverityMultiplier.ToString("0%"), 0.25f, 2f,
            "WoundSeverityMultiplierTooltip".Translate());

        listingStandard.SliderLabeled("SedationHours".Translate(), ref SedationHours, SedationHours.ToString("0.#") + "h", 2f, 24f,
            "SedationHoursTooltip".Translate());
        SedationHours = Mathf.Clamp(Mathf.Round(SedationHours * 2f) / 2f, 2f, 24f);

        Rect resetRect = new Rect(0f, listingStandard.CurHeight, listingStandard.ColumnWidth * 0.35f, 30f);
        TooltipHandler.TipRegion(resetRect, "ResetToDefaultsTooltip".Translate());
        if (listingStandard.ButtonText("ResetToDefaults".Translate(), widthPct: 0.35f))
        {
            ResetToDefaults();
        }

        listingStandard.End();
    }

    private void DoBillingRulesetSettings(Listing_Standard listing)
    {
        // Both options are dev mode only for now (the feature is not official yet). The saved id is left untouched.
        if (!Prefs.DevMode) return;
        var active = BillingRulesets.Get(BillingRulesetId) ?? BillingRulesets.Original;
        listing.Label("HospitalBillingRuleset".Translate(), tooltip: "HospitalBillingRulesetTooltip".Translate());
        if (listing.ButtonText(active.Label))
        {
            var options = new List<FloatMenuOption>();
            foreach (var ruleset in BillingRulesets.Selectable)
            {
                var chosen = ruleset;
                options.Add(new FloatMenuOption(chosen.Label, () => BillingRulesetId = chosen.Id));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }

        var compare = BillingRulesets.Get(BillingCompareRulesetId);
        listing.Label("HospitalBillingCompare".Translate(), tooltip: "HospitalBillingCompareTooltip".Translate());
        if (listing.ButtonText(compare != null ? compare.Label : "HospitalBillingCompareNone".Translate().ToString()))
        {
            var options = new List<FloatMenuOption>
            {
                new FloatMenuOption("HospitalBillingCompareNone".Translate(), () => BillingCompareRulesetId = "")
            };
            foreach (var ruleset in BillingRulesets.All)
            {
                var chosen = ruleset;
                options.Add(new FloatMenuOption(chosen.Label, () => BillingCompareRulesetId = chosen.Id));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }
    }

    private void ResetToDefaults()
    {
        PreventIncapacitatedArrivals = true;
        ShowPatientBackstories = true;
        EnableLandingSpotVariants = true;
        SilverMultiplier = 1f;
        MaxPatientBill = 4000;
        BillingRulesetId = OriginalRuleset.RulesetId;
        BillingCompareRulesetId = "";
        GoodwillGainMultiplier = 1f;
        DeathGoodwillPenalty = 10;
        PenalizeNonPlayerDeaths = false;
        SurgeryFailGoodwillPenalty = 1;
        SedationHours = 8f;
        PatientArrivalRate = 1f;
        DiseaseSeverityMultiplier = 1f;
        WoundSeverityMultiplier = 1f;
    }
}

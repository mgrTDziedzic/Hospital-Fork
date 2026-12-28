using System;
using System.Collections.Generic;
using System.Linq;
using Hospital.Utilities;
using RimWorld;
using UnityEngine;
using Verse;

namespace Hospital.MainTab
{
    public class Dialog_MapSettings : Window
    {
        private readonly Map map;
        private readonly HospitalMapComponent hospital;

        public Dialog_MapSettings(Map map)
        {
            this.map = map;
            this.hospital = map.GetComponent<HospitalMapComponent>();
            forcePause = true;
            doCloseX = true;
            doCloseButton = true;
            closeOnClickedOutside = true;
            absorbInputAroundWindow = true;
        }

        public override Vector2 InitialSize => new Vector2(450f, 880f);

        public override void DoWindowContents(Rect inRect)
        {
            List<bool> prevOpeningHours = [];
            if (Multiplayer.IsRunning)
            {
                Multiplayer.WatchBegin();
                Multiplayer.Watch(Multiplayer.mapFields, hospital);
                Multiplayer.defaultCareForNeutralFactionField.Watch();
                prevOpeningHours = [.. hospital.openingHours];
            }
            var listingStandard = new Listing_Standard { ColumnWidth = inRect.width };
            listingStandard.Begin(inRect);
            Text.Font = GameFont.Medium;
            listingStandard.Label("HospitalSettings".Translate());
            Text.Font = GameFont.Small;
            listingStandard.Gap();
            listingStandard.CheckboxLabeled("AcceptPatients".Translate(), ref hospital.openForBusiness, "AcceptPatientsTooltip".Translate());
            listingStandard.CheckboxLabeled("AcceptSurgery".Translate(), ref hospital.AcceptSurgery, "AcceptSurgeryTooltip".Translate());
            listingStandard.CheckboxLabeled("AcceptAggressive".Translate(), ref hospital.AcceptAggressive, "AcceptAggressiveTooltip".Translate(HospitalMod.Settings.SedationHours.ToString("0")));
            listingStandard.CheckboxLabeled("AcceptDanger".Translate(), ref hospital.AcceptDanger, "AcceptDangerTooltip".Translate());
            listingStandard.CheckboxLabeled("MassCasualties".Translate(), ref hospital.MassCasualties, "MassCasualtiesTooltip".Translate());
            listingStandard.CheckboxLabeled("MceAcceptDanger".Translate(), ref hospital.MceAcceptDanger, "MceAcceptDangerTooltip".Translate());
            listingStandard.End();
            int y = 205; // 175 + extra height of the Medium header font + spacing above the label
            Widgets.Label(new Rect(0, y, inRect.width, 24), "HospitalOpeningHours".Translate());
            y += 24;
            TimetableUtility.DoHeader(new Rect(0, y, inRect.width, 20)); // hour numbers sit at the bottom of this rect, right above the bar
            y += 30;
            TimetableUtility.DoCell(new Rect(0, y, inRect.width, 20), hospital.openingHours, map);
            y += 44;
            Rect rect = new Rect(inRect.x, y, 170f, 28f);
            Rect rect2 = new Rect(170f, y, 140f, 28f);
            Widgets.LabelFit(rect, "DefaultMedicineSettings".Translate());
            MedicalCareUtility.MedicalCareSetter(rect2, ref Find.PlaySettings.defaultCareForNeutralFaction);
            rect.y += 34f;
            rect2.y += 34f;

            rect2 = new Rect(0f, rect.y, 140f, 23f);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(rect2, Text.TinyFontSupported ? "FoodPolicy".Translate() : "FoodPolicyShort".Translate());
            GenUI.ResetLabelAlign();
            if (Widgets.ButtonText(new Rect(rect2.width, rect.y, 140f, 23f), hospital.PatientFoodPolicy.label))
            {
                List<FloatMenuOption> list = new List<FloatMenuOption>();
                List<FoodPolicy> allFoodRestrictions = Current.Game.foodRestrictionDatabase.AllFoodRestrictions;
                for (int i = 0; i < allFoodRestrictions.Count; i++)
                {
                    FoodPolicy localRestriction = allFoodRestrictions[i];
                    list.Add(new FloatMenuOption(localRestriction.label, delegate
                    {
                        hospital.SetPatientFoodPolicy(localRestriction);
                    }));
                }
                list.Add(new FloatMenuOption("ManageFoodPolicies".Translate(), delegate
                {
                    Find.WindowStack.Add(new Dialog_ManageFoodPolicies(null));
                }));
                Find.WindowStack.Add(new FloatMenu(list));
            }
            rect.y += 28f;

            // Drug policies: vanilla policies whose "Scheduled" entries are given to patients as medical bills.
            Widgets.Label(new Rect(0f, rect.y, inRect.width, 24f), "HospitalDrugPolicies".Translate());
            TooltipHandler.TipRegion(new Rect(0f, rect.y, inRect.width, 24f), "HospitalDrugPoliciesTooltip".Translate());
            rect.y += 26f;
            DoDrugRow(inRect.width, ref rect, DrugList.All, "HospitalDrugListAll");
            DoDrugRow(inRect.width, ref rect, DrugList.Injuries, "HospitalDrugListInjuries");
            DoDrugRow(inRect.width, ref rect, DrugList.Infection, "HospitalDrugListInfection");
            DoDrugRow(inRect.width, ref rect, DrugList.Surgery, "HospitalDrugListSurgery");
            DoDrugRow(inRect.width, ref rect, DrugList.Scars, "HospitalDrugListScars");

            // Default surgeries: bills added to every arriving patient the surgery applies to.
            TooltipHandler.TipRegion(new Rect(0f, rect.y, inRect.width, 30f), "HospitalDefaultSurgeriesTooltip".Translate());
            if (Widgets.ButtonText(new Rect(0f, rect.y, inRect.width, 30f),
                    "HospitalDefaultSurgeries".Translate(hospital.DefaultSurgeries.Count)))
            {
                Find.WindowStack.Add(new Dialog_Blacklist("HospitalDefaultSurgeriesTitle".Translate(),
                    DefaultSurgeryUtility.CandidateDefaultSurgeries(),
                    d => hospital.IsDefaultSurgery((RecipeDef)d),
                    (d, isDefault) => hospital.SetDefaultSurgery((RecipeDef)d, isDefault),
                    "HospitalDefaultSurgeriesHint".Translate(),
                    d => Compat.PlasteelCompat.DefaultSurgeryLabel((RecipeDef)d)));
            }
            rect.y += 38f;

            if (Compat.AutoSurgeryPolicyCompat.Active) DoAutoSurgeryPolicyRow(inRect.width, ref rect);

            // Blacklist pickers - keep the settings window compact by opening a dedicated dialog per category.
            Widgets.Label(new Rect(0f, rect.y, inRect.width, 24f), "Blacklists".Translate());
            rect.y += 26f;

            float btnWidth = inRect.width;
            TooltipHandler.TipRegion(new Rect(0f, rect.y, btnWidth, 30f), "BlacklistSurgeriesTooltip".Translate());
            if (Widgets.ButtonText(new Rect(0f, rect.y, btnWidth, 30f),
                    "BlacklistSurgeries".Translate(hospital.refusedOperations.Count)))
            {
                OpenBlacklist("BlacklistSurgeriesTitle".Translate(),
                    SurgeryUtility.CandidateSurgeries(hospital.AcceptSurgery && hospital.AcceptAggressive),
                    d => !hospital.IsSurgeryRecipeAllowed((RecipeDef)d),
                    (d, refused) => hospital.SetRefusedOperation((RecipeDef)d, refused));
            }
            rect.y += 34f;
            TooltipHandler.TipRegion(new Rect(0f, rect.y, btnWidth, 30f), "BlacklistDiseasesTooltip".Translate());
            if (Widgets.ButtonText(new Rect(0f, rect.y, btnWidth, 30f),
                    "BlacklistDiseases".Translate(hospital.refusedDiseases.Count)))
            {
                OpenBlacklist("BlacklistDiseasesTitle".Translate(),
                    DiseaseUtility.CandidateDiseases(),
                    d => !hospital.IsDiseaseAllowed((HediffDef)d),
                    (d, refused) => hospital.SetRefusedDisease((HediffDef)d, refused));
            }
            rect.y += 34f;
            TooltipHandler.TipRegion(new Rect(0f, rect.y, btnWidth, 30f), "BlacklistFactionsTooltip".Translate());
            if (Widgets.ButtonText(new Rect(0f, rect.y, btnWidth, 30f),
                    "BlacklistFactions".Translate(hospital.refusedFactions.Count)))
            {
                OpenBlacklist("BlacklistFactionsTitle".Translate(),
                    CandidateFactions(),
                    d => !hospital.IsFactionAllowed((FactionDef)d),
                    (d, refused) => hospital.SetRefusedFaction((FactionDef)d, refused));
            }
            rect.y += 40f;

            DoDefaultPoliciesRow(inRect.width, rect.y);

            if (Multiplayer.IsRunning)
            {
                for (int i = 0; i < hospital.openingHours.Count; i++)
                {
                    if (hospital.openingHours[i] != prevOpeningHours[i])
                    {
                        hospital.SyncOpeningHour(i, hospital.openingHours[i]);
                    }
                }
                Multiplayer.WatchEnd();
            }
        }

        // One row: label, policy dropdown (None / all policies / manage), "teetotalers too" checkbox.
        private void DoDrugRow(float width, ref Rect rect, DrugList list, string labelKey)
        {
            Rect labelRect = new Rect(0f, rect.y, 110f, 23f);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(labelRect, labelKey.Translate());
            GenUI.ResetLabelAlign();
            TooltipHandler.TipRegion(labelRect, "HospitalDrugListTooltip".Translate());

            DrugPolicy current = hospital.GetDrugPolicy(list);
            if (Widgets.ButtonText(new Rect(112f, rect.y, 140f, 23f), current != null ? current.label : (string)"None".Translate()))
            {
                List<FloatMenuOption> options = new List<FloatMenuOption>();
                options.Add(new FloatMenuOption("None".Translate(), delegate { hospital.SetDrugPolicy(list, null); }));
                List<DrugPolicy> all = Current.Game.drugPolicyDatabase.AllPolicies;
                for (int i = 0; i < all.Count; i++)
                {
                    DrugPolicy policy = all[i];
                    options.Add(new FloatMenuOption(policy.label, delegate { hospital.SetDrugPolicy(list, policy); }));
                }
                options.Add(new FloatMenuOption("ManageDrugPolicies".Translate(), delegate
                {
                    Find.WindowStack.Add(new Dialog_ManageDrugPolicies(null));
                }));
                Find.WindowStack.Add(new FloatMenu(options));
            }

            bool teetotal = hospital.GetDrugTeetotal(list);
            bool before = teetotal;
            Rect checkRect = new Rect(258f, rect.y, width - 258f, 23f);
            Widgets.CheckboxLabeled(checkRect, "HospitalDrugTeetotalers".Translate(), ref teetotal);
            TooltipHandler.TipRegion(checkRect, "HospitalDrugTeetotalersTooltip".Translate());
            if (teetotal != before) hospital.SetDrugTeetotal(list, teetotal);
            rect.y += 28f;
        }

        // Auto Surgery Policy (optional mod): the policy whose surgeries are ordered for patients.
        private void DoAutoSurgeryPolicyRow(float width, ref Rect rect)
        {
            Rect labelRect = new Rect(0f, rect.y, 230f, 28f);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.LabelFit(labelRect, "HospitalAutoSurgeryPolicy".Translate());
            GenUI.ResetLabelAlign();
            TooltipHandler.TipRegion(new Rect(0f, rect.y, width, 28f), "HospitalAutoSurgeryPolicyTooltip".Translate());

            var current = Compat.AutoSurgeryPolicyCompat.Resolve(hospital);
            string buttonLabel = current != null ? Compat.AutoSurgeryPolicyCompat.LabelOf(current) : (string)"None".Translate();
            if (Widgets.ButtonText(new Rect(232f, rect.y, width - 232f, 28f), buttonLabel))
            {
                var options = new List<FloatMenuOption> { new FloatMenuOption("None".Translate(), delegate { hospital.SetAutoSurgeryPolicy(null); }) };
                foreach (var policy in Compat.AutoSurgeryPolicyCompat.PlayerPolicies())
                {
                    var localPolicy = policy;
                    options.Add(new FloatMenuOption(Compat.AutoSurgeryPolicyCompat.LabelOf(localPolicy), delegate { hospital.SetAutoSurgeryPolicy(localPolicy); }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            rect.y += 34f;
        }

        // Default policies of this save: used for every new map (new colony, gravship landing, ...).
        private void DoDefaultPoliciesRow(float width, float y)
        {
            Widgets.Label(new Rect(0f, y, width, 24f), "HospitalDefaultPolicies".Translate());
            TooltipHandler.TipRegion(new Rect(0f, y, width, 24f), "HospitalDefaultPoliciesTooltip".Translate());
            y += 26f;
            bool hasDefault = HospitalGameComponent.Instance?.DefaultPolicies != null;
            float gap = 6f;
            float w = (width - 2f * gap) / 3f;

            Rect saveRect = new Rect(0f, y, w, 30f);
            TooltipHandler.TipRegion(saveRect, "HospitalDefaultPoliciesSaveTooltip".Translate());
            if (Widgets.ButtonText(saveRect, "HospitalDefaultPoliciesSave".Translate()))
            {
                var h = hospital;
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("HospitalDefaultPoliciesSaveConfirm".Translate(), () => h.SaveAsDefaultSynced()));
            }

            Rect applyRect = new Rect(w + gap, y, w, 30f);
            TooltipHandler.TipRegion(applyRect, (hasDefault ? "HospitalDefaultPoliciesApplyTooltip" : "HospitalDefaultPoliciesNone").Translate());
            if (Widgets.ButtonText(applyRect, "HospitalDefaultPoliciesApply".Translate(), active: hasDefault) && hasDefault)
            {
                var h = hospital;
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("HospitalDefaultPoliciesApplyConfirm".Translate(), () => h.ApplyDefaultSynced()));
            }

            Rect clearRect = new Rect(2f * (w + gap), y, w, 30f);
            TooltipHandler.TipRegion(clearRect, (hasDefault ? "HospitalDefaultPoliciesClearTooltip" : "HospitalDefaultPoliciesNone").Translate());
            if (Widgets.ButtonText(clearRect, "HospitalDefaultPoliciesClear".Translate(), active: hasDefault) && hasDefault)
            {
                var h = hospital;
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("HospitalDefaultPoliciesClearConfirm".Translate(), () => h.ClearDefaultSynced()));
            }
        }

        private void OpenBlacklist(string title, IEnumerable<Def> candidates, Func<Def, bool> isBlacklisted, Action<Def, bool> setBlacklisted)
        {
            Find.WindowStack.Add(new Dialog_Blacklist(title, candidates, isBlacklisted, setBlacklisted));
        }

        // Humanlike factions that could send patients (matches the IncidentWorker_PatientArrives filter).
        private static IEnumerable<Def> CandidateFactions()
        {
            return DefDatabase<FactionDef>.AllDefs
                .Where(f => f.humanlikeFaction && !f.isPlayer && !f.hidden && !Compat.ModDefFilters.IsAndroidDef(f));
        }

        public override void PostClose()
        {
            base.PostClose();
            Find.PlaySettings.defaultCareForFriendlyFaction = Find.PlaySettings.defaultCareForNeutralFaction;
        }
    }
}

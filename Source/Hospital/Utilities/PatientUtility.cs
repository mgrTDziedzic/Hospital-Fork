using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Hospital.Billing;
using RimWorld;
using UnityEngine;
using Verse;

namespace Hospital.Utilities
{
    public static class PatientUtility
    {
        // Map.GetComponent<T> is a linear scan over all map components (mod components sit at the
        // end), and IsPatient runs in hot paths such as JobGiver_Work.PawnCanUseWorkGiver (every
        // pawn x every work giver). Weak keys: a discarded Map drops its entry with it.
        private static readonly ConditionalWeakTable<Map, HospitalMapComponent> HospitalByMap =
            new ConditionalWeakTable<Map, HospitalMapComponent>();

        public static HospitalMapComponent HospitalOf(Map map)
        {
            if (map == null) return null;
            if (HospitalByMap.TryGetValue(map, out var cached)) return cached;
            var hospital = map.GetComponent<HospitalMapComponent>();
            // While a map is being loaded its component list is built and then replaced by the
            // saved components (Map.ExposeComponents), so only cache outside a Scribe pass.
            if (hospital != null && Scribe.mode == LoadSaveMode.Inactive) HospitalByMap.Add(map, hospital);
            return hospital;
        }

        // activeOnly = false (default): true for every registered patient on the pawn's map, also discharged (Dismissed) ones.
        // activeOnly = true: true only for registered patients that are not Dismissed. Needs pawn.Map != null.
        public static bool IsPatient(this Pawn pawn,out HospitalMapComponent hospital, bool activeOnly = false)
        {
            hospital = null;
            if (pawn?.Map == null) return false;
            hospital = HospitalOf(pawn.Map);
            if (hospital == null) return false;
            return hospital.GetPatientData(pawn, out var patientData) && (!activeOnly || !patientData.Dismissed);
        }
        public static void AddToBill(this Pawn pawn, HospitalMapComponent hospital, float silver, string reason = null)
        {
            ApplyBill(pawn, hospital, silver, reason, null);
        }

        // Price asked from the active ruleset (and, in dev mode, from the comparison ruleset for the log).
        public static void AddToBill(this Pawn pawn, HospitalMapComponent hospital, Func<BillingRuleset, float> price, string reason = null)
        {
            ApplyBill(pawn, hospital, price(BillingRulesets.Active), reason, BillingRulesets.ComparePrice(price));
        }

        // Adds to the bill and limits it to 0..BillCap of the active ruleset. compared = what the comparison ruleset would charge (log only).
        public static void ApplyBill(Pawn pawn, HospitalMapComponent hospital, float silver, string reason, float? compared)
        {
            if (pawn == null) return;
            if (!hospital.GetPatientData(pawn, out var patientData)) return;
            float before = patientData.Bill;
            patientData.Bill += silver;
            patientData.Bill = Mathf.Clamp(patientData.Bill, 0, BillingRulesets.Active.BillCap(new BillingContext(pawn, patientData, hospital)));
            LogBill(pawn, patientData.Bill - before, patientData.Bill, reason, compared);
        }

        // Dev mode only. DevMode is checked first so nothing is formatted otherwise. Raw bill values; payout shown with the silver multiplier.
        // compared = price from the dev comparison ruleset for the same event, e.g. "+12 (Original: +8)".
        public static void LogBill(Pawn pawn, float added, float total, string reason, float? compared = null)
        {
            if (!Prefs.DevMode) return;
            float mult = HospitalMod.Settings.SilverMultiplier;
            string payout = mult != 1f ? $" (payout x{mult:0.##} = {total * mult:0.#})" : "";
            string other = compared.HasValue && BillingRulesets.Compare != null ? $" ({BillingRulesets.Compare.Id}: {compared.Value:+0.#;-0.#;+0})" : "";
            Log.Message($"[Hospital] Bill {added:+0.#;-0.#;+0}{other} {pawn?.LabelShort} ({reason ?? "unspecified"}) -> total {total:0.#}{payout}");
        }
        
        public static bool GetPatientRating(this Pawn pawn, out float score, HospitalMapComponent hospital)
        {
            // idea: Rating new screen. Stars. Last 10 reviews. Store thoughts gained during stay. New thought about staff friendliness. Goodwill gained for 4 and 5 star. Loss for less than 3.
            score = 0.0f;
            if (pawn == null) return false;
            if (!hospital.GetPatientData(pawn, out var patientData)) return false;
            score = Score(pawn, patientData);
            return true;
        }
        
        public static bool GetPatientTimeInHospital(this Pawn pawn, out int ticks, HospitalMapComponent hospital)
        {
            ticks = 0;
            if (pawn == null) return false;
            if (!hospital.GetPatientData(pawn, out var patientData)) return false;
            ticks = GenDate.TicksGame - patientData.ArrivedAtTick;
            return true;
        }
        
        // The pawn currently receiving its arrival wounds/disease. It is not registered as a patient
        // yet at that point, so patches on other mods' damage reactions check this instead.
        public static Pawn PawnBeingInjured { get; private set; }

        // > 0 while arrival wounds/disease/surgery are applied to a pawn that is about to be put in a drop pod (or
        // sampled). Vanilla damage side effects (blood filth, "Headshot" text, wound voice, damage effecters) are
        // skipped then, see DamageEffectSuppressionPatches. A counter, so nested scopes are safe.
        public static int SuppressDamageEffectsDepth;
        public static bool SuppressDamageEffects => SuppressDamageEffectsDepth > 0;

        private static void BeginArrivalDamage(Pawn pawn)
        {
            PawnBeingInjured = pawn;
            SuppressDamageEffectsDepth++;
        }

        private static void EndArrivalDamage(Pawn pawn)
        {
            PawnBeingInjured = null;
            if (SuppressDamageEffectsDepth > 0) SuppressDamageEffectsDepth--;
            try
            {
                // Vanilla keeps a wounded effecter on the pawn; it was never triggered while suppressed.
                var health = pawn?.health;
                if (health?.woundedEffecter != null)
                {
                    health.woundedEffecter.Cleanup();
                    health.woundedEffecter = null;
                }
            }
            catch (System.Exception)
            {
                // cosmetic only
            }
        }

        // spec == null: random problem exactly as before. With a spec, forced choices are used; if a forced
        // choice cannot be applied to this pawn the usual fallback to wounds happens, with a warning.
        public static void DamagePawn(Pawn pawn, PatientData patientData, HospitalMapComponent hospital, PatientSpec spec = null)
        {
            BeginArrivalDamage(pawn);
            try
            {
                bool failed = false;
                switch (patientData.Type)
                {
                    case PatientType.Disease:
                        failed = DiseaseUtility.AddRandomDisease(pawn, patientData, hospital, spec?.Disease, spec != null && spec.IgnoreRestrictions);
                        break;
                    case PatientType.Wounds:
                        AddWounds(pawn, patientData, spec?.Wounds ?? WoundKind.Random);
                        break;
                    case PatientType.Surgery:
                        failed = SurgeryUtility.AddRandomSurgeryBill(pawn, patientData, hospital, spec);
                        break;
                }
                if (failed)
                {
                    if (spec != null)
                    {
                        string text = "Hospital Debug: forced " + patientData.Type + " patient failed for " + pawn.LabelShort
                                      + " (" + (spec.Disease?.defName ?? spec.Surgery?.defName ?? "random") + "), fell back to wounds";
                        Log.Message(text);
                        Messages.Message(text, MessageTypeDefOf.RejectInput, false);
                    }
                    patientData.Type = PatientType.Wounds;
                    AddWounds(pawn, patientData, spec?.Wounds ?? WoundKind.Random);
                }
            }
            finally
            {
                EndArrivalDamage(pawn);
            }
        }

        private static void AddWounds(Pawn pawn, PatientData patientData, WoundKind kind)
        {
            switch (kind)
            {
                case WoundKind.Gunshot: WoundsUtility.AddGunshotWounds(pawn, patientData); break;
                case WoundKind.Bruises: WoundsUtility.AddBruisesWounds(pawn, patientData); break;
                case WoundKind.Burns: WoundsUtility.AddBurnWounds(pawn, patientData); break;
                default: WoundsUtility.AddRandomWounds(pawn, patientData); break;
            }
        }

        public static void DamagePawn(Pawn pawn, PatientData patientData, HospitalMapComponent hospital, IncidentWorker_MassCasualtyEvent.MCEType type)
        {
            BeginArrivalDamage(pawn);
            try
            {
                switch (type)
                {
                    case IncidentWorker_MassCasualtyEvent.MCEType.Pandemic:
                        if (DiseaseUtility.AddPlague(pawn, patientData)) WoundsUtility.AddRandomWounds(pawn, patientData);
                        break;
                    case IncidentWorker_MassCasualtyEvent.MCEType.Raid:
                        WoundsUtility.AddGunshotWounds(pawn, patientData);
                        break;
                    case IncidentWorker_MassCasualtyEvent.MCEType.Crash:
                        WoundsUtility.AddBruisesWounds(pawn, patientData);
                        break;
                    case IncidentWorker_MassCasualtyEvent.MCEType.Fire:
                        WoundsUtility.AddBurnWounds(pawn, patientData);
                        break;
                }
            }
            finally
            {
                EndArrivalDamage(pawn);
            }
        }
        
        public static float CalculateSilverToReceive(Pawn pawn, PatientData patientData)
        {
            return BillingRulesets.Active.Payout(new BillingContext(pawn, patientData));
        }

        public static int CalculateGoodwillToGain(Pawn pawn, PatientData patientData)
        {
            return BillingRulesets.Active.Goodwill(new BillingContext(pawn, patientData));
        }

        internal static float Score(Pawn pawn, PatientData patientData)
        {
            if (pawn.needs?.mood == null) return 0;
            return Math.Min((pawn.needs.mood.CurInstantLevel - patientData.InitialMood)*3.5f, 100.0f);
        }
        
        public static bool DangersOnMap(Map map, out TaggedString reasons)
        {

            reasons = null;
            if (map.GetComponent<HospitalMapComponent>().AcceptDanger) return false;
        
            var fallout = map.GameConditionManager.ConditionIsActive(GameConditionDefOf.ToxicFallout);
            var potentiallyDangerous = map.mapPawns.AllPawnsSpawned.Where(p => !p.Dead && !p.IsPrisoner && !p.Downed && !IsFogged(p) && !p.InContainerEnclosed).ToArray();
            var hostileFactions = potentiallyDangerous.Where(p => p.Faction != null).Select(p => p.Faction).Where(f => f.HostileTo(Faction.OfPlayer)).ToArray();
            var winter = map.GameConditionManager.ConditionIsActive(GameConditionDefOf.VolcanicWinter);
            var manhunters = potentiallyDangerous.Where(p => p.InAggroMentalState);        

            if (!fallout && !winter && !hostileFactions.Any() && !manhunters.Any()) return false; // All clear

            var reasonList = new List<string>(); // string, so we can check for Distinct later
            if (fallout) reasonList.Add("!!! " + GameConditionDefOf.ToxicFallout.LabelCap);
            if (winter) reasonList.Add("!!! " + GameConditionDefOf.VolcanicWinter.LabelCap);

            foreach (var f in hostileFactions)
            {
                reasonList.Add("!!! " + f.def.pawnsPlural.CapitalizeFirst());
            }

            var manhunterNames = manhunters.GroupBy(p => p.MentalStateDef);
            foreach (var manhunter in manhunterNames)
            {
                if (manhunter.Count() > 1)
                    reasonList.Add($"!!! {manhunter.First().GetKindLabelPlural()} ({manhunter.First().MentalStateDef.label})");
                else if (manhunter.Count() == 1)
                    reasonList.Add($"!!! {manhunter.First().LabelShort} ({manhunter.First().MentalStateDef.label})");
            }

            reasons = reasonList.Distinct().Aggregate((a, b) => a + " " + b);
            return true;
        }   
        
        public static bool IsFogged(Pawn pawn)
        {
            return pawn.MapHeld.fogGrid.IsFogged(pawn.PositionHeld);
        }


    }
}
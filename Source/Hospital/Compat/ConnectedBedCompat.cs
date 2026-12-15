using System;
using System.Reflection;
using HarmonyLib;
using Hospital.Billing;
using Hospital.Utilities;
using RimWorld;
using Verse;

namespace Hospital.Compat;

// Job-less nutrient paste feeding (Connected Bed, VNPE dripper) soft compatibility, by reflection on type names (no assembly
// reference). Both mods feed the occupants of a bed by calling Thing.Ingested directly, without a feeding job, so
// Billing_Feed_Patch never runs. Here the feeding methods are wrapped in a scope (Prefix + Finalizer) and a Postfix on
// Thing.Ingested bills active patients, but only while a scope is open. Feeds done by JobDriver_FoodFeedPatient are never in
// a scope, so they are not billed twice. Thing.Ingested is patched only when at least one scope target was found.
// Mods absent: nothing happens and nothing is logged. Present: one info line each at startup. API changed or an exception:
// one info line, compat off for the rest of the session.
public static class ConnectedBedCompat
{
        private static int scopeDepth;
        private static bool disabled;
        private static bool ingestedPatched;

        // Called once at startup (HospitalMod).
        public static void Startup()
        {
                // Connected Bed: private CompBedConnector.FeedOccupant(), called from CompTickRare.
                PatchTarget(SupportedMods.ConnectedBed, "zed_0xff.VNPE.CompBedConnector", "FeedOccupant");
                // VNPE nutrient paste dripper: Building_Dripper.TickRare feeds the occupants of linked beds.
                PatchTarget(SupportedMods.VNPE, "VNPE.Building_Dripper", "TickRare");
        }

        private static void PatchTarget(string key, string typeName, string methodName)
        {
                if (!SupportedMods.IsActive(key)) return;
                var label = SupportedMods.DisplayName(key) + " (" + SupportedMods.ActiveId(key) + ")";
                try
                {
                        var type = AccessTools.TypeByName(typeName);
                        var method = type == null ? null : AccessTools.DeclaredMethod(type, methodName, Type.EmptyTypes);
                        if (method == null || method.ReturnType != typeof(void))
                        {
                                Log.Message("[Hospital] " + label + " detected, but its API differs: billing of its feeding is disabled");
                                return;
                        }
                        var harmony = HospitalMod.harmonyInstance;
                        harmony.Patch(method,
                                prefix: new HarmonyMethod(typeof(ConnectedBedCompat), nameof(ScopePrefix)),
                                finalizer: new HarmonyMethod(typeof(ConnectedBedCompat), nameof(ScopeFinalizer)));
                        PatchIngested(harmony);
                        Log.Message("[Hospital] " + label + " detected, compatibility enabled (patients fed by it are billed)");
                }
                catch (Exception e)
                {
                        Log.Message("[Hospital] " + label + " detected, but compatibility failed to start and is disabled: " + e.GetType().Name);
                }
        }

        private static void PatchIngested(Harmony harmony)
        {
                if (ingestedPatched) return;
                var ingested = AccessTools.Method(typeof(Thing), nameof(Thing.Ingested), new[] { typeof(Pawn), typeof(float) });
                if (ingested == null) throw new MissingMethodException("Thing.Ingested");
                harmony.Patch(ingested, postfix: new HarmonyMethod(typeof(ConnectedBedCompat), nameof(IngestedPostfix)));
                ingestedPatched = true;
        }

        public static void ScopePrefix()
        {
                scopeDepth++;
        }

        // Finalizer: runs also when the patched method throws, so the scope never stays open.
        public static void ScopeFinalizer()
        {
                if (scopeDepth > 0) scopeDepth--;
        }

        public static void IngestedPostfix(Thing __instance, Pawn ingester)
        {
                if (scopeDepth == 0 || disabled) return;
                try
                {
                        Bill(ingester, __instance);
                }
                catch (Exception e)
                {
                        disabled = true;
                        Log.Message("[Hospital] Connected Bed / nutrient paste dripper billing disabled after an error: " + e.GetType().Name);
                }
        }

        // Same price and context as a feeding job (BillingRuleset.PriceFeed with the meal).
        internal static void Bill(Pawn pawn, Thing meal)
        {
                if (pawn == null || meal == null || !pawn.IsPatient(out var hospital)) return;
                var context = new BillingContext(pawn, null, hospital) { Item = meal };
                pawn.AddToBill(hospital, ruleset => ruleset.PriceFeed(context), Prefs.DevMode ? "meal: " + meal.def.label : null);
        }
}

using System.Collections.Generic;
using Verse;

namespace Hospital.Compat;

// Reconstructive Surgery is supported without any reference to it (recipes found by defName). Its scar recipes
// have no removesHediff, so Hospital does not recognise them as treatments by itself; the list below makes them
// selectable as "default surgeries". Not installed: nothing happens and nothing is logged.
public static class ReconstructiveSurgeryCompat
{
        // Recipes that treat an existing condition and are used as they are (no hediff or part is prepared).
        // AestheticContouring (adds a hediff) and FullReconstruction (planner bill) are deliberately not listed.
        private static readonly string[] TreatmentRecipeNames =
        {
                "ReviseScar", "GraftBurnScar", "CorrectMalunion", "ReconstructFace", "RepairOrganScarring", "ReconstructNose"
        };

        private static List<RecipeDef> treatmentRecipes;

        // Resolved once; empty without the mod.
        public static List<RecipeDef> TreatmentRecipes
        {
                get
                {
                        if (treatmentRecipes != null) return treatmentRecipes;
                        var list = new List<RecipeDef>();
                        if (SupportedMods.IsActive(SupportedMods.ReconstructiveSurgery))
                        {
                                foreach (var name in TreatmentRecipeNames)
                                {
                                        var def = DefDatabase<RecipeDef>.GetNamedSilentFail(name);
                                        if (def != null) list.Add(def);
                                }
                        }
                        treatmentRecipes = list;
                        return list;
                }
        }

        // Called once at startup (HospitalMod).
        public static void Startup()
        {
                var key = SupportedMods.ReconstructiveSurgery;
                if (!SupportedMods.IsActive(key)) return;
                Log.Message("[Hospital] " + SupportedMods.DisplayName(key) + " (" + SupportedMods.ActiveId(key) + ") detected, compatibility enabled");
                var _ = TreatmentRecipes; // resolve now
        }
}

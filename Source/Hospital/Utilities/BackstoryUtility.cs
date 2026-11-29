using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.Grammar;

namespace Hospital.Utilities;

/// <summary>Kind of injury that dominates a wounded patient; picks the activity pool of the backstory text.</summary>
public enum WoundCategory
{
    Generic = 0,
    Gunshot = 1,
    Burn = 2,
    Blunt = 3,
    Sharp = 4
}

/// <summary>Kind of disease of a sick patient; picks the activity pool of the backstory text.</summary>
public enum DiseaseCategory
{
    Generic = 0,
    Respiratory = 1,
    Insect = 2,
    Parasite = 3,
    Mechanites = 4,
    Infection = 5,
    Toxic = 6
}

/// <summary>Kind of surgery a patient came for; picks the cause and activity pools of the backstory text.</summary>
public enum SurgeryCategory
{
    Generic = 0,
    Prosthetic = 1,
    Implant = 2,
    Organ = 3,
    Cure = 4,
    Cosmetic = 5
}

/// <summary>Body part theme of a surgery patient (by the operated part); picks dedicated cause and activity pools. Other = no theme, the category pools apply.</summary>
public enum SurgeryPartGroup
{
    Other = 0,
    Liver = 1,
    Kidney = 2,
    Heart = 3,
    Lung = 4,
    Stomach = 5,
    Limb = 6,
    Head = 7
}

/// <summary>
/// Generated backstory of wounded, sick and surgery patients ("X suffered severe injuries while petting the hare.").
/// Text comes from the vanilla grammar engine (RulePackDef Hospital_WoundBackstory / Hospital_DiseaseBackstory / Hospital_SurgeryBackstory).
/// Only a seed, the category and (diseases, surgeries) the disease hediff / recipe defName are saved; the text is resolved on demand with its own Rand state, so the game RNG is untouched
/// and the text is the same after every load.
/// </summary>
public static class BackstoryUtility
{
    /// <summary>Wound category of one injury hediff def (by defName; Generic for anything unknown).</summary>
    public static WoundCategory CategoryOf(HediffDef def)
    {
        switch (def?.defName)
        {
            case "Gunshot": return WoundCategory.Gunshot;
            case "Burn": return WoundCategory.Burn;
            case "Crush":
            case "Bruise":
            case "Crack": return WoundCategory.Blunt;
            case "Cut":
            case "Stab":
            case "Scratch":
            case "Bite": return WoundCategory.Sharp;
            default: return WoundCategory.Generic;
        }
    }

    /// <summary>Pure: the category with the largest severity sum. Unknown defs and no injuries give Generic.</summary>
    public static WoundCategory Classify(IEnumerable<(HediffDef def, float severity)> injuries)
    {
        var sums = new float[Enum.GetValues(typeof(WoundCategory)).Length];
        foreach (var (def, severity) in injuries)
        {
            var category = CategoryOf(def);
            if (category != WoundCategory.Generic) sums[(int)category] += severity;
        }
        var best = WoundCategory.Generic;
        float bestSum = 0f;
        for (int i = 1; i < sums.Length; i++)
        {
            if (sums[i] > bestSum)
            {
                bestSum = sums[i];
                best = (WoundCategory)i;
            }
        }
        return best;
    }

    public static WoundCategory Classify(Pawn pawn)
    {
        if (pawn?.health?.hediffSet == null) return WoundCategory.Generic;
        return Classify(pawn.health.hediffSet.hediffs.OfType<Hediff_Injury>().Select(h => (h.def, h.Severity)));
    }

    /// <summary>Stores the wound category and a new non-zero seed. Call once, right after the arrival wounds exist.</summary>
    public static void AssignWoundBackstory(Pawn pawn, PatientData data)
    {
        data.BackstoryWound = Classify(pawn).ToString();
        data.BackstoryDisease = null;
        data.BackstorySurgery = null;
        data.BackstoryPart = null;
        data.BackstoryPartGroup = null;
        int seed = Rand.Int;
        data.BackstorySeed = seed == 0 ? 1 : seed;
        data.ClearBackstoryCache();
    }

    /// <summary>Pure: Plasteel Surgery "Increase beauty" recipes (Basic/Mid/Adv) are the only cosmetic surgeries.</summary>
    public static bool IsIncreaseBeautyName(string defName)
    {
        return defName != null && defName.StartsWith("PS_IncreaseBeauty");
    }

    /// <summary>
    /// Pure: surgery category of a recipe by its worker class name (e.g. "Recipe_InstallImplant") and defName. Worker first, then defName fragments; unknown gives Generic.
    /// Cosmetic only for an Increase beauty recipe of Plasteel Surgery (<paramref name="isBeautyRecipe"/>: its worker is a Plasteel beauty worker).
    /// Install workers give Prosthetic / Organ here; the operated part decides in CategoryOfSurgery(RecipeDef, bool?).
    /// </summary>
    public static SurgeryCategory CategoryOfSurgery(string workerClassName, string defName, bool isBeautyRecipe = false)
    {
        if (isBeautyRecipe && IsIncreaseBeautyName(defName)) return SurgeryCategory.Cosmetic;
        switch (workerClassName)
        {
            case "Recipe_InstallArtificialBodyPart": return SurgeryCategory.Prosthetic;
            case "Recipe_InstallNaturalBodyPart": return SurgeryCategory.Organ;
            case "Recipe_InstallImplant":
            case "Recipe_ChangeImplantLevel":
            case "Recipe_ImplantIUD":
            case "Recipe_ImplantXenogerm":
            case "Recipe_ImplantEmbryo":
            case "Recipe_GhoulInfusion": return SurgeryCategory.Implant;
            case "Recipe_RemoveHediff":
            case "Recipe_RemoveImplant":
            case "Recipe_RemoveBodyPart":
            case "Recipe_RemoveBodyPart_Cut":
            case "Recipe_RemoveBodyPart_CutMany":
            case "Recipe_TerminatePregnancy": return SurgeryCategory.Cure;
        }
        if (defName.NullOrEmpty()) return SurgeryCategory.Generic;
        string lower = defName.ToLowerInvariant();
        if (lower.Contains("bionic") || lower.Contains("prosthe") || lower.Contains("archotech") || lower.Contains("denture")
            || lower.Contains("pegleg") || lower.Contains("wooden")) return SurgeryCategory.Prosthetic;
        if (lower.Contains("transplant") || lower.Contains("natural")) return SurgeryCategory.Organ;
        if (lower.Contains("implant") || lower.Contains("joywire") || lower.Contains("painstopper")) return SurgeryCategory.Implant;
        if (lower.Contains("cure") || lower.Contains("excise") || lower.Contains("treat")) return SurgeryCategory.Cure;
        return SurgeryCategory.Generic;
    }

    /// <summary>True for the vanilla install workers (artificial or natural part) and workers derived from them.</summary>
    public static bool IsInstallPartWorker(Type workerClass)
    {
        for (var type = workerClass; type != null && type != typeof(object); type = type.BaseType)
            if (type.Name == "Recipe_InstallArtificialBodyPart" || type.Name == "Recipe_InstallNaturalBodyPart") return true;
        return false;
    }

    /// <summary>
    /// Surgery category of a recipe: the first known worker class in its class hierarchy decides (modded workers usually derive from a vanilla one), then the defName.
    /// For an install recipe the part decides when known (<paramref name="partAmputated"/>): the code amputates a part with canSuggestAmputation (Prosthetic: it was lost)
    /// and only damages other parts (Organ: it failed). null = part unknown, the worker class decides.
    /// </summary>
    public static SurgeryCategory CategoryOfSurgery(RecipeDef recipe, bool? partAmputated = null)
    {
        if (recipe == null) return SurgeryCategory.Generic;
        if (partAmputated.HasValue && IsInstallPartWorker(recipe.workerClass)) return partAmputated.Value ? SurgeryCategory.Prosthetic : SurgeryCategory.Organ;
        if (Compat.PlasteelCompat.IsBeautyRecipe(recipe) && IsIncreaseBeautyName(recipe.defName)) return SurgeryCategory.Cosmetic;
        for (var type = recipe.workerClass; type != null && type != typeof(object); type = type.BaseType)
        {
            var category = CategoryOfSurgery(type.Name, null);
            if (category != SurgeryCategory.Generic) return category;
        }
        return CategoryOfSurgery(null, recipe.defName);
    }

    /// <summary>True for the natural part install worker (organ transplant) and workers derived from it.</summary>
    public static bool IsNaturalInstallWorker(Type workerClass)
    {
        for (var type = workerClass; type != null && type != typeof(object); type = type.BaseType)
            if (type.Name == "Recipe_InstallNaturalBodyPart") return true;
        return false;
    }

    /// <summary>Heart, Liver, Kidney, Lung and Stomach texts say the organ failed, never that it was lost (even though AddSurgeryBill amputates kidney, lung and stomach).</summary>
    public static bool IsOrganGroup(SurgeryPartGroup group)
    {
        return group == SurgeryPartGroup.Heart || group == SurgeryPartGroup.Liver || group == SurgeryPartGroup.Kidney || group == SurgeryPartGroup.Lung || group == SurgeryPartGroup.Stomach;
    }

    /// <summary>Text category rule for an install recipe: Prosthetic only when the part was amputated and does not belong to an organ group; otherwise Organ.</summary>
    public static bool PartCountsAsLost(bool amputated, SurgeryPartGroup group)
    {
        return amputated && !IsOrganGroup(group);
    }

    /// <summary>The operated body part as shown in the text: its label in lower case ("left kidney": BodyPartRecord.Label is the custom label of the body, else the def label). null without a part.</summary>
    public static string PartLabel(BodyPartRecord part)
    {
        string label = part?.Label;
        return label.NullOrEmpty() ? null : label.ToLowerInvariant();
    }

    private static bool HasTag(BodyPartDef def, string tagDefName)
    {
        if (def?.tags == null) return false;
        for (int i = 0; i < def.tags.Count; i++)
            if (def.tags[i]?.defName == tagDefName) return true;
        return false;
    }

    /// <summary>
    /// Theme group of a body part def. By tags (Liver: BloodFiltrationLiver, Kidney: BloodFiltrationKidney, Heart: BloodPumpingSource, Lung: BreathingSource,
    /// Limb: ManipulationLimb* / MovingLimb*, Head: SightSource / HearingSource / TalkingSource), then by defName (also Nose, Jaw, Stomach); null or unknown gives Other.
    /// Core has no stomach-only tag (the Stomach shares MetabolismSource with the Liver), so Stomach is the defName, or MetabolismSource on a part that is not a liver.
    /// </summary>
    public static SurgeryPartGroup PartGroupOf(BodyPartDef def)
    {
        if (def == null) return SurgeryPartGroup.Other;
        if (HasTag(def, "BloodFiltrationLiver")) return SurgeryPartGroup.Liver;
        if (HasTag(def, "BloodFiltrationKidney")) return SurgeryPartGroup.Kidney;
        if (HasTag(def, "BloodPumpingSource")) return SurgeryPartGroup.Heart;
        if (HasTag(def, "BreathingSource")) return SurgeryPartGroup.Lung;
        if (HasTag(def, "ManipulationLimbCore") || HasTag(def, "ManipulationLimbSegment") || HasTag(def, "ManipulationLimbDigit")
            || HasTag(def, "MovingLimbCore") || HasTag(def, "MovingLimbSegment") || HasTag(def, "MovingLimbDigit")) return SurgeryPartGroup.Limb;
        if (HasTag(def, "SightSource") || HasTag(def, "HearingSource") || HasTag(def, "TalkingSource")) return SurgeryPartGroup.Head;
        switch (def.defName)
        {
            case "Liver": return SurgeryPartGroup.Liver;
            case "Kidney": return SurgeryPartGroup.Kidney;
            case "Heart": return SurgeryPartGroup.Heart;
            case "Lung": return SurgeryPartGroup.Lung;
            case "Stomach": return SurgeryPartGroup.Stomach;
            case "Arm":
            case "Shoulder":
            case "Hand":
            case "Finger":
            case "Leg":
            case "Foot":
            case "Toe": return SurgeryPartGroup.Limb;
            case "Eye":
            case "Ear":
            case "Nose":
            case "Jaw":
            case "Head":
            case "Skull":
            case "Brain": return SurgeryPartGroup.Head;
        }
        if (HasTag(def, "MetabolismSource")) return SurgeryPartGroup.Stomach;
        return SurgeryPartGroup.Other;
    }

    /// <summary>The recipe as a verb phrase for "to ...": lower case, text after a colon only ("Body Mod: Reduce Fat" gives "reduce fat"). Empty label gives "have an operation".</summary>
    public static string SurgeryLabel(RecipeDef recipe)
    {
        string s = recipe?.label;
        if (s.NullOrEmpty()) return SurgeryFallbackLabel;
        int colon = s.LastIndexOf(':');
        if (colon >= 0) s = s.Substring(colon + 1);
        s = s.Trim();
        if (s.Length == 0) return SurgeryFallbackLabel;
        if (char.IsUpper(s[0])) s = s.ToLowerInvariant();
        return s;
    }

    private const string SurgeryFallbackLabel = "have an operation";
    private const string SurgeryFallbackPart = "insides";

    /// <summary>Stores the surgery category, keeps the recipe defName, part label and group (set by SurgeryUtility) and stores a new non-zero seed. Call once, right after the arrival bill exists.</summary>
    public static void AssignSurgeryBackstory(Pawn pawn, PatientData data)
    {
        if (data.BackstorySurgery.NullOrEmpty())
        {
            AssignWoundBackstory(pawn, data); // no surgery recorded: use the wound texts
            return;
        }
        var recipe = DefDatabase<RecipeDef>.GetNamedSilentFail(data.BackstorySurgery);
        // PartMissingAtArrival is set by AddSurgeryBill exactly when an install recipe amputated the part (otherwise the part was only damaged).
        bool? amputated = recipe != null && IsInstallPartWorker(recipe.workerClass) && !data.BackstoryPart.NullOrEmpty() ? PartCountsAsLost(data.PartMissingAtArrival, ParsePartGroup(data.BackstoryPartGroup)) : (bool?)null;
        data.BackstoryWound = CategoryOfSurgery(recipe, amputated).ToString();
        data.BackstoryDisease = null;
        int seed = Rand.Int;
        data.BackstorySeed = seed == 0 ? 1 : seed;
        data.ClearBackstoryCache();
    }

    /// <summary>Pure: disease category of a hediff defName (vanilla names, then substrings for modded diseases). Unknown gives Generic.</summary>
    public static DiseaseCategory CategoryOfDisease(string defName)
    {
        if (defName.NullOrEmpty()) return DiseaseCategory.Generic;
        switch (defName)
        {
            case "Flu":
            case "Plague":
            case "LungRot": return DiseaseCategory.Respiratory;
            case "Malaria":
            case "SleepingSickness": return DiseaseCategory.Insect;
            case "GutWorms":
            case "MuscleParasites": return DiseaseCategory.Parasite;
            case "FibrousMechanites":
            case "SensoryMechanites": return DiseaseCategory.Mechanites;
            case "WoundInfection": return DiseaseCategory.Infection;
            case "ToxicBuildup": return DiseaseCategory.Toxic;
        }
        string lower = defName.ToLowerInvariant();
        if (lower.Contains("mechanite")) return DiseaseCategory.Mechanites;
        if (lower.Contains("infection")) return DiseaseCategory.Infection;
        if (lower.Contains("worm") || lower.Contains("parasite")) return DiseaseCategory.Parasite;
        if (lower.Contains("malaria") || lower.Contains("sleepingsickness") || lower.Contains("mosquito")) return DiseaseCategory.Insect;
        if (lower.Contains("lung") || lower.Contains("flu") || lower.Contains("plague") || lower.Contains("pneumon")) return DiseaseCategory.Respiratory;
        if (lower.Contains("toxic") || lower.Contains("poison")) return DiseaseCategory.Toxic;
        return DiseaseCategory.Generic;
    }

    /// <summary>Stores the disease category, keeps the disease defName (set by DiseaseUtility) and stores a new non-zero seed. Call once, right after the arrival disease exists.</summary>
    public static void AssignDiseaseBackstory(Pawn pawn, PatientData data)
    {
        if (data.BackstoryDisease.NullOrEmpty())
        {
            AssignWoundBackstory(pawn, data); // no disease recorded: use the wound texts
            return;
        }
        data.BackstoryWound = CategoryOfDisease(data.BackstoryDisease).ToString();
        int seed = Rand.Int;
        data.BackstorySeed = seed == 0 ? 1 : seed;
        data.ClearBackstoryCache();
    }

    /// <summary>Assigns the wound, disease or surgery backstory by the patient's current type (Type is Wounds after a fallback from a disease or surgery).</summary>
    public static void AssignBackstory(Pawn pawn, PatientData data)
    {
        if (data.Type == PatientType.Disease) AssignDiseaseBackstory(pawn, data);
        else if (data.Type == PatientType.Surgery) AssignSurgeryBackstory(pawn, data);
        else if (data.Type == PatientType.Wounds) AssignWoundBackstory(pawn, data);
    }

    private const int ActivitySalt = 0;
    private const int BackstorySalt = 0x2545F491;
    private const int LeaveSalt = 0x5F3759DF;

    /// <summary>The backstory text, or "" when the patient has none (old save, other patient type), the display setting is off or resolving fails.</summary>
    public static string GetBackstory(Pawn pawn, PatientData data)
    {
        if (!HospitalMod.Settings.ShowPatientBackstories) return string.Empty; // display only; the seed is always assigned (MP)
        if (!Prepare(pawn, data)) return string.Empty;
        return data.BackstoryCache;
    }

    /// <summary>One sentence for the leave message that reuses the backstory's activity; "" in the same cases as GetBackstory.</summary>
    public static string GetLeaveLine(Pawn pawn, PatientData data)
    {
        if (!HospitalMod.Settings.ShowPatientBackstories) return string.Empty;
        if (!Prepare(pawn, data)) return string.Empty;
        return data.LeaveCache;
    }

    // Fills the unsaved caches for the current seed. False when the patient has no backstory.
    private static bool Prepare(Pawn pawn, PatientData data)
    {
        if (pawn == null || data == null || data.BackstorySeed == 0) return false;
        if (data.BackstoryCache == null || data.BackstoryCacheSeed != data.BackstorySeed)
        {
            if (!data.BackstorySurgery.NullOrEmpty())
            {
                var recipe = DefDatabase<RecipeDef>.GetNamedSilentFail(data.BackstorySurgery); // null (mod removed): fallback label
                // A known recipe is classified again, except an install recipe: the part (amputated or only damaged at arrival) decided its stored category.
                // The stored category is also used for a missing recipe.
                var stored = ParseSurgeryCategory(data.BackstoryWound);
                bool keepStored = recipe != null && IsInstallPartWorker(recipe.workerClass) && (stored == SurgeryCategory.Prosthetic || stored == SurgeryCategory.Organ);
                var category = recipe == null || keepStored ? stored : CategoryOfSurgery(recipe);
                var group = ParsePartGroup(data.BackstoryPartGroup);
                data.BackstoryCache = Resolve(pawn, data.BackstorySeed, category, recipe, data.BackstoryPart, group);
                data.LeaveCache = ResolveLeave(pawn, data.BackstorySeed, category, recipe, data.BackstoryPart, group);
            }
            else if (data.BackstoryDisease.NullOrEmpty())
            {
                var category = ParseCategory(data.BackstoryWound);
                data.BackstoryCache = Resolve(pawn, data.BackstorySeed, category);
                data.LeaveCache = ResolveLeave(pawn, data.BackstorySeed, category);
            }
            else
            {
                var category = ParseDiseaseCategory(data.BackstoryWound);
                var disease = DefDatabase<HediffDef>.GetNamedSilentFail(data.BackstoryDisease); // null (mod removed): fallback label
                data.BackstoryCache = Resolve(pawn, data.BackstorySeed, category, disease);
                data.LeaveCache = ResolveLeave(pawn, data.BackstorySeed, category, disease);
            }
            data.BackstoryCacheSeed = data.BackstorySeed;
        }
        return true;
    }

    public static WoundCategory ParseCategory(string name)
    {
        return Enum.TryParse(name, out WoundCategory category) ? category : WoundCategory.Generic;
    }

    public static DiseaseCategory ParseDiseaseCategory(string name)
    {
        return Enum.TryParse(name, out DiseaseCategory category) ? category : DiseaseCategory.Generic;
    }

    public static SurgeryCategory ParseSurgeryCategory(string name)
    {
        return Enum.TryParse(name, out SurgeryCategory category) ? category : SurgeryCategory.Generic;
    }

    public static SurgeryPartGroup ParsePartGroup(string name)
    {
        return Enum.TryParse(name, out SurgeryPartGroup group) ? group : SurgeryPartGroup.Other;
    }

    /// <summary>The activity phrase of a seed (e.g. "petting the hare"); backstory and leave line both use it. "" on error.</summary>
    public static string ResolveActivity(Pawn pawn, int seed, WoundCategory category)
    {
        return ResolveRoot(pawn, seed ^ ActivitySalt, Wound(category), "activity", null, false);
    }

    public static string ResolveActivity(Pawn pawn, int seed, DiseaseCategory category, HediffDef disease)
    {
        return ResolveRoot(pawn, seed ^ ActivitySalt, Disease(category, disease), "activity", null, false);
    }

    public static string ResolveActivity(Pawn pawn, int seed, SurgeryCategory category, RecipeDef recipe, string part = null, SurgeryPartGroup group = SurgeryPartGroup.Other)
    {
        return ResolveRoot(pawn, seed ^ ActivitySalt, Surgery(category, recipe, part, group), "activity", null, false);
    }

    /// <summary>
    /// Surgery variant; <paramref name="recipe"/> null (unknown def) uses a generic operation label, <paramref name="part"/> null (unknown part) the wording "insides" / "a body part".
    /// The part group only applies to Prosthetic, Organ and Cure with a known part; other categories and group Other use the category pools.
    /// </summary>
    public static string Resolve(Pawn pawn, int seed, SurgeryCategory category, RecipeDef recipe, string part = null, SurgeryPartGroup group = SurgeryPartGroup.Other)
    {
        return ResolveBackstory(pawn, seed, Surgery(category, recipe, part, group));
    }

    public static string ResolveLeave(Pawn pawn, int seed, SurgeryCategory category, RecipeDef recipe, string part = null, SurgeryPartGroup group = SurgeryPartGroup.Other)
    {
        return ResolveLeaveLine(pawn, seed, Surgery(category, recipe, part, group));
    }

    /// <summary>Resolves the backstory for a seed and category. Rand state is restored afterwards; any error gives "" (cosmetic only).</summary>
    public static string Resolve(Pawn pawn, int seed, WoundCategory category)
    {
        return ResolveBackstory(pawn, seed, Wound(category));
    }

    /// <summary>Disease variant; <paramref name="disease"/> null (unknown def) uses a generic illness label.</summary>
    public static string Resolve(Pawn pawn, int seed, DiseaseCategory category, HediffDef disease)
    {
        return ResolveBackstory(pawn, seed, Disease(category, disease));
    }

    /// <summary>Resolves the leave line for a seed and category, with the same activity as the backstory.</summary>
    public static string ResolveLeave(Pawn pawn, int seed, WoundCategory category)
    {
        return ResolveLeaveLine(pawn, seed, Wound(category));
    }

    public static string ResolveLeave(Pawn pawn, int seed, DiseaseCategory category, HediffDef disease)
    {
        return ResolveLeaveLine(pawn, seed, Disease(category, disease));
    }

    // What a text is about: the rule pack, the category constant and (diseases) the disease def.
    private struct Subject
    {
        public RulePackDef Pack;
        public string ConstantName;
        public string Category;
        public bool IsDisease;
        public HediffDef Disease;
        public bool IsSurgery;
        public RecipeDef Recipe;
        public SurgeryCategory SurgeryCat;
        public string Part;
        public bool Natural;
        public SurgeryPartGroup PartGroup;
    }

    private static Subject Surgery(SurgeryCategory category, RecipeDef recipe, string part, SurgeryPartGroup group)
    {
        // Never say that a heart, liver, kidney, lung or stomach was lost, whatever produced the category.
        if (category == SurgeryCategory.Prosthetic && !part.NullOrEmpty() && IsOrganGroup(group)) category = SurgeryCategory.Organ;
        return SurgerySubject(category, recipe, part, group);
    }

    private static Subject SurgerySubject(SurgeryCategory category, RecipeDef recipe, string part, SurgeryPartGroup group) => new Subject
    {
        Pack = HospitalDefOf.Hospital_SurgeryBackstory, ConstantName = "SURGERY_category", Category = category.ToString(),
        IsSurgery = true, Recipe = recipe, SurgeryCat = category, Part = part, PartGroup = group,
        Natural = recipe != null && IsNaturalInstallWorker(recipe.workerClass)
    };

    private static Subject Wound(WoundCategory category) => new Subject
    {
        Pack = HospitalDefOf.Hospital_WoundBackstory, ConstantName = "WOUND", Category = category.ToString()
    };

    private static Subject Disease(DiseaseCategory category, HediffDef disease) => new Subject
    {
        Pack = HospitalDefOf.Hospital_DiseaseBackstory, ConstantName = "DISEASE_category", Category = category.ToString(),
        IsDisease = true, Disease = disease
    };

    private static string ResolveBackstory(Pawn pawn, int seed, Subject subject)
    {
        string activity = ResolveRoot(pawn, seed ^ ActivitySalt, subject, "activity", null, false);
        if (activity.NullOrEmpty()) return string.Empty;
        return ResolveRoot(pawn, seed ^ BackstorySalt, subject, "r_backstory", activity, true);
    }

    private static string ResolveLeaveLine(Pawn pawn, int seed, Subject subject)
    {
        string activity = ResolveRoot(pawn, seed ^ ActivitySalt, subject, "activity", null, false);
        if (activity.NullOrEmpty()) return string.Empty;
        return ResolveRoot(pawn, seed ^ LeaveSalt, subject, "r_leave", activity, true);
    }

    // fixedActivity: injected as a high priority rule, so the pack's own activity rules are ignored.
    private static string ResolveRoot(Pawn pawn, int seed, Subject subject, string root, string fixedActivity, bool capitalize)
    {
        if (subject.Pack == null) return string.Empty;
        Rand.PushState(seed);
        try
        {
            var request = default(GrammarRequest);
            request.Includes.Add(subject.Pack);
            request.Rules.AddRange(GrammarUtility.RulesForPawn("PATIENT", pawn, request.Constants));
            request.Constants[subject.ConstantName] = subject.Category;
            if (subject.IsDisease)
            {
                if (subject.Disease != null) request.Rules.AddRange(GrammarUtility.RulesForDef("DISEASE", subject.Disease));
                else request.Rules.Add(new Rule_String("DISEASE_label", "a mysterious illness"));
            }
            if (subject.IsSurgery)
            {
                // Recipe labels are verb phrases ("install bionic arm"), so RulesForDef is not used: own normalized label and part rules.
                bool hasPart = !subject.Part.NullOrEmpty();
                // Prosthetic, Organ and Cure end with a sentence about the part. The part theme applies only to them and only when the part is known.
                bool ending = subject.SurgeryCat == SurgeryCategory.Prosthetic || subject.SurgeryCat == SurgeryCategory.Organ || subject.SurgeryCat == SurgeryCategory.Cure;
                request.Constants["SURGERY_ending"] = ending ? "True" : "False";
                request.Constants["SURGERY_natural"] = subject.Natural ? "True" : "False";
                request.Constants["SURGERY_hasPart"] = hasPart ? "True" : "False";
                request.Constants["SURGERY_partGroup"] = (ending && hasPart ? subject.PartGroup : SurgeryPartGroup.Other).ToString();
                // A natural install (transplant) with a known part reads "get a new liver"; artificial installs and unknown parts keep the recipe label.
                request.Rules.Add(new Rule_String("SURGERY_label", subject.Natural && hasPart ? "get a new " + subject.Part : SurgeryLabel(subject.Recipe)));
                request.Rules.Add(new Rule_String("SURGERY_part", hasPart ? subject.Part : SurgeryFallbackPart));
            }
            if (fixedActivity != null) request.Rules.Add(new Rule_String("activity(priority=10)->" + fixedActivity));
            return GrammarResolver.Resolve(root, request, "Hospital patient backstory", capitalizeFirstSentence: capitalize) ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
        finally
        {
            Rand.PopState();
        }
    }
}

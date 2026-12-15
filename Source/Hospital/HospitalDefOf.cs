using RimWorld;
using Verse;

namespace Hospital;

[DefOf]
public static class HospitalDefOf
{
    // Sedation of aggressive patients (see SurgeryUtility.AddTransportSedation).
    public static HediffDef Hospital_TransportSedation;

    // Visitors waiting next to a busy MedPod (see Compat/MedPodVisitorPatch.cs).
    public static JobDef Hospital_WaitForMedPod;

    // Generated wound backstory grammar (see Utilities/BackstoryUtility.cs).
    public static RulePackDef Hospital_WoundBackstory;
    public static RulePackDef Hospital_DiseaseBackstory;
    public static RulePackDef Hospital_SurgeryBackstory;

    static HospitalDefOf()
    {
        DefOfHelper.EnsureInitializedInCtor(typeof(HospitalDefOf));
    }
}

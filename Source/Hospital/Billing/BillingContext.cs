using RimWorld;
using Verse;

namespace Hospital.Billing
{
    /// <summary>
    /// Everything a billing ruleset may look at for one billing event. Every hook of
    /// <see cref="BillingRuleset"/> takes exactly this object; new inputs become new fields here,
    /// never new hook parameters. Fields that do not apply to an event are null.
    /// </summary>
    public class BillingContext
    {
        private HospitalMapComponent hospital;

        public BillingContext(Pawn pawn, PatientData patientData = null, HospitalMapComponent hospital = null)
        {
            Pawn = pawn;
            PatientData = patientData;
            this.hospital = hospital;
            if (PatientData == null && hospital != null && pawn != null) hospital.GetPatientData(pawn, out PatientData);
        }

        /// <summary>The patient. Null only for item prices asked without a patient (e.g. price lookups in tests).</summary>
        public Pawn Pawn;
        public PatientData PatientData;
        /// <summary>The thing used or consumed: medicine for a tend, the meal for a feeding.</summary>
        public Thing Item;
        /// <summary>The def of a consumed item when no thing is left (IV Drug Infuser destroys it).</summary>
        public ThingDef ItemDef;
        /// <summary>The recipe of a completed medical bill.</summary>
        public RecipeDef Recipe;

        public Map Map => Pawn?.Map;

        /// <summary>The hospital of the patient's map; resolved on first use (null while the pawn is not on a map yet).</summary>
        public HospitalMapComponent Hospital
        {
            get
            {
                if (hospital == null && Pawn?.Map != null) hospital = Utilities.PatientUtility.HospitalOf(Pawn.Map);
                return hospital;
            }
        }
    }
}

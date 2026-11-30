using System;
using System.Xml;
using Verse;

namespace Hospital
{
    // The hospital policies of one map as a piece of XML: the output of HospitalMapComponent.ExposeSettings
    // run through the Scribe saver. Applying it runs the same method through the Scribe loader, so the
    // template covers exactly the settings a save covers; there is no second list to keep up to date.
    public class HospitalPolicyTemplate : IExposable
    {
        // True while a template is written or read. HospitalMapComponent.LookPolicy then uses policy ids
        // instead of references (no full game load is running to resolve references).
        public static bool InTemplate { get; private set; }

        public string xml;

        public void ExposeData()
        {
            Scribe_Values.Look(ref xml, "xml");
        }

        // Wrapper the saver can handle (Scribe_Deep needs an IExposable): calls ExposeSettings of the hospital.
        private class SettingsExposer : IExposable
        {
            private readonly HospitalMapComponent hospital;
            public SettingsExposer(HospitalMapComponent hospital) { this.hospital = hospital; }
            public void ExposeData() => hospital.ExposeSettings();
        }

        // Null when a Scribe session is already running (nothing is saved then).
        public static HospitalPolicyTemplate CaptureFrom(HospitalMapComponent hospital)
        {
            if (hospital == null || Scribe.mode != LoadSaveMode.Inactive) return null;
            InTemplate = true;
            try
            {
                string text = Scribe.saver.DebugOutputFor(new SettingsExposer(hospital));
                if (string.IsNullOrWhiteSpace(text)) return null;
                return new HospitalPolicyTemplate { xml = text.Trim() };
            }
            finally
            {
                InTemplate = false;
            }
        }

        // Overwrites every policy of the hospital with the template's. Returns false (hospital unchanged
        // as far as possible) when the template is empty, a Scribe session is running or reading failed.
        public bool ApplyTo(HospitalMapComponent hospital)
        {
            if (hospital == null || string.IsNullOrWhiteSpace(xml)) return false;
            // Nested Scribe is impossible: never while a game, a map or a save is being loaded or saved.
            if (Scribe.mode != LoadSaveMode.Inactive) return false;

            ScribeLoader loader = Scribe.loader;
            XmlNode savedParent = loader.curXmlParent;
            IExposable savedCurParent = loader.curParent;
            string savedPath = loader.curPathRelToParent;
            InTemplate = true;
            try
            {
                var document = new XmlDocument();
                document.LoadXml(xml);
                loader.curXmlParent = document.DocumentElement;
                loader.curParent = null;
                loader.curPathRelToParent = null;
                Scribe.mode = LoadSaveMode.LoadingVars;
                hospital.ExposeSettings();
                return true;
            }
            catch (Exception e)
            {
                Log.Warning("Hospital: could not apply the default policies: " + e.Message);
                return false;
            }
            finally
            {
                // Templates hold no references, so there are no cross references or post-load work to run.
                Scribe.mode = LoadSaveMode.Inactive;
                loader.curXmlParent = savedParent;
                loader.curParent = savedCurParent;
                loader.curPathRelToParent = savedPath;
                InTemplate = false;
            }
        }
    }

    // Per-save holder of the default policies (null = none). Saves from before this component existed
    // get it added by the game when they load.
    public class HospitalGameComponent : GameComponent
    {
        public HospitalPolicyTemplate DefaultPolicies;

        public HospitalGameComponent(Game game) { }

        public static HospitalGameComponent Instance => Current.Game?.GetComponent<HospitalGameComponent>();

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref DefaultPolicies, "defaultPolicies");
        }
    }
}

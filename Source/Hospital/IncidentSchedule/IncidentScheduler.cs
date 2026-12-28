using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace Hospital;

/*
 * tries to trigger an incident every hour
 */
public class IncidentScheduler : MapComponent
{
    // 0.6% per roll: about 8.6 patients per day with 20+ free beds during opening hours (at 100% arrival rate).
    private const float BaseArrivalChancePerMinute = 0.006f;
    private bool MCEtriggered;
    
    public IncidentScheduler(Map map) : base(map)
    {
    }
    
    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref MCEtriggered, "MCEtriggered");
    }
    
    public override void MapComponentTick()
    {
        base.MapComponentTick();
        if (GenTicks.TicksGame % 42 == 0) // every ingame minute
        {
            int freebeds = map.GetComponent<HospitalMapComponent>().FreeMedicalBeds();
            // every ingame minute there is a chance of patients arriving minute
            // Base chance per roll (every 42 ticks), scaled by the PatientArrivalRate setting (1%..300%, clamped against hand-edited configs).
            float baseChance = BaseArrivalChancePerMinute * Mathf.Clamp(HospitalMod.Settings.PatientArrivalRate,
                Settings.MinPatientArrivalRate, Settings.MaxPatientArrivalRate);

            baseChance *= Mathf.InverseLerp(0, 20, freebeds); // the more free beds, the higher the chance of patients
            
            if (Rand.Chance(baseChance))
            {
                IncidentParms parms = new IncidentParms();
                parms.target = map;
                DefDatabase<IncidentDef>.GetNamed("PatientArrives").Worker.TryExecuteWorker(parms);
            }

            if (GenDate.DaysPassed % 7 == 0 && GenDate.DaysPassed > 0)
            {
                if (!MCEtriggered)
                {
                    IncidentParms parms = new IncidentParms();
                    parms.target = map;
                    MCEtriggered = DefDatabase<IncidentDef>.GetNamed("MassCasualtyEvent").Worker
                        .TryExecuteWorker(parms);
                }
            }
            else
            {
                MCEtriggered = false;
            }
        }        
    }
}
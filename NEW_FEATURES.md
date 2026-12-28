# Changes in this fork

An overview of the changes this fork makes to [Hospital](https://github.com/tomvd/Hospital) by tomvd,
which remains the basis for everything below. For the detailed list see [CHANGELOG.md](CHANGELOG.md).

Supported game versions: RimWorld 1.6 and 1.7.

---

## Additions

### Patient drug policies
Lets you choose which drugs patients receive while in your care.

- **Hospital policies → Patient drug policies** has a drug policy for each kind of patient:
  - **All patients**
  - **Infection** – sick patients who are not yet immune
  - **Surgery** – patients waiting for an operation
  - **Injuries** – patients with fresh wounds or blood loss
  - **Scars** – patients with permanent injuries
- A patient gets the drugs of every list that applies to them.
- Only drugs marked **Scheduled** in the policy are given. Doctors administer them as
  medical bills, following the policy's frequency and mood/joy limits.
- **Extra conditions per drug.** In the drug policy manager, a small button next to the name of a
  drug marked **Scheduled** opens three sliders: **Minimum pain**, **Minimum disease severity** and
  **Minimum disease lead over immunity** (severity minus immunity). The drug is given only when the
  value is at or above the setting. 0% (the default) means no requirement. The disease settings
  only look at diseases the pawn is not yet immune to; without such a disease they are not met.
  The conditions also apply to colonists who use the policy.
- **Include teetotalers** – per list, whether teetotaler patients also get those drugs.
- Drugs are billed to the patient like other treatment. Billing for drugs comes from the original
  Hospital; what is new is that the drugs are given automatically.
- **Manage drug policies** creates policies for the hospital. Examples:
  - **All patients** ("Include teetotalers" off): psychite tea for mood.
  - **Infection**: Masala Chai from Vanilla Brewing Expanded.
  - **Scars**: Neoderm from Remedies (Continued). A scar alone does not keep a patient in the
    hospital, so the drug only applies while they are being treated for something else.

  The base game has few suitable drugs, so most options come from other mods.

### Optimal bed choice
Patients pick a hospital bed based on what they need:

- Surgery patients: the bed with the highest surgery success chance (bed quality, cleanliness,
  light, vitals monitor).
- Sick patients: the bed with the fastest immunity gain.
- Others: the bed with the best tend quality.

### Mass casualties during danger
New hospital policy, "Allow mass casualties during danger". When unticked, mass casualty events wait until there are no manhunters
or other aggressive animals on the map. Ticked (the default) keeps the original behaviour.

### Sedated aggressive patients (optional)
Patients no longer arrive with scaria. **Allow aggressive patients** in Hospital policies (requires
"Allow surgery patients") re-enables this as an optional challenge: the patient arrives sedated by their faction
and lies where the pod landed. They need to be brought to a bed and cured before the sedation wears off;
the arrival letter shows the remaining time. If it runs out, they wake up berserk. A death costs goodwill
as for any patient. The sedation time (default 8 hours) is set in the mod settings.

### Death penalty only for deaths you cause
New mod setting "Penalize deaths not caused by me", under the death goodwill slider (default off). Off: a patient
death costs goodwill only if it has no killer (illness, blood loss, failed surgery) or was caused by your faction.
Deaths caused by raiders, wild or manhunting animals, mechs or the environment cost nothing and show a message.
On: every patient death costs goodwill. A patient who bleeds out after an animal attack has no killer attached
and still counts.

### Patient arrival rate
New mod setting "Patient arrival rate", first in the Difficulty section (1% to 300% in 1% steps, default 100%). It scales
how often new patients arrive. At 100% and 20 or more free medical beds, about 8-9 patients arrive per day on average,
only during opening hours; fewer free beds lower the rate. Arrivals stay random, so some days may have none. The
rate no longer differs between odd and even days (same average as before). Mass casualty events are not affected.

### Maximum patient bill
New mod setting "Maximum patient bill", under the silver multiplier in the Economy section. It is the highest amount of
silver one patient can be charged (1000 to 10000 in steps of 100, default 4000). The position at the far right of the
slider, "Unlimited", sets no limit. The limit is applied both before and after the silver multiplier.

### Patient landing pad variants
Besides the default 1x1 patient landing spot, Architect > Misc has a **patient landing pads** group with larger,
purely cosmetic variants: 3x3 and 5x5 in nine designs (tribal, industrial, spacer, field tarp, mechanoid, royal,
tundra, painted marking, medevac). They work like the default spot; patients land on the centre cell. A pad
blocks its whole area for walls and furniture, and cannot be rotated. The mod setting "Enable Patient Landing Spot
variants" (default on) hides them from the build menu. The default 1x1 spot is always available, and pads
already placed keep working when the setting is off.

### Patient backstories (optional)
Wounded, sick and surgery patients arrive with a short generated story of how they got hurt or ill, or why they need the operation, e.g.
"Name was settling an argument about practicing dice with pistols when the thicket turned out to be
steeper than it looked, and the result was nasty injuries." or "Name caught gut worms while sharing
a spoon with the owl on a bet with the archaeologist."
Surgery patients get a story that fits the operated body part, e.g. a liver transplant after
a night of moonshine, or a bionic arm after arm wrestling a muffalo.
The story matches the kind of wound, disease or operation (modded diseases are named too) and can mention the
patient's faction or title. It appears in the arrival letter and as a tooltip in the Hospital tab
and the patient's Bio tab. When a patient with a story leaves, the message adds a line that refers back
to the story. Mass casualty patients get none. The mod setting "Show patient backstories"
(default on) hides them.

### Default surgeries
Lets you choose surgeries that every arriving patient gets automatically, whatever they came for.

- **Hospital policies → Default surgeries** lists the surgeries you can choose. Tick the ones
  you want (default: none). The list has:
  - treatments that remove a condition, e.g. excising a carcinoma;
  - with **Reconstructive Surgery**: its scar, malunion, face, organ scarring and nose surgeries;
  - with **Plasteel Surgery**: Increase Beauty (three tiers, labelled with the Beauty change each
    one makes, e.g. "Ugly → Normal"), Boost Immunity and Laryngoplasty.
- When a patient arrives (including mass casualty patients), they get a bill for each ticked
  surgery that applies to them:
  - the patient already has the condition or trait (e.g. a scar, or Annoying voice for
    Laryngoplasty). Nothing is changed on the patient to make a surgery fit;
  - a colonist can do the surgery and its research is done;
  - the materials are in stock, counting the bills already queued for patients.
- The bills come after the drug bills and before the patient's own surgery. They are billed like
  any other surgery, and a failed one counts as a failed surgery.
- No default surgery is added once a patient has 10 bills, so there is room left for drug bills.

### Auto Surgery Policy for patients
With **Auto Surgery Policy** active, one of its policies can be used for patients.

- **Hospital policies → Auto Surgery Policy for patients** (per map, default: None). The row is
  shown only with the mod active; animal policies are not listed.
- The mod then checks patients as it checks colonists, and its status window lists them.
- Never ordered on patients: organ harvesting and other violations, executions, hemogen
  extraction, implant removal, removal of the last vital organ and replacing a part with a worse
  one. A surgery also needs finished research, a colonist with the skill, materials in stock and a
  patient with fewer than 10 bills. The surgeries are billed like any other.

### Default policies for new maps
Hospital policies belong to one map. The new map of a second colony or an Odyssey gravship landing
therefore starts with the standard policies. A default stored in the save is applied to every new map.

- **Hospital policies → Default for new maps** (bottom of the window) has three buttons:
  - **Save as default** stores this map's policies (opening hours, patient types, refused lists,
    default surgeries, food and drug policies and the rest) as the default of this save;
  - **Apply default** replaces this map's policies with the default, for maps that already exist;
  - **Clear default** removes it, so new maps start with the standard policies again.
- Each button asks for confirmation. Without a stored default nothing changes. Maps already in a
  save keep their policies.
- A drug or food policy that was deleted after the default was saved is left empty (food: the
  default food policy).

### Rescuing downed patients
Downed patients are carried to a hospital bed automatically. Colonists with the Doctor work
type and animals trained in Rescue treat them like downed colonists, and the bed is chosen the
same way as for any patient (see Optimal bed choice). No setting.

### Failed surgery
After a failed operation the patient stays to recover instead of leaving, so the surgery can be
added again.

### Traders and visitors at MedPods

With MedPod active, traders and visitors that use a guest-allowed MedPod no longer go to it one at
a time from their camp. Up to three of them wait next to a busy pod. They do not start a pod trip
when tired, hungry, short on time, on the way in or while leaving. The caravan's departure waits
briefly (at most about 2500 ticks) for a pawn lying in the pod, but not when the trader is dismissed.
Pack animals and chattel stay at the camp while the trader is at the pod, and the trader cannot be
traded with while lying in a pod. There is no setting for it.

---

## Compatibility with other mods

Supported, recommended and compatible mods are listed in [RECOMMENDED_AND_COMPATIBLE_MODS.md](RECOMMENDED_AND_COMPATIBLE_MODS.md).
Check the markers next to each mod there to see which support is new in this fork and which
comes from the original Hospital.

---

## Fixes and adjustments

- Disease, plague and wound patients are generated without freezing the game.
- Patients arrive while visitors (e.g. from Hospitality) from factions hostile to each other are on the map.
- Patients are assigned only surgeries the game can perform on them.
- Wound and infection patients arrive with the condition they came for.
- Payment: silver arrives in valid stacks; large payments are split by the stack limit.
- Mass casualty events respect the refused factions list, don't fire without free beds,
  and the letter shows the actual number of patients.
- Arrested patients are removed from the hospital list.
- A patient's arrival leaves no blood, "Headshot" text or pain sounds on the landing spot.
- Modded surgeries with "gr" in their name (e.g. upgrades, grafts) can be requested by patients.
- Beds from other mods with "Pod" in their name work as regular hospital beds; MedPod handling applies only to MedPod beds.
- Deafness surgeries target an ear.
- Feeding a patient is billed only when the meal is completed.
- Saves from earlier versions of the mod load correctly.
- Performance improvements with many pawns on the map and when generating mass casualty events.

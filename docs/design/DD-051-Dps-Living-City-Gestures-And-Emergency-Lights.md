# DD-051: DPS living-city gestures and emergency lights — PanicRun, Treating, PhoneCall; the beacon and the siren

| | |
|---|---|
| **Status** | approved (R-186, 2026-12-30: "yes, approved, build it"); built (T-117); P-4 approved (R-187), built; section 10 (R-188) built (T-118), section 11 (R-189) built (T-119), section 12 (R-194) built (T-126) |
| **Tasks** | T-117 |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (HROT's facts passed through) |
| **Related** | HROT `docs/designs/urban-incident/DESIGN_Urban_Incident_Response.md` (IR-9 the medic, IR-10 the beacon) · HROT `docs/designs/vehicle-appearance/DESIGN_Vehicle_Appearance_State.md` §4 (light groups), §6g (beacon and siren, CE-13297) · HROT note `NOTE_Backend_To_Gateway_Emergency_Beacon.md` · Unreal notes `docs/clients/NOTE-2026-12-29-Unreal-Light-Groups-And-Openings.md`, `NOTE-2026-12-29-Unreal-Treating-Gesture.md`, `NOTE-2026-12-30-Unreal-Living-City-Gestures.md` · DD-020 (`VehicleLook`) |
| **Date** | 2026-12-30 |

## 1. Context and goals

| ask | measured | needs |
|---|---|---|
| Unreal ①: a type's **light groups** on `DPS_TkbType` | ✅ **already there**: `VehicleLightsDto` (`Lights[]`: `Id` (⚠ corrected `2026-12-30`: the `LightMask` bit is the group's PLACE in the list, not its `Id`), `Kind` (`LightKind`, `EmergencyBeacon` = 9), `Socket`) is in `TkbPresentation.Descriptors` (`TkbGather.cs:21`) ⇒ in `TkbType.Json` `descriptors[]` | the guide says where; no change |
| Unreal ②: a type's **openings** | ✅ already there: `VehicleOpeningsDto` in the same list | the same |
| Unreal: **gestures 11–13** | HROT `GestureKind` (`Gestures.cs`) appended `PanicRun` 11, `Treating` 12, `PhoneCall` 13 (CE-13308, CE-13333); the DPS `Gesture` enum ends at `GestureIdleLookAbout` 10 | append three values with HROT's numbers |
| backend: **beacon and siren** (CE-13297) | `VehicleLights.Emergency` (`dtVehicleLights` 244, one byte appended): `BeaconBit` 1 (lit; the type's `EmergencyBeacon` group bit is set in `OnMask` too), `SirenBit` 2 (sounds), `BeaconSwitchBit` 4 (the crew's switch — state, not an effect) | the beacon already shows through `LightMask` + the groups; ⛔ **the siren is on no DPS topic** |

🔒 User (via Unreal): *"the police car and ambulance have beacon on the roof - i will need it to be flashing when HROT says so"* · *"usable as a medic
treating the wounded lying patient"*.

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT world"]
        GK[GestureKind on the man]
        VL[VehicleLights OnMask and Emergency]
        TK[TKB VehicleLightsDto groups]
    end
    subgraph GW["gateway"]
        PDG[PersonDetailGather - cast through]
        LG[LookGather]
        TG[TkbGather - unchanged]
    end
    subgraph DPS["DPS"]
        PS[PersonState.Gesture + 3 values]
        LK[VehicleLook LightMask + EmergencyBeacon + Siren]
        TT[TkbType.Json light groups]
    end
    GK --> PDG --> PS
    VL --> LG --> LK
    TK --> TG --> TT
```

*What the picture shows: three existing paths; the only contract changes are three enum values and two booleans on the look.*

## 3. Key concepts and decisions

| # | decision | rejected (one line each) |
|---|---|---|
| D-1 | **append `GesturePanicRun` 11, `GestureTreating` 12, `GesturePhoneCall` 13** to the DPS `Gesture` and the pivot enum, HROT's numbers (the mirror test holds by construction); the byte is already cast through (`DpsOutbound`) | a mapping table — names and numbers already agree |
| D-2 | **`VehicleLook` appends `EmergencyBeacon` (bool, `Emergency & 1`) and `Siren` (bool, `Emergency & 2`)**; the crew's switch bit (4) is not sent (backend: "do not map it"); sent on change | the beacon from `LightMask` alone — it works, but a client would have to resolve the type's groups first; the explicit flag is one HROT fact, and the siren has no other carrier |
| D-3 | *(superseded by P-4, section 9)* **the guide points at the light groups and openings already in `TkbType.Json`** (`descriptors[]` of type `VehicleLightsDto` / `VehicleOpeningsDto`): a lit bit i of `LightMask` = the i-th group of the list, in `Id` order (⚠ corrected `2026-12-30`, Unreal's measurement: HROT `LightRuleSystem.MaskOf` sets `1 << place`; an earlier text said "the group whose `Id` is i" — wrong) | a new structured field on `TkbType` — the JSON already carries it, and the client parses it for seats and openings today |
| D-4 | **DIS side unchanged** for now: DIS 7 has no siren and no emergency-beacon appearance bit for land platforms the HrotDis side maps today | inventing a DIS mapping — the DIS consumers have not asked |

## 4. Class diagram

```mermaid
classDiagram
    class Gesture_DPS { <<existing DPS enum>> ... IdleLookAbout 10 +PanicRun 11 +Treating 12 +PhoneCall 13 }
    class HrotGesture { <<existing pivot enum>> +3 values }
    class VehicleLook { <<existing DPS>> LightMask +EmergencyBeacon bool +Siren bool }
    class HrotVehicleLook { <<existing>> +EmergencyBeacon +Siren }
    class LookGather { <<existing>> reads VehicleLights.Emergency }
    class VehicleLights_HROT { <<HROT 244>> OnMask Emergency }
    LookGather ..> VehicleLights_HROT
    LookGather ..> HrotVehicleLook
    HrotVehicleLook ..> VehicleLook
    HrotGesture ..> Gesture_DPS
```

## 5. Sequence diagram

```mermaid
sequenceDiagram
    participant H as HROT
    participant G as gateway
    participant U as client
    H->>G: ambulance on a priority drive - Emergency 1+2, OnMask bit of its EmergencyBeacon group
    G->>U: VehicleLook LightMask, EmergencyBeacon true, Siren true
    U->>U: the roof bar flashes, the siren plays
    H->>G: medic kneels at a casualty - GestureKind Treating 12
    G->>U: PersonState Gesture 12
    U->>U: the treatment clip
```

## 6. Edge cases

| case | behaviour |
|---|---|
| beacon lit while parked (crew switch) | `EmergencyBeacon` true, `Siren` false (HROT sounds the siren only on a priority drive, moving) |
| a type with no `EmergencyBeacon` group | `Emergency` never set by HROT ⇒ both false |
| an older client | ignores the appended fields and values |

## 7. Test plan

- **Gestures:** the pivot and DPS enums mirror HROT's `GestureKind` by name and number (the existing mirror test, extended); a man with each of
  11–13 reaches `PersonState.Gesture` with that value.
- **Lights:** seeded random `Emergency` bytes (all 8 combinations, with and without `OnMask` changes): after every gather `EmergencyBeacon` =
  bit 1, `Siren` = bit 2, the switch bit never shown; a look only on a change; `LightMask` unchanged.
- **TKB:** a type with `VehicleLightsDto` groups (an `EmergencyBeacon` kind) shows them in `TkbType.Json` (an assertion on an existing TkbGather test).
- **Contract:** IDL, `DpsTopicTests` last field, the C# client, the guide (gestures, the beacon / siren, where the light groups and openings are).
- **Mutations:** map the switch bit as the beacon; drop `Siren` from the change check.

## 8. Proposals — approved (R-186)

| # | proposal |
|---|---|
| **P-1** | append `PanicRun` 11, `Treating` 12, `PhoneCall` 13 to the DPS `Gesture` enum (D-1) |
| **P-2** | `VehicleLook` appends `EmergencyBeacon` and `Siren` from HROT's `VehicleLights.Emergency`; the switch bit not sent (D-2) |
| **P-3** | light groups and openings: no change, the guide says where they already are in `TkbType.Json` (D-3); DIS unchanged (D-4) |
| **P-4** | *(approved R-187, 2026-12-30)* `TkbPresentation.JsonOf` writes HROT's **effective** groups (`VehicleLightsCatalog.Of` / `VehicleOpeningsCatalog.Of`: the class's merged with the type's) under the same two descriptor entries, so a client resolves every `LightMask` bit and opening id. Same JSON shape |

## 9. As-built notes

Built in T-117.

| design said | as built, and why |
|---|---|
| **section 1 and D-3: a type's light groups and openings are already in `TkbType.Json`** (SUPERSEDED by P-4) | **only the type's own override is there.** HROT's groups are the class's (`bodies.json`, by DIS type) merged with the type's `VehicleLightsDto` / `VehicleOpeningsDto`; the JSON carries the descriptor alone. Measured on the ambulance: JSON lights = `9 EmergencyBeacon`; effective = `1 Head, 2 Tail, 3 Brake, 4 Interior, 9 EmergencyBeacon`. The T-72 has no lights or openings entry at all but 4 light groups and 3 hatches. The beacon ask is met (group 9 is the type's own, and `EmergencyBeacon` is sent); Unreal's note ① is not met for the class groups. P-4 (below) fixes it |
| how `Kind` is serialized | **by name** (`"Kind":"EmergencyBeacon"`), opening `Roles` too |
| section 7 gestures | the DPS-to-pivot mirror is pinned in the plugin's look-enum rail, by name and number |

**P-4 as built (R-187).** `TkbPresentation.JsonOf` leaves the two vehicle descriptors out of its loop over the template's descriptors and writes, after the others, `VehicleLightsCatalog.Of` and `VehicleOpeningsCatalog.Of` as a `VehicleLightsDto` / `VehicleOpeningsDto` entry (`partId` 0, same `data` shape), only when the list is not empty. So the two entries are now always last in `descriptors[]`, `Remove` entries never appear, and `ContentHash` changes for every vehicle type whose class contributes. Rails: every type of HROT's TKB equals the catalogs, the ambulance and the T-72 by name, and 300 seeded overrides (replace, remove, add).

## 10. Addendum — the knockdown on `PersonState` (R-188, 2026-12-30, T-118)

🔒 Unreal (`docs/clients/NOTE-2026-12-30-Unreal-KnockedDownUntil-On-The-Person.md`): a "getting up, shocked" clip for a man knocked down and back on
his feet seconds later. HROT models it as **`EffectState.KnockedDownUntil`** (sim time; `Effects.cs:84`, read by `Effects.IsKnockedDown`): a round's
hit shock, a baton round, a stone, a vehicle, a jolt aboard (and a blast, asked of HROT). The gateway reads `EffectState` today for burning only
(`PersonDetailGather.cs:51, :223`).

| # | decision | rejected (one line) |
|---|---|---|
| D-10 | **`PersonState` appends `KnockedDownUntil`** (double, sim seconds; 0 = not knocked down) = HROT's `EffectState.KnockedDownUntil` when it is in the future of the gathered time, else 0; sent on change. A client: knocked down while `now < KnockedDownUntil`; it plays the get-up so it ENDS at that time | a bool — the client would learn of the rise only from the next sample, so the get-up starts late |

Test plan: seeded hits / extensions / expiry: after every gather the field equals HROT's value (0 once it passed); a sample only on a change (an
extension is a change; time passing alone is not, except the one sample at expiry that sets 0 — or none if the client derives expiry: the worker
measures which keeps the existing change rule and states it); 0 B steady state. Mutation: send the bool; drop the field from the change check.

**As built (T-118).** `PersonDetailGather` reads `EffectState.KnockedDownUntil` with HROT's own rule (`> now`, as `Effects.IsKnockedDown`) and sends it as `HrotPersonDetail.KnockedDownUntil`; `DpsOutbound` maps it to `PersonState.KnockedDownUntil` (appended last) and has it in its change check. **The expiry sends one 0 sample:** both change rules compare values, so the field going from a time to 0 is a change, as `Burning` going off is; nothing suppresses it. It keeps the retained sample true for a late joiner, and a client need not wait for it (the time told it already). HROT's lying stance of a knocked-down man goes out at the same moment through `TargetStance`, as before.

## 11. Addendum — stunned and irritated on `PersonState` (R-189, 2026-12-30, T-119)

HROT backend CE-3930 / CE-3931 (blast and hit-shock knockdowns): after the get-up a man is **unsteady** for 2.6 s — `EffectState.StunnedUntil`
(also a stun grenade's effect); an irritant (tear gas, pepper spray) sets `EffectState.IrritatedUntil` (`Effects.cs:60-61`, `Effects.IsStunned` /
`IsIrritated`). Neither is on the wire (the gateway reads `EffectState` for burning and, since §10, the knockdown).

| # | decision | rejected (one line) |
|---|---|---|
| D-11 | **`PersonState` appends `StunnedUntil` and `IrritatedUntil`** (double, sim seconds; 0 = not active), §10's rule exactly: HROT's value while ahead of the gathered time (HROT's own `>` rule), else 0; sent on change, one 0 sample at expiry. A client: unsteady (stagger / sway) while `now < StunnedUntil`; gassed (coughing, eyes) while `now < IrritatedUntil` | waiting for Unreal to ask — backend's note already counts the 2.6 s unsteady phase as part of Unreal's own ask G |

Test plan: §10's, for both fields (seeded hits / extensions / expiry, independent of the knockdown and of each other); 0 B steady state;
mutations: drop either from the change check; send a passed time.

**As built (T-119).** §10's path twice: `PersonDetailGather` reads the three times of `EffectState` together and passes each through one `> now` rule; `HrotPersonDetail`, `DpsOutbound` (mapping and change check) and `PersonState` append `StunnedUntil` then `IrritatedUntil`. Each expiry sends one 0 sample, as §10. A rail drives HROT's own `AreaEffectSystem` and `HealthApplicationSystem` with a lethal burst: the sent `StunnedUntil` is `KnockedDownUntil` + 2.6 s (`UnsteadySeconds`), and after the rise the man is still unsteady. The rifle hit-shock path (`DamageCalculationSystem`, the same 2.6 s for a shock of 5 s or more) is not driven by a gateway rail.


## 12. Addendum — the talk: gestures 15..19 and the partner (T-126, 2027-01-02; Unreal `NOTE-2027-01-02-Unreal-Talking-Gestures-And-Partner.md`)

| measured | |
|---|---|
| HROT `GestureKind` 15 `Talking` · 16 `Pointing` · 17 `Yelling` · 18 `Sitting` · 19 `SittingTalking` (CE-13405 / 13406; `Gestures.cs:45-53`) | pivot / DPS end at `Cuffed` 14 ⇒ ⛔ a talking man's `PersonState` is dropped by the IG now |
| ⛔ **why no test caught it — twice (bag 5, cuffed 14, now these)** | the gesture and the held item are the two HROT enums the gateway **casts by number** (`PersonDetailGather.cs:178, :210`, `DpsOutbound.cs:322-326`) and they are **absent from the mirror list** (`PivotEnumTests.Pairs`) — every enum in that list fails the gateway's build when HROT appends; these two never could |
| HROT `Partner.Other` (component 286, `Speech.cs:167`; `Entity.Null` = nobody) | not sent |

| # | decision | rejected (one line) |
|---|---|---|
| D-12 | **append the five gestures** (pivot and DPS, HROT's numbers) | — |
| D-13 | **put `GestureKind` and `HeldItem` in the mirror list** and map them **by name** like the other HROT enums (`PivotEnum`) — ⭐ not new machinery (R-191): it is the gateway's existing rule, which these two skipped. ⇒ an appended HROT value fails the gateway's build; a deployed gateway built from older sources sends 0 for it, as it already does for every other enum | a send-time guard with logging (the IG's ask 2) — R-191; a cast kept "because it is faster" — the by-name map is a table lookup built once |
| D-14 | **`PersonState` appends `int TalkPartnerId`** (~~`PartnerId`~~ — SUPERSEDED: that name is DD-018's other bearer; see as-built) (the partner's network id, `NetworkIdOf(world, Partner.Other)`, 0 = nobody); changes only when the talk starts / ends, in both change checks. `Seeking` not sent (HROT's search state, nothing to draw) | the partner on a new topic — it is the man's state |

| # | proposal |
|---|---|
| **P-6** | append gestures 15..19 (D-12) — urgent |
| **P-7** | gesture and held item mapped by name and added to the mirror test (D-13) |
| **P-8** | `PersonState.TalkPartnerId` (~~`PartnerId`~~, taken by DD-018) from `Partner.Other` (D-14) |

**As built (T-126).** As D-12..D-14. The five gestures are appended to `HrotGesture` and DPS `Gesture`. `PersonDetailGather` maps gesture and held item with `PivotEnum` (by name); both pairs are in `PivotEnumTests.Pairs`, and a rail requires every HROT member in the pivot and on DPS by name and number. `DpsOutbound` still casts pivot to DPS: that is the existing convention for every pivot enum, and the mirror rails pin it. **Deviation from D-14 / P-8: the field is `TalkPartnerId`, not `PartnerId`.** `PersonState.PartnerId` already exists (DD-018: the other bearer of a stretcher or two-man weapon), so the name cannot be appended and reusing it would mix two meanings. `TalkPartnerId` = `NetworkIdOf(world, Partner.Other)`, appended after `LinkVehicleId`, in both change checks; `Seeking` is not read. Rails: seeded gather test (every gesture and held item, an unknown value, real / null / destroyed / unnamed / no partner), 0 B with a talking man, and over real DDS.


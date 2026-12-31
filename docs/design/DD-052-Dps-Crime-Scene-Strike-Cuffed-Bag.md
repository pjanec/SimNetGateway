# DD-052: DPS crime scenes — a struck blow, the cuffed gesture, the handbag

| | |
|---|---|
| **Status** | approved (R-190, 2026-12-31: "yes, approved, build it"); built (T-120) |
| **Tasks** | T-120 |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (HROT's facts passed through) |
| **Related** | HROT `docs/DESIGN_Civilians_And_Crowd_Control.md` §5i (CIV-4, a blow) and §7.18 (CE-3266, ST-1: `StrikeNotification` "so every map host draws the swing once") · HROT S6 crime scenes (CE-13375 the arrest, CE-13381 the bag) · Unreal notes `docs/clients/NOTE-2026-12-31-Unreal-Cuffed-And-Melee-Strike.md`, `NOTE-2026-12-31-Unreal-HeldItem-Bag.md` · DD-051 (gestures appended the same way) · DD-018 (`Fire` / `Impact` events) |
| **Date** | 2026-12-31 |

## 1. Context and goals

| ask | measured | needs |
|---|---|---|
| **cuffed** | HROT `GestureKind.Cuffed` = 14 (`Gestures.cs`, CE-13375); the pivot and DPS `Gesture` end at `PhoneCall` 13 | append 14 |
| **the bag** | HROT `HeldItemKind.Bag` = 5 (`WeaponPosture.cs`, CE-13381; HROT draws a bag instead of the weapon); the pivot and DPS `HeldItem` end at `Binoculars` 4; the adapter's weapon rule hides the weapon only for Phone / Binoculars (`EcsHrotAdapter.cs:612`) | append 5; the bag hides the weapon too |
| **a blow** | HROT `StrikeNotification` { `Striker`, `Target`, `Weapon` (`MeleeWeapon`: Fist 0, Baton 1, Knife 2, Bite 3), `IsRemote` } (`Melee.cs:26`), raised by `Melee.Strike` on the striker's node and arriving on every other node's bus from the wire (`MeleeStrikeTranslators.cs`); the gateway reads `WeaponFireNotification` / `DetonationNotification` the same way (`EcsHrotAdapter.cs:449, :479`) but not strikes | a new DPS EVENT |

🔒 User (via Unreal): Mixamo clips for the S6 crime scenes — *a man standing with his hands cuffed behind his back, punching, getting hit by a punch*.

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT world (the gateway is a node)"]
        SN[StrikeNotification on the bus - local or from the wire]
        GK[GestureKind Cuffed 14]
        HI[HeldItemKind Bag 5]
    end
    subgraph GW["gateway"]
        EA[EcsHrotAdapter.GatherEffects + strikes]
        PDG[PersonDetailGather - cast through]
    end
    subgraph DPS["DPS"]
        ST[Strike - new event]
        PS[PersonState.Gesture / Held + values]
    end
    SN --> EA --> ST
    GK --> PDG --> PS
    HI --> PDG
```

*What the picture shows: one new event read where the gateway already reads fire and detonation events; two enum appends on an existing path.*

## 3. Key concepts and decisions

| # | decision | rejected (one line each) |
|---|---|---|
| D-1 | **a new DPS event topic `Strike`** (Event class, Reliable · Volatile · KeepLast 1024, as `Fire` / `Impact`): `SimTime`, `StrikerId`, `TargetId` (entity ids; 0 when unknown), `Weapon` (DPS `MeleeWeapon` mirroring HROT by name and number) — one sample per `StrikeNotification`, local or remote | a field on `PersonState` — a blow is a moment, not a state; folding it into `Fire` — `Fire` is a weapon discharge with a munition |
| D-2 | **read in `GatherEffects` beside fire and detonation** (one reader of the bus, the existing seam) | a separate gather — a second bus reader for the same frame |
| D-3 | **append `GestureCuffed` 14** to the pivot and DPS `Gesture` (HROT's number) | — |
| D-4 | **append `HeldItemBag` 5** to the pivot and DPS `HeldItem`, and **a bag hides the weapon** like a phone or binoculars (`EcsHrotAdapter.cs:612` rule extended; HROT draws a bag instead of the weapon) | keeping the weapon drawn — the man would hold a rifle and a handbag in one hand |
| D-5 | **in a review** strikes follow the existing rule for fire events (gathered when the node replays events, `runtime.EventsInReplay`) — the worker measures whether HROT replays `StrikeNotification` and states it | a special case — fire and strike are the same kind of moment |

## 4. Class diagram

```mermaid
classDiagram
    class Strike_DPS { <<NEW DPS event>> SimTime StrikerId TargetId Weapon }
    class MeleeWeapon_DPS { <<NEW DPS enum>> Fist Baton Knife Bite }
    class HrotStrike { <<NEW pivot message>> }
    class EcsHrotAdapter { <<existing>> GatherEffects + strikes; weapon rule + Bag }
    class StrikeNotification { <<HROT bus event>> Striker Target Weapon IsRemote }
    class Gesture_DPS { <<existing>> +Cuffed 14 }
    class HeldItem_DPS { <<existing>> +Bag 5 }
    EcsHrotAdapter ..> StrikeNotification
    EcsHrotAdapter ..> HrotStrike
    HrotStrike ..> Strike_DPS : DpsOutbound
    Strike_DPS --> MeleeWeapon_DPS
```

## 5. Sequence diagram

```mermaid
sequenceDiagram
    participant H as HROT striker's node
    participant W as NED wire
    participant G as gateway node
    participant U as client
    H->>H: Melee.Strike - damage + StrikeNotification
    H->>W: MeleeStrike
    W->>G: remote StrikeNotification on the bus
    G->>U: Strike (SimTime, striker, target, Fist)
    U->>U: the punch on the striker, the hit reaction on the target
    Note over G,U: the knock-down follows on PersonState.KnockedDownUntil (DD-051 §10)
```

## 6. Edge cases

| case | behaviour |
|---|---|
| striker or target unknown to the gateway | its id is 0; the client plays what it can |
| a strike on the gateway's own node (a possessed body) | the local notification, the same event |
| a dog's bite | `Weapon` = Bite |
| a cuffed man walked to the car | `Gesture` Cuffed while HROT holds it; the walk as ever |
| steady state | no allocation per frame beyond the event list the gather already reuses |

## 7. Test plan

- **Strike:** a local and a remote `StrikeNotification` each give exactly one `Strike` with HROT's striker / target ids and weapon; none twice;
  `MeleeWeapon` mirrors HROT by name and number; over real DDS the event reaches the station.
- **Enums:** `Gesture` and `HeldItem` mirror HROT (the existing mirror tests extended); a man with Cuffed / Bag reaches `PersonState`.
- **Weapon rule:** a man holding a bag has no weapon posture on the wire, as with a phone.
- **Review:** measured and stated (D-5).
- **Contract and docs:** IDL, `DpsTopicTests`, topic list, the C# client keeps `Strike`, the guide (a blow, cuffed, the bag).
- **Mutations:** drop remote strikes; map the weapon by a wrong offset; leave the weapon drawn with a bag.

## 8. Proposals — approved (R-190)

| # | proposal |
|---|---|
| **P-1** | a new DPS event `Strike` from HROT's `StrikeNotification` (local and remote), with a mirrored `MeleeWeapon` (D-1, D-2, D-5) |
| **P-2** | append `GestureCuffed` 14 (D-3) |
| **P-3** | append `HeldItemBag` 5; a bag hides the weapon (D-4) |

## 9. As-built notes

Built in T-120.

| design said | as built, and why |
|---|---|
| D-1, D-2 | `EcsHrotAdapter.GatherEvents` (where fire and detonation are read; the design calls it `GatherEffects`) reads `StrikeNotification` and sends `HrotStrike`, stamped with the sim time of the gather; `DpsViewOutbound` (beside `Impact`) writes `Strike`. The gateway registers the event type if the node has not |
| D-1: local and remote | **no `IsRemote` filter**, unlike the fire and detonation path beside it, which skips remote events |
| unknown ids | a striker or target that is no HROT entity is 0; the blow is still sent |
| D-5, review | **strikes are not sent in a review.** HROT records the event, but a node's replay does not put recorded events back on the bus: `ReplayModule.cs:91` makes its `PlaybackController` without an `EventBus` (only the Replay Browser and the recording tools set one), so `PlaybackSystem` skips them. Fire is in the same position and the gateway rebuilds it from the recorded muzzle-effect entities; a blow leaves no recorded state to rebuild from. If a future HROT replays events onto the node, strikes go out by the same `EventsInReplay` rule as fire, with no change here. Read from HROT's code, not run |
| (HROT merge) | HROT also appended `UseReason.HoldsOn`, the use verb `TakeBag` and `CivilianMode.Brawl`: appended to the contract (R-133), the C# client's HUD says "holds on to it" |

**Observation for a later task, not changed here:** HROT's shared translator pack raises other nodes' shots and bursts with `IsRemote` set, and the gateway's fire and detonation path skips those (DD-007 wrote the skip for its own injected events). On a gateway node that does not simulate the shooter, `Fire` and `Detonation` would then be missing. Read from the code, not measured on a cluster.

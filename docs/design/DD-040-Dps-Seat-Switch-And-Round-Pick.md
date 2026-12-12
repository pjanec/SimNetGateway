# DD-040: DPS seat switch and round pick - a player reaches a vehicle's gun and picks a round by number

| | |
|---|---|
| **Status** | approved (R-167, 2026-12-11) |
| **Tasks** | T-094 (HROT CE-11099 seat switch, CE-11100 round pick) |
| **Rulings honoured** | R-133 (append-only), R-134 (HROT's rules live in HROT), R-157 (one HROT rule per derived fact) |
| **Date** | 2026-12-11 |

## 1. Context and goals

Unreal's note (HROT `docs/blueprints/batches/NOTE_UnrealIg_To_UiIntegration_Seat_Switch_And_Added_Units_Playable.md`, found live by the user):

1. **A DPS player cannot reach a vehicle's gun.** Possessing an HMMWV gives the driver; the ring gun stays the AI gunner's. HROT's own station
   moves the possession to the gunner with **G** (`SeatSwitch.Next`, HROT CE-1210, `PossessionStation.cs:2229`); the wire has no such request.
2. **Keys 1-6 cannot pick a round.** DPS carries each weapon's LOADED round only (`OwnUnit.Ammo[]`) and a "next round" counter (`ControlFrame.AmmoSeq`).

Out of scope: units added at runtime being offered (HROT CE-11098, HROT only, no wire change).

## 2. Block diagram

```mermaid
flowchart LR
    C[Client: G and 1-6] -->|ControlFrame SeatSeq, RoundPickSeq + RoundPick| P[DpsInbound]
    P --> S[HrotPlayerStation]
    S -->|SeatSwitch.Next - HROT Hrot.Common| R[HROT rules]
    S -->|Possess the next seat, slot follows| O[HROT EntityOrders]
    S -->|OperatorControlFrame RoundPick| B[HROT OperatorControlBehavior]
    B -->|OperatorWeaponOrders pick, on himself| W[HROT weapon task: AmmoChoice.Pick]
    G[OwnUnit gather] -->|AmmoEntry Rounds list| C
```

The client sends two press counters; the gateway asks HROT's ONE seat rule which seat is next and possesses it through the same order path a join
uses; a pick travels in the operator's control frame and HROT's weapon task applies it, exactly as the next-round press already does. The round
list comes from the mount's `AmmoLoadout`, read by the existing `OwnUnit` gather.

## 3. Key concepts and decisions

| item | rule |
|---|---|
| D-1 seat switch | `ControlFrame` appends **`SeatSeq`** (byte, press counter). On a bump the station asks `SeatSwitch.Next(world, unit)` (HROT, moved from `Hrot.Presentation` to `Hrot.Common` so HROT's G and the gateway share it - ruling 9) and possesses that seat; the slot's unit becomes it (`PlayerSlot.UnitId`), the HUD follows. Never a seat another station holds (`SeatsFor`); nothing when the vehicle has one seat. Back again with the next bump (it wraps) |
| D-2 the seat on the HUD | `OwnUnit` appends **`Seat`** (enum: `SeatNone`, `SeatDriver`, `SeatGunner`) and **`SeatCount`** (byte, the seats he may go to, 0 when not in a vehicle) |
| D-3 the round list | `AmmoEntry` appends **`RoundList`**: up to 4 `RoundEntry { Name (HROT HudWords.RoundName), AmmoTypeId, Count }` in the loadout's order, and **`LoadedIndex`** (byte). A weapon with no loadout sends its one loaded round |
| D-4 the pick | `ControlFrame` appends **`RoundPickSeq`** (byte, press counter) and **`RoundPick`** (`Slot` = the weapon, `Index` = the round in `Rounds`). HROT loads that round (one reload, as a switch); an empty or unknown round is ignored |
| D-5 where the rules live | the seat order, who may take a seat, the reload cost and "an empty round cannot be picked" are HROT's; the gateway only relays (R-134) |

Rejected: a seat chosen by entity id - the client does not know the crew's ids (the gunner is not an offer). · A pick translated by the gateway into
`AmmoSeq` steps - HROT's cycle skips spent rounds, so the step count can land on the wrong round. · The gateway's own copy of the seat list - a
second implementation of HROT's `SeatSwitch` (ruling 9).

## 4. Class diagram

```mermaid
classDiagram
    class ControlFrame {
        +byte AmmoSeq
        +byte SeatSeq
        +byte RoundPickSeq
        +RoundPick RoundPick
    }
    class RoundPick {
        +byte Slot
        +byte Index
    }
    class AmmoEntry {
        +string AmmoType
        +List~RoundEntry~ RoundList
        +byte LoadedIndex
    }
    class RoundEntry {
        +string Name
        +long AmmoTypeId
        +int Count
    }
    class OwnUnit {
        +List~AmmoEntry~ Ammo
        +SeatKind Seat
        +byte SeatCount
    }
    ControlFrame --> RoundPick
    OwnUnit --> AmmoEntry
    AmmoEntry --> RoundEntry
```

## 5. Sequence diagrams

```mermaid
sequenceDiagram
    participant C as Client
    participant S as HrotPlayerStation
    participant H as HROT
    C->>S: ControlFrame SeatSeq+1 (driving the HMMWV)
    S->>H: SeatSwitch.Next(vehicle) = the gunner
    S->>H: Possess(gunner)
    H-->>S: PossessedBy(gunner) = this station
    S-->>C: PlayerSlot.UnitId = gunner, OwnUnit Seat Gunner
    C->>S: ControlFrame RoundPickSeq+1, RoundPick(slot 0, index 2)
    S->>H: OperatorControlFrame RoundPick
    H-->>S: AmmoLoadout Loaded = 2 after the reload
    S-->>C: OwnUnit Ammo[0] LoadedIndex 2, Busy during the reload
```

The seat switch is a possession like a join, so the slot, the HUD and the hand-back all follow the existing path; the pick is one more order in
the frame the gateway already relays.

## 6. Edge cases

- A seat taken by another station between the press and the possession: HROT refuses, the slot stays where it was.
- The gunner dies or dismounts while held: the slot follows `PossessedBy` as today (Dead / the next seat on the next press).
- A pick while a reload runs: HROT's rule (the newest pick wins after the reload).
- An older client: sends 0 for the new fields; nothing changes.

## 7. Test plan

Rails on the gateway's real HROT rig (`HrotHost.Tests`): a seat bump on an HMMWV moves the slot to its gunner and back; a seat held by another
station is skipped; a single-seat vehicle does nothing; `OwnUnit` reports the seat. A pick loads the named round after one reload; an empty round
is ignored; `Rounds` lists the loadout in order with counts. Mutation checks per R-065.

## 8. Proposals

Approved as a whole: *"yes, build all three"* (R-167).

## 9. As-built notes

### T-094 as built (2026-12-11)

HROT first (CE-11099, CE-11100; HROT `DESIGN_Entity_Control` §8e D-9, §8n): the seat rule moved to `Hrot.Common.Orders.SeatSwitch` (only the drawn-pose eye, `SeatEyes`, stayed in the presentation), and the control frame / operator input / NED payload carry `RoundPickSeq`, `RoundPickSlot`, `RoundPickIndex`.

| piece | built |
|---|---|
| protocol (append-only) | `ControlFrame.SeatSeq`, `RoundPickSeq`, `RoundPick { Slot, Index }`; `OwnUnit.Seat` (enum `Seat`: `SeatNone`, `SeatDriver`, `SeatGunner`), `SeatCount`; `AmmoEntry.RoundList` (<= 4 `RoundEntry { Name, AmmoTypeId, Count }`), `LoadedIndex`; IDL regenerated |
| seat switch | `HrotPlayerStation.SeatPress`: a new `SeatSeq` -> `SeatSwitch.Next(world, unit)` -> `EntityOrders.Possess(next, Fps)` (HROT's C-8 lets the unit he leaves go). **Reused the Drive hand-over's follow**: the flow's `UnitId` already follows the Fps unit the station holds (`SeatDrives.UnitOf` / `DriveHandOver.HeldHere`), so no second mechanism moves the slot; nothing is released here |
| the seat on the HUD | `ReadUnit`: `SeatSwitch.VehicleOf` / `SeatsFor` (into a reused list: 0 B) / `StationOf`; `SeatCount` = the seats he may be in when there are 2 or more, else 0 |
| the round list | `ReadUnit` -> `WithRounds`: the mount's `AmmoLoadout` (names `HudWords.RoundName`, the rule `AmmoType` uses); a mount whose loadout this node does not hold, or that has none, sends its one loaded round. Held as value fields on `PlayerWeapon` (no list: a steady frame compares and copies with no allocation) |
| the pick | `PlayerControl` -> HROT's `OperatorControlFrameEvent.RoundPick*` -> HROT's brain orders it, its weapon task loads the named round after one reload |

**Deviations**
1. `AmmoEntry.Rounds` is already the existing round count (`int Rounds, Reserve`), so the list is **`AmmoEntry.RoundList`**.
2. **The press counters are re-based on a seat switch** (not in the design): the gunner's brain counts presses from 0 while the client's counters keep climbing, so without it a shot or round pressed before the switch would replay on the gunner. The station forwards `client - base` after a switch (a rail pins it).
3. The first frame of a seat only sets the `SeatSeq` baseline (a client whose counter is already 5 pressed nothing).
4. A pick is applied only to the weapon it names (the weapon the action fires, `Mount` numbering); one for another weapon is dropped rather than carried to a weapon selected later (HROT D-9).
5. The loadout is not replicated between nodes: a unit another node owns shows only its loaded round (`WeaponAmmo`) as a one-entry list. HROT's own HUD has the same limit.
6. The enum is `Seat` / `SeatNone..SeatGunner` as the design says; the seam carries it as a byte (0, 1, 2) to avoid a pivot enum.

Rails: `SeatSwitchTests` (HrotHost.Tests, on the HROT rig) - a press moves the slot to the gunner and back, a seat held by another station is skipped, a repeated counter is no press, the HUD seat and count, the re-base, the loadout list, a pick loads the named round after one reload (HROT's brain and weapon task); `DpsHudTests.Own_unit_carries_the_seat_and_the_round_list`; `DpsInboundTests` (relay, older-client zeros); `DpsTopicTests.T094_*` (append order, round trip).

### T-094 defect and fix: the seat switch on the editor's DEPLOY flow (2026-12-11, found live by the Unreal client)

**Symptom.** In the editor (which composes the deploy server, so the seat runs `DeployFlowPlayerFlow`, not `PossessionFlow`) a crewed HMMWV's driver pressed G and the next frame the slot read `Choosing, unit 0`. No `Leave` was sent and HROT's log showed nothing.

**Measured cause** (reproduced first on the real HROT rig with the HROT fix switched off: the new deploy-flow rail read `Choosing / 0` where it expected `Playing / gunner`). The deploy server's slot names the unit the Player DEPLOYED (the vehicle). `HrotPlayerStation.SeatPress` possesses the gunner and `EntityOrders.Possess` releases the station's other Fps unit (the vehicle, C-8). `DeployProcessorSystem.Progress` (HROT `Hrot.Gameplay/DeployProcessorSystem.cs` ~:1000, the `Playing` case) then found `!CabinSeats.HeldBy(vehicle, station)` and read it as "released: the unit is free again", set the slot to `Choosing` and the client flow (`DeployFlowSystem` ~:394, "Playing -> Choosing, he was released") followed. The `PossessionFlow` rails of the first build never met this because that flow does not consult the server.

**Fix, one rule shared with HROT** (HROT `Hrot.Common.Orders.SeatSwitch.HoldsASeatOf(world, unit, station)`): the slot stays Playing while the station holds ANY seat of the deployed unit's vehicle (`Seats(VehicleOf(unit))`). The deploy server's `Playing` case reads it (so HROT's own deploy-flow player gets the same behaviour on G). The gateway's slot then follows the held unit by the existing `SeatDrives.UnitOf` (no new mechanism). HROT rail: `PossessionStationTests.CE11099_HoldsASeatOf_*`.

**Also built (asked with it)**
- A refusal by HROT at the possess (a seat reserved for another station, a unit not possessable) keeps the driver's possession (HROT's `Possess` lets nothing go when it refuses) and puts the reason in `PlayerSlot.Reason` (`HrotPlayerStation._seatReason`, shown while the flow states none; cleared by the next accepted switch, a join, a leave and a boundary). A refusal the possession SYSTEM makes later (the race of two stations) is not seen: `Possess` has already released the old unit by then - known and rare.
- One log line per switch through the station's own logger: `player seat <station>: seat switch <from> -> <to>` or `... REFUSED: <why>`.

Deviation from the first as-built: the seat switch needed a change in HROT's deploy server, not only in the gateway. Rails: `PlayerStationDeployTests` (the real deploy server and possession system): `A_deploy_flow_seat_switches_to_the_gunner_stays_playing_and_goes_back`, `A_deploy_flow_seat_that_leaves_or_loses_its_gunner_ends_as_it_does_today`, `A_refused_seat_switch_keeps_the_driver_and_says_why`.

### T-094 defect 2: "Get out" from the gunner's seat dropped the player (CE-11102, 2026-12-11, found live)

Deployed crewed HMMWV -> G (gunner, Playing) -> F on his own vehicle = HROT's primary verb *Get out* -> slot `Choosing`, unit 0, the man on foot not offered. **Cause (measured with the follow disabled: `Choosing / 0` where the rail expects `Playing / gunner`):** the CE-11101 rule kept the deploy server's slot while the station held a SEAT of the deployed vehicle (`DeployProcessorSystem.Progress`, `Playing` case); a man who got out is no longer a seat of it though the station still holds him. **Fix (HROT, one rule for every deploy-flow player):** the Playing slot follows the station's own possession inside one deployment - it re-targets to the unit the station held at the last tick, and is released only when the station holds nothing of it or a unit it did not hold (HROT D-9b in `DESIGN_Player_Join`). The client flow follows the slot's unit so a death on foot reads as its own. The gateway needed nothing more: the slot already follows the held unit (`SeatDrives.UnitOf`), the HUD reads seat None and the man's own weapons. Rails: `PlayerStationDeployTests.A_deploy_flow_seat_stays_playing_as_the_man_who_gets_out_and_still_ends_on_leave_new_deploy_and_death` (Esc ends it, a new deploy plays, his death is Dead), HROT `GameplayDeployServerTests.ThePlayingSlot_IsReleased_*`.

### T-094 follow-up: re-boarding the gunner's seat and the playable crew (HROT CE-11103 / CE-11104, 2026-12-12)

The Unreal rerun found that after Get out the empty gunner seat could not be reached again (Drive / Board only) and that the template crew HROT spawns is not playable. Both are HROT rules, built there: a man on foot is offered `Man` for each empty crew weapon (HROT `DESIGN_Entity_Control` §8n MS-8; G still skips an empty seat, MS-4) and the crew of a `Playable` vehicle is created `Playable` (`DESIGN_Player_Join` D-9c). The gateway needed no change (it relays `OwnUnit.Actions` and `ControlFrame.Verb`); rail `PlayerStationDeployTests.A_man_who_got_out_can_man_the_empty_station_again_and_is_the_gunner_and_the_crew_is_offered`: Get out -> the use list for the pickup ends with `Man` -> boarded, the slot stays Playing on him, `OwnUnit` says Gunner with 2 seats, G reaches the vehicle and back, and after he is let go the crewman is offered.

### T-095 as built: the seated gunner's weapon (HROT CE-11107 / CE-11108 / CE-11109, 2026-12-12; found live by the Unreal client on the RWS HMMWV)

- **Cause.** A possessed man in the RWS gunner seat sent `Mount` 0. `OperatorControlBehavior` fires through the console only for a controlled index (32+k); Mount 0 is his own rifle while he carries one. The gateway listed only his own mounts in `OwnUnit.Ammo`, so the client could never choose slot 32, and HROT's own station selects it by itself on taking the seat (CE-1307), which the gateway lacked.
- **One rule, both hosts (R-008: shared code moves).** HROT's `Hud.Slots` / `Hud.Resolve` moved to `Fdp.Toolkit.Combat.OperatorSlots` (`Slots`, `Resolve`, `SeatDefault`, `Effective`); `HudMounts` (a copy) is deleted. `OperatorSlots.Slots` offers a man who operates a station from a CLOSED seat (an RWS operator) the station weapons only; in an exposed seat both. HROT's brain maps any own-mount index to the first controlled weapon for such a man (`Effective`).
- **Gateway behaviour.** `HrotPlayerStation.ReadUnit` builds `OwnUnit.Ammo` from the shared slots (a controlled weapon as `Mount` = 32+k, from its `WeaponAmmo` or `WeaponState`); when the seat default appears or changes it stands until the client sends a `Mount` other than the one it sent then (its own pick is honoured), `ResolveMount` in `Control`. Reset on leave and on a new join.
- **Weapon-sight view.** `SeatDeviceStation.GatherView` sends `DeviceViews.WeaponSightPose` (the gun's sight head, looking along `LayDir`) when the bound device's view is `WeaponSight`; before, the console's own pose.
- **Rails** (real HROT objects): `SeatSwitchTests.The_seated_gunners_slots_follow_the_shared_rule_and_the_seat_starts_on_the_gun` (exposed and closed), `DeviceStationTests.A_weapon_sight_view_is_sent_at_the_guns_sight_and_not_at_the_device`; HROT side `RwsGunnerSeatTests` on type 121. Mutations: seat default off, pick not honoured, sight branch off, each red.
- **Deviation / open.** The client must still send its own slot choice in `Mount` (a rifle slot 0 pick after the default needs a Mount differing from the one first sent).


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
| D-3 the round list | `AmmoEntry` appends **`Rounds`**: up to 4 `RoundEntry { Name (HROT HudWords.RoundName), AmmoTypeId, Count }` in the loadout's order, and **`LoadedIndex`** (byte). A weapon with no loadout sends its one loaded round |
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
        +List~RoundEntry~ Rounds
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

(to fill)

# DD-041: DPS door states - the doors of the terrain's buildings, sent on change

| | |
|---|---|
| **Status** | approved (R-169, 2026-12-12) |
| **Tasks** | T-096 |
| **Rulings honoured** | R-133 (append-only), R-134 (HROT's rules live in HROT), R-146 (the client owns the look) |
| **Date** | 2026-12-12 |

## 1. Context and goals

Unreal asks for the doors: today none is sent (T-073 removed the door entities from the entity gather: Stechovice's ~4 430 doors were sent as
`Entity` rows and halved headless HROT's tick rate). The ask (HROT `NOTE_UnrealIg_To_Ui_Missiles_And_Building_Damage.md` item 4, repeated by the
user): *"a change-only door-state topic keyed `<terrain>/<label>/<doorId>`"*, so the client can open, close and remove door leaves.

HROT's model (measured): one entity per door, `DoorState { State }` (`Closed 0, Open 1, Locked 2, Destroyed 3`, `TerrainBuildings.cs:18`) and
`TerrainObjectKey { Key = "<terrain>/<building>/<doorId>" }` (`TerrainObjects.cs`), written by the door's owner and replicated (`EntityDoorState`).
The terrain holds each door's `TerrainDoorDef { Key, Initial, Center, Panel, Opening, SillZ … }`; the client already builds the buildings, their
openings and their door keys from the same terrain export.

## 2. Block diagram

```mermaid
flowchart LR
    W[HROT door entities: DoorState + TerrainObjectKey] -->|read each gather, a byte compare| G[DoorGather]
    T[TerrainWorld.Doors: Key + Initial] --> G
    G -->|a door whose state differs from what was sent| P[dps DoorState topic, keyed by Key]
    P --> C[Client: opens / closes / removes the leaf it built from the terrain]
```

The gather keeps one byte per door (the state last sent) and compares it with the live `DoorState`; only a change is written. Doors still in
their terrain `Initial` state are never sent: the client draws them from the terrain as it does today.

## 3. Key concepts and decisions

| | rule |
|---|---|
| P-1 the topic | a keyed state topic **`DoorState { Key (string<96>), State (enum DoorStateKind: Closed, Open, Locked, Destroyed), SimTime }`**, keyed by `Key`, reliable, TransientLocal keep-last 1, on the world partition (every seat), like `Entity` |
| P-2 what is sent | only a door whose state differs from its terrain `Initial`; a door that returns to `Initial` is written once with that state (the client then knows it is back), never disposed while the world lives. A late joiner gets every changed door. A world boundary (new `WorldEpoch`) starts again from the terrain |
| P-3 the cost | no entity rows, no re-ingest: a door-key → index map built once per world from `TerrainWorld.Doors`, then a byte compare per door per gather (Stechovice: 4 430 bytes per 50 ms), 0 B per steady gather |
| P-4 the look | `Open` = the leaf swung open (the client picks the side and the angle), `Locked` = drawn as Closed, `Destroyed` = no leaf (a breach). How it animates is the client's (R-146) |

Rejected: doors back as `Entity` rows - the T-073 cost. · Every door sent once at join - 4 430 samples for doors the client already has from
the terrain. · The client polling HROT - no such path; DPS is the station's wire.

## 4. Class diagram

```mermaid
classDiagram
    class DoorState {
        +string Key
        +DoorStateKind State
        +double SimTime
    }
    class DoorStateKind {
        <<enumeration>>
        Closed
        Open
        Locked
        Destroyed
    }
    class DoorGather {
        -byte[] sent
        -Dictionary keyToIndex
        +Gather(world, terrain, inbound)
    }
    DoorGather --> DoorState : writes on change
    DoorState --> DoorStateKind
```

## 5. Sequence diagram

```mermaid
sequenceDiagram
    participant H as HROT (a man breaches a door)
    participant G as DoorGather
    participant C as Client
    H->>H: DoorState of door k = Destroyed
    G->>G: gather: live Destroyed differs from sent Closed
    G->>C: DoorState(key k, Destroyed)
    C->>C: removes the leaf of door k
    Note over C: a late joiner gets door k from TransientLocal
```

## 6. Edge cases

- A key the client does not know (a terrain the client built differently): ignored by the client.
- A door entity created late (doors are made by the terrain at load): the map is built from `TerrainWorld.Doors`, the state read when its entity exists.
- Replay / review: the door entities carry the recorded states, so the gather sends what the world shows.

## 7. Test plan

Rails on the gateway's HROT rig: an opened, a locked and a destroyed door are written once each; an untouched door never; a door returned to its
initial state is written once; a steady gather allocates 0 B and writes nothing; a new world starts from the terrain. Mutation checks per R-065.

## 8. Proposals

P-1 .. P-4 approved as proposed: *"door proposal accepted"* (R-169).

## 9. As-built notes

T-096 built DD-041 P-1 .. P-4 as designed (`review`). The class and sequence diagrams hold; where the build differs in a detail:

| | as built |
|---|---|
| Topic | `DoorState { [key, 96] Key, DoorStateKind State, double SimTime }` in `DpsTopics.cs` (region "Doors (DD-041)"), appended last in `AllTopics` (R-133); QoS Reliable + TransientLocal keep-last 1, managed. The enum follows the file's naming convention: `DoorStateKindClosed = 0, Open, Locked, Destroyed` (the design wrote the short member names). The IDL snapshots are regenerated; DPS protocol 1.0 stays (an append). |
| Pivot | `HrotDoorState(Key, HrotDoorStateKind, SimTime)` in the HROT contract (`HrotMessages.cs`, `HrotEnums.cs`); DIS ignores it (`HrotIgnoredIngress`). The enum is mapped by member NAME from HROT's `TerrainDoorState` through `PivotEnum` (a pair in `PivotEnumTests`). |
| Gather | `DoorGather` (HrotHost), called from `EcsHrotAdapter.GatherEntities` after the building gather, cleared by `Reset`. Seam to the terrain: `world.GetSingletonManaged<TerrainWorld>().Doors` (the singleton `BuildingDamageGather` reads). Key to index map and the `byte[] sent` (initialised to `Initial`) are built when the world or the `TerrainWorld` instance changes. The query is `With<DoorState>().WithManaged<TerrainObjectKey>()`. To keep a steady gather free of string work, the door entity is cached per door (by entity index, checked by entity incl. generation); the key is read from the entity only when it is first seen or its slot was reused. A key the terrain does not list is ignored. 0 B per steady gather (rail). |
| Plugin | `DpsDoorOutbound` (a new small module, R-003), port `dps.DoorState`, channel with a keyed hold. The barrier's per-instance index is keyed by a `long`, so the string key is hashed (64-bit FNV-1a, `DpsTransport.KeyHash`) for the hold only; the DDS key is the string. An empty key is not written; a key over 96 characters is cut. |
| Deviation | none of substance. A door whose entity is gone sends nothing (it keeps its last state on the client): the design does not ask for a disposal (P-2 "never disposed while the world lives"). |


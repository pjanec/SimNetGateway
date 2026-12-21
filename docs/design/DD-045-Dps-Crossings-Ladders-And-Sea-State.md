# DD-045: DPS crossings, ladders and the sea state

| | |
|---|---|
| **Status** | approved (R-178, 2026-12-21: "yes, write DD-045 and build it"); building (T-108) |
| **Tasks** | T-108 |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact, the client never re-derives), R-161 (the client runs HROT's model, checked against reference vectors), R-177 (DD-044 building records) |
| **Related** | HROT `docs/designs/motion-models/DESIGN_Link_Traversal.md` (LT-8 the crossing replicated; CE-3720..3725), HROT `docs/designs/naval/DESIGN_Water_And_Boats.md` §3a (the bed, the surface, the sea state; CE-13092/13093), HROT note `NOTE_Backend_To_UnrealIg_Ui_Climbs_And_Ladders_To_Draw.md`, DD-044 (BuildingPanels), DD-028 (Weather), DD-038 (the thermal model + vectors precedent) |
| **Date** | 2026-12-21 |

## 1. Context and goals

HROT built four things an image generator must draw, and none of them reaches a DPS client yet:

| HROT | today on DPS | gap |
|---|---|---|
| a man ON a crossing - over a trench's edge (`Climb`), up a ladder (`Ladder`) - `LinkTraversal` on the body | nothing (HROT's own `EntityLinkTraversal` is on HROT's bus, not DPS) | the client cannot tell a climb from a teleport in height |
| a building's ladder - `BuildingRecord.Ladders` (CE-3725) | `BuildingPanels` has walls, openings, floors, stairs; no ladders | a tunnel's ladder shaft or a template ladder is not drawn |
| a PLACED ladder (TKB 8827, DIS 5.1.0.5.201) - its top found by `LadderLinks.TryPlaced` | the entity, its heading and `Obstacle.Height` (its reach) | where its top actually rests (the client must not re-derive it) |
| the sea state - `WeatherConditions.WaveHeightM / WavePeriodS / WaveFromDeg`, the surface `WaterSurface.WaveAt` | `Weather` has no waves | the client's water cannot move the way HROT moves hulls and swimmers |

**Not here:** the water bed (carved into the ground grid at import - it reaches the client through `hrot-ig-export ground`), boats themselves (HROT
CE-13094..13101, later), lifts (LT-10).

## 2. Block diagram

```mermaid
flowchart LR
    LT[LinkTraversal on a person] --> PG[PersonDetailGather]
    PG -->|HrotPersonDetail + crossing| PO[DpsOutbound]
    PO -->|PersonState + crossing| CL[client]
    BR[BuildingRecord.Ladders] --> TG[TerrainPartGather]
    TG -->|HrotBuildingPanels + ladders| TO[DpsTerrainOutbound]
    TO -->|BuildingPanels + Ladders| CL
    PL[TerrainWorld.PlacedLadders + LadderLinks.TryPlaced] --> OG[ObstacleGather]
    OG -->|HrotObstacle + ladder ends| OO[DpsObstacleOutbound]
    OO -->|Obstacle + ladder ends| CL
    WC[WeatherConditions waves] --> WG[WeatherGather]
    WG -->|HrotWeather + waves| WO[DpsWeatherOutbound]
    WO -->|Weather + waves| CL
    WA[WaterSurface.WaveAt] -->|reference vectors| WV[docs/clients/wave-vectors-v1.json]
    WV --> CL
```

*What the picture shows: every addition rides an existing gatherer and an existing topic (no new topic, no new gatherer); the one new artefact is a
reference-vector file for HROT's wave function, as the thermal model has.*

## 3. Key concepts and decisions

**3.1 The crossing on `PersonState`** (P-1). Appended: `LinkKind` (DPS enum `TraversalKind` mirroring HROT's `TraversalKind` by name: Walk = none,
Jump, Climb, Door, Fly, Ladder, Vault, Lift), `LinkFrom`, `LinkTo` (`Vec3d`), `LinkStart` (sim seconds = now - `LinkTraversal.Elapsed`, the
definition HROT's own wire uses), `LinkDuration`. Sent when a crossing starts, changes (kind, ends or duration) or ends (`LinkKind` back to Walk);
never per frame - progress is (now - `LinkStart`) / `LinkDuration`. The diff keys on kind, ends and duration, never on the start (it drifts by float
rounding as `Elapsed` grows). Rejected: a separate topic (it is a person's state, beside his stance); streaming progress (the client has the clock).

**3.2 Ladders on `BuildingPanels`** (P-2). Appended: `Ladders` list of `BuildingLadder { Foot (Vec3d: on the wall line, z its foot's floor), TopZ,
FacingX, FacingY }` - HROT's `LadderRecord` field for field. A chunked building (`<key>#k`) carries its ladders on chunk 0.

**3.3 The placed ladder's ends on `Obstacle`** (P-3). Appended: `LadderLinked` (bool), `LadderFoot`, `LadderTop` (`Vec3d`) for an obstacle that is a
placed ladder - exactly `LadderLinks.TryPlaced`'s out values (true: the ladder stands from foot to top; false: it leans on nothing - draw it at its
reach). Other obstacles leave them zero. Re-sent when the world changes (a building collapses, a scenario edit).

**3.4 Waves on `Weather`** (P-4). Appended: `WaveHeightM`, `WavePeriodS`, `WaveFromDeg` (degrees, 0 = north, clockwise - the topic's convention for
the wind), from HROT's `WeatherConditions` as authored / interpolated, never re-derived.

**3.5 The wave function as reference vectors** (P-5, R-161 as for thermal). `docs/clients/wave-vectors-v1.json`: HROT's `WaterSurface.WaveAt(sea,
depth, x, y, t)` over a grid of sea states, depths (including the damping over the last 3 m) and times, plus the function's version; a gateway rail
fails when the file differs from what HROT's function gives today (regenerate with `WAVE_VECTORS_WRITE=1`). The client guide states the formula; the
client ports it and checks itself against the file. Rejected: a heightfield on the wire (bandwidth per frame, and two waters that disagree).

## 4. Class diagram

```mermaid
classDiagram
    class HrotPersonDetail {
      <<existing, grows>>
      +LinkKind
      +LinkFrom
      +LinkTo
      +LinkStart
      +LinkDuration
    }
    class HrotBuildingPanels {
      <<existing DD-044, grows>>
      +Ladders : HrotBuildingLadder[]
    }
    class HrotObstacle {
      <<existing, grows>>
      +LadderLinked
      +LadderFoot
      +LadderTop
    }
    class HrotWeather {
      <<existing, grows>>
      +WaveHeightM
      +WavePeriodS
      +WaveFromDeg
    }
    class PersonState {
      <<DPS, appended>>
    }
    class BuildingPanels {
      <<DPS, appended>>
    }
    class Obstacle {
      <<DPS, appended>>
    }
    class Weather {
      <<DPS, appended>>
    }
    HrotPersonDetail ..> PersonState : DpsOutbound
    HrotBuildingPanels ..> BuildingPanels : DpsTerrainOutbound
    HrotObstacle ..> Obstacle : DpsObstacleOutbound
    HrotWeather ..> Weather : weather outbound
```

*What the picture shows: four existing pivot messages and four existing topics grow by appended fields; nothing new to register.*

## 5. Sequence diagrams

```mermaid
sequenceDiagram
    participant H as HROT node
    participant G as PersonDetailGather
    participant O as DpsOutbound
    participant C as client
    H->>H: a man starts up a ladder (LinkTraversal added, Elapsed 0)
    G->>H: read LinkTraversal, now
    G->>O: HrotPersonDetail with LinkKind Ladder, From, To, Start = now - Elapsed, Duration
    O->>C: PersonState (one sample)
    C->>C: each frame progress = (now - Start) / Duration, ladder clip facing the rungs
    H->>H: the crossing ends (component removed)
    G->>O: HrotPersonDetail with LinkKind Walk
    O->>C: PersonState (one sample)
```

## 6. Edge cases

| case | behaviour |
|---|---|
| a man killed on a ladder | HROT ends the crossing (LT-5) - `LinkKind` Walk is sent; his fall is his ordinary state |
| two crossings back to back with the same ends | the end (Walk) between them is a change, so both are sent |
| a placed ladder whose wall is destroyed | the world re-bake re-runs `TryPlaced`; a changed top re-sends the obstacle |
| no sea (an inland terrain) | waves 0; the client's lakes stay flat as HROT's do |
| a building over a bound | ladders ride chunk 0 |

## 7. Test plan

- HrotHost: a person on a Climb then a Ladder crossing sends exactly start and end samples with HROT's numbers, never one per frame, 0 B steady
  (`PersonDetailGather`'s existing suite); a building with a template ladder carries `Ladders` = `BuildingRecord.Ladders` (`TerrainPartGatherTests`);
  a placed ladder carries `TryPlaced`'s ends, an unlinked one `LadderLinked` false (`ObstacleGather`'s suite); waves follow `WeatherConditions`
  (`WeatherGather`'s suite); `WaveConformanceTests` pins `wave-vectors-v1.json` to `WaterSurface.WaveAt`.
- Real DDS: each appended field crosses to the station (the feature suites in `Plugin.DdsPlayer.Tests`); the enum mirror rail for `TraversalKind`.
- IDL refreshed; client guide: the crossing, ladders, the placed ladder's ends, waves and the wave formula.

## 8. Proposals — approved (R-178): *"yes, write DD-045 and build it"*

| | proposal |
|---|---|
| **P-1** | the crossing appended to `PersonState` (kind, from, to, start, duration), sent at start / change / end only |
| **P-2** | `BuildingPanels` gains `Ladders` from `BuildingRecord.Ladders` |
| **P-3** | `Obstacle` gains the placed ladder's ends from `LadderLinks.TryPlaced` and a linked flag |
| **P-4** | `Weather` gains wave height, period and direction from `WeatherConditions` |
| **P-5** | HROT's wave function published as reference vectors (`wave-vectors-v1.json`) with a conformance rail, the formula in the client guide |

## 9. As-built notes

*(empty until built)*

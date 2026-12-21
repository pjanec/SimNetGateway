# DD-045: DPS crossings, ladders and the sea state

| | |
|---|---|
| **Status** | approved (R-178, 2026-12-21: "yes, write DD-045 and build it"); built (T-108) |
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

Built as designed (P-1 .. P-5); the diagrams (section 2, 4, 5) match what was built. The deviations and what the build settled:

- **Pivot** (`HrotMessages.cs`): `HrotPersonDetail` appends `LinkKind` (`HrotTraversalKind`: Walk, Jump, Climb, Door, Fly, Ladder, Vault, Lift, HROT's names and order), `LinkFrom`, `LinkTo`, `LinkStart`, `LinkDuration`; `HrotBuildingPanels` appends `Ladders` (`HrotBuildingLadder(Foot, TopZ, FacingX, FacingY)`, optional); `HrotObstacle` appends `LadderLinked`, `LadderFoot`, `LadderTop`; `HrotWeather` appends `WaveHeightM`, `WavePeriodS`, `WaveFromDeg`. All are optional parameters with defaults at the end (R-133).
- **DPS** (`DpsTopics.cs`, `DpsTypes.cs`): `PersonState` + `LinkKind` (new enum `TraversalKind`, `TraversalKindWalk` .. `TraversalKindLift`), `LinkFrom`, `LinkTo`, `LinkStart`, `LinkDuration`; `BuildingPanels` + `[DdsBound(16)] Ladders` of the new struct `BuildingLadder`; `Obstacle` + `LadderLinked`, `LadderFoot`, `LadderTop`; `Weather` + `WaveHeightM`, `WavePeriodS`, `WaveFromDeg`. The IDL is refreshed. No new topic, gatherer or module.
- **Crossing** (`PersonDetailGather`, `DpsOutbound`): the kind is mapped by name through `PivotEnum<>` (a member HROT adds is Walk), the start is `simTime - LinkTraversal.Elapsed`. Two places keep the start out of the diff, because it drifts by float rounding as `Elapsed` grows: `PersonDetailGather.Normalized` (the gather sends nothing while the crossing progresses) and `DpsOutbound.PersonDue` (it compares kind, both ends and the duration, never the start); the heartbeat repeats the first start. A steady gather of a man on a crossing allocates 0 B.
- **Building ladders** (`TerrainPartGather`, `DpsTerrainOutbound.Chunk`): `BuildingRecord.Ladders` field for field (`LadderRecord.At` is the foot, its z the foot's floor); in the hash; chunk 0 only. **Measured bound:** the most ladders on one committed building is **1** (`ladder-house`, `ladder-tower`; every other template under `assets/buildings` and the base worlds of every terrain under `assets/terrain` have none - `BuildingRecords.All` / `BuildingsOf`, rail `No_committed_building_has_more_than_half_the_ladder_bound`), so `MaxLadders` = `[DdsBound]` = **16** (a power of two, 16x the maximum; a ladder is 40 bytes). Over the bound the surplus is cut (never seen in content).
- **Placed ladder** (`ObstacleGather`): **deviation from the design's premise.** Section 1 said the placed ladder already had its `Obstacle` (Height = its reach); it did not: `ObstacleGather.IsSolid` accepted only `ObstacleKind.Solid`, and a ladder is `ObstacleKind.Ladder` (never a box). It now accepts both, so a placed ladder gets an `Obstacle` (its `Height` = the reach, as for a wall) with the ends. The ends are `LadderLinks.TryPlaced` over the `TerrainWorld` singleton, the ladder entity found in `PlacedLadders` by `Entity`; computed once per terrain INSTANCE per ladder (a re-bake is a new instance) and kept in a dictionary, so a steady frame does no search and allocates 0 B. A ladder the world does not hold yet (the bake has not committed) is not linked with zero ends, and is re-sent when the world that holds it arrives. When `TryPlaced` is false the ends are its tentative ones (the design's "exactly TryPlaced's out values"); the guide tells the client to ignore them.
- **Waves** (`WeatherGather`): `WaveHeightM`, `WavePeriodS`, `WaveFromDeg` from `WeatherConditions` as authored, in the row (so a wave-only edit is a change). **No conversion:** HROT's `WaveFromDeg` is "compass degrees, 0 = from the north" (its doc comment, `WeatherConditions.cs`) and `Weather.WindFromDeg` is the same convention, so the value goes through unchanged.
- **Wave vectors** (`WaveVectors`, `WaveConformanceTests`, `docs/clients/wave-vectors-v1.json`, model `hrot-waves/1`): HROT's `WaterSurface.WaveAt` through `SeaState.Of` of a `WeatherConditions` over 6 sea states (calm, 0.5 m, 1.5 m from the west, 3 m / 9 s from the south-east, 6 m from 350 degrees, a 0.2 m lake ripple) x 8 depths (0 .. 200 m, including the 3 m damping) x 4 points x 6 times = 1 152 cases, one per line. The rail compares the regenerated text with the committed file (`WAVE_VECTORS_WRITE=1` rewrites it), checks the text is identical under `cs-CZ`, and a reference port written from the guide's formula and the file's data alone reproduces every number to 0.0005 m. The guide states the formula.
- **Thermal vectors regenerated** (`THERMAL_VECTORS_WRITE=1`): the file holds `D.Weather` structs, which now carry the three zero wave fields; the diff is purely additive (404 lines, each gaining `"WaveHeightM":0,"WavePeriodS":0,"WaveFromDeg":0`, nothing else moved). The `DpsTopicTests` / `DpsThermalTopicTests` "pure addition" rails that pinned the old field lists now pin the appended ones.
- **DIS** needs no change: `HrotIgnoredIngress` already ignores `HrotObstacle`, `HrotWeather`, `HrotBuildingPanels`, and the new fields grew existing messages only.
- **Open points left for the client guide:** the `TerrainPart` Water does not name its kind (sea, lake, river), and HROT keeps a river and a pond flat (`WaterSurface.HeightAt`); a client applies the waves to every water it knows is a lake or the sea. A later `WaterKind` on the part is an appendable field (not built here).

**Rails** (each in its feature's suite): `PersonDetailGatherTests` (crossing start / progress / end, back-to-back, name mapping, 0 B), `PivotEnumTests` (the new pair), `TerrainPartGatherTests` (ladders field for field, a ladder-only change resends, the measured bound), `DeckGatherTests` (a placed ladder's ends = `TryPlaced`, unlinked, ordinary, world change, not-yet-baked, 0 B), `AmbienceWeatherGatherTests` (each wave value alone is a change), `WaveConformanceTests` (the file, culture, grid, port), `DpsRoundFourTests` / `DpsRoundFlameTests` / `DpsTerrainTests` / `DpsDeckTests` / `DpsAmbienceWeatherTests` (real DDS: each field crosses; the enum mirror member for member; chunk 0 only; the bound pinned to the topic), `DpsTopicTests` (the appended order). **Mutations red-proved:** the start not subtracting `Elapsed`; the diff including the start; ladders dropped from `Map`; a hash that ignores ladders; `TryPlaced`'s top replaced by the foot; the wave direction offset by 180 degrees; the person diff without the link fields; ladders on every chunk; a changed vector value.

## 10. Addendum - swimming and over the side (R-179, 2026-12-21)

HROT added (backend CE-13095 part 1, CE-3735): a man deeper than 1.2 m SWIMS (`StanceStatus.Swimming`, 1 while he swims; his z on the water's
surface, no weapon; 0.5 - 1.2 m he wades on the bed, nothing new on the wire), and leaving a boat is a crossing over its side
(`TraversalKind.OverSide` = 8, appended). User: *"ok go ahead"*.

| | proposal (approved R-179) |
|---|---|
| **P-6** | `PersonState.Swimming` (bool, appended) = HROT's `StanceStatus.Swimming`, sent on change; the client draws a swimmer with his HEAD at the entity's z (the water surface) |
| **P-7** | `TraversalKind.OverSide` appended to the pivot and DPS crossing kinds (mirror by name, R-178 P-1); drawn as a man going over a boat's side into the water (crouched, down 1.5 s) |


### 10.1 As-built (T-109)

- **P-7** `HrotTraversalKind.OverSide` and DPS `TraversalKind.TraversalKindOverSide` (= 8) appended; the by-name mirror carries it (before, HROT's `OverSide` fell back to Walk). Rails: `PivotEnumTests` pair (every HROT member maps to its name), `DpsRoundFlameTests` member-for-member mirror, `PersonDetailGatherTests.An_over_the_side_crossing_is_sent_as_OverSide`, `DpsRoundFourTests` (it crosses).
- **P-6** `HrotPersonDetail.Swimming` (optional, last) = `StanceStatus.Swimming != 0`, read in `PersonDetailGather.Read` from the `StanceStatus` component it already reads for the stance (absent component = false); DPS `PersonState.Swimming` last; `DpsOutbound` copies it and `PersonDue` includes it. No deviation. Rails: `PersonDetailGatherTests.Swimming_is_sent_on_change_only_...` (0 -> 1 -> 0 = two changes, nothing over 130 frames, 0 B), `DpsRoundFourTests.Swimming_crosses_and_alone_is_a_change`, `DpsTopicTests` (append order). IDL refreshed.
- **Mutations red-proved:** flag not copied in the gather; flag missing from the change check; `OverSide` missing from the pivot enum.

# DD-036: A scenario's own terrain on DPS — walls, water, bridges, houses, removals and reshaped ground

| | |
|---|---|
| **Status** | approved (R-170, 2026-12-13) — P-1 … P-8 as proposed, plus P-9 dug soil |
| **Tasks** | T-087 (gateway); HROT CE-11074 (its half: the rules the gateway calls) |
| **Rulings honoured** | R-133 (append-only), R-128 (BCL-only `Hrot*` messages), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact); HROT R-11022 (a wall is breached in part) |
| **Related** | Unreal's ask: HROT `docs/blueprints/batches/NOTE_UnrealIg_To_UiIntegration_Scenario_Terrain_Features.md` · HROT `docs/designs/engineering/DESIGN_Breachable_Obstacle_Walls.md` §9 S5 / §8 V-5 · HROT `docs/DESIGN_Terrain_Authoring.md` §18 (features, the overlay) · DD-034 (a breach's `Centre`, `Normal`, `From`/`To`) · DD-035 (`Deck`: ground-relative deck parts) |
| **Date** | 2026-11-27 |

## 1. Context and goals

A scenario can add terrain of its own: walls, fences and hedges, water, a bridge, houses, clutter, tree groups, reshaped ground, and edits of a base
building (removal). HROT expands these terrain-feature entities into terrain PARTS (`FeatureKinds.OfKind` → `OverlayExpansion`) and merges them
into the world every node runs on. The Unreal client builds its level from the BASE terrain only, and nothing on DPS carries the scenario's parts.
⇒ Unreal shows a river crossing on dry desert, a tank driving over the Vltava with no bridge, a removed house still standing, and soon (R-11022) a
breached sandbag wall it never drew.

**Goal:** every scenario part reaches the client with the same geometry HROT simulates. The client draws it with its own look and hides a removed base
building by its key. Breaches arrive as today (`BuildingDamage`, DD-034).

**Measured (HROT `unreal-ig` `d9658d023`, `2026-11-27`):**

| | |
|---|---|
| the kinds scenarios use | clutter 49 · wall 29 · ground shape 28 · tree group 11 · water 8 · house 7 · building edit 3 · bridge 1 (`scenarios/**`, `TerrainFeature.Kind`) |
| where the parts are at run time | merged into the world and NOT kept apart: `TerrainResidency.cs:262-264` reads the compiled overlay (`TerrainFolderWorld.ReadOverlay`) and `TerrainWorldMerge.Merge`s it; the editor's live overlay (`LiveOverlayResult`, its `Parts`) merges in the bake ⇒ ⚠ nothing tells a scenario part from a base part today |
| the part schema | the world file's features (`TerrainFolderWriter`, `FeatureKinds.Line/Area`): `wall` / `fence` lines (material, height, thickness), `surface` areas (water, forest + density + canopy, scrub, open), `slab` / `ramp` (`zRef: ground`, `structure`), `building` (template or height, baseZ, floors, material), `tree` points — ⭐ the same file Unreal's terrain export already reads for the base |
| ⭐ Unreal's question 3: does water lower the ground? | ⛔ **no**. The ground mesh is cut out under every water polygon (`TerrainWorldMesh`; water is impassable, Terrain Authoring CE-6002), and the drawn water is a flat surface at **the lowest ground height round its edge** (`TerrainWorldQuery.BuildTagged`, `:283-311`) |
| ground shapes | change the height grid itself (level / raise / lower polygons with a skirt, draw order wins, Terrain Authoring G-14 / G-3) |

## 2. Block diagram

```mermaid
flowchart LR
    F[HROT terrain-feature entities] -->|expand: OverlayExpansion| OV[the scenario overlay world]
    OV -->|merge| W[the node's world]
    OV --> R1[HROT rule: ScenarioTerrain.PartsOf - new, CE-11074]
    W --> R2[HROT rule: TerrainWater.LevelOf - new, shared with the drawn mesh]
    W --> R3[HROT rule: ScenarioTerrain.HeightPatches - new]
    R1 --> G[TerrainPartGather - new, HrotHost]
    R2 --> G
    R3 --> G
    G -->|HrotTerrainPart, HrotHeightPatch| O[DpsTerrainOutbound - new]
    O -->|TerrainPart, HeightPatch| C[client]
    BD[BuildingDamage gather - unchanged, DD-034] -->|BuildingDamage| C
```

*What the picture shows:* the gateway decides nothing about geometry. Three HROT rules state the parts, the water level and the reshaped heights,
and the breaches stay on their existing path.

## 3. Key concepts and decisions

**3.1 The unit is the expanded PART, keyed by its label** (P-1). A feature expands to one or more parts, each with a stable label
`<entity guid>/<i>` (a house's walls, a bridge's slabs and ramps). The part is what HROT simulates, and its label is the key a breach record names
(`wall:<label>`, DD-034). ⛔ Not the feature entity: the client would re-expand it and would need a second copy of HROT's expansion rules (R-157).

**3.2 The schema is the world file's** (P-2). `TerrainPart` carries what a world-file feature carries, typed:

| field | for | note |
|---|---|---|
| `Label` (key, 96) | all | the part's stable label |
| `Kind` (`TerrainPartKind`) | all | `Wall` · `Fence` · `Water` · `Forest` · `Scrub` · `Open` · `Slab` · `Ramp` · `Building` · `Tree` · `RemovedBuilding` (appendable) |
| `Points` (≤ 256 `Vec3`) | all | a line's vertices, a polygon's ring, a slab's 4 corners, a tree's 1 point; X / Y the sim frame |
| `ZRef` (`TerrainZRef`) | all | `Absolute` or `Ground` (Z = above the ground under that point, DD-035's rule) |
| `Height`, `Thickness`, `BaseZ`, `Floors` | walls, buildings | as the world file |
| `Material` (32) | walls, buildings | producer vocabulary (DD-020 §3.3: `sandbags`, `concrete`, `hedge`, …) |
| `Template` (64) | buildings | the house template name (empty = an extruded footprint) |
| `Structure` (96) | slabs, ramps | the parts of one bridge (`osm-bridge/<id>` or the feature's) |
| `Density`, `Canopy` | forest | trees per hectare, canopy top |
| `WaterLevel` | water | ⭐ HROT's level (P-3) |
| `Target` (96) | `RemovedBuilding` | the BASE building's label the client hides |

**3.3 Which parts are the scenario's** (P-4). A HROT rule `ScenarioTerrain.PartsOf(world)` returns the current scenario overlay's parts. The
residency keeps the parsed overlay world beside the merge (today it is merged and dropped), and the editor's live overlay result serves the same
rule, so the two paths cannot disagree. A node without the overlay (a scenario never saved since its features were drawn) sends no parts, exactly
what HROT itself has.

**3.4 Reshaped ground as height patches** (P-5). A ground shape changes the height grid, so the client gets the RESOLVED heights
(`ScenarioTerrain.HeightPatches`: the merged grid over each shape's rectangle plus its skirt), in tiles of at most 64 × 64 samples at the grid's own
spacing (`HeightPatch { PatchId, OriginX, OriginY, Cell, Columns, Rows, Heights[], Soil[] }` — `Soil` P-9). ⛔ Not the shapes: their skirt, draw order and pad rules would
be a second implementation.

**3.5 Lifecycle.** State topics, keyed, reliable, transient-local, keep last 1. Each sample is written once per world epoch and again only when its
inputs change: in the editor a feature is moved, added or deleted live, and a removed part is disposed. Steady state sends nothing and allocates
0 B (the `PerEntitySent` bookkeeping of DD-035, keyed by label).

**3.6 Breaches are unchanged** (P-6). A wall part's breaches arrive as `BuildingDamage` (DD-034). ⚠ The client places a gap by `Centre`,
`Normal` and `From`/`To`, not by the breach's panel rank: on sloping ground HROT splits a line into pieces (CE-5015), so a rank is not a polyline
segment (HROT review V-5).

**3.x A base terrain's OWN features travel like a scenario's** (R-175, 2026-12-18; HROT CE-11128). A terrain may declare placed features
(`hrot.features`: a trench, a foxhole, a dugout, a netted road, a bridge - HROT CE-13038), expanded on load by the ONE expansion a scenario's
features go through. Their parts (boards, a thin roof, net canopies and curtains, a deck) are sent on `TerrainPart` exactly as a scenario's, from
the same `ScenarioTerrain.PartsOf`; under a scenario both sets arrive, each part keyed by its label. Still ⛔ NOT sent: the base's houses (and
removals) - they reach the client in the terrain export with every other base building - and its carved ground (in the exported height grid, never
a `HeightPatch`). User: *"isnt this the same feature just applied to the terrain at 3 times (terrain load, scenario load, scenario runtime)?"*
Rejected: an export verb for the derived parts (HROT CE-11127) - a second path for the same parts, and a torn net bay arrives only on the wire anyway.

**3.y A buried storey is a `Buried` part** (R-176, 2026-12-19; HROT underground stage A, CE-3600). A building placed `buried` (HROT
`DESIGN_Buried_Buildings_And_Moving_Rooms.md` sections 3, 4) never digs the ground (HROT R-3131): earth is solid except inside its volumes. Each storey
whose space reaches under the ground is one part, `TerrainPartKind` appended with `Buried`: label `<building>/buried/<storey>`, `Points` the footprint
ring at the floor (every Z = the floor), `BaseZ` the floor, `Height` floor to ceiling. The client cuts its drawn landscape where the ground lies inside
the volume and draws the building's interior there; the building itself travels as before (a scenario's `Building` part, or the terrain export for a
base building). Base and scenario volumes both arrive (R-175). User: *"please publish them via gateway to unreal, then tell unreal to render those"*.
Rejected: height patches dug to the room (the user ruled the ground untouched; a 1 m grid cannot draw a 1 m doorway); a separate topic (a volume is a
terrain part with a footprint, a floor and a height - the existing shape).

## 4. Class diagram

```mermaid
classDiagram
    class ScenarioTerrain {
        <<HROT rule, new>>
        PartsOf(world) list
        HeightPatches(world) list
    }
    class TerrainWater {
        <<HROT rule, new>>
        LevelOf(world, surface) float
    }
    class HrotTerrainPart {
        <<Protocol.Hrot, BCL only>>
        Label Kind Points ZRef Height Thickness BaseZ Floors Material Template Structure Density Canopy WaterLevel Target
    }
    class HrotHeightPatch {
        <<Protocol.Hrot>>
        PatchId OriginX OriginY Cell Columns Rows Heights
    }
    class TerrainPartGather {
        <<HrotHost, new>>
        Gather(world) 0 B steady
    }
    class DpsTerrainOutbound {
        <<Plugin.DdsPlayer, new>>
    }
    class TerrainPart {
        <<DPS topic, appended>>
    }
    class HeightPatch {
        <<DPS topic, appended>>
    }
    class PerEntitySent {
        <<existing, DD-035>>
    }
    TerrainPartGather ..> ScenarioTerrain
    TerrainPartGather ..> TerrainWater
    TerrainPartGather --> PerEntitySent : keyed by label
    TerrainPartGather ..> HrotTerrainPart
    TerrainPartGather ..> HrotHeightPatch
    DpsTerrainOutbound ..> TerrainPart
    DpsTerrainOutbound ..> HeightPatch
```

## 5. Sequence diagrams

### 5a. A scenario loads

```mermaid
sequenceDiagram
    participant H as HROT node
    participant G as TerrainPartGather
    participant O as DpsTerrainOutbound
    participant C as client
    H->>H: load - base terrain + the scenario overlay
    H->>G: world epoch N (Session)
    G->>H: ScenarioTerrain.PartsOf, HeightPatches, TerrainWater.LevelOf
    G->>O: every part and patch once
    O->>C: TerrainPart x n, HeightPatch x m
    C->>C: draw walls, water at WaterLevel, decks, houses - hide RemovedBuilding targets - apply patches
    C-->>H: ClientWorld epoch N Ready
```

### 5b. A wall is breached

```mermaid
sequenceDiagram
    participant H as HROT
    participant C as client
    H->>H: a charge breaches wall part guid-0
    H->>C: BuildingDamage wall-guid-0 with Centre, Normal, From-To (DD-034, unchanged)
    C->>C: cut the drawn wall at Centre along Normal, From-To wide
```

### 5c. The editor moves a feature live

```mermaid
sequenceDiagram
    participant E as editor
    participant G as TerrainPartGather
    participant C as client
    E->>E: the live overlay re-expands the moved feature
    G->>G: the part's inputs changed - its label resent, a vanished label disposed
    G->>C: TerrainPart (new geometry) - dispose (gone)
```

## 6. Edge cases and error handling

| case | behaviour |
|---|---|
| a polygon or line longer than 256 points | split into consecutive parts `<label>#k` (a line overlapping by one vertex); the client joins them by the label stem |
| a height patch larger than 64 × 64 | tiled; `PatchId` = shape label + tile index |
| a node without the compiled overlay | no parts (HROT has none either); not an error |
| a breach on a part the client has not drawn yet | the client keeps the `BuildingDamage` until the part arrives (the existing rule for a key it does not know) |
| recording replay | the overlay comes back by its hash (HROT O-8); the parts are re-sent at the replay's world epoch |
| clutter parts | sent as `Building` (template) or `Tree` parts, as they expand; ⚠ to measure which part kinds clutter expands to (§8 P-7) |

## 7. Test plan

- **Contract:** `DpsTopicTests` for the two new topics (append-only; the IDL refresh only gains lines; the topic count asserted).
- **Host (HrotHost.Tests, real HROT world built in code):** a wall, a water and a bridge feature produce their parts with the world file's numbers; the
  water level equals `TerrainWater.LevelOf`; a ground shape produces patches equal to the merged grid; a `remove` edit produces a `RemovedBuilding`
  naming the base label; a moved feature re-sends its parts and disposes vanished labels; steady state allocates 0 B and sends nothing.
- **Invariants:** every label HROT's overlay holds is sent exactly once per epoch; no base part is ever sent; a breach's `BuildingDamage` key equals the
  part's `Label`.
- **Plugin:** the outbound writes, updates and disposes by key over real DDS.
- **Acceptance with Unreal:** `bl-placed-bridge` (the river at its level, the deck over it); `stechovice-battle` (the authored bridge, the removed house);
  `va-dozer-breach-wall` (HROT CE-11072: the sandbag wall drawn, then cut where HROT cut it).

## 8. Proposals — approved (R-170): *"option A please"* (P-1 … P-8 as proposed, with P-9 dug soil)

| | proposal | lean |
|---|---|---|
| P-1 | the unit is the expanded part keyed by its label, not the feature entity | ⭐ yes: the client never re-expands (R-157) |
| P-2 | the `TerrainPart` schema is the world file's features, typed | ⭐ yes: Unreal's terrain export already reads that file for the base |
| P-3 | water carries HROT's level (the lowest ground round its edge, the drawn mesh's rule), exposed as `TerrainWater.LevelOf` and shared with that mesh | ⭐ yes |
| P-4 | HROT keeps the scenario overlay world beside the merge, and one HROT rule (`ScenarioTerrain.PartsOf`) serves both the compiled and the editor's live overlay | ⭐ yes (HROT CE-11074) |
| P-5 | reshaped ground as height patches of the resolved grid, not the shapes | ⭐ yes |
| P-6 | breaches unchanged; the client places a gap by `Centre` / `Normal` / `From`–`To` | ⭐ yes |
| P-7 | v1 covers walls, fences, hedges, water, forest, scrub, open, bridges, houses, trees, removals and ground; clutter after a measurement of what it expands to | ⭐ yes |
| P-8 | an `Enterable` / `Door` building edit (kind 16, BE-3) is not sent in v1 (it changes no outside look) | ⭐ yes |
| P-9 *(added 2026-12-13, user: "for trenches the ground stays green but it should become soil-colored (brown or something) where dug")* | **dug soil**: `HeightPatch` appends **`Soil`** — one byte per sample on the patch's grid (0 = untouched ground … 255 = bare dug soil), from ONE HROT rule (`GroundPatches.SoilOf`: a ditch's / foxhole's footprint and spoil, a `Lower` ground area's cut, HROT CE-11111) that HROT's own 3-D map draws with too. A **crater** is always dug soil (its bowl and rim, DD-030 `GroundDamage`): stated in the client guide, no new field | ⭐ yes — the client colours exactly where HROT does (R-157) |

## 9. As-built notes

### T-087 as built (2026-12-13; HROT CE-11074 + CE-11111)

- **HROT's three rules (CE-11074), shared with its own drawing** - `TerrainWater.LevelOf(world, surface | polygon)` (`TerrainWater.cs`): the drawn mesh's `AppendWater` now CALLS it (its inline copy is gone), so a client's water is HROT's by construction; `ScenarioTerrain.PartsOf(mergedWorld)` and `ScenarioTerrain.HeightPatches(mergedWorld)` (`ScenarioTerrain.cs`). **P-4 as built:** `TerrainWorldMerge.Merge` keeps the overlay world beside the merge (`TerrainWorld.OverlayWorld`, copied by the obstacle-bake derivation) and the overlay's document text rides on that world (`TerrainWorld.AttachOverlayJson`, set by the compiled overlay's reader `TerrainFolderWorld.ReadOverlay` and by the editor's `LiveOverlay.Expand`), so ONE rule reads the parts whichever way the overlay arrived. Parts come from the overlay DOCUMENT (the expansion's own features: wall / fence / surface / slab / ramp / tree / prism / remove) and houses from the overlay world's building records; `ground` and `corridor` features are patches, not parts.
- **Craters are never in a patch (HROT CE-11112, 2026-12-13)** - `HeightPatches` samples the ground WITHOUT baked craters (`TerrainWorld.SimHeight`); first built on `Height`, which holds the craters a bake lays in, so a crater inside a patch tile went twice (in the heights and as `GroundDamage`). Found by the Unreal client's question. A crater's depth travels only as `GroundDamage`; its soil is also in the tile's `Soil` (combined by max).
- **The classes as designed**: `TerrainPartGather` (`HrotHost`) asks the rules only when the merged `TerrainWorld` singleton instance changed (a load; the editor's live re-bake), diffs by label / patch id with a content hash, sends `HrotTerrainPart` / `HrotHeightPatch` for what is new or changed and `...Removed` for what went; steady = one reference comparison, 0 B (rail). `Clear()` at a world boundary starts again. `DpsTerrainOutbound` maps and writes; a ring over 256 points is split into `<label>#k` instances (lines overlap by one vertex), a removal disposes every chunk.
- **P-9 as built**: `GroundPatches.SoilOf(world, x, y)` (`GroundSoil.cs`): a Ditch/Foxhole or `Lower` shape is 255 inside and the SAME smooth weight the height uses over its skirt; a crater is 255 in its bowl and fades linearly across its rim; level, raised areas and berms are 0. HROT's 3-D ground mesh tags each ground cell `soil-1..4` (`TerrainWorldMesh.GroundBins.GroundMaterialAt`), `TerrainLayer3D` blends the ground colour to `SoilColor` by it. A patch carries `Soil` per sample from the same call.
- **Deviations**: (1) `Soil` is a `sequence<octet,4096>`, `Heights` a `sequence<float,4096>` (tiles <= 64 x 64). (2) Clutter is sent as `Building` with no template (an extruded footprint of `Height`/`Material`, P-7); `Enterable`/`Door` edits (P-8) send their generated house as a `Building` part and the base building as `RemovedBuilding` (they are one expansion). (3) A `forest` part's `Canopy` is the expansion's default (the document carries none) - the world file's own. (4) Craters of `GroundDamage` are not height patches: they keep their topic and are soil by the client guide's rule. (5) The recording replay re-sends at the replay's epoch like any new world (no special case built).
- **Rails**: HROT `TerrainWorldMergeTests.CE11074_*` / `CE11111_*`, `CraterTests.CE11111_*`; gateway `TerrainPartGatherTests` (real merged world), `DpsTerrainTests` (real DDS: copy, update, dispose, chunking, soil), topic / contract / IDL tests (71 topics).

### R-175 as built (2026-12-18; HROT CE-11128, T-102)

- HROT `TerrainWorld.FeatureWorld` (set once by `BaseFeatures.Expand`, carried by the merge, a removal and the obstacle bake); `ScenarioTerrain.PartsOf` lists its parts first,
  then the scenario's; it skips the base's houses and removals; `HeightPatches` skips the base features' ground. No gateway code change: `TerrainPartGather` already calls
  `PartsOf`. The `TerrainPart` topic comment now says which base parts come. Rail: HROT `GroundCarveOnLoadTests.CE11128_*`.

### R-176 as built (2026-12-19; HROT CE-3600, T-104)

- `HrotTerrainPartKind.Buried` and DPS `TerrainPartKindBuried` appended (value 12; the protocol stays 1.0, as every appended member). `TerrainPartGather`
  needs no change (HROT's `ScenarioTerrain.PartsOf` lists the volumes; `PivotEnum` maps by name). Topic comment, client guide and committed IDL updated.
- Rails: `TerrainPartGatherTests.A_buried_storey_is_sent_as_a_Buried_part_with_its_footprint_floor_and_height` (HROT's numbers, no height patch),
  `DpsTerrainTests.A_buried_part_is_copied_with_its_kind_floor_and_height` (real DDS), the enum mirror rails (`PivotEnumTests`, `DpsTerrainTests`).


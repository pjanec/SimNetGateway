# DD-044: DPS scenario building panels — a scenario's buildings with their walls, openings, floors and stairs

| | |
|---|---|
| **Status** | approved (R-177, 2026-12-20: "yes, approved, build it"); building (T-105) |
| **Tasks** | T-105 |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact, no client re-expansion), R-170 (DD-036), R-175 (base features' parts travel like a scenario's), R-176 (buried volumes) |
| **Related** | DD-036 (scenario terrain parts: the `Building` part this completes) · HROT `docs/designs/underground/DESIGN_Buried_Buildings_And_Moving_Rooms.md` §8.1 (`ScenarioTerrain.BuildingsOf`, CE-3708) · HROT notes `NOTE_UiIntegration_To_Backend_Scenario_Buildings_Reach_Clients_As_Solid_Blocks.md` (CE-11130) and `NOTE_Backend_To_UiIntegration_Scenario_Buildings_Records.md` (the answer) |
| **Date** | 2026-12-20 |

## 1. Context and goals

A scenario's building reaches a client today as ONE `TerrainPart` of kind `Building`: footprint, `BaseZ`, `Height`, `Floors`, `Template` (DD-036
§3.2). A building with no template name is drawn as an extruded block (the contract), and Unreal draws every scenario building that way
(`HrotDpsWorld.cpp:2117`, a hand-made `bunker` aside). HROT's underground stage B builds tunnels, the side dugout and the underground post's
entrance as buildings with INLINE templates (no name), so after stage A's landscape cut (R-176) the IG would fill each hole with a solid block: no
passage, no doorway, no stair. The same is true of any house a scenario places. Only the BASE terrain's houses reach a client with real walls, through
`hrot-ig-export panels` at import.

HROT now has the one rule that gives a building as a client builds it: `ScenarioTerrain.BuildingsOf(merged)` → `BuildingRecord` (CE-3708): the walls in
the damage wire's panel rank with material and openings, and the floors and stairs the building owns. The export's panels file is written from the
same records.

**Goal:** send every building the scenario's overlay and the base terrain's own placed features add, ONCE, on a keyed DPS state topic in that record's
shape, so a client builds it from the same panel format it imports for the base terrain. **Out of scope:** the base terrain's own houses (the export),
moving buildings (HROT stage D: a framed building), the client's builder (Unreal's).

## 2. Block diagram

```mermaid
flowchart LR
    SC[scenario overlay + base placed features] -->|HROT merge| MW[merged TerrainWorld]
    MW -->|ScenarioTerrain.PartsOf| TP[TerrainPartGather]
    MW -->|ScenarioTerrain.BuildingsOf| TP
    TP -->|HrotTerrainPart / HrotBuildingPanels| HO[HROT host inbound]
    HO --> DO[DpsTerrainOutbound]
    DO -->|DPS_TerrainPart| CL[client - Unreal]
    DO -->|DPS_BuildingPanels NEW| CL
    EX[hrot-ig-export panels] -->|same BuildingRecords| CL
```

*What the picture shows: one HROT walker (`BuildingRecords`) feeds both the export (base houses) and the wire (scenario houses), and the gateway's one
terrain gatherer sends the buildings beside the parts, on the same world-change trigger.*

## 3. Key concepts and decisions

**3.1 One sample per building, keyed like the damage** (P-1). Topic `BuildingPanels`, key `Key` = `<terrain>/<label>` (`BuildingDamages.KeyOf`, the key
`BuildingDamage` / `WindowDamage` carry), with `Label` (the `TerrainPart` label of the same building). Reliable, transient-local, keep-last 1, written
when the building first appears and when it changes, disposed when it goes — the `TerrainPart` lifecycle (DD-036). A client that has a
`BuildingPanels` sample for a label builds the building from it and does NOT draw that label's `Building` part as a block.

**3.2 Flat lists, no nested sequences** (P-2). `Panels` (rank order = list index = the damage wire's `Panel`); each panel names its openings as a run
(`OpeningsFirst`, `OpeningsCount`) of one flat `Openings` list (in panel order; an opening's index within its run = the wire's `Opening`); `Walkables`
each name a run of the flat `Vertices` (`Vec3d`, world frame) and `Triangles` (indices into the walkable's own run). Rejected: a list of panels each
holding a list of openings — nested bounded sequences of structs are a new shape for every client's IDL reader; runs are the same data.

**3.3 The meaning, not the look** (P-3, R-146). Per panel: `A`, `B` (x, y), `Base`, `Top`, `Thickness`, `Storey`, `Material` (the producer's word:
`log-earth`, `brick`, `timber` …). Per opening: `Kind` (door / window / gap), `At` (along the panel from `A`), `Width`, `Sill`, `Head`, `Glazed`,
`DoorKey` (the `DoorState` key, DD-041). Per walkable: `Kind` (slab / ramp). Building: `Template` (empty for an inline template), `BaseZ`, `Storeys`.
Rejected: sending the template text — the client would re-expand HROT's templates (R-157).

**3.4 Bounds and chunking** (P-4). Bounds `Panels` 512, `Openings` 512, `Vertices` 4096, `Triangles` 12288 (indices), `Walkables` 256 — to be
MEASURED in the build against the largest committed scenario and terrain building (the post, a multi-storey house) and set with headroom. A building
over a bound is cut into instances `<key>#k`, each a whole run of panels (ranks kept) and whole walkables; a client joins them by the stem, as
`TerrainPart` (DD-036).

**3.5 Which buildings** (P-5). Exactly `ScenarioTerrain.BuildingsOf(merged)`: the overlay's buildings and the base's placed features' (R-175); never the
base terrain's own houses (export). Buried or not, a bridge structure never (its slabs and ramps are parts).

**3.6 One gatherer** (P-6). `TerrainPartGather` (it already asks HROT only when the merged world instance changes and diffs by label) gathers the
buildings too, by a content hash per key; no second change detector. Load / re-bake time only; a steady gather allocates 0 B (the existing rail).

## 4. Class diagram

```mermaid
classDiagram
    class ScenarioTerrain {
      <<HROT existing>>
      +PartsOf(merged) ScenarioPart[]
      +BuildingsOf(merged) BuildingRecord[]
    }
    class BuildingRecord {
      <<HROT existing CE-3708>>
      Key, Label, Template, BaseZ, Storeys
      Panels : PanelRecord[]
      Walkables : WalkableRecord[]
    }
    class TerrainPartGather {
      <<gateway existing, grows>>
      +Gather(world, inbound)
      parts by label, buildings by key
    }
    class HrotBuildingPanels {
      <<gateway NEW pivot message>>
      Key, Label, Template, BaseZ, Storeys
      Panels, Openings, Walkables, Vertices, Triangles
    }
    class HrotBuildingPanelsRemoved {
      <<gateway NEW>>
      Key
    }
    class DpsTerrainOutbound {
      <<gateway existing, grows>>
      chunks over the bounds
    }
    class BuildingPanels {
      <<DPS topic NEW>>
      Key [key], Label, Template, BaseZ, Storeys
      Panels, Openings, Walkables, Vertices, Triangles
    }
    ScenarioTerrain ..> BuildingRecord : builds
    TerrainPartGather ..> ScenarioTerrain : asks on a world change
    TerrainPartGather ..> HrotBuildingPanels : emits
    TerrainPartGather ..> HrotBuildingPanelsRemoved : emits
    DpsTerrainOutbound ..> BuildingPanels : writes / disposes
```

*What the picture shows: the only new types are the pivot message pair and the DPS topic; the producer is HROT's existing record and the gatherer and
outbound are the existing terrain ones, grown.*

## 5. Sequence diagrams

```mermaid
sequenceDiagram
    participant H as HROT node
    participant G as TerrainPartGather
    participant O as DpsTerrainOutbound
    participant C as client
    H->>G: merged world instance changed (load or live re-bake)
    G->>H: PartsOf(merged), BuildingsOf(merged)
    G->>G: diff parts by label, buildings by key (content hash)
    G->>O: HrotBuildingPanels for new or changed keys
    O->>C: DPS BuildingPanels (key, or key#k chunks)
    G->>O: HrotBuildingPanelsRemoved for a key that went
    O->>C: dispose the instance(s)
    C->>C: build walls with openings, floors, stairs - skip the label's Building block
```

Edge: a building edited in the editor re-bakes the world: only its key is resent. A seek / new world: the gatherer is cleared and everything is sent
once more (as DD-036).

## 6. Edge cases and error handling

| case | behaviour |
|---|---|
| a building over a bound | chunked `<key>#k` (3.4); every chunk disposed with it |
| an inline template | `Template` empty; the panels are what count |
| a buried building | its walls as any; its `Buried` parts (R-176) cut the landscape; no roof slab is among its walkables (the earth is its lid) |
| a door state / a breach | unchanged topics (`DoorState`, `BuildingDamage`), keyed by `DoorKey` / `Key` + panel rank from this record |
| the base terrain's house | never here (export) |

## 7. Test plan

- HROT host: a merged world with a scenario house (named template), a tunnel and a side dugout → one `HrotBuildingPanels` per `BuildingsOf` record with
  HROT's numbers (panel ranks, openings runs = the record's lists, walkables runs); a moved building resends only its key; a deleted one is removed; a
  steady gather allocates 0 B (existing rail).
- Real DDS (`DpsTerrainTests`): a sample is copied with its runs; an over-bound building arrives as `#k` chunks that rebuild the record; removal disposes
  all chunks.
- Committed IDL refreshed; the DPS client guide gains the topic.

## 8. Proposals — approved (R-177): *"yes, approved, build it"*

| | proposal |
|---|---|
| **P-1** | a keyed state topic `BuildingPanels`, one sample per building, key `<terrain>/<label>`, the `TerrainPart` lifecycle; a client builds from it and skips that label's block |
| **P-2** | flat lists with runs (panels → openings run; walkables → vertices / triangles runs), no nested sequences |
| **P-3** | the fields of HROT's `BuildingRecord`, meaning only (material is the producer's word) |
| **P-4** | bounds measured in the build, then set with headroom; over a bound ⇒ `<key>#k` chunks of whole panel runs and whole walkables |
| **P-5** | exactly `ScenarioTerrain.BuildingsOf(merged)`: overlay + base placed features; never the base terrain's own houses |
| **P-6** | grown inside the one `TerrainPartGather` / `DpsTerrainOutbound`, no second gatherer |

## 9. As-built notes

*(empty until built)*

# DD-043: DPS solid building collapse — garages and sheds flattened, keyed like houses

| | |
|---|---|
| **Status** | approved (R-173, 2026-12-15: the user "Unreal sent some notes regarding identifying the buildings. Please read them and adopt."); to build (T-101) |
| **Tasks** | T-101 |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact), R-128 (BCL-only `Hrot*` messages) |
| **Related** | HROT `docs/designs/structure-damage/DESIGN_Solid_Building_Collapse.md` (R-11025, P-6: the collapse's own DPS topic; CE-11116 built the HROT side) · HROT note `NOTE_UnrealIg_To_UiIntegration_Surface_Holes_And_Solid_Keys.md` §2 (the client's key) · DD-018 3.6a (`BuildingDamage`, the house collapse and its key) · DD-030 (damage times: `CollapsedAt`, `CollapseCause`, `CollapseBlast`) · DD-042 (felled trees, deferred, separate) |
| **Date** | 2026-12-15 |

## 1. Context and goals

HROT now collapses a SOLID building (a garage, a shed, a hut — R-4193's non-enterable prisms) into a low rubble heap when an HE burst or a tank /
bulldozer ram flattens it (HROT CE-11116). It records it in its own per-cell `SolidDamage` (key = the prism's box centre in cm, when, the cause, the
blast point). A client has no use for that key: the Unreal client keeps every building — houses and solids alike — in its damage index under
**`<terrain>/<label>`**, the key `BuildingDamage` uses, and its collapse path already works for a solid entry (`"panels": false`). So the topic sends
the LABEL. Goal: a client flattens the same garages HROT does, a late joiner included, with the time, cause and blast point for its dust.

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT node"]
        SD["SolidDamage records per cell (CE-11116)"]
        CS["CollapsedSolids view"]
        LR["NEW HROT rule SolidBuildings.LabelKeyOf(world, key) -> terrain/body label"]
        RH["SolidBuildings.RubbleOf -> the heap's height"]
    end
    subgraph GW["HrotHost"]
        G["NEW SolidCollapseGather"]
    end
    subgraph PL["Plugin.DdsPlayer"]
        O["NEW DpsSolidCollapseOutbound"]
    end
    SD --> CS --> G
    LR --> G
    RH --> G
    G --> O --> T["DPS SolidCollapse topic (key = terrain/label)"]
```

*What the picture shows: the gateway derives nothing — the label and the heap height come from HROT rules (R-157); the gather only diffs and maps.*

## 3. Key concepts and decisions

| # | Decision | Rejected (one line each) |
|---|---|---|
| P-1 | a keyed state topic **`SolidCollapse`**, key **`Key`** = `<terrain>/<label>` of the solid's BODY prism (never its `-roof` cap), built by the SAME rule as `BuildingDamage`'s key (`world.Name + "/" + label`) | HROT's centre-cm key: the client cannot look it up · `BuildingDamage.Collapsed`: indexed by the enterable building index a solid has not |
| P-2 | fields mirror the house collapse (DD-030): `CollapsedAt` (sim s), `CollapseCause` (`BreachCause`), `CollapseBlast` (`Vec3d`), plus `RubbleHeight` (m above the solid's base, HROT's `RubbleOf` - 18 % today) | the client computing 18 %: a second copy of HROT's rule (R-157) |
| P-3 | reliable, TransientLocal keep-last 1, world partition (every seat), Discrete; written when a solid collapses; **disposed** when it is no longer collapsed (a seek back) and every instance at a new `WorldEpoch` | an event: a late joiner and a replay jump would lose it |
| P-4 | HROT owns the label lookup: a new rule `SolidBuildings.LabelKeyOf(TerrainWorld, (int X, int Y) key)` → the body prism's `<terrain>/<label>` (null when the key names no solid in this world) | the gateway scanning prisms itself: HROT's knowledge of body vs cap duplicated |
| P-5 | the gather reads the `CollapsedSolids` view (the union every HROT reader uses), compares its `Hash` once per frame (0 B steady), and diffs by key on a change | per-record entity walking: the view already unions the records |

## 4. Class diagram

```mermaid
classDiagram
    class SolidCollapse {
      <<DPS topic, NEW>>
      string Key
      double CollapsedAt
      BreachCause CollapseCause
      Vec3d CollapseBlast
      float RubbleHeight
    }
    class HrotSolidCollapse { <<Hrot message, NEW>> Key; CollapsedAt; Cause; Blast; RubbleHeight }
    class HrotSolidCollapseEnded { <<Hrot message, NEW>> Key }
    class SolidCollapseGather { <<HrotHost, NEW>> Gather(world, inbound); Clear() }
    class DpsSolidCollapseOutbound { <<Plugin.DdsPlayer, NEW>> }
    SolidCollapseGather ..> HrotSolidCollapse
    SolidCollapseGather ..> HrotSolidCollapseEnded
    DpsSolidCollapseOutbound ..> SolidCollapse
```

## 5. Sequence

```mermaid
sequenceDiagram
    participant H as HROT (CE-11116)
    participant V as CollapsedSolids view
    participant G as SolidCollapseGather
    participant O as DpsSolidCollapseOutbound
    participant C as client
    H->>V: a shell flattens garage_1 - its SolidDamage entry is written
    G->>V: Hash changed? yes - diff the set
    G->>H: LabelKeyOf(world, key), RubbleOf(world, prism)
    G->>O: HrotSolidCollapse(demo-city-green/bldg_garage_1, at, Detonation, blast, 0.72)
    O->>C: SolidCollapse sample (key demo-city-green/bldg_garage_1)
    C->>C: cut the building out of its tile, put rubble of RubbleHeight, dust from CollapseBlast
    Note over G,C: a seek back before the collapse - the key leaves the set - the instance is disposed, the client restores the garage
```

## 6. Edge cases

A key with no solid in the world (a stale record from another terrain): not sent, logged once. Two solids sharing a label: both keys map to one
label; sent once (the client has one entry per label). A solid with no label: not sent (no client key). A late joiner: TransientLocal gives every
collapsed solid. A new world: every instance disposed, the next gather sends the new world's set.

## 7. Test plan

Over HROT's real rules on the real `solid-yard` terrain: a collapse of `Garage 1` arrives keyed `solid-yard/<its label>` with the record's time, cause,
blast and HROT's heap height; the roof cap is never a key; a seek back disposes it; a world epoch disposes all; steady state 0 B; real DDS: a late
joiner gets the set. Mutations: the cap's label sent; the dispose dropped; the heap height computed in the gateway; the hash gate dropped.

## 8. Proposals

All of P-1 … P-5 are approved (R-173).

## 9. As-built notes

T-101 built (2026-12-15; HROT CE-11120). As designed: P-1 .. P-5 unchanged, no deviation.

- **HROT**: `SolidBuildings.LabelKeyOf(TerrainWorld, (X, Y))` (new): `<terrain>/<body label>` in the form of `BuildingDamages.KeyOf` (the bare label for a nameless world), the roof cap never names it, `null` for an unknown key; cached per world (a dictionary built once), a call allocates 0 B.
- **Contract**: `HrotSolidCollapse(Key, CollapsedAt, Cause, Blast, RubbleHeight)` and `HrotSolidCollapseEnded(Key)`; DPS topic `SolidCollapse` (key `Key` <= 256, `CollapsedAt`, `CollapseCause`, `CollapseBlast`, `RubbleHeight`; reliable, TransientLocal keep-last 1, world partition, Discrete), appended to `AllTopics` (72 topics); IDL refreshed; the protocol minor stays 1.0.
- **Gather** (`SolidCollapseGather`, HrotHost): reads `CollapsedSolids.Of(world)`, one compare of its `Hash` per frame; on a change diffs by label key (a new or changed collapse is sent, a key that left the set is ended once); the heap height is `RubbleOf` top - base for the prism found by `SolidBuildings.Near` + its key; a stale key (no solid of the terrain) and a second solid on one label are not sent; `Clear()` at a world boundary and when the terrain changes. `EcsHrotAdapter` registers `SolidDamage`, leaves its record entities out of the unit query (like `BuildingDamage`) and calls the gather after the building gather. `DpsSolidCollapseOutbound` writes / disposes (a key over 256 is cut, an empty key or non-finite time not written).
- **Rails**: HROT `SolidCollapseTests.CE11120_*` (garage and cap give the body's label; real solid-yard and Stechovice terrains: every solid body keyed, `Garage 1-roof` names `Garage 1`; unknown null; 0 B); gateway `SolidCollapseGatherTests` (keyed by terrain + body label, record time / cause / blast, HROT's heap height; cap never a key and a stale key skipped; steady 0 B and one send per change; a collapse leaving the set ended once, a new world resends; the adapter's gather), `DpsSolidCollapseTests` over real DDS (a late joiner gets the set, the end disposes only its instance, key bounds), topic / contract / profile rows. Mutations: the end dropped, the dispose dropped, the heap height computed in the gateway, the heap height not copied - each red; the cap's label sent and the terrain name dropped - red on the HROT side (`LabelKeyOf` chooses the label); the hash gate dropped SURVIVED: the diff is idempotent and 0 B without it, so the gate only saves CPU and no rail can observe it.

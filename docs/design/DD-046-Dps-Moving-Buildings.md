# DD-046: DPS moving buildings — a vehicle's layout, the men aboard, and its breaches

| | |
|---|---|
| **Status** | approved (R-180, 2026-12-22: "yes, approved, build it"); built (T-110) |
| **Tasks** | T-110 (this design and its build), T-111 (the frame-breach fix, done) |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact, the client never re-derives), R-177 (DD-044 building records) |
| **Related** | HROT `docs/designs/underground/DESIGN_Buried_Buildings_And_Moving_Rooms.md` §7.5a (frame doors and breaches, CE-3609), §7.7 (riders across nodes, CE-3611), §7.8 / §7.8a (the hull and the layout as a client builds it, CE-3787) · HROT `docs/designs/naval/DESIGN_Vehicles_With_Decks.md` (H-1 the type names the layout) · HROT notes `NOTE_UiIntegration_To_Backend_Frame_Interiors_And_Aboard_For_The_IG.md` (the ask, CE-11133) and `NOTE_Backend_To_UnrealIg_Frame_Layouts.md` (the answer) · DD-044 (`BuildingPanels`) · DD-045 (`PersonState` crossings) |
| **Date** | 2026-12-22 |

## 1. Context and goals

HROT now has **moving buildings**: a vehicle (a landing craft, a bus, a truck, a ship, a C-130) whose TKB type names a building template, its
**layout** (HROT component `FramedBuilding`, the template expanded once in the vehicle's own frame). Men walk in it and stand on its decks; its
walls stop rounds and can be breached. The vehicle's own 3-D model draws its hull. 🔒 User: *"Our vehicles are usually modelled without the
interior ... most cases are just that the moving building in a vehicle has no inner walls or floors/roofs as they are merged with vehicle's hull (bus,
smaller ships, truck). so unreal must know what walls/floors/roofs are merged to avoid rendering them"*.

HROT has built what a client needs (backend, `2026-12-22`):

| HROT fact | where |
|---|---|
| the layout as building records in the vehicle's frame, every piece with `Merged` (the hull: the model draws it) | `FrameLayouts.RecordsOf(...)` (CE-3787), the same `BuildingRecords` walker DD-044 maps |
| a door inside: its opening's `DoorIndex`; the live door is the door entity keyed `frame/<vehicle network id>/<DoorIndex>` | `OpeningRecord.DoorIndex`, `FrameDoors.KeyOf` |
| who stands in which vehicle, where, facing where | component `Aboard` (`Frame`, `Local`, `LocalYaw`), replicated to every node (CE-3611, `dtAboard`) |
| a breach of a vehicle's wall | `BuildingDamage.FrameId` = the vehicle's network id, `Building` 0, panels = the template's ranks (CE-3609 slice 2) |

Goals: a client draws a vehicle's layout (its non-merged pieces) under the vehicle's actor, places a man aboard at the vehicle's pose × his place
in it, and cuts a breach into a vehicle's wall. Non-goals: the camera inside the hull (cut-away, back faces: the client's call, HROT §7.8);
windows on a vehicle (HROT keeps none: §7.5a); items and bodies aboard (later, the same field on their topics).

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT world (the gateway is a node)"]
        FB[FramedBuilding on the vehicle]
        FL[FrameLayouts.RecordsOf]
        AB[Aboard on the man]
        BD[BuildingDamage with FrameId]
        DS[door entities frame/id/i]
    end
    subgraph GW["gateway HrotHost"]
        FLG[FrameLayoutGather - new]
        LG[LookGather]
        PDG[PersonDetailGather]
        BDG[BuildingDamageGather]
        DG[DoorGather]
    end
    subgraph DPS["DPS topics"]
        BP[BuildingPanels key terrain/frame/template]
        VL[VehicleLook + Layout]
        PS[PersonState + Aboard fields]
        DMG[BuildingDamage key frame/id]
        DOOR[DoorState]
    end
    FB --> FLG
    FL --> FLG
    FLG --> BP
    FB --> LG --> VL
    AB --> PDG --> PS
    BD --> BDG --> DMG
    DS --> DG --> DOOR
```

*What the picture shows: one new gather (the layout), everything else is a field on a gather and topic that already exist; HROT computes every
fact, the gateway only maps it.*

## 3. Key concepts and decisions

| # | decision | rejected (one line each) |
|---|---|---|
| D-1 | **A layout is a `BuildingPanels` sample** keyed `<terrain>/frame/<template>` (`Label` = `frame/<template>`, `Template` = the template), coordinates in the **vehicle's frame** (x forward, z up from the vehicle's origin), published once per template the world's framed entities use | a new topic — `BuildingPanels` already carries walls, openings, floors, stairs, ladders and chunking (DD-044); per vehicle — frames are rigid, the same template gives the same records (HROT caches per template) |
| D-2 | **keyed per TEMPLATE in a terrain, not per TKB type**: the template is read from the terrain's own folder first (`TerrainWorld.FrameAssets`), and two types may share one template | per TKB type — two keys for one layout, and the terrain-folder lookup is invisible to a type key |
| D-3 | **`Merged` appended to `BuildingPanel` and `BuildingWalkable`** = HROT's `PanelRecord.Merged` / `WalkableRecord.Merged`: the vehicle's model draws it, a client must NOT. Always false for a terrain building | omitting merged pieces — the user's rule: the client must know them (a merged wall still carries the vehicle's own door opening) |
| D-4 | **`DoorIndex` appended to `BuildingOpening`** (−1 = none) = HROT's `OpeningRecord.DoorIndex`; in a layout `DoorKey` is empty and the live door is `frame/<vehicle EntityId>/<DoorIndex>` (a `DoorState` sample, unchanged) | a door key in the layout — the layout is shared by every vehicle of the template, the key names one vehicle |
| D-5 | **the vehicle → layout link: `VehicleLook.Layout`** (appended, the `BuildingPanels` key; empty = none), from the vehicle's `FramedBuilding` | the client mapping TKB type → template — misses a layout HROT gives otherwise (an authored `FramedBuilding`, Decks §5c "an authored one kept") and re-derives HROT's lookup (R-157) |
| D-6 | **the man aboard: `PersonState` appends `AboardVehicleId` (0 = not aboard), `AboardLocal` (Vec3d, vehicle frame, metres), `AboardYaw` (rad, from the vehicle's +X)** = HROT's `Aboard` (`Frame.NetworkId`, `Local`, `LocalYaw`). Sent when HROT's `Aboard` changes (HROT already sends it only on a 5 cm / 2° move). A client draws him at the vehicle's pose × `AboardLocal` (HROT §7.7: one smoothing, no drift) | a new `Aboard` topic — `PersonState` already carries the seat (`SeatVehicleId`) and the crossing, one sample per man; world pose only — two smoothings, he drifts on a bobbing deck |
| D-7 | **a vehicle's breach: `BuildingDamage` sample keyed `frame/<vehicle EntityId>`**, `Panel` = the layout's panel index (the template's rank, DD-044's panel order); never a collapse, never windows (HROT keeps none for a frame). Disposed when the vehicle goes | under the world building 0 — the defect T-111 fixed (the gateway sent a frame's breach as damage on the map's building 0) |
| D-8 | **a man aboard a framed vehicle keeps his world pose on `EntityState`** as today | world pose dropped for aboard men — every client that does not know layouts would lose him |

## 4. Class diagram

```mermaid
classDiagram
    class BuildingPanels { <<existing DPS, DD-044>> Key, Label, Template, BaseZ, Panels, Openings, Walkables, Vertices, Triangles, Ladders }
    class BuildingPanel { <<existing>> +Merged bool - NEW }
    class BuildingWalkable { <<existing>> +Merged bool - NEW }
    class BuildingOpening { <<existing>> +DoorIndex int - NEW }
    class VehicleLook { <<existing DPS>> +Layout string - NEW }
    class PersonState { <<existing DPS>> +AboardVehicleId int +AboardLocal Vec3d +AboardYaw float - NEW }
    class BuildingDamage { <<existing DPS>> Building key frame/id - NEW key form }
    class FrameLayoutGather { <<NEW HrotHost>> templates seen, published once }
    class TerrainPartGather { <<existing>> Map(BuildingRecord) - reused, +Merged +DoorIndex }
    class LookGather { <<existing>> +Layout from FramedBuilding }
    class PersonDetailGather { <<existing>> +Aboard }
    class BuildingDamageGather { <<existing>> +frame slots keyed frame/id }
    class FrameLayouts { <<HROT, CE-3787>> RecordsOf(assets, template) }
    class Aboard { <<HROT component, CE-3611>> Frame, Local, LocalYaw }
    BuildingPanels *-- BuildingPanel
    BuildingPanels *-- BuildingWalkable
    BuildingPanel *-- BuildingOpening
    FrameLayoutGather ..> FrameLayouts
    FrameLayoutGather ..> TerrainPartGather : Map
    FrameLayoutGather ..> BuildingPanels
    LookGather ..> VehicleLook
    PersonDetailGather ..> Aboard
    PersonDetailGather ..> PersonState
    BuildingDamageGather ..> BuildingDamage
```

*What the picture shows: the record-to-wire mapping DD-044 built (`TerrainPartGather.Map`) is reused for layouts — no second mapper; the only new
class is the gather that decides WHICH templates to publish.*

## 5. Sequence diagrams

```mermaid
sequenceDiagram
    participant H as HROT world
    participant G as FrameLayoutGather
    participant L as LookGather
    participant D as DPS
    participant U as client
    H->>G: a vehicle with FramedBuilding lcm-well appears
    G->>G: template new in this terrain
    G->>H: FrameLayouts.RecordsOf(FrameAssets, lcm-well)
    G->>D: BuildingPanels coast/frame/lcm-well (all Merged)
    H->>L: the vehicle's look
    L->>D: VehicleLook Layout = coast/frame/lcm-well
    U->>U: attach the layout under the vehicle actor, draw only non-Merged pieces
    H->>G: a second LCM appears
    G->>G: template already published - nothing
```

```mermaid
sequenceDiagram
    participant H as HROT world
    participant P as PersonDetailGather
    participant B as BuildingDamageGather
    participant D as DPS
    participant U as client
    H->>P: man steps onto the C-130 cargo floor - Aboard set
    P->>D: PersonState AboardVehicleId 77, AboardLocal, AboardYaw
    U->>U: draw him at vehicle 77 pose x AboardLocal
    H->>B: a charge breaches the hold wall - BuildingDamage FrameId 77
    B->>D: BuildingDamage key frame/77, Panel = layout rank
    U->>U: cut the hole into the layout panel under vehicle 77
    H->>P: he walks off the ramp - Aboard removed
    P->>D: PersonState AboardVehicleId 0
    H->>B: vehicle 77 removed
    B->>D: dispose frame/77
```

## 6. Edge cases

| case | behaviour |
|---|---|
| a vehicle type with no layout | no `FramedBuilding` ⇒ no layout, `VehicleLook.Layout` empty |
| a template that fails to load | HROT throws or gives nothing; the gather logs a dps warning once per template and publishes nothing (the vehicle keeps an empty `Layout`) |
| a layout larger than DD-044's bounds | DD-044's chunks `<key>#k`, unchanged |
| a terrain switch | layouts of the old terrain are disposed with it (DD-044's terrain boundary), republished for the new terrain when framed vehicles are present |
| a man aboard a vehicle whose layout the client has not received | the client falls back to `EntityState`'s world pose (D-8) |
| a frame breach whose vehicle the gateway does not see | the sample is still keyed by the id; the client ignores it until the vehicle exists |
| a man seated (not standing) in a framed vehicle | seat as today (`SeatVehicleId`); HROT does not set `Aboard` for a seated man |
| the steady state | no allocation per tick: the template set and the slots are reused (R-2084) |

## 7. Test plan

Success conditions are invariants, checked after every operation in seeded tests where possible:

- **Layout = HROT, field by field:** the `BuildingPanels` for a template equals `FrameLayouts.RecordsOf` mapped by `TerrainPartGather.Map` (every panel, opening, walkable, `Merged`, `DoorIndex`); `lcm-well`: every piece merged; `c130-hold`: the hull walls and roof merged, the cargo floor, flight deck and stairs not (HROT's own §7.8a statement).
- **Once per template:** N vehicles of one template ⇒ exactly one sample; a second terrain ⇒ its own key; nothing re-sent while nothing changes.
- **Terrain buildings unchanged:** every existing DD-044 sample has `Merged` false and `DoorIndex` as HROT gives (−1 for a non-frame door is allowed only if HROT says so).
- **Aboard = HROT:** random boarding / moving / leaving sequences: `PersonState`'s three fields equal the man's `Aboard` (id, local, yaw) after every step; a man not aboard has id 0; a change below HROT's own send threshold is not a new sample.
- **Frame breaches:** a frame record ⇒ a sample keyed `frame/<id>` with exactly its breaches (panels as the layout's ranks), never under a world building; a world record in the same world unaffected; the vehicle removed ⇒ disposed once.
- **Vectors and docs:** the DPS client guide and the DdsPlayer schema snapshot updated; the C# DPS client builds a layout and places a rider in its test.
- **0 bytes steady state:** a steady gather of layouts, looks, persons and frame damage allocates nothing.
- **Mutation checks** (R-065): drop `Merged`, drop the template dedup, send the world pose in `AboardLocal`, key a frame breach as the world's.

## 8. Proposals — approved (R-180): *"yes, approved, build it"*

| # | proposal |
|---|---|
| **P-1** | a vehicle's layout is a `BuildingPanels` sample keyed `<terrain>/frame/<template>` in the vehicle's frame, published once per template in use (D-1, D-2) |
| **P-2** | `Merged` appended to `BuildingPanel` and `BuildingWalkable`; `DoorIndex` appended to `BuildingOpening` (D-3, D-4) |
| **P-3** | `VehicleLook.Layout` appended: the vehicle's layout key (D-5) |
| **P-4** | `PersonState` appends `AboardVehicleId`, `AboardLocal`, `AboardYaw` from HROT's `Aboard` (D-6, D-8) |
| **P-5** | a vehicle's breach is a `BuildingDamage` sample keyed `frame/<vehicle id>` (D-7); the T-111 fix (never under a world building) stays |

## 9. As-built notes

Built in T-110. Deviations and HROT findings:

| design said | as built, and why |
|---|---|
| D-4 / block diagram: a frame door's `DoorState` is sent by `DoorGather`, "unchanged" | `DoorGather` only sent the terrain's own doors, so it was extended: a key `frame/<id>/<index>` gets a slot; its state is sent when first seen (the client has no initial state for it) and on change. Not disposed when the vehicle goes (terrain doors are never disposed either) |
| D-4: in a layout `DoorKey` is empty | HROT's layout record carries a `DoorKey` (`frame:<t>/frame/<doorId>`); the gateway clears it |
| D-4 / test plan: `DoorIndex` -1 = none | HROT also gives a world door index for the doors of a TERRAIN building (its doc comment says -1); it is passed through as HROT gives it, the client guide says to use `DoorKey` there |
| D-6: sent when HROT's `Aboard` changes (HROT sends it on a 5 cm / 2 degree move) | on a node that moves the man itself `Aboard` changes by less, so the person gather applies HROT's own thresholds (`EntityAboardEgressTranslator.MoveM` / `TurnRad`, a compile-only reference to `Hrot.Network.NED`): below them the sent place stays |
| D-7: disposed when the vehicle goes | HROT keeps the damage entity; the gateway remembers the vehicles it saw with a layout and stops reporting the record of one that is gone. A record of a vehicle it never saw is sent (without `Centre` / `Normal`) |
| D-7: breach centre and normal | HROT's own `WallGroups.BreachCentre` / `OutwardNormal` on the template's local world, so in the VEHICLE's frame; `Blast` stays the world point HROT records |
| edge case: a template that fails to load | one `dps: warning:` line per template and terrain instance through the host's log |
| new class | `FrameLayoutGather` is a class of its own, not part of `TerrainPartGather`: it is driven by the vehicles (every tick), the terrain gather by the terrain instance only; it reuses `TerrainPartGather.Map` and `Hash` |

HROT data (measured): `lcm-well` is 3 panels and 1 floor, all merged; `c130-hold` has 8 merged hull panels and a merged roof; its cargo floor, stair and flight deck are not merged, as section 7 says.

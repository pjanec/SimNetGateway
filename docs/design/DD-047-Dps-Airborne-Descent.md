# DD-047: DPS airborne descent — fast rope, parachute and ejection

| | |
|---|---|
| **Status** | approved (R-181, 2026-12-22: "yes, both approved, build"); built (T-112) |
| **Tasks** | T-112 |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact, the client never re-derives), R-161 (the client runs HROT's model, checked against reference vectors), R-178 (DD-045: a man's movement state on `PersonState`, sent on change) |
| **Related** | HROT `docs/designs/airborne/DESIGN_Airborne_Insertion.md` (D-1 the replicated `Descent`, D-5 the phase is the animation key and the canopy's bank is the body's roll, §4 the canopies, slice 2 the ejecting pilot) · HROT `docs/DESIGN_Map_3D_Mode.md` §6w (CE-1119: how HROT's own 3-D map draws the rope, the canopies and a pose per phase; `DescentDraw`) · DD-045 (`PersonState` crossings) · DD-046 (`VehicleLook` appended the same way) |
| **Date** | 2026-12-22 |

## 1. Context and goals

HROT simulates men coming DOWN from aircraft (built `2026-10-16`): down a **fast rope** from a hovering helicopter, a **static-line** jump
(round canopy), **military free fall** then a steerable ram-air canopy, and a pilot's **ejection** (a rocket seat, then a round canopy; scenario
`ua-eject`). One replicated component on the man carries all of it — `Descent` (`Kind`, `Phase`, `Canopy`, `PhaseSince`, `Anchor`, `AnchorIndex`;
HROT `Descent.cs`, `dtDescent` 137) — and the helicopter says its ropes are out by its replicated `NavigationStatus.Phase == Roping`.

Today the gateway sends none of it: a client sees the aircraft, and a man moving through the air in an ordinary stance (his roll, which IS the
canopy's bank, already travels on the entity's orientation). 🔒 User: *"do we support in the gateway the paratroopers? ... emergency jettisoning,
or jumping from the helicopter as a normal paratroopers. Are we able to tell Unreal everything what it needs for rendering those?"* · *"yes, write
DD-047"*.

Goals: a client draws the pose of every descent phase, the canopy (kind, opening, lying flat after landing), the ejection seat, and the ropes
hanging from the helicopter. Non-goals: the canopy's and the rope's look (the client's, R-146); a cut rope lying on the ground after the helicopter
leaves (HROT's map draws it as presentation only; a client may keep its last rope); rappel and fixed-wing drops (HROT slice 3, not built).

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT world (the gateway is a node)"]
        DS[Descent on the man]
        PM[ParachuteModel.Of - OpenSeconds]
        NS[NavigationStatus Roping on the helicopter]
        DR[DescentRules - anchor place, rope length]
    end
    subgraph GW["gateway HrotHost"]
        PDG[PersonDetailGather]
        LG[LookGather]
    end
    subgraph DPS["DPS topics"]
        PS[PersonState + Descent fields]
        VL[VehicleLook + RopesOut, RopeLength, RopeAnchors]
    end
    subgraph DOC["docs/clients"]
        V[descent-vectors-v1.json]
    end
    DS --> PDG --> PS
    PM --> PDG
    NS --> LG --> VL
    DR --> LG
    DR --> V
```

*What the picture shows: no new topic and no new gather — the man's descent rides `PersonState` (as DD-045's crossing does), the helicopter's
ropes ride its `VehicleLook` (as DD-046's layout does); every number a client needs is computed by a HROT function, and the few lines of HROT's
drawing arithmetic a client must repeat are pinned by vectors.*

## 3. Key concepts and decisions

| # | decision | rejected (one line each) |
|---|---|---|
| D-1 | **the man's descent on `PersonState`**, appended: `DescentKind` (None, FastRope, StaticLine, FreeFall, Ejection — HROT's `DescentKind` by name and order), `DescentPhase` (HROT's `DescentPhase`, all 11), `Canopy` (NoCanopy, Round, RamAir), `DescentPhaseStart` (sim time, = HROT's `PhaseSince`), `DescentAnchorId` (the aircraft's entity id; 0 none), `DescentAnchorIndex` (its rope or door), `CanopyOpenSeconds` (HROT's `ParachuteModel.Of(world, man, canopy).OpenSeconds`). Sent when the descent starts, changes phase or ends (HROT removes it after landing ⇒ all fields back to None / 0) | a new topic — one sample per man already exists and DD-045 set the pattern; inferring from speed and height — cannot tell a rope from a canopy or the phase, and re-derives HROT (R-157) |
| D-2 | **the phase is the animation key** (HROT D-5); the pose per phase is HROT's `DescentDraw.PoseOf` table, stated in the client guide (tuck, rope slide, arch, under canopy, flare, roll, sitting out) | a pose field — HROT has none; the phase IS its pose key |
| D-3 | **the canopy's opening and collapse are HROT's formulas, run by the client** (they move every frame and are not sent): opening = HROT `DescentDraw.Opening` (Deploying: clamp((now − start) / max(0.2, `CanopyOpenSeconds`), 0.05, 1); none in Exit / FreeFalling / Falling or on a rope), collapse = `DescentDraw.Collapse` (Landing: clamp((now − start) / `CollapseSeconds`, 0, 1); Landed 1). Pinned by **`docs/clients/descent-vectors-v1.json`** + a conformance test (R-161), as `wave-vectors-v1.json` is | sending the opening every frame — a per-frame stream for a value the client can compute exactly; the client inventing its own timing — drifts from HROT's |
| D-4 | **the canopy's bank is the man's roll** on the entity's orientation, unchanged (HROT D-5); the canopy is drawn in his body frame | a bank field — HROT D-5 rejected it the same way |
| D-5 | **the ejection seat** is not an entity (HROT D-11, gone in ~1.5 s): a client draws it while `DescentKind = Ejection` and `DescentPhase = Exit` (HROT `DescentDraw.EjectionSeat`) | a seat entity — HROT has none |
| D-6 | **the helicopter's ropes on `VehicleLook`**, appended: `RopesOut` (HROT `NavigationStatus.Phase == Roping`, or a man on one of its ropes), `RopeLength` (HROT `DescentRules.RopeLength`, its default included), `RopeAnchors` (≤ 8 points in the vehicle's frame: HROT's resolved places, the TKB's `RopeAnchors` or HROT's `DefaultAnchor` per index). Sent when `RopesOut` changes | per man — a rope is out before the first man is on it and after the last left; the client resolving defaults from the TKB — HROT's default anchor is a rule (R-157) |
| D-7 | **a rope is drawn from the vehicle's pose × `RopeAnchors[i]` straight down to the surface**, at most `RopeLength` (the spare coiled on the ground), HROT's `DescentRules.Rope` rule (in the vectors); a man on rope i hangs on it (his position is HROT's, already on the rope by construction) | the rope's world top sent — moves every frame with the helicopter |

## 4. Class diagram

```mermaid
classDiagram
    class PersonState { <<existing DPS>> +DescentKind +DescentPhase +Canopy +DescentPhaseStart double +DescentAnchorId int +DescentAnchorIndex byte +CanopyOpenSeconds float - NEW }
    class VehicleLook { <<existing DPS>> +RopesOut bool +RopeLength float +RopeAnchors list of Vec3f - NEW }
    class DescentKind { <<NEW DPS enum>> None FastRope StaticLine FreeFall Ejection }
    class DescentPhase { <<NEW DPS enum>> Exit Grip Slide Brake FreeFalling Deploying Canopy Flare Landing Landed Falling }
    class CanopyKind { <<NEW DPS enum>> NoCanopy Round RamAir }
    class PersonDetailGather { <<existing>> +Descent }
    class LookGather { <<existing>> +ropes }
    class Descent { <<HROT component, replicated>> Kind Phase Canopy PhaseSince Anchor AnchorIndex }
    class ParachuteModel { <<HROT>> Of(world, man, canopy).OpenSeconds }
    class DescentRules { <<HROT>> RopeLength, DefaultAnchor, Rope }
    class NavigationStatus { <<HROT, replicated>> Phase Roping }
    class DescentConformanceTests { <<NEW test>> writes / checks descent-vectors-v1.json }
    PersonState --> DescentKind
    PersonState --> DescentPhase
    PersonState --> CanopyKind
    PersonDetailGather ..> Descent
    PersonDetailGather ..> ParachuteModel
    PersonDetailGather ..> PersonState
    LookGather ..> NavigationStatus
    LookGather ..> DescentRules
    LookGather ..> VehicleLook
    DescentConformanceTests ..> DescentRules
```

*What the picture shows: three enums mirror HROT's by name and order (the DD-045 `TraversalKind` precedent); both gathers already exist; the only
new class is the conformance test that pins the drawing arithmetic a client repeats.*

## 5. Sequence diagrams

```mermaid
sequenceDiagram
    participant H as HROT world
    participant L as LookGather
    participant P as PersonDetailGather
    participant D as DPS
    participant U as client
    H->>L: UH-60 reaches the rope hold - NavigationStatus Roping
    L->>D: VehicleLook RopesOut, RopeLength 18.3, RopeAnchors two doors
    U->>U: draw a rope from each anchor down to the surface
    H->>P: man 41 Descent FastRope, Grip, anchor UH-60 rope 0
    P->>D: PersonState Descent FastRope Grip, anchor id, index 0, start
    U->>U: rope-slide pose on rope 0
    H->>P: phase Slide, then Brake, then Landed
    P->>D: PersonState phase and start on each change
    H->>P: Descent removed after landing
    P->>D: PersonState DescentKind None
    H->>L: hold over - Roping ends, nobody on a rope
    L->>D: VehicleLook RopesOut false
```

```mermaid
sequenceDiagram
    participant H as HROT world
    participant P as PersonDetailGather
    participant D as DPS
    participant U as client
    H->>P: pilot spawned - Descent Ejection, Exit
    P->>D: PersonState Ejection Exit, Canopy Round, CanopyOpenSeconds
    U->>U: draw the seat and its flame, the tuck pose
    H->>P: phase Deploying
    P->>D: PersonState Deploying, start
    U->>U: opening = HROT formula from start and CanopyOpenSeconds each frame
    H->>P: Canopy, Flare, Landing, Landed
    P->>D: PersonState on each phase change
    U->>U: collapse the canopy flat over the landing
```

## 6. Edge cases

| case | behaviour |
|---|---|
| a man who loses his rope (the helicopter killed) | `DescentPhase = Falling`: the arch pose, no canopy; HROT applies the fall's damage on impact |
| the anchor aircraft the client does not know or that was removed | `DescentAnchorId` names it; the client draws the man without a rope |
| a rope index beyond the anchors sent | the client uses index modulo the count (HROT's own rule, `TryAnchor`) |
| a carrier with no rope anchors in its type | HROT's default anchors are sent (D-6), never empty while `RopesOut` |
| a jumper whose descent ends (landed for its landing time) | all descent fields back to None / 0 in one sample |
| the seat and canopy of a man killed mid-descent | the descent continues as HROT simulates it; death is on the entity as today |
| the steady state | no allocation per tick (the anchor list is reused; sent only on change) |

## 7. Test plan

- **PersonState = HROT:** seeded random descents (every kind, every phase, anchors, canopies): after every step the seven fields equal the man's `Descent` (+ the anchor's network id, + `ParachuteModel.Of`'s `OpenSeconds`); no `Descent` ⇒ None / 0; a sample only on a change of a field (not as time passes).
- **VehicleLook ropes = HROT:** a carrier with TKB anchors and one without (defaults): `RopeAnchors` equal HROT's resolved places, `RopeLength` = `DescentRules.RopeLength`; `RopesOut` follows `NavigationStatus.Phase == Roping`, and stays true while a man is on a rope after the hold.
- **Vectors (R-161):** `descent-vectors-v1.json` (opening, collapse, rope bottom over a grid of kinds, phases, times, open seconds, heights and lengths) equals HROT's `DescentDraw.Opening` / `Collapse` / `Rope` today (`DESCENT_VECTORS_WRITE=1` regenerates, as the wave vectors); the C# DPS client reproduces every row.
- **Enums mirror HROT:** a test that each DPS enum value's name and number equal HROT's (as `TraversalKind`'s does).
- **Contract and docs:** the client guide gets an "airborne descent" section (poses per phase, the canopies, the seat, the ropes, the formulas); the IDL / schema snapshot is regenerated.
- **0 bytes steady state** with descending men and roping helicopters.
- **Mutation checks** (R-065): send the phase but not its start; drop the default anchors; compute `RopesOut` from roping only (the last man after the hold loses his rope); swap two phase numbers.

## 8. Proposals — approved (R-181): *"yes, both approved, build"*

| # | proposal |
|---|---|
| **P-1** | `PersonState` appends the man's descent: kind, phase, canopy, phase start, anchor id and index, the canopy's open seconds (D-1); three DPS enums mirror HROT's |
| **P-2** | the canopy's opening and collapse and the rope's foot are HROT's formulas run by the client, pinned by `descent-vectors-v1.json` (D-3, D-7) |
| **P-3** | `VehicleLook` appends `RopesOut`, `RopeLength` and the resolved `RopeAnchors` (D-6) |
| **P-4** | the ejection seat is drawn from kind Ejection + phase Exit, no entity (D-5) |

## 9. As-built notes

Built in T-112. Deviations, choices and HROT findings:

| design said | as built, and why |
|---|---|
| D-6: the defaults "per index" for a carrier without anchors | **two** places (`DescentRules.DefaultAnchor(0)` and `(1)`): HROT's own map draw and the fast-rope drill both use 2 (`EntityBodyLayer3D` `RopeAnchors.Count : 2`, `AirborneDrillBehaviors` ) |
| D-6: `RopesOut` while a man is on a rope | "on a rope" = a `FastRope` descent not `Landed` and not `Falling`, anchored to the vehicle (HROT's draw rule, `_ropeUsers`; `AirHolds` also counts a falling man, who has lost his rope). And, as HROT's `TryAnchor`, a dead carrier has no rope |
| D-6 | `RopeLength` is 0 and `RopeAnchors` empty while `RopesOut` is false; any change of length or places resends, not only `RopesOut` |
| D-1: `CanopyOpenSeconds` | 0 with no canopy or on a fast rope; `ParachuteModel.Of` allocates, so the seconds are kept per (TKB template, canopy) |
| D-1: the anchor id | 0 when the anchor entity is gone on this node (not the last id) |
| D-5: the seat while Ejection + Exit | HROT's `DescentDraw.EjectionSeat` also draws the empty seat falling for 1.2 s into Deploying: stated in the guide as optional |
| D-3 | the client's formulas are `DpsDescent` in the DPS client; `descent-vectors-v1.json` also records `CollapseSeconds` |
| (found while building) | the vehicle look's dispose sample left `Layout` (DD-046) unset; it now sends an empty string and empty `RopeAnchors` |

# DD-039: Marksmanship on DPS — target faces, pop-up state, holes as state, and Unreal seats as instructor-led trainee stations

| | |
|---|---|
| **Status** | built (T-091, in review; as-built in §9); approved R-165; P-7 revised by the user: the brain node is required (§6a); HROT prerequisites with backend (CE-3519, CE-11088), and a third one found in the build: the editor must hand its `TrainingSeats` to a node extension (§9, item 6) |
| **Tasks** | T-091; T-099 (section 10, vehicle and aircraft marks); T-100 (section 11, holes on the surface) |
| **Rulings honoured** | R-133 (append-only), R-128 (BCL-only `Hrot*` messages), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact), R-164 (holes are state), R-165 (approved; the brain node and the editor both) |
| **Related** | HROT `docs/designs/training/DESIGN_Marksmanship_Training.md` — §15 the scoring face (B-2, types 2023–2027), §16 the per-shot record `AimedShot` (B-3), §17 pop-up targets `TargetMechanism` (B-4), §5b / §5d HROT's own drawing of faces and holes · HROT `DESIGN_Training_Stations_And_Equipment.md` §10–§11 (check-in, the trainee's deploy request), §19 (TST-7 / TST-8) · HROT `DESIGN_Trainee_Training_And_Assessment.md` §19a.6 (the non-UI station core) · HROT `docs/designs/hit-location/DESIGN_Body_Parts_And_Hit_Location.md` HL-8 (`HitMarks`) · DD-017 / DD-023 (seats, the deploy flow) · DD-018 3.2 (`TkbType`) · DD-037 (devices: the rifle device's sight) |
| **Date** | 2026-12-03 |

## 1. Context and goals

HROT's coordinator merge of `2026-12-03` brought marksmanship training: five paper targets with scoring zones, pop-up targets, a per-shot record
with the hole on the face, courses as episodes on lanes, and trainee check-in with replica devices.

🔒 **User, `2026-12-03`:** *"By the multiplayer I meant some non-self-training but instructor-driven training, where again the Unreal is serving as an IG and
every player has its own Unreal channel. So it's the same like normal fun gameplay multiplayer, nothing more basically."* · *"Holes are not optional. Holes as
state. If the HROT remembers them as state, we need to publish them as state to the Unreal."* (R-164)

**Goal:** an instructor runs a marksmanship scenario in HROT; every trainee has his own Unreal on his own DPS seat (image generator + controls), checks in as
a trainee and is evaluated by name; Unreal draws the targets, their pop-up state and every hole exactly as HROT holds them.

**Out of scope:** the trainee station SCREENS (log-in, briefing, debrief, progress) — in instructor-led training the instructor's side owns them; self-training
stays HROT's own demonstrator (HROT R-1059 / R-4310); "Watch replay"; the physical replica's tracker stream (HROT D-189, later); movers (HROT M-7, not built —
they need nothing new: a mover is an entity that moves).

**Measured `2026-12-03` (HROT `unreal-ig` `d98881327`, gateway `27993f2`+):**

| the design rests on | code — how it IS | design — how it was MEANT to be |
|---|---|---|
| a target is an ordinary entity (type 2015 archery, 2023 round 10-ring, 2024 full silhouette, 2025 half silhouette, 2026 head, 2027 no-shoot) and reaches Unreal as one | ✅ `UrbanCombatTkbCatalog`; DPS `Entity` / `EntityState` / `TkbType` | ✅ marksmanship §15 B2-5 |
| its face (size, zones, no-shoot) is the TKB descriptor `ScoringFaceDto`, which the gateway's type records leave out | ✅ `TkbGather.cs:17-24` (the descriptor whitelist) | ✅ §15 B2-1 … B2-4 |
| a pop-up's up / down is the component `TargetMechanism` (recorded, saved); a down target is HIDDEN from hits; its pose does not change | ✅ HROT `TargetMechanism` (component 12), `PhysicalPresence.IsLoweredPopUp` | ✅ §17 B4-1 … B4-3 ("the raise animation is ui's") |
| a target's holes are HROT's per-shot records: one `AimedShot` entity per shot, with `Target`, `Outcome` (Hit / Miss), `FaceX` / `FaceY` (mm on the face plane), `Zone`, `Score`, `Man`, `FiredAt` — recorded, kept after the course | ✅ `Fdp.Toolkits/Combat/AimedShot.cs:46-88` | ✅ §16, §24 ("the records outlive the course") |
| HROT does NOT write `HitMarks` for a paper target: the writer needs a body part (`HitResolutionSystem.cs:198`, `HitMarksWriter.Mark` skips `PersonPart.None`); HROT draws a target's holes from the `AimedShot` records (`AimedShotGizmo`) | ✅ | ✅ §5d U-3 |
| `HitMarks` (a ring of 24 marks: part, a point inside the part, face, kind, sequence) is HROT's state for marks on a BODY; replicated to every node (`dtHitMarks`); HROT's view draws them as stains (`EntityBodyLayer3D.MarkStains`) | ✅ `BodyPartComponents.cs:59-127`, `EntityBodyLayer3D.cs:2087-2100` | ✅ HL-8 (CE-3210) |
| every strike already reaches Unreal as a `Detonation` event (target id, point, travel) — an EVENT: a late joiner, a restart or a replay seek loses it | ✅ `EcsHrotAdapter.cs:449-462` | — (R-164 rules it insufficient) |
| a trainee is a deploy request carrying `Trainee`, `CheckIn` and `Devices`; the deploy server validates the check-in against the station's desk, spawns, outfits and records him; HROT's `TrainingFlow` (instructor-led mode: it listens for a check-in at its desk) drives that request over a station's seat | ✅ `DeployProcessorSystem.cs:65-67, 245, 564`; `DeployFlowSystem.RequestTraining` (`:197-207`); `TrainingFlow` (`TrainingFlowMode.InstructorLed`, `:212, :251, :409`) | ✅ stations §10–§11, §19 TST-7 / TST-8 |
| HROT's training stations are numbered seats on the node: station `n` = `StationId.Of(node, n − 1)`; several run at once (`TrainingSeats.SeatOf(n)` / `FlowOf(n)`), without UI (`TrainingStationCore`) | ✅ `TrainingSeats.cs:9-13, 36-73`; `TrainingStationCore.cs:56-75` | ✅ trainee §19a.6 |
| the gateway's seat `k` is station `node | (k << 16)` = `StationId.Of(node, k)` = HROT training station `k + 1` | ✅ `HrotPlayerStation.StationOf` (`:89`) vs `StationId.Of` (`Fdp.Core/World/StationId.cs:34-38`) | ✅ DD-023 D-11 |
| the proven solution for "a shared world, a channel per trainee, an instructor in charge": a distributed simulation where each trainee's IG is a client of the one exercise and the instructor station owns the exercise and the records | adopted: it is exactly the DPS seat model; HROT already owns the records and the evaluation | — |

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT node (editor / brain) - the gateway is a node extension here"]
        TM[TargetMechanism - pop-up state]
        AS[AimedShot records - one per shot]
        HM[HitMarks - marks on bodies]
        TKB[TKB: ScoringFaceDto per target type]
        TS[TrainingSeats + TrainingFlow per station]
        DS[deploy server: check-in, spawn, record]
    end
    subgraph GW["gateway"]
        TG[TkbGather + ScoringFaceDto]
        TSG[TargetStateGather]
        THG[TargetHolesGather]
        HMG[HitMarksGather]
        TPF[TraineePlayerFlow - seat k = station k+1]
    end
    subgraph U["Unreal, one per trainee"]
        R[draws faces, raises and lowers targets, holes and marks as decals]
        S[seat: join, controls, status]
    end
    TKB --> TG --> R
    TM --> TSG --> R
    AS --> THG --> R
    HM --> HMG --> R
    S --> TPF --> TS --> DS
    TS --> TPF --> S
```

*What the picture shows that prose hid:* every new gateway box READS one HROT owner and adds no rule of its own — the face from the TKB, the pop-up from
`TargetMechanism`, the target holes from `AimedShot`, the body marks from `HitMarks`; and a trainee seat does not deploy by itself: it hands its seat to
HROT's own `TrainingFlow`, so the check-in, the spawn and the evaluation run exactly as for HROT's own stations.

## 3. Key concepts and decisions

**3.1 The target's face** (P-1). `TkbGather.Descriptors` gains `ScoringFaceDto` (with its `ScoringZone` list): `FaceCentreZ`, `Width`, `Height`, `Depth`,
`NoShoot`, the zones (inner first: `Name`, `Shape` Circle / Ellipse / Rect / Polygon, centre, size, points, `Score`, `Required`) and, when a type names one, its
face texture. Unreal draws the paper from the zones (the client's look, R-146) or its own art per type; the face plane is HROT's (front = local +X at
`BodyGeometry.Length / 2`, the face `Depth` behind it, x = the shooter's right, y = up — §15 B2-1), so a hole's face coordinates land where HROT scored them.
Rejected: art per type id only — every new target type would need a client release, and the no-shoot flag and zone shapes would be guessed.

**3.2 The pop-up state** (P-2). A new state topic **`TargetState`** (keyed by the entity, transient-local) for every entity with `TargetMechanism`: `Kind`
(Static / PopUp, mirrored), `Up`, `UpSince` (sim s), `Exposure` (the exposure count), `DownReason` (None / Hit / Timeout), `FallsWhenHit`. Sent on change only
(a rise, a fall, a new exposure) plus once on join; disposed when the entity leaves. The client animates the rise and the fall from `UpSince` / the change
(HROT: "the raise animation is ui's", §17 B4-2) and draws a DOWN target lowered — HROT treats it as hidden, so rounds pass where it stood. Rejected:
a field on `EntityState` — the hot continuous topic would carry a rare state for every entity.

**3.3 Holes in targets — as STATE, from HROT's per-shot records** (P-3, R-164). A new state topic **`TargetHoles`** (keyed by the target) carries the holes in
that target: per hole `Seq` (its order on this target by `FiredAt`), `FaceX`, `FaceY` (mm, HROT's face frame), `ShooterId` (the man), `FiredAt`, `Zone` (the
zone's name), `Score`. Built from the `AimedShot` records whose `Target` is it and whose `Outcome` is Hit, oldest dropped past **64** (a qualification string
is ≤ 40; a grouping string 15). Sent on change (a new hit record, a record removed) and once on join; a seek or a late joiner gets HROT's current set, so the
holes are right after any restore. The client punches a hole decal at (`FaceX`, `FaceY`) on the face plane, attached to the target so it rises and falls with
it. ⭐ This is the SAME data HROT's own view draws (`AimedShotGizmo`, the hole and its number), so Unreal and HROT cannot disagree.
Rejected: decals from `Detonation` events — not state (R-164). Rejected: `HitMarks` for targets — HROT writes none for a prop.

**3.4 Marks on bodies — `HitMarks` as state** (P-4, R-164 applied as the user stated it: *"If the HROT remembers them as state, we need to publish them as
state"*). A new state topic **`HitMarks`** (keyed by the entity) mirrors HROT's ring: `NextSeq` and up to 24 marks, each `Seq`, `Part` (HROT's `PersonPart`
index, a mirrored enum), `X` / `Y` / `Z` (the point inside the part's box, −0.5 … 0.5), `Face`, `Kind` (Bullet / Fragment / Burn / Penetration / Arrow / Bolt,
mirrored). Sent when `NextSeq` changes and once on join. The client places blood, a hole or a stuck arrow on its own body part by the normalised point (R-146).
HROT draws marks on persons only (`MarkStains`: `part < PersonPart.Count`); the topic sends what HROT holds and the guide says so.

**3.5 An Unreal seat as an instructor-led TRAINEE station** (P-5). A seat configured with a **desk** (a `stations.json` id in the gateway's seat
configuration) runs a **`TraineePlayerFlow`**: it binds HROT training station `k + 1` (the seat's own station id, §1) to the desk
(`TrainingSeats.Bind(k + 1, desk)`) and uses HROT's own `TrainingFlow` over that station's seat (`FlowOf(k + 1)`, `SeatOf(k + 1)`) instead of the seat's
deploy flow. HROT's flow listens for a check-in at the desk (the armoury kiosk or the instructor's web app), and when the instructor's scenario is live it
sends the trainee's deploy request with his check-in and devices; the deploy server validates, spawns, outfits and records him. The gateway maps the flow's
snapshot onto the seat's `PlayerSlot` and follows the man the station holds (as `DeployFlowPlayerFlow` follows HROT's deploy flow, DD-023). `PlayerSlot`
appends `Training` (a mirrored `TrainingFlowState`: Idle / WaitingForCheckIn / Choosing / OnSite / Playing / Ended …) and `Trainee` (the trainee's display
name), so Unreal can show *"check in at the armoury"*, *"waiting for the instructor"*, *"you are Pvt. Novak"*. A seat with no desk stays a game player.
Rejected: the gateway calling `DeployFlowSystem.RequestTraining` itself — a second copy of HROT's training flow (R-157, one implementation). Rejected: a
check-in screen in Unreal — instructor-led check-in is the kiosk's or the instructor's (stations §10.1).

**3.6 What stays HROT's alone.** The aim TRACE and the shot numbers are HROT's gizmo layer `TrainingAim`, which HROT hides from a trainee while his run is
live (`AimGate`); the gateway serves gizmo layers by name, so the guide states the same rule for the client: never enable `TrainingAim` on a trainee's
own seat during a live run. The physical holes (3.3) are not gated — a hole in paper is there to see, as on a real range.

## 4. Class diagram

```mermaid
classDiagram
    class TkbGather { <<existing>> Descriptors + ScoringFaceDto }
    class TargetStateGather { <<new, HrotHost>> query TargetMechanism - change detection - 0 B steady }
    class TargetHolesGather { <<new, HrotHost>> AimedShot hits by Target - change by count and newest FiredAt - 0 B steady }
    class HitMarksGather { <<new, HrotHost>> HitMarks by NextSeq - 0 B steady }
    class TraineePlayerFlow { <<new, HrotHost>> IPlayerFlow over TrainingSeats station k+1 }
    class HrotPlayerStation { <<existing>> picks PossessionFlow / DeployFlowPlayerFlow / TraineePlayerFlow }
    class TrainingSeats { <<HROT existing>> Bind - SeatOf - FlowOf }
    class TrainingFlow { <<HROT existing>> InstructorLed - check-in - RequestTraining }
    class TargetStateTopic { <<DPS new>> }
    class TargetHolesTopic { <<DPS new>> }
    class HitMarksTopic { <<DPS new>> }
    class PlayerSlotTopic { <<DPS existing>> + Training + Trainee }
    HrotPlayerStation --> TraineePlayerFlow : a seat with a desk
    TraineePlayerFlow ..> TrainingSeats
    TraineePlayerFlow ..> TrainingFlow
    TargetStateGather ..> TargetStateTopic
    TargetHolesGather ..> TargetHolesTopic
    HitMarksGather ..> HitMarksTopic
    TraineePlayerFlow ..> PlayerSlotTopic
```

*What the picture shows that prose hid:* the trainee seat is a third implementation of the seat's existing `IPlayerFlow` seam, not a new kind of seat;
the three gathers are siblings of the existing change-only gathers (`PerEntitySent`), each reading one HROT component.

## 5. Sequence diagrams

### 5.1 A pop-up target is shot

```mermaid
sequenceDiagram
    participant H as HROT
    participant G as gateway
    participant U as Unreal (trainee)
    H->>H: TargetMechanism - Exposure 3 rises at 42.0 s
    G->>U: TargetState (Up, UpSince 42.0, Exposure 3)
    U->>U: animates the rise
    U->>G: ControlFrame (fire)
    G->>H: the trainee's press (EntityOrders.Control)
    H->>H: the round strikes - AimedShot Hit (FaceX 31, FaceY -12, zone centre, score 5) - the target falls (Hit)
    G->>U: TargetHoles (the new hole, Seq 7)
    G->>U: TargetState (down, DownReason Hit)
    U->>U: punches the hole on the face - lowers the target with it
```

### 5.2 A trainee joins an instructor-led exercise

```mermaid
sequenceDiagram
    participant U as Unreal (seat 2, desk lane-3)
    participant G as gateway TraineePlayerFlow
    participant F as HROT TrainingFlow (station 3)
    participant K as armoury kiosk
    participant D as HROT deploy server
    U->>G: JoinRequest
    G->>F: TrainingSeats.Bind(3, lane-3) - FlowOf(3)
    G->>U: PlayerSlot (Training WaitingForCheckIn)
    K->>F: check-in at lane-3 (trainee Novak, rifle replica R-12)
    F->>F: InstructorLed - waits for the instructor's live scenario
    F->>D: deploy request (Trainee, CheckIn, Devices)
    D->>D: validates the check-in, spawns and outfits him
    F->>F: possesses the man - Playing
    G->>U: PlayerSlot (Playing, Trainee Pvt. Novak, the unit)
```

## 6. Edge cases and error handling

| case | behaviour |
|---|---|
| a late joiner, an Unreal restart, a replay seek | every new topic is state (transient-local): the client gets the current pop-up state, holes and marks at once |
| a target with more than 64 hits | the oldest holes drop (the record stays in HROT); the guide says so |
| a hit off the face (the stand) | an `AimedShot` with `Outcome` Hit but no face point is not a hole; only on-face hits are sent |
| a target removed or the world reloaded | its topics are disposed; a new world epoch starts clean |
| the brain and the muscle in separate processes | §6a: `HitMarks` reach the brain today; `AimedShot` and `TargetMechanism` after HROT CE-3519 / CE-11088 |
| a seat's desk is unknown, or the check-in is refused | `PlayerSlot` stays WaitingForCheckIn with HROT's refusal text in the existing message field |
| the trainee leaves (Leave) | HROT's flow sends the trainee's Leave: the server despawns what it made for him (TST-6) |
| pause | nothing changes on the wire while sim time stands |

### 6a. The brain node is required *(🔒 user, `2026-12-03`, R-165)*

> *"It needs to work on the brain node And in the editor, in both cases … only the muscle would be on different node if we use CGF and SimHost cluster."*

The gateway runs on the brain (the editor all-in-one, or CGF with SimHost as the muscle). Measured `2026-12-03`:

| piece | made on | reaches the brain? | ⭐ |
|---|---|---|---|
| `HitMarks` | the muscle (the hit) | ✅ replicated to every node (`dtHitMarks`) | nothing to do |
| trainee stations (`TrainingSeats`, `TrainingFlow`, the deploy server) | the brain (R-4310: the elected deploy-server brain) | ✅ | nothing to do |
| `AimedShot` (target holes) | the muscle: `AimedShotSystem` in `CombatModule` (`CombatModule.cs:48`) | ⛔ no translator | ⏳ HROT **CE-3519** (backend): the closed record sent once to the brain, a local copy there |
| `TargetMechanism` (pop-up state) | authored on the brain; changed by `TargetMechanismSystem` on the muscle | ⛔ no translator — the brain's copy stays up (HROT's own brain AI then sees a lowered target too) | ⏳ HROT **CE-11088** (backend): the mechanism's state replicated to the brain |

⇒ the gateway half is built and proven on the editor (all-in-one) now; the cluster acceptance (CGF + SimHost, the same scenarios) closes when CE-3519 and
CE-11088 land. The gateway reads the brain's own copies, so nothing in the gateway changes for the cluster.

## 7. Test plan

- **Contract:** `TargetState`, `TargetHoles`, `HitMarks` added; `PlayerSlot` appended; `TkbType` JSON carries `ScoringFaceDto`; the IDL refresh only gains lines.
- **Gathers (invariants, seeded where possible):** a `TargetState` sample exactly when `TargetMechanism` changes, never in a steady run; `TargetHoles` equals
  the set of on-face Hit `AimedShot` records of that target (brute-force scan) after every step, capped at 64 newest; `HitMarks` equals HROT's ring after
  every step; all three 0 B steady; disposal on removal and epoch.
- **Trainee seat:** a seat with a desk drives HROT's `TrainingFlow` of station k + 1 (same station id), a check-in at the desk leads to a deploy request with
  `Trainee` / `CheckIn` / `Devices` and a Playing slot naming the trainee; a seat without a desk is unchanged (the existing player tests stay green).
- **Faces:** the type record of each of 2015, 2023–2027 carries its zones; a client-side reference check places HROT's (`FaceX`, `FaceY`) of `mk-face-zones`
  on the face plane within 1 mm of the strike.
- **Acceptance with Unreal:** HROT's `mk-popup` and `mk-grouping-25` scenarios — targets rise and fall in Unreal on HROT's schedule, every hole HROT draws is
  in Unreal at the same face point, and the holes survive an Unreal restart.

## 8. Proposals awaiting approval

| | proposal | lean |
|---|---|---|
| P-1 | the type records carry `ScoringFaceDto`; Unreal draws faces from the zones or its own art | ⭐ yes |
| P-2 | `TargetState` state topic, on change | ⭐ yes |
| P-3 | `TargetHoles` state topic from HROT's `AimedShot` records, ≤ 64 per target | ⭐ yes (R-164) |
| P-4 | `HitMarks` state topic for every struck body | ⭐ yes (R-164) |
| P-5 | a seat with a desk is a trainee station: HROT's `TrainingFlow` over station k + 1; `PlayerSlot` + `Training`, `Trainee` | ⭐ yes |
| P-6 | the aim trace stays HROT's gated gizmo layer; physical holes are always visible | ⭐ yes |
| P-7 | ~~measured first, served on the all-in-one host until HROT solves it~~ ⇒ **REVISED (R-165): the brain node is required** — HROT CE-3519 and CE-11088 bring both to the brain (§6a) | ✅ the user's |

## 9. As-built notes

Built as T-091 against HROT `unreal-ig` `644bff496` (the pin moved from `d98881327`; that commit is a handoff note only, the code is the pin the last build used plus the earlier ones named below). Section 2 to 5 stand; this section says what the build did and where it deviates (each deviation argued).

```mermaid
flowchart LR
    subgraph HROT["HROT node"]
        TMc["TargetMechanism"]
        ASc["AimedShot records + ScoringTarget"]
        HMc["HitMarks"]
        TSe["TrainingSeats / TrainingFlow / LocalSeat"]
        DPS["DeployProcessorSystem + TrainingGate"]
    end
    subgraph GW["HrotHost"]
        TSG["TargetStateGather"]
        THG["TargetHolesGather"]
        HMG["HitMarksGather"]
        TPF["TraineePlayerFlow (IPlayerFlow)"]
        HPS["HrotPlayerStation"]
    end
    subgraph PL["Plugin.DdsPlayer"]
        MO["DpsMarksmanshipOutbound"]
        PS["DpsPlayerSlot (+ Training, Trainee)"]
    end
    TMc --> TSG --> MO
    ASc --> THG --> MO
    HMc --> HMG --> MO
    TSe -. "world singleton (not yet registered by the editor)" .-> TPF
    TSe --> DPS
    TPF --> HPS --> PS
```

*What the picture shows that prose hid:* the dotted edge. Every gather reads one HROT owner it already could; the trainee flow is the only box whose HROT owner (`TrainingSeats`) the node extension cannot reach today (item 6), so a trainee seat is built and proven against HROT's real flow but reports "this node has no training seats" on the editor until HROT hands them over.

| # | what was built | deviation / decision and why |
|---|---|---|
| 1 | **P-1** `TkbPresentation.Descriptors` gains `ScoringFaceDto` **and `ArcheryTargetDto`** | ⚠ the design named only `ScoringFaceDto`; measured: type 2015 (the archery target) carries `ArcheryTargetDto`, not a face, so its rings (which `TargetScoring.FromArchery` turns into ten circles) would be missing. Types 2023 to 2027 carry `ScoringFaceDto` with its zones in the `TkbType` JSON (test). The guide gives the `FromArchery` rule |
| 2 | **P-2** `TargetStateGather` (per published entity, in the adapter's entity loop) → `HrotTargetState` / `...Ended` → `TargetState` | the six fields are the only inputs (`Armed`, `Origin`, the schedule are not): a steady run sends nothing, 0 B. `Kind` / `DownReason` map HROT's byte constants by value (they are constants, not an enum), a kind HROT does not know is Static |
| 3 | **P-3** `TargetHolesGather` (queries `AimedShot`; runs after the entity loop) → `HrotTargetHoles` → `TargetHoles` | a hole = `Outcome` Hit, `Zone` ≥ -1 (-2 = off the face, measured in `AimedShotSystem.OnStrike`), the target alive with `ScoringTarget` and a network id; a record at a figure (no `ScoringTarget`) is not a hole. ⚠ **`Seq` is 1-based over EVERY on-face hit of the target** (so a hole keeps its number while the oldest drop out of the 64; the design said "order on the target by `FiredAt`"). Ties in `FiredAt` break by record index. The zone name is read by HROT's own `TargetScoring.FaceOf` (empty for zone -1). `ShooterId` is the man's network id **remembered per record at first sight** (a course stop removes the man, the record stays). The change test is a signature (count, newest `FiredAt`, an order-free sum of per-record hashes) so a record edited in place also resends. A target whose holes all go away is **disposed** (the design said "on removal / epoch"; an emptied target is the same case) |
| 4 | **P-4** `HitMarksGather` → `HrotHitMarks` → `HitMarks` | sent when `NextSeq` changes (the only input) and on first sight; points un-quantised by HROT's own `HitMarks.TryGet`; `Part` reuses the contract's `BodyPart` by HROT's `PersonPart` (the mapping `HudGather` already had, made `internal`) |
| 5 | **P-5** `TraineePlayerFlow` (third `IPlayerFlow`), config `dps.traineeDesks` (seat number → desk id), `PlayerSlot` + `Training`, `Trainee` | the seat's HROT station is `seat + 1` (`StationId.Of(node, seat)`; station 1 is the editor's own, so gateway seat 1 is HROT station 2). ⚠ **bound at the seat's first frame of a world, not at `JoinRequest`** (the sequence diagram of 5.2 shows Join): HROT's flow must already listen when the kiosk checks the trainee in, which may be before the trainee's Unreal connects; `Join` is accepted as "I am here" and deploys nobody. `Leave` gives the run up (`TrainingFlow.GiveUp`, HROT then judges the attempt and the server despawns his men); at any other state it does nothing. The slot's state follows the seat's deploy flow under HROT's flow (Requesting, TakingControl, Playing, Dead, else Waiting); `Training` is HROT's own state with `None` in front for a seat with no flow (a mirrored enum, by name); ⚠ `Trainee` is the trainee's **key** (HROT's flow exposes the key only; the contract comment says "key until the producer has a name"). HROT's own refusal text is the slot's reason. A seat without a desk is the existing flow, untouched (test). The seats are ticked by HROT's host, never by the gateway (a second tick would run the flow twice) |
| 6 | ⛔ **HROT prerequisite found: the editor's `TrainingSeats` cannot be reached from a node extension** | measured (HROT `644bff496`): `HrotNodeContext` has no training member, `NodeExtensionContext` neither; the editor builds its `TrainingStationCore` inside `EditorSubsystem` (internal property `TrainingCore`, public `TrainingSeats` on the subsystem, not on the context) and only `CgfSubsystem` offers it (`IProvidesTrainingStation`, found by the cluster runner). No precedent for the gateway to copy. The gateway side is built behind `HrotServices.TrainingSeats` and `GatewayCapability` looks for a world managed singleton of `TrainingSeats`, which HROT does not register yet: **one line in `EditorSubsystem` (after `BuildTrainingCore`: `world.SetSingletonManaged(TrainingCore.Seats)`), or a `TrainingSeats` provider on `HrotNodeContext`**, and a trainee seat works on the editor; on a CGF node `IProvidesTrainingStation` would be the route. Until then a configured trainee seat stays Waiting with the reason "this node has no training seats". The flow itself is proven against HROT's REAL `TrainingComposition`, `TrainingSeats`, `TrainingFlow`, `DeployProcessorSystem` + `TrainingGate` and `PossessionSystem` over a NAS seeded from HROT's `training/` (see 7). No second training flow was written |
| 7 | tests | `MarksmanshipGatherTests` (seeded walks, brute-force holes, HROT's ring, 0 B, epoch, adapter wiring, the type records), `TraineeStationTests` (real HROT training composition: station `seat + 1` bound to the desk, a check-in at the desk leads to a deploy request with `TraineeOf` (trainee, check-in) and a Playing slot naming him, a seat without a desk unchanged, no seats says so, a boundary closes HROT's station), plugin and contract tests (`DpsMarksmanshipTests`, `DpsMarksmanshipTopicTests`, profile / contract lists, `PivotEnumTests` rows). Not run here: the client-side reference check of section 7 and the acceptance with Unreal (`mk-popup`, `mk-grouping-25`), which need the client and the muscle node |
| 8 | **pin bump** (`644bff496`) | two things fixed, both in tests: `DeployProcessorSystem.RoleSpawner` gained `int preAllocatedNetId = 0` (the test spawner in `PlayerStationDeployTests` takes it and uses it, as the editor's creation path does); a device HUD run now contains a `SpatialAnchor` (a meta primitive that is never drawn): `DeviceStationTests.AssertHudIsTheRun` accepts HROT's own `PrimitiveKind.IsMeta` shapes as "nothing dropped". No product code changed for either |

## 10. Marks on vehicles and aircraft (T-099, P-8, R-171, 2026-12-13)

**Why.** Unreal wants bullet holes on cars that survive a late join and a replay jump. Measured: HROT already writes `HitMarks` for every struck body that has parts: persons, ground vehicles (`VehiclePart`: Hull, Turret, Gun, RunningGearL/R, Engine), weapon systems (`WeaponPart`) and aircraft (`AircraftPart`) - `RaycastSolverSystem.cs:278-289` sets the part, `HitResolutionSystem.cs:201` writes the mark. The gateway sends the ring (`HitMarksGather`) but names every part through the PERSON table (`HudGather.BodyPartOf`), so a hull hit (vehicle part 0) goes out as ThighL and an engine hit (5) as Head. The DD-039 statement "the producer draws marks on persons only" was about HROT's drawing, not its ring.

```mermaid
flowchart LR
    RS["RaycastSolverSystem (part per body plan)"] --> HR["HitResolutionSystem"] --> HM["HitMarks ring (part, point in part box)"]
    HM --> HMG["HitMarksGather"]
    BP["HROT rule: HitMarkPlace (plan + part -> BodyPart name, frame, metres)"] --> HMG
    HMG --> MO["DpsMarksmanshipOutbound"] --> T["HitMarks topic: + plan-correct Part, Frame, BodyX/Y/Z"]
```

*What the picture shows that the prose cannot: the naming and the metres come from ONE HROT rule beside the parts' own geometry, not from a gateway table (R-157).*

```mermaid
classDiagram
    class HitMarkEntry {
      <<DPS struct, appended>>
      int Seq
      BodyPart Part
      float X, Y, Z
      byte Face
      HitMarkKind Kind
      MarkFrame Frame
      float BodyX, BodyY, BodyZ
    }
    class MarkFrame { <<enum, new>> Unknown, Body, Turret, Gun }
    class BodyPart { <<enum, appended>> ...ShinR, VehicleHull, VehicleTurret, VehicleGun, VehicleRunningGearL, VehicleRunningGearR, VehicleEngine, WeaponMount, WeaponTraverse, WeaponWeapon, AircraftFuselage, AircraftCockpit, AircraftWing, AircraftEngine, AircraftTail, AircraftTurret, AircraftGun, AircraftStores }
    HitMarkEntry --> MarkFrame
    HitMarkEntry --> BodyPart
```

| # | Decision | Rejected (one line each) |
|---|---|---|
| P-8a | `BodyPart` gets the vehicle, weapon-system and aircraft parts APPENDED (R-133); the part is named by the struck entity's body plan, from a HROT rule (one place that knows plan + part id -> name) | numbering parts per plan with one shared byte: the client cannot tell a hull from a thigh |
| P-8b | each mark ALSO carries the point in metres, `BodyX/Y/Z`, in the frame the part moves with (`Frame`: Body = the vehicle's own frame, x forward, y left, z up, origin at its position; Turret / Gun = that part's frame at zero traverse and elevation, so the hole turns with the turret), from HROT's own part geometry (`VehicleBody` / the aircraft and weapon kits) | the part-box point only: the client would need HROT's kit boxes, which are not on the wire, and its own mesh differs anyway |
| P-8c | a person keeps `Frame` Unknown and `BodyX/Y/Z` 0 - his marks follow his animated parts by the part-box point, as built | a body-frame point for a person: wrong as soon as he moves a limb |
| P-8d | no new topic and no new rate: the same `HitMarks` state topic, the same last-24 ring, the same "sent on change, once for a late joiner, disposed with the entity" | a separate VehicleHoles topic: two topics for one concept |

**Edge cases.** A mark whose part id is out of range for its plan: `Part` Unknown, `Frame` Unknown (never a person name). A vehicle whose type has no kit (no `VehicleBody`): its ring is empty in HROT already (no part is hit), so nothing changes. An embarked weapon system is not hit by part (HROT) - unchanged. A turret mark uses the frame at zero traverse so a client that rotates its turret mesh keeps the hole on it.

**Tests (T-099).** Over HROT's real rules: a hull, an engine, a turret and a running-gear hit on a real vehicle type each arrive with the vehicle part name, `Frame` and a metre point inside that part's box (as HROT's geometry places it) - and never as a person part; a person's mark is unchanged (`Frame` Unknown); an aircraft hit names an aircraft part; a late joiner gets the ring; topic, contract, IDL and pivot-enum rows. Mutations: the person table used for a vehicle; the turret frame ignored; the metre point not filled.

### T-099 as built (2026-12-13; HROT CE-11113)

- **The rule** `HitMarkPlace` (HROT, `FDP/Toolkits/Fdp.Toolkits/Physics/BodyParts/HitMarkPlace.cs`): from the struck entity (a person by `PhysicsColliderReaders.IsPerson`, else `VehicleBody.Of`) and a ring entry (part, unit-box point) -> the body plan, the plan's part id, `MarkFrame` (Body / Turret / Gun by the kit part's role) and the metres, from `VehicleBody.Placed` / `PartTransform` / `BoxOf` posed at zero traverse and elevation, a weapon system fully deployed. The gateway names the part from the plan (`HitMarksGather.PartOf`) and forwards frame and metres; the DPS side (`HitMarkEntry.Frame`, `BodyX/Y/Z`, the appended `BodyPart` values, `MarkFrame`) copies them.
- **Which box a mark is relative to** (resolved in the T-099 review follow-up): the ring stores the point in the unit box of the box the ray ENTERED, in that box's own axes (turned with the turret at the moment of the hit), and now ALSO which box that was - `HitMarks.Boxes`, the kit part index + 1 (0 = unknown: a person, an older sender). `HitMarkPlace.Of(..., ordinal)` places the point in THAT box (checked against the part id; an inconsistent ordinal counts as unknown). Only an unknown ordinal falls back to the LARGEST box of the part. The path: `BodyPartHitResult.Box` -> `RaycastResult.BodyBox` -> `HitMarksWriter.Mark(..., box)` -> `HitMarks.Boxes` -> NED `DdsHitMark.Box` (appended) -> egress/ingress translators -> the gather's `ring.BoxOf(seq)`. The first T-099 build took the largest box always, which put a cabin hole in a car's lower body. The Engine is NOT a box of its own: its point is in the main hull box's unit box (its engine third decides the part, `VehicleBody.PartOf`), so its metres are from that whole box.
- **Frames as built**: Body = the `SimTransform` frame (x forward, y left, z up), origin at the entity's position; Turret = body axes, origin on the turret pivot (the ground-plane point `PartTransform` turns about, plus the kit offset); Gun = body axes, origin on the gun trunnion.
- **Edge cases as built**: a part id the plan lacks, an entity with no plan (not a person, no `VehicleBody`), and a part with no kit box give Part Unknown / Frame Unknown - never a person name. A person: Frame Unknown, metres 0, `X/Y/Z` as before.
- **Deviation**: the person test is HROT's (`VehicleClass.Pedestrian`); an entity that is neither a pedestrian nor a vehicle-kit type has Unknown parts where the gateway used to name person parts blindly (the gateway rail's fixtures now give their men the pedestrian class).
- **Rails**: HROT `HitMarkPlaceTests` (real rounds through `BodyPartRay.TryHit` on the M1 and the UH-60: the placed point IS the struck point, a turret turned to 60 degrees included); gateway `MarksmanshipGatherTests.A_vehicles_and_an_aircrafts_marks_...`, `DpsMarksmanshipTests` (real DDS, late joiner), topic / contract / IDL / pivot-enum rows.

## 11. Holes on the surface: the parked car's shape and the round's direction (T-100, P-9, R-172, 2026-12-14)

**Why.** The user, watching Unreal: *"the bullet holes in Unreal are placed on an invisible bounding box around the parked car, and it doesn't look good. The bullet hole must be on the surface of the car, not floating in the air."* Measured: a parked car is ONE box in HROT's terrain (`TerrainObstacles.PrismOf`), so a round's `Impact` lies on that box; a mark (`HitMarks`, CE-11117) lies on HROT's kit boxes; and neither carries the round's direction, so a client cannot project onto its own mesh.

```mermaid
flowchart LR
    OB["HROT: a parked car with a kit bakes as its KIT boxes (CE-11119)"] --> BAL["ballistics: rounds meet the car shape"]
    BAL --> HM["HitMarks ring: + the round's direction, in the part's frame"]
    BAL --> IMP["Impact: + ObstacleId (the parked car)"]
    HM --> HMG["HitMarksGather"] --> T1["DPS HitMarks: + DirX/Y/Z"]
    IMP --> T2["DPS Impact: + TargetId"]
    T1 --> U["client: cast from point - 0.5 m x dir along dir onto its own mesh"]
    T2 --> U
```

*What the picture shows that the prose cannot: the direction travels with the LASTING mark (so a late joiner and a replay jump can still project it), and the one-off impact names the car, so both land on the client's real mesh.*

```mermaid
classDiagram
    class HitMarkEntry {
      <<DPS struct, appended again>>
      ... Frame, BodyX, BodyY, BodyZ
      float DirX, DirY, DirZ
    }
    class Impact {
      <<DPS topic, appended>>
      ... Material
      int TargetId
    }
```

| # | Decision | Rejected (one line each) |
|---|---|---|
| P-9a | HROT (CE-11119): a static obstacle whose type has a vehicle kit is baked as its kit's boxes, not one bounding box - rounds, sight and impact points meet the car's outline; a kit-less obstacle keeps its box; still terrain (R-243) | the box kept: every impact floats on the box's faces |
| P-9b | each `HitMarkEntry` carries the round's travel direction `DirX/Y/Z` (unit, in the mark's `Frame`; all 0 = unknown, e.g. a mark recorded before this or a fragment) - HROT keeps it in its ring | the direction only on `Detonation`: lost for a late joiner and after a replay jump, and a parked car has no `Detonation` |
| P-9c | `Impact` carries `TargetId` = the parked car (obstacle) entity it struck, 0 for the static world | a separate impact topic for obstacles: two topics for one concept |
| P-9d | the client guide states the projection: start 0.5 m before the point against the direction, cast along it up to 1 m, put the hole where it meets the entity's own mesh; no hit = draw at the point | the client guessing a direction from the face or the normal: a corner hit goes wrong |

**Tests (T-100).** Over HROT's real rules: a round into a real parked car meets its kit boxes (over the hood passes; into the door meets the door); its mark carries the direction in the right frame (a turret mark in the turret frame); an `Impact` on a parked car carries its id; a static-world impact carries 0; late joiner gets the directions; topic, contract, IDL and pivot rows. Mutations: the box kept; the direction dropped; the direction in the wrong frame; the obstacle id dropped.

### T-100 as built (2026-12-15; HROT CE-11119)

- **HROT side**: a parked car (a static obstacle whose type has a vehicle kit, e.g. `Obstacle_Car`) is baked as its kit's boxes (one terrain prism per box, label `obstacle:<index>`), still terrain (R-243); rounds meet the car's outline and the Impact point lies on a kit box. Each `HitMarks` entry keeps the round's direction in the struck box's axes (`HitMarkPlace` turns it into the mark's Body / Turret / Gun frame); `RoundImpactNotification` / `EffectCause.Target` name the obstacle entity. Design of record: HROT `designs/hit-location/DESIGN_Body_Parts_And_Hit_Location.md` section 18.
- **Contract as built** (P-9b, P-9c): `HitMarkEntry` appended `DirX, DirY, DirZ` (`float`, unit, in `Frame`; 0,0,0 = unknown - a mark from before, a person's, an older sender; a non-finite value is sent as 0). `Impact` appended `TargetId` (`int`, the obstacle's network id via `LookIds.NetworkIdOf(EffectCause.Target)`, 0 = the static world). IDL refreshed (`scripts/refresh-dps-idl.sh`); the protocol minor stays 1.0 (appended fields only, like T-099). Gateway: `HrotHitMark` appended `DirX/DirY/DirZ`, `HrotImpact` appended `TargetId` (both defaulted, so older producers compile unchanged); `HitMarksGather` reads `HitMarks.DirOf(seq)` through `HitMarkPlace.Of(..., box, dir)` and sends `place.Dir`; `LookGather.PublishImpact` sends the target id.
- **The client rule** (P-9d) is in the client guide (HitMarks and Impacts sections): start 0.5 m before the point against the direction, cast along it up to 1 m, put the hole where it meets the entity's own mesh; no hit or unknown direction = draw at the point; an `Impact` with `TargetId != 0` is projected the same way onto that entity.
- **Deviation**: none from P-9a..d. HROT stores the direction in the BOX's axes and converts it in `HitMarkPlace` (so a turret mark is turret-frame), rather than storing it in the mark's frame.
- **Rails**: gateway `MarksmanshipGatherTests` (a real parked car: direction = the round's travel in the body frame within 2 degrees; the tank and aircraft marks carry `HitMarkPlace`'s direction; an old mark is 0,0,0; a person's none), `RoundThreeGatherTests` (an `Impact` names the obstacle by network id, a static impact 0), `DpsMarksmanshipTests` / `DpsRoundThreeTests` over real DDS (fields copied, unknown 0, non-finite 0). HROT rails in `HitMarkPlaceTests`, `BodyPartReplicationTests`, `RoundImpactTranslatorTests`.


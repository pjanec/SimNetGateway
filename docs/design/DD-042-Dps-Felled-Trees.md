# DD-042: DPS felled trees - the terrain's trees a vehicle or a blast fells, sent per ground cell

| | |
|---|---|
| **Status** | approved (R-174, 2026-12-15: "yes, approved, build the felled trees"; P-1 .. P-6 of rev 2) - to build (T-098). HROT's fall fields are built by backend (CE-11110: `EntityTreeDamage.Falls`, `DdsTreeFall { At, Yaw }`, At 0 = fall unknown, the first fall kept). The solid-building collapse is separate (DD-043) |
| **Tasks** | T-098 |
| **Rulings honoured** | R-133 (append-only), R-134 (HROT's rules live in HROT), R-146 (the client owns the look), R-157 (one HROT rule per derived fact) |
| **Date** | 2026-12-13 |

## 1. Context and goals

Unreal's note [NOTE-2026-12-13-Unreal-Felled-Trees](../clients/NOTE-2026-12-13-Unreal-Felled-Trees.md), the user live: *"trees crossed over by tank disappear in hrot but they keep
staying in unreal"*. The client guide lists felled trees as "not carried yet". Unreal asks for a topic in the shape of `GroundDamage` / `DoorState`: a terrain key
per tree, its state (felled / damaged), the time and the direction it fell, the state at join.

HROT's model (measured, `FDP/Toolkits/Fdp.Toolkits/Terrain/TreeDamage.cs`, CE-4603): **one `TreeDamage` entity per 64 m ground cell** (the `GroundDamage` cell),
holding up to **16 felled trunks**, each keyed by its **trunk centre in centimetres** (`TreeDamages.KeyOf`: the trunk prism's box centre — "a trunk never moves, so
its position IS its stable key"). Unmanaged, recorded, replicated (`dtTreeDamage`), read by every node through `FelledTrees`. ⚠ HROT records only **felled**:
no "damaged" state, no fall direction, no time per trunk. The felling event (`TreeFellEvent { X, Y, By }`) is LOCAL to the node that decided it (a SimHost in a
cluster), so the brain node, where the gateway runs, does not see it.

## 2. Block diagram

```mermaid
flowchart LR
    R[HROT TreeDamage entities: cell + up to 16 trunk keys, replicated] -->|read each gather, compare the count| G[FelledTreeGather]
    G -->|a cell whose trunk list grew| P[dps FelledTrees topic, keyed by cell]
    P --> C[Client: finds its tree instance at each key, hides it, drops a fallen trunk]
```

The gather mirrors the crater gather (`GroundDamage`, DD-030): one sample per changed cell carrying the cell's whole list. A record only ever grows while a
world lives (a trunk is never stood up again), so a change is "the count grew".

## 3. Key concepts and decisions

| | rule |
|---|---|
| P-1 the topic | a keyed state topic **`FelledTrees { Cell (string<32>, "<cellX>,<cellY>" - HROT's cell numbers, as `GroundDamage`), Trees (≤ 16 `FelledTree { X, Y (int, centimetres, the trunk centre - HROT's key), FelledAt (double, sim s), FallYaw (float, radians, ENU: the direction the crown fell, counter-clockwise from east), HasFall (bool: FelledAt / FallYaw come from HROT) }`) }`**, keyed by `Cell`, reliable, TransientLocal keep-last 1, on the world partition (every seat) |
| P-2 the key | the trunk's **centre in centimetres**, exactly HROT's key: the client matches its tree instance whose trunk centre is within **0.25 m** of it (the same terrain export places both). A key with no tree near it is ignored |
| P-3 the state | **felled only** - what HROT records. "Damaged" is not sent (HROT has no such state); if HROT adds one, it is an appended field |
| P-4 time and direction *(rev 2, user `2026-12-13`: "if falling direction and timing can be added - dependent on where from came the tree fall impulse - vehicle hit or a shell explosion - lets add it to the design and send a requirement to backend as i would like the trees to be at lest rendered fallen in unreal (not necessarily blocking anything)")* | ⭐ **HROT records them** (requirement to backend: `HANDOFF_UiIntegration_To_Backend_Tree_Fall_Direction.md`): each felled trunk gets the sim time it fell and the direction its crown fell, from the impulse that felled it - a **blast**: away from the burst centre (`AreaEffectSystem.FellTrees`); a **hull** (a vehicle driving over it, `ContactBreach`; a dozer blade, `BladeCut.FellTree`): the vehicle's direction of travel at the contact (from the hull's centre to the trunk when it stands). Recorded and replicated with the trunk, so every node and a late joiner have it. The gateway copies them (`HasFall` true). **Until HROT has them** the gateway sends `FelledAt` = the time it first saw the trunk, `HasFall` false, and the client picks a direction hashed from the key (every client agrees) |
| P-5 the cost | a cell → last-sent-count map; one count compare per `TreeDamage` entity per gather (a few dozen at most), 0 B steady; a new world starts empty |
| P-6 the look *(user `2026-12-13`: "or we should keep showing at least the stump")* | the client **replaces the standing tree by a STUMP** at the trunk's place, always, and **lays the fallen trunk** along `FallYaw` from the stump (animated over ~1-2 s for a fresh `FelledAt`, at once for an old one / a late joiner). The lying trunk is only drawn: it blocks nothing in HROT (the user: "not necessarily blocking anything"); HROT keeps skipping a felled trunk in sight, fire and movement as today |

Rejected: one sample per tree keyed by its position - more instances for the same facts, and it splits HROT's one record. · The gateway catching `TreeFellEvent`
for the direction - the event is LOCAL to the deciding node (a SimHost in a cluster), absent on the brain; the direction must be RECORDED with the trunk (rev 2). ·
Sending trees as entities - the T-073 lesson. · Removing the tree with no stump - the user wants the place to stay readable.

## 4. Class diagram

```mermaid
classDiagram
    class FelledTrees {
        +string Cell
        +List~FelledTree~ Trees
    }
    class FelledTree {
        +int X
        +int Y
        +double FelledAt
        +float FallYaw
        +bool HasFall
    }
    class FelledTreeGather {
        -Dictionary lastCount
        -Dictionary firstSeen
        +Gather(world, inbound, simTime)
        +Clear()
    }
    FelledTrees --> FelledTree
    FelledTreeGather --> FelledTrees : writes a grown cell
```

## 5. Sequence diagram

```mermaid
sequenceDiagram
    participant H as HROT (an Abrams drives over two trees)
    participant G as FelledTreeGather
    participant C as Client
    H->>H: TreeDamage of cell 12,7 gets 2 trunk keys
    G->>G: gather: count 2 is more than sent 0
    G->>C: FelledTrees(12,7: two trunks, FelledAt, FallYaw from the hull's travel)
    C->>C: two stumps, two trunks falling along FallYaw
    Note over C: a late joiner gets cell 12,7 from TransientLocal and lays them down at once
```

## 6. Edge cases

- A cell with more than 16 felled trunks: HROT's record is full (`TreeDamage.Capacity`); what HROT does then is HROT's, the gateway sends what the record holds.
- Replay / review: the records are recorded, so the gather sends what the world shows; a seek back to before a felling is a new world epoch or a record that
  shrank - a shrink resends the cell (the client stands the missing trees back up).
- Forests drawn as areas are not trunks: only the terrain's lone trunks (prisms) are felled by HROT today.

## 7. Test plan

Rails on the gateway's HROT rig: a felled trunk's cell is written once with its key and time; a second trunk in the cell resends the cell with both; an untouched
cell is never written; a steady gather writes nothing and allocates 0 B; a shrink (seek) resends; a new world starts empty; seeded random fellings ⇒ the last
sample of each cell equals its record. Mutation checks per R-065.

## 8. Proposals

P-1 .. P-6 above, awaiting approval. The HROT part (time and direction recorded per trunk) is a requirement to backend; the gateway part does not wait for it (P-4's fallback).

## 9. As-built notes

T-098 built (2026-12-15; HROT CE-11110 by backend: `TreeDamage.FelledAt` / `FallYaw` per trunk, `FelledTrunk`). P-1 .. P-6 as approved, with these as-built details.

- **Contract**: `HrotFelledTree(X, Y, FelledAt, FallYaw, HasFall)`, `HrotFelledTrees(Cell, Trees)`, `HrotFelledTreesEnded(Cell)` (an ended message, like DD-043, instead of an empty list); DPS topic `FelledTrees` (key `Cell` <= 32, `Trees` bound **128**, `FelledTree { X, Y, FelledAt, FallYaw, HasFall }`; reliable, TransientLocal keep-last 1, world partition, Discrete), appended to `AllTopics` (73); IDL refreshed; minor stays 1.0.
- **Bound**: HROT holds 16 trunks per `TreeDamage` record and opens another record for a cell that overflows, so one cell can hold more than 16 across records. The gather unites the records of a cell; the topic carries 128 (eight records); beyond that the later ones (in key order) are cut and `DpsFelledTreesOutbound` logs once per cell. Nothing is dropped below 128.
- **`FelledTreesGather`** (HrotHost): per `TreeDamage` entity, united per cell (a trunk two records hold is sent once with its earliest KNOWN fall - a known fall beats an unknown one; a multi-record cell is ordered by key so the order does not depend on entity visiting); compares the cell's list with the last sent field by field (0 B steady); a cell whose record goes is ended once; `Clear()` at a world boundary. `HasFall` = `FelledAt != 0` (HROT's own rule: 0 = felled in a loaded save); non-finite time / yaw are sent as no fall. `EcsHrotAdapter` registers `TreeDamage`, leaves its entities out of the unit query and calls the gather after the crater gather.
- **Rails**: gateway `FelledTreesGatherTests` over HROT's real `TreeDamage` record and its `TreeDamages.Add` / `CellOf` rules (keys, time, yaw, HasFall for a saved trunk; a second trunk resends only its cell; steady 0 B; ended once and resent after `Clear`; an overflowed cell united with nothing lost, the earliest fall kept; the adapter's gather) and `DpsFelledTreesTests` over real DDS (late joiner, change = new sample of the instance, end disposes only its cell, non-finite = no fall); topic / contract / profile rows. The trunks are written by HROT's record rule, not felled by a tank or blast in the gateway test: those deciding rules are HROT's (CE-11110 rails).

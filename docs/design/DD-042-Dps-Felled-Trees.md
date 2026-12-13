# DD-042: DPS felled trees - the terrain's trees a vehicle or a blast fells, sent per ground cell

| | |
|---|---|
| **Status** | in review (P-1 .. P-5) |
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
| P-1 the topic | a keyed state topic **`FelledTrees { Cell (string<32>, "<cellX>,<cellY>" - HROT's cell numbers, as `GroundDamage`), Trees (≤ 16 `FelledTree { X, Y (int, centimetres, the trunk centre - HROT's key), FirstSeen (double, sim s) }`) }`**, keyed by `Cell`, reliable, TransientLocal keep-last 1, on the world partition (every seat) |
| P-2 the key | the trunk's **centre in centimetres**, exactly HROT's key: the client matches its tree instance whose trunk centre is within **0.25 m** of it (the same terrain export places both). A key with no tree near it is ignored |
| P-3 the state | **felled only** - what HROT records. "Damaged" is not sent (HROT has no such state); if HROT adds one, it is an appended field |
| P-4 time and direction | `FirstSeen` = the sim time the gateway first saw the trunk in a record (a late joiner gets the times as first seen, so it can lay an old tree down at once and animate only a fresh one). **No fall direction**: HROT does not record it, and the felling event is local to the deciding node. The client picks it (lean: away from the nearest vehicle moving at that moment, else a direction hashed from the key, so every client agrees) |
| P-5 the cost | a cell → last-sent-count map; one count compare per `TreeDamage` entity per gather (a few dozen at most), 0 B steady; a new world starts empty |

Rejected: one sample per tree keyed by its position - more instances for the same facts, and it splits HROT's one record. · Fall direction from `TreeFellEvent` -
LOCAL to the deciding node, absent on the brain in a cluster; adding a replicated direction is an HROT change for a look the client can choose. · Sending trees
as entities - the T-073 lesson.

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
        +double FirstSeen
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
    G->>C: FelledTrees(12,7: two trunks, FirstSeen t)
    C->>C: hides the two tree instances, drops two fallen trunks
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

P-1 .. P-5 above, awaiting approval.

## 9. As-built notes

(to fill)

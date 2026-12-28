# DD-050: DPS liquid stream — a hose's water and a flamethrower's burning fuel as one arc

| | |
|---|---|
| **Status** | approved (R-185, 2026-12-28: "yes, approved, build it"); built (T-116) |
| **Tasks** | T-116 |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (HROT computes the arc and its end once; the client never re-traces) |
| **Related** | HROT `docs/designs/weapons/DESIGN_Flame_Weapons.md` §9.8 (CE-3909, R-3136: the stream law, `LiquidStream`) and §10 (CE-3906: a house burns room by room) · HROT note `NOTE_Backend_To_UnrealIg_Liquid_Stream.md` (the field list, "the gateway forwards it") · DD-018 (`FlameJet`, kept) · DD-044 (`BuildingPanels` keys) |
| **Date** | 2026-12-28 |

## 1. Context and goals

HROT now models a fire hose's water and a flamethrower's burning fuel as ONE thing: a stream on a ballistic arc, traced once by the node that moves
the thrower and published as the replicated component **`LiquidStream`** (`dtLiquidStream` 284) on the thrower: `Active`, `Kind` (0 flame · 1 water),
`Mount`, `LandedOn` (Ground · Wall · Inside · Aim · Water), `Origin`, `Velocity`, `FlightSeconds`, `Landing`, `Building`, `Room`, `FlowLps`,
`SplashRadiusM`, `Intensity`, `BurnSeconds`, `HalfAngleRad`. The arc is `P(t) = Origin + Velocity·t − ½·(0, 0, 9.81)·t²` for t ∈ [0, FlightSeconds];
`P(FlightSeconds)` = `Landing`. 🔒 User: *"HROT needs to calculate and send the point where the arc ends … it must come precalculated from HROT"* ·
*"added water hose spray arc for firefighting (same for flamethrower) … make sure they reach unreal"*.

| today on DPS | |
|---|---|
| a flamethrower | `FlameJet` (aim point, range, half angle, intensity) — a CONE, no arc, no end point |
| a fire hose (`WaterCannon`) | ⛔ **nothing** — `FlameJets.TryGet` returns flames only (`FlameJets.cs:66`), so water never reached a client |
| a house burning room by room (CE-3906) | ✅ already: `FireSpots` per holder carries each room's spot at its own height (`FireSpotsGather.Read`, the spot's z kept); a second record is a second holder |
| fire engine, firefighter, ships, jet skis, submarines | ✅ ordinary TKB types with DIS (`DomainOf` maps subsurface, `DpsOutbound.cs:583`) |

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT world (the gateway is a node)"]
        LS[LiquidStream on the thrower - replicated 284]
        FJ[FlameJets.TryGet - flames only]
        BK[the world's building labels]
    end
    subgraph GW["gateway"]
        LSG[LiquidStreamGather - new]
        FJG[FlameJetGather - unchanged]
    end
    subgraph DPS["DPS"]
        T1[LiquidStream - new topic]
        T2[FlameJet - kept]
    end
    LS --> LSG --> T1
    BK --> LSG
    FJ --> FJG --> T2
```

*What the picture shows: one new gather copying ONE replicated component to ONE new topic; the flame cone keeps its old path for clients that
draw it, so nothing breaks.*

## 3. Key concepts and decisions

| # | decision | rejected (one line each) |
|---|---|---|
| D-1 | **a new DPS topic `LiquidStream`**, keyed `EntityId` (the thrower, HROT's key), Discrete, Reliable · TransientLocal · KeepLast 1; every HROT field 1:1 (`Kind`, `LandedOn` as DPS enums mirroring HROT by name and number) | appending to `FlameJet` — it is keyed (entity, mount), Continuous and flame-only by name; water in a "FlameJet" makes every client test `Kind` before drawing a flame |
| D-2 | **sent on change** (HROT's own `LiquidStream.SameAs`), `Active` 0 included (a stream that stops is a sample, not a dispose); **disposed** when the thrower goes or loses the component | sending only while active — a late joiner then cannot tell "off" from "never seen" |
| D-3 | **`Building` as the `BuildingPanels` / `BuildingDamage` key** (`<terrain>/<label>`, empty = none) — the world group index mapped as `BuildingDamageGather` does; `Room` passed as HROT's index (−1 none) | the raw group index — it means nothing to a client |
| D-4 | **`FlameJet` kept unchanged** (append-only, R-133); the guide says: draw a flame from `LiquidStream` Kind 0 when you have it, `FlameJet` stays for the aim/target and for older clients | removing it — breaks Unreal's current flame |
| D-5 | **the arc formula is the definition**, stated in the guide with gravity 9.81 (HROT's `StreamArc.Gravity`); ⛔ the client never traces it further — HROT stopped it at the wall / ground / sill | a vector file — a closed form with one constant; the end point is sent, so nothing can drift |

## 4. Class diagram

```mermaid
classDiagram
    class LiquidStream_DPS { <<NEW DPS topic>> EntityId Active Kind Mount LandedOn Origin Velocity FlightSeconds Landing Building Room FlowLps SplashRadiusM Intensity BurnSeconds HalfAngleRad }
    class StreamKind { <<NEW DPS enum>> Flame Water }
    class StreamLanding { <<NEW DPS enum>> None Ground Wall Inside Aim Water }
    class HrotLiquidStream { <<NEW pivot message>> }
    class LiquidStreamGather { <<NEW HrotHost>> change only, dispose on loss }
    class LiquidStream_HROT { <<HROT component 284>> SameAs() }
    class BuildingDamageGather { <<existing>> the world group to key mapping }
    LiquidStreamGather ..> LiquidStream_HROT
    LiquidStreamGather ..> BuildingDamageGather : the key rule
    LiquidStreamGather ..> HrotLiquidStream
    HrotLiquidStream ..> LiquidStream_DPS : DpsRoundFlameOutbound
    LiquidStream_DPS --> StreamKind
    LiquidStream_DPS --> StreamLanding
```

## 5. Sequence diagram

```mermaid
sequenceDiagram
    participant H as HROT muscle node
    participant G as gateway LiquidStreamGather
    participant D as DPS
    participant U as client
    H->>G: firefighter opens the hose - LiquidStream Active, Water, arc, Landing inside room 2 of House A
    G->>D: LiquidStream (Kind Water, LandedOn Inside, Building range/HouseA, Room 2)
    U->>U: draw the arc P(t) to Landing, the splash there, steam where it hits fire
    H->>G: aim moves - a new arc
    G->>D: LiquidStream (new Velocity, Landing)
    H->>G: hose shut - Active 0
    G->>D: LiquidStream Active 0
    U->>U: the stream stops
```

## 6. Edge cases

| case | behaviour |
|---|---|
| a stream through a window into a room | `LandedOn = Inside`, `Building` key + `Room`; `Landing` is inside |
| a stream against a wall | `LandedOn = Wall`, `Landing` on the wall's face — splash there, nothing inside |
| on water | `LandedOn = Water` |
| a flamethrower | both `FlameJet` (as today) and `LiquidStream` Kind Flame — a client draws one |
| a thrower that is a vehicle or an aircraft | the same; `Origin` is the nozzle in world metres |
| steady state | no allocation; sent only when HROT's `SameAs` says it changed |

## 7. Test plan

- **= HROT:** seeded random streams (water / flame, every `LandedOn`, inside a building, on and off): after every gather the DPS sample equals the
  component field by field; `Building` = the key of HROT's group; a sample only on a change; `Active` 0 is sent; the thrower removed ⇒ one dispose.
- **The arc:** `Origin + Velocity·FlightSeconds − ½·g·FlightSeconds²` equals `Landing` within 1 cm for every gathered stream (a check of HROT's data
  through the gateway).
- **Enums mirror HROT** by name and number; **`FlameJet` unchanged** (its tests green).
- **Contract and docs:** IDL, `DpsTopicTests`, the C# client keeps `LiquidStream`, the guide's "Liquid stream" section.
- **0 bytes steady state.**
- **Mutations:** drop `Active` 0 samples; map `Building` as the raw index; send every frame.

## 8. Proposals — approved (R-185)

| # | proposal |
|---|---|
| **P-1** | a new DPS topic `LiquidStream`, HROT's component 1:1 with two mirrored enums, on change, `Active` 0 sent, disposed with the thrower (D-1, D-2) |
| **P-2** | `Building` sent as the `BuildingPanels` key, `Room` as HROT's index (D-3) |
| **P-3** | `FlameJet` kept; the guide prefers `LiquidStream` for drawing (D-4, D-5) |

## 9. As-built notes

Built in T-116. Deviations and findings:

| design said | as built, and why |
|---|---|
| class diagram: `BuildingDamageGather` gives the key rule | the rule is HROT's `BuildingDamages.KeyOf` for the current terrain (what that gather calls too), made once per building and terrain; an index the terrain does not have is an empty key |
| D-2 | a new terrain instance re-sends a stream only when its building key changed |
| section 7 "one dispose" | the outbound remembers what it wrote, so a lost component and a removed entity dispose once |
| (HROT merge) | HROT appended `WeaponCategory.WaterCannon` and `EffectKind.WaterStream`: `WeaponCategoryWaterCannon` appended to the contract (mirror, R-133); `EffectKind.WaterStream` has no name mapping, like `FlameJet`: both fall back to `None` (DPS effects carry no stream kind; the stream is this topic) |

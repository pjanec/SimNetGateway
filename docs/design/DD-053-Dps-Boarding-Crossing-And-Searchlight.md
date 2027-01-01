# DD-053: DPS boarding as a crossing — the door and the side; the searchlight's aim

| | |
|---|---|
| **Status** | approved (R-192), built (T-123); section 9 built (T-124, R-193) |
| **Tasks** | T-123 |
| **Rulings honoured** | R-133 (append-only), R-157 (HROT's facts passed through), R-178 (DD-045: a crossing on `PersonState`), R-191 (every party recompiles against the same IDL) |
| **Related** | HROT `docs/designs/vehicle-appearance/DESIGN_Vehicle_Appearance_State.md` §6h (CE-13409: boarding through a door, `BoardingStyle`), §4 / §6b (lights, brake lights derived by each renderer) · HROT CE-13411 (the searchlight) · Unreal notes `docs/clients/NOTE-2027-01-01-Unreal-Boarding-Crossing.md` (current), `NOTE-2026-12-31-Unreal-Boarding-Door-And-Searchlight.md` (its searchlight ask stands), `NOTE-2026-12-31-Unreal-Embark-Side.md` (superseded) · DD-045 (the crossing fields), DD-051 P-4 (the effective openings on `TkbType`) |
| **Date** | 2027-01-01 |

## 1. Context — measured

| ask | HROT | gateway today | needs |
|---|---|---|---|
| ⛔⛔ **crossing kinds 9 / 10** | `TraversalKind.EnterVehicle` = 9, `ExitVehicle` = 10 (CE-13409, built) | DPS `TraversalKind` ends at `OverSide` 8 ⇒ **a man boarding now sends an undeclared value and Unreal drops his whole `PersonState`** (R-191 case) | append — urgent |
| **the door and the side** | `LinkTraversal.OpeningIdPlus1` (byte, the opening id + 1, 0 = none) and `Side` (sbyte: 1 the vehicle's left, −1 its right, 0 none), appended (`LinkTraversal.cs:36-38`) | not read | append to `PersonState` beside `LinkKind` … |
| **the boarding style per door** | `OpeningDto.Style` (`BoardingStyle`: Sit 0, StepUp 1, Climb …) in `VehicleOpeningsDto` | ✅ **already on the wire**: `TkbType.Json` carries HROT's effective openings serialized member by member (DD-051 P-4) ⇒ `Style` is there, by name | a test asserts it; the guide says so |
| **the searchlight's aim** | `VehicleLights.SearchAz` / `SearchEl` (`VehicleLights.cs:40`, ~~degrees~~ radians (see §8), the vehicle frame; CE-13411) | not sent | append to `VehicleLook` |
| ❓ brake lights | derived by each renderer from deceleration — HROT `BrakeLights` (`Hrot.Look`), *"each renderer (our 3D map, a gateway) owns ONE"* | ✅ **already in `LightMask`**: `LookGather` runs HROT's `BrakeLights` and `VehicleLook.Lights(…, _brakes)` (`LookGather.cs:227, :379`) — the Brake group's bit is set while braking | the guide says so; nothing for a client to derive |

🔒 User (via Unreal): *"support entering and exiting from both sides by mirroring"* · *"The code cannot assume anything, it needs to come from the
gateway, which side the animation should be played on."*

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT world"]
        LT[LinkTraversal - Kind 9 / 10, OpeningIdPlus1, Side]
        VL[VehicleLights - SearchAz, SearchEl]
        OD[OpeningDto.Style in the TKB]
    end
    subgraph GW["gateway"]
        PDG[PersonDetailGather - the crossing]
        LG[LookGather]
        TG[TkbGather - unchanged]
    end
    subgraph DPS["DPS"]
        PS[PersonState LinkKind + 9/10, LinkOpeningId, LinkSide]
        LK[VehicleLook + SearchAz, SearchEl]
        TT[TkbType.Json openings incl. Style]
    end
    LT --> PDG --> PS
    VL --> LG --> LK
    OD --> TG --> TT
```

*What the picture shows: three existing paths; the new facts are two enum values, two bytes on the crossing and two angles on the look.*

## 3. Decisions

| # | decision | rejected (one line each) |
|---|---|---|
| D-1 | **append `TraversalKindEnterVehicle` 9, `TraversalKindExitVehicle` 10** (pivot and DPS, HROT's numbers) | — (an undeclared value drops the man, R-191) |
| D-2 | **`PersonState` appends `LinkOpeningId` (byte: HROT's `OpeningIdPlus1 − 1`, 255 = none) and `LinkSide` (new DPS enum `VehicleSide`: `SideNone` 0, `SideLeft` 1, `SideRight` 2 — HROT's 1 → Left, −1 → Right)**, valid while `LinkKind` is a crossing; sent with the crossing (its existing on-change rule) | Unreal's superseded `ActionOpeningId` / `ActionSide` on the man's action — HROT put the door and side on the crossing; sending HROT's signed byte raw — a client would have to know the sign convention |
| D-3 | **`VehicleLook` appends `SearchAz`, `SearchEl`** (float, ~~degrees~~ radians - SUPERSEDED by §8 - the vehicle frame, as HROT stores them), sent on change; meaningful while the type's Searchlight group's bit is set in `LightMask` | a separate searchlight topic — it is the vehicle's look |
| D-4 | **no change for the boarding style and the brake lights** — both already reach the client (§1); the guide states where | a structured `Style` field — the JSON already carries it by name |

## 4. Class diagram

```mermaid
classDiagram
    class PersonState { <<existing DPS>> LinkKind +9/10 · +LinkOpeningId byte · +LinkSide VehicleSide }
    class VehicleSide { <<NEW DPS enum>> SideNone SideLeft SideRight }
    class VehicleLook { <<existing DPS>> LightMask (brake bits included) · +SearchAz float · +SearchEl float }
    class LinkTraversal { <<HROT>> Kind OpeningIdPlus1 Side }
    class VehicleLights { <<HROT>> OnMask SearchAz SearchEl }
    class PersonDetailGather { <<existing>> + door and side }
    class LookGather { <<existing>> + searchlight; BrakeLights already }
    PersonDetailGather ..> LinkTraversal
    PersonDetailGather ..> PersonState
    LookGather ..> VehicleLights
    LookGather ..> VehicleLook
    PersonState --> VehicleSide
```

## 5. Sequence diagram

```mermaid
sequenceDiagram
    participant H as HROT
    participant G as gateway
    participant U as client
    H->>H: the door opens (VehicleOpenings), then the man starts EnterVehicle through FrontLeft
    H->>G: LinkTraversal Kind 9, OpeningIdPlus1 1, Side 1, start / duration, from door point to seat
    G->>U: PersonState LinkKind 9, LinkOpeningId 0, LinkSide Left, LinkFrom / LinkTo / LinkStart / LinkDuration
    U->>U: the get-in clip at door 0, unmirrored for the left, the leaf from VehicleLook.Openings
    H->>G: crossing ends - he sits (SeatIndex)
    G->>U: PersonState LinkKind Walk, LinkOpeningId 255, LinkSide None
```

## 6. Test plan

- **Crossing:** seeded crossings (every kind incl. 9 / 10, doors 0..n, sides left / right / none): after every gather the two new fields equal
  HROT's (id − 1 or 255; 1 → Left, −1 → Right, 0 → None); they reset with the crossing; sent only with a change.
- **Enums mirror HROT** (`TraversalKind` by name and number; `VehicleSide` documented as a mapping of HROT's sign).
- **Searchlight:** `SearchAz` / `SearchEl` equal HROT's; a look only on a change.
- **TKB:** an opening's `Style` appears by name in `TkbType.Json` for a type with doors (assert on the existing effective-openings test).
- **Brake:** the existing brake test stands (no change).
- **Mutations:** drop 9 / 10; sign of the side swapped; the searchlight left out of the change check.

## 7. Proposals — awaiting approval

| # | proposal |
|---|---|
| **P-1** | append `TraversalKind` 9 `EnterVehicle`, 10 `ExitVehicle` — urgent (D-1) |
| **P-2** | `PersonState` appends `LinkOpeningId` and `LinkSide` (`VehicleSide`) from HROT's crossing (D-2) |
| **P-3** | `VehicleLook` appends `SearchAz`, `SearchEl` (D-3) |
| **P-4** | boarding style and brake lights: no change, the guide says where they are (D-4) |

## 8. As-built notes

Built in T-123. The four diagrams hold, with these deviations:

| design said | as built, and why |
|---|---|
| **D-3: `SearchAz` / `SearchEl` in degrees, as HROT stores them** | **radians.** HROT stores radians (`VehicleLights.cs:39`, `Searchlights.cs:31`: `atan2`), so "degrees" and "as HROT stores them" could not both hold; the values are passed through (R-157), as every other angle of the contract is in radians. The guide says radians, azimuth + left, elevation + up. Unreal's note assumed degrees: tell it |
| D-2: `VehicleSide` values `SideNone`, `SideLeft`, `SideRight` | `VehicleSideNone`, `VehicleSideLeft`, `VehicleSideRight`: the contract's rule that every enumerator carries its enum's name (IDL scope) is a rail |
| (HROT merge) | HROT also appended `UseVerbKind.PullOut` and `MunitionShape.Bag`: appended to the contract (R-133) |

Rails: `TraversalKind` is pinned HROT to DPS by name and number (`PivotEnumTests`, the only guard since R-191); a seeded crossing test (every kind, doors, sides, removal); the searchlight's seeded change rail; `Style` by name in the effective-openings rail; the brake bit is the existing `LookGatherTests.Brake_lights_follow_deceleration` (`0b111` on a T-72: Head, Tail, Brake).

## 9. Addendum `2027-01-01` — which vehicle the crossing is through (`LinkVehicleId`; Unreal `NOTE-2027-01-01-Unreal-Boarding-Which-Vehicle.md`)

| measured | |
|---|---|
| HROT `LinkTraversal.Vehicle` (`Fdp.Core.Entity`, `LinkTraversal.cs:40`, CE-13409) | ⭐ **already exists** — the vehicle whose door it is, set where the crossing begins, for both 9 and 10 |
| ⛔ `SeatVehicleId` | gone for the whole EXIT crossing: `Embarkation.Leave` runs at its start (HROT `EmbarkedStateSystem.cs:95-99`) |
| ⚠ on HROT's network | `Vehicle` is "not on the wire" ⇒ a **replica** has it default; HROT CE-13433 (drone, BUILDING) carries it in `EntityLinkTraversal` and fills the replica's `LinkTraversal.Vehicle` |

| # | decision | rejected (one line) |
|---|---|---|
| D-5 | **`PersonState` appends `int LinkVehicleId`** (the vehicle's network id, `NetworkIdOf(world, link.Vehicle)` — the rule `SeatVehicleId` / the carry partner already use; **0 = none**), set while `LinkKind` is a crossing with a vehicle, reset with the crossing, in both change checks. ⭐ **Read from HROT's `LinkTraversal.Vehicle` now** ⇒ correct at once where the gateway's node owns the man (the editor, a single node); on a replica it is 0 until CE-13433 lands, then correct with **no second gateway change** (one source both ways) | waiting for CE-13433 to build it — the field already exists locally; a gateway-side guess (the nearest vehicle, the last seat) — the client assuming under another name |

| # | proposal |
|---|---|
| **P-5** | append `PersonState.LinkVehicleId` from `LinkTraversal.Vehicle` (D-5); the guide's crossing table gets the row; a note in `docs/clients/` names the commit |

**As built (T-124).** As D-5: `PersonDetailGather` reads `NetworkIdOf(world, link.Vehicle)` with the door and side; `HrotPersonDetail`, `DpsOutbound` (mapping and change check) and `PersonState` append `LinkVehicleId` after `LinkSide`. A null, destroyed or unnamed entity is 0. Rails: the seeded crossing test now draws the vehicle too (two real ones, none, destroyed, unnamed) and changes it alone; an exit crossing of a man with no seat carries it; over real DDS. The replica case (0 until CE-13433) is read from HROT's code, not run. The note to Unreal naming the commit is written after the commit.

**Also found with T-124 (HROT drift).** HROT's doors now share their boarding clips (`In` / `Out`), and its JSON helper writes an object it has already written as `"<<circular reference>>"`. `TkbGather` therefore serialises each opening on its own. The same marker still appears for shared empty arrays in `CharacterAnimationDefDto` (seen on 60 types), which is not changed here.


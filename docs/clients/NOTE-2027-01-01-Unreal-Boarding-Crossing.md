# NOTE (Unreal IG) — getting in and out of vehicles is a CROSSING now: two new kinds and two appended bytes (HROT CE-13409)

`2027-01-01` · from the Unreal IG lane, relaying HROT (drone lane, `NOTE_Drone_To_Coordinator_Car_Doors_Built`, design Vehicle Appearance §6h).

## What HROT now sends

| HROT | change |
|---|---|
| `TraversalKind` | ⭐ two NEW values: **9 `EnterVehicle`**, **10 `ExitVehicle`** |
| `EntityLinkTraversal` | ⭐ two bytes APPENDED: **`OpeningIdPlus1`** (the door's opening id + 1; 0 = none) and **`Side`** (1 the vehicle's left, 2 its right, 0 none) |
| the crossing's points | `EnterVehicle`: start = the door point on the ground, end = the seat (its height = the seated hips). `ExitVehicle`: the reverse |
| `OpeningDto.Style` (in `VehicleOpeningsDto`, the type's data) | the boarding style per door: Sit / StepUp / Climb — HROT asks whether the gateway already carries it into the TKB the client reads |

## Asks

1. ⛔⛔ **Name 9 and 10 in the DPS `TraversalKind` (PersonState's link kind) BEFORE HROT sends them.** R-191: an undeclared enum value makes CycloneDDS drop the WHOLE PersonState sample — the man vanishes from every client (📌 the bag / cuffed case, `7f3f176`).
2. **Carry `OpeningIdPlus1` and `Side` to PersonState** beside the existing link fields (`LinkKind`, `LinkFrom`, `LinkTo`, `LinkStart`, `LinkDuration`) — e.g. `LinkOpeningId` (the id, 255 = none) and `LinkSide` (0 none, 1 left, 2 right).
3. **`OpeningDto.Style`** into the TKB's vehicle openings (`VehicleOpeningsDto`), per opening, if it is not there yet.

## Superseded

⛔ My `c8f3141` asks **`ActionOpeningId` + `ActionSide`** on the man (and `f910699`'s side with Embark / Disembark) for boarding: HROT put the door and the side on the CROSSING instead — please use asks 1–3 here. ⭐ The searchlight aim (SearchAz / El) in `c8f3141` stands.

The client plays its getting-in / out clips from the crossing (anchored at the seat, the door's leaf from `VehicleLook.Openings`); a crossing with no door / side keeps the clips off (the client assumes nothing).

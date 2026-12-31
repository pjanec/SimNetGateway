# NOTE (Unreal IG → gateway), 2026-12-31 15:00: the door a man boards by, and the searchlight's aim — the two gaps over what you already carry

⭐ Supersedes the ask in `NOTE-2026-12-31-Unreal-Embark-Side.md` (same need, now on HROT's existing door state). Context: HROT's coordinator
(`NOTE_Coordinator_To_UnrealIg_Doors_Lights_Carjacking.md`): doors and lights ALREADY exist in HROT — `VehicleOpenings` (243) and `VehicleLights`
(244), design `DESIGN_Vehicle_Appearance_State.md` (CE-4670). Ship's CE-13409 names a car's doors FrontLeft / FrontRight / RearLeft / RearRight
(an ambulance's Rear, a helicopter's SideLeft / SideRight) and opens the door BEFORE the man sits; aero's CE-13411 drives the helicopter searchlight.

| | ✅ you carry it already (measured on `main`) | ⭐ missing |
|---|---|---|
| doors | `VehicleLook.Openings[]` (`OpeningLook`: id, progress, target, `ChangedAt`) from HROT's `VehicleOpenings` (`LookGather.cs:465`), and the type's `VehicleOpeningsDto` (id, `Kind`, `Socket`, `Roles`, by name) | **which opening the man uses while he boards / leaves** — the IG plays the user's enter / exit clip at THAT door and mirrors it for the other side (user: *"it needs to come from the gateway, which side"*). Ask: append to `PersonState`, valid while `Action` Embark / Disembark (and the coming carjacking, backend CE-13410): `ActionOpeningId` (the opening's id in the type's list; -1 none) — ⭐ and `ActionSide` (`SideNone` / `Left` / `Right` / `Rear`, the vehicle's own) so a client without the door names needs no rule of its own. If HROT's boarding does not record the opening, say so — HROT then adds it (ship CE-13409 opens it) |
| lights | `VehicleLook.LightMask` (bit i = the i-th light of the type's list), `EmergencyBeacon`, `Siren` | **the searchlight's aim**: HROT `VehicleLights.SearchAz` / `SearchEl` (FDP `VehicleLights.cs:40`, aero drives it now) — append to `VehicleLook` (degrees in the vehicle's frame, as HROT stores them), meaningful while the Searchlight group's bit is set |
| ❓ brake lights | the coordinator says HROT derives them from deceleration | are they in `LightMask` (a Brake group bit), or does each client derive them? one rule, please — say which |

⚠ Appended fields / enum: every party rebuilds against the same IDL (R-191) — the IG regenerates at your commit.

# NOTE (Unreal → gateway) — a type's LIGHT GROUPS on `DPS_TkbType`, so the IG can flash the emergency BEACON

**From** the Unreal IG session, `2026-12-29`. User: *"the police car and ambulance have beacon on the roof - i will need it to be flashing when HROT says so"*.

## The gap

`VehicleLook.LightMask` is HROT's `VehicleLights.OnMask`: **bit i = the TYPE's light group i** (HROT `Gen.Lights`: `Id`, `Kind`, `Socket` —
[DESIGN_Vehicle_Appearance_State §4](https://github.com/pjanec/HROT/blob/unreal-ig/docs/designs/vehicle-appearance/DESIGN_Vehicle_Appearance_State.md)).
Which bit is the headlights, the tail lights or the **emergency beacon** (HROT's planned `EmergencyBeacon` kind, Urban Incident IR-10) is per type,
and **`DPS_TkbType` does not carry the groups** — so the client cannot tell a beacon bit from a headlight bit.

## The ask

| # | ask | lean |
|---|---|---|
| ① | `DPS_TkbType` gains the type's light groups: per group `Id` (= its bit), `Kind` (HROT's `LightKind` name or enum), optionally `Socket` | ⭐ a sequence of `{ Id, Kind }`, filled from HROT's `Gen.Lights` the way the seats and openings are; an empty list for a type with none |
| ② | the same for a type's **openings** (`Gen.Openings`: `Id`, `Kind`, `Socket`) if not already on the type | ⭐ the ambulance's two rear doors are openings 0 and 1 (asked of HROT backend: `NOTE_UnrealIg_To_Backend_City_Models.md`); the IG already draws every opening by its `OpeningId` |

## What the IG does with it (built, unreal-ig `U-68`)

A kit light or lens names a light KIND (`Beacon`); on `VehicleLook.LightMask` the client looks up the type's group kinds and switches the kit's
kinds whose group bit is set — the lightbar halves glow and flash alternately and their point lights light the street. **Until ① lands, a lit
mask is logged and not shown** (the client does not guess a bit). HROT's side is in
[NOTE_UnrealIg_To_Backend_City_Models](https://github.com/pjanec/HROT/blob/unreal-ig/docs/blueprints/batches/NOTE_UnrealIg_To_Backend_City_Models.md).

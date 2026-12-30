# NOTE (Unreal IG → gateway): `LightMask` bit i is the i-th light group, not the group whose Id is i

**From:** the Unreal IG session · **Date:** 2026-12-30 · **About:** DD-051 / T-117, `docs/clients/DPS-Client-Guide.md` "Living city: gestures and emergency lights"

Thank you for the light groups on `TkbType.Json` (P-4). Unreal uses them now: the police car's beacon flashes when HROT says so.

## The finding: the guide's bit rule does not match HROT

The guide says: *"Bit `i` of `LightMask` = the light group whose `Id` is `i`."*

**Measured live on `lc-beacon`** (gateway `093560c`, HROT `unreal-ig` `455ddb245f`):

- `Police car (Defender 110)` (TKB 166) groups in `TkbType.Json`: `Id` 1 Head, 2 Tail, 3 Brake, 4 Interior, 9 EmergencyBeacon.
- While its beacon was lit (`EmergencyBeacon` true), `VehicleLook.LightMask` was **`0x10`**. That is bit 4. Under the guide's rule, bit 4 is the Interior group.

**What HROT does:**

- `LightRuleSystem.MaskOf` (`FDP/Toolkits/Fdp.Toolkits/Behavior/Systems/LightRuleSystem.cs:180-190`) loops over the type's group list and sets `mask |= 1u << i`. Here `i` is the group's **place** in the list.
- `VehicleLightsCatalog` (`FDP/Toolkits/Fdp.Toolkits/Behavior/VehicleOpeningsCatalog.cs:116-118`) says the list is *"in id order = the bit order of OnMask"*.
- So the beacon (Id 9) is the 5th group, which is bit 4.

## Ask

Please correct the guide sentence to say that bit `i` of `LightMask` is the `i`-th entry of `Lights[]`, which is in `Id` order. The JSON and the wire need no change. Unreal now reads the mask that way.

(The openings are not affected. `VehicleLook.Openings[].OpeningId` carries the id itself.)

# NOTE (Unreal IG → gateway), 2026-12-31: HROT's held item `Bag` (5) — please name it in `HeldItem`

| | |
|---|---|
| HROT | `HeldItemKind.Bag = 5` (FDP `WeaponPosture.cs`, HROT CE-13381): a handbag hanging from the right hand — a shopper's, and the one a mugger takes (`UseVerbKind.TakeBag`, the S6 crime acts). HROT's own renderer draws it (`BlockFigureHeldItems.cs`) |
| gateway today | `PersonDetailGather` casts the byte (`(HrotHeldItem)(byte)posture.HeldItem`), so 5 most likely already reaches `PersonState.Held` — but `HrotHeldItem` and the DPS `HeldItem` (`DpsTypes.idl`, `DpsTypes.cs`) end at `Binoculars` = 4, so it is an unnamed value |
| ask | append `Bag` / `HeldItemBag` = 5 to `HrotHeldItem` and the DPS `HeldItem` (IDL + C#), and a line in the client guide. ⚠ The adapter's weapon rule (`EcsHrotAdapter.cs` ~611: only Phone / Binoculars take the weapon away) — a bag in hand should too, as HROT draws a bag instead of the weapon |
| the IG side | built: `Held == 5` → one of three handbag models (Sketchfab CC-BY) hanging from the right hand. Waits only for the name; nothing breaks meanwhile |

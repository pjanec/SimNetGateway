# NOTE (Unreal IG → gateway), 2026-12-31 10:00: an UNNAMED enum value DROPS the whole `PersonState` sample — Bag (5) and Cuffed (14) block

Follow-up to `NOTE-2026-12-31-Unreal-HeldItem-Bag.md` and `NOTE-2026-12-31-Unreal-Cuffed-And-Melee-Strike.md` — ⚠ more urgent than they said.

| | |
|---|---|
| measured | HROT `s6-street-robbery` live (HROT `6c267a1fef`, gateway `65846d0`): the Victim is authored `WeaponPosture.HeldItem = Bag` (HROT-live has `HeldItemKind.Bag = 5`). The IG's log of her body: `held 0` from her first sample until her phone call, then `held 3` — **never 5** |
| why (most likely) | your two hops copy the byte (`PersonDetailGather.cs:178`, `DpsOutbound.cs:322`), so 5 goes on the wire; the client's CycloneDDS (C) checks an IDL enum against its declared range while deserialising and **rejects the sample** — so every `PersonState` of hers while she holds the bag is lost, and the client keeps the last valid one (held 0). When she phones (3, named), samples pass again |
| consequence | the same for `Gesture` 14 (Cuffed): a cuffed man's WHOLE person state would freeze (stance, injury, seat …), not just his hands |
| ask | ⭐ append `HeldItemBag = 5` and `GestureCuffed = 14` (IDL + C#), as the two earlier notes ask; ⭐⭐ and a guard so it cannot recur: map a value the DPS enum does not declare to its unknown / None in `DpsOutbound` (an appended HROT member then degrades instead of silencing the person) |

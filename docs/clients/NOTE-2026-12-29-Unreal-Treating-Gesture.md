# NOTE (Unreal → gateway) — HROT's coming `Treating` gesture on `PersonState.Gesture`

**From** the Unreal IG session, `2026-12-29`. User: *"usable as a medic treating the wounded lying patient"*.

HROT plans a medic's `GestureKind.Treating` ([Urban Incident IR-9](https://github.com/pjanec/HROT/blob/unreal-ig/docs/designs/urban-incident/DESIGN_Urban_Incident_Response.md));
asked of HROT in [NOTE_UnrealIg_To_Backend_Wounded_And_Medic](https://github.com/pjanec/HROT/blob/unreal-ig/docs/blueprints/batches/NOTE_UnrealIg_To_Backend_Wounded_And_Medic.md).

| # | ask | lean |
|---|---|---|
| ① | when HROT adds it, map it onto the DPS `Gesture` enum (today None, HandsUp, FistRaised, HoldSign, Waving, Throwing, Warning, IdleSmoking, IdleShiftWeight, IdleStretch, IdleLookAbout) | ⭐ a new `Treating` value appended |

The IG already draws it (a kneeling treatment clip, role `Medic.Treat`) and already uses `Injury = Incapacitated` (a living lying loop after the fall) and
`CarryMode = Stretcher` (lying on it) — nothing else is needed from the gateway for those.

# NOTE (Unreal → gateway) — HROT's three new gestures: append them to the DPS `Gesture` enum **by HROT's numbers**

**From** the Unreal IG session, `2026-12-30`. Follows [NOTE-2026-12-29-Unreal-Treating-Gesture](NOTE-2026-12-29-Unreal-Treating-Gesture.md) (that ask is now concrete).

HROT has appended three values to `GestureKind` (the byte `PersonDetailGather` reads):

| HROT value | name | HROT row | what the IG draws |
|---|---|---|---|
| 11 | `PanicRun` | CE-13308 — a civilian running clear of a blast, hands over his head | a panic run (the plain run until the clip exists) |
| 12 | `Treating` | CE-13308 — the medic at a casualty | the kneeling treatment (`Medic.Treat` / `Medic.Treat.1`) |
| 13 | `PhoneCall` | CE-13333 — a witness phoning it in, held 8 s | the phone clip |

| # | ask | lean |
|---|---|---|
| ① | append `GesturePanicRun`, `GestureTreating`, `GesturePhoneCall` to the DPS `Gesture` enum **after `GestureIdleLookAbout` (10), so they are 11, 12, 13** | ⭐ the same numbers as HROT's: `DpsOutbound` already casts the byte through (`(D.Gesture)(byte)d.Gesture`), so nothing else changes and an IG reading the raw value keeps working |
| ② | say if an out-of-range enum value is dropped by the DDS serializer today | the IG already maps 11–13 by number (U-71); if they never arrive, ① is what makes them |

Still open from earlier: [NOTE-2026-12-29-Unreal-Light-Groups-And-Openings](NOTE-2026-12-29-Unreal-Light-Groups-And-Openings.md) ① (a type's light groups on `DPS_TkbType` - the beacons stay dark until then).

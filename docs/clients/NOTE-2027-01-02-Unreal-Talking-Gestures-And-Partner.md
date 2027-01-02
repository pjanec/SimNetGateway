# NOTE (Unreal IG → gateway), 2027-01-02: HROT now sends the TALK — gestures 15..19 and the partner; the pivot / DPS end at Cuffed 14

⚠ Urgent for the same reason as `NOTE-2026-12-31-Unreal-Unnamed-Enum-Drops-PersonState.md`: an unnamed `Gesture` value drops the whole `PersonState`
sample, so a man who talks would FREEZE in the IG (stance, seat, injury …), not only lose his talk.

| what HROT sends (HROT CE-13405 / CE-13406 / CE-13471, measured by HROT's ui lane in `lc-showcase-city-life` and `lc-street-talk`) | source |
|---|---|
| `Demeanour.Kind` (the gesture, `Gestures.Of`) **15 Talking · 16 Pointing · 17 Yelling · 18 Sitting · 19 SittingTalking** — appended after Cuffed 14, never reordered | HROT `FDP/Toolkits/Fdp.Toolkits/Combat/Gestures.cs:45-53` |
| `Partner.Other` — whom he talks with (an `Entity`, `Entity.Null` = nobody); component id `GlobalComponentIds.Partner` (286) | HROT `FDP/Toolkits/Fdp.Toolkits/Civilians/Speech.cs:167` |

| the gateway today (main `4f7ba1f`) | |
|---|---|
| `HrotGesture` / DPS `Gesture` end at `GestureCuffed` 14 | `Protocol.Hrot/HrotMessages.cs:343`; `DpsTypes` |
| the gesture is cast through unchecked | `HrotHost/PersonDetailGather.cs:210` → `Plugin.DdsPlayer/DpsOutbound.cs:326` |
| the partner is not carried | — |

## Asks
1. ⭐ Append `GestureTalking` 15, `GesturePointing` 16, `GestureYelling` 17, `GestureSitting` 18, `GestureSittingTalking` 19 (HROT's numbers) to the pivot and
   DPS `Gesture`.
2. ⭐ The guard asked for on 2026-12-31: a value the enum does not name goes out as `GestureNone` (and is logged once), so the next appended gesture cannot freeze a man again.
3. `PersonState.PartnerId` (appended): the partner's entity id (0 = nobody), from HROT's `Partner.Other` — the IG turns the two towards each other and
   gives the talk its turns (who speaks, who listens). If a DD is needed, the IG's lean is: appended to `PersonState`, changes only when the talk starts / ends.

The IG will draw: 15 a talk clip with its small-talk voice; 16 / 17 the argue clips it already has (pointing, yelling); 18 / 19 seated on a bench
(19 with the talk gestures). Until 1 and 2 ship, a talking man freezes in the IG.

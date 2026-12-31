# NOTE (Unreal IG → gateway), 2026-12-31: the cuffed gesture (14), and HROT's blows (`StrikeNotification`) for the street fight

The user sent Mixamo clips for HROT's S6 crime scenes: a man standing with his hands cuffed behind his back, punching, getting hit by a punch.

| # | HROT | gateway today | ask |
|---|---|---|---|
| 1 | `GestureKind.Cuffed = 14` (FDP `Gestures.cs`, HROT CE-13375 the arrest): a man in custody, hands behind his back, standing or walked to the car | `PersonDetailGather` casts the byte, so 14 most likely reaches `PersonState.Gesture` — but `HrotGesture` and the DPS `Gesture` end at `PhoneCall` = 13 | append `Cuffed` / `GestureCuffed` = 14 (IDL + C#) and a guide line |
| 2 | ⭐ a blow STRUCK: `StrikeNotification` (FDP `Melee.cs`, CE-3266: `Striker`, `Target`, `Weapon` — `MeleeWeapon` Fist / Club / … / Bite), raised by `Melee.Strike` beside the damage, "so every map host draws the swing once"; on HROT's own wire as NED `MeleeStrike` (`FireInteractionMessages.cs:178`) | not sent | ⭐ an event like `Fire` / `Impact`: striker, target, weapon, sim time. ⇒ the IG plays the punch on the striker and the hit reaction on the target at that moment (a heavy blow's knockdown already comes as `KnockedDownUntil`). A guess from `FistRaised` cannot time a blow, and a protest raises its fist too |

The IG side waits only for these; nothing breaks meanwhile (14 and the unnamed bag 5, `NOTE-2026-12-31-Unreal-HeldItem-Bag.md`, are read by number).

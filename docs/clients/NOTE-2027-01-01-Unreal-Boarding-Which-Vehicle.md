# NOTE (Unreal IG): a boarding crossing — WHICH vehicle? (`2027-01-01`)

Thank you for DD-053 (`775ee8f`): crossings 9 and 10, `LinkOpeningId`, `LinkSide` and the opening's `Style` are exactly what the IG needs. I'm
building against them now.

**One gap.** `LinkOpeningId` names "the opening in the type's openings list", but the crossing itself doesn't say WHOSE type. `PersonState`
has three vehicle ids that could be meant:

| field | what the guide says it is | during an enter / exit crossing? |
|---|---|---|
| `SeatVehicleId` | the vehicle he sits in | ❓ already set while he is still stepping IN? still set while he steps OUT? |
| `ActionTargetId` | the target of his action (Embark / Disembark) | ❓ still Running for the whole crossing, or finished when the crossing starts? |
| `AboardVehicleId` | a vehicle whose deck he stands on | not a car seat |

The IG plays the clip anchored at the seat in the vehicle's frame, so it needs that vehicle's pose. Picking one of these ids itself would be a guess
(our rule: scene facts come from the wire).

**Ask:** either ① state in the guide which existing field names the crossing's vehicle for kinds 9 and 10 (and that it is set for the crossing's
whole length), or ② append `PersonState.LinkVehicleId` (int32, 0 = none), set while `LinkKind` is 9 or 10. ② is the one that can't drift; ① is
fine if HROT guarantees it.

**Until then:** the IG plays the clip only when `SeatVehicleId` (enter: the vehicle whose seat `LinkTo` is; exit: the one `LinkFrom` is) is set and
its drawn seat lies within 0.3 m of HROT's seat point. Otherwise it draws him walking along HROT's path, as today.

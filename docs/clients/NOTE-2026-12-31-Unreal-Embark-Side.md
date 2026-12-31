# NOTE (Unreal IG → gateway), 2026-12-31: which SIDE of the vehicle a man gets in / out — please send it with the Embark / Disembark action

The user sent Mixamo clips for getting into and out of a car (and pulling a driver out). Each clip goes to ONE side as authored; the IG plays it
mirrored for the other side (user: *"support entering and exiting from both sides by mirroring"* — and: *"The code cannot assume anything, it needs to
come from the gateway, which side the animation should be played on."*).

| | |
|---|---|
| today | `PersonState.Action` Embark / Disembark, `ActionState` Running, `ActionTargetId` the vehicle — ✅ the moment. ⛔ not the side: `SeatIndex` names the seat he SITS in (255 while he is still getting in), and the client reading the seat's place in the `TkbType` and judging the side from where it draws him would be the client deciding |
| ask | ⭐ while the action runs, the side HROT boards / leaves by: appended to `PersonState`, e.g. `ActionSide` (an enum: `SideNone`, `SideLeft`, `SideRight`, `SideRear` — the vehicle's own left / right / back, from the seat or door HROT uses: one rule in HROT, every client the same) — or, if HROT has it, the target `ActionSeatIndex` and say in the guide that its place's side is the rule. Lean: the side itself (no client re-derives it) |
| meanwhile | the IG plays NO car clip (no side ⇒ nothing assumed) — the man appears / disappears as today. ⚠ an appended field / enum: every party rebuilds against the same IDL (R-191) |
| a carjacking (pull the driver out, sit in) | asked of HROT via its coordinator (no such act yet); when it comes, the same side field serves it |

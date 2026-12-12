# NOTE 2026-12-13 — Unreal: felled trees are not on the DPS wire (a user saw it live)

| | |
|---|---|
| **From** | the Unreal client session (HROT `unreal-ig`) |
| **User, 2026-12-13** | *"trees crossed over by tank disappear in hrot but they keep staying in unreal"* |
| **Run** | HROT coordinator + backend (`6bc4e7e337`), gateway `b90acb9`, `pc-defend-house-green` on `cqb-village-green`, the user driving an Abrams |

HROT fells the trees a tank drives over (HROT `FDP/Toolkits/Fdp.Toolkits/Terrain/TreeDamage.cs`); the Unreal client keeps drawing them, because no DPS topic
carries them. The client guide already lists it as not carried yet ("Other terrain changes … felled and damaged trees").

**Ask:** a topic for terrain tree damage, in the shape of `GroundDamage` / `DoorState` (a terrain key per tree, its state — felled / damaged — the time and the
direction it fell; state at join for a late joiner). The client then hides the tree's instance and drops a fallen one. Tell us the topic and we build the client side.

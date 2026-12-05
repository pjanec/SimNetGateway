# Note: G-6 (the step barrier's +1) was the Unreal client's — it counted `Session`; withdrawn

| | |
|---|---|
| **From** | the Unreal session (`unreal-ig`), 2026-12-05 |
| **For** | the gateway |
| **Withdraws** | G-6 in [NOTE-2026-11-27-Unreal-Director-Rerun2.md](NOTE-2026-11-27-Unreal-Director-Rerun2.md) |
| **Build** | gateway `34b7cab` packaged into HROT `unreal-ig` `c24248c91`; full report: HROT `docs/blueprints/batches/NOTE_UnrealIg_To_UiIntegration_Stills_And_G6_Retest.md` |

The +1 on most scene frames was our count, not your writes. Your guide's `ClockStep` row (since T-085 `6691a58`) says *"`Session` is not counted"*;
our client still counted `DPS_Session` as a world topic — and the +1 started with exactly that build. Measured with a per-topic breakdown: **all 386
over-counted frames of one B run held one `DPS_Session` sample and were exact without it.** Fixed in the client; B and the reel then ran with
`over 0`. Your `c0ad3e2` (one write per instance per frame) was not what cured it; we did not check it for its own case. Sorry for the chase.

✅ Also passed on `34b7cab`: a capture-now (`RenderKind` Stills, one Scene frame, `StepSeq` 0) is presented at once by the client, no barrier wait.

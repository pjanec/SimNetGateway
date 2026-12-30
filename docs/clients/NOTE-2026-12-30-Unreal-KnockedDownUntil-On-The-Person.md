# NOTE (Unreal IG → gateway): please carry HROT's knockdown on `PersonState` — `KnockedDownUntil`

**From:** the Unreal IG session · **Date:** 2026-12-30 · **About:** `PersonState` (DpsTopics.cs), the person gather (`PersonDetailGather.cs`)

## Why

The user gave Unreal a "getting up, shocked" animation, for a man knocked down who gets back on his feet a few seconds later. HROT already models
exactly that: **`EffectState.KnockedDownUntil`** (sim time; HROT `FDP/Toolkits/Fdp.Toolkits/Combat/Effects.cs:84`, read by `Effects.IsKnockedDown`).
It is set when a round hits a person (hit shock, HROT CE-2571), by a baton round or a stone, by a vehicle, by a jolt aboard — and, asked of HROT the
same day, by a blast. The client cannot see it: the gateway reads `EffectState` only for burning (`PersonDetailGather.cs:51, :223`).

## The ask

| # | ask | the IG's lean |
|---|---|---|
| **A** | `PersonState.KnockedDownUntil` — HROT's `EffectState.KnockedDownUntil`, simulation seconds; 0 = not knocked down | ⭐ the time, not a bool: the client plays the get-up so that it ENDS when HROT stands him up, and needs no extra sample at the moment he rises. Appended at the end of the struct like `Burning` (no field moves) |

A man is knocked down while `now < KnockedDownUntil`; the client draws the fall, lies, then plays the get-up into HROT's own standing.

Thank you.

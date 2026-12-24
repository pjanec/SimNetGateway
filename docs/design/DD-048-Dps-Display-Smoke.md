# DD-048: DPS display smoke — the air show's coloured trails, out and in

| | |
|---|---|
| **Status** | approved (R-182, 2026-12-24: "Yes"); built (T-113) |
| **Tasks** | T-113 |
| **Rulings honoured** | R-133 (append-only contract), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per fact; the client never re-derives) |
| **Related** | HROT `docs/designs/air-show/DESIGN_Air_Show.md` (owns the figures, the smoke, the display flight) · HROT notes `NOTE_UnrealIg_To_Coordinator_MB339_And_Display_Smoke.md` (the ask, S-1..S-6) and `NOTE_Acro_To_UnrealIg_And_Gateway_MB339_And_Display_Smoke.md` (the answer: S-4 / S-5 are the gateway's) · DD-046 / DD-047 (`VehicleLook` appended the same way) · DD-020 (`ControlFrame` sequence counters, `UseSeq`) |
| **Date** | 2026-12-24 |

## 1. Context and goals

HROT's acro lane built aerobatic display flights (the MB-339 PAN, TKB 419; demos `as-solo`, `as-trio`, `as-full-show`) with coloured **display
smoke**: component `Fdp.Toolkit.Motion.DisplaySmoke` { `On`, `Rgba` 0xRRGGBBAA, `OwnRgba`, `Since` } on any entity, replicated (`dtDisplaySmoke` 280),
written by the node that moves the entity (so it switches in the same step the aircraft crosses its waypoint). Anyone else asks with
`DisplaySmoke.Request(world, entity, on, rgba)` (rgba 0 = its own colour), which the interaction transport carries to that node.

🔒 User: *"they added acrobatic aircraft behavior and scenario with colored smokes, pleas add to gateway if not there yet"*; Unreal's ask:
*"controlled from the gateway"*.

| | gateway today |
|---|---|
| the MB-339 itself | ✅ no change — aircraft go out by the TKB's DIS type (as the boats did) |
| **S-4** the smoke's state out | ⛔ not sent |
| **S-5** a client switching it | ⛔ no command |

Non-goals: the trail's look and its fading (the client's; HROT's map: 45 s, 0.5 → ~11 m half width — stated in the guide as a reference only); the
nozzle place (the client's model kit).

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT world (the gateway is a node)"]
        DS[DisplaySmoke on the aircraft]
        RQ[DisplaySmoke.Request]
    end
    subgraph GW["gateway"]
        LG[LookGather]
        PS[HrotPlayerStation - ControlFrame handling]
    end
    subgraph DPS["DPS topics"]
        VL[VehicleLook + DisplaySmokeOn, Rgba, Since]
        CF[ControlFrame + SmokeSeq, SmokeTarget, SmokeOn, SmokeRgba]
    end
    DS --> LG --> VL
    CF --> PS --> RQ --> DS
```

*What the picture shows: no new topic — the state rides the vehicle's look, the command rides the client's existing control frame as a sequence
counter (the `UseSeq` precedent); the switch itself is HROT's request, never the gateway writing the component.*

## 3. Key concepts and decisions

| # | decision | rejected (one line each) |
|---|---|---|
| D-1 | **`VehicleLook` appends `DisplaySmokeOn` (bool), `DisplaySmokeRgba` (uint 0xRRGGBBAA), `DisplaySmokeSince` (double, sim time)** = HROT's `On`, `Rgba`, `Since`; sent on change (TransientLocal ⇒ a late joiner gets it). `OwnRgba` is NOT sent (HROT: "do not draw it"; it only resolves a switch that names no colour, inside HROT) | a new topic — the look already carries lights and rotor state per vehicle; sending `OwnRgba` — a client must never pick a colour HROT did not switch to |
| D-2 | **a colour change while on is a change of `Rgba` and `Since`**: the client starts a new stretch where the old one ends (HROT's note) | a per-stretch list — HROT keeps one state |
| D-3 | **the client's command on `ControlFrame`**, appended: `SmokeSeq` (byte counter, wraps; a change = one request), `SmokeTarget` (EntityId; 0 = the client's own seat vehicle), `SmokeOn` (bool), `SmokeRgba` (uint 0xRRGGBBAA; 0 = the aircraft's own colour). On a new `SmokeSeq` the gateway calls `DisplaySmoke.Request(world, target, on, rgba, actor = the seat's unit)` once | a separate command topic — the control frame already carries every client command as counters (`UseSeq`, `ShotSeq`); writing the component in the gateway — only the node that moves the aircraft may (HROT S-3) |
| D-4 | **any joined client may switch any entity's smoke** (a director / instructor drives the show) | restricting to the seat's own vehicle — the demos fly with no trainee aboard |
| D-5 | **an unknown or dead target, or HROT refusing** (event not registered): nothing happens, one dps warning per client per target | an error sample back — no client command has a reply channel except `UseOutcome`, and none is needed for a switch the look then shows |

## 4. Class diagram

```mermaid
classDiagram
    class VehicleLook { <<existing DPS>> +DisplaySmokeOn bool +DisplaySmokeRgba uint +DisplaySmokeSince double - NEW }
    class ControlFrame { <<existing DPS>> +SmokeSeq byte +SmokeTarget int +SmokeOn bool +SmokeRgba uint - NEW }
    class HrotVehicleLook { <<existing>> +DisplaySmoke fields - NEW }
    class LookGather { <<existing>> reads DisplaySmoke }
    class HrotPlayerStation { <<existing>> applies a new SmokeSeq }
    class DisplaySmoke { <<HROT component, replicated 280>> On Rgba OwnRgba Since Request() }
    LookGather ..> DisplaySmoke
    LookGather ..> HrotVehicleLook
    HrotVehicleLook ..> VehicleLook : DpsOutbound
    ControlFrame ..> HrotPlayerStation : DpsInbound
    HrotPlayerStation ..> DisplaySmoke : Request
```

*What the picture shows: both directions reuse the path a sibling field already takes (lights out, `UseSeq` in); the gateway never owns the smoke.*

## 5. Sequence diagram

```mermaid
sequenceDiagram
    participant C as client
    participant G as gateway
    participant H as HROT node that moves the jet
    participant D as DPS
    C->>G: ControlFrame SmokeSeq 4, target 77, on, 0x00A000FF
    G->>H: DisplaySmoke.Request(77, on, green) - interaction transport
    H->>H: Switch - On 1, Rgba green, Since now
    H-->>G: DisplaySmoke replicated
    G->>D: VehicleLook 77 DisplaySmokeOn, Rgba, Since
    D->>C: trail starts at Since in green
    Note over H: a scripted figure switches at its waypoint - the same look path, no client involved
```

## 6. Edge cases

| case | behaviour |
|---|---|
| the same `SmokeSeq` repeated (every control frame carries it) | no request; only a changed counter is one |
| a counter jump of more than one (frames lost) | ONE request with the latest values (a switch is a state, not a count) |
| a client joins mid-show | the look's TransientLocal sample gives on, colour and since |
| a replay seek | the look gives the state at the seek point; the trail behind is the client's to rebuild or start fresh (Unreal's note) |
| an entity that is not a vehicle (HROT allows any) | its smoke rides `VehicleLook` only if it has a look; others are not sent (no such case built in HROT) — stated in as-built |
| steady state | no allocation; a look is resent only when a smoke field changes |

## 7. Test plan

- **Out = HROT:** seeded random switches (on / off / colour, several aircraft): after every step the three look fields equal HROT's `DisplaySmoke`;
  `OwnRgba` never reaches the wire; a look is sent only on a change.
- **In:** a new `SmokeSeq` gives exactly one `DisplaySmokeRequestEvent` with HROT's target, on, rgba (0 kept as 0); a repeated counter none; a jump
  one; target 0 = the seat's vehicle; unknown target: none and one warning.
- **End to end in-process:** a request from the gateway switches a jet owned by the same world (the `as-solo` demo's type) and the look follows.
- **Contract:** IDL regenerated, `DpsTopicTests` last-field checks, the C# client keeps the fields; client guide section "Display smoke".
- **0 bytes steady state.**
- **Mutations:** send `OwnRgba` instead of `Rgba`; request on every frame (not on a counter change); drop `Since` from the change check.

## 8. Proposals — approved (R-182)

| # | proposal |
|---|---|
| **P-1** | `VehicleLook` appends `DisplaySmokeOn`, `DisplaySmokeRgba`, `DisplaySmokeSince` from HROT's `DisplaySmoke` (D-1, D-2) |
| **P-2** | `ControlFrame` appends `SmokeSeq`, `SmokeTarget`, `SmokeOn`, `SmokeRgba`; a changed counter is one `DisplaySmoke.Request` (D-3, D-5) |
| **P-3** | any joined client may switch any entity's smoke (D-4) |

## 9. As-built notes

Built in T-113. Deviations and findings:

| design said | as built, and why |
|---|---|
| D-3 / D-4: any joined client | the station reads the smoke counter BEFORE its "seat is playing" check, so an observing client drives the show too; target 0 without a seat unit is unknown (one warning) |
| D-3: target 0 = the seat vehicle | the vehicle the seat's man rides (`IsEmbarkedTag`), else the unit itself; the actor is the seat's unit (none for an observer) |
| D-5: unknown or dead | "dead" is `Health.Current <= 0` or an entity no longer alive; the warned targets are forgotten at leave and at a world boundary |
| section 6: smoke on a non-vehicle | only entities that get a `VehicleLook` (platforms) show it; others are not sent (none is built in HROT) |
| (the HROT merge) | HROT had moved (coordinator merge): the gateway was adapted before this build would pass: `KillKind` + `Crushed` and `DescentKind` + `CargoDrop` appended (contract mirrors, R-133); `descent-vectors-v1.json` regenerated (more rows, same formulas); tests follow the new c130 / LCM layouts and the insets' `TerrainWorld` constructor |

**Open for a next design:** a vehicle's `CargoDrop` descent (three cargo canopies, `DescentDraw.CargoCanopies`) is not sent: vehicles have no `PersonState` and `VehicleLook` carries no descent.

# DD-022: Time, stepping and director rendering through DPS - an external renderer as the film's camera and microphone

| | |
|---|---|
| **Status** | approved rev 4 (R-138, 2026-11-21); rev 5 freezes the contract (3g `ClientWorld`, 3h the field-level table) - the Unreal session agreed P-1 .. P-6 ([its answers](../clients/NOTE-2026-11-21-Unreal-Answers-DD-022.md), `5e63786`); rev 6 (`2026-11-21`) the render client's facts - D-B4 counts instances since the last presentation, the audio tolerance and no panning ([note §5](../clients/NOTE-2026-11-21-Unreal-Round-7-Render.md)); parts A-C and 3g built (T-045, section 9); rev 7 (`2026-11-21`): P-7 approved (R-142), part D built (T-050, section 9 "Part D as built"); rev 8 (`2026-12-06`): 3i filming a review, a jump is a step (R-166, T-093) |
| **Tasks** | T-039, T-045, T-050 |
| **Rulings honoured** | R-132, R-133 (contract open, append-only), R-134 (the client owns its camera; HROT's rules live in HROT), R-135 (rate classes, producer-neutral), R-136, R-137, R-138 (approval) |
| **Date** | 2026-11-21 (rev 3: HROT's time sync measured in code - no pulse; the audio track reworked; the Unreal session's findings. Rev 4: the Unreal session's answers - the tick epoch, the per-step sample barrier, the binding kept, warm-up, S-1 through Unreal's non-real-time mixer) |

## 1. Context and goals

The owner (2026-11-21):

- R-136: *"I still need to run HROT 3D map together with the Unreal. Just when the Unreal is connected via the gateway, the director will
  not take pictures of internal HROT 3D map, but will use the Unreal over the gateway. This way I will be able to prepare the clips
  without Unreal in plain HROT, and when I connect the Unreal I can tell the director to render the clips by rerunning all prepared reels,
  and the Unreal will render them."*
- R-137: *"do we have some kind of time synchronization for asynchronous mode where the Unreal is running at its own pace but still needs
  to have some idea about the simulation time? Is the DPS containing all what is needed for time synchronization in the same way as HROT
  cluster synchronize itself? And also, does it support stepped operation already? Not during film taking, but during normal simulation.
  I think it should follow the conventions the HROT nodes are using regarding time control, and those will be reused for the film taking.
  And the camera instructions, they might follow the same dead reckoning mechanisms [as the entities]. ... the sounds in HROT are not good.
  It would make much more sense to somehow take the audio track from the Unreal, the same way as we are taking snapshots from there."*
- Rev 3 (2026-11-21): *"I think the pulse is no longer in use"* - measured, confirmed (1a). *"we cannot simply measure what goes through
  the audio output because the sounds, they are played continuously ... it would need some more sophisticated approach, like that the
  Unreal will actually create the soundtrack somehow"* - 3f.
- Rev 4: the Unreal session answered section 8 ([note](../clients/NOTE-2026-11-21-Unreal-Answers-DD-022.md)); every answer is folded into the
  section it changes and marked *(Unreal, rev 4)*; section 8 keeps the questions with their answers.

| Part | Section | What |
|---|---|---|
| A | 3b | **The clock** for a client running at its own pace, by HROT's own anchor model |
| B | 3c | **Stepped operation** in normal simulation, by HROT's lockstep (order + acknowledge) |
| C | 3d | **The camera dead-reckoned** like an entity |
| D | 3e, 3f | **Director rendering**: the frames, and a soundtrack the client builds on simulation time |

### 1a. What exists - measured 2026-11-21 (HROT `coordinator`, code read; nothing run)

**DPS today:** time is only `Session.Mode` (`SessionModeLive`, `Paused`, `Replay`), `Session.TimeScale` and `Session.SimTime` *"at the
last change of the session ... not a clock"* (`DpsTopics.cs:56-74`, `DpsOutbound.cs:100-107`). A client takes time from
`EntityState.SimTime`; a quiet world gives a sample only every heartbeat (5 s). ⛔ No wall-clock anchor, no clock offset, no step, no
acknowledgement. `View` is Discrete, pose and FOV, no rates (DD-019 3.1).

**HROT's cluster time as the code does it today** (the conventions to follow):

| What | Where (FDP) | Behaviour |
|---|---|---|
| ⛔ **No time pulse, no PLL** | `Time/Controllers/SlaveSyncController.cs` header: *"No TimePulse or PLL is used."*; no pulse type exists in the C# tree (grep `pulse` over `FDP/`: only unrelated hits) | ⚠ stale: `FDP/Docs/projects/toolkits/FDP.Toolkit.Time.md` ("Continuous Mode Synchronization"), `docs/designs/time-ctrl-unif` 4.6, the comment at `MasterSyncController.cs:153`; `TimeConfig` still holds unused `PLLGain`, `MaxSlew`, `JitterWindowSize`, `AverageLatencyTicks` |
| **One clock formula** | `SlaveSyncController.AdvanceContinuousTime` | `TotalTime = baselineSim + (SyncedWallTicks - baselineWall) / 10^7 x TimeScale` - a pure function of the synced wall clock |
| **The anchor** = `SwitchTimeModeEvent` { `TargetMode` (Continuous / Deterministic), `BarrierWallTicks`, `SimTimeSnapshot`, `TimeScale`, `FixedDelta` }, on DDS as `SwitchTimeModeWireDto` (reliable, transient local, keep last 1) | `Time/Messages/TimeMessages.cs:72`; `SlaveSyncController.ApplyTimeSnap` | every anchor re-bases: `baselineSim = SimTimeSnapshot`, `baselineWall = BarrierWallTicks`, the scale |
| **When the master sends one** | `MasterSyncController.cs` | boot (`:130`, paused or running); **pause** `SwitchToDeterministic` (`:433`: barrier = now + 200 ms lookahead, snapshot = the time; the master freezes at once, `:631`); **resume** `SwitchToContinuous` (`:477`: barrier = the tick the time belongs to); **`SnapAndPause`** (`:561`: seek, live branch, scenario load, Stop preview; moves `TimelineEpoch`); **`JumpWhileRunning`** (`:598`) |
| **The wall clock** | `HighResUtcClock.GetTicks` | UTC, 100 ns ticks; `SyncedWallTicks = local + offset` |
| **The offset** | `TimeSyncRequest` / `TimeSyncResponse` (NTP, four timestamps), `SlaveTimeSyncTranslator`, `MasterTimeSyncTranslator` | every 1 s (`SyncRefreshIntervalTicks`); RTT over 200 ms discarded (`MaxRttTicks`); hard snap on the first or a > 1 s change, else a 10 % steer (`SyncCorrectionWeight`) |
| **Pause and barrier on a slave** | `SlaveSyncController.DrainModeSwitchEvents` | a Deterministic anchor in the future: keeps running to the barrier, then snaps to the snapshot (back by up to the lookahead x scale); already past: snaps at once |
| **Stepping** | `MasterSyncController.ExecuteStep` (`:373`), `SlaveSyncController.UpdateStepping` | paused = Deterministic; a step = `AdvanceFrameIntent` { `FrameID`, `FixedDelta`, `TargetSimTime` } -> `FrameOrderDescriptor`; the slave sets `TotalTime = TargetSimTime`, answers `FrameStepCompletedEvent` -> `FrameAckDescriptor`; the master waits for its expected slave set, queues up to 8 steps (`MaxQueuedSteps`) |
| **The DPS station** | `Hrot.Editor/EditorSubsystem.cs:478, :2199` | the editor runs `MasterSyncController` with no slaves: it IS its own master; its anchors and steps are on its event bus even with no network translator |

**Two HROT findings from the reading** (for the HROT session; not chased here):

- **F-H1** a scale change while running (`SetTimeScaleIntent` -> `MasterSyncController.SetTimeScale`, `:196-225`) publishes **no anchor**:
  slaves keep the old scale until the next switch. Read in code only - to measure on a cluster before calling it a defect.
- **F-H2** the documents above still describe the pulse and PLL; the owning time design should say the anchor model (Time Architecture).

**HROT's director (owned by HROT; reused, not copied):** takes, reels, the runner, stills and the render queue (`DirectorRenders`,
`RenderRequest`) - `docs/DESIGN_Film_Director.md`, `docs/DESIGN_Director_Timeline_Editor.md` 11u; the frame sink `IFrameSink`
(`DirectorHost.cs:110`), today only `FilmFrameSink` = the 3-D map (`DirectorAdapters.cs:135`); `FilmOverlay` = the subtitle + the film
graphics resolved to world points per frame (`FilmGraphics.cs:48`); the sound track `IDirectorSound`; the film process (recordings are
the source F-1, one director on every host F-2) - `docs/DESIGN_Film_Production.md`. The runner waits on the sink's task before the next
step: **a film frame is a lockstep step**.

### 1b. Inputs from the Unreal session (HROT `unreal-ig`, `docs/designs/IG/DRAFT_Unreal_Image_Generator.md` U-18l, U-18m)

The session's note [`NOTE-2026-11-21-Unreal-Player-Findings.md`](../clients/NOTE-2026-11-21-Unreal-Player-Findings.md) (gateway `bf2a406`) and its
design rows; the note's other items (blocked shot, kill cam, station keys, weapon names) are answered in the note itself and tracked as
T-040 .. T-043 - they are not this design's.

| Finding | Bearing |
|---|---|
| The guide said `ControlFrame.Lateral` is (forward, right); HROT sends A = +1 = LEFT (`EmbodiedKeys` MoveSide; HROT `ManualMotion`: *"lateral + = left"*) | ✅ corrected in the guide and DD-017 3.11 with this revision |
| Unreal's high-resolution screenshot holds **no canvas** (the HUD is not in it); Unreal keeps **one global screenshot request** at a time | 3e: the film overlay must be drawn into the scene or composited by the client's capture path, not as canvas HUD; frames are captured one at a time - lockstep suits it |
| At the eyes the camera looks along the body heading, not the gaze (`PersonAim` look target) | 3d: the camera's binding at the eyes should use the look intent (DD-020/021); the client's to-do |
| No muzzle point on the wire (the barrel circle, the blocked X) | a contract gap, not this design: later round |
| J/G/H/U/T/I/M station keys not in the contract | known (guide "Not carried by DPS yet"), not this design |
| Measured: `player-station` in PIE at 22 fps; join to Playing in 60 ms | a live client runs well below HROT's 60 Hz: the clock must be a formula, never "one step per client frame" (3b) |

**Out of scope:** the director itself, takes, reels, the timeline (HROT's); Unreal's rendering and audio pipelines (the client's); frames
or audio inline over DDS (D-5); a headless HROT node with no map (needs HROT's film camera without a map - a later round).

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT station node
        T[MasterSyncController - anchors and steps] --> Wd[world]
        Q[director render queue] --> R[runner and stills]
        R -->|steps| T
        R -->|"IFrameSink"| SEL{sink per job}
        SEL -->|no render client| M[FilmFrameSink - 3-D map]
        SEL -->|render client| X[DpsFrameSink - NEW]
    end
    T -->|anchor, step| H[HrotHost gather]
    Wd -->|state, events, camera| H
    X --> D[dps plugin]
    H --> D
    D -->|"SimClock, ClockStep, ClockEcho, View with rates, RenderJob, FrameRequest"| U[Unreal client]
    U -->|"ClockProbe, StepAck, RenderClient, FrameDone"| D
    D --> X
    U -->|"PNG frames, the soundtrack"| F[(render root)]
    Q -->|"ffmpeg: frames + soundtrack"| F
```

- **MasterSyncController** - the station's own time master (the editor). Unchanged; the host reads its anchors and steps (H-6).
- **dps plugin** - publishes the anchor as `SimClock` (3b), each step (3c), the camera with rates (3d); runs the render topics (3e).
- **DpsFrameSink** - HROT's `IFrameSink` over DPS; each frame is a step the client acknowledges (3e).
- **Unreal client** - its clock is HROT's slave formula; it presents steps; in a render job it renders frames and builds the soundtrack.
- **render root** - a folder both reach; HROT encodes the movie from the client's frames and soundtrack.

## 3. Key concepts and decisions

### 3a. What HROT has to provide (requests to the HROT session)

HROT's design for these: [DESIGN_Linked_Client_Director.md](https://github.com/pjanec/HROT/blob/ui/docs/designs/IG/DESIGN_Linked_Client_Director.md) and its
[Architect_Question_113](https://github.com/pjanec/HROT/blob/ui/docs/blueprints/Architect_Question_113_Linked_Client_For_The_Director.md) (HROT `ui`, CE-11017 .. CE-11025; approved there as R-11009: HROT calls this side a *linked client* - it never knows what is behind the gateway).

| Id | HROT change | Why |
|---|---|---|
| H-1 | A node extension can offer an `IFrameSink` (a capability); the director picks it per job: an offered, ready external sink wins over `FilmFrameSink` unless the request says `renderer: map` | R-136 |
| H-2 | `IFrameSink` learns the job: `Begin(job: id, kind, what, fps, width, height, dir)`, `End(job, outcome)`, default no-ops | the client locks its camera, hides its UI, warms up, starts its soundtrack |
| H-3 | The sink receives the film camera of the frame (pose, vertical FOV) and the frame's film rate (sim seconds per film second) | the frame uses HROT's camera exactly; the soundtrack follows the film's rate |
| H-4 | A sink may fail a frame (the task faults with a reason); the job fails with it | no silent fallback mid-movie |
| H-5 | Measure: does the gateway load in the Replay Browser host (films from recordings)? | otherwise renders from recordings run in the editor host only |
| H-6 | The host hands the gateway each `SwitchTimeModeEvent` the master publishes, each `AdvanceFrameIntent`, the master's `TimelineEpoch` and its current scale | 3b, 3c mirror HROT's own anchors and steps instead of inferring them from samples |
| H-7 | The director's sound becomes a per-job choice (`sound: renderer` = the sink's soundtrack, `hrot` = today's mixer log) | R-137 |
| H-8 | F-H1 and F-H2 above, measured and fixed in HROT | the cluster's own slaves and HROT's docs |

### 3b. Part A - the clock: HROT's anchor, mirrored

HROT has no periodic pulse: a slave's time is a formula over the synced wall clock, re-based by every anchor. DPS carries the same:

**New topic `SimClock`** (gateway -> client; Discrete class - it changes on events, the time itself is the formula; state QoS:
reliable, transient local, keep last 1; one instance):

| Field | Meaning | HROT counterpart |
|---|---|---|
| `Mode` | `ClockModeContinuous`, `ClockModeStepped` (paused = Stepped with no steps) | `TargetMode` |
| `AnchorWallTicks` | the station's wall tick the anchor's time belongs to: HROT's `HighResUtcClock` ticks - 100 ns since 0001-01-01 UTC, the epoch and unit of .NET `DateTime.Ticks` and Unreal's `FDateTime::Ticks` | `BarrierWallTicks` |
| `AnchorSimTime` | the simulation time at `AnchorWallTicks` (in Stepped: the time to hold) | `SimTimeSnapshot` |
| `TimeScale` | sim seconds per wall second while Continuous | `TimeScale` |
| `FixedDelta` | the step size the station uses | `FixedDelta` |
| `StepSeq` | the last step's id (3c) | `FrameID` |
| `TimelineEpoch` | grows at every discontinuity (seek, live branch, load, Stop) | `MasterSyncController.TimelineEpoch` |
| `Seq` | grows with every sample | - |

Sent at every HROT anchor (pause, resume, snap, jump, boot), at every step (new `StepSeq` and `AnchorSimTime` = the step's target), and
**at a scale change** (the gateway re-anchors itself at that frame - F-H1 must not reach the client). No periodic sample.

The client's clock, **the same formula as `SlaveSyncController`**:

- Continuous: `sim(now) = AnchorSimTime + (stationNow - AnchorWallTicks) / 10^7 x TimeScale`, with `stationNow = clientNow + offset`.
- Stepped: `sim = AnchorSimTime` (held; it moves only with steps).
- A new anchor re-bases the formula; the client **eases** a small difference (under the guide's 0.25 s correction blend) and **jumps** on
  a new `TimelineEpoch`.

**New topics `ClockProbe` / `ClockEcho`** (Event class) - HROT's NTP handshake: `ClockProbe` { `ClientId`, `ClientSendTicks` },
`ClockEcho` { `ClientId`, `ClientSendTicks`, `StationReceiveTicks`, `StationTransmitTicks` }. The client probes every second, drops
RTTs over 200 ms, hard-snaps the first or a > 1 s change and otherwise steers by 10 % - HROT's own constants (`TimeConfig`).

⭐ **The probe is needed on one machine too** (measured, HROT `Fdp.Toolkits/Time/HighResUtcClock.cs`): HROT's tick is the UTC time read
**once at process start** plus a monotonic stopwatch since then - monotonic, but not the system's UTC now: it keeps the start's UTC and the
stopwatch's drift, and each process has its own start. So a client must not compare `AnchorWallTicks` with its own `UtcNow`. *(Unreal, rev 4)*
The client takes elapsed time from its monotonic clock (`FPlatformTime::Seconds`) and the offset only from the probe; its clock
`FHrotDpsClock` is already the anchor formula (fed from samples today), so it changes its feed, not its shape.

Decisions:

- D-A1 **Mirror the anchor, not invent a pulse.** Rejected: a 1 Hz pulse - HROT itself dropped it; the anchor model needs no traffic
  while nothing changes.
- D-A2 **On a pause the client freezes at once at `AnchorSimTime`** (the master froze when it announced, `:631`). Rejected: copying the
  slave's "run to the barrier, then snap back" - for a renderer that is a visible jump back of up to 200 ms x scale; the barrier exists so
  simulating slaves stop together, and a viewer simulates nothing.
- D-A3 **`EntityState.SimTime` keeps its meaning**; `Session.SimTime` / `TimeScale` stay, superseded for clock use.
- D-A4 **One `SimClock`** instead of HROT's three wire types: a viewer needs the same information, not HROT's internal command
  semantics; HROT's DTO names stay HROT's (R-135, producer-neutral).

### 3c. Part B - stepped operation in normal simulation: HROT's lockstep

**New topic `ClockStep`** (gateway -> client; Event class, keep last 1024) - HROT's `FrameOrder`: `StepSeq` (= `FrameID`), `FixedDelta`,
`TargetSimTime`, `TimeScale`, `TimelineEpoch`, `AckRequired`. Written after the step's state and events are published.

**New topic `StepAck`** (client -> gateway; Event class) - HROT's `FrameAck`: `ClientId`, `StepSeq`, `Checksum` (0 = none).

| Case | `AckRequired` | The station waits |
|---|---|---|
| Normal stepped simulation (the person or the API steps the editor) | false | no - the client presents `TargetSimTime` exactly, never extrapolates past it; a viewer never holds the simulation |
| A render job (3e) | true | yes - the director's runner waits on the frame (D-B1) |

- D-B1 **A film frame is a step** (R-137 *"those will be reused for the film taking"*): `FrameRequest` names its `StepSeq`; `FrameDone`
  acknowledges it. Rejected: a separate frame clock - two lockstep mechanisms for one concept.
- D-B2 **The client is not in HROT's expected slave set** in normal stepping. *(Unreal, rev 4, Q-2: "present the step, never hold" - a live
  viewer runs at 20-30 fps.)* The lock is for film frames only.
- D-B3 **Order within a step:** state and events first, then `ClockStep`. Live stepping: the client presents after the poll that brought
  the `ClockStep` (at worst a state one step late, unseen).
- D-B4 **A stated barrier for render jobs** *(Unreal, rev 4, Q-6: a film frame could keep a unit one step old for good)*: a `ClockStep`
  with `AckRequired` carries **`Samples`** - how many world updates the gateway wrote in that step's gather. ⭐ **Rev 6 (`2026-11-21`, the
  client's render note §2 and its answer §5):** the rev-4 rule (*"samples whose `SimTime` lies in (previous target, target]"*) is
  SUPERSEDED - `Entity`, `TkbType` and other state topics carry no `SimTime`. Now:
  - **The unit is an instance, not a sample:** a keyed state topic counts one per instance written or disposed in the step (a write and a
    dispose of one instance count once); a keyless state topic (`View`, `PlayerSlot`, `OwnUnit`, `Exercise`) one if written; ⭐ **`Session` is NOT counted and never held (T-085): it is written at once, also in a job**; an
    event topic (`Fire`, `Detonation`, `Effect`, `Impact`, `ManDowned`, `PlayerMessage`, `MoverTracks`) one per sample, never more per step
    than the topic's depth. *(Why: every state topic is keep-last-1 per instance; two writes before the reader's take arrive as one sample,
    so a sample count can come up short and the frame stalls.)*
  - **The topic set:** every gateway-written world topic; NOT `SimClock`, `ClockStep`, `ClockEcho`, `RenderJob`, `FrameRequest`,
    `GizmoFrame`, nor any client-written topic.
  - **The client counts since its last presentation** (step 0: since it sent `ReadyJobId`) and presents when its count reaches `Samples`;
    a count above it is a gateway defect (log, present); its own 10 s guard stays.
  - **Two gateway rules make that count exact:** from `RenderJob` Starting to Done it writes counted topics only in a step's gather, just
    before that step's `ClockStep` (a `Status` change at another moment waits for the next gather; a `Session` does not wait, T-085); nothing counted is written
    between `ReadyJobId` and step 0's gather (HROT does not step until the client is ready). Built with part D; its rail checks both rules
    and the instance count on a seeded random world.

### 3d. Part C - the camera, dead-reckoned like an entity

`View` gets the entity's motion fields, appended: `Velocity`, `Acceleration`, `AngularVelocity` (body frame), `FovRate`. It moves to the
**Continuous** class and is sent by the entity rule (the shared `DeadReckonedSendPolicy`, Common, R-114): when the client's prediction
would miss by more than the position or angle threshold, plus the heartbeat. The client uses **the same curve routine as for entities**
(Hermite between samples, second-order dead reckoning past the newest, 0.25 s correction blend) on **the clock of 3b**; a new `CutSeq` is
a hard cut (jump, never blend).

- D-C0 **The binding stays and wins when bound** *(Unreal, rev 4, Q-3)*: while `View` is bound to a unit (`TargetId`, `Mode`, `Distance`,
  `Side`), the client places the camera from the binding against **its own** predicted pose of that unit, so camera and unit share one
  prediction and the unit does not shake in the frame; the rates serve unbound shots (free, fixed key, director flights). In a render job
  both are exact (the barrier D-B4 gives the world of the frame, `FrameRequest` the camera).
- D-C1 The gateway derives the rates from the per-frame camera on sim time (smoothed). Later, if noisy: HROT states them (a request).
- D-C2 In a render job the frame's camera is exact (`FrameRequest`, H-3); dead reckoning is for the live view only.
- Binding at the eyes (1b): the look follows `PersonAim`'s look intent, not the body heading - the client's to-do.

### 3e. Part D - director rendering: frames

| Topic | Direction | Class | Content |
|---|---|---|---|
| `RenderClient` | client -> gateway | Discrete, player QoS with liveliness | `ClientId`, `Name`, `Ready`, `MaxWidth`, `MaxHeight`, `MaxSupersample`, `Formats` (`RenderFormatPng`), `AudioFormats` (`AudioFormatWavPcm16`, `WavFloat32`), `MaxSampleRate`, `ReadyJobId` (rev 4: the job it has warmed up for) |
| `RenderJob` | gateway -> client | Discrete, state per `JobId` | `JobId`, `ClientId`, `Kind` (Movie, Stills), `What`, `Fps`, `Width`, `Height`, `Supersample`, `Dir`, `Audio` (bool), `SampleRate`, `Channels`, `State` (Starting, Running, Done, Failed, Cancelled), `Reason` |
| `FrameRequest` | gateway -> client | Event, keep last 1024 | `JobId`, `FrameIndex`, `Kind` (`FrameKindScene`, `FrameKindSilence`, `FrameKindRepeat`), `StepSeq`, `SimTime`, `FilmRate` (sim s per film s), `Position`, `Orientation`, `FovDeg`, `Width`, `Height`, `Supersample`, `File`, `Subtitle`, `SubtitlePosition`, `SubtitleAlpha`, `Graphics` (<= 64: kind Ring / Arrow / Route / Area / Label, <= 64 world points, radius, text, colour, alpha), `LayersOn`, `LayersOff`, `Fade` (P-7) |
| `FrameDone` | client -> gateway | Event, keep last 1024 | `ClientId`, `JobId`, `FrameIndex`, `StepSeq`, `Status` (Written, Failed), `File`, `AudioSamples` (informational, rev 4), `Reason`, `RenderMs` |
| `RenderJobResult` | client -> gateway | Event | `ClientId`, `JobId`, `Status`, `TrackFile`, `TrackSamples`, `Reason` - after `RenderJob` Done, the track closed (rev 4) |

Rev 4 additions *(Unreal, rev 4, Q-4, Q-5, Q-8)*:

- **Warm-up and a per-job ready.** `RenderClient` gets `ReadyJobId`: the job the client has finished warming up for. The runner's first
  `Frame` of a job waits for it; timeouts: **180 s** from `RenderJob` Starting to `ReadyJobId` (the first frame after a rebuild hitched 28 s:
  shaders, streaming), **30 s** per frame after that.
- **Warm-up at cuts is the client's own:** after a `CutSeq` or either epoch change inside a job the client renders warm-up frames itself
  at the frame's sim time and camera, unrequested and unstepped (anti-aliasing history, texture streaming); the time shows in `RenderMs`.
- **The overlay** is drawn by the client's one HUD drawing code (`HrotDpsHud`) into the capture: (a) the UI screenshot path (proved,
  U-18m; the viewport's size, no supersampling), or (b) a scene capture into a render target with the canvas drawn onto it (supersampling,
  no global screenshot request) - (a) first, (b) when `Supersample > 1`. World-space graphics are projected through the frame's camera.
- **The render root:** one folder configured on each side (same machine today); `RenderJob.Dir` and `FrameRequest.File` are relative to
  it; the client refuses `..` and absolute paths.
- **The render client is its own process** (3f): a live IG and a render client may both be on the station; the render client is
  view-only (no player writers), the one `RenderClient` of the station (D-7).

Decisions: lockstep (= D-B1); the camera in the request (D-2); the overlay as data, drawn by the client **into the captured image** -
not as canvas HUD, which Unreal's capture omits (1b) (D-3); title cards HROT's (D-4); files in a shared render root, HROT encodes (D-5);
one render client per station (D-7); loud failure, default timeout 30 s (D-8); selection per job, auto when connected, `renderer: map`
to force (D-9). The first draft's D-6 (sound stays HROT's) is SUPERSEDED by 3f (R-137).

### 3f. Part D - the soundtrack: built by the client on simulation time

**The problem** (the owner, rev 3): a render job runs in lockstep, far slower than real time, while the client's normal audio plays
continuously on the wall clock. Recording the audio output during a job would capture minutes of stretched, repeated or missing sound for
seconds of film. ⇒ **the soundtrack must be computed from simulation time, not recorded from the speakers.**

What makes it computable: every sound has a **sim-time cause** the client already receives - an event with its `SimTime` (`Fire`,
`Detonation`, `Effect`, `Impact`, `ManDowned`, glass breaking, door actions) or a **state** with its timing (engine level and rotor spool
as start time + target + duration, `VehicleLook`; a burning man, `FlameJet`, `FireSpots`; footsteps from motion) - and the **listener** is
the film camera, known for every frame. The film's audio timeline is the frames: frame `n` lasts `1 / Fps` film seconds and covers
`FilmRate / Fps` sim seconds from its `SimTime`.

Two ways for Unreal to build it - both keyed on sim time, the choice is Unreal's (Q-7):

| | **S-1 Non-real-time mixing, frame by frame** (lean) | **S-2 A cue sheet, composed after the job** |
|---|---|---|
| How | during the job Unreal's audio is not driven by the wall clock: for each `FrameRequest` the client advances its mixer by exactly one film frame of samples (`SampleRate / Fps`, remainder carried) and appends them to the job's track. Voices start at their event's sim time placed inside the frame (`offset = (eventSimTime - frameSimTime) / FilmRate x SampleRate`), continuous sounds follow their state at the frame's sim time, the listener is the frame's camera. (Unreal's movie render path is known to offer an audio output that renders the mixer this way; whether it fits a frame-by-frame external clock is Unreal's question) | during the job the client only **logs cues**: { sound, start sim time, emitter (entity id or point), gain, loop / stop }, plus the camera per frame (it already has it). After `RenderJob` Done it renders the track offline from the log: each cue at its film time, attenuated and panned from the camera path, Doppler and the sound's travel delay on sim time (as U-17k does live) |
| Gives | Unreal's full live sound model (attenuation, reverb, MetaSounds) frame-exact | independent of the mixer's real-time loop; re-renderable (another mix, another language) without re-running the job |
| Costs | the mixer must be steppable; sounds started by gameplay code must be started by sim time | a second, offline spatialiser unless Unreal can render the log through its own mixer offline |
| Slow motion (`FilmRate` < 1) | the voices of the frame are pitched or stretched by the client's rule (Q-9) | the same rule at composition |

Common rules (either way):

1. One track per job: `Dir/<JobId>.wav`, the job's `SampleRate` and `Channels`; the client reports the track's total samples with
   `RenderJob` Done (a new `RenderJobResult` event: `JobId`, `TrackFile`, `TrackSamples`, `Status`, `Reason`); HROT checks it against `round(frames x SampleRate / Fps)` within the
   mixer's latency (rev 4): **1024 samples**, one mixer buffer (rev 6, measured by the client: 71552 against 72000; a larger miss fails the
   job with both numbers - HROT CE-11021).
2. Title card frames (`FrameKindSilence`, HROT's cards) are silence in the track.
3. A reel item boundary (`WorldEpoch` or `TimelineEpoch` change inside the job): voices in flight fade out over a short time (Q-10); the
   next item starts silent.
4. Sounds are keyed to sim time **only** - never to the wall clock, never to the client's frame count.
5. HROT muxes `frames + <JobId>.wav` with its existing ffmpeg step (H-7).

- D-F1 **The client builds the soundtrack from sim-time causes** (S-1 or S-2). Rejected: recording the live output during the job (the
  owner's objection: stepped, slower than real time); rejected: HROT's mixer log (*"the sounds in HROT are not good"*), kept only as the
  map render's sound (`sound: hrot`).
- D-F2 **S-1, through Unreal's non-real-time mixer** *(Unreal, rev 4, Q-7; engine source read, not run)*: UE 5.8 ships it
  (`NonRealtimeAudioRenderer`, `FMixerPlatformNonRealtime::RenderAudio(seconds)`); Movie Render Queue already calls it once per film frame
  with exactly `1 / fps` seconds and records the master submix to WAV (`MovieGraphDefaultAudioRenderer.cpp:176-237`). The client does the
  same per `FrameRequest`. Consequences:
  - **A render client is a separate Unreal process** started with the non-real-time device (MRQ's `-deterministicaudio`); it is silent
    live, so it is not the live IG switching mode.
  - **The audio is checked by its total at `End`**, not per frame: the mixer's latency compensation drops a head and drains a tail, so
    `FrameDone.AudioSamples` is informational; `RenderJob` Done carries the track's total samples and HROT compares it with
    `round(frames x SampleRate / Fps)`.
  - The client's sound delays move from the wall clock to sim time (`HrotShotRenderer.cpp:48` today reads real time) - the client's work.
  - Format: **48 000 Hz, stereo, PCM16** (float32 possible).
  - Slow motion (Q-9): each voice starts at its film time and plays at natural speed - S-1 gives it by itself; pitching could be a later
    per-job option. Reel item boundary (Q-10): voices fade out over **0.25 s**.
  - S-2 stays the documented fallback if the non-real-time device proves unusable in practice.
  - **As measured by the client (rev 6, render note §3-4):** the non-real-time device mixes every *spatialized* sound to zero (Unreal
    UE-381932, open) ⇒ during a job the client attenuates by distance with the air's low-pass but **does not pan** - the track is centred
    until S-2 or the client's own panner (a client item, no contract change). A voice starts in the frame that reaches its sim time, so up
    to one film frame late (33 ms at 30 fps), accepted. The Q-10 fade and slow motion are not built on the client yet.

### 3g. World readiness for EVERY load - `ClientWorld` (rev 5, `2026-11-21`)

HROT's ruling (R-11009 there, Q113-I/J): while the gateway is connected, **every** world-changing load - live, replay, from the start screen or
the director - waits in a load step until the linked client has loaded the new world (its terrain). A live viewer that never renders must load
the terrain too, so readiness is not a render-job matter: a small generic topic, written by any client that wants the station to wait for it.

- **`ClientWorld`** (client -> gateway; Discrete; player QoS with liveliness; keyed by `ClientId`): `WorldEpoch` (the `Session.WorldEpoch` the
  client is presenting or loading), `State` (`ClientWorldStateLoading`, `ClientWorldStateReady`, `ClientWorldStateFailed`), `Step` (bounded 64,
  e.g. "terrain city-battle", shown on HROT's heartbeat), `Reason` (bounded 256, on Failed), `WaitForMe` (bool: false = a passive viewer the
  station never waits for).
- HROT's load step is resolved when **every** live `ClientWorld` with `WaitForMe` reports `Ready` for the station's current `WorldEpoch` (the query is `BeginWorld` / `IsWorldReady`, section 9); a
  `Failed` fails the load with its reason; a client whose liveliness is lost stops being waited for (the load goes on without it).
- `RenderClient.ReadyJobId` stays for the render job's warm-up (3e); world readiness is `ClientWorld`'s alone.

### 3h. The round-7 contract, frozen (rev 5, `2026-11-21`)

Appended to protocol 1.0 (R-133: append-only; existing topics only gain fields at their end). Conventions as round 1-6: enumerators prefixed
with their enum's name, 0 = unknown / none, bounded strings and sequences, `ClientId` = the client's random nonzero `ulong`, simulation frame
(metres, x east, y north, z up), sim time in seconds (double), wall ticks = 100 ns since 0001-01-01 UTC (`long`).

| Topic | Dir | Rate class | QoS | Key | Fields (in order) |
|---|---|---|---|---|---|
| `SimClock` | gw -> client | Discrete | reliable, transient local, keep last 1 | - | `Mode` (`ClockMode`), `AnchorWallTicks` (long), `AnchorSimTime` (double), `TimeScale` (float), `FixedDelta` (float), `StepSeq` (long), `TimelineEpoch` (long), `Seq` (uint) |
| `ClockProbe` | client -> gw | Event | reliable, volatile, keep last 16 | `ClientId` | `ClientId` (ulong), `ClientSendTicks` (long) |
| `ClockEcho` | gw -> client | Event | reliable, volatile, keep last 16 | `ClientId` | `ClientId`, `ClientSendTicks`, `StationReceiveTicks`, `StationTransmitTicks` (long) |
| `ClockStep` | gw -> client | Event | reliable, volatile, keep last 1024 | - | `StepSeq` (long), `FixedDelta` (float), `TargetSimTime` (double), `TimeScale` (float), `TimelineEpoch` (long), `AckRequired` (bool), `Samples` (uint, the world instances and events written in the step's gather, counted as D-B4 rev 6 says; 0 = not stated, only filled when `AckRequired`) |
| `StepAck` | client -> gw | Event | reliable, volatile, keep last 16 | `ClientId` | `ClientId`, `StepSeq` (long), `Checksum` (int, 0 = none) |
| `ClientWorld` | client -> gw | Discrete | player QoS (reliable, volatile, keep last 1, AUTOMATIC liveliness, lease `DefaultLeaseMs`) | `ClientId` | `ClientId`, `WorldEpoch` (uint), `State` (`ClientWorldState`), `Step` (64), `Reason` (256), `WaitForMe` (bool) |
| `RenderClient` | client -> gw | Discrete | player QoS | `ClientId` | `ClientId`, `Name` (64), `Ready` (bool), `MaxWidth`, `MaxHeight` (int), `MaxSupersample` (byte), `Formats` (uint bits: 1 = PNG), `AudioFormats` (uint bits: 1 = WAV PCM16, 2 = WAV float32), `MaxSampleRate` (int), `ReadyJobId` (32) |
| `RenderJob` | gw -> client | Discrete | reliable, transient local, keep last 1 | `JobId` | `JobId` (32), `ClientId`, `Kind` (`RenderKind`), `What` (128), `Fps` (int), `Width`, `Height` (int), `Supersample` (byte), `Dir` (256, relative to the render root), `Audio` (bool), `SampleRate` (int), `Channels` (byte), `State` (`RenderState`), `Reason` (256) |
| `FrameRequest` | gw -> client | Event | reliable, volatile, keep last 1024 | - | `JobId` (32), `FrameIndex` (int), `Kind` (`FrameKind`), `StepSeq` (long), `SimTime` (double), `FilmRate` (float), `Position` (Vec3d), `Orientation` (Quat), `FovDeg` (float), `Width`, `Height` (int), `Supersample` (byte), `File` (256), `Subtitle` (512), `SubtitlePosition` (`SubtitlePosition`), `SubtitleAlpha` (float), `Graphics` (<= 64 `FilmGraphic`), `LayersOn`, `LayersOff` (<= 32 `LayerName` { `Name` (64) }; as built: a struct of its own, the existing `NameItem` holds 32), `Fade` (float 0..1, the dip to black over the picture; appended, P-7) |
| `FrameDone` | client -> gw | Event | reliable, volatile, keep last 1024 | - | `ClientId`, `JobId` (32), `FrameIndex` (int), `StepSeq` (long), `Status` (`FrameStatus`), `File` (256), `AudioSamples` (int, informational), `Reason` (256), `RenderMs` (float) |
| `RenderJobResult` | client -> gw | Event | reliable, volatile, keep last 16 | - | `ClientId`, `JobId` (32), `Status` (`FrameStatus`), `TrackFile` (256), `TrackSamples` (long), `Reason` (256) |
| `View` (grown) | gw -> client | **Continuous** (was Discrete) | unchanged | - | ... existing fields, then **`Velocity` (Vec3f), `Acceleration` (Vec3f), `AngularVelocity` (Vec3f, body frame), `FovRate` (float)** |

`FilmGraphic` (struct): `Kind` (`FilmGraphicKind`), `Points` (<= 64 Vec3d, world, resolved for the frame), `Radius` (float), `Text` (64),
`ColourRgb` (uint 0xRRGGBB), `Alpha` (float).

Enums: `ClockMode` { `ClockModeUnknown`, `ClockModeContinuous`, `ClockModeStepped` } · `ClientWorldState` { `ClientWorldStateUnknown`,
`ClientWorldStateLoading`, `ClientWorldStateReady`, `ClientWorldStateFailed` } · `RenderKind` { `RenderKindUnknown`, `RenderKindMovie`,
`RenderKindStills` } · `RenderState` { `RenderStateUnknown`, `RenderStateStarting`, `RenderStateRunning`, `RenderStateDone`,
`RenderStateFailed`, `RenderStateCancelled` } · `FrameKind` { `FrameKindUnknown`, `FrameKindScene`, `FrameKindSilence`, `FrameKindRepeat` (appended, P-7: the previous scene frame's picture again, slow motion past one frame per step; no image, the client advances its track one frame) } · `FrameStatus`
{ `FrameStatusUnknown`, `FrameStatusWritten`, `FrameStatusFailed` } · `SubtitlePosition` { `SubtitlePositionUnknown`, `SubtitlePositionBottom`,
`SubtitlePositionTop`, `SubtitlePositionCentre` } · `FilmGraphicKind` { `FilmGraphicKindUnknown`, `FilmGraphicKindRing`, `FilmGraphicKindArrow`,
`FilmGraphicKindRoute`, `FilmGraphicKindArea`, `FilmGraphicKindLabel` }.

**What a client may build now** (no HROT change needed, the gateway publishes it from what HROT has): `SimClock`, `ClockProbe` / `ClockEcho`,
`ClockStep` / `StepAck` in normal stepping, `View` with rates, `ClientWorld` (the gateway reads it; HROT's load step waits on it once HROT
CE-11018 lands). **What arrives with HROT's linked-client seam** (HROT CE-11018, CE-11021): `RenderClient`, `RenderJob`, `FrameRequest`,
`FrameDone`, `RenderJobResult` are in the IDL at once, so a client can build and test against a fake publisher before HROT drives them.

### 3i. Part D - filming a REVIEW: a jump is the review's step (rev 8, `2026-12-06`, R-166, T-093)

**Why.** A film or stills job from HROT's review never steps the simulation: the editor moves through the recording by SEEKS (HROT CE-11092: one seek per
film step, landed when the master's seek round completes). Measured live (`2026-12-06`, editor + this gateway + a DPS probe as render client):

| fact | measured |
|---|---|
| clock per seek | 2 `SimClock` samples: the old anchor repeated, then the landed one with **`TimelineEpoch` + 1** - exactly one epoch increment per seek, also for a seek to the same time or the same recorded frame |
| steps in a review | **0 `ClockStep`**, ever (so 3e's barrier never releases: frame 45 owned 262 steps, 0 arrived - Unreal's rerun 2) |
| world in a review, no job | one `EntityState` per MOVED unit after a seek; 20 Hz while the review plays |
| world in a review, IN a job | ⛔ **held for the whole job** (`DpsBarrier.Active`, a Need-0 frame never releases): 0 states reached the client in a 6-still job, the newest per unit at its End - every still showed the world of the job's start |
| order | the new states are gathered 0 .. 50 ms after the seek (the 50 ms gather period, no gather on an anchor): before OR after the landed anchor |
| time bases | `SimClock.AnchorSimTime` is NOT the world's sim time in a review (offsets of 1.04 s and 4.32 s seen) - never pair an anchor's time with a state's |

**Decision (R-166).** During a render job, a new `TimelineEpoch` read by the gateway is a **jump step**: the gateway gathers the world in that same frame (as for
a real step), closes the open segment and queues a `ClockStep` marked as a jump. A HROT frame on a seeking source owns the jumps since its previous frame
(HROT counts its own landed seeks, the way it counts its steps live). The barrier, the counting and the ack are 3e's, unchanged.

| item | rule |
|---|---|
| D-J1 the jump step | `ClockStep` appends **`JumpSeq`** (int64): 0 for a real step; for a jump step the gateway's own counter (+1 per jump, never reused while the host lives). A jump step carries `StepSeq` = the last real step's, the NEW `TimelineEpoch`, `TargetSimTime` = the world's sim time gathered for it (`SimClock.Of(world).TotalTime`, never the anchor's time), `FixedDelta` 0, `AckRequired` and `Samples` as any released step |
| D-J2 the frame | `FrameRequest` appends **`JumpSeq`**: the last jump step released for it (0 = none in the job). The frame is rendered once the client has presented both its `StepSeq` and its `JumpSeq` |
| D-J3 the client | on a jump step: the time window of the barrier restarts (a jump may go back) - present once you hold `Samples` world samples written since your last presentation, whatever their `SimTime`; then present the world at `TargetSimTime`, with no blend from the previous one (it is an epoch change already) |
| D-J4 only in a job | outside a render job nothing changes (no jump step is written; clients follow `SimClock` and its epoch as today) |
| D-J5 the gather | a frame that reads a new epoch gathers the world at once (as a step frame does, `DisGatewaySystem`), so the jump's states are in the segment its step closes |
| D-J6 HROT's side | `FilmFrame.Step` on a seeking host counts the host's LANDED seeks in the job (a refused seek moves no epoch and is not counted); a still owns the seeks since the previous still. HROT CE-11094 |

Rejected: frames own no steps on a review (Unreal's lean) - the world stays held for the whole job (row 4), and without a barrier a frame can beat its
states (DDS does not order across topics, Q-6). · Release the held world before every Need-0 frame - writes states no `ClockStep` counts, the client's count
breaks (`over`, G-6). · A new `StepSeq` minted for a jump - collides with HROT's frame ids, which continue after the review. · Pair by the anchor's time - the
time bases differ (row 6).

```mermaid
sequenceDiagram
    participant D as HROT director (review)
    participant H as HROT editor host
    participant G as Gateway (barrier, job active)
    participant C as Render client
    D->>H: Seek(take start)
    H-->>G: SimClock (old), SimClock (epoch+1)
    G->>G: new epoch - gather world, close segment, queue jump step J1
    D->>G: Frame 45 (Step = 1 landed seek)
    G->>C: held states of J1 (Samples n)
    G->>C: ClockStep (JumpSeq 1, AckRequired, Samples n)
    G->>C: FrameRequest 45 (StepSeq s, JumpSeq 1)
    C-->>G: StepAck, FrameDone
    D->>H: Seek(playhead + 1/60)
    H-->>G: SimClock pair (epoch+1)
    G->>G: gather, close segment, queue J2
    D->>G: Frame 46 (Step = 2)
    G->>C: states, ClockStep (JumpSeq 2), FrameRequest 46
```

The picture shows what prose hid: the review's ONE clock event per seek (the epoch) takes the place of the step, and the barrier is untouched.

### 3j. A REVIEW's clock follows the world's time (rev 9, `2026-12-26`, R-184, T-115)

**Why.** 🔒 User: *"During action review the entities in unreal fly wildly as if the dead reckoning was failing somehow when originally in live sim
were moving normally."* 3i measured it already: *"`SimClock.AnchorSimTime` is NOT the world's sim time in a review (offsets of 1.04 s and 4.32 s
seen)"*. Every state carries the WORLD's time (`EntityState.SimTime` = `SimClock.Of(world).TotalTime`, `DisGatewaySystem.cs:205`; HROT's
`GlobalTime` is recorded and restored in a review), while `SimClock` mirrors HROT's time CONTROLLER (3b). A live client computes
`sim(now)` from `SimClock` and dead-reckons each state from its `SimTime` (§3.6c) ⇒ in a review every moving entity is pushed ahead by speed ×
the offset (an aircraft at 200 m/s: ~860 m), and the offset changes at each seek. Live, the two are one clock.

```mermaid
sequenceDiagram
    participant W as HROT world (restored GlobalTime)
    participant G as HrotClockGather
    participant D as DPS SimClock
    participant U as client
    Note over G: live - anchors mirror the controller (3b, unchanged)
    W->>G: replaying - world time Tw at wall Ww, each frame
    G->>G: predicted = T0 + (Ww - W0) x scale
    alt the first replay frame, a new TimelineEpoch, or abs(predicted - Tw) > 0.1 s
        G->>D: anchor (Ww, Tw, scale = the world's own rate, epoch)
    end
    D->>U: sim(now) = Tw + elapsed x scale
    U->>U: dead reckoning from EntityState.SimTime - the same time base
```

*What the picture shows: nothing changes for a client — the formula and the fields stay; in a review the anchor's two inputs come from the clock the
states carry, so they agree by construction.*

| # | decision | rejected (one line each) |
|---|---|---|
| D-R1 | **while the node replays** (the `replaying` flag `DisGatewaySystem` already computes: `ClusterStates.IsReplaying` · `ReplayState.IsActive` · an own recording restoring), the gateway's anchor is **(wall now, the world's `TotalTime`, the world's rate)** — never the controller's time | re-stamping the states in controller time — every start time on the wire (stance, crossing, descent, smoke) is world time; HROT unifying its two clocks first — larger blast radius (a note to backend, not a blocker) |
| D-R2 | **re-anchor** on the first replay frame, on a new `TimelineEpoch` (a seek), on a pause / resume of the world's time, and whenever the predicted time drifts more than **0.1 s** from the world's | an anchor every frame — a `SimClock` stream for a discrete topic; a smaller tolerance — a restored world advances in recorded-frame steps |
| D-R3 | **the rate** = the world's own advance over wall time, measured over the last ≥ 0.25 s of frames, taken as the controller's scale when within 5 % of it, 0 when the world's time stood still | the controller's scale alone — its time is the wrong base in a review, its rate unproven (not measured at 2× / 4×) |
| D-R4 | **leaving the replay** (live again) returns to 3b's controller anchors at once (one anchor from the controller, as a late gateway does) | — |
| D-R5 | **render jobs (3e, 3i)** are unchanged: steps and jump steps keep their rules; the anchors they see are the world-based ones | — |

| proposal (approved R-184: *"yes, write it and build it"*) | |
|---|---|
| **P-1** | in a replay `SimClock` anchors to the world's time and rate (D-R1 .. D-R4) |
| **P-2** | the client guide states it: a review's `SimClock` and its states share one time base; nothing changes for the client |

**Test plan.** A world whose restored time is offset from the controller's by 4.32 s and advances at 1× / 2× / paused / seeks back: after every
frame, `sim(now)` from the published anchor minus the world's time stays within 0.1 s; a moving entity dead-reckoned from its newest state by the
guide's formula stays within speed × 0.1 s of its true position; live frames still mirror the controller exactly (3b's tests unchanged); leaving the
replay gives one controller anchor. Mutations: anchor from the controller in a replay; no re-anchor on drift; rate from the controller only.

## 4. Class diagram

```mermaid
classDiagram
    class SimClock {
        <<topic, NEW>>
        Mode AnchorWallTicks AnchorSimTime TimeScale FixedDelta StepSeq TimelineEpoch Seq
    }
    class ClockStep {
        <<topic, NEW>>
        StepSeq FixedDelta TargetSimTime TimeScale TimelineEpoch AckRequired Samples
    }
    class StepAck {
        <<topic, NEW>>
        ClientId StepSeq Checksum
    }
    class ClockProbe {
        <<topic, NEW>>
        ClientId ClientSendTicks
    }
    class ClockEcho {
        <<topic, NEW>>
        ClientId ClientSendTicks StationReceiveTicks StationTransmitTicks
    }
    class View {
        <<topic, grown>>
        pose FovDeg CutSeq
        +Velocity Acceleration AngularVelocity FovRate
    }
    class RenderJob {
        <<topic, NEW>>
        JobId Kind Fps size Dir Audio SampleRate Channels State Reason
    }
    class FrameRequest {
        <<topic, NEW>>
        JobId FrameIndex Kind StepSeq SimTime FilmRate camera File overlay
    }
    class FrameDone {
        <<topic, NEW>>
        JobId FrameIndex StepSeq Status File AudioSamples
    }
    class RenderJobResult {
        <<topic, NEW rev 4>>
        JobId Status TrackFile TrackSamples
    }
    class RenderClient {
        <<topic, NEW>>
        ClientId Name Ready limits Formats AudioFormats ReadyJobId
    }
    class DpsClockModule {
        <<NEW, dps plugin>>
        +OnAnchor(HrotClockAnchor)
        +OnStep(HrotStep)
        +OnScale(scale)
        +OnProbe(ClockProbe)
    }
    class DpsViewOutbound {
        <<exists, grown>>
        +rates and DeadReckonedSendPolicy
    }
    class DpsFrameSink {
        <<NEW, HrotHost>>
        +Frame(...) Task
        +Card(...) Task
        +Begin(job)
        +End(job)
    }
    class DpsRenderModule {
        <<NEW, dps plugin>>
        +PublishJob
        +PublishFrame
        +OnFrameDone
        +OnRenderClient
    }
    DpsClockModule ..> SimClock
    DpsClockModule ..> ClockStep
    DpsClockModule ..> ClockEcho
    DpsClockModule ..> ClockProbe
    DpsClockModule ..> StepAck
    DpsViewOutbound ..> View
    DpsFrameSink --> DpsRenderModule
    DpsRenderModule ..> RenderJob
    DpsRenderModule ..> FrameRequest
    DpsRenderModule ..> FrameDone
    DpsRenderModule ..> RenderClient
    DpsRenderModule ..> RenderJobResult
    FrameRequest --> ClockStep : same StepSeq
    FrameDone --> StepAck : acknowledges the step
```

- `DpsClockModule` is a new small module (R-003) fed by two new pivot messages from the host, `HrotClockAnchor` (a copy of HROT's
  anchor + `TimelineEpoch`) and `HrotStep` (H-6); it answers probes with the station's `HighResUtcClock`-equivalent UTC ticks.
- `DpsViewOutbound` grows the rates and reuses `DeadReckonedSendPolicy` (Common, R-114).
- `DpsFrameSink` implements HROT's `IFrameSink` in the HROT host; `DpsRenderModule` is the plugin side.

## 5. Sequence diagrams

### 5a. A client joins and keeps time (continuous)

```mermaid
sequenceDiagram
    participant U as Unreal client
    participant G as dps plugin
    participant H as HROT master clock
    U->>G: ClockProbe t0
    G-->>U: ClockEcho t0 t1 t2
    Note over U: offset from t0 t1 t2 t3, every second
    G->>U: SimClock - transient local, the last anchor
    Note over U: sim now = AnchorSimTime + elapsed x scale
    H->>G: scale 0.5, no anchor in HROT
    G->>U: SimClock re-anchored at this frame, scale 0.5
    H->>G: SnapAndPause to 120 s
    G->>U: SimClock Stepped, AnchorSimTime 120, TimelineEpoch + 1
    Note over U: jump, reset curves
```

### 5b. A pause and steps in normal simulation

```mermaid
sequenceDiagram
    participant P as person or API
    participant H as HROT master clock
    participant G as dps plugin
    participant U as Unreal client
    P->>H: pause
    H->>G: anchor Deterministic, snapshot 42.37
    G->>U: SimClock Stepped, AnchorSimTime 42.37
    Note over U: freezes at 42.37 at once
    P->>H: step
    H->>G: AdvanceFrameIntent 501, target 42.3867
    G->>U: state and events of step 501
    G->>U: ClockStep 501, AckRequired false
    Note over U: presents 42.3867 exactly
    P->>H: play
    H->>G: anchor Continuous
    G->>U: SimClock Continuous, new anchor
```

### 5c. Render a reel: frames and the soundtrack (S-1)

```mermaid
sequenceDiagram
    participant U as Unreal client
    participant G as dps plugin and DpsFrameSink
    participant R as HROT runner
    participant Q as HROT render queue
    U->>G: RenderClient Ready
    Q->>R: play reel, capture, sink external, sound renderer
    R->>G: Begin job r1
    G->>U: RenderJob r1 Starting, Audio, 48000 Hz
    Note over U: lock camera, hide UI, mixer on the job clock
    loop every film frame
        R->>R: step once
        G->>U: state, events, ClockStep n AckRequired true
        R->>G: Frame n with camera, overlay, film rate
        G->>U: FrameRequest r1 n
        U->>U: render at SimTime, write PNG
        U->>U: mix one film frame of samples on sim time
        U->>G: FrameDone r1 n, AudioSamples 1600
        G-->>R: frame n done, next step
    end
    R->>G: End r1 ok
    G->>U: RenderJob r1 Done
    Note over U: close r1.wav, mixer back on the wall clock
    Q->>Q: ffmpeg frames and r1.wav into the MP4
```

With S-2 the loop logs cues instead of mixing, and the client composes `r1.wav` after `Done` before reporting it written.

### 5d. The client goes away mid-job

```mermaid
sequenceDiagram
    participant U as Unreal client
    participant G as dps plugin and DpsFrameSink
    participant R as HROT runner
    G->>U: FrameRequest r1 412
    Note over U: process closed
    G->>G: RenderClient liveliness lost
    G-->>R: frame 412 faults, client lost
    R->>G: End r1 failed
    G->>G: RenderJob r1 Failed, client lost at frame 412
```

A timeout and a `FrameStatusFailed` take the same path. No fallback to the map inside a job.

## 6. Edge cases and error handling

| Case | Behaviour |
|---|---|
| No `ClockEcho` (lost probes) | the client keeps its last offset (0 before the first) and says so in its log |
| A client joins while Stepped | `SimClock` (transient local) gives Stepped, `AnchorSimTime`, the last `StepSeq`; it holds that time |
| A scale change while running | the gateway re-anchors at that frame (3b) - the client never sees F-H1 |
| A cluster station (later): the anchor's barrier in the future | the client freezes at `AnchorSimTime` at once (D-A2) |
| Seek, live branch, load, Stop | `TimelineEpoch` + 1: curves reset, no blend across it; `WorldEpoch` only for a world boundary |
| `ClockStep` before some of its state (cross-topic) | Q-6 |
| `StepAck` from a client that is not the job's | ignored |
| Request larger than the client's limits | the job fails before frame 0 with the limit named |
| No client ready at job start | the map renders with HROT's sound (D-9, `sound: hrot`) |
| A reel item loads the next scenario or recording (often another terrain: HROT's cluster loads it first, the client must load its level too) | epochs change inside the job; the client keeps the job and its track (3f rule 3), sets `RenderClient.Ready` false while it loads the new world and true again for the new `WorldEpoch` (T-085: `Ready` no longer gates `CanFilm` or `BeginJob`, only the job's warm-up and this linked load gate the world); HROT's cluster load phase waits for that in a linked-client load step on the station node (HROT `LinkedClientLoadStep`, beside its 3-D map step) (per node, like the filming node's 3-D map; HROT Q113-I), so the node is not play-ready and no frame request goes to a client still loading |
| Audio total differs from frames x samples per frame | HROT fails the job with both numbers |
| Path outside the render root | the gateway never writes one; the client refuses it |

## 7. Test plan

Gateway side (xUnit, `ManualClock`, an in-process fake client; properties checked after every operation where possible):

- **Clock equivalence (property):** over a seeded random sequence of play, pause, step, scale, snap and jump on a fake
  `MasterSyncController`-shaped clock, a client model fed only `SimClock` computes **the same sim time as HROT's `SlaveSyncController`
  formula** at every probe instant (Continuous: within one tick; Stepped: exactly), and jumps exactly once per `TimelineEpoch` change.
- **Scale re-anchor:** a scale change while running produces one `SimClock` whose formula is continuous at that instant.
- **Handshake:** a fake client with a known offset computes it within tick resolution; RTT > 200 ms is dropped.
- **Steps:** every HROT step gives one `ClockStep` after its state in the same gather; `StepSeq` grows within an epoch; `AckRequired`
  only inside a render job.
- **View rates:** a camera on a known path (straight, turn, orbit) is predicted within the thresholds between samples; a `CutSeq` is
  never blended; a steady move needs fewer samples than today.
- **Render lockstep (property):** over a seeded job with random answer delays, every `Frame` gives exactly one `FrameRequest`, its task
  completes exactly on its own `FrameDone`, indices 0..N-1 without gaps, `StepSeq` equals the step's.
- **Audio accounting:** the reported total equals `round(N x SampleRate / Fps)` within the stated latency tolerance; outside it the job
  fails with both numbers.
- **Barrier (property):** for a seeded random step, `ClockStep.Samples` equals the number of world samples the fake transport saw written
  in that gather, and a fake client that withholds one sample never presents the step.
- **Warm-up:** the first frame waits for `ReadyJobId`; 180 s then fails with the reason; later frames use 30 s.
- **Failures:** timeout, `FrameStatusFailed`, liveliness lost - each faults the pending frame with its reason.
- **Contract rules:** the new topics in the committed IDL, enumerators prefixed, 0 = unknown, rate classes stated, no producer names.
- **Live check:** the reference client gets `--clock` (prints its sim time against `EntityState.SimTime` while the editor runs, pauses,
  steps and changes speed) and `--render <dir>` (flat images and a tone per `Fire` event placed by sim time); one take rendered through it
  from the HROT editor; the MP4 has the expected frame count and audio length, and the tones land on the shots' frames.

HROT side: in HROT's design for H-1 .. H-8.

## 8. Proposals, and the Unreal session's answers (rev 4)

| | Proposal | Unreal (rev 4) | Status |
|---|---|---|---|
| P-1 | `SimClock` mirroring HROT's anchor + `ClockProbe` / `ClockEcho` (3b) | yes; state the tick epoch | folded (3b) - awaits the owner |
| P-2 | `ClockStep` / `StepAck`; no wait in normal stepping, a wait in render jobs (3c) | yes; plus the per-step `Samples` barrier for render jobs | folded (D-B4) - awaits the owner |
| P-3 | `View` with rates, Continuous, by the entity rule; cuts jump (3d) | yes, keeping the binding fields | folded (D-C0) - awaits the owner |
| P-4 | The render topics, a film frame = an acknowledged step (3e) | yes; a warm-up timeout apart from the frame timeout, a per-job ready | folded (3e rev 4) - awaits the owner |
| P-5 | The soundtrack built on sim time (3f) | S-1 through the engine's non-real-time mixer, on a client started for rendering; checked by its total at the end | folded (D-F2) - awaits the owner |
| P-6 | HROT requests H-1 .. H-8 as one prompt to the HROT session | yes | after the owner's approval |
| P-7 | *(rev 7, 2026-11-21 - HROT's film contract as built, CE-11018)* append `FrameKindRepeat` to `FrameKind` (slow motion past one frame per step repeats the last scene: no image, the client advances its track one frame) and `FrameRequest.Fade` (float 0..1, the dip to black over the picture); the camera arrives as forward + up and the gateway converts it to the wire's `Orientation` | - | ✅ approved (R-142) |
| P-8 | *(rev 8, 2026-11-22 - user: "yes add live fade and subtitles too")* append to `View`: `Fade` (float 0..1, the director's dip to black), `Subtitle` (string 512), `SubtitlePosition` (`SubtitlePosition`), `SubtitleAlpha` (float) - the live director's picture as the render path's `FrameRequest` already carries it; from HROT's `CameraSuggestion` (CE-11035). Sent when the fade or the alpha moves by more than 0.02, reaches 0 or 1, or the text changes (in addition to the camera's own send rule); the text is read from HROT only on a new caption serial | - | ✅ approved (R-150) |

| | Question | Answer *(Unreal, rev 4)* |
|---|---|---|
| Q-1 | clock as the slave formula; same machine? | yes; one PC today; client elapsed time from its monotonic clock, the offset from the probe (needed even locally, 3b) |
| Q-2 | "wait for the renderer" outside films? | no - present the step, never hold |
| Q-3 | rates, or binding + pose? | both: the binding for bound shots (placed from the client's own prediction of the unit), rates for unbound |
| Q-4 | frame time, timeout, warm-up | a live high-res shot 0.5-1 s; 30 s per frame, 180 s for the job's warm-up; warm-up frames after every cut, by the client |
| Q-5 | overlay in the captured image? | yes: the UI-screenshot path first, a render-target capture when supersampling |
| Q-6 | barrier? | live: not needed; render jobs: `Samples` per step (D-B4) |
| Q-7 | S-1 or S-2? | S-1 via the non-real-time mixer (as Movie Render Queue does), a separate render process; 48 kHz stereo PCM16; total checked at the end |
| Q-8 | render root | same machine, a local folder; relative paths only |
| Q-9 | slow motion | normal speed from the onset |
| Q-10 | fade at a reel boundary | 0.25 s |

**Client-side work it implies** (HROT `unreal-ig`, not the gateway's): `FHrotDpsClock` fed from `SimClock` and the probe, a job clock in
render jobs; sound delays on sim time; read `View`, bound cameras from the client's own prediction; a render mode (fixed step, UI hidden,
warm-up at cuts, the overlay in the capture, PNG, `FrameDone`); a render process with the non-real-time mixer recording `<JobId>.wav`.

## 9. As-built notes

### Parts A-C and 3g as built (T-045, 2026-11-21)

Built: the clock (3b), normal stepping (3c), the camera's rates (3d) and `ClientWorld` readiness (3g). **Not built:** the render topics (`RenderClient`, `RenderJob`, `FrameRequest`, `FrameDone`,
`RenderJobResult`, `StepAck` with `AckRequired`) - they stay contract only. Tests: `DpsClockTests` (HrotHost.Tests: HROT's real `MasterSyncController`; Plugin.DdsPlayer.Tests: topics, echo, gate), `DpsRoundThreeTests` (view rates).

| Piece | As built |
|---|---|
| Host (`HrotClockGather`, HrotHost) | Reads HROT's bus events read-only (`SwitchTimeModeEvent`, `AdvanceFrameIntent`) and the node's `ITimeController`; `HrotServices` got `EventBus`, `TimeController`, `WallTicks` (`HighResUtcClock.GetTicks`), all passed from the context in `GatewayCapability.ServicesFrom` (a rail checks it). Anchors go to the pivot as `HrotClockAnchor` at once; steps as `HrotStep`, **after** the frame's world gather (the host forces a gather in a frame that carries a step, so the state of the frame precedes it - D-B3). No DTO of HROT's wire is used (R-134) |
| Anchors | Several events in one frame: the last one. A gateway that starts late (a world boundary rebuilds it) anchors from the controller's state. **F-H1:** a running clock whose scale changed gets one new anchor from the controller's own `(TotalWallTicks, TotalTime)` pair - deviation from "AnchorWallTicks = now": the pair belongs to the controller's last update, so the client's formula is exact from then on; the station's `now` is used only when the controller's wall ticks are not the real clock's (after stepping they are synthetic: more than 2 s off) |
| Plugin (`DpsClockModule`) | `HrotClockAnchor` -> `SimClock` (growing `Seq`); `HrotStep` -> `SimClock` (Stepped, at the target) then `ClockStep` (`AckRequired` false, `Samples` 0) |
| ⭐ ClockEcho timing | **Answered on a thread of its own** (`DpsClockEcho`): CycloneDDS.NET has `DdsWaitSet`; the thread blocks on the probe reader, stamps `StationReceiveTicks` when the wait returns, writes the echo with `StationTransmitTicks` stamped just before. It touches only the probe reader and the echo writer, so the host frame never delays it. Measured in-process: the recovered offset is within 1 ms of a known 3 s with the host frame never ticked, and stays within 1 ms with a 30 ms delay between the wake and the take (stamping after that delay fails the test by ~15 ms). Deviation from the class diagram: not a method of `DpsClockModule` (the engine's tick would add the frame to the outbound leg). The host's clock reaches the plugin as `SideBinding.StationTicks` (additive) so anchors and echoes are on one clock |
| Tick arithmetic | `DpsClockFormula.SecondsSince` subtracts the `long` ticks first; a rail fails with the double subtraction (ticks ~6.4e17, a double resolves 128 ticks there) |
| View rates (`DpsViewOutbound`) | Rates from the last 4 samples on **simulation** time (velocity of the newest pair moved to the newest sample by the trend of the pairs; angular velocity of the newest pair in the camera's frame from the relative rotation; FOV rate), reset at a cut and whenever simulation time does not advance. Send rule: the shared `DeadReckonedSendPolicy` (Common, R-114): the held model is predicted with the DIS RVW predictor (velocity and acceleration in the world axes, angular velocity in the body axes), the position and angle thresholds and the heartbeat as for entities; plus a changed distance or side, and a field of view off its prediction by more than 0.1 degrees. A cut always sends. A straight flight at 5 m/s for 10 s: 3 samples (the old rule sent one per frame, 600); a 0.5 rad/s orbit of radius 10 m: 19; a constant turn: 2 |
| ClientWorld (3g) | **Supersedes any `ReadyFor(epoch)` wording.** Two calls on `IClientWorldGate` (Gateway.HrotDis, the plugin's host service implements it; the host reaches it as `GatewayCapability.ClientWorldGate`, HROT's linked client forwards to it in HROT CE-11026): `BeginWorld(Guid loadId)` at the load's commit forces a new `Session.WorldEpoch` (bumped even when the gateway saw no boundary, published on the next frame, remembered against the id); `IsWorldReady(loadId, out failure, out step)` is false until that epoch is published (the race: a poll right after the commit read the old world as ready), then true when every live `WaitForMe` client is Ready for it (true at once with none; an unknown id is true); `failure` = the first Failed reason for the epoch, `step` = the first Loading client's step. A client is dropped when its writer's liveliness is lost or its instance goes away. The table lives in the host service, so it survives a world boundary |
| Known limits | A boundary that follows `BeginWorld` is a bump of its own (the clients see two epochs; the second load is cheap for a client that holds the world). ⭐ It cannot hang the load: `IsWorldReady` evaluates the clients against the NEWEST published epoch once that is at least the load's own (review fix, `2026-11-21`; rail `A_world_boundary_after_BeginWorld_is_waited_for_on_the_newest_epoch_and_never_deadlocks`) - ready for a newer world than asked is ready for the world now shown. ~~A client whose writer dies exactly while a boundary rebuilds the runtime (the new reader sees no liveliness event for it) stays in the table until it is removed by its instance or the host ends.~~ ⭐ CLOSED by T-097 (2026-12-13, section 9 "T-097 as built"): the table is reconciled against the seat reader's live-writer COUNT, so a client that died while no reader existed, or whose loss event never arrived, is dropped ~6 s after the new reader exists. The step's own world state is simulated in the frame after the controller's update, so a client may read it one step later than its `ClockStep` (as 3c's D-B3 already allows) |

### Part D as built (T-050, 2026-11-21)

Built: the gateway as HROT's linked client for the film (HROT CE-11018, `ILinkedClient.CanFilm` / `BeginFilm` / `Frame` / `EndFilm`), the render topics, the D-B4 rev 6 barrier, P-7 (`FrameKindRepeat`, `FrameRequest.Fade`, appended; IDL regenerated), `dps.renderSeat` and `dps.renderRoot`. Tests: `DpsRenderTests` (Plugin.DdsPlayer.Tests: a fake render client over real DDS), `DpsRenderHostTests` (HrotHost.Tests: HROT's real `MasterSyncController`, the linked client, the capability), `DpsTopicTests` (contract).

```mermaid
flowchart LR
    subgraph HROT["HROT node (HrotHost)"]
        D[director: RoutingFrameSink] -->|"BeginFilm / Frame / EndFilm"| L["DpsLinkedClient - name dps"]
        CAP[GatewayCapability] -->|"Offer / Withdraw"| REG[LinkedClients]
        D -.->|"reads Current, CanFilm"| REG
        CAP --> L
        CG[HrotClockGather] -->|"HrotStep"| M
    end
    L -->|"IRenderGate: neutral specs"| S
    subgraph PLUGIN["dps plugin"]
        S["DpsRenderService - host lifetime, one job"] --> B["DpsBarrier - holds counted writes, queues steps"]
        M[DpsClockModule] -->|"ClockStep via DpsStepGate"| B
        S --> E["DpsRenderEndpoint - render seat, per runtime"]
        B --> CH["DpsChannel: held in a job"]
        E -->|"RenderJob, FrameRequest"| U[render client]
        U -->|"RenderClient, FrameDone, RenderJobResult"| E
        CH -->|"world topics, counted"| U
    end
```

*What the picture shows that the prose hides:* the film state is a **host-lifetime service**, not an engine module - a world boundary rebuilds the runtime (and its endpoint), the service keeps the clients and the job and the new endpoint attaches; the **clock module is unchanged** - its `ClockStep` goes through a gate that queues it while a job runs, and the barrier writes it later with `AckRequired` and `Samples`.

| Piece | As built |
|---|---|
| `DpsLinkedClient` (HrotHost, `Name` "dps") | One class implementing `ILinkedClient`. World members forward to `IClientWorldGate`, film members to `IRenderGate` (both reached through the plugin's host service, `GatewayCapability.ClientWorldGate` / `RenderGate`): neutral records (`RenderJobSpec`, `RenderFrameSpec`, `RenderTrackSpec`, in `Gateway.HrotDis`), so the gateway layer names no HROT type. Offered on `context.LinkedClients` in `PopulateSystems` **only when the dps side runs**, withdrawn in `Dispose` (a client another capability offered since is left alone). Rails: `The_capability_offers_its_client...`, `Teardown_leaves_a_client...` |
| `DpsRenderService` (plugin, host lifetime) | The three gate calls queue a command and return a task (any thread); everything is done, and every task completed (`RunContinuationsAsynchronously`), on the pump. Wall time is an injected `IClock` (`DdsPlayerPlugin.WallClock`, a `StopwatchClock`; `ManualClock` in tests). `CanFilm` = a `RenderClient` alive (sample and liveliness); ⭐ T-085: `Ready` is read and stored but no longer required (it was: "its world ready"). `BeginJob` faults at once on a misfit, naming the limit (width, height, supersample, no PNG bit, audio asked and `AudioFormats` 0, no `dps.renderRoot`, a folder outside it); else writes `RenderJob` Starting and completes on `ReadyJobId` (then `Running`), faults after 180 s, on lost liveliness or a `RenderJobResult` Failed. `Frame` faults on `FrameDone` Failed (its reason), after 30 s, on lost liveliness; an out-of-order index is refused. `EndJob` writes Done / Failed / Cancelled; for an Ok job with the client's audio it awaits `RenderJobResult` (30 s) and returns the track as a **full path under the render root**; a Failed or Stopped job returns null at once (no point awaiting a track) |
| `DpsRenderEndpoint` (per runtime, render seat) | Reads `RenderClient` (liveliness listener), `FrameDone`, `RenderJobResult`; writes `RenderJob`, `FrameRequest` on the render seat's participant (D-12). A new endpoint after a world boundary re-writes the job's state and the frames that waited go out |
| `DpsBarrier` + held `DpsChannel` | D-B4 rev 6, exactly: from `RenderJob` Starting to its end every world channel (28 topics) and every seat's `PlayerSlot` / `OwnUnit` holds its writes in **segments** (a queued step closes the open one); keyed state instances coalesce within a segment, an event topic keeps the newest `depth` samples (what a reader holds); only the **render seat's** slot and unit are counted (D-12). Counted per flush: distinct instances of keyed topics (a write and a dispose count once), one for a keyless topic, one per event. Not held, not counted: `SimClock`, `ClockStep`, `GizmoFrame`. Outside a job one field read and 0 bytes (rail `Outside_a_job_a_frame_costs_the_render_machinery_zero_bytes`) |
| Camera | `Orientation` = the rotation taking the body's +x to `Camera.Forward` and +z to `Camera.Up` (up made orthogonal; a degenerate pair falls back to the world's up), `System.Numerics` row-vector matrix to quaternion; rail round-trips 400 random frames within 1e-5 |
| Fields | `File` and `Dir` relative to `dps.renderRoot` with `/`; `JobId` = the `Guid` in `N` format (32 characters); `RenderJob.SampleRate` 48000 (capped by `MaxSampleRate`), `Channels` 2; a frame with no size (HROT sends 0 for Repeat and Silence) carries the job's |

**Findings and deviations**

- **StepSeq pairing, measured (the brief's open question).** HROT's `FilmFrame.Step` is the director's own count of steps issued **in the reel item** (`DirectorRunner._issued`: reset to 0 at an item's start, re-seeded `round(Rel / StepSeconds)` after a seek, +1 in `StepOnce`, read into the frame's context at `Capture`), **not** `AdvanceFrameIntent.FrameID`, which is the time controller's own frame number, consecutive per step and continuing from the editor's frame count (rail: after a snap to frame 4000 the clock's steps are 4001 .. 4003 while the director's are 1 .. 3). So a frame cannot name its `ClockStep` by number. **Pairing by order:** a frame owns as many steps as the director's count grew since its previous frame (none for a job's first frame and after a count that goes backwards - a new item); the gateway releases exactly those (flushing their gathers), writes their `ClockStep`s (all `AckRequired`, the last with `Samples`) and then the `FrameRequest` with the last one's `StepSeq`. A frame that owns none gets **no new `ClockStep`**: frame 0 is captured before the director's first step, and a Repeat / Silence frame sits on the step of its scene; its `StepSeq` is the last released (0 before any). A step that arrives while a frame is being rendered waits for the next frame (the director issues the next step in the tick it asks for a frame, one in flight), so nothing counted is written between a `ClockStep` and its `FrameDone`; a frame whose steps have not yet reached the gateway waits for them (30 s, then faults).
- **`Samples` is set by the barrier at release, not by `DpsClockModule`** (the brief said the module): the module cannot know when the director will release a step; it is unchanged. The count sits on the last step of a release, the earlier ones carry 0 (client: not stated, present at once).
- **`FilmGraphic.Colour` is 0xRRGGBB** in HROT's director (`GraphicSpec.DefaultColour` = `0xFFD23C`, opacity in the separate `Alpha`) although the record's comment says `0xRRGGBBAA`; the gateway masks to 24 bits and sends `Alpha` as is. To confirm with the HROT session.
- **Hold across a world boundary:** held writes of the dying runtime are lost with it (the new runtime republishes the world, uncounted); a frame sent after the boundary relies on HROT's load step having waited for the client's `ClientWorld`.
- `StepAck` is not read: in a job `FrameDone` acknowledges the step (the gateway does not wait for a step without a frame).
- Not done here: a live run (HROT editor, a real director, the Unreal render client) - the rails use HROT's real controller and a fake client over real DDS, not HROT's director.

**Findings from the Unreal lane's live run (note [NOTE-2026-11-21-Unreal-Live-Linked-Load](../clients/NOTE-2026-11-21-Unreal-Live-Linked-Load.md) section 2), fixed in T-050**

- **B: no load waited, a `Failed` did not fail the load.** The gateway never offered itself on HROT's `context.LinkedClients`, so HROT's linked-client load step found none and resolved at once. Fixed by the offer in `GatewayCapability.PopulateSystems` (above). Rails prove it in the real composition: `ExtensionTests.The_capability_the_extension_creates_offers_itself_on_the_nodes_linked_clients...` (configuration file -> `GatewayExtension.CreateCapability` -> `PopulateSystems` -> the registry holds a `DpsLinkedClient` named "dps"; withdrawn at `Dispose`), and `DpsRenderHostTests` (world calls reach the gate). Mutation (withdraw skipped) caught; an offer that is never made is caught by the same rails (`registry.Current` is null before composition and asserted after).
- **A: the first `Session` of a new `WorldEpoch` named no terrain** (T-048 bug): the host enqueued the `HrotSession` before the terrain gather, so the first `Session` of a runtime carried an empty terrain and a second one followed. **Rule now: a `Session` of an epoch is never written before the runtime knows the terrain; an empty `Terrain` means "no terrain".** (1) `DisGatewaySystem` gathers the terrain **before** it publishes the session in every frame (the terrain message precedes the session in the engine's queue, so the very first `Session` of a runtime already names it). (2) A forced epoch (`BeginWorld`) is announced **one frame after it was taken** (`DpsTransport.Pump`): the host's terrain gather of the load reaches the plugin in that frame's tick; a `Session` the tick writes meanwhile (a changed terrain) already carries the epoch and the late rewrite is skipped. Cost: a forced epoch is published one frame later than in T-045. Rails (`HrotHost.Tests.DpsClockTests`): `The_first_session_of_a_runtime_already_names_the_resident_terrain...` (first frame and world boundary: every sample of the epoch names it), `With_no_terrain_resident_every_session_of_the_epoch_says_so...`, `A_forced_epoch_after_a_load_publishes_its_first_session_with_the_terrain...` (a changed and an unchanged terrain). Mutation: session published before the terrain gather - caught by the first rail.

### T-085: Session never held, Ready no longer gates filming (2026-11-26)

Found when Unreal's render client ran HROT's real director ([NOTE-2026-11-27-Unreal-Director-Film-Through-Client.md](../clients/NOTE-2026-11-27-Unreal-Director-Film-Through-Client.md) G-1, G-3). Supersedes the 3c rev-6 wording that counted `Session`.
- **G-1, deadlock:** the barrier held `Session` like every counted topic. A scenario loaded inside a job writes a new world's `Session` (new `WorldEpoch`, the terrain); HROT does not step until the client reports `ClientWorld` Ready for that epoch (3g), and the client cannot report it before it sees that `Session` - until HROT's 30 s stall check failed the item. **Now `Session` has no hold in `DpsTransport`: written at once, also in a job, and not counted in `ClockStep.Samples`** (the forced-epoch resend in `Pump` goes through the same channel and is released the same way). The other held topics keep D-B4 exactly; `ClientWorld` is client -> gateway and was never held.
- **G-3, silent fallback to HROT's map:** `CanFilm` and the misfit check required `RenderClient.Ready`, which is false while the client has no world (its start level, a world loading), so `RoutingFrameSink` (reads `CanFilm` once at the job's start) sent the first job to HROT's own map. **Now `CanFilm` = a client alive; `Misfit` no longer refuses on `!Ready`** (size, supersample, formats, audio and `renderRoot` limits stay). `Ready` is still read and stored (the contract and IDL are unchanged). The world is gated by the job's warm-up (`ReadyJobId`, 180 s) and HROT's linked load (3g).
- **Rails** (`DpsRenderTests`): `A_world_boundary_in_a_job_reaches_the_client_as_a_Session_at_once_without_any_ClockStep_and_is_not_counted_in_Samples`; the seeded Samples rail no longer counts `Session`; `..._and_a_client_that_is_not_ready_films_T085` (not-ready client: `CanFilm` true, `BeginJob` succeeds); the lost-liveliness rails keep `CanFilm` false. Mutations: re-hold `Session` fails the first two; re-require `Ready` (in `Refresh` or in `Misfit`) fails the third.

### T-086: render clients known for the host's life; a frame in flight survives a world boundary (2026-11-27)

Found by the director rerun ([NOTE-2026-11-27-Unreal-Director-Rerun.md](../clients/NOTE-2026-11-27-Unreal-Director-Rerun.md) G-4, G-5).
- **G-4, no client before the first world:** `RenderClient` was read only by the per-runtime `DpsRenderEndpoint`, so before a world `_clients` was empty and `CanFilm` false (the first `frames: auto` job went to HROT's map). `Detach` never cleared `_clients` (the clients survived a boundary), but nothing watched their liveliness while no endpoint existed. **Chosen: a host-lifetime `DpsRenderClientWatcher`** - a participant of its own on the render seat's partition (`<base>` or `<base>-<renderSeat>`), owned by `DpsRenderService`, pumped by `DpsHostService.Pump` (also while idle), feeding the same idempotent `OnClient` / `OnClientGone` / `OnClientLost` as the endpoint. The base partition is `dps.partition` or, when empty, the node's default, which the host now passes in `PluginHostContext.StationPartition` (`station-<site>-<application>`); with neither known there is no watcher and the old behaviour remains. `CanFilm` therefore holds with no world and across boundaries, and a client that goes away while no endpoint exists is dropped by the watcher's liveliness. *Rejected:* keeping the last known clients across `Detach` - it cannot help before the first world and cannot notice a client that vanishes between runtimes. A job begun with no world is accepted (not faulted); its `RenderJob` Starting is written when the first runtime attaches (`Attach` rewrites the job), and the 180 s warm-up runs from `Begin`.
- **G-5, outstanding frame lost at the rebuild:** `Attach` rewrote the job but `Advance` sends only queued frames, so a frame already written (or whose `FrameDone` was lost with the old reader) waited out 30 s. **Now `Attach` during a job writes the outstanding frame's `FrameRequest` again on the new endpoint - an exact repeat (same `JobId`, `FrameIndex`, `StepSeq`, camera, file) - and restarts its 30 s deadline.** A `FrameDone` for it on either endpoint completes it once; a duplicate or late `FrameDone` (index not the outstanding one) is ignored. **Client rule: a repeated (`JobId`, `FrameIndex`) is answered with `FrameDone` from the frame already presented, without rendering again.**
- **Rails** (`DpsRenderTests`): `An_announced_client_can_film_before_any_world_exists_and_is_dropped_...`, `CanFilm_holds_across_a_world_boundary_and_a_client_lost_between_two_runtimes_is_dropped`, `A_job_begun_with_no_world_loaded_goes_to_the_client_when_the_first_runtime_attaches`, `A_frame_outstanding_across_a_world_boundary_is_repeated_once_exactly_...`. Mutations: no watcher fails the first three; no re-send and no deadline restart each fail the fourth.

### T-093: a jump is the review's step (D-J1..D-J6 built, 2026-12-06)

Built as section 3i says; the protocol gets `int64 JumpSeq` appended to `ClockStep` and `FrameRequest` (R-133, append-only; protocol Minor unchanged).

| Piece | Where |
|---|---|
| `HrotClockGather` notes a grown controller `TimelineEpoch` (increase only, baseline seen first) and `DisGatewaySystem` forces the world gather that frame, in or out of a job (D-J5) | `HrotClockGather.cs`, `DisGatewaySystem.cs` |
| after the gather the host sends `HrotJump(TimelineEpoch, SimTime = the world's SimClock.TotalTime of that gather, TimeScale)` | `HrotMessages.cs` (ignored by the HROT-DIS profile) |
| `DpsClockModule.OnJump` -> dedicated port `dps.ClockJump` -> `DpsJumpGate` -> `DpsRenderService.OnJump` | `DpsClockModule.cs`, `DpsPorts.cs`, `DpsTransport.cs`, `DpsRenderService.cs` |
| `OnJump` acts only while `DpsBarrier.Active`: `JumpSeq = ++_jumpSeq`, `StepSeq` = last real step's, `FixedDelta` 0, queued through the same `OnStepQueued` path; outside a job nothing is written and no number is used | `DpsRenderService.cs` |
| `FrameRequest.JumpSeq = Barrier.LastReleasedJumpSeq` (0 = none); release counts a jump like a step | `DpsBarrier.cs`, `DpsRenderService.TryBuild` |

Deviations, all argued by the tests:

- The JumpSeq counter lives in the host-lifetime `DpsRenderService`, not in the gateway runtime, so a world-boundary runtime rebuild never reuses a number (D-J1 "while the host lives").
- Port instead of reusing the step gate: a jump must not touch the step counters of a real step; `DpsStepGate` calls `NoteRealStep` so a jump carries the last real StepSeq.
- A job's `PrevStep` starts at 0 (was -1) and a frame's need is `Step - PrevStep` (0 if the step went back): the first still after k seeks owns k jumps and is sent after exactly k jump steps.
- Time bases: `AnchorSimTime` and `EntityState.SimTime` differ in a review (measured offsets 1.04 s / 4.32 s), so `TargetSimTime` is the world's time of the gather, never the anchor's.
- No change to `DpsClient` or the fake barrier: neither implements the barrier; `FakeRenderClient` only records `EntityState` samples (`States`) for the scenario test.
- Client guide: `ClockStep` and `FrameRequest` rows carry `JumpSeq` and D-J3.

Tests (extend `DpsRenderHostTests`): one jump step per new epoch in a job; Samples = states received for it; no counted write between a ClockStep and its FrameDone; a frame owning k jumps follows exactly k jump steps; the old-epoch anchor of a pair yields none; outside a job none; a stills-like job over 3 seeks moves the world in the client's view every frame.

### §3j as built (T-115, R-184, 2026-12-26)

Built: `HrotClockGather.Read(inbound, replaying, worldSimTime)` owns the anchor; `DisGatewaySystem` only passes the `replaying` flag and `SimClock.Of(world).TotalTime`.

| design said | as built |
|---|---|
| D-R2: re-anchor on the first replay frame, a new epoch, a pause / resume, a drift over 0.1 s | as said; a world time that stays unchanged for 0.15 s is a pause (a recording's frames can leave a shorter gap), a seek while paused keeps rate 0; a world time that goes back or jumps more than 1 s without an epoch restarts the rate window |
| D-R3: rate over the last >= 0.25 s, snapped to the controller's scale within 5 % | as said (a window of 0.25 to 0.5 s of wall time). Before the window has measured, the controller's scale is used (1 if 0): the drift rule keeps the clock within 0.1 s meanwhile |
| D-R1 | the controller's `SwitchTimeModeEvent` anchors are not forwarded in a replay; the anchor is always `ClockModeContinuous` (a paused review is rate 0, not Stepped) |
| D-R4 | leaving the replay sends one controller anchor (or the event anchor of that frame), then 3b as before |
| D-R5 | steps and jump steps unchanged |

Tests (`DpsClockTests` in `HrotHost.Tests`): a review offset by 4.32 s through 1x, 2x, pause, resume, seek and seek while paused; seeded random reviews with a recording's frame steps; one controller anchor on leaving; 0 B steady. The invariant (clock within 0.1 s, a 200 m/s entity dead-reckoned within 20 m) is checked after every frame. Mutations red: anchor from the controller in a replay, no drift re-anchor, rate from the controller only, no pause detection, no anchor on leaving.

### P-8 as built: the director's fade and subtitle on the live View (T-067, 2026-11-22)

HROT pin moved from `e2b43ab4c` to `a36176252`. Sources there: `CameraSuggestion` (`Fade`, `CaptionSerial`, `CaptionPosition`, `CaptionAlpha`) and the `FilmCaption` managed singleton (`Hrot/Engine/Hrot.Core/Components/Map/CameraSuggestion.cs`). Contract and IDL unchanged.

| # | as built |
|---|---|
| 1 | `HrotView` gained trailing optional `Fade`, `Subtitle`, `SubtitlePosition` (HROT's number; 255 = none stated), `SubtitleAlpha`. `HrotCameraViewSource` fills them only for the Director source (fade and alpha clamped 0..1); every other source sends 0, "", 255, 0 and never reads the text. |
| 2 | The text is read from `FilmCaption` only when `CaptionSerial` changes (cached with its serial; reset when the world object changes; `TextReads` counts, a rail pins it). Also cached by value now: the take name, and the Source / Mode strings (an enum `ToString` allocates 24 B per call), so a steady read is 0 B (rail). |
| 3 | `DpsViewOutbound` maps and bounds (text 512, clamp 0..1) and adds to the send rule: fade or alpha moved by more than 0.02 since the last SENT value, or reached 0 / 1, or the text or place changed. Place mapping (rail): HROT 0 bottom, 1 top, 2 middle -> contract Bottom (1), Top (2), Centre (3); anything else Unknown (0). |
| 4 | Known limit: a world replaced by another with the same repository object and the same caption serial would show the old cached text until the serial moves. |

Mutations (each reddened the named tests, then restored): text re-read every frame -> `The_subtitle_text_follows_the_caption_serial...`; fade dropped (host) -> `The_fade_and_the_alpha_follow...`; fade dropped (DPS) and fade not sent on change -> `Fade_subtitle_place...`, `A_fade_or_an_alpha_is_sent_again...`; place mapping swapped -> `The_subtitle_place_maps...`.

**As built — G-6 (T-092, `2026-12-05`).** ⚠ **CORRECTED the same day:** Unreal's +1 per frame was THEIR client counting `Session` (the guide says it is not
counted; fixed in their `IsWorldTopic`, rail `Hrot.Dps.RenderCount`, B then `over 0`). The change below is still right for its own case, found while
looking: a frame that releases several gathers (D-B4 rev 6) wrote a state instance written in two of them twice and counted it once. `DpsChannel.Flush` now writes only the newest entry of each keyed or keyless
instance among the released gathers (a state topic means its newest value; within one gather `Hold` already replaced it), so the client receives exactly
`Samples`. Events are unchanged (one per sample).

### T-097 as built: a gone client leaves the readiness table (2026-12-13, found live by the Unreal client: a load waited for ever for a closed client; a new client's Ready did not help; "ready" with no client running)

- **Measured** (real DDS, a client in its own process, `kill -9`): with the player QoS (AUTOMATIC liveliness, lease `DefaultLeaseMs` 2 s) the gateway drops the client in **2.0 s** through `DpsClientWorldInbound.Pump` -> `WriterLost` (`DpsClientWorlds.cs:44-49`). ⛔ But a client whose writer dies while NO `ClientWorld` reader exists (a world boundary rebuilt the runtime; the new seat's reader is a new DDS reader and never discovers a writer that is already gone, measured after a 12 s gap) **stayed in the table for ever** (30 s measured, then abandoned): `DpsClientWorlds.Evaluate` (`DpsClientWorlds.cs:68`) waited on its old Ready, which also blocked a NEW client's Ready for the next epoch. That is the known limit this section listed; the Start screen (a runtime rebuild) is exactly where a closed window falls.
- **Fix at the cause** (not a timeout): the table is reconciled against a STATE, never an event. Each seat's reader reports how many writers are alive now (`LivelinessChangedStatus.AliveCount`); once the reader is 5 s old (`DiscoveryGraceMs`: it has discovered the writers that exist) and the seat has held MORE clients than live writers for 1 s (`SurplusMs`), the surplus - the clients heard longest ago - is dropped (`DpsClientWorlds.Reconcile`, entries now carry their seat and when they were last heard). A live client that is merely slow is untouched (its writer is counted); a client that speaks again is re-added by its next sample.
- **Item 4** (ready with no client): `IsWorldReady` stays true with no client (by design). `IClientWorldGate.HasClientToWaitFor` (default true) says whether any `WaitForMe` client is in the table; `DpsLinkedClient.WaitsForAnyone` forwards it to HROT's new `ILinkedClient.WaitsForAnyone` (default true), and HROT's `LinkedClientLoadStep` logs "no linked client is connected ('dps' has no part that asks to be waited for) - the load did not wait" instead of "the linked client's world is ready".
- **What a client must do**: nothing new - its `ClientWorld` writer keeps the player QoS (AUTOMATIC liveliness, lease <= 2 s) it already has; a client that dies is gone in 2 s while a runtime exists and ~6 s after the next one is built. No heartbeat is required.
- **Rails**: `DpsClientWorldReconcileTests` (the rule with a fake clock; a client dead across a rebuild is dropped and the next epoch is ready; a new client's Ready completes what the dead one blocked; a live slow client still blocks), `DpsLinkedClientWaitsTests`, `The_gate_reports_a_client_to_wait_for...`; HROT `LoadPhaseChainTests.T097_*`.


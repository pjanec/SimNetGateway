# DD-037: Simulated devices on DPS — the view through a device, its interactive HUD, and laser beams and spots

| | |
|---|---|
| **Status** | approved (R-159); revised by its review (§10); HROT's prerequisites built (§10a); built (T-088, §9 As-built) |
| **Tasks** | T-088 |
| **Rulings honoured** | R-133 (append-only), R-128 (BCL-only `Hrot*` messages), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact) |
| **Related** | HROT `docs/designs/devices/DESIGN_Simulated_Devices.md` — §2a (the gateway as a per-client station and HUD forwarder), §3.4 (input), §3.6 (views and the HUD, S1d-1 … S1d-3 as built), §3.8 / §3.8a (the laser, SD-S6a, D-36: "the gateway forwards the two components"), §3.13e (the virtual panel, `PanelButton`, the encoder), §5 SD-C (D-5: the gateway's wire carries the canvas space and the meta) · HROT `designs/devices/DESIGN_Device_Clock_And_Pause.md` (a device answers in pause) · DD-017 / DD-023 (seats, partitions) · DD-024 (gizmo cards) · DD-029 (the control frame) |
| **Date** | 2026-11-30 |

## 1. Context and goals

HROT now simulates the DEVICES a soldier carries or mans: binoculars, a laser rangefinder, a laser target designator, a remote weapon station and more,
each a network entity with a brain of its own. The trainee switches what his view shows: the naked eye (the default), or one of the devices he operates.
Each device type draws a HUD, and the HUD is interactive: its buttons are clicked, have hotkeys, and the wheel steps values. A designator's laser beam
and spot are visible only to a sensor that sees that band (e.g. night vision for a 1 064 nm designator). The Unreal client should do the same: show the
view through a device with its HUD, let the trainee click it, and draw the lasers as the viewer's sensor sees them.

**How HROT does it (measured, HROT `unreal-ig` `6add67bd2`):**

| | |
|---|---|
| the HUD | the device type's `[GizmoProjector]` (e.g. `RangefinderHudGizmo`) runs on the BRAIN; the system wraps its primitives in a `HudScope { Source = the device's network id }` meta run (`DebugPrimitiveBuffer.BeginScope / EndScope`); the primitives are in `CoordinateSpace.ViewCanvas` — a 1280 × 720 canvas fitted uniformly and centred into the view (`GizmoMap.Contracts` `ViewCanvas`); text styles `Halo` / `HaloBold` |
| who draws it | ONE reader, `HudScopes.Keep(frame, boundSource, ref scratch)`: a view bound to a source keeps that run (marker removed) and drops every other run whole, 0 B |
| the buttons | each chip's HIT ZONE is a `PanelButton` meta primitive emitted by the same call that draws the chip (`HudPanel.Button`): the device ELEMENT (kind, index), the canvas rectangle, `PanelButtonState` (Normal · Lit · Disabled), the hotkey (an `EditorKey`, 0 = none) — `PanelButtons.Make / Contains / Hit` |
| the station's input | `VirtualPanelAdapter` (Hrot.Presentation): POINT (free cursor, hover = the button under it, LMB clicks it), LOOK while RMB is held (the drag turns the look), hotkeys, wheel roles — written through **`DeviceInputEncoder`**, the ONE encoder every adapter uses (`Press`, `Hold`, `SetSwitch`, `SetAxis`, `SetOrientation` / `SetWorldLook`, `SetViewed`, `Flush(world, station, devices)`); sources `Virtual · Script · Instructor · Replica · Tracker` (priority 1 / 1 / 1 / 2 / 3); the device merges its sources |
| the view | the bound source is station-local (`PossessionStation.BoundDevice`; B / Shift+B cycle eye → each device of `OperatedDevices.Of(station)` → eye); through a device the camera is at the man's eyes; the field of view `DeviceOptics.FovOf` (`DevicePose.FovDegrees`, 50° ÷ magnification); the pose `DevicePoses.TryWorld`; the view's day / night follows its source (D-71) |
| the laser | `LaserPointing { On, Band, Power, Direction, Seq }` on the emitter; `LaserSpot` (≤ 4 points: point, range, strength; `Preview` in pause) written by the muscle every frame; ⭐ ONE visibility rule `LaserVisibility.Beam(band, power, sensor, aerosol)` / `.Spot(band, strength, sensor)` / `.Aerosol(visibilityM, humidity)`, `sensor ∈ { Eye, NightVision, Thermal }`; bands 0 visible · 1 eye-safe rangefinder (seen by none) · 2 designator 1 064 nm (eye ✗, NV faint × 0.25) · 3 near-IR pointer; the beam fades `exp(−d / visibility)` |
| ⛔ the gateway today | `GizmoFrame` has only World and EntityCard space; `HrotGizmoHost` drops meta primitives (HROT D-5); the player station sends the UNIT's control frame only — no device frames, no bound view; no laser on the wire |

## 2. Block diagram

```mermaid
flowchart LR
    subgraph HROT["HROT (the editor process today)"]
        BR[device brain + HUD projector] -->|HudScope run, PanelButtons| BUF[gizmo buffer]
        LS[LaserPointing, LaserSpot] 
        DP[DevicePose, DeviceOptics]
        ENC[DeviceInputEncoder]
    end
    subgraph GW["gateway HrotHost - per seat"]
        DL[DeviceGather - new: the seat's operated devices, their view]
        HG[HudGather - new: HudScopes.Keep for the seat's bound device]
        PA[RemotePanelAdapter - new: an IDevicePanelIo, source Virtual]
        LG[LaserGather - new: LaserVisibility per sensor]
    end
    BUF --> HG
    DP --> DL
    LS --> LG
    PA --> ENC
    DL -->|DeviceList, DeviceView| C[Unreal client]
    HG -->|DeviceHud| C
    LG -->|Laser| C
    C -->|ControlFrame: ViewedDevice, DevicePresses, DeviceLook| PA
```

*What the picture shows:* the client never runs device logic. It draws a HUD it is sent, hit-tests the hit zones it is sent, and answers with element
presses that enter the device through HROT's own encoder, exactly as a physical replica's would.

## 3. Key concepts and decisions

**3.1 The seat's devices** (P-1). `DeviceList` (seat partition, state, keyed by seat): the devices the seat's unit operates (`OperatedDevices.Of(station)`),
each with its network id, its kind, its label and icon key (HROT's label rule, the one the station's `VIEW ▸` strip shows), and its magnification. The
client picks one with **`ControlFrame.ViewedDevice`** (appended; 0 = the naked eye). The gateway's seat sets its bound device: the encoder's
`SetViewed` for that device (so the man raises the binoculars, as B does in HROT), and the HUD and view gathers follow it. A device that leaves the list
drops the seat back to the eye.

**3.2 The view through it** (P-2). `DeviceView` (seat partition, state): the bound device's world pose (`DevicePoses.TryWorld`), its field of view
(`DeviceOptics.FovOf`) and its sensor mode (`Day` · `NightVision` · `Thermal`, D-71), plus the zoom step's magnification. Continuous: the device's look
moves with the trainee's, so it is sent on change by the `View` topic's dead-reckoning rule. The client puts its camera there; no shoulder view, and no
crosshair of its own (the HUD has its reticle).

**3.3 The HUD** (P-3). `DeviceHud` (seat partition, state, keep last 1): the bound device's run ONLY, through `HudScopes.Keep` (HROT's one reader), as
primitives in **canvas** coordinates (1280 × 720; the client fits it uniformly and centred into its view — HROT's `ViewCanvas` rule, stated in the topic's
comment). Appended to the contract: `GizmoSpace.GizmoSpaceViewCanvas`, the text alignment and the `Halo` / `HaloBold` style the canvas text carries, and a
`HudButtons` list (≤ 32): `Kind`, `Element`, `X`, `Y`, `W`, `H`, `State`, `Hotkey` — one per `PanelButton`. Sent when the run changes (a hash of the kept
run; a range read-out changes it, a steady HUD does not), and empty when the seat views no device. ⛔ Not on the world-wide `GizmoFrame`: it would ship
every seat's HUD to every client and carry the scope meta for each to filter.

**3.4 Clicks and keys** (P-4). The CLIENT hit-tests: under its cursor, the topmost `HudButton` containing the canvas point (the same rule as
`PanelButtons.Hit`: the last one sent wins), drawn as the hover locally (no round trip). A left click on a button, or its hotkey, adds a press:
**`ControlFrame.DevicePresses`** (appended, ≤ 8): `{ DeviceId, Kind, Element, PressCount }` — a COUNTER per element, latest-wins safe (DD-029's press rule).
The wheel: the client sends notches as presses of the element whose role is the wheel (`HudButtons` marks it). **`ControlFrame.DeviceLook`**: while the
right button is held, the drag turns the device's look (yaw, pitch), as HROT's LOOK mode. The gateway's **`RemotePanelAdapter`** (an `IDevicePanelIo`,
source `Virtual`) stages them through **`DeviceInputEncoder`** (`Press` by kind and index, `SetOrientation`, `SetViewed`) and flushes for the seat's station
each tick. A `Disabled` button is still sent (the device refuses it, D-129).

**3.5 The laser** (P-5). `Laser` (world partition, state, keyed by the emitter entity, disposed when off): the emitter's world origin and direction, the
band, `Preview`, the spot points (≤ 4: point, range), and **HROT's intensities**: `BeamEye`, `BeamNight`, `BeamThermal` (`LaserVisibility.Beam` with the
weather's aerosol at the emitter) and per point `SpotEye`, `SpotNight`, `SpotThermal` (`LaserVisibility.Spot`), plus `FadeLengthM` (the visibility the beam
fades over). The client draws with the intensity of ITS view's sensor: a designator's beam is invisible to the eye and faint in night vision, exactly as
in HROT. ⛔ The client never holds the band table. Sent on change; a pointing laser that moves with the look is Continuous.

**3.6 Pause** (P-6). A device answers in pause (HROT `DESIGN_Device_Clock_And_Pause.md`): the seat's device presses, look and view change are delivered
and flushed while HROT is paused, and `DeviceHud` and `Laser` (`Preview` spots) are sent in pause. ⚠ To measure: whether the DPS input path pumps in pause
today.

**3.7 Where it runs** (P-7). In the editor configuration (brain, station and gateway in one process — what Unreal runs today) every input is local. On a
cluster it needs HROT's SD-C (the device components replicated, the gizmo subscriber keeping each producer's last batch, device input on the interaction
transport) — this design does not wait for it, and adds nothing SD-C would have to undo.

## 4. Class diagram

```mermaid
classDiagram
    class DeviceInputEncoder { <<HROT, existing>> Press Hold SetSwitch SetAxis SetOrientation SetViewed Flush }
    class IDevicePanelIo { <<HROT, existing>> Source Encoder OwnsLook OwnsLatching }
    class HudScopes { <<HROT, existing>> Keep(frame, source) }
    class PanelButtons { <<HROT, existing>> Is Contains Hit }
    class LaserVisibility { <<HROT, existing>> Beam Spot Aerosol }
    class OperatedDevices { <<HROT, existing>> Of(station) NetIdOf }
    class DeviceOptics { <<HROT, existing>> FovOf }
    class DevicePoses { <<HROT, existing>> TryWorld }
    class RemotePanelAdapter { <<HrotHost, new>> per seat, source Virtual }
    class DeviceGather { <<HrotHost, new>> DeviceList, DeviceView per seat }
    class HudGather { <<HrotHost, new>> DeviceHud per seat, on change }
    class LaserGather { <<HrotHost, new>> Laser per emitter }
    class HrotPlayerStation { <<HrotHost, existing>> grows: bound device, device presses }
    RemotePanelAdapter ..|> IDevicePanelIo
    RemotePanelAdapter --> DeviceInputEncoder
    HrotPlayerStation --> RemotePanelAdapter
    DeviceGather ..> OperatedDevices
    DeviceGather ..> DeviceOptics
    DeviceGather ..> DevicePoses
    HudGather ..> HudScopes
    HudGather ..> PanelButtons
    LaserGather ..> LaserVisibility
```

## 5. Sequence diagrams

### 5a. The trainee looks through his rangefinder and clicks MODE

```mermaid
sequenceDiagram
    participant C as Unreal client
    participant S as gateway seat station
    participant E as DeviceInputEncoder
    participant D as the device brain
    S->>C: DeviceList (binoculars 5001, rangefinder 5002)
    C->>S: ControlFrame ViewedDevice 5002
    S->>E: SetViewed(5002, true)
    S->>C: DeviceView (pose, FOV 7.1 deg, Day)
    D->>D: HUD projector draws the run, PanelButtons with it
    S->>C: DeviceHud (canvas primitives + HudButtons)
    C->>C: hover MODE (local), left click
    C->>S: ControlFrame DevicePresses (5002, kind, element MODE, count 1)
    S->>E: Press(5002, MODE)
    E->>D: DeviceInputEvent
    D->>D: mode changes - HUD run changes
    S->>C: DeviceHud (the new run)
```

### 5b. A designator paints a target, seen in night vision

```mermaid
sequenceDiagram
    participant D as designator device
    participant M as muscle LaserSpotSystem
    participant G as gateway LaserGather
    participant C as Unreal client
    D->>D: LaserPointing On, band 2
    M->>M: trace - LaserSpot (point, strength)
    G->>G: LaserVisibility per sensor, aerosol from the weather
    G->>C: Laser (origin, direction, points, BeamEye 0, BeamNight 0.2, SpotNight 0.25)
    C->>C: eye view - draws nothing - NV view - a faint beam and spot
```

## 6. Edge cases and error handling

| case | behaviour |
|---|---|
| the bound device leaves the seat's list (dropped, taken, destroyed) | the seat returns to the eye: `DeviceHud` empty, `DeviceView` disposed, `SetViewed(false)` |
| two seats bind the same device | each seat gets the run; presses merge in the device (sources, D-138) |
| a HUD run larger than the bound | `DeviceHud` ≤ 512 primitives; a longer run is cut and the cut is logged once (HUD runs are tens of primitives) |
| a click on no button | nothing (HROT's POINT rule) |
| a laser with no spot (no return within range) | the beam runs to HROT's max range (`LaserSpots.MaxRangeM`) along the direction; no points |
| the client's sensor mode | the client's own: the bound device's `DeviceView.Sensor`, or its map-wide setting for the eye |
| cluster without SD-C | no devices listed (the seat's node sees none); the eye only — never a wrong HUD |

## 7. Test plan

- **Contract:** `DpsTopicTests`: `DeviceList`, `DeviceView`, `DeviceHud`, `Laser` added; `ControlFrame` gains `ViewedDevice`, `DevicePresses`, `DeviceLook`;
  `GizmoSpace` gains `ViewCanvas` — all appended (the IDL refresh only gains lines; the topic count asserted).
- **Host (HrotHost.Tests, HROT's real rangefinder and designator in an editor-configured world):** a seat binding the rangefinder sets `Viewed` and gets its
  view (FOV = `DeviceOptics.FovOf`) and its HUD run only (another seat's run never sent); a press of MODE through the control frame changes the device's
  mode (its state); a `Disabled` press is sent and refused by the device; a designator's laser has HROT's intensities (eye 0, NV > 0); in pause a press
  still changes the HUD; steady state allocates 0 B and sends nothing.
- **Invariants:** the `HudButtons` sent equal the run's `PanelButton`s; the intensities equal `LaserVisibility`'s for the same inputs; every seat's
  `DeviceHud` contains only its bound device's run.
- **Acceptance with Unreal:** HROT's device scenarios (`dv-*`: the rangefinder, the designator painting for a guided bomb) — the HUD as HROT draws it,
  a click on MODE changes it, the designator's spot visible in night vision only.

## 8. Proposals awaiting approval

| | proposal | lean |
|---|---|---|
| P-1 | `DeviceList` per seat + `ControlFrame.ViewedDevice`; the gateway's seat holds the bound device and sets `Viewed` | ⭐ yes |
| P-2 | `DeviceView` per seat: pose, FOV, sensor mode, magnification — from HROT's rules | ⭐ yes |
| P-3 | `DeviceHud` per seat on its partition: only the bound run (`HudScopes.Keep`), canvas space, `HudButtons`, on change — not on `GizmoFrame` | ⭐ yes |
| P-4 | the client hit-tests and hovers locally and sends element press COUNTERS + the look; the gateway's `RemotePanelAdapter` writes them through `DeviceInputEncoder` (source `Virtual`) | ⭐ yes — rejected: the client sends its raw pointer and the gateway runs `VirtualPanelAdapter` (hover a round trip late; the adapter is in HROT's raylib layer and owns mouse capture) |
| P-5 | `Laser` per emitter with HROT's per-sensor intensities and fade length; the client picks by its view's sensor | ⭐ yes — rejected: the client holds the band table (a second rule) |
| P-6 | device input, `DeviceHud` and `Laser` flow in pause | ⭐ yes (measure the DPS input path in pause first) |
| P-7 | built for the editor configuration first; the cluster follows HROT's SD-C | ⭐ yes |
| P-8 | the device's own 3-D model (raised binoculars, a mounted RWS) comes from the existing entity data + HROT's device look rule (SD-S5d), not this design | ⭐ yes |
| P-9 | a remote weapon station's fire, guided rounds and the view from a round (`ViewFromRound`) ride the same `DeviceView` (its pose is the round's while it flies) | ⭐ yes — to confirm against HROT §3.13 when its device is built |

## 10. Independent review (`2026-11-30`, a fresh agent against HROT `10339fdc8`) — and what changes

Verdict: *"sound direction, but not buildable as written."* ✅ Verified: every HROT rule it calls (the encoder, `OperatedDevices`, `DeviceOptics`, `DevicePoses`,
`LaserVisibility`, `PanelButtons`, `HudScopes`) is in Fdp.Toolkits / the contracts, no raylib; the seat's station id IS the one HROT's `Operated` row names
(holding the body is enough, the seat sends nothing first); no encoder collision with the editor's own station (per station); ⭐ pause answered — the
gateway's system is `EveryFrame` and device ingest runs every frame, so P-6 holds.

| # | sev | finding (evidence) | ⭐ the change (supersedes §3 where it differs) |
|---|---|---|---|
| V-1 | important | the gateway's gizmo pass runs only while a client's `GizmoView` asks for layers, and its buffer refuses primitives on inactive layers — the HUD chips are on layer `DeviceHud = 253` (`HrotGizmoHost.cs:144, 172-174, 204-216`; `DebugPrimitiveBuffer.cs:78-84`) | the HUD pass runs ALWAYS while a seat binds a device (paused too), with layer 253 active, independent of `GizmoView`; the HUD gather reads the frame directly, not `Capture()` |
| V-2 | important | ✅ re-checked: `HudScopes.Keep` returns the UNSCOPED primitives plus the bound run (`HudScopes.cs:50-72`) | the gather SLICES the bound run after its scope marker (`HudScopeCount` primitives) — the precedent `RangefinderHudGizmoTests.cs:69-72` |
| V-3 | important | the wheel roles and the hotkeys of elements with no chip are in the device TYPE's descriptor (`DeviceDefDto` elements), not on `PanelButton` (`VirtualPanelAdapter.cs:146-176`) | `DeviceList` carries each device type's element table (name, kind, index, hotkey, wheel role) and the `EditorKey` → key-name mapping |
| V-4 | important | HROT's station sets the device's WORLD look EVERY frame from the body's yaw / pitch (`PossessionStation.cs:2320-2333`); with no look a device points along its mount | no `DeviceLook` field: the gateway derives the world look each frame from the seat's existing `ControlFrame` look and calls `SetWorldLook`; it flushes as `OperatedDevices.StationOf(body, own)` (CE-4771) |
| V-5 | important | the encoder has no "press by kind and index"; the one click rule is `DevicePanelClick.Press` (`DevicePanelIo.cs:141-152`: a switch steps from the merged input) | the `RemotePanelAdapter` calls `DevicePanelClick.Press`; the wire's device id (network id) is resolved to the local entity first |
| V-6 | important | the label / icon rule is `PossessionStation.SourceLook` in raylib-linked Hrot.Presentation (`:639-650`); the per-device sensor mode (D-71) is not built | ⏳ HROT (ui lane, one handoff): CE-11080 (the label rule moves to Fdp.Toolkits), CE-11081 (the device WRITES its optic's sensor mode, e.g. `DevicePose.Sensor`). ⭐ **Unreal does not wait** (🔒 user: *"It can implement the night vision and thermal vision mode completely independently on the devices, and the devices will be just triggering the sensor mode change"*): it builds night vision and thermal now with its own switch; `DeviceView.Sensor` triggers the switch once CE-11081 lands (`Day` until then); the list carries no label until CE-11080 (the client names by kind) |
| V-7 | minor | "two seats bind one device" cannot happen — a device's `Operated` row names ONE station (`DeviceOperators.cs:62-80`, `DeviceTickSystem.cs:108-113`) | §6 row: a device belongs to one seat; another seat never lists it |
| V-8 | minor | the beam is chained legs origin → point 1 → point 2 fading along the travelled distance (`LaserLayer3D.cs:96-108`); band 1 is invisible to every sensor | stated in §3.5; band-1 emitters are not sent; the FOV is the camera's vertical zoom FOV |
| V-9 | minor | `HudGather` already names the kills / messages gather (`HudGather.cs:16`); the host tests need Hrot.AI.Behaviors; `ControlFrame.Binoculars` already drives the body's frame (`HrotPlayerStation.cs:331`) | the new gather is `DeviceHudGather`; the test project references Hrot.AI.Behaviors; `ViewedDevice` supersedes `Binoculars` for a device (HROT D-75) |

Not verified by the review: the Riding / vehicle station case for `Operated` rows; whether the DPS gizmo conversion supports every HUD shape (disc,
filled / outlined rect) — both measured first in the build.

### 10a. HROT's prerequisites — BUILT by the ui lane (`2026-11-30`, merged into `unreal-ig` at `d88739e86`)

| | as built in HROT | this design uses |
|---|---|---|
| CE-11080 | `Hrot.Look.Devices.DeviceSources.Of` → `SourceLook` (label · short · glyph · colour); the station calls it | `DeviceList`'s label, short name, icon glyph and colour come from it |
| CE-11081 | ⚠ a component of its own, **`DeviceSensor { ViewSensor Mode; SensorSet Set }`** (not `DevicePose.Sensor`: ~40 goldens hash `DevicePose`), written by ONE rule `DeviceSensors.Follow` from the type's `DeviceDefDto.Sensors`; `ViewSensor` = `Eye · NightVision · Thermal` (the laser's sensor enum, renamed). ⭐ No separate thermal device (🔒 user: *"There is no new device for thermal binocular. There is just one binocular with thermal and infra switching"*; ui `b72644718`, `82f168af9`): the ONE binoculars (641) name their modes in their params (Day · NightVision · Thermal) and switch with a SENSOR button; the designator (Day · NightVision), the ATGM sight and the RWS console (Day · NightVision · Thermal) have the same switch | `DeviceView.Sensor` = the bound device's `DeviceSensor.Mode` (Eye when it has none); `DeviceList` carries each device's `Set` (the modes it can show) |

The VIEW half of D-71 (HROT's own map following the device) is built too (`b72644718`); the gateway needs only the data.

## 9. As-built notes

Built as T-088 against HROT `unreal-ig` `87fbe1c6f` (the HROT of §10a). §10 / §10a still supersede §3 where they differ; this section says what the build did on top of them and where it deviates.

```mermaid
flowchart LR
    subgraph HROT["HROT (editor process)"]
        OD["OperatedDevices, DeviceSources, DeviceSensors, DevicePoses, DeviceOptics"]
        ENC["DeviceInputEncoder + DevicePanelClick"]
        PROJ["device HUD projectors (brain)"]
        LP["LaserPointing, LaserSpot, LaserVisibility, WeatherField"]
    end
    subgraph GW["HrotHost, per seat"]
        SDS["SeatDeviceStation"]
        RPA["RemotePanelAdapter (IDevicePanelIo, Virtual)"]
        GH["HrotGizmoHost.HudSource + DeviceHudGather"]
    end
    LG["LaserGather (world)"]
    subgraph PL["Plugin.DdsPlayer"]
        DD["DpsDevices (seat)"]
        DL["DpsLaserOutbound (world)"]
    end
    OD --> SDS
    SDS --> RPA --> ENC
    SDS -->|HudSource| GH
    PROJ -->|HudScope run| GH
    GH -->|SeatDevices.Hud*| DD
    SDS -->|SeatDevices.List, View| DD
    LP --> LG -->|HrotLaser| DL
    DD -->|DeviceList, DeviceView, DeviceHud| C[client]
    DL -->|Laser| C
    C -->|"ControlFrame ViewedDevice, DevicePresses, LookDir"| SDS
```

*What the picture shows:* the seat's station is the only thing that touches HROT's device input; the HUD is read from the seat's own gizmo host (which runs for it whenever a device is bound), the laser is a world gather like the deck and the obstacle.

**What was built (names as the design gives them unless noted).**

| design | built |
|---|---|
| `DeviceList`, `DeviceView`, `DeviceHud` per seat | `SeatDeviceStation` (HrotHost, one per `HrotPlayerStation`) fills a `SeatDevices` (Gateway.HrotDis, BCL-only, a version per part; `IPlayerStation.Devices`, default null); `DpsDevices` (plugin, per `DpsSeat`) writes the three topics when a version moves, on the seat's partition |
| `ControlFrame.ViewedDevice`, `DevicePresses` | appended; `PlayerControl` gains `ViewedDevice` and `DevicePresses` (a list the plugin REUSES: the station reads it in the same call). No `DeviceLook` (V-4): the world look is derived each frame from the existing `LookDir` and applied with `SetWorldLook` to every operated device |
| `RemotePanelAdapter` | HrotHost, an `IDevicePanelIo` of source `Virtual` owning the seat's ONE `DeviceInputEncoder`; each press goes through `DevicePanelClick.Press` after the network id is resolved to the entity in the operated list; flushed as `OperatedDevices.StationOf(body, own seat station)` |
| `DeviceHudGather` (V-9) | HrotHost; `HrotGizmoHost.HudSource` makes the seat's projector pass run every frame (paused too) with layer 253 active, independent of `GizmoView` (V-1); the gather slices the bound device's run after its scope marker (V-2) |
| `Laser` | `LaserGather` (HrotHost, in `EcsHrotAdapter.GatherEntities`), pivot `HrotLaser` / `HrotLaserEnded`, `DpsLaserOutbound`, topic keyed by `EmitterId`, held in a render job like the deck |
| contract | `AllTopics` 61; `GizmoSpace.GizmoSpaceViewCanvas`, `GizmoPrimitive.TextAlign / TextStyle / StrokeWidth` appended; enums `ViewSensor`, `DeviceElementKind`, `DeviceWheelRole`, `SourceGlyph`, `PanelButtonState`, `GizmoTextAlign`, `GizmoTextStyle`; the IDL gained lines only (one existing line gained a comma: `GizmoSpace`'s last member) |

**Deviations and decisions (each argued).**

1. **The three seat topics are keyed by `Seat`** (the seat number, 1 ..), where the design left DeviceView / DeviceHud keyless. Measured: the binding cannot dispose an instance of a keyless topic (`Native Key delegates missing`), and the design needs `DeviceView` disposed. The key is also the partition's number, so a client reading several seats tells them apart.
2. **`ControlFrame` is now `[DdsManaged]`** (it carries a list). The IDL is identical and a frame with no list is valid on the wire (an old client; round-tripped in `DpsDeviceTopicTests`).
3. **Sensor modes cross as a bit mask** (`DeviceEntry.SensorMask`, bit `1 << ViewSensor`), not a list of enums (a `List<enum>` is not in the contract's idioms, and the SENSOR button's order is the device's: a client presses it and reads `Mode`). It comes from `DeviceSensors.ModesOfDevice` (the device's params set `DeviceSensor.Set`, else its type's) rather than the raw `Set`, which says `FromType`. The one binoculars name Day, NightVision and Thermal in their params, so until their first tick the list says the TYPE's modes and then the params' (one list update).
4. **The element table is per TYPE** (`DeviceList.Types`, once per listed type), with `Hotkey` (the descriptor's key name) and `HotkeyCode` (HROT's key number, `HudPanel.HotkeyCode`): V-3's "EditorKey to key-name mapping" is the pair, so no table of HROT's key numbers crosses.
5. **`DeviceView` carries `Magnification`** (`50 / FovOf`, 1 with no optic) and is sent when the pose moved by 1 cm / 0.1 degree, the FOV (0.01 degree), sensor or device changed, and once a second (the seat's wall clock); the design's "by the View topic's dead-reckoning rule" has no velocity to extrapolate with, so the heartbeat is what makes it Continuous.
6. **`DeviceHud` carries `DeviceId`** (the bound device) so a client matches a run to its device; empty (0, no lists) while the seat looks with the eye. A run is cut at 512 primitives / 32 buttons and logged once.
7. **Laser** carries `MaxRangeM` (HROT's `LaserSpots.MaxRangeM`, so a client holds no constant) and `Band` as a byte (HROT's numbering; the client needs it only for the colour). The fade length is the visibility at the emitter, **0 = no fade** (what `LaserVisibility.FadeAlong` does with none). An eye-safe rangefinder, and any band no sensor sees, is not sent. Change detection **quantises** the inputs (1 cm, a half thousandth of a unit direction, a 255th of an intensity, the whole second as the heartbeat) and compares them exactly through `PerEntitySent<TInputs>` (the existing bookkeeping, reused), so a steady laser sends nothing between beats and allocates nothing.
8. **`Binoculars` is no longer forwarded.** HROT removed `OperatorControlFrameEvent.Binoculars` (the held binoculars are a DEVICE, D-75); the gateway line would not compile against `87fbe1c6f`. `ControlFrame.Binoculars` stays in the contract and does nothing (the guide says so). Two older tests that built against fields HROT also removed (`WeaponSystemParams.Portable`, the event's `Binoculars`) were adjusted.
9. **Press counters** start at 0 per (device, kind, element) and are forgotten at a world boundary and when the player leaves (a reconnecting client must restart at 0, said in the guide). A latching switch steps ONE position per frame whatever the difference (`DevicePanelClick.Press` computes the next position from the device's merged state, which has not moved within the frame); a button presses the whole difference.
10. **Pause (P-6 measured).** The plugin is pumped from the gateway system's `beforeFrame`, which runs every frame regardless of the clock, so control frames are read in pause; the seat's frame (encoder flush, HUD pass) is every frame too. Pinned by a test with the clock standing.
11. **Single node only** (P-7 as designed): on a cluster the operated rows are not replicated (HROT SD-C), so no device is listed.

**What was measured first: the HUD shapes (the design's open question).** HROT's three HUD projectors (binoculars, rangefinder, designator) emit, in canvas space: `Line`, `Text`, `Box2D` (filled and outlined rectangles), `Sphere` (discs, lamps and the reticle dot), `FilledTriangle` (the binoculars' eyepiece strips: 224 of them) and the `PanelButton` meta primitive; the binoculars' run is about 330 primitives, the rangefinder's and designator's about 100. The gateway's existing `DebugPrimitive` to `GizmoPrimitiveData` conversion does NOT serve them: it puts a `Box2D` at the ground height under it, drops a disc's fill and ring, gives a text no size, alignment or halo, and would let a canvas primitive into a world layer. So the HUD has its own conversion (`DeviceHudGather.Convert`, canvas coordinates, every one of those shapes), and `HrotGizmoHost.Capture` now skips canvas primitives so they never reach a world layer (a client that asks for the `DeviceHud` layer gets an empty frame, never the HUD).

**Rails** (`DeviceStationTests`, `LaserGatherTests` in HrotHost.Tests against HROT's real binoculars, rangefinder and designator with their TKB types, behaviours' logic and HUD projectors; `DpsDeviceTests`, `DpsDeviceTopicTests`, `PivotEnumTests` rows) and the mutations proven caught (each compiles, restored after):

| mutation | failing rails |
|---|---|
| no slicing: the whole frame is the run | 5 (the gather's slice test, the HUD equals the run, two seats, MODE press, client-view test) |
| no `SetViewed` | 8 |
| press counters not differenced | 3 (counter test, MODE press, the seeded random test) |
| wrong sensor bit in the list's mask | 1 (the list test) |
| laser eye and night intensities swapped | 2 (designator painting, the seeded random laser test) |
| no `SetWorldLook` | 2 (look, pause) |
| HUD pass only while the client has a gizmo view (V-1) | 8 |
| band 1 sent | 2 |
| a device that left the list keeps the view | 2 |
| laser heartbeat removed from the inputs | 1 |
| view threshold ignored | 1 |
| canvas text alignment lost | 2 |
| hit zones in the wrong order | 3 |
| plugin: view never disposed / `ViewedDevice` not read / presses dropped / `SensorMask` not copied / hash ignores the stroke / laser end not disposed / HUD buttons not copied / text style not copied | 1 each |

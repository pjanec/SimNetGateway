# DD-038: The thermal view on DPS — HROT's temperatures, so a client draws the same heat picture

| | |
|---|---|
| **Status** | draft — P-1 … P-7 await the user's approval (§8) |
| **Tasks** | T-089 |
| **Rulings honoured** | R-133 (append-only), R-128 (BCL-only `Hrot*` messages), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact) |
| **Related** | HROT `docs/designs/sensor-view/DESIGN_Sensor_View.md` §5 (thermal: the surface model §5a, per pixel / per unit §5b, the heat image §5c, as built §5d / §5e) and §4a (the moon) · HROT `docs/designs/thermal/DESIGN_Thermal_Drivers.md` (the heat drivers, `ThermalDriversOps`) · DD-037 (a device's view carries its sensor mode; the laser's thermal intensity) · DD-028 (weather) · DD-030 (ground heat marks) · DD-036 (scenario terrain parts and their materials) |
| **Date** | 2026-11-30 |

## 1. Context and goals

HROT draws a THERMAL view (a thermal sight, a map-wide instructor view) from a physical model: every surface class has a temperature from the sun's daily
path, the air, clouds, wind and rain; every unit has a body, a hot end (an engine) and a barrel temperature from its heat drivers; fires, smoke, dust and
ground heat marks add their own. The Unreal client should draw the same picture. ⛔ It must not re-implement the model (R-157): HROT sends the
temperatures; the client renders them with its own sensor look (palette, noise, resolution).

**HROT's model (measured, HROT `unreal-ig` `10339fdc8`):**

| | |
|---|---|
| surface classes | `ThermalClassId` (`Fdp.Toolkits/Perception/Signatures/ThermalScene.cs`): Asphalt · Concrete · Brick · Metal · Glass · Wood · SoilDry · SoilWet · Sand · Grass · DenseVegetation · Water · Snow · PaintedMetal (14) |
| a class's temperature | `ThermalScene.ClassTemperatures(sample, forcing, flatC, sunGainC, emissivity)` — per class the FLAT °C, the gain per unit of sun facing, and ε; `DayForcing.Of` once per sim day and place; `SkyC(sample)`; what a sensor sees is `Apparent(T, ε, sky) = ε·T + (1−ε)·T_sky` |
| a pixel | `T_flat[class] + sunGain[class] × (facing − flat)`, facing = N·sun |
| which class a surface is | a wall / building by its MATERIAL (`materials.json` `thermalClass`, `TerrainMaterialLibrary`, `TerrainThermalClass`); the ground by its surface type (`SurfaceThermalClass`); roads asphalt, their verges grass; any unadapted draw concrete |
| a unit | `ThermalScene.Unit(type, source, speed, now, barrel01, fire01, diedAt, surfaceC)` → `UnitHeat { BodyC, HotEndC, BarrelC }`; the drivers gathered ONCE by `UnitThermalDrivers.Of` (the AI's thermal sensor reads the same); the hot end is the hull's front or rear third (`HotEnd`) |
| effects | fire / jets / burning men 600 °C (`FireC`), soot +80 K, smoke +5 K, dust +20 K over the air; a ground mark's rise = `ThermalDriversOps.MarkWarmth` × K (stand 15, burned area 30, body imprint 6) |
| the picture | the client's look: HROT's auto gain spans the coldest class to max(warmest + 2, clothing + 4) °C (fixed −10 … 50 °C when off), 480 sensor lines, a palette, noise; a bloom over fires |
| ⛔ on DPS today | `Weather` has `GroundTemperatureC` and humidity but no class temperatures, no sun; `GroundMark` has the stand times but not the warmth; no unit temperature |

## 2. Block diagram

```mermaid
flowchart LR
    WS[HROT WeatherSample + DayForcing] --> TS[ThermalScene.ClassTemperatures, SkyC]
    WS -->|sun, moon - appended to Weather| WG[the existing weather gather]
    WG -->|Weather| C
    TD[UnitThermalDrivers.Of] --> TU[ThermalScene.Unit]
    MW[ThermalDriversOps.MarkWarmth] --> GM[mark rise]
    MAT[TerrainMaterialLibrary, TerrainThermalClass] --> TC[the class table]
    TS --> G[ThermalGather - new, HrotHost]
    TU --> G
    GM --> G
    TC --> G
    G -->|ThermalScene per weather region| C[client]
    G -->|ThermalClasses once per session| C
    G -->|Thermal per entity| C
    G -->|GroundMark.RiseK appended| C
    C --> P[the client's sensor picture: gain, palette, noise]
```

## 3. Key concepts and decisions

**3.1 The surface temperatures** (P-1). `ThermalScene` (world, state, keyed like `Weather.Id`: the global weather and each region): the air °C, the sky
°C, and per class `FlatC`, `SunGainC`, `Emissivity` (14 × 3 floats).
Sent when a value moves by more than 0.1 K (it changes over minutes) and on a new epoch. The client lights a surface as HROT does:
`T = FlatC + SunGainC × (N·sun − flat)`, seen as `ε·T + (1−ε)·SkyC`, with the sun's direction from `Weather` (§3.0).

**3.0 The sun and the moon are WEATHER, not thermal** (P-8; 🔒 user: *"we do not put sun into thermal topic. Of course we need the sun and moon in the weather topics, separately from the thermal view or night view"*). `Weather` gains (appended, DD-028's topic): `SunElevationDeg`, `SunAzimuthDeg`, `IrradianceWm2`, `MoonElevationDeg`, `MoonAzimuthDeg`, `MoonIllumination` — HROT's `WeatherSample` fields (`Fdp.Toolkits/Weather/WeatherField.cs:75-89`), the one source every view uses: the client's daylight, its night-vision light (HROT §4a) and the thermal sun-facing term. Sent with the weather (on change; the sun moves ~0.25° a minute ⇒ a threshold of 0.1°).

**3.2 Which class a surface is** (P-2). `ThermalClasses` (world, state, once per session): the class names in id order, and two maps — material name →
class (every material of the session's material library) and surface type → class (open, forest, scrub, water, road, verge). The client's terrain export
already knows each wall's and building's material name (the world file) and each ground surface type; DD-036's scenario parts carry their material.
⛔ The client holds no table of its own.

**3.3 The units** (P-3). `Thermal` (world, keyed by the entity, for entities HROT gives a `ThermalState`): `BodyC`, `HotEndC`, `HotEnd` (None · Front ·
Rear), `BarrelC` — `ThermalScene.Unit` on `UnitThermalDrivers.Of`'s gathering. Sent when a value moves by more than 0.5 K (an engine warms over
minutes, a barrel cools over tens of seconds), disposed with the entity. The client paints the hull at `BodyC`, the front or rear third at `HotEndC`, the
barrel at `BarrelC`; a person's body at `BodyC`.

**3.4 Ground marks** (P-4). `GroundMark` gains `RiseK` (appended): HROT's `MarkWarmth × K` for its kind. The client adds it to the surface under the mark
(HROT draws it additively). The cell's sample is resent when a mark's rise moves by more than 0.2 K, so a cooling stand fades on the client.

**3.5 Effects** (P-5). The constants ride `ThermalScene`: `FireC` (600), `SootRiseK` (80), `SmokeRiseK` (5), `DustRiseK` (20). Fires (`FireSpots`, `FlameJet`,
`PersonState.Burning`) are drawn at `FireC`; smoke and dust at the air plus their rise. A laser's thermal intensity is DD-037's.

**3.6 The picture is the client's look** (P-6). Gain, palette (white-hot, black-hot), sensor resolution, noise and bloom are the client's — R-146. HROT's
auto-gain rule is stated in the topic's comment as the reference, so the two pictures can match when compared.

**3.7 When the client shows thermal** (P-7). The client's view sensor: the bound device's `DeviceView.Sensor` (DD-037, a thermal sight), or the client's
own map-wide setting for the naked eye (an instructor's view, as HROT's F4 cycle).

## 4. Class diagram

```mermaid
classDiagram
    class ThermalScene_HROT { <<HROT, existing>> ClassTemperatures SkyC Apparent Unit FireC }
    class UnitThermalDrivers { <<HROT, existing>> Of }
    class ThermalDriversOps { <<HROT, existing>> MarkWarmth SourceHeat }
    class TerrainMaterialLibrary { <<HROT, existing>> thermalClass per material, SurfaceThermalClass }
    class ThermalGather { <<HrotHost, new>> scene per region · classes once · units on change · 0 B steady }
    class HrotThermalScene { <<Protocol.Hrot>> AirC SkyC Flat SunGain Emissivity constants }
    class HrotUnitThermal { <<Protocol.Hrot>> EntityId BodyC HotEndC HotEnd BarrelC }
    class ThermalSceneTopic { <<DPS, appended>> ThermalScene }
    class ThermalClassesTopic { <<DPS, appended>> ThermalClasses }
    class ThermalTopic { <<DPS, appended>> Thermal }
    ThermalGather ..> ThermalScene_HROT
    ThermalGather ..> UnitThermalDrivers
    ThermalGather ..> ThermalDriversOps
    ThermalGather ..> TerrainMaterialLibrary
    ThermalGather ..> HrotThermalScene
    ThermalGather ..> HrotUnitThermal
    HrotThermalScene ..> ThermalSceneTopic
    HrotUnitThermal ..> ThermalTopic
```

## 5. Sequence diagram — a tank runs its engine at night, seen through a thermal sight

```mermaid
sequenceDiagram
    participant H as HROT
    participant G as ThermalGather
    participant C as client
    G->>C: ThermalClasses (once), ThermalScene (night - grass 4 C, asphalt 9 C, sky -17 C)
    H->>H: the tank's engine runs - SourceHeat rises over minutes
    G->>C: Thermal (tank: body 6 C, hot end rear 58 C, barrel 6 C) - each 0.5 K step
    H->>H: it fires - BarrelHeat 1.0
    G->>C: Thermal (barrel 126 C), cooling samples after
    C->>C: the sight bound - DeviceView.Sensor Thermal - draws classes, the hull, the hot rear, the hot barrel, gain and palette its own
```

## 6. Edge cases and error handling

| case | behaviour |
|---|---|
| a material the client's terrain names but the session's library lacks | the client uses Concrete (HROT's default for an unknown, §5c) |
| a weather region | the client takes the region its camera is in (DD-028's rule), else the global scene |
| a unit with no `ThermalState` | no `Thermal`; the client draws it at the air temperature |
| replay | the same gathers run on the replayed world (the drivers are recorded components) |
| pause | values hold (sim time stops); nothing is sent |

## 7. Test plan

- **Contract:** `ThermalScene`, `ThermalClasses`, `Thermal` added; `GroundMark.RiseK` and `Weather`'s sun / moon fields appended; the IDL refresh only gains lines.
- **Host (HROT's world in code):** the class temperatures equal `ThermalScene.ClassTemperatures` for the same sample and forcing; a running engine's
  `HotEndC` equals `ThermalScene.Unit`'s; a mark's `RiseK` equals `MarkWarmth × K`; the class table equals the library's; changes below the thresholds send
  nothing; steady 0 B.
- **Acceptance with Unreal:** HROT's thermal frame rails' scenes (`SensorViewFrameRail` TH-4 / TH-5: a running engine's hot end vs a parked hull, a clear
  night's cold sky, a stand's warm mark) drawn by the client with the same ordering of temperatures.

## 8. Proposals awaiting approval

| | proposal | lean |
|---|---|---|
| P-1 | `ThermalScene` per weather region: air, sky, 14 × (flat, sun gain, ε) from HROT's rules | ⭐ yes |
| P-2 | `ThermalClasses` once per session: class names, material → class, surface → class | ⭐ yes — rejected: the client keeps its own table (a second copy of HROT's data) |
| P-3 | `Thermal` per unit: body, hot end (front / rear), barrel °C from `ThermalScene.Unit` | ⭐ yes — rejected: the client computes heat from engine-running / fire state (a second copy of `ThermalScene.Unit` and the drivers) |
| P-4 | `GroundMark.RiseK` appended, resent as it cools | ⭐ yes |
| P-5 | effect constants (fire, soot, smoke, dust) on `ThermalScene` | ⭐ yes |
| P-6 | gain, palette, resolution, noise and bloom are the client's look; HROT's auto gain stated as the reference | ⭐ yes |
| P-7 | the client shows thermal when its bound device's sensor says so, or by its own map-wide setting | ⭐ yes |
| P-8 | the sun and the moon (direction, irradiance, the moon's illumination) are appended to `Weather`, separate from any sensor view | ✅ the user's (R-160) |

## 9. As-built notes

*(none yet)*

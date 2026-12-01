# DD-038: The thermal view on DPS — HROT's temperatures, so a client draws the same heat picture

| | |
|---|---|
| **Status** | approved rev 2 (R-162); revised by its review (§10); HROT's prerequisites built (§10a); BUILT as T-089 (§9 is the as-built: where it differs from §3 / §10, §9 wins) |
| **Tasks** | T-089 |
| **Rulings honoured** | R-133 (append-only), R-128 (BCL-only `Hrot*` messages), R-146 (HROT gives the meaning, the client the look), R-157 (one HROT rule per derived fact) |
| **Related** | HROT `docs/designs/sensor-view/DESIGN_Sensor_View.md` §5 (thermal: the surface model §5a, per pixel / per unit §5b, the heat image §5c, as built §5d / §5e) and §4a (the moon) · HROT `docs/designs/thermal/DESIGN_Thermal_Drivers.md` (the heat drivers, `ThermalDriversOps`) · DD-037 (a device's view carries its sensor mode; the laser's thermal intensity) · DD-028 (weather) · DD-030 (ground heat marks) · DD-036 (scenario terrain parts and their materials) |
| **Date** | 2026-11-30 |

## 1. Context and goals

HROT draws a THERMAL view (a thermal sight, a map-wide instructor view) from a physical model: every surface class has a temperature from the sun's daily
path, the air, clouds, wind and rain; every unit has a body, a hot end (an engine) and a barrel temperature from its heat drivers; fires, smoke, dust and
ground heat marks add their own. The Unreal client should draw the same picture.

🔒 **User, `2026-11-30`:** *"we shouldn't send the temperature of every single part of HROT entity … That would create an endless stream of changing
temperatures. I think we should somehow replicate the HROT temperature model. At least in a way it could be data driven on the wire, so it stays
independent on what HROT is calculating. But please do not send every temperature."* ⇒ ⭐ **the client RUNS the model; the wire carries its PARAMETERS
(once) and its DRIVERS (on events) — never a temperature stream.** This is HROT's own intent: `ThermalDriversOps` computes heat *"in CLOSED FORM from the
replicated drivers (the decision + its times) … the external image generator solves its own physics from the same drivers"*
(`Fdp.Toolkits/Perception/Signatures/ThermalDriversOps.Signature.cs:5-9`; HROT `DESIGN_Thermal_Drivers.md` §4).

**HROT's model (measured, HROT `unreal-ig` `10339fdc8`) — every piece closed form over named constants:**

| piece | HROT's rule | its inputs |
|---|---|---|
| a class's surface °C | `ThermalScene.ClassTemperatures` (§5a): `T = T_air + α·(Fm + F1·A(τ)·cos(ωt − φ(τ)))` − night cooling × (1 − cloud) × ε, pinned toward the air by evaporation, wind and rain; seen as `ε·T + (1−ε)·T_sky`, `T_sky = T_ground − 25·(1 − cover) − 3·cover` | per class α, τ, ε, pin (`ThermalScene.cs:35-41`); `SunGainKPerWm2 0.04`, `NightCoolK 3`, `NightPinShare 0.5`, `WindDamping 0.15`, `RainFactor 0.4` (`:44`); the day's forcing `DayForcing.Of` (mean + first harmonic, once per sim day and place); the weather now |
| a pixel | `T_flat + sunGain × (N·sun − flat)` | the sun's direction (weather, §3.0) |
| a unit's heat 0..1 | `ThermalDriversOps.SourceHeat` (`ThermalDriversOps.Signature.cs:44-80`): by the source STATE (Off · Idle · Running · Dead · Standing · Moving), warm `1 − e^(−t·warm)` / cool `e^(−t·cool)` since the state's times, the load by speed ÷ reference speed; a dead body × `e^(−t/1800 s)` | the type's `IdleHeat`, `RunningHeat`, `RunningHeatPerSecond`, `CooldownPerSecond`, `ReferenceSpeed`, `HasPowerPlant`; the entity's `HeatSource { State, Since, MotionSince }`, its speed, its death time |
| a unit's °C | `ThermalScene.Unit`: an engine — hull at the surface °C, hot end + heat × 60 K; a body — 28 °C + heat × 6 K, a dead one 34 °C → air; barrel = body + barrel × 120 K; fire ⇒ ≥ 600 °C × intensity | `ClothingC 28, BodyRiseK 6, EngineRiseK 60, BarrelRiseK 120, FireC 600, CoreC 34` (`ThermalScene.cs`) |
| a barrel 0..1 | `BarrelHeat.At`: linear cooling from the last shot, `heat − cool × (now − lastShot)` | the heat at the last shot, its time, the weapon's cooling rate |
| a ground mark 0..1 | `ThermalDriversOps.MarkWarmth`: warmed `1 − e^(−engineOn / 600 s)`, cooling `e^(−rate × since)`, `rate = 3 / ColdAfterSeconds(power class)`, × (1 + 0.1 × wind) , × 2 in rain or snow; drawn as rise K per kind (stand 15, burned 30, imprint 6) | the mark's kind, power class, engine-on seconds, left-at time; the weather |
| effects | fire / jets / burning men 600 °C; soot +80, smoke +5, dust +20 K over the air | constants |

⛔ On DPS today: `Weather` has the ground temperature and humidity but not the AIR temperature, the sun or the moon; no type's thermal parameters except
inside the producer's `TkbType` JSON; no heat-source state, no death time, no barrel shot; `GroundMark` has the stand times but not the engine-on seconds or
the power class.

## 2. Block diagram

```mermaid
flowchart LR
    subgraph ONCE["once per session"]
        TM[ThermalModel: model version, every constant, the class table, material and surface to class]
        TT[ThermalType per entity type: idle, running, warm and cool rates, reference speed, power plant, barrel cooling]
    end
    subgraph SLOW["once per sim day, per weather region"]
        TF[ThermalForcing: the day's mean and first harmonic]
    end
    subgraph EVENTS["on an event only, per entity"]
        HD[HeatDrivers: source state and its two times, death time, the last shot's heat and time]
    end
    W[Weather, appended: air temperature, sun, moon] --> C[client: runs the model each frame]
    TM --> C
    TT --> C
    TF --> C
    HD --> C
    GM[GroundMark, appended: engine-on seconds, power class] --> C
    ES[EntityState: the speed - existing] --> C
    FS[FireSpots, FlameJet, Burning - existing] --> C
```

*What the picture shows:* nothing on the wire changes every frame. Constants come once, the day's forcing once a day, a unit's drivers only when it
starts, stops, moves off, fires, dies or burns; the client turns them into temperatures with the model the contract names.

## 3. Key concepts and decisions

**3.0 The sun and the moon are WEATHER, not thermal** (P-8; 🔒 user: *"we do not put sun into thermal topic. Of course we need the sun and moon in the
weather topics, separately from the thermal view or night view"*, R-160). `Weather` gains (appended, DD-028's topic): `AirTemperatureC`,
`SunElevationDeg`, `SunAzimuthDeg`, `IrradianceWm2`, `MoonElevationDeg`, `MoonAzimuthDeg`, `MoonIllumination` — HROT's `WeatherSample` fields
(`Fdp.Toolkits/Weather/WeatherField.cs:49, 75-89`), used by every view. Sent with the weather on change (the sun's threshold 0.1°).

**3.1 The model is a VERSIONED CONTRACT, its numbers are DATA** (P-1). `ThermalModel` (world, state, once per session): `ModelVersion` (`hrot-thermal/1` —
the formulas of §1 as this design states them; a client that does not know the version shows no thermal), every constant of §1 (the class model's five,
the unit model's six, the corpse rate, the mark model's warm-up, per-kind rise and per-power-class cold-after, the effects' four, the sky's two), and the
CLASS TABLE: per class α, τ, ε, pin, and the maps material → class and surface type → class (HROT's material library and `SurfaceThermalClass`). ⭐ When
HROT retunes a number, the wire carries the new number and the client follows — nothing is hard-coded on the client; a new FORMULA is a new version.

**3.2 The day's forcing** (P-2). `ThermalForcing` (world, state, keyed like `Weather.Id`): HROT's `DayForcing` (the mean and the first harmonic of the
day's sun, sampled 24× — `ThermalScene.cs:104`), sent once per sim day and place (and on a new epoch). The client never samples the sun's daily path.

**3.3 The types** (P-3). `ThermalType` (world, state, keyed by the TKB type, once per session for every type with a thermal state): `HasPowerPlant`,
`IdleHeat`, `RunningHeat`, `WarmRatePerSecond`, `CoolRatePerSecond`, `ReferenceSpeed`, `BarrelCoolPerSecond`, `HotEnd` (front / rear). Typed, so the client
needs no producer JSON.

**3.4 The drivers — on events only** (P-4). `HeatDrivers` (world, state, keyed by the entity): `SourceState`, `Since`, `MotionSince` (HROT's `HeatSource`,
written by HROT on a change only), `DiedAt` (NaN = alive), `BarrelHeatAtShot`, `LastShotAt`. ⭐ HROT changes these only at a decision (engine on / off,
move / stop, death) and at a shot (R-163: a sample per shot, no burst timer), so the sample rate is the event rate — a parked convoy sends nothing for an hour. The speed (the load) is the
client's own (`EntityState`), fire is `FireSpots` / `FlameJet` / `PersonState.Burning` (existing).

**3.5 Ground marks** (P-5). `GroundMark` gains `EngineOnSeconds` and `PowerClass` (appended); with `LeftAt` (existing), the weather and the model's
mark constants, the client computes the warmth as HROT does.

**3.6 Conformance — the client is checked against HROT** (P-6). The gateway's tests write a vector file from HROT's OWN functions (`ThermalScene`,
`ThermalDriversOps`, `BarrelHeat`, `MarkWarmth`) for a grid of inputs (classes over a day, each source state over time, a death, a shot, a mark in calm,
wind and rain) — `docs/clients/thermal-vectors-v1.json`, regenerated with the model version. The client's port must reproduce them within 0.1 K. ⭐ That
is how "independent of what HROT computes" stays the SAME answer: the formulas live on both sides, the numbers on the wire, the vectors prove the match.

**3.7 The picture is the client's look** (P-7). Gain, palette, sensor resolution, noise and bloom (R-146); HROT's auto gain (the coldest class to max(warmest
+ 2, clothing + 4) °C, fixed −10 … 50 °C when off) is stated as the reference. The client shows thermal when its bound device's sensor says so
(DD-037 `DeviceView.Sensor`) or by its own map-wide setting.

## 4. Class diagram

> **As built (§9):** the single `ThermalGather` below is five classes - `ThermalModelData` (model, once), `ThermalForcingGather` (forcing, daily), `ThermalEntityGather` (types once, heat drivers on change), `WeatherDerived` + `WeatherGather` (the sun, moon, cover and swung air) and `GroundMarkGather` (extended) - the topics and HROT classes are as drawn; §9's flowchart is the as-built picture.

```mermaid
classDiagram
    class ThermalScene { <<HROT, existing>> ClassTemperatures SkyC Apparent Unit constants }
    class ThermalDriversOps { <<HROT, existing>> SourceHeat MarkWarmth CorpseCoolPerSecond }
    class BarrelHeat { <<HROT, existing>> At }
    class DayForcing { <<HROT, existing>> Of - once per day and place }
    class HeatSource { <<HROT, existing, replicated>> State Since MotionSince }
    class ThermalGather { <<HrotHost, new>> model once · types once · forcing daily · drivers on change · 0 B steady }
    class ThermalModelTopic { <<DPS>> ModelVersion constants class table }
    class ThermalTypeTopic { <<DPS>> per type parameters }
    class ThermalForcingTopic { <<DPS>> per region, daily }
    class HeatDriversTopic { <<DPS>> per entity, on events }
    class ThermalVectors { <<gateway tests, new>> vectors from HROT's functions }
    ThermalGather ..> ThermalScene : the constants and class table
    ThermalGather ..> DayForcing
    ThermalGather ..> HeatSource
    ThermalGather ..> ThermalModelTopic
    ThermalGather ..> ThermalTypeTopic
    ThermalGather ..> ThermalForcingTopic
    ThermalGather ..> HeatDriversTopic
    ThermalVectors ..> ThermalScene
    ThermalVectors ..> ThermalDriversOps
    ThermalVectors ..> BarrelHeat
```

## 5. Sequence diagram — a tank at night, seen through a thermal sight

```mermaid
sequenceDiagram
    participant H as HROT
    participant G as ThermalGather
    participant C as client
    G->>C: ThermalModel (hrot-thermal/1, constants, class table), ThermalType (tank: idle 0.3, running 1.0, rates)
    G->>C: ThermalForcing (today), Weather (air 6 C, moon up, no sun)
    H->>H: the crew starts the engine - HeatSource Idle since 120 s
    G->>C: HeatDrivers (Idle, Since 120) - one sample
    C->>C: every frame - SourceHeat warms - hot end rises toward the model's value
    H->>H: it fires - a burst ends
    G->>C: HeatDrivers (BarrelHeatAtShot 1.0, LastShotAt 412 s) - one sample
    C->>C: the barrel cools linearly by the type's rate - no further samples
```

## 6. Edge cases and error handling

| case | behaviour |
|---|---|
| a client that does not know `ModelVersion` | shows no thermal (never a wrong one); logs the version |
| a material the session's table lacks | Concrete (HROT's default for an unknown, Sensor View §5c) |
| a weather region | the client takes the region its camera is in (DD-028's rule), else the global one |
| a unit with no `ThermalType` | drawn at the air temperature |
| a late joiner | every state topic is transient-local: it gets the model, the types, the forcing and every entity's drivers at once — the closed form needs no history |
| replay / a seek | the drivers are HROT's recorded components; the gather re-sends at the replay's epoch; the closed form is right at any time |
| pause | sim time stops; the client's model, driven by `SimClock`, holds |

## 7. Test plan

- **Contract:** `ThermalModel`, `ThermalType`, `ThermalForcing`, `HeatDrivers` added; `Weather` (air, sun, moon) and `GroundMark` (engine-on, power
  class) appended; the IDL refresh only gains lines.
- **Host:** the constants and the class table equal HROT's; a `HeatDrivers` sample is sent exactly when HROT's `HeatSource`, death time or last shot changes,
  and never in a steady run (a parked unit for 10 min: 0 samples); 0 B steady.
- **Conformance:** `thermal-vectors-v1.json` generated from HROT's functions, and a REFERENCE port in the gateway's tests (the formulas of §1 over the wire
  data alone) reproducing every vector within 0.1 K — the proof that the wire carries enough; the client runs the same vectors.
- **Acceptance with Unreal:** HROT's thermal frame rails' scenes (`SensorViewFrameRail` TH-4 / TH-5) drawn by the client with the same ordering of
  temperatures.

## 8. Proposals awaiting approval

| | proposal | lean |
|---|---|---|
| P-1 | the model is a versioned contract (`hrot-thermal/1`, the formulas stated here); every number of it is DATA in `ThermalModel` (constants + class table) | ⭐ yes (the user's direction) |
| P-2 | `ThermalForcing` per weather region, once per sim day | ⭐ yes |
| P-3 | `ThermalType` per entity type, typed, once per session | ⭐ yes |
| P-4 | `HeatDrivers` per entity, sent only when HROT's drivers change (a decision, a death, a burst's end) | ⭐ yes — rejected: per-unit temperatures (the user: an endless stream) |
| P-5 | `GroundMark` gains engine-on seconds and power class | ⭐ yes |
| P-6 | conformance vectors from HROT's functions + a reference port in the gateway's tests; the client proves its port on them | ⭐ yes |
| P-7 | the picture is the client's look; thermal shows by the bound device's sensor or the client's own setting | ⭐ yes |
| P-8 | the sun and the moon, and the air temperature, are appended to `Weather` | ✅ the user's (R-160) |

## 10. Independent review (`2026-11-30`) — and what changes

Verdict: *"the data-driven direction is right, but the wire as listed cannot reproduce HROT's numbers."* ✅ Verified: `HeatSource` is written on change
only (`HeatSourceSystem.cs:164, 201-202`) — the event-only claim holds for the source; `ThermalScene`, `ThermalDriversOps`, `BarrelHeat` are public and
reachable from the gateway's tests (the vectors can be generated).

| # | sev | finding (evidence) | ⭐ the change |
|---|---|---|---|
| V-1 | ⛔ blocker | the model reads the DERIVED `WeatherSample` (`Utc`, the swung `GroundTemperatureC`, `DiurnalPhase`, total `CloudOctas` over all layers, `CloudOctasAbove`, `SunElevationDeg`, the wind vector, precipitation — `ThermalScene.cs:143-188`), while DPS `Weather` carries the AUTHORED conditions (the lowest layer's octas, the un-swung ground °C — `WeatherGather.cs:227-236`); ✅ re-checked: DPS carries no scenario UTC | `Weather` gains the derived slow fields per region (total octas, octas above, the swung ground °C, the diurnal phase) beside R-160's sun / moon, and `Session` gains the scenario's UTC anchor — the model then reads exactly what HROT's does |
| V-2 | important | constants missing from "every constant is data" (the air's 2 / 4 K amplitude and 14.5 h peak, the twilight clamp, the cooling `(0.5 + 0.5A)`, the sun floor, the snow cap, the `SourceHeat` fallbacks 5 m/s / 0.05 / 0.02); the pixel rule is `flat + sunGain·(max(0, N·sun) − sinEl)`; an engine hull uses the APPARENT painted-metal °C | the §1 table is rewritten from the code line by line; every literal becomes a named `ThermalModel` field; the conformance vectors catch any one missed |
| V-3 | important | the forcing depends on the cloud cut; HROT recomputes it when `CloudOctasAbove` changes (`SensorView.cs:221-226`, `ThermalBackground.cs:85-88`) | `ThermalForcing` is sent at cut 1 with the peak hour, solar offset and direct-normal share; the client scales it by the cut (linear) |
| V-4 | important | barrels: four MOUNTS per unit, each `HeatAtLastShot` / `LastShotAt` / `CoolPerSecond` (per mount, not per type), written on EVERY shot (`WeaponAmmo.cs:54-87`, `WeaponAmmoMirrorSystem.cs:99-104`); a station weapon's `BarrelHeat` is INTEGRATED every frame (`ThermalHeatSystem.cs:30-44`) — a stream | `HeatDrivers` carries four mount slots; ~~the gather coalesces a burst~~ SUPERSEDED by R-163: a sample per shot (plain change detection; §9); ⏳ HROT prerequisite CE-11083: a station weapon's barrel in closed form too (else it is not sent) |
| V-5 | important | the unit rules omitted: the reference speed substituted below `MoveOffSpeed` 0.2 when Running / Moving; `DiedAt` only for non-engines at `Health ≤ 0`; fire is `FireState.Intensity01(now)`; the speed is `Locomotions.SpeedOf` | the formulas follow `UnitThermalDrivers.Of` / `ThermalPerception.UnitC`, and the vectors are generated from THOSE; `HeatDrivers` gains the fire's start, duration and intensity where `FireSpots` lacks them (a burning man) |
| V-6 | important | ✅ re-checked: HROT has TWO rules for the air °C (`SensorView.cs:228` `GroundTemperatureC`, `ThermalBackground.cs:92` `TemperatureC`) and two class maps (`TerrainLayer3D.cs:298-316` hard-coded vs `materials.json` `surfaceThermalClasses`); the mark K and effect rises live in raylib-linked `EffectLayer.cs:785, 818-832` | ⏳ HROT, ui lane (CE-11082 — the thermal view's owner): one air rule, one class map, the mark and effect constants into Fdp.Toolkits — the gateway sends them as data once there is ONE rule (R-157). ⭐ Unreal builds its thermal rendering meanwhile; the parameters fill in when they land |
| V-7 | minor | marks read the GLOBAL weather (`EffectLayer.cs:806`): the lowest wind level and rain only when `PrecipitationMmPerHour > 0` | stated in the model; the client uses the global `Weather` for marks |

Not verified: `Locomotions.SpeedOf` against the speed DPS carries (measured first in the build).

### 10a. HROT's prerequisites — BUILT by the ui lane (`2026-11-30`, merged into `unreal-ig` at `d88739e86`)

| | as built in HROT (`Fdp.Toolkits/Perception/Signatures/`) | this design uses |
|---|---|---|
| CE-11082 ① | ONE air rule, `ThermalScene.AirC(sample)` = the sample's ground air (`GroundTemperatureC`), used by the view and the AI | the model's air is `AirC`'s (the derived `GroundTemperatureC` that V-1 puts on `Weather`) |
| CE-11082 ② | ONE ground → class map, `ThermalScene.SurfaceClass(materials, surface)` (`DefaultSurfaceClass`; plain ground soil-dry, was Grass on the map) | `ThermalModel`'s surface → class map is `SurfaceClass` over the session's material library |
| CE-11082 ③ | the constants in `ThermalScene`: `StandMarkK 15`, `BurnedMarkK 30`, `ImprintMarkK 6`, the stand's cool share, `CloudRiseK 1`, `DecalRiseK 3`, `SmokeRiseK 5`, `DustRiseK 20`, `FlareTrailRiseK 40`, `SootRiseK 80`, `UnownedBodyRiseK 6` | `ThermalModel` sends all of them |
| CE-11083 | `ThermalDriversOps.StationBarrelHeat`: a station weapon's barrel in closed form from its own `WeaponAmmo` record (the mirror writes it), through `BarrelHeat.At`; `ThermalHeatSystem` retired | a station weapon's barrel rides `HeatDrivers`' mount slots like any mount — no stream |

⇒ the gateway half is buildable now (V-1's weather fields and UTC are the gateway's own addition).

## 9. As-built notes

Built as T-089 against HROT `unreal-ig` `87fbe1c6f` (the HROT of §10a). §10 / §10a still supersede §3 where they differ; this section says what the build did on top of them and where it deviates.

```mermaid
flowchart LR
    subgraph HROT["HROT (editor process)"]
        TS["ThermalScene, ThermalDriversOps, BarrelHeat, GroundHeatMarkRules"]
        UTD["UnitThermalDrivers.Of, WeaponAmmo, PassengerBuffer, HeatSource, ThermalState"]
        WF["WeatherField, SolarPosition, LunarPosition, ScenarioTime"]
        TM["TerrainMaterialLibrary"]
    end
    subgraph GW["HrotHost gathers"]
        MD["ThermalModelData"]
        EG["ThermalEntityGather"]
        WG["WeatherGather + WeatherDerived"]
        FG["ThermalForcingGather"]
        GM["GroundMarkGather (extended)"]
        SC["DisGatewaySystem.GatherScenarioClock"]
    end
    subgraph PL["Plugin.DdsPlayer"]
        TO["DpsThermalOutbound"]
        WO["DpsWeatherOutbound, DpsRoundFlameOutbound, DpsOutbound"]
    end
    TS --> MD
    TM --> MD
    UTD --> EG
    WF --> WG
    WG --> FG
    TS --> FG
    MD -->|HrotThermalModel| TO
    EG -->|HrotThermalType, HrotHeatDrivers| TO
    FG -->|HrotThermalForcing| TO
    WG -->|HrotWeather| WO
    GM -->|HrotGroundMarks| WO
    SC -->|HrotScenarioClock| WO
    TO -->|ThermalModel, ThermalType, ThermalForcing, HeatDrivers| C[client runs hrot-thermal/1]
    WO -->|Weather, GroundMarks, Session| C
```

*What the picture shows:* every thermal number the client needs is a HROT value read by one HROT function; the gateway holds no formula of the model (two inline lines of `WeatherField.At`, see deviation 4, are pinned by a test); the client computes the temperatures.

**What was built (names as the design gives them unless noted).**

| design | built |
|---|---|
| `Weather` appended (R-160, V-1) | `AirTemperatureC` (= `ThermalScene.AirC`: the swung ground temperature), `SunElevationDeg`, `SunAzimuthDeg`, `IrradianceWm2`, `MoonElevationDeg`, `MoonAzimuthDeg`, `MoonIllumination`, `CloudOctasTotal`, `CloudOctasAbove`, `DiurnalPhase`, `ThermalWindSpeedMps`; `WeatherDerived` computes them per area from its own `WeatherConditions`; sent again when the sun / moon move 0.1 degree, the air 0.05 K, the phase 0.005, the moon's lit share 0.005, the irradiance 2 W/m2 |
| `Session` gains the UTC anchor | `Session.ScenarioStartUtcTicks`, from the new pivot message `HrotScenarioClock` (`ScenarioTime.TryClock`), sent when it changes and for a new runtime, as the terrain is |
| `ThermalModel` | `ThermalModelData` (once per world, again when the terrain's material library instance changes): version `hrot-thermal/1`, 47 named constants, the 14-row class table, 18 materials (the library's), 6 surfaces (`ground open scrub forest water` by `ThermalScene.SurfaceClass`, `road` = asphalt as HROT's `ThermalBackground`) |
| `ThermalForcing` | `ThermalForcingGather`: `DayForcing.Of(utc, lat, lon, 1)` per weather area, key (UTC day, lat, lon) |
| `ThermalType` | `ThermalEntityGather`, once per TKB type (again only if its values change) |
| `HeatDrivers` | `ThermalEntityGather`: HROT's `UnitThermalDrivers.Of` for the source and the time of death, `WeaponAmmo` records for the four slots |
| `GroundMark` appended | `EngineOnSeconds`, `PowerClass` (enum `HeatPowerClass`) |
| conformance (P-6) | `ThermalVectors` (generator), `ThermalReferencePort` (the port), `ThermalConformanceTests`; the file is [thermal-vectors-v1.json](../clients/thermal-vectors-v1.json) |
| contract | `AllTopics` 65; enums `HeatSourceKind`, `HeatPowerClass`; the IDL gained lines only |

**Deviations and decisions (each argued).**

1. **Fire is not in `HeatDrivers`** (V-5 asked for the fire's start, length and intensity "where `FireSpots` lacks them"). Measured: HROT's thermal rule reads fire only from `FireState` (`UnitThermalDrivers.Of`), and `FireSpots` already carries exactly that component's spots with `Since`, `Seconds` and `Intensity`, for EVERY holder with a `NetworkIdentity` (a man included). `fire01` is the strongest burning spot; the vectors prove it from `FireSpots`. A man who burns through `EffectState` (`PersonState.Burning`) with no `FireState` is not hot in HROT's own rule; the client draws him at `FireC` by `PersonState.Burning` as the design's effects row says.
2. **No separate swung `GroundTemperatureC`.** `ThermalScene.AirC(sample)` IS the sample's swung ground temperature (§10a), so `AirTemperatureC` is it; `Weather.GroundTemperatureC` stays the authored daily mean and nothing moved.
3. **`ThermalWindSpeedMps` is a gap V-1 did not list.** HROT's thermal sample is taken 1.7 m above the ground (`ThermalBackground.Prepare`), where the surface-wind profile has reduced the authored level's speed; `Weather.WindSpeedMps` is the authored level, so a client using it would be several kelvin off in wind. The new field is `|WeatherField.WindOf(conditions, 1.7, 0)|`. HROT's own 3-D view reads its CAMERA's sample (the wind at the camera's height); the AI's background reads 1.7 m. The wire carries the ground-level one (the AI's, CE-1987): an airborne camera sees the same ground temperatures as a ground one.
4. **Per-area derived values, with two inline lines copied (R-157 named).** HROT computes the derived weather inline in `WeatherField.At`, which blends every contributing area; an area's own values are the same formulas over its own `WeatherConditions`. The cover, the cover above (at 1.7 m), the wind, the sun and moon call HROT's functions (`TotalOctas`, `OctasAbove`, `WindOf`, `SolarPosition`, `LunarPosition`, `ThermalScene.CloudCut`); the irradiance (1361 x sin(elevation) x 0.75 x cut) and the swing (`mean + amplitude x phase`) are two inline lines of `At` the gateway restates in `WeatherDerived`, held equal to `WeatherField.At` by `The_global_weather_message_equals_the_sample_WeatherField_gives_at_the_thermal_height` and `A_region_reads_its_own_conditions_equal_to_the_sample_at_its_centre` over 18 weather / time combinations. **Proposal to the ui lane:** hoist them into `Fdp.Toolkits` beside `AirC` (one rule, then the copy goes).
5. **The literals of HROT's formulas are the gateway's copy, in ONE place.** The air's 2 / 4 K amplitude and 14.5 h peak, the twilight clamp, the cooling's 0.5 + 0.5a, the snow cap, the cloud cut's 0.75 and 3.4, the sky's 25 / 3 K, `SourceHeat`'s 5 m/s / 0.05 / 0.02 and the mark's 3 / 0.1 / 2 are not constants in HROT, so `ThermalModelData.Literals` states each with the HROT line it comes from; the conformance vectors fail when one is wrong (mutation M1). `CloudCutDepth`, `CloudCutExponent` and `MaxOctas` were not in §3.1's list: the client needs them to scale the forcing (V-3).
6. **`ThermalType` has no `BarrelCoolPerSecond`** (V-4: cooling is per mount, it rides each barrel record) and gains `PowerClass`; `ThermalForcing` gains `DayNumber`, `LatitudeDeg`, `LongitudeDeg` (the day it is for and the point).
7. **A sample per shot (R-163, supersedes V-4's burst coalescing).** HROT writes a mount's record on every shot (`WeaponAmmoMirrorSystem`); `ThermalEntityGather` sends a `HeatDrivers` sample whenever the source, the time of death or any of the four barrel records changes, like every other driver. User: the ruling was against streaming temperatures that change on their own while cooling, not against an update per shot. Cooling alone (no shot, no state change) sends nothing; the test `Every_shot_sends_a_sample_...` pins N shots = N samples and ten minutes of cooling = 0.
8. **Four slots, own mounts first, then the carried station weapons** (each passenger's `WeaponAmmo` that `StationBarrelHeat` walks). Only mounts that fired with heat above 0 take a slot (HROT's rule reads 0 for the rest). More than four fired barrels on one carrier: the four with the highest heat after their last shot, a fixed choice between shots (a limit, not exercised by HROT's types today, stated in the topic).
9. **`ThermalModel` is keyless** (one per session, as `Session`); **`ThermalType` is keyed by the TKB type (`long`)**; `ThermalForcing` by `Weather.Id` and withdrawn with the area. A world with no weather entity sends no weather row and so no forcing: a client keeps its own default there, as for the weather (DD-028 §9).
10. **The speed is the HORIZONTAL length of `EntityState.LinearVelocity`** (§10's "not verified", measured 2026-12-01; user: *"use horizontal speed"*). For a vehicle `Locomotions.SpeedOf` reads `|VehicleState.Speed|` (`Locomotion.cs:113`); the car kinematics set `SimVelocity`'s horizontal part to heading × `Speed` on every vehicle path (`CarKinematicsSystem.cs:327, 773, 826`) and add the climb rate as Z (`:1004`), so the 3-D length overstates the load on a slope (+4.4 % on a 30 % grade, ~1-1.5 K at full load). The vectors carry a 30 % grade case. ⚠ HROT's own replica nodes read the 3-D replicated velocity (`Locomotion.cs:108-112`), so HROT itself differs by that factor between the owning node and a replica; the wire follows the owning node.
11. **The truth of the vectors is HROT's consumer.** The generator asserts, for every class case, that `ThermalBackground.Prepare` (the thermal AI's own background) reads the same apparent temperatures as the direct `ClassTemperatures` call it records, and takes the unit numbers from `ThermalPerception.UnitC` on a staged entity, not from a formula. The wire inputs of every vector are the output of the gateway's own gathers and mappers (`DpsWeatherOutbound.Map`, `DpsThermalOutbound.Map`, `DpsRoundFlameOutbound.MapSpots` / `MapMarks`), so a field the gateway forgets to send makes a vector unreproducible.
12. **Marks read the global weather** (V-7): the vectors' mark cases use the empty-outline `Weather`. The effect rises of §10a are sent as data; the effects themselves are drawn by the client.
13. **Single node and cluster alike**: nothing here needs replicated device components (SD-C); the gathers read the world every node has (`HeatSource`, `WeaponAmmo`, `Health`, `FireState` are replicated).

14. **T-090: running gear and exposed skin as `ThermalModel.Extensions`, not `hrot-thermal/2`** (deviation from the handoff, which asked for a new version). HROT's `ThermalScene.Unit` gained `GearC` / `SkinC` (CE-11087; ui `b9e34732b`, pin `4d8996d7e`) without touching the base formulas, so a new version would cut off every v1 client for nothing. `ThermalModel` APPENDS `GearRiseK`, `ExposedSkinC` and `Extensions` (uint mask: 1 = running gear, 2 = exposed skin; this build sends 3), read from `ThermalScene.GearRiseK` / `ExposedSkinC` (never retyped); `ModelVersion` stays `hrot-thermal/1` and a client ignoring a bit keeps drawing (append-only, R-133; the IDL gained 3 lines). The reference port computes `GearHeat` from wire data with the same load / rates / fallbacks as `SourceHeat` (horizontal speed after the move-off rule), and the vectors carry `GearC` / `SkinC` from `ThermalPerception.UnitC` (which returns them) plus four gear cases (driving 5 min, 1 and 5 min after the stop, never moved). The pin bump itself needed no source change.

**Test results of the build:** see the task row of T-089 in `docs/TASKS.md`.

**Not done / open.** (a) The client's acceptance against HROT's frame rails (`SensorViewFrameRail` TH-4 / TH-5) is the Unreal side's. (b) The ui lane's hoist of the two inline `At` lines (deviation 4) and of the literals (deviation 5). (c) ~~`VehicleState` speed~~ - resolved: horizontal speed (deviation 10).

using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fdp.Core;
using Fdp.Modules.Geographic;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Perception.Sensors;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Perception.Signatures;
using Fdp.Toolkit.Terrain;
using Fdp.Toolkit.Weather;
using SimNetGateway.Plugin.DdsPlayer;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>The conformance vectors of the thermal model (DD-038, P-6): the file's shape and the generator that writes it from HROT's OWN functions.</summary>
internal static class ThermalVectors
{
    public const string Version = "hrot-thermal/1";
    public const double ToleranceK = 0.1;

    public static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,   // NaN and -Infinity as the strings "NaN" and "-Infinity"
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public sealed class ClassExpect
    {
        public float[] FlatC { get; set; } = [];
        public float[] SunGainC { get; set; } = [];
        public float[] Emissivity { get; set; } = [];
        public float[] ApparentC { get; set; } = [];
        public float SkyC { get; set; }
        public float AirC { get; set; }
        public float HullC { get; set; }
    }

    public sealed class ClassCase
    {
        public string Name { get; set; } = "";
        /// <summary>The session's scenario start (UTC ticks at simulation time 0) and the simulation time: the UTC is their sum.</summary>
        public long ScenarioStartUtcTicks { get; set; }
        public double SimTime { get; set; }
        public D.Weather Weather { get; set; }
        public D.ThermalForcing Forcing { get; set; }
        public ClassExpect Expect { get; set; } = new();
    }

    public sealed class UnitExpect
    {
        public float BodyC { get; set; }
        public float HotEndC { get; set; }
        public float BarrelC { get; set; }
        /// <summary>The model extensions (T-090): the running gear (bit 1) and the exposed skin (bit 2).</summary>
        public float GearC { get; set; }
        public float SkinC { get; set; }
    }

    public sealed class UnitCase
    {
        public string Name { get; set; } = "";
        /// <summary>The index of the class case whose scene (hull and air temperature) the unit stands in.</summary>
        public int ClassCase { get; set; }
        public D.ThermalType Type { get; set; }
        public D.HeatDrivers Drivers { get; set; }
        /// <summary>The entity's speed: the HORIZONTAL length of <c>EntityState.LinearVelocity</c> (X and Y), m/s.</summary>
        public float Speed { get; set; }
        public double Now { get; set; }
        public D.FireSpots? Fire { get; set; }
        public UnitExpect Expect { get; set; } = new();
    }

    public sealed class MarkExpect
    {
        public float Warmth { get; set; }
        public float RiseK { get; set; }
    }

    public sealed class MarkCase
    {
        public string Name { get; set; } = "";
        public double Now { get; set; }
        /// <summary>The GLOBAL weather (the mark model reads the surface wind and the rain of the world, not of an area).</summary>
        public D.Weather Weather { get; set; }
        public D.GroundMark Mark { get; set; }
        public MarkExpect Expect { get; set; } = new();
    }

    public sealed class File
    {
        public string Model { get; set; } = Version;
        public double ToleranceK { get; set; } = ThermalVectors.ToleranceK;
        public string Hrot { get; set; } = "";
        public string Note { get; set; } = "";
        public D.ThermalModel ThermalModel { get; set; }
        public List<ClassCase> ClassCases { get; set; } = new();
        public List<UnitCase> UnitCases { get; set; } = new();
        public List<MarkCase> MarkCases { get; set; } = new();
    }

    /// <summary>The file as text: the model, then one case per line (so a regenerated file diffs by case).</summary>
    public static string Write(File f)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append("\"Model\": ").Append(JsonSerializer.Serialize(f.Model, Json)).Append(",\n");
        sb.Append("\"ToleranceK\": ").Append(JsonSerializer.Serialize(f.ToleranceK, Json)).Append(",\n");
        sb.Append("\"Hrot\": ").Append(JsonSerializer.Serialize(f.Hrot, Json)).Append(",\n");
        sb.Append("\"Note\": ").Append(JsonSerializer.Serialize(f.Note, Json)).Append(",\n");
        sb.Append("\"ThermalModel\": ").Append(JsonSerializer.Serialize(f.ThermalModel, Json)).Append(",\n");
        Section(sb, "ClassCases", f.ClassCases, true);
        Section(sb, "UnitCases", f.UnitCases, true);
        Section(sb, "MarkCases", f.MarkCases, false);
        sb.Append("}\n");
        return sb.ToString();
    }

    private static void Section<T>(StringBuilder sb, string name, List<T> cases, bool comma)
    {
        sb.Append('"').Append(name).Append("\": [\n");
        for (int i = 0; i < cases.Count; i++)
        {
            sb.Append(JsonSerializer.Serialize(cases[i], Json)).Append(i + 1 < cases.Count ? ",\n" : "\n");
        }

        sb.Append(comma ? "],\n" : "]\n");
    }

    public static File Read(string text) => JsonSerializer.Deserialize<File>(text, Json)!;

    // ---- the generator: HROT's own functions over a grid ------------------------------------------------------------------------

    private static readonly DateTime Summer = new(2026, 6, 21, 0, 0, 0, DateTimeKind.Utc), Winter = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);

    private static readonly (string Name, Func<WeatherConditions> Make)[] Conditions =
    [
        ("clear calm", () => ThermalStage.Weather(meanC: 15f)),
        ("clear wind 6", () => ThermalStage.Weather(meanC: 18f, windMps: 6f)),
        ("broken 4 octas wind 2", () => ThermalStage.Weather(meanC: 12f, octas: 4, windMps: 2f)),
        ("overcast calm", () => ThermalStage.Weather(meanC: 9f, octas: 8)),
        ("overcast rain wind 3", () => ThermalStage.Weather(meanC: 7f, octas: 8, windMps: 3f, precipitation: 2, mmPerHour: 4f)),
        ("clear snow", () => ThermalStage.Weather(meanC: -4f, octas: 2, windMps: 1f, precipitation: 3, mmPerHour: 2f)),
    ];

    private static readonly double[] Hours = [0.0, 3.0, 6.0, 9.0, 11.5, 14.0, 17.0, 21.0];

    public static File Generate()
    {
        var file = new File { Hrot = "unreal-ig 4d8996d7e", Note = "Generated by ThermalConformanceTests from HROT's own functions (ThermalScene, ThermalDriversOps, BarrelHeat) over the wire data of the gateway's own gathers; regenerate with THERMAL_VECTORS_WRITE=1. NaN and -Infinity are the strings \"NaN\" and \"-Infinity\"." };
        bool modelDone = false;
        foreach (var (date, dateName) in new[] { (Summer, "21 June"), (Winter, "21 December") })
        {
            foreach (var (condName, make) in Conditions)
            {
                using var h = new ThermalStage();
                h.Environment(make(), date);
                foreach (double hour in Hours)
                {
                    double simTime = hour * 3600.0;
                    var gathered = Fresh(h, simTime);
                    if (!modelDone)
                    {
                        var model = gathered.Of<HrotThermalModel>().Single();
                        file.ThermalModel = DpsThermalOutbound.Map(in model);
                        modelDone = true;
                    }

                    file.ClassCases.Add(ClassCaseOf(h, gathered, $"{dateName} {condName} at {hour:0.0} h UTC", date, simTime));
                }
            }
        }

        // units: a world per selected scene, every unit scenario standing in it at once
        int[] scenes = [Case(0, 0, 4), Case(0, 1, 0), Case(0, 2, 6), Case(0, 4, 2), Case(0, 5, 5), Case(1, 0, 5), Case(1, 3, 7)];
        foreach (int index in scenes)
        {
            Units(file, index);
        }

        // marks: calm, windy and rainy global weather
        foreach (int index in new[] { Case(0, 0, 4), Case(0, 1, 5), Case(0, 4, 5), Case(1, 5, 2) })
        {
            Marks(file, index);
        }

        return file;
    }

    /// <summary>The index of the class case of (date 0|1, condition, hour).</summary>
    private static int Case(int date, int condition, int hour) => (date * Conditions.Length + condition) * Hours.Length + hour;

    private static Capture Fresh(ThermalStage h, double simTime)
    {
        h.Adapter.Reset(h.World);   // everything is stated again: the wire holds the CURRENT values of this instant, as a late joiner's would
        return h.Gather(simTime);
    }

    private static (double Lat, double Lon) LatLon(ThermalStage h)
    {
        var (lat, lon, _) = ((IGeographicTransform)h.World.GetSingletonManaged<IGeographicTransform>()!).ToGeodetic(Vector3.Zero);
        return (lat, lon);
    }

    /// <summary>HROT's class temperatures at the sample the thermal AI reads (ThermalBackground.Prepare: 1.7 m above a ground at 0), and the same through ThermalBackground itself.</summary>
    private static ClassCase ClassCaseOf(ThermalStage h, Capture gathered, string name, DateTime start, double simTime)
    {
        var weatherMsg = gathered.Of<HrotWeather>().Single(w => w.Id == 9100);
        var forcingMsg = gathered.Of<HrotThermalForcing>().Single(f => f.Id == 9100);
        var wire = DpsWeatherOutbound.Map(in weatherMsg);
        var fz = DpsThermalOutbound.Map(in forcingMsg);

        var s = WeatherField.At(h.World, new Vector3(0f, 0f, 1.7f), ScenarioTime.Utc(h.World), 0f);
        var (lat, lon) = LatLon(h);
        var forcing = ThermalScene.DayForcing.Of(s.Utc, lat, lon, ThermalScene.CloudCut(s.CloudOctasAbove));
        var flat = new float[ThermalScene.ClassCount];
        var gain = new float[ThermalScene.ClassCount];
        var eps = new float[ThermalScene.ClassCount];
        ThermalScene.ClassTemperatures(in s, in forcing, flat, gain, eps);
        float sky = ThermalScene.SkyC(in s);
        var apparent = new float[ThermalScene.ClassCount];
        for (int i = 0; i < apparent.Length; i++)
        {
            apparent[i] = ThermalScene.Apparent(flat[i], eps[i], sky);
        }

        // the thermal AI's own background, prepared by HROT for this world and time, must read the same: the vectors' truth IS what HROT's consumer computes
        var bg = ThermalBackground.Prepare(h.World);
        for (int i = 0; i < apparent.Length; i++)
        {
            if (Math.Abs(bg.ApparentC((ThermalClassId)i) - apparent[i]) > 1e-3f)
            {
                throw new InvalidOperationException($"{name}: ThermalBackground reads {bg.ApparentC((ThermalClassId)i)} for class {i}, the vector's truth {apparent[i]}");
            }
        }

        return new ClassCase
        {
            Name = name,
            ScenarioStartUtcTicks = start.Ticks,
            SimTime = simTime,
            Weather = wire,
            Forcing = fz,
            Expect = new ClassExpect { FlatC = flat, SunGainC = gain, Emissivity = eps, ApparentC = apparent, SkyC = sky, AirC = ThermalScene.AirC(in s), HullC = apparent[(int)ThermalClassId.PaintedMetal] },
        };
    }

    private static void Units(File file, int classIndex)
    {
        var scene = file.ClassCases[classIndex];
        var start = new DateTime(scene.ScenarioStartUtcTicks, DateTimeKind.Utc);
        double now = scene.SimTime;
        var cond = Conditions[classIndex / Hours.Length % Conditions.Length];
        using var h = new ThermalStage();
        h.Environment(cond.Make(), start);

        var specs = new List<(string Name, Entity E, int Id)>();
        int next = 3001;
        Entity Add(string name, long type, ThermalState ts, HeatSource? hs, float speed, Action<Entity>? more = null, Vector3? velocity = null)
        {
            int id = next++;
            var e = h.Unit(id, type, ts, hs, velocity: velocity ?? new Vector3(speed, 0, 0));
            more?.Invoke(e);
            specs.Add((name, e, id));
            return e;
        }

        const long FallbackTank = 0x7A03;
        var fallbackType = ThermalStage.Tank();
        fallbackType.RunningHeatPerSecond = 0f;
        fallbackType.CooldownPerSecond = 0f;
        fallbackType.ReferenceSpeed = 0f;
        static HeatSource S(HeatSourceState state, double since, double motionSince) => ThermalStage.Source(state, since, motionSince);

        Add("tank off 10 min", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Off, now - 600, double.NegativeInfinity), 0f);
        Add("tank idle 2 min after a drive", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Idle, now - 120, now - 900), 0f);
        Add("tank running 30 s at 6 m/s", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Running, now - 30, now - 30), 6f);
        Add("tank running 400 s at full speed", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Running, now - 400, now - 400), 8f);
        // A vehicle on a 30 % grade: the car kinematics set SimVelocity's horizontal part to heading x VehicleState.Speed and add the climb
        // rate as Z (CarKinematicsSystem FinishMove); HROT's load reads |VehicleState.Speed| (Locomotions.SpeedOf), so the wire speed is
        // the HORIZONTAL length of LinearVelocity, never the 3-D one (user 2026-12-01).
        Add("tank running 400 s climbing a 30 % grade at 4 m/s", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Running, now - 400, now - 400), 4f, e =>
        {
            if (!h.World.IsComponentTypeRegistered<CarKinem.Core.VehicleState>()) h.World.RegisterComponent<CarKinem.Core.VehicleState>();
            h.World.AddComponent(e, new CarKinem.Core.VehicleState { Speed = 4f });
        }, velocity: new Vector3(4f, 0f, 1.2f));
        Add("tank running 10 s at 0.1 m/s (read at the reference speed)", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Running, now - 10, now - 10), 0.1f);
        // T-090 running gear (extension bit 1): driving, cooling after the stop, never moved
        Add("tank driving 5 min at 6 m/s (gear)", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Running, now - 300, now - 300), 6f);
        Add("tank 1 min after the stop (gear)", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Idle, now - 60, now - 60), 0f);
        Add("tank 5 min after the stop (gear)", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Idle, now - 300, now - 300), 0f);
        Add("tank that never moved (gear)", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Idle, now - 500, double.NegativeInfinity), 0f);
        Add("tank dead 50 min", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Dead, now - 3000, now - 3000), 0f, e => h.World.SetComponent(e, new Health { Current = 0f, Max = 100f, StateSince = now - 3000 }));
        Add("tank with no source", ThermalStage.TankType, ThermalStage.Tank(), null, 0f);
        Add("tank on the model's fallback rates", FallbackTank, fallbackType, S(HeatSourceState.Running, now - 45, now - 45), 3f);
        Add("tank idle, three barrels fired", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Idle, now - 500, now - 500), 0f, e =>
        {
            h.Burst(e, 0, now - 5, 0.9f, 0.0167f);
            h.Burst(e, 1, now - 40, 0.4f, 0.03f);
            h.Burst(e, 2, now - 200, 0.2f, 0.0167f);
        });
        Add("tank idle with a door gun that fired", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Idle, now - 500, now - 500), 0f, e =>
        {
            var gunner = h.AddHrotEntity(next + 500, new Vector3(0, 0, 0), tkb: ThermalStage.ManType);
            var ammo = WeaponAmmo.Empty();
            ammo.Count = 1;
            ammo.SetBurst(0, 4, now - 30, now - 12, 0.7f, 0.0167f);
            h.World.AddComponent(gunner, ammo);
            var buffer = default(PassengerBuffer);
            buffer.Passengers[0] = gunner;
            buffer.Count = 1;
            h.World.AddComponent(e, buffer);
        });
        Add("tank burning", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Running, now - 60, now - 60), 4f, e =>
        {
            var fire = default(FireState);
            fire.TryAdd(new FireSpot(0f, 0f, 1f, 2f, new SimInstant(now - 20), 300f, 0.7f), now);
            h.World.AddComponent(e, fire);
        });
        Add("tank whose fire has gone out", ThermalStage.TankType, ThermalStage.Tank(), S(HeatSourceState.Idle, now - 400, now - 400), 0f, e =>
        {
            var fire = default(FireState);
            fire.TryAdd(new FireSpot(0f, 0f, 1f, 2f, new SimInstant(now - 400), 300f, 0.9f), now - 400);
            h.World.AddComponent(e, fire);
        });
        Add("man standing 1 min", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Standing, now - 60, double.NegativeInfinity), 0f);
        Add("man standing 45 s after a run", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Standing, now - 45, now - 45), 0f);
        Add("man moving 20 s at 4 m/s", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Moving, now - 20, now - 20), 4f);
        Add("man moving at 2 m/s for 3 min", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Moving, now - 180, now - 180), 2f);
        Add("man moving at 0.05 m/s (read at the reference speed)", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Moving, now - 90, now - 90), 0.05f);
        Add("man dead 10 min", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Standing, now - 700, double.NegativeInfinity), 0f, e => h.World.SetComponent(e, new Health { Current = 0f, Max = 100f, StateSince = now - 600 }));
        Add("man dead 2 h", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Moving, now - 8000, now - 8000), 0f, e => h.World.SetComponent(e, new Health { Current = 0f, Max = 100f, StateSince = now - 7200 }));
        Add("man with a rifle fired 3 s ago", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Standing, now - 300, double.NegativeInfinity), 0f, e => h.Burst(e, 0, now - 3, 0.5f, 0.0167f));
        Add("man burning", ThermalStage.ManType, ThermalStage.Man(), S(HeatSourceState.Moving, now - 30, now - 30), 3f, e =>
        {
            var fire = default(FireState);
            fire.TryAdd(new FireSpot(0f, 0f, 1f, 0.5f, new SimInstant(now - 10), 60f, 1f), now);
            h.World.AddComponent(e, fire);
        });

        var gathered = Fresh(h, now);
        var weather = gathered.Of<HrotWeather>().Single(w => w.Id == 9100);
        // the scene of this world, from the wire the gather just made, must be the class case's: the units stand in the same weather
        if (DpsWeatherOutbound.Map(in weather).AirTemperatureC != scene.Weather.AirTemperatureC)
        {
            throw new InvalidOperationException("the unit world's weather differs from its class case");
        }

        var types = gathered.Of<HrotThermalType>().ToDictionary(t => t.TypeId);
        var drivers = gathered.Of<HrotHeatDrivers>().ToDictionary(d => d.Id);
        var states = gathered.Of<HrotEntityState>().ToDictionary(s => s.Id);
        var spots = gathered.Of<HrotFireSpots>().ToDictionary(s => s.Id);
        foreach (var (name, e, id) in specs)
        {
            ref readonly var ts = ref h.World.GetComponentRO<ThermalState>(e);
            var truth = ThermalPerception.UnitC(h.World, e, in ts, now, scene.Expect.HullC, scene.Expect.AirC, true, true);
            var v = states[id].Velocity;
            file.UnitCases.Add(new UnitCase
            {
                Name = $"{name} ({cond.Name} at {Hours[classIndex % Hours.Length]:0.0} h)",
                ClassCase = classIndex,
                Type = DpsThermalOutbound.Map(types[h.World.GetComponentRO<TkbIdentity>(e).TkbType.Value]),
                Drivers = DpsThermalOutbound.Map(drivers[id]),
                Speed = new Vector2((float)v.X, (float)v.Y).Length(),   // horizontal: see the 30 % grade case
                Now = now,
                Fire = spots.TryGetValue(id, out var f) ? DpsRoundFlameOutbound.MapSpots(in f) : null,
                Expect = new UnitExpect { BodyC = truth.BodyC, HotEndC = truth.HotEndC, BarrelC = truth.BarrelC, GearC = truth.GearC, SkinC = truth.SkinC },
            });
        }
    }

    private static void Marks(File file, int classIndex)
    {
        var scene = file.ClassCases[classIndex];
        var start = new DateTime(scene.ScenarioStartUtcTicks, DateTimeKind.Utc);
        double now = scene.SimTime;
        var cond = Conditions[classIndex / Hours.Length % Conditions.Length];
        using var h = new ThermalStage();
        var conditions = cond.Make();
        h.Environment(conditions, start);

        var truthMarks = new List<HeatMark>();
        var powers = new[] { ThermalPowerClass.Car, ThermalPowerClass.Truck, ThermalPowerClass.Tank, ThermalPowerClass.Aircraft, ThermalPowerClass.NoPowerClass };
        int cell = 5001;
        var pending = default(GroundHeatMarks);
        int n = 0;
        void Flush()
        {
            if (n == 0)
            {
                return;
            }

            pending.Count = (byte)n;
            var e = h.World.CreateEntity();
            h.World.AddComponent(e, new Fdp.Toolkit.Replication.Components.NetworkIdentity(cell++));
            h.World.AddComponent(e, pending);
            pending = default;
            n = 0;
        }

        foreach (var power in powers)
        {
            foreach (float on in new[] { 30f, 600f, 3000f })
            {
                foreach (double ago in new[] { 60.0, 900.0, 3000.0, 6000.0, 9000.0 })
                {
                    var m = new HeatMark(HeatMarkKind.VehicleStand, new Vector2(truthMarks.Count, 2), 0.5f, 8f, 3.5f, HeatMarkEnd.Rear, new SimInstant(now - ago - on - 60), new SimInstant(now - ago), on, power);
                    truthMarks.Add(m);
                    pending.Set(n++, m);
                    if (n == GroundHeatMarks.Capacity)
                    {
                        Flush();
                    }
                }
            }
        }

        var scorch = new HeatMark(HeatMarkKind.BurnedArea, new Vector2(900, 2), 0f, 4f, 4f, HeatMarkEnd.NoHotEnd, new SimInstant(now - 400), new SimInstant(now - 300), 0f, ThermalPowerClass.NoPowerClass);
        var imprint = new HeatMark(HeatMarkKind.BodyImprint, new Vector2(901, 2), 0f, 1.8f, 0.6f, HeatMarkEnd.NoHotEnd, new SimInstant(now - 900), new SimInstant(now - 600), 100f, ThermalPowerClass.NoPowerClass);
        foreach (var m in new[] { scorch, imprint })
        {
            truthMarks.Add(m);
            pending.Set(n++, m);
        }

        Flush();
        var gathered = Fresh(h, now);
        var weatherMsg = gathered.Of<HrotWeather>().Single(w => w.Id == 9100);
        var wire = DpsWeatherOutbound.Map(in weatherMsg);
        int index = 0;
        foreach (var msg in gathered.Of<HrotGroundMarks>().OrderBy(g => g.Id))
        {
            var mapped = DpsRoundFlameOutbound.MapMarks(in msg);
            foreach (var mark in mapped.Marks)
            {
                var truth = truthMarks[index++];
                float warmth = ThermalDriversOps.MarkWarmth(in truth, now, in conditions);
                file.MarkCases.Add(new MarkCase
                {
                    Name = $"{truth.Kind} {truth.PowerClass} on {truth.EngineOnSeconds:0} s left {now - truth.LeftAt.Seconds:0} s ago ({cond.Name})",
                    Now = now,
                    Weather = wire,
                    Mark = mark,
                    Expect = new MarkExpect { Warmth = warmth, RiseK = ThermalScene.MarkRiseK(truth.Kind) * warmth },
                });
            }
        }

        if (index != truthMarks.Count)
        {
            throw new InvalidOperationException($"{index} marks came through of {truthMarks.Count}");
        }
    }
}

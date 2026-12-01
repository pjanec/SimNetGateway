using System.Numerics;
using Fdp.Core;
using Fdp.Modules.Geographic;
using Fdp.Modules.Geographic.Transforms;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Perception.Signatures;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Terrain;
using Fdp.Toolkit.Weather;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>The messages of one gather, by type.</summary>
internal sealed class Capture : IIngressSink
{
    public readonly List<object> All = new();

    public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

    public List<T> Of<T>() => All.OfType<T>().ToList();
}

/// <summary>
/// A HROT world for the thermal view (DD-038, T-089): a World Environment (the weather and the scenario clock), optional weather regions, units with a <c>ThermalState</c>, a <c>HeatSource</c>, barrels and fires, ground heat marks; the geographic
/// frame is a UTM one at 50.0 N 14.4 E (so the sun is where HROT's own thermal tests put it). <see cref="Gather"/> sets HROT's sim clock to the time it is given, gathers the whole adapter and returns the messages.
/// </summary>
internal sealed class ThermalStage : PackHarness
{
    public const double GeoLat = 50.0, GeoLon = 14.4;
    public const long TankType = 0x7A01, ManType = 0x7A02;
    private double _now = 1000;
    private bool _fresh;

    public ThermalStage()
        : base(dis: true)
    {
        Ensure<ThermalState>();
        Ensure<HeatSource>();
        Ensure<WeaponAmmo>();
        Ensure<FireState>();
        Ensure<GroundHeatMarks>();
        Ensure<PassengerBuffer>();
        Ensure<WeatherConditions>();
        Ensure<ScenarioClock>();
        World.RegisterManagedComponent<Hrot.Map.Common.Components.EditablePolyline>();
        World.SetSingletonManaged<IGeographicTransform>(UtmTransform.AtOrigin(GeoLat, GeoLon, 0.0));
        Steps(3);
    }

    private void Ensure<T>()
        where T : unmanaged
    {
        if (!World.IsComponentTypeRegistered<T>())
        {
            World.RegisterComponent<T>();
        }
    }

    /// <summary>The World Environment: the global weather and the scenario clock (UTC at sim time 0).</summary>
    public Entity Environment(WeatherConditions w, DateTime startUtc, int id = 9100)
    {
        var e = World.CreateEntity();
        World.AddComponent(e, new NetworkIdentity(id));
        World.AddComponent(e, new ScenarioClock { StartUtcTicks = startUtc.Ticks });
        World.AddComponent(e, w);
        Env = e;
        return e;
    }

    public Entity Env { get; private set; }

    public void SetStart(DateTime startUtc) => World.SetComponent(Env, new ScenarioClock { StartUtcTicks = startUtc.Ticks });

    public void SetWeather(WeatherConditions w) => World.SetComponent(Env, w);

    public Entity Region(int id, Vector3 origin, Vector2[] points, WeatherConditions w)
    {
        var e = World.CreateEntity();
        World.AddComponent(e, new NetworkIdentity(id));
        World.AddComponent(e, new SimTransform { Position = origin, Rotation = Quaternion.Identity });
        World.SetManagedComponent(e, new Hrot.Map.Common.Components.EditablePolyline { Points = points });
        World.AddComponent(e, w);
        return e;
    }

    /// <summary>A tank-like engine: idle 0.3, running 1.0 at 8 m/s, warm-up 0.05 and cool-down 0.02 per second, hot end at the rear, a tank's power class.</summary>
    public static ThermalState Tank() => new()
    {
        HasPowerPlant = true, IdleHeat = 0.3f, RunningHeat = 1f, RunningHeatPerSecond = 0.05f, CooldownPerSecond = 0.02f, ReferenceSpeed = 8f,
        HotEnd = (byte)HeatMarkEnd.Rear, PowerClass = (byte)ThermalPowerClass.Tank,
    };

    /// <summary>A man: resting clothing, exertion at 4 m/s.</summary>
    public static ThermalState Man() => new()
    {
        HasPowerPlant = false, IdleHeat = 0.2f, RunningHeat = 1f, RunningHeatPerSecond = 0.1f, CooldownPerSecond = 0.05f, ReferenceSpeed = 4f,
    };

    /// <summary>A published unit with a thermal state and (optionally) a heat source.</summary>
    public Entity Unit(int id, long type, ThermalState ts, HeatSource? source = null, Vector3? at = null, Vector3? velocity = null)
    {
        var e = AddHrotEntity(id, at ?? new Vector3(id, 0, 0), tkb: type);
        World.AddComponent(e, ts);
        if (source is { } s)
        {
            World.AddComponent(e, s);
        }

        if (velocity is { } v)
        {
            World.SetComponent(e, new SimVelocity { Linear = v });
        }

        return e;
    }

    public static HeatSource Source(HeatSourceState state, double since, double motionSince = double.NegativeInfinity) => HeatSource.Of(state, new SimInstant(since), new SimInstant(motionSince));

    /// <summary>One mount's burst record on a unit's <c>WeaponAmmo</c> (added when absent).</summary>
    public void Burst(Entity e, int mount, double lastShotAt, float heat, float coolPerSecond)
    {
        var ammo = World.HasComponent<WeaponAmmo>(e) ? World.GetComponentRO<WeaponAmmo>(e) : WeaponAmmo.Empty();
        ammo.Count = (byte)Math.Max(ammo.Count, mount + 1);
        ammo.SetBurst(mount, 1, lastShotAt, lastShotAt, heat, coolPerSecond);
        if (World.HasComponent<WeaponAmmo>(e))
        {
            World.SetComponent(e, ammo);
        }
        else
        {
            World.AddComponent(e, ammo);
        }
    }

    /// <summary>Gathers the whole adapter at simulation time <paramref name="simTime"/> (HROT's clock is set to it first, so the scenario's UTC is start + simTime).</summary>
    public Capture Gather(double simTime)
    {
        if (!_fresh)
        {
            _fresh = true;
            Adapter.Reset(World);   // the harness's own steps already stated the (empty) world: this is the first gather the test reads
        }

        World.SetSingleton(new GlobalTime { TotalTime = simTime, DeltaTime = 0f, TimeScale = 1f, FrameNumber = 1000 });
        var inbound = new InMemoryInbound(new SourceId(99), "test");
        _now += 0.1;
        Adapter.GatherEntities(World, inbound, _now, simTime);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        return sink;
    }

    /// <summary>A weather: the daily mean, clear unless said, calm unless said.</summary>
    public static unsafe WeatherConditions Weather(float meanC = 15f, byte octas = 0, float windMps = 0f, byte precipitation = 0, float mmPerHour = 0f)
    {
        var w = WeatherConditions.Standard;
        w.GroundTemperatureC = meanC;
        w.CloudCount = (byte)(octas > 0 ? 1 : 0);
        w.CloudBaseM[0] = 1500f;
        w.CloudThicknessM[0] = 500f;
        w.CloudOctas[0] = octas;
        w.WindCount = (byte)(windMps > 0f ? 1 : 0);
        w.WindAltitudeM[0] = 10f;
        w.WindFromDeg[0] = 270f;
        w.WindSpeedMps[0] = windMps;
        w.WindGustMps[0] = windMps;
        w.Precipitation = precipitation;
        w.PrecipitationMmPerHour = mmPerHour;
        return w;
    }
}

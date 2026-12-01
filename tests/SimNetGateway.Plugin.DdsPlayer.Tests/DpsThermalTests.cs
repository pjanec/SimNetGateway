using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>
/// DD-038 (T-089) in the plugin, over real DDS: the thermal model (every constant by name, the class table and the maps, bounded), the types, the forcing and the heat drivers become their topics on the world participant, each written when the
/// host sends it and disposed when the host ends it (once); a late client gets the current state; the weather carries the derived sun, moon, cover and swung air; a ground mark carries its engine-on seconds and power class; the session carries
/// the scenario's UTC start.
/// </summary>
public class DpsThermalTests
{
    private static HrotThermalModel Model(int classes = 14, int materials = 3, int surfaces = 6)
    {
        var k = new HrotThermalConstants
        {
            SunGainKPerWm2 = 0.04f, NightCoolK = 3f, NightPinShare = 0.5f, WindDamping = 0.15f, RainFactor = 0.4f, AirAmplitudeMinK = 2f, AirAmplitudeClearExtraK = 4f, AirPeakHour = 14.5f, NightBase = 0.5f,
            NightPerSinElevation = 8f, CoolBase = 0.5f, CoolLagShare = 0.5f, SnowMaxC = 0f, MaxOctas = 8f, CloudCutDepth = 0.75f, CloudCutExponent = 3.4f, SkyClearDropK = 25f, SkyOvercastDropK = 3f, ClothingC = 28f,
            BodyRiseK = 6f, EngineRiseK = 60f, BarrelRiseK = 120f, FireC = 600f, CoreC = 34f, CorpseCoolPerSecond = 1.0 / 1800.0, FallbackReferenceSpeed = 5f, FallbackWarmRate = 0.05, FallbackCoolRate = 0.02,
            MoveOffSpeed = 0.2f, GroundWarmUpSeconds = 600.0, MarkRateNumerator = 3.0, MarkWindRateShare = 0.1, MarkPrecipRateFactor = 2.0, ColdAfterCarSeconds = 3600.0, ColdAfterTruckSeconds = 5400.0,
            ColdAfterDefaultSeconds = 7200.0, StandMarkK = 15f, BurnedMarkK = 30f, ImprintMarkK = 6f, StandCoolShare = 0.6f, CloudRiseK = 1f, DecalRiseK = 3f, SmokeRiseK = 5f, DustRiseK = 20f, FlareTrailRiseK = 40f,
            SootRiseK = 80f, UnownedBodyRiseK = 6f, GearRiseK = 20f, ExposedSkinC = 33f, Extensions = 3u,
        };
        return new HrotThermalModel("hrot-thermal/1", k,
            [.. Enumerable.Range(0, classes).Select(i => new HrotThermalClass((byte)i, "class-" + i, 0.1f * i, 0.5f + i, 0.9f, 0.05f * i))],
            [.. Enumerable.Range(0, materials).Select(i => new HrotThermalNameClass("material-" + i, (byte)(i % 14)))],
            [.. Enumerable.Range(0, surfaces).Select(i => new HrotThermalNameClass("surface-" + i, (byte)(i % 14)))]);
    }

    [Fact]
    public void The_model_reaches_its_topic_with_every_constant_the_class_table_and_the_maps_and_a_late_client_gets_it()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.ThermalModel>(domain, "station-1", _ => "model");
        using var rig = new Rig(domain);
        int writes = 0;
        rig.Transport.ThermalModel.Tap = _ => writes++;

        rig.Send(Model());
        Assert.True(watch.Until(w => w.Alive.Count == 1));
        var m = watch.Alive["model"];
        Assert.Equal("hrot-thermal/1", m.ModelVersion);
        Assert.Equal((0.04f, 3f, 0.5f, 0.15f, 0.4f, 2f, 4f, 14.5f), (m.SunGainKPerWm2, m.NightCoolK, m.NightPinShare, m.WindDamping, m.RainFactor, m.AirAmplitudeMinK, m.AirAmplitudeClearExtraK, m.AirPeakHour));
        Assert.Equal((0.5f, 8f, 0.5f, 0.5f, 0f, 8f, 0.75f, 3.4f, 25f, 3f), (m.NightBase, m.NightPerSinElevation, m.CoolBase, m.CoolLagShare, m.SnowMaxC, m.MaxOctas, m.CloudCutDepth, m.CloudCutExponent, m.SkyClearDropK, m.SkyOvercastDropK));
        Assert.Equal((28f, 6f, 60f, 120f, 600f, 34f, 1.0 / 1800.0), (m.ClothingC, m.BodyRiseK, m.EngineRiseK, m.BarrelRiseK, m.FireC, m.CoreC, m.CorpseCoolPerSecond));
        Assert.Equal((5f, 0.05, 0.02, 0.2f), (m.FallbackReferenceSpeed, m.FallbackWarmRate, m.FallbackCoolRate, m.MoveOffSpeed));
        Assert.Equal((600.0, 3.0, 0.1, 2.0, 3600.0, 5400.0, 7200.0), (m.GroundWarmUpSeconds, m.MarkRateNumerator, m.MarkWindRateShare, m.MarkPrecipRateFactor, m.ColdAfterCarSeconds, m.ColdAfterTruckSeconds, m.ColdAfterDefaultSeconds));
        Assert.Equal((15f, 30f, 6f, 0.6f, 1f, 3f, 5f, 20f, 40f, 80f, 6f), (m.StandMarkK, m.BurnedMarkK, m.ImprintMarkK, m.StandCoolShare, m.CloudRiseK, m.DecalRiseK, m.SmokeRiseK, m.DustRiseK, m.FlareTrailRiseK, m.SootRiseK, m.UnownedBodyRiseK));
        Assert.Equal((20f, 33f, 3u), (m.GearRiseK, m.ExposedSkinC, m.Extensions));
        Assert.Equal(14, m.Classes.Count);
        Assert.Equal((byte.Parse("5"), "class-5", 0.5f, 5.5f, 0.9f, 0.25f), (m.Classes[5].Id, m.Classes[5].Name, m.Classes[5].Absorption, m.Classes[5].InertiaHours, m.Classes[5].Emissivity, m.Classes[5].Pin));
        Assert.Equal([("material-0", (byte)0), ("material-1", (byte)1), ("material-2", (byte)2)], m.Materials.Select(x => (x.Name, x.ClassId)).ToArray());
        Assert.Equal(6, m.Surfaces.Count);

        using var late = new Watch.Watch<D.ThermalModel>(domain, "station-1", _ => "model");
        Assert.True(late.Until(w => w.Alive.Count == 1));
        Assert.Equal(1, writes);   // one write on the world participant, whatever the readers
    }

    [Fact]
    public void The_model_is_bounded_by_its_topic_and_a_long_name_is_cut()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.ThermalModel>(domain, "station-1", _ => "model");
        using var rig = new Rig(domain);
        var model = Model(classes: 20, materials: 90, surfaces: 30) with { ModelVersion = new string('v', 50) };
        rig.Send(model);
        Assert.True(watch.Until(w => w.Alive.Count == 1));
        var m = watch.Alive["model"];
        Assert.Equal((16, 64, 16, 32), (m.Classes.Count, m.Materials.Count, m.Surfaces.Count, m.ModelVersion.Length));
    }

    [Fact]
    public void A_type_a_forcing_and_heat_drivers_reach_their_topics_and_end_once()
    {
        uint domain = Watch.NewDomain();
        using var types = new Watch.Watch<D.ThermalType>(domain, "station-1", t => t.TypeId.ToString());
        using var forcing = new Watch.Watch<D.ThermalForcing>(domain, "station-1", f => f.Id.ToString());
        using var drivers = new Watch.Watch<D.HeatDrivers>(domain, "station-1", d => d.EntityId.ToString());
        using var rig = new Rig(domain);
        int forcingWrites = 0, driverWrites = 0;
        rig.Transport.ThermalForcing.Tap = _ => forcingWrites++;
        rig.Transport.HeatDrivers.Tap = _ => driverWrites++;

        rig.Send(new HrotThermalType(5_000_000_001L, true, 0.3f, 1f, 0.05f, 0.02f, 8f, HrotHeatMarkEnd.Rear, HrotHeatPowerClass.Tank));
        rig.Send(new HrotThermalForcing(9100, 20625, 50.0, 14.4, 160f, 240f, 12.6f, 0.1f, 1020f));
        rig.Send(new HrotHeatDrivers(2001, HrotHeatSource.Running, 120.5, 118.0, double.NaN, new HrotHeatMount(0.8f, 140.25, 0.0167f), HrotHeatMount.None, HrotHeatMount.None, new HrotHeatMount(0.2f, 90.0, 0.03f)));
        Assert.True(types.Until(w => w.Alive.Count == 1) && forcing.Until(w => w.Alive.Count == 1) && drivers.Until(w => w.Alive.Count == 1));

        var t = types.Alive["5000000001"];
        Assert.Equal((true, 0.3f, 1f, 0.05f, 0.02f, 8f, D.HeatMarkEnd.HeatMarkEndRear, D.HeatPowerClass.HeatPowerClassTank), (t.HasPowerPlant, t.IdleHeat, t.RunningHeat, t.WarmRatePerSecond, t.CoolRatePerSecond, t.ReferenceSpeed, t.HotEnd, t.PowerClass));
        var f = forcing.Alive["9100"];
        Assert.Equal((20625, 50.0, 14.4, 160f, 240f, 12.6f, 0.1f, 1020f), (f.DayNumber, f.LatitudeDeg, f.LongitudeDeg, f.MeanWm2, f.AmpWm2, f.PeakSolarHour, f.SolarOffsetHours, f.DniWm2));
        var d = drivers.Alive["2001"];
        Assert.Equal((D.HeatSourceKind.HeatSourceKindRunning, 120.5, 118.0), (d.SourceState, d.Since, d.MotionSince));
        Assert.True(double.IsNaN(d.DiedAt));
        Assert.Equal((0.8f, 140.25, 0.0167f), (d.Mount0.HeatAtLastShot, d.Mount0.LastShotAt, d.Mount0.CoolPerSecond));
        Assert.True(double.IsNegativeInfinity(d.Mount1.LastShotAt) && double.IsNegativeInfinity(d.Mount2.LastShotAt));   // never fired: -infinity survives the wire
        Assert.Equal((0.2f, 90.0), (d.Mount3.HeatAtLastShot, d.Mount3.LastShotAt));

        // an update replaces the state; an ended one is disposed ONCE, and an unknown one writes nothing
        rig.Send(new HrotHeatDrivers(2001, HrotHeatSource.Idle, 150.0, 150.0, 149.0, HrotHeatMount.None, HrotHeatMount.None, HrotHeatMount.None, HrotHeatMount.None));
        Assert.True(drivers.Until(w => w.Alive.TryGetValue("2001", out var x) && x.SourceState == D.HeatSourceKind.HeatSourceKindIdle));
        Assert.Equal(149.0, drivers.Alive["2001"].DiedAt);
        rig.Send(new HrotHeatDriversEnded(2001));
        rig.Send(new HrotHeatDriversEnded(2001));
        rig.Send(new HrotHeatDriversEnded(7777));
        rig.Send(new HrotThermalForcingEnded(9100));
        rig.Send(new HrotThermalForcingEnded(9100));
        Assert.True(drivers.Until(w => w.Alive.Count == 0) && forcing.Until(w => w.Alive.Count == 0));
        Assert.Equal((2, 1), (driverWrites, forcingWrites));   // samples written: the state and its update / the one forcing; a disposal writes no sample and the repeats nothing at all
    }

    [Fact]
    public void The_weather_carries_the_derived_fields_the_ground_mark_its_engine_time_and_the_session_the_scenario_start()
    {
        uint domain = Watch.NewDomain();
        using var weather = new Watch.Watch<D.Weather>(domain, "station-1", w => w.Id.ToString());
        using var marks = new Watch.Watch<D.GroundMarks>(domain, "station-1", g => g.EntityId.ToString());
        using var session = new Watch.Watch<D.Session>(domain, "station-1", _ => "session");
        using var rig = new Rig(domain);

        rig.Send(new HrotWeather(8001, null, 0f, 250f, 6f, 9f, 0, 0f, 8000f, 0f, 0f, 5, 900f, 7.5f, 0.85f,
            AirTemperatureC: 11.25f, SunElevationDeg: 42.5f, SunAzimuthDeg: 181.5f, IrradianceWm2: 612.5f, MoonElevationDeg: -12.5f, MoonAzimuthDeg: 301.25f, MoonIllumination: 0.75f,
            CloudOctasTotal: 5.5f, CloudOctasAbove: 4.5f, DiurnalPhase: -0.5f, ThermalWindSpeedMps: 3.25f));
        Assert.True(weather.Until(w => w.Alive.Count == 1));
        var w = weather.Alive["8001"];
        Assert.Equal((11.25f, 42.5f, 181.5f, 612.5f, -12.5f, 301.25f, 0.75f, 5.5f, 4.5f, -0.5f, 3.25f), (w.AirTemperatureC, w.SunElevationDeg, w.SunAzimuthDeg, w.IrradianceWm2, w.MoonElevationDeg, w.MoonAzimuthDeg, w.MoonIllumination, w.CloudOctasTotal, w.CloudOctasAbove, w.DiurnalPhase, w.ThermalWindSpeedMps));
        Assert.Equal((7.5f, (byte)5), (w.GroundTemperatureC, w.CloudOctas));   // the authored values did not move

        rig.Send(new HrotGroundMarks(5001, [new HrotGroundMark(HrotHeatMarkKind.VehicleStand, new HrotVec3(1, 2, 0), 0.5f, 8f, 3f, HrotHeatMarkEnd.Rear, 10.0, 640.0, 612.5f, HrotHeatPowerClass.Truck)]));
        Assert.True(marks.Until(g => g.Alive.Count == 1));
        var mark = marks.Alive["5001"].Marks[0];
        Assert.Equal((612.5f, D.HeatPowerClass.HeatPowerClassTruck), (mark.EngineOnSeconds, mark.PowerClass));

        rig.Send(new HrotSession(ClusterPhase.Live, true, 1.0, 5.0));
        rig.Send(new HrotScenarioClock(639_000_000_000_000_000L));
        Assert.True(session.Until(s => s.Alive.TryGetValue("session", out var x) && x.ScenarioStartUtcTicks == 639_000_000_000_000_000L));
        rig.Send(new HrotScenarioClock(639_000_000_000_000_000L));   // the same: no new session
        rig.Send(new HrotScenarioClock(639_100_000_000_000_000L));
        Assert.True(session.Until(s => s.Alive["session"].ScenarioStartUtcTicks == 639_100_000_000_000_000L));
    }
}

using System.Numerics;
using System.Reflection;
using Fdp.Core;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Perception.Signatures;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Terrain;
using Fdp.Toolkit.Weather;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Plugin.DdsPlayer;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-038 (T-089): the thermal view's data in the host, on a staged HROT world read through HROT's own readers. The model is HROT's constants and class table (asserted per field against HROT) and goes once; a type's parameters go once; the day's
/// forcing goes once per simulation day and area; a unit's heat drivers go ONLY when they change (a parked unit for ten simulated minutes: one sample; a burst of shots: one sample at the burst's gap); the weather carries the derived sun, moon, cover
/// and swung air, equal to what <c>WeatherField.At</c> gives where one area contributes alone; a ground mark carries its engine-on seconds and power class; the scenario's UTC start goes to the session. Nothing allocates in a steady run.
/// </summary>
public class ThermalGatherTests
{
    private static readonly DateTime Day = new(2026, 6, 21, 0, 0, 0, DateTimeKind.Utc);

    private static ThermalStage Stage(DateTime? start = null, WeatherConditions? w = null)
    {
        var h = new ThermalStage();
        h.Environment(w ?? ThermalStage.Weather(), start ?? Day);
        return h;
    }

    // ---- the model --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_model_is_HROTs_constants_class_table_and_maps_field_by_field()
    {
        using var h = Stage();
        var m = Assert.Single(h.Gather(1.0).Of<HrotThermalModel>());
        Assert.Equal("hrot-thermal/1", m.ModelVersion);

        // every constant, asserted against HROT's own (a constant the test does not know fails the loop below)
        var expected = new Dictionary<string, object>
        {
            [nameof(HrotThermalConstants.SunGainKPerWm2)] = ThermalScene.SunGainKPerWm2,
            [nameof(HrotThermalConstants.NightCoolK)] = ThermalScene.NightCoolK,
            [nameof(HrotThermalConstants.NightPinShare)] = ThermalScene.NightPinShare,
            [nameof(HrotThermalConstants.WindDamping)] = ThermalScene.WindDamping,
            [nameof(HrotThermalConstants.RainFactor)] = ThermalScene.RainFactor,
            [nameof(HrotThermalConstants.AirAmplitudeMinK)] = 2f,
            [nameof(HrotThermalConstants.AirAmplitudeClearExtraK)] = 4f,
            [nameof(HrotThermalConstants.AirPeakHour)] = 14.5f,
            [nameof(HrotThermalConstants.NightBase)] = 0.5f,
            [nameof(HrotThermalConstants.NightPerSinElevation)] = 8f,
            [nameof(HrotThermalConstants.CoolBase)] = 0.5f,
            [nameof(HrotThermalConstants.CoolLagShare)] = 0.5f,
            [nameof(HrotThermalConstants.SnowMaxC)] = 0f,
            [nameof(HrotThermalConstants.MaxOctas)] = 8f,
            [nameof(HrotThermalConstants.CloudCutDepth)] = 0.75f,
            [nameof(HrotThermalConstants.CloudCutExponent)] = 3.4f,
            [nameof(HrotThermalConstants.SkyClearDropK)] = 25f,
            [nameof(HrotThermalConstants.SkyOvercastDropK)] = 3f,
            [nameof(HrotThermalConstants.ClothingC)] = ThermalScene.ClothingC,
            [nameof(HrotThermalConstants.BodyRiseK)] = ThermalScene.BodyRiseK,
            [nameof(HrotThermalConstants.EngineRiseK)] = ThermalScene.EngineRiseK,
            [nameof(HrotThermalConstants.BarrelRiseK)] = ThermalScene.BarrelRiseK,
            [nameof(HrotThermalConstants.FireC)] = ThermalScene.FireC,
            [nameof(HrotThermalConstants.CoreC)] = ThermalScene.CoreC,
            [nameof(HrotThermalConstants.CorpseCoolPerSecond)] = ThermalDriversOps.CorpseCoolPerSecond,
            [nameof(HrotThermalConstants.FallbackReferenceSpeed)] = 5f,
            [nameof(HrotThermalConstants.FallbackWarmRate)] = 0.05,
            [nameof(HrotThermalConstants.FallbackCoolRate)] = 0.02,
            [nameof(HrotThermalConstants.MoveOffSpeed)] = HeatSourceSystem.MoveOffSpeed,
            [nameof(HrotThermalConstants.GroundWarmUpSeconds)] = ThermalDriversOps.GroundWarmUpSeconds,
            [nameof(HrotThermalConstants.MarkRateNumerator)] = 3.0,
            [nameof(HrotThermalConstants.MarkWindRateShare)] = 0.1,
            [nameof(HrotThermalConstants.MarkPrecipRateFactor)] = 2.0,
            [nameof(HrotThermalConstants.ColdAfterCarSeconds)] = GroundHeatMarkRules.ColdAfterSeconds(ThermalPowerClass.Car),
            [nameof(HrotThermalConstants.ColdAfterTruckSeconds)] = GroundHeatMarkRules.ColdAfterSeconds(ThermalPowerClass.Truck),
            [nameof(HrotThermalConstants.ColdAfterDefaultSeconds)] = GroundHeatMarkRules.ColdAfterSeconds(ThermalPowerClass.Tank),
            [nameof(HrotThermalConstants.StandMarkK)] = ThermalScene.StandMarkK,
            [nameof(HrotThermalConstants.BurnedMarkK)] = ThermalScene.BurnedMarkK,
            [nameof(HrotThermalConstants.ImprintMarkK)] = ThermalScene.ImprintMarkK,
            [nameof(HrotThermalConstants.StandCoolShare)] = ThermalScene.StandCoolShare,
            [nameof(HrotThermalConstants.CloudRiseK)] = ThermalScene.CloudRiseK,
            [nameof(HrotThermalConstants.DecalRiseK)] = ThermalScene.DecalRiseK,
            [nameof(HrotThermalConstants.SmokeRiseK)] = ThermalScene.SmokeRiseK,
            [nameof(HrotThermalConstants.DustRiseK)] = ThermalScene.DustRiseK,
            [nameof(HrotThermalConstants.FlareTrailRiseK)] = ThermalScene.FlareTrailRiseK,
            [nameof(HrotThermalConstants.SootRiseK)] = ThermalScene.SootRiseK,
            [nameof(HrotThermalConstants.UnownedBodyRiseK)] = ThermalScene.UnownedBodyRiseK,
            [nameof(HrotThermalConstants.GearRiseK)] = ThermalScene.GearRiseK,
            [nameof(HrotThermalConstants.ExposedSkinC)] = ThermalScene.ExposedSkinC,
            [nameof(HrotThermalConstants.Extensions)] = 3u,   // running gear + exposed skin
        };
        var props = typeof(HrotThermalConstants).GetProperties();
        Assert.Equal(props.Length, expected.Count);   // no constant unasserted, none asserted twice
        foreach (var p in props)
        {
            Assert.True(expected.TryGetValue(p.Name, out var want), $"{p.Name} is not asserted against HROT");
            Assert.True(Equals(want, p.GetValue(m.Constants)), $"{p.Name}: wire {p.GetValue(m.Constants)} HROT {want}");
        }

        // the class table is HROT's arrays, in HROT's order, the thirteen terrain names then the painted hull
        Assert.Equal(ThermalScene.ClassCount, m.Classes.Count);
        for (int i = 0; i < ThermalScene.ClassCount; i++)
        {
            var c = m.Classes[i];
            Assert.Equal((i, ThermalScene.Absorption[i], ThermalScene.InertiaHours[i], ThermalScene.Emissivity[i], ThermalScene.Pin[i]), (c.Id, c.Absorption, c.InertiaHours, c.Emissivity, c.Pin));
            Assert.Equal(i < 13 ? TerrainThermalClass.All[i] : "painted-metal", c.Name);
            if (i < 13)
            {
                Assert.Equal((byte)i, (byte)ThermalScene.FromName(TerrainThermalClass.All[i]));   // the id IS HROT's ThermalClassId
            }
        }

        // the maps: every material of the session's library, and every ground surface through HROT's one surface rule
        var library = TerrainMaterialLibrary.Shared;
        Assert.Equal(library.All.Count, m.Materials.Count);
        foreach (var material in library.All)
        {
            Assert.Equal((byte)ThermalScene.FromName(material.ThermalClass), m.Materials.Single(x => x.Name == material.Name).ClassId);
        }

        foreach (string surface in new[] { "ground", "open", "scrub", "forest", "water" })
        {
            Assert.Equal((byte)ThermalScene.SurfaceClass(library, surface), m.Surfaces.Single(x => x.Name == surface).ClassId);
        }

        Assert.Equal((byte)ThermalClassId.Asphalt, m.Surfaces.Single(x => x.Name == "road").ClassId);
    }

    [Fact]
    public void The_dps_model_carries_every_constant_of_the_pivot_by_name_and_value()
    {
        using var h = Stage();
        var m = Assert.Single(h.Gather(1.0).Of<HrotThermalModel>());
        var dps = DpsThermalOutbound.Map(in m);
        var fields = typeof(D.ThermalModel).GetFields().ToDictionary(f => f.Name);
        foreach (var p in typeof(HrotThermalConstants).GetProperties())
        {
            Assert.True(fields.TryGetValue(p.Name, out var f), $"D.ThermalModel has no {p.Name}");
            Assert.True(Equals(p.GetValue(m.Constants), f!.GetValue(dps)), p.Name);
        }

        // and no DPS constant without a pivot twin: the wire's numbers are exactly HROT's list
        var scalar = fields.Values.Where(f => f.FieldType.IsPrimitive).Select(f => f.Name).ToHashSet();
        Assert.Equal(typeof(HrotThermalConstants).GetProperties().Select(p => p.Name).OrderBy(x => x), scalar.OrderBy(x => x));
        Assert.Equal("hrot-thermal/1", dps.ModelVersion);
        Assert.Equal(m.Classes.Select(c => (c.Id, c.Name)), dps.Classes.Select(c => (c.Id, c.Name)));
        Assert.Equal(m.Materials.Select(c => (c.Name, c.ClassId)), dps.Materials.Select(c => (c.Name, c.ClassId)));
        Assert.Equal(m.Surfaces.Select(c => (c.Name, c.ClassId)), dps.Surfaces.Select(c => (c.Name, c.ClassId)));
    }

    [Fact]
    public void The_model_the_types_and_the_forcing_go_once_and_again_after_a_world_boundary_or_a_new_day()
    {
        using var h = Stage();
        var tank1 = h.Unit(2001, ThermalStage.TankType, ThermalStage.Tank(), ThermalStage.Source(HeatSourceState.Off, 0));
        var tank2 = h.Unit(2002, ThermalStage.TankType, ThermalStage.Tank(), ThermalStage.Source(HeatSourceState.Off, 0));
        h.Unit(2003, ThermalStage.ManType, ThermalStage.Man(), ThermalStage.Source(HeatSourceState.Standing, 0));
        var first = h.Gather(1.0);
        Assert.Single(first.Of<HrotThermalModel>());
        Assert.Equal(new[] { ThermalStage.TankType, ThermalStage.ManType }.OrderBy(x => x), first.Of<HrotThermalType>().Select(t => t.TypeId).OrderBy(x => x));   // a type once, whatever the units
        var forcing = Assert.Single(first.Of<HrotThermalForcing>());
        Assert.Equal(9100, forcing.Id);

        // the same day, hours on: nothing again
        var later = h.Gather(3 * 3600.0);
        Assert.Empty(later.Of<HrotThermalModel>().Cast<object>().Concat(later.Of<HrotThermalType>().Cast<object>()).Concat(later.Of<HrotThermalForcing>().Cast<object>()));

        // the next UTC day: the forcing once, the day number one more
        var tomorrow = Assert.Single(h.Gather(24 * 3600.0 + 60.0).Of<HrotThermalForcing>());
        Assert.Equal(forcing.DayNumber + 1, tomorrow.DayNumber);
        Assert.Empty(h.Gather(24 * 3600.0 + 120.0).Of<HrotThermalForcing>());

        // a world boundary: everything is stated again
        h.Adapter.Reset(h.World);
        var again = h.Gather(24 * 3600.0 + 180.0);
        Assert.Single(again.Of<HrotThermalModel>());
        Assert.Equal(2, again.Of<HrotThermalType>().Count);
        Assert.Single(again.Of<HrotThermalForcing>());

        // a type whose parameters change is stated again, once
        var ts = ThermalStage.Tank();
        ts.IdleHeat = 0.4f;
        h.World.SetComponent(tank1, ts);
        h.World.SetComponent(tank2, ts);
        Assert.Single(h.Gather(24 * 3600.0 + 240.0).Of<HrotThermalType>());
    }

    [Fact]
    public void The_forcing_is_HROTs_day_forcing_at_cloud_cut_one_for_the_area_and_the_day_and_is_withdrawn_with_the_area()
    {
        using var h = Stage(w: ThermalStage.Weather(octas: 8));   // overcast: the forcing is still the clear-sky one (the client scales by the cut)
        var square = new[] { new Vector2(-500, -500), new Vector2(500, -500), new Vector2(500, 500), new Vector2(-500, 500) };
        var region = h.Region(9200, new Vector3(4000, 3000, 0), square, ThermalStage.Weather(octas: 2));
        var sent = h.Gather(5 * 3600.0).Of<HrotThermalForcing>();
        Assert.Equal([9100, 9200], sent.Select(f => f.Id).OrderBy(x => x).ToArray());
        foreach (var f in sent)
        {
            var at = f.Id == 9100 ? Vector3.Zero : new Vector3(4000, 3000, 0);
            var (utc, lat, lon) = WeatherDerived.Where(h.World, at);
            var truth = ThermalScene.DayForcing.Of(utc, lat, lon, 1f);
            Assert.Equal((truth.MeanWm2, truth.AmpWm2, truth.PeakSolarHour, truth.SolarOffsetHours, truth.DniWm2), (f.MeanWm2, f.AmpWm2, f.PeakSolarHour, f.SolarOffsetHours, f.DniWm2));
            Assert.Equal((lat, lon, (int)(Day.Ticks / TimeSpan.TicksPerDay)), (f.LatitudeDeg, f.LongitudeDeg, f.DayNumber));
        }

        h.World.DestroyEntity(region);
        Assert.Equal([9200], h.Gather(5 * 3600.0 + 1).Of<HrotThermalForcingEnded>().Select(e => e.Id).ToArray());
        Assert.Empty(h.Gather(5 * 3600.0 + 2).Of<HrotThermalForcingEnded>());
    }

    // ---- the heat drivers -------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_parked_unit_sends_one_sample_for_ten_simulated_minutes_and_a_change_of_source_sends_one()
    {
        using var h = Stage();
        var tank = h.Unit(2001, ThermalStage.TankType, ThermalStage.Tank(), ThermalStage.Source(HeatSourceState.Off, 12.0, 5.0));
        h.Unit(2002, ThermalStage.ManType, ThermalStage.Man(), ThermalStage.Source(HeatSourceState.Standing, 3.0, double.NegativeInfinity));
        var all = new List<HrotHeatDrivers>();
        for (int t = 100; t <= 700; t++)   // ten simulated minutes at one gather a second
        {
            all.AddRange(h.Gather(t).Of<HrotHeatDrivers>());
        }

        Assert.Equal(2, all.Count);   // the first sight of each, nothing after
        var a = all.Single(x => x.Id == 2001);
        Assert.Equal((HrotHeatSource.Off, 12.0, 5.0), (a.State, a.Since, a.MotionSince));
        Assert.True(double.IsNaN(a.DiedAt));
        Assert.Equal(HrotHeatMount.None, a.Mount0);
        Assert.Equal((HrotHeatSource.Standing, double.NegativeInfinity), (all.Single(x => x.Id == 2002).State, all.Single(x => x.Id == 2002).MotionSince));

        // the crew starts the engine: ONE sample, with the new state and its time
        h.World.SetComponent(tank, ThermalStage.Source(HeatSourceState.Running, 705.0, 705.0));
        var changed = h.Gather(705.5).Of<HrotHeatDrivers>();
        var s = Assert.Single(changed);
        Assert.Equal((2001, HrotHeatSource.Running, 705.0, 705.0), (s.Id, s.State, s.Since, s.MotionSince));
        Assert.Empty(h.Gather(706.0).Of<HrotHeatDrivers>());
    }

    [Fact]
    public void Every_shot_sends_a_sample_with_that_shots_record_and_cooling_alone_sends_nothing()
    {
        using var h = Stage();
        var tank = h.Unit(2001, ThermalStage.TankType, ThermalStage.Tank(), ThermalStage.Source(HeatSourceState.Idle, 10.0, 10.0));
        Assert.Single(h.Gather(199.0).Of<HrotHeatDrivers>());

        const int N = 6;
        var sent = new List<HrotHeatDrivers>();
        for (int i = 0; i < N; i++)   // N shots a tenth of a second apart, each writing HROT's per-shot record (the heat after it)
        {
            double t = 200.0 + 0.1 * i;
            h.Burst(tank, 0, t, 0.1f * (i + 1), 0.0167f);
            sent.AddRange(h.Gather(t).Of<HrotHeatDrivers>());
        }

        Assert.Equal(N, sent.Count);   // plain change detection (R-163): one sample per shot
        for (int i = 0; i < N; i++)
        {
            Assert.Equal((200.0 + 0.1 * i, true), (sent[i].Mount0.LastShotAt, Math.Abs(sent[i].Mount0.HeatAtLastShot - 0.1f * (i + 1)) < 1e-5f));
            Assert.Equal((HrotHeatSource.Idle, 10.0), (sent[i].State, sent[i].Since));
        }

        // the barrel cools for ten simulated minutes: no shot, no state change, no sample
        for (int t = 201; t <= 801; t++)
        {
            Assert.Empty(h.Gather(t).Of<HrotHeatDrivers>());
        }
    }

    [Fact]
    public void Two_own_mounts_and_a_carried_station_weapon_ride_the_four_slots_in_order_and_a_cold_barrel_takes_none()
    {
        using var h = Stage();
        var tank = h.Unit(2001, ThermalStage.TankType, ThermalStage.Tank(), ThermalStage.Source(HeatSourceState.Idle, 10.0));
        h.Burst(tank, 0, 50.0, 0.3f, 0.01f);
        h.Burst(tank, 1, 60.0, 0.0f, 0.01f);   // fired but with no heat: nothing to read
        h.Burst(tank, 2, 70.0, 0.5f, 0.02f);
        // a door gun: a passenger with its own WeaponAmmo, listed in the carrier's PassengerBuffer (what StationBarrelHeat walks)
        var gunner = h.AddHrotEntity(3001, new Vector3(0, 0, 0), tkb: ThermalStage.ManType);
        var ammo = WeaponAmmo.Empty();
        ammo.Count = 1;
        ammo.SetBurst(0, 3, 80.0, 82.0, 0.8f, 0.03f);
        h.World.AddComponent(gunner, ammo);
        var buffer = default(PassengerBuffer);
        buffer.Passengers[0] = gunner;
        buffer.Count = 1;
        h.World.AddComponent(tank, buffer);

        var d = Assert.Single(h.Gather(100.0).Of<HrotHeatDrivers>());
        Assert.Equal(new HrotHeatMount(0.3f, 50.0, 0.01f), d.Mount0);
        Assert.Equal(new HrotHeatMount(0.5f, 70.0, 0.02f), d.Mount1);   // the unfired mount 1 took no slot
        Assert.Equal(new HrotHeatMount(0.8f, 82.0, 0.03f), d.Mount2);   // the carried weapon's own record: its LAST shot
        Assert.Equal(HrotHeatMount.None, d.Mount3);

        // the barrel of HROT's rule at any later time is the hottest of the slots (the closed form every node computes)
        var world = h.World;
        double now = 90.0;
        float station = ThermalDriversOps.StationBarrelHeat(world, tank, now);
        float own = world.GetComponentRO<WeaponAmmo>(tank).HottestBarrelAt(now);
        float slots = MathF.Max(MathF.Max(Fdp.Toolkit.Combat.BarrelHeat.At(d.Mount0.HeatAtLastShot, d.Mount0.LastShotAt, d.Mount0.CoolPerSecond, now), Fdp.Toolkit.Combat.BarrelHeat.At(d.Mount1.HeatAtLastShot, d.Mount1.LastShotAt, d.Mount1.CoolPerSecond, now)),
            Fdp.Toolkit.Combat.BarrelHeat.At(d.Mount2.HeatAtLastShot, d.Mount2.LastShotAt, d.Mount2.CoolPerSecond, now));
        Assert.Equal(MathF.Max(station, own), slots, 5);
    }

    [Fact]
    public void A_dead_body_carries_its_time_of_death_an_engine_does_not_and_a_gone_unit_is_ended_once()
    {
        using var h = Stage();
        var man = h.Unit(2002, ThermalStage.ManType, ThermalStage.Man(), ThermalStage.Source(HeatSourceState.Moving, 5.0, 5.0));
        var tank = h.Unit(2001, ThermalStage.TankType, ThermalStage.Tank(), ThermalStage.Source(HeatSourceState.Running, 5.0, 5.0));
        var first = h.Gather(50.0).Of<HrotHeatDrivers>();
        Assert.All(first, x => Assert.True(double.IsNaN(x.DiedAt)));

        h.World.SetComponent(man, new Health { Current = 0f, Max = 100f, StateSince = 60.0 });
        h.World.SetComponent(tank, new Health { Current = 0f, Max = 100f, StateSince = 60.0 });
        h.World.SetComponent(tank, ThermalStage.Source(HeatSourceState.Dead, 60.0, 60.0));
        var after = h.Gather(61.0).Of<HrotHeatDrivers>();
        Assert.Equal(2, after.Count);
        Assert.Equal(60.0, after.Single(x => x.Id == 2002).DiedAt);                     // a body: its time of death
        Assert.True(double.IsNaN(after.Single(x => x.Id == 2001).DiedAt));                // an engine's death is its Dead state
        Assert.Equal(HrotHeatSource.Dead, after.Single(x => x.Id == 2001).State);

        h.RemoveHrotEntity(man);
        Assert.Equal([2002], h.Gather(62.0).Of<HrotHeatDriversEnded>().Select(e => e.Id).ToArray());
        Assert.Empty(h.Gather(63.0).Of<HrotHeatDriversEnded>());
    }

    // ---- the weather ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_global_weather_message_equals_the_sample_WeatherField_gives_at_the_thermal_height()
    {
        foreach (var (octas, wind, rain) in new[] { ((byte)0, 0f, (byte)0), ((byte)5, 4f, (byte)0), ((byte)8, 9f, (byte)2) })
        {
            foreach (double hour in new[] { 1.0, 5.0, 11.0, 14.5, 19.5, 23.0 })
            {
                using var h = Stage(w: ThermalStage.Weather(meanC: 12f, octas: octas, windMps: wind, precipitation: rain, mmPerHour: rain > 0 ? 3f : 0f));
                var sent = h.Gather(hour * 3600.0).Of<HrotWeather>().Single(x => x.Id == 9100);
                // HROT's own sample at the point the thermal AI reads (ThermalBackground.Prepare): 1.7 m above a ground at 0
                var s = WeatherField.At(h.World, new Vector3(0f, 0f, 1.7f), ScenarioTime.Utc(h.World), 0f);
                Assert.Equal(s.GroundTemperatureC, sent.AirTemperatureC, 3);
                Assert.Equal(ThermalScene.AirC(in s), sent.AirTemperatureC, 3);
                Assert.Equal((float)s.SunElevationDeg, sent.SunElevationDeg, 3);
                Assert.Equal((float)s.SunAzimuthDeg, sent.SunAzimuthDeg, 3);
                Assert.Equal(s.IrradianceWm2, sent.IrradianceWm2, 2);
                Assert.Equal((float)s.MoonElevationDeg, sent.MoonElevationDeg, 3);
                Assert.Equal((float)s.MoonAzimuthDeg, sent.MoonAzimuthDeg, 3);
                Assert.Equal(s.MoonIllumination, sent.MoonIllumination, 4);
                Assert.Equal(s.CloudOctas, sent.CloudOctasTotal, 4);
                Assert.Equal(s.CloudOctasAbove, sent.CloudOctasAbove, 4);
                Assert.Equal(s.DiurnalPhase, sent.DiurnalPhase, 5);
                Assert.Equal(s.Wind.Length(), sent.ThermalWindSpeedMps, 4);
            }
        }
    }

    [Fact]
    public void A_region_reads_its_own_conditions_equal_to_the_sample_at_its_centre()
    {
        using var h = Stage(w: ThermalStage.Weather(meanC: 15f));
        var square = new[] { new Vector2(-500, -500), new Vector2(500, -500), new Vector2(500, 500), new Vector2(-500, 500) };
        var centre = new Vector3(4000, 3000, 0);
        h.Region(9200, centre, square, ThermalStage.Weather(meanC: 2f, octas: 7, windMps: 6f));
        var sent = h.Gather(8 * 3600.0).Of<HrotWeather>().Single(x => x.Id == 9200);
        var s = WeatherField.At(h.World, new Vector3(centre.X, centre.Y, 1.7f), ScenarioTime.Utc(h.World), 0f);   // the region alone contributes at its centre
        Assert.Equal(s.GroundTemperatureC, sent.AirTemperatureC, 3);
        Assert.Equal(s.CloudOctas, sent.CloudOctasTotal, 4);
        Assert.Equal(s.CloudOctasAbove, sent.CloudOctasAbove, 4);
        Assert.Equal(s.Wind.Length(), sent.ThermalWindSpeedMps, 4);
        Assert.Equal((float)s.SunElevationDeg, sent.SunElevationDeg, 3);
        Assert.Equal(s.IrradianceWm2, sent.IrradianceWm2, 2);
    }

    [Fact]
    public void The_weather_is_sent_again_when_the_sun_moves_a_tenth_of_a_degree_and_not_before()
    {
        using var h = Stage();
        double t = 8 * 3600.0;
        var first = h.Gather(t).Of<HrotWeather>().Single();
        Assert.Empty(h.Gather(t + 1.0).Of<HrotWeather>());   // a second: the sun moved ~0.004 degrees
        double elapsed = 1.0;
        int resent = 0;
        float lastSun = first.SunElevationDeg;
        while (resent == 0 && elapsed < 600)
        {
            elapsed += 1.0;
            var again = h.Gather(t + elapsed).Of<HrotWeather>();
            if (again.Count > 0)
            {
                resent = again.Count;
                Assert.True(Math.Abs(again[0].SunElevationDeg - lastSun) < 0.1f + 0.0041f * 1, "sent within one step of the sun");
            }
        }

        Assert.Equal(1, resent);
        Assert.InRange(elapsed, 5.0, 120.0);   // a tenth of a degree is ~25 s of sun, not a gather per frame
    }

    // ---- ground marks and the scenario clock -------------------------------------------------------------------------------------

    [Fact]
    public void A_ground_mark_carries_the_engine_on_seconds_and_the_power_class()
    {
        using var h = Stage();
        var cell = h.World.CreateEntity();
        h.World.AddComponent(cell, new NetworkIdentity(5001));
        var marks = default(GroundHeatMarks);
        marks.Set(0, new HeatMark(HeatMarkKind.VehicleStand, new Vector2(7, 8), 1.5f, 8f, 3.5f, HeatMarkEnd.Front, new SimInstant(30.0), new SimInstant(640.0), 612.5f, ThermalPowerClass.Truck));
        marks.Set(1, new HeatMark(HeatMarkKind.BurnedArea, new Vector2(1, 2), 0f, 4f, 4f, HeatMarkEnd.NoHotEnd, new SimInstant(10.0), new SimInstant(20.0), 0f, ThermalPowerClass.NoPowerClass));
        marks.Count = 2;
        h.World.AddComponent(cell, marks);
        var sent = Assert.Single(h.Gather(700.0).Of<HrotGroundMarks>());
        Assert.Equal((612.5f, HrotHeatPowerClass.Truck), (sent.Marks[0].EngineOnSeconds, sent.Marks[0].PowerClass));
        Assert.Equal((0f, HrotHeatPowerClass.Unknown), (sent.Marks[1].EngineOnSeconds, sent.Marks[1].PowerClass));
    }

    [Fact]
    public void The_scenario_start_goes_to_the_session_when_it_changes_and_again_for_a_new_runtime()
    {
        using var h = Stage(start: new DateTime(2026, 11, 3, 4, 5, 6, DateTimeKind.Utc));
        var inbound = new InMemoryInbound(new SimNetGateway.Engine.SourceId(99), "test");
        h.System.GatherScenarioClock(h.World, inbound);
        h.System.GatherScenarioClock(h.World, inbound);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        Assert.Equal(new DateTime(2026, 11, 3, 4, 5, 6, DateTimeKind.Utc).Ticks, Assert.Single(sink.Of<HrotScenarioClock>()).StartUtcTicks);

        h.SetStart(Day);
        h.System.GatherScenarioClock(h.World, inbound);
        inbound.Drain(sink, int.MaxValue);
        Assert.Equal(2, sink.Of<HrotScenarioClock>().Count);
        Assert.Equal(Day.Ticks, sink.Of<HrotScenarioClock>()[1].StartUtcTicks);
    }

    // ---- steady state -------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_steady_run_of_the_thermal_gathers_sends_nothing_and_allocates_nothing()
    {
        using var h = Stage(w: ThermalStage.Weather(octas: 3, windMps: 2f));
        var tank = h.Unit(2001, ThermalStage.TankType, ThermalStage.Tank(), ThermalStage.Source(HeatSourceState.Idle, 10.0, 10.0));
        h.Burst(tank, 0, 50.0, 0.4f, 0.01f);
        var man = h.Unit(2002, ThermalStage.ManType, ThermalStage.Man(), ThermalStage.Source(HeatSourceState.Standing, 3.0));
        var entities = new ThermalEntityGather();
        var weather = new WeatherGather();
        var model = new ThermalModelData();
        var inbound = new InMemoryInbound(new SimNetGateway.Engine.SourceId(99), "test");
        h.World.SetSingleton(new GlobalTime { TotalTime = 100.0, TimeScale = 1f });
        var (e1, e2) = (tank, man);

        void Run(double t)
        {
            entities.Begin();
            entities.Gather(h.World, e1, 2001, ThermalStage.TankType, t, inbound);
            entities.Gather(h.World, e2, 2002, ThermalStage.ManType, t, inbound);
            entities.End(inbound);
            weather.Gather(h.World, inbound);
            model.Gather(h.World, inbound);
        }

        for (int i = 0; i < 5; i++)
        {
            Run(100.0);   // the first sight of everything
        }

        inbound.Drain(new Capture(), int.MaxValue);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            Run(100.0 + i * 0.001);   // the sim clock stands (the sun does not move a step): a steady gather
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        Assert.Empty(sink.All);
        Assert.True(allocated == 0L, $"{allocated} B in 200 steady gathers");
    }
}

using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Behavior.Devices;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Time;
using Fdp.Toolkit.Weather;
using Hrot.Map.Common;
using Hrot.Map.Common.Components;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using Quaternion = System.Numerics.Quaternion;
using Stage = SimNetGateway.HrotHost.Tests.DeviceStationTests.Stage;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-037 (T-088): the lasers that are on. HROT's real designator turns its laser on from a HUD press (the click rule, the encoder, the device's logic); the gather sends HROT's <c>LaserPointing</c> / <c>LaserSpot</c> with the beam and
/// spot brightness of the ONE visibility rule <c>LaserVisibility</c> evaluated for each sensor with the haze of the weather AT THE EMITTER: the eye sees none of a 1 064 nm designator, night vision a little (0.25), thermal nothing; an
/// eye-safe rangefinder is not sent; a laser that goes off is ended once; a steady laser sends nothing between its beats and allocates nothing. A seeded random test pins the intensities against the rule for random band, power, strength and haze.
/// </summary>
public class LaserGatherTests
{
    private const int Seat1 = PackHarness.LocalNodeId | (1 << 16);

    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

        public List<T> Of<T>() => All.OfType<T>().ToList();
    }

    private static double _now = 5_000;

    private static Capture Gather(Stage h, double advance = 0.1)
    {
        var inbound = new InMemoryInbound(new SourceId(99), "test");
        _now += advance;
        h.Adapter.GatherEntities(h.World, inbound, _now, 1.0);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        return sink;
    }

    private static void Environment(Stage h, float visibilityM, float humidity)
    {
        if (!h.World.IsComponentTypeRegistered<WeatherConditions>())
        {
            h.World.RegisterComponent<WeatherConditions>();
        }

        if (!h.World.IsComponentTypeRegistered<ScenarioClock>())
        {
            h.World.RegisterComponent<ScenarioClock>();
        }

        var w = WeatherConditions.Standard;
        w.VisibilityM = visibilityM;
        w.RelativeHumidity = humidity;
        var e = h.World.CreateEntity();
        h.World.AddComponent(e, new NetworkIdentity(9100));
        h.World.AddComponent(e, ScenarioClock.Default);
        h.World.AddComponent(e, w);
    }

    private static Entity Emitter(Stage h, int id, byte band, float power, Vector3 at, Vector3 direction = default)
    {
        var e = h.World.CreateEntity();
        h.World.AddComponent(e, new NetworkIdentity(id));
        h.World.AddComponent(e, new SimTransform { Position = at, Rotation = Quaternion.Identity });
        h.World.AddComponent(e, new LaserPointing { On = 1, Band = band, Power = power, Direction = direction, Seq = 1 });
        return e;
    }

    private static void Spot(Stage h, Entity e, bool preview, params (Vector3 At, float Range, float Strength)[] points)
    {
        var spot = new LaserSpot { Count = (byte)points.Length, Preview = (byte)(preview ? 1 : 0), PointingSeq = 1 };
        for (int i = 0; i < points.Length; i++)
        {
            spot.Points[i] = new LaserSpotPoint { Point = points[i].At, Range = points[i].Range, Strength = points[i].Strength, Hit = Entity.Null, Part = -1 };
        }

        if (h.World.HasComponent<LaserSpot>(e))
        {
            h.World.SetComponent(e, spot);
        }
        else
        {
            h.World.AddComponent(e, spot);
        }
    }

    /// <summary>The rule, evaluated here for the same inputs: what a client must draw for each sensor.</summary>
    private static (float Eye, float Night, float Thermal) Beam(Stage h, byte band, float power, Vector3 origin)
    {
        var weather = WeatherField.At(h.World, origin);
        float aerosol = LaserVisibility.Aerosol(weather.VisibilityM, weather.RelativeHumidity);
        return (LaserVisibility.Beam(band, power, ViewSensor.Eye, aerosol), LaserVisibility.Beam(band, power, ViewSensor.NightVision, aerosol), LaserVisibility.Beam(band, power, ViewSensor.Thermal, aerosol));
    }

    [Fact]
    public void A_designator_painting_a_target_is_sent_with_the_visibility_rules_intensities_eye_nothing_night_vision_faint_thermal_nothing()
    {
        using var h = new Stage();
        h.Play(0, 2001, Seat1);
        var designator = h.AddDevice(5003, TkbEntityTypes.Device_LaserDesignator, Seat1, new Vector3(10, 20, 0));
        Environment(h, 3_000f, 0.9f);
        h.Steps(3);

        // POWER then LASE through the seat's control frame: HROT's own click rule, the device's own logic
        var def = h.Def(TkbEntityTypes.Device_LaserDesignator);
        var power = def.ButtonOf("POWER");
        var lase = def.ButtonOf("LASE");
        h.Seat().Control(DeviceStationTests.Ctl(1, viewed: 5003, presses: [new DevicePress(5003, HrotDeviceElementKind.Button, (byte)power, 1), new DevicePress(5003, HrotDeviceElementKind.Button, (byte)lase, 1)]));
        h.Steps(3);
        var pointing = h.World.GetComponentRO<LaserPointing>(designator);
        Assert.Equal((1, LaserBands.Designator), ((int)pointing.On, pointing.Band));
        var at = new Vector3(110, 20, 0);
        float strength = LaserSpots.StrengthAt(pointing.Power, 100f);
        Spot(h, designator, false, (at, 100f, strength));   // the muscle's answer

        var laser = Assert.Single(Gather(h).Of<HrotLaser>());
        Assert.True(DevicePoses.TryWorld(h.World, designator, out var origin, out var rotation));
        Assert.Equal((5003, (byte)2, false), (laser.Id, laser.Band, laser.Preview));
        Assert.Equal(new HrotVec3(origin.X, origin.Y, origin.Z), laser.Origin);
        var forward = Vector3.Normalize(Vector3.Transform(Vector3.UnitX, rotation));
        Assert.Equal((forward.X, forward.Y, forward.Z), ((float)laser.Direction.X, (float)laser.Direction.Y, (float)laser.Direction.Z));
        var (eye, night, thermal) = Beam(h, pointing.Band, pointing.Power, origin);
        Assert.Equal((eye, night, thermal), (laser.BeamEye, laser.BeamNight, laser.BeamThermal));
        Assert.Equal(0f, laser.BeamEye);   // a 1 064 nm designator: the eye sees nothing
        Assert.True(laser.BeamNight > 0f);   // night vision does, through the haze
        Assert.Equal(0f, laser.BeamThermal);
        Assert.Equal(WeatherField.At(h.World, origin).VisibilityM, laser.FadeLengthM);   // it fades over the visibility at the emitter
        Assert.Equal(3_000f, laser.FadeLengthM, 1);
        Assert.Equal(LaserSpots.MaxRangeM, laser.MaxRangeM);
        var p = Assert.Single(laser.Points);
        Assert.Equal((new HrotVec3(110, 20, 0), 100f), (p.At, p.RangeM));
        Assert.Equal((LaserVisibility.Spot(2, strength, ViewSensor.Eye), LaserVisibility.Spot(2, strength, ViewSensor.NightVision), LaserVisibility.Spot(2, strength, ViewSensor.Thermal)), (p.SpotEye, p.SpotNight, p.SpotThermal));
        Assert.Equal((0f, 0.25f * strength, 0f), (p.SpotEye, p.SpotNight, p.SpotThermal));

        // the seat's own press turns it off (the gateway's own frames gather too, so its end is told in the steps: the bare emitter below pins the end message)
        h.Seat().Control(DeviceStationTests.Ctl(2, viewed: 5003, presses: [new DevicePress(5003, HrotDeviceElementKind.Button, (byte)power, 2), new DevicePress(5003, HrotDeviceElementKind.Button, (byte)lase, 1)]));
        h.Steps(3);
        Assert.Equal(0, h.World.GetComponentRO<LaserPointing>(designator).On);
        Assert.Empty(Gather(h).Of<HrotLaser>());
    }

    [Fact]
    public void An_eye_safe_rangefinders_laser_is_never_sent_and_a_visible_one_is_seen_by_the_eye()
    {
        using var h = new Stage();
        var finder = Emitter(h, 7001, LaserBands.EyeSafeRangefinder, 1f, Vector3.Zero);
        Spot(h, finder, false, (new Vector3(500, 0, 0), 500f, 0.8f));
        var visible = Emitter(h, 7002, LaserBands.Visible, 1f, Vector3.Zero);
        var all = Gather(h);
        Assert.DoesNotContain(all.Of<HrotLaser>(), l => l.Id == 7001);   // band 1: no sensor sees it
        var seen = Assert.Single(all.Of<HrotLaser>());
        Assert.Equal(7002, seen.Id);
        Assert.True(seen.BeamEye > 0f && seen.BeamNight > 0f);
        Assert.Empty(seen.Points);   // no spot: the beam runs HROT's max range along the direction
        Assert.Equal((LaserSpots.MaxRangeM, new HrotVec3(1, 0, 0)), (seen.MaxRangeM, seen.Direction));
        _ = visible;
    }

    [Fact]
    public void A_steady_laser_sends_nothing_between_its_beats_a_move_beyond_the_threshold_is_one_sample_and_pause_marks_the_preview()
    {
        using var h = new Stage();
        var e = Emitter(h, 7003, LaserBands.NearInfrared, 0.5f, new Vector3(5, 5, 1), new Vector3(1, 1, 0));
        Spot(h, e, false, (new Vector3(50, 50, 1), 70f, 0.4f));
        double t0 = _now + 100;   // a fresh second
        _now = t0;
        Assert.Single(Gather(h, 0.0).Of<HrotLaser>());
        Assert.Empty(Gather(h, 0.05).Of<HrotLaser>());   // the same second, nothing moved
        h.World.SetComponent(e, new SimTransform { Position = new Vector3(5.004f, 5, 1), Rotation = Quaternion.Identity });
        Assert.Empty(Gather(h, 0.05).Of<HrotLaser>());   // 4 mm: inside the threshold
        h.World.SetComponent(e, new SimTransform { Position = new Vector3(6, 5, 1), Rotation = Quaternion.Identity });
        Assert.Single(Gather(h, 0.05).Of<HrotLaser>());   // a metre: one sample
        Assert.Empty(Gather(h, 0.05).Of<HrotLaser>());
        Assert.Single(Gather(h, 1.5).Of<HrotLaser>());   // the heartbeat of the next second
        Spot(h, e, true, (new Vector3(50, 50, 1), 70f, 0.4f));   // the muscle in pause: a preview
        var preview = Assert.Single(Gather(h, 0.05).Of<HrotLaser>());
        Assert.True(preview.Preview);
        Spot(h, e, true, (new Vector3(50, 50, 1), 70f, 0.4f), (new Vector3(60, 50, 1), 80f, 0.3f));   // a second point: the chain origin to 1 to 2
        Assert.Equal(2, Assert.Single(Gather(h, 0.05).Of<HrotLaser>()).Points.Count);
        h.World.SetComponent(e, new LaserPointing { On = 0, Band = LaserBands.NearInfrared, Power = 0.5f });
        Assert.Equal([new HrotLaserEnded(7003)], Gather(h, 0.05).Of<HrotLaserEnded>());
        h.World.DestroyEntity(e);
        Assert.Empty(Gather(h, 0.05).Of<HrotLaserEnded>());
    }

    [Fact]
    public void Random_lasers_carry_the_rules_intensities_for_every_band_power_strength_and_haze()
    {
        var rng = new Random(37);
        using var h = new Stage();
        Environment(h, 4_000f, 0.5f);
        var env = h.World.Query().With<WeatherConditions>().Build();
        var weatherEntity = default(Entity);
        foreach (var w in env)
        {
            weatherEntity = w;
        }

        for (int i = 0; i < 120; i++)
        {
            var conditions = WeatherConditions.Standard;
            conditions.VisibilityM = rng.Next(3) == 0 ? 50_000f : rng.Next(50, 20_000);
            conditions.RelativeHumidity = (float)rng.NextDouble();
            h.World.SetComponent(weatherEntity, conditions);
            byte band = (byte)rng.Next(0, 5);   // 4 is a band no table knows
            float power = (float)rng.NextDouble();
            var at = new Vector3(rng.Next(-500, 500), rng.Next(-500, 500), rng.Next(0, 30));
            var dir = Vector3.Normalize(new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) + new Vector3(0.001f, 0, 0));
            var e = Emitter(h, 7100 + i, band, power, at, dir);
            int points = rng.Next(0, 5);
            var spots = Enumerable.Range(0, points).Select(k => (at + new Vector3(10 * (k + 1), 0, 0), 10f * (k + 1), (float)rng.NextDouble())).ToArray();
            if (points > 0)
            {
                Spot(h, e, rng.Next(2) == 0, spots);
            }

            var sent = Gather(h).Of<HrotLaser>().SingleOrDefault(l => l.Id == 7100 + i);
            bool anySees = LaserVisibility.Table(band, ViewSensor.Eye) + LaserVisibility.Table(band, ViewSensor.NightVision) > 0f;
            if (!anySees || power <= 0f)
            {
                Assert.True(sent.Id == 0, $"band {band}: nothing sees it, nothing is sent");
            }
            else
            {
                Assert.Equal(7100 + i, sent.Id);
                var (eye, night, thermal) = Beam(h, band, power, at);
                Assert.Equal((eye, night, thermal), (sent.BeamEye, sent.BeamNight, sent.BeamThermal));
                Assert.Equal(0f, sent.BeamThermal);   // thermal sees no laser of these bands
                float vis = conditions.VisibilityM;
                Assert.Equal(vis > 0f && float.IsFinite(vis) ? WeatherField.At(h.World, at).VisibilityM : 0f, sent.FadeLengthM);
                Assert.Equal(points, sent.Points.Count);
                for (int k = 0; k < points; k++)
                {
                    float s = spots[k].Item3;
                    Assert.Equal((LaserVisibility.Spot(band, s, ViewSensor.Eye), LaserVisibility.Spot(band, s, ViewSensor.NightVision), LaserVisibility.Spot(band, s, ViewSensor.Thermal)),
                        (sent.Points[k].SpotEye, sent.Points[k].SpotNight, sent.Points[k].SpotThermal));
                }
            }

            h.World.DestroyEntity(e);
            Gather(h);   // its end
        }
    }

    [Fact]
    public void A_steady_laser_allocates_nothing()
    {
        using var h = new Stage();
        var e = Emitter(h, 7200, LaserBands.Designator, 1f, new Vector3(5, 5, 1), new Vector3(1, 0, 0));
        Spot(h, e, false, (new Vector3(50, 5, 1), 45f, 0.6f));
        var gather = new LaserGather();
        var inbound = new InMemoryInbound(new SourceId(98), "test");
        var sink = new Capture();
        void Frame()
        {
            gather.Begin();
            gather.Gather(h.World, inbound, 1_000.25);   // the same second
            gather.End(inbound);
        }

        Frame();
        inbound.Drain(sink, int.MaxValue);
        Assert.Single(sink.Of<HrotLaser>());
        for (int i = 0; i < 5; i++) Frame();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) Frame();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        inbound.Drain(sink, int.MaxValue);
        Assert.Single(sink.Of<HrotLaser>());   // nothing more was sent
    }
}

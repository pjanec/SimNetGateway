using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Behavior.Devices;
using Fdp.Toolkit.Weather;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-037 (T-088): the lasers that are on. HROT forwards two components of an emitting device, <c>LaserPointing</c> (what it points: on, band, power, direction in the device's frame) and <c>LaserSpot</c> (where the muscle traced it:
/// up to four points, <c>Preview</c> in pause), and ONE visibility rule decides who sees what: <c>LaserVisibility.Beam(band, power, sensor, aerosol)</c> / <c>.Spot(band, strength, sensor)</c> with the haze of the weather AT THE EMITTER
/// (<c>Aerosol(visibilityM, humidity)</c>). The gather evaluates that rule once per sensor (eye, night vision, thermal) and sends the three numbers, so a client never holds the band table: it draws with the intensity of its view's
/// sensor. The origin and direction are HROT's own (<c>DevicePoses.TryWorld</c> with <c>LaserPointing.Direction</c>, as the muscle traces and HROT's <c>LaserLayer3D</c> draws); the beam's fade length is the visibility, and with no spot the
/// beam runs <c>LaserSpots.MaxRangeM</c> along the direction (sent as the field). An eye-safe rangefinder (band 1) and any band no sensor sees are not sent. Sent when the laser comes on, when anything moves beyond a threshold
/// (the inputs are QUANTISED - a centimetre, half a thousandth of a unit direction, a 255th of an intensity - and compared exactly, <see cref="PerEntitySent{TInputs}"/>) and once a second (the second is an input); the end of a laser
/// (off, band hidden, device gone) is sent once. A steady laser allocates nothing and sends nothing between beats. Main thread only.
/// </summary>
internal sealed class LaserGather
{
    private readonly record struct QPoint(int X, int Y, int Z, int RangeCm, byte Eye, byte Night, byte Thermal);

    private readonly record struct Inputs(int OX, int OY, int OZ, int DX, int DY, int DZ, byte Band, bool Preview, byte BeamEye, byte BeamNight, byte BeamThermal, int Fade, int Count,
        QPoint P0, QPoint P1, QPoint P2, QPoint P3, long Beat);

    private static readonly Func<int, HrotLaserEnded> Ended = id => new HrotLaserEnded(id);

    private readonly PerEntitySent<Inputs> _sent = new();
    private EntityRepository? _queryWorld;
    private EntityQuery? _query;

    public void Clear() => _sent.Clear();

    public void Begin() => _sent.Begin();

    /// <summary>Gathers the lasers of this frame; <paramref name="now"/> is the gateway clock in seconds (its whole seconds are the heartbeat).</summary>
    public void Gather(EntityRepository world, InMemoryInbound inbound, double now)
    {
        if (world.IsComponentTypeRegistered<LaserPointing>())
        {
            if (!ReferenceEquals(world, _queryWorld))
            {
                _queryWorld = world;
                _query = world.Query().With<LaserPointing>().Build();
            }

            bool spots = world.IsComponentTypeRegistered<LaserSpot>();
            foreach (var e in _query!)
            {
                ref readonly var p = ref world.GetComponentRO<LaserPointing>(e);
                if (p.On == 0 || p.Power <= 0f || SeenBy(p.Band) <= 0f)
                {
                    continue;
                }

                int id = (int)OperatedDevices.NetIdOf(world, e);
                if (id == 0 || !DevicePoses.TryWorld(world, e, out var origin, out var rotation))
                {
                    continue;
                }

                var local = p.Direction.LengthSquared() > 1e-12f ? Vector3.Normalize(p.Direction) : Vector3.UnitX;
                var dir = Vector3.Normalize(Vector3.Transform(local, rotation));
                var weather = WeatherField.At(world, origin);
                float vis = weather.VisibilityM;
                float aerosol = LaserVisibility.Aerosol(vis, weather.RelativeHumidity);
                float beamEye = LaserVisibility.Beam(p.Band, p.Power, ViewSensor.Eye, aerosol);
                float beamNight = LaserVisibility.Beam(p.Band, p.Power, ViewSensor.NightVision, aerosol);
                float beamThermal = LaserVisibility.Beam(p.Band, p.Power, ViewSensor.Thermal, aerosol);
                float fade = vis > 0f && float.IsFinite(vis) ? vis : 0f;   // LaserVisibility.FadeAlong: no weather (or none) = no fade

                int count = 0;
                bool preview = false;
                LaserSpot spot = default;
                if (spots && world.HasComponent<LaserSpot>(e))
                {
                    spot = world.GetComponentRO<LaserSpot>(e);
                    count = Math.Min((int)spot.Count, LaserSpotPoints.Count);
                    preview = spot.Preview != 0;
                }

                var now_ = new Inputs(Cm(origin.X), Cm(origin.Y), Cm(origin.Z), Dir(dir.X), Dir(dir.Y), Dir(dir.Z), p.Band, preview, B(beamEye), B(beamNight), B(beamThermal), (int)MathF.Round(fade), count,
                    Q(in spot, 0, count, p.Band), Q(in spot, 1, count, p.Band), Q(in spot, 2, count, p.Band), Q(in spot, 3, count, p.Band), (long)Math.Floor(now));
                if (!_sent.Changed(id, in now_))
                {
                    continue;
                }

                var points = new HrotLaserPoint[count];
                for (int i = 0; i < count; i++)
                {
                    var pt = spot.Points[i];
                    points[i] = new HrotLaserPoint(V(pt.Point), pt.Range, LaserVisibility.Spot(p.Band, pt.Strength, ViewSensor.Eye), LaserVisibility.Spot(p.Band, pt.Strength, ViewSensor.NightVision),
                        LaserVisibility.Spot(p.Band, pt.Strength, ViewSensor.Thermal));
                }

                inbound.Enqueue(new HrotLaser(id, V(origin), V(dir), p.Band, preview, beamEye, beamNight, beamThermal, fade, LaserSpots.MaxRangeM, points));
            }
        }
    }

    /// <summary>Lasers not seen this frame (off, the device gone, its band hidden) are ended once.</summary>
    public void End(InMemoryInbound inbound) => _sent.End(inbound, Ended);

    /// <summary>Whether any sensor sees the band (thermal sees none): HROT's own table, so an eye-safe rangefinder and an unknown band read 0.</summary>
    private static float SeenBy(byte band) => LaserVisibility.Table(band, ViewSensor.Eye) + LaserVisibility.Table(band, ViewSensor.NightVision) + LaserVisibility.Table(band, ViewSensor.Thermal);

    private static QPoint Q(in LaserSpot spot, int i, int count, byte band)
    {
        if (i >= count)
        {
            return default;
        }

        var pt = spot.Points[i];
        return new QPoint(Cm(pt.Point.X), Cm(pt.Point.Y), Cm(pt.Point.Z), Cm(pt.Range), B(LaserVisibility.Spot(band, pt.Strength, ViewSensor.Eye)),
            B(LaserVisibility.Spot(band, pt.Strength, ViewSensor.NightVision)), B(LaserVisibility.Spot(band, pt.Strength, ViewSensor.Thermal)));
    }

    private static int Cm(float metres) => (int)MathF.Round(metres * 100f);

    private static int Dir(float unit) => (int)MathF.Round(unit * 2000f);

    private static byte B(float intensity) => (byte)Math.Clamp((int)MathF.Round(intensity * 255f), 0, 255);

    private static HrotVec3 V(Vector3 v) => new(v.X, v.Y, v.Z);
}

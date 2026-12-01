using SimNetGateway.Engine;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Maps a laser that is on (DD-037, T-088) to its topic: one <c>Laser</c> instance per emitting device on the world partition, written when the host sends it (it comes on, moves beyond the threshold, or its heartbeat is due) and disposed
/// when the host says it is off or gone. The brightness per sensor is HROT's (<c>LaserVisibility</c>, evaluated by the host); the plugin copies it. One instance per gateway runtime.
/// </summary>
public sealed class DpsLaserOutbound : IGatewayModule
{
    private readonly DpsPorts _ports;
    private readonly HashSet<int> _written = new();

    internal DpsLaserOutbound(DpsPorts ports) => _ports = ports;

    public string Name => nameof(DpsLaserOutbound);

    public void Register(ModuleSetup setup)
    {
        setup.OnMessage<HrotLaser>(OnLaser);
        setup.OnMessage<HrotLaserEnded>(OnEnded);
    }

    private void OnLaser(in HrotLaser m, IngressContext ctx)
    {
        _written.Add(m.Id);
        var points = new List<D.LaserPoint>(Math.Min(m.Points.Count, 4));
        for (int i = 0; i < m.Points.Count && i < 4; i++)
        {
            var p = m.Points[i];
            points.Add(new D.LaserPoint { At = V(p.At), RangeM = p.RangeM, SpotEye = p.SpotEye, SpotNight = p.SpotNight, SpotThermal = p.SpotThermal });
        }

        _ports.Laser.Send(new DpsItem<D.Laser>(new D.Laser
        {
            EmitterId = m.Id,
            Origin = V(m.Origin),
            Direction = new D.Vec3f { X = (float)m.Direction.X, Y = (float)m.Direction.Y, Z = (float)m.Direction.Z },
            Band = m.Band,
            Preview = m.Preview,
            BeamEye = m.BeamEye,
            BeamNight = m.BeamNight,
            BeamThermal = m.BeamThermal,
            FadeLengthM = m.FadeLengthM,
            MaxRangeM = m.MaxRangeM,
            Points = points,
        }));
    }

    private void OnEnded(in HrotLaserEnded m, IngressContext ctx)
    {
        if (_written.Remove(m.Id))
        {
            _ports.Laser.Send(new DpsItem<D.Laser>(new D.Laser { EmitterId = m.Id, Points = [] }, true));
        }
    }

    private static D.Vec3d V(HrotVec3 v) => new() { X = v.X, Y = v.Y, Z = v.Z };
}

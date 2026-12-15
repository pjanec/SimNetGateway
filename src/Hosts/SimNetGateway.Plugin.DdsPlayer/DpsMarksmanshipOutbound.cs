using SimNetGateway.Engine;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Maps the marksmanship messages (DD-039, T-091) to their state topics: <c>TargetState</c> (a pop-up's up / down, on change), <c>TargetHoles</c> (the holes in a target's face, on change) and <c>HitMarks</c> (the marks on a body, on change), each
/// one keyed instance per entity on the world partition, written when the host sends it and disposed when the host says the thing is gone. Every field is copied; the host decided WHEN. One instance per gateway runtime.
/// </summary>
public sealed class DpsMarksmanshipOutbound : IGatewayModule
{
    private readonly DpsPorts _ports;
    private readonly HashSet<int> _states = new();
    private readonly HashSet<int> _holes = new();
    private readonly HashSet<int> _marks = new();

    internal DpsMarksmanshipOutbound(DpsPorts ports) => _ports = ports;

    public string Name => nameof(DpsMarksmanshipOutbound);

    public void Register(ModuleSetup setup)
    {
        setup.OnMessage<HrotTargetState>(OnState);
        setup.OnMessage<HrotTargetStateEnded>(OnStateEnded);
        setup.OnMessage<HrotTargetHoles>(OnHoles);
        setup.OnMessage<HrotTargetHolesEnded>(OnHolesEnded);
        setup.OnMessage<HrotHitMarks>(OnMarks);
        setup.OnMessage<HrotHitMarksEnded>(OnMarksEnded);
    }

    private void OnState(in HrotTargetState m, IngressContext ctx)
    {
        _states.Add(m.Id);
        _ports.TargetState.Send(new DpsItem<D.TargetState>(new D.TargetState
        {
            EntityId = m.Id,
            Kind = (D.TargetKind)(byte)m.Kind,
            Up = m.Up,
            UpSince = m.UpSince,
            Exposure = m.Exposure,
            DownReason = (D.TargetDownReason)(byte)m.DownReason,
            FallsWhenHit = m.FallsWhenHit,
        }));
    }

    private void OnStateEnded(in HrotTargetStateEnded m, IngressContext ctx)
    {
        if (_states.Remove(m.Id))
        {
            _ports.TargetState.Send(new DpsItem<D.TargetState>(new D.TargetState { EntityId = m.Id }, true));
        }
    }

    private void OnHoles(in HrotTargetHoles m, IngressContext ctx)
    {
        _holes.Add(m.Id);
        int n = Math.Min(m.Holes.Count, 64);
        var holes = new List<D.TargetHole>(n);
        for (int i = m.Holes.Count - n; i < m.Holes.Count; i++)   // the newest 64 (the host already sends no more)
        {
            var h = m.Holes[i];
            holes.Add(new D.TargetHole { Seq = h.Seq, FaceXMm = h.FaceXMm, FaceYMm = h.FaceYMm, ShooterId = h.ShooterId, FiredAt = h.FiredAt, Zone = Truncate(h.Zone, 24), Score = h.Score });
        }

        _ports.TargetHoles.Send(new DpsItem<D.TargetHoles>(new D.TargetHoles { TargetId = m.Id, Holes = holes }));
    }

    private void OnHolesEnded(in HrotTargetHolesEnded m, IngressContext ctx)
    {
        if (_holes.Remove(m.Id))
        {
            _ports.TargetHoles.Send(new DpsItem<D.TargetHoles>(new D.TargetHoles { TargetId = m.Id, Holes = [] }, true));
        }
    }

    private void OnMarks(in HrotHitMarks m, IngressContext ctx)
    {
        _marks.Add(m.Id);
        int n = Math.Min(m.Marks.Count, 24);
        var marks = new List<D.HitMarkEntry>(n);
        for (int i = 0; i < n; i++)
        {
            var k = m.Marks[i];
            marks.Add(new D.HitMarkEntry { Seq = k.Seq, Part = (D.BodyPart)(byte)k.Part, X = k.X, Y = k.Y, Z = k.Z, Face = k.Face, Kind = (D.HitMarkKind)(byte)k.Kind,
                Frame = (D.MarkFrame)(byte)k.Frame, BodyX = k.BodyX, BodyY = k.BodyY, BodyZ = k.BodyZ, DirX = Fin(k.DirX), DirY = Fin(k.DirY), DirZ = Fin(k.DirZ) });
        }

        _ports.HitMarks.Send(new DpsItem<D.HitMarks>(new D.HitMarks { EntityId = m.Id, NextSeq = m.NextSeq, Marks = marks }));
    }

    private static float Fin(float v) => float.IsFinite(v) ? v : 0f;

    private void OnMarksEnded(in HrotHitMarksEnded m, IngressContext ctx)
    {
        if (_marks.Remove(m.Id))
        {
            _ports.HitMarks.Send(new DpsItem<D.HitMarks>(new D.HitMarks { EntityId = m.Id, Marks = [] }, true));
        }
    }

    private static string Truncate(string? s, int max) => s is null ? string.Empty : s.Length <= max ? s : s[..max];
}

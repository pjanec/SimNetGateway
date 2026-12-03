using Fdp.Core;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Replication.Components;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-039 (T-091, P-3, R-164): the holes in a target's face as STATE. HROT keeps one <c>AimedShot</c> record per round fired at or striking a scoring face (recorded, kept after the course, never saved into a scenario); the holes of a target are
/// the records whose <c>Target</c> it is, whose <c>Outcome</c> is <c>Hit</c> and whose strike lies ON the face (<c>Zone</c> -2 = off the face: no hole; -1 = on the face in no zone: a hole that scores nothing). A record at a man (a figure, no
/// <c>ScoringTarget</c>) is not a hole. The gather sends <see cref="HrotTargetHoles"/> per target - the newest <see cref="MaxHoles"/> (a qualification string is at most 40, a grouping string 15), oldest first, each with its order on the target by
/// <c>FiredAt</c> (<see cref="HrotTargetHole.Seq"/>, counted over EVERY on-face hit so a hole keeps its number while the oldest drop out), HROT's millimetres on the face plane, the man's network id, the time, the zone's NAME (read from the
/// target's face by HROT's own <c>TargetScoring.FaceOf</c>; empty for no zone) and the score - once when the target first has a hole and then ONLY when the set changes. The change test is a signature over the records (count, newest
/// <c>FiredAt</c> and an order-free sum of per-record hashes), so a steady frame allocates nothing: the per-target lists are reused and the message (and its sort) is built only on a change. The man's id is remembered per record the first
/// time it is seen (a course stop removes the man, the record stays). A target with no holes left or gone is sent ended once. The records are HROT's, read never re-derived (R-157). Main thread only.
/// </summary>
internal sealed class TargetHolesGather
{
    /// <summary>The most holes one message carries (the topic's bound).</summary>
    public const int MaxHoles = 64;

    private readonly record struct Inputs(int Count, long NewestBits, long Sum);

    private struct Rec
    {
        public Entity Record;
        public double FiredAt;
        public short X, Y, Zone, Score;
        public int Shooter;
    }

    private sealed class Acc
    {
        public Entity Target;
        public readonly List<Rec> Recs = new();
    }

    private sealed class ShooterBook
    {
        public int Id;
        public bool Seen;
    }

    private static readonly Func<int, HrotTargetHolesEnded> Ended = id => new HrotTargetHolesEnded(id);
    private static readonly Comparison<Rec> ByFiredAt = (a, b) =>
    {
        int c = a.FiredAt.CompareTo(b.FiredAt);
        return c != 0 ? c : a.Record.Index.CompareTo(b.Record.Index);
    };

    private readonly PerEntitySent<Inputs> _sent = new();
    private readonly Dictionary<int, Acc> _targets = new();
    private readonly Dictionary<Entity, ShooterBook> _shooters = new();
    private readonly List<int> _dropped = new();
    private readonly List<Entity> _droppedShooters = new();
    private EntityRepository? _queryWorld;
    private EntityQuery? _query;

    public void Clear()
    {
        _sent.Clear();
        _targets.Clear();
        _shooters.Clear();
        _queryWorld = null;
        _query = null;
    }

    public void Begin() => _sent.Begin();

    /// <summary>Gathers the holes of this frame; <paramref name="isReplica"/> says whether a network id is a replica the gateway itself injected (not published).</summary>
    public void Gather(EntityRepository world, InMemoryInbound inbound, Func<int, bool> isReplica)
    {
        foreach (var acc in _targets.Values)
        {
            acc.Recs.Clear();
        }

        foreach (var book in _shooters.Values)
        {
            book.Seen = false;
        }

        if (world.IsComponentTypeRegistered<AimedShot>() && world.IsComponentTypeRegistered<ScoringTarget>() && world.IsComponentTypeRegistered<NetworkIdentity>())
        {
            if (!ReferenceEquals(world, _queryWorld))
            {
                _queryWorld = world;
                _query = world.Query().With<AimedShot>().Build();
            }

            foreach (var e in _query!)
            {
                ref readonly var s = ref world.GetComponentRO<AimedShot>(e);
                if (s.Outcome != AimedShotOutcome.Hit || s.Zone < -1)
                {
                    continue;   // not a hit, or off the face (-2): no hole
                }

                var target = s.Target;
                if (target.IsNull || !world.IsAlive(target) || !world.HasComponent<ScoringTarget>(target) || !world.HasComponent<NetworkIdentity>(target))
                {
                    continue;   // a man (a figure), or a target that is gone
                }

                int id = world.GetComponentRO<NetworkIdentity>(target).Value;
                if (id == 0 || isReplica(id))
                {
                    continue;
                }

                if (!_targets.TryGetValue(id, out var acc))
                {
                    _targets[id] = acc = new Acc();
                }

                acc.Target = target;
                if (!_shooters.TryGetValue(e, out var book))
                {
                    _shooters[e] = book = new ShooterBook { Id = NetIdOf(world, s.Man) };
                }

                book.Seen = true;
                acc.Recs.Add(new Rec { Record = e, FiredAt = (double)s.FiredAt, X = s.FaceX, Y = s.FaceY, Zone = s.Zone, Score = s.Score, Shooter = book.Id });
            }
        }

        _dropped.Clear();
        foreach (var (id, acc) in _targets)
        {
            var recs = acc.Recs;
            if (recs.Count == 0)
            {
                _dropped.Add(id);
                continue;
            }

            long sum = 0;
            double newest = double.NegativeInfinity;
            for (int i = 0; i < recs.Count; i++)
            {
                var r = recs[i];
                sum += HashCode.Combine(r.X, r.Y, r.Zone, r.Score, r.FiredAt, r.Shooter);
                if (r.FiredAt > newest)
                {
                    newest = r.FiredAt;
                }
            }

            var now = new Inputs(recs.Count, BitConverter.DoubleToInt64Bits(newest), sum);
            if (_sent.Changed(id, in now))
            {
                inbound.Enqueue(Build(world, id, acc));
            }
        }

        foreach (int id in _dropped)
        {
            _targets.Remove(id);   // no holes left: not seen this frame, so End sends it ended once
        }

        _droppedShooters.Clear();
        foreach (var (record, book) in _shooters)
        {
            if (!book.Seen)
            {
                _droppedShooters.Add(record);
            }
        }

        foreach (var record in _droppedShooters)
        {
            _shooters.Remove(record);
        }
    }

    /// <summary>Targets without holes this frame (their records gone, or the target gone) are ended once.</summary>
    public void End(InMemoryInbound inbound) => _sent.End(inbound, Ended);

    private static HrotTargetHoles Build(EntityRepository world, int id, Acc acc)
    {
        var recs = acc.Recs;
        recs.Sort(ByFiredAt);   // oldest first: a hole's Seq is its place on the target, counted over every on-face hit
        var face = TargetScoring.FaceOf(world, acc.Target, out _);
        int take = Math.Min(recs.Count, MaxHoles), first = recs.Count - take;
        var holes = new HrotTargetHole[take];
        for (int i = 0; i < take; i++)
        {
            var r = recs[first + i];
            string zone = face is not null && r.Zone >= 0 && r.Zone < face.Zones.Count ? face.Zones[r.Zone].Name ?? string.Empty : string.Empty;
            holes[i] = new HrotTargetHole(first + i + 1, r.X, r.Y, r.Shooter, r.FiredAt, zone, r.Score);
        }

        return new HrotTargetHoles(id, holes);
    }

    private static int NetIdOf(EntityRepository world, Entity e) =>
        !e.IsNull && world.IsAlive(e) && world.HasComponent<NetworkIdentity>(e) ? world.GetComponentRO<NetworkIdentity>(e).Value : 0;
}

using Fdp.Core;
using Fdp.Toolkit.Physics.BodyParts;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-039 (T-091, P-4, R-164): the marks on a body as STATE. Per published entity with HROT's <c>HitMarks</c> (the muscle's ring of the last 24 marks, replicated to every node) the gather sends <see cref="HrotHitMarks"/> - <c>NextSeq</c> and each
/// mark in the ring (sequence, part, the point inside the part's box un-quantised by HROT's own <c>HitMarks.Unquantise</c>, face, kind) - once when the entity is first seen and then ONLY when <c>NextSeq</c> changes (HROT writes a mark by
/// advancing it). HROT draws marks on persons only (<c>MarkStains</c>: part below <c>PersonPart.Count</c>); the gather sends what the ring holds. A steady frame allocates nothing (the input is one number); the message is built on a change.
/// An entity that loses its ring or leaves the world is sent ended once. Main thread only.
/// </summary>
internal sealed class HitMarksGather
{
    private readonly record struct Inputs(int NextSeq);

    private static readonly Func<int, HrotHitMarksEnded> Ended = id => new HrotHitMarksEnded(id);

    private readonly PerEntitySent<Inputs> _sent = new();

    public void Clear() => _sent.Clear();

    public void Begin() => _sent.Begin();

    /// <summary>Gathers one published entity (the adapter's loop calls it for every one); <paramref name="id"/> is its network id.</summary>
    public void Gather(EntityRepository world, Entity e, int id, InMemoryInbound inbound)
    {
        if (!world.IsComponentTypeRegistered<HitMarks>() || !world.HasComponent<HitMarks>(e))
        {
            return;
        }

        ref readonly var ring = ref world.GetComponentRO<HitMarks>(e);
        var now = new Inputs(ring.NextSeq);
        if (!_sent.Changed(id, in now))
        {
            return;
        }

        int count = ring.Count;
        var marks = new HrotHitMark[count];
        int written = 0;
        for (int seq = ring.NextSeq - count; seq < ring.NextSeq; seq++)   // oldest first
        {
            if (ring.TryGet(seq, out byte part, out var local, out byte face, out var kind))
            {
                marks[written++] = new HrotHitMark(seq, HudGather.BodyPartOf(part), local.X, local.Y, local.Z, face, PivotEnum<HrotHitMarkKind>.Of(kind));
            }
        }

        if (written < count)
        {
            Array.Resize(ref marks, written);
        }

        inbound.Enqueue(new HrotHitMarks(id, ring.NextSeq, marks));
    }

    /// <summary>Entities not seen this frame are ended once.</summary>
    public void End(InMemoryInbound inbound) => _sent.End(inbound, Ended);
}

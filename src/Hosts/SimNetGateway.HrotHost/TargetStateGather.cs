using Fdp.Core;
using Fdp.Toolkit.Combat;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-039 (T-091, P-2): the pop-up state of a target. Per published entity with HROT's <c>TargetMechanism</c> (component 12, written by <c>TargetMechanismSystem</c>; authored on the target, recorded) the gather sends <see cref="HrotTargetState"/>
/// - <c>Kind</c>, <c>Up</c>, <c>UpSince</c>, <c>Exposure</c>, <c>DownReason</c>, <c>FallsWhenHit</c> - once when the target is first seen and then ONLY when one of those six fields changes (a rise, a fall, a new exposure): the
/// mechanism's own bookkeeping (<c>Armed</c>, <c>Origin</c>, the schedule arrays) is not an input, so a steady run sends nothing and allocates nothing (<see cref="PerEntitySent{TInputs}"/>). The fields are HROT's, copied (R-157: the producer's
/// component is read, never re-derived); the client animates the rise and fall. An entity that loses its mechanism or leaves the world is sent ended once. Main thread only.
/// </summary>
internal sealed class TargetStateGather
{
    private readonly record struct Inputs(byte Kind, byte Up, byte FallsWhenHit, byte DownReason, uint Exposure, double UpSince);

    private static readonly Func<int, HrotTargetStateEnded> Ended = id => new HrotTargetStateEnded(id);

    private readonly PerEntitySent<Inputs> _sent = new();

    public void Clear() => _sent.Clear();

    public void Begin() => _sent.Begin();

    /// <summary>Gathers one published entity (the adapter's loop calls it for every one); <paramref name="id"/> is its network id.</summary>
    public void Gather(EntityRepository world, Entity e, int id, InMemoryInbound inbound)
    {
        if (!world.IsComponentTypeRegistered<TargetMechanism>() || !world.HasComponent<TargetMechanism>(e))
        {
            return;
        }

        ref readonly var m = ref world.GetComponentRO<TargetMechanism>(e);
        var now = new Inputs(m.Kind, m.Up, m.FallsWhenHit, m.DownReason, m.Exposure, m.UpSince);
        if (!_sent.Changed(id, in now))
        {
            return;
        }

        inbound.Enqueue(new HrotTargetState(id, KindOf(m.Kind), m.Up != 0, m.UpSince, m.Exposure, DownReasonOf(m.DownReason), m.FallsWhenHit != 0));
    }

    /// <summary>Entities not seen this frame (the mechanism removed, the entity gone) are ended once.</summary>
    public void End(InMemoryInbound inbound) => _sent.End(inbound, Ended);

    /// <summary>HROT's <c>TargetMechanism.Kind</c> constants as the pivot's kind (an unknown kind is Static: never hidden by it).</summary>
    internal static HrotTargetKind KindOf(byte kind) => kind == TargetMechanism.PopUp ? HrotTargetKind.PopUp : HrotTargetKind.Static;

    /// <summary>HROT's <c>TargetMechanism.DownReason</c> constants as the pivot's reason (an unknown value is None).</summary>
    internal static HrotTargetDownReason DownReasonOf(byte reason) => reason switch
    {
        TargetMechanism.DownByHit => HrotTargetDownReason.Hit,
        TargetMechanism.DownByTimeout => HrotTargetDownReason.Timeout,
        _ => HrotTargetDownReason.None,
    };
}

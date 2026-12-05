using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>
/// ⭐ G-6 (Unreal's director rerun 2, DD-022 D-B4): a film frame may release SEVERAL gathers. A state instance written in more than one of them must reach the
/// wire ONCE, with its newest value, so what is WRITTEN equals what <c>ClockStep.Samples</c> counts (a client counts every sample it receives).
/// 🔴 Red-proof: drop the coalescing in <c>DpsChannel.Flush</c> ⇒ 3 writes for 2 counted.
/// </summary>
public sealed class DpsBarrierCoalesceTests
{
    [Fact]
    public void A_frame_of_two_gathers_writes_each_state_instance_once_with_its_newest_value_and_counts_what_it_wrote()
    {
        using var participant = new CycloneDDS.Runtime.DdsParticipant(Watch.NewDomain(), defaultPartition: "g6");
        var barrier = new DpsBarrier();
        var steps = new List<D.ClockStep>();
        barrier.SetStepSink(s => steps.Add(s));
        using var states = new DpsChannel<D.EntityState>(participant, hold: new DpsHold<D.EntityState>(barrier, DpsCountKind.Keyed, Key: e => e.EntityId));
        using var view = new DpsChannel<D.View>(participant, hold: new DpsHold<D.View>(barrier, DpsCountKind.Keyless));
        var written = new List<(int Id, double X)>();
        states.Tap = e => written.Add((e.EntityId, e.Position.X));
        int views = 0;
        view.Tap = _ => views++;

        barrier.Begin();
        states.Send(new DpsItem<D.EntityState>(new D.EntityState { EntityId = 1, Position = new D.Vec3d { X = 1 } }));
        view.Send(new DpsItem<D.View>(new D.View { Distance = 10 }));
        barrier.QueueStep(new D.ClockStep { StepSeq = 1 });          // gather 1 closes
        states.Send(new DpsItem<D.EntityState>(new D.EntityState { EntityId = 1, Position = new D.Vec3d { X = 2 } }));
        states.Send(new DpsItem<D.EntityState>(new D.EntityState { EntityId = 2, Position = new D.Vec3d { X = 5 } }));
        view.Send(new DpsItem<D.View>(new D.View { Distance = 20 }));
        barrier.QueueStep(new D.ClockStep { StepSeq = 2 });          // gather 2 closes

        Assert.Equal(2, barrier.Release(2));                           // ONE frame releases both gathers
        Assert.Equal(new[] { (1, 2.0), (2, 5.0) }, written.OrderBy(w => w.Id).ToArray());   // each instance once, its NEWEST value
        Assert.Equal(1, views);
        Assert.Equal((uint)(written.Count + views), steps[^1].Samples);   // what is written is what is counted
        Assert.True(steps.All(s => s.AckRequired));
        barrier.End();
    }
}

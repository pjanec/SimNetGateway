using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Combat.Events;
using Fdp.Toolkit.Creatures;
using Fdp.Toolkit.Time;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>DD-052 (T-120): HROT's <c>StrikeNotification</c>, local (raised by HROT's own <c>Melee.Strike</c>) and remote (as the wire's ingress raises it), becomes exactly one <see cref="HrotStrike"/>.</summary>
public class StrikeGatherTests
{
    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);
    }

    private static PackHarness Live()
    {
        var h = new PackHarness(dis: true);
        h.RegisterTemplate(300, 3);
        h.Steps(3);
        h.World.RegisterEvent<DamageAssessedEvent>();
        return h;
    }

    private static List<HrotStrike> Gather(PackHarness h)
    {
        var inbound = new InMemoryInbound(new SourceId(99), "test");
        h.Adapter.GatherEvents(h.World, inbound);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        return sink.All.OfType<HrotStrike>().ToList();
    }

    [Fact]
    public void A_local_and_a_remote_blow_are_each_sent_once_with_HROTs_ids_and_weapon()
    {
        using var h = Live();
        var attacker = h.AddHrotEntity(2001, new Vector3(0, 0, 0), tkb: 300);
        var victim = h.AddHrotEntity(2002, new Vector3(1, 0, 0), tkb: 300);
        var stranger = h.World.CreateEntity();   // no network id
        h.World.SetSingleton(new GlobalTime { TotalTime = 42.5 });

        Assert.True(Melee.Strike(h.World, attacker, victim, weapon: MeleeWeapon.MeleeKnife));   // this node's own blow
        h.World.Bus.Publish(new StrikeNotification { Striker = victim, Target = attacker, Weapon = MeleeWeapon.MeleeBite, IsRemote = true });   // one from the wire
        h.World.Bus.Publish(new StrikeNotification { Striker = attacker, Target = Entity.Null, Weapon = MeleeWeapon.MeleeFist, IsRemote = true });
        h.World.Bus.Publish(new StrikeNotification { Striker = stranger, Target = victim, Weapon = MeleeWeapon.MeleeBaton });
        h.World.Bus.SwapBuffers();

        Assert.Equal(
            [new HrotStrike(42.5, 2001, 2002, HrotMeleeWeapon.MeleeKnife), new HrotStrike(42.5, 2002, 2001, HrotMeleeWeapon.MeleeBite), new HrotStrike(42.5, 2001, 0, HrotMeleeWeapon.MeleeFist),
                new HrotStrike(42.5, 0, 2002, HrotMeleeWeapon.MeleeBaton)],
            Gather(h));
        h.World.Bus.SwapBuffers();
        Assert.Empty(Gather(h));   // none twice
    }

    [Fact]
    public void A_handbag_and_the_cuffed_gesture_reach_the_person_with_HROTs_numbers()
    {
        using var h = Live();
        var e = h.AddHrotEntity(2001, Vector3.Zero, tkb: 300);
        h.World.AddComponent(e, new WeaponPosture { Kind = WeaponPostureKind.Ready, HeldItem = HeldItemKind.Bag });
        h.World.AddComponent(e, new Demeanour { Kind = GestureKind.Cuffed });
        var gather = new PersonDetailGather();

        Assert.True(gather.TryGather(h.World, h.TestTkb, e, 2001, 1.0, out var d));
        Assert.Equal((HrotHeldItem.Bag, 5, HrotGesture.Cuffed, 14), (d.HeldItem, (int)d.HeldItem, d.Gesture, (int)d.Gesture));
    }
}

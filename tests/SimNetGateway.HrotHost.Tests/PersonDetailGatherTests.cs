using Fdp.Toolkit.Civilians;
using Fdp.Toolkit.Physics.Components;
using Fdp.Toolkit.Terrain;
using Fdp.Toolkit.Combat.Systems;
using Fdp.Toolkit.Combat.Events;
using Fdp.Toolkit.Combat.Contracts;
using System.Numerics;
using Fbt;
using Fdp.Core;
using Fdp.Toolkit.Behavior;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Behavior.Executors;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Creatures;
using Fdp.Toolkit.Navigation;
using Fdp.Toolkit.Perception.Look;
using Fdp.Toolkit.Tkb.Domain;
using Fdp.Toolkit.Time;
using Hrot.MuscleCharacter.Animation.Components;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>The person-detail gather of the pack: stance transition, held item, look, gesture, interaction action and seat of HROT life forms (DD-017 3.5).</summary>
public class PersonDetailGatherTests
{
    private sealed class Capture : IIngressSink
    {
        public readonly List<HrotPersonDetail> Details = new();

        public void Deliver<T>(in T message, double? receivedAt = null)
        {
            if (message is HrotPersonDetail d)
            {
                Details.Add(d);
            }
        }
    }

    private static double _now;

    /// <summary>Runs the adapter's gather directly (the harness's own system gather is not stepped in between) and returns the person details it sent.</summary>
    private static List<HrotPersonDetail> Gather(PackHarness h, double simTime)
    {
        var inbound = new InMemoryInbound(new SourceId(99), "test");
        _now += 0.1;
        h.Adapter.GatherEntities(h.World, inbound, _now, simTime);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        return sink.Details;
    }

    private static PackHarness Live()
    {
        var h = new PackHarness(dis: true);
        h.RegisterTemplate(100, 1);   // a tank
        h.RegisterTemplate(300, 3);   // a soldier (DIS kind 3: life form)
        h.Steps(3);
        _now = 1000;
        return h;
    }

    private static Entity Soldier(PackHarness h, int id)
    {
        var e = h.AddHrotEntity(id, new Vector3(0, 0, 0), tkb: 300);
        h.World.AddComponent(e, new WeaponPosture { Kind = WeaponPostureKind.Ready, HeldItem = HeldItemKind.None });
        return e;
    }

    private static HrotPersonDetail Single(List<HrotPersonDetail> details, int id) => Assert.Single(details, d => d.Id == id);

    [Fact]
    public void Stance_transition_gives_target_and_a_zero_progress_while_it_runs()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new StanceIntent { TargetStance = StanceId.Prone });
        h.World.AddComponent(e, new StanceStatus { CurrentStance = StanceId.Standing, Phase = StanceTransitionPhase.Transitioning, TransitionProgress = 0.5f });

        var d = Single(Gather(h, 1.0), 2001);

        Assert.Equal(HrotStance.Prone, d.TargetStance);
        Assert.Equal(0f, d.StanceProgress);   // 0 while the animation runs, the mid-transition value is never streamed (DD-020 3.2)
    }

    [Fact]
    public void A_man_first_seen_mid_transition_gets_HROTs_real_start_duration_and_from_stance()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new StanceIntent { TargetStance = StanceId.Prone });
        h.World.AddComponent(e, new StanceStatus
        {
            CurrentStance = StanceId.Standing, Phase = StanceTransitionPhase.Transitioning, FromStance = StanceId.Crouched,
            TransitionStartedAt = new SimInstant(7.25), TransitionSeconds = new SimDuration(0.8f),
        });

        var d = Single(Gather(h, 9.0), 2001);   // first seen long after the blend began

        Assert.Equal((HrotStance.Prone, HrotStance.Crouched, 7.25, 0.8f), (d.TargetStance, d.StanceFrom, d.StanceChangedAt, d.StanceSeconds));
    }

    [Fact]
    public void A_blend_that_leaves_the_ordered_stance_is_the_previous_one_and_no_blend_run_is_not_stated()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new StanceIntent { TargetStance = StanceId.Standing });
        h.World.AddComponent(e, new StanceStatus
        {
            CurrentStance = StanceId.Prone, Phase = StanceTransitionPhase.Locked, FromStance = StanceId.Standing,
            TransitionStartedAt = new SimInstant(3.0), TransitionSeconds = new SimDuration(0.8f),
        });
        var stale = Single(Gather(h, 4.0), 2001);   // the order to stand is one tick old: the status still holds the blend into prone, which leaves standing
        Assert.Equal((0.0, 0f, HrotStance.Standing), (stale.StanceChangedAt, stale.StanceSeconds, stale.StanceFrom));

        var f = Soldier(h, 2002);
        h.World.AddComponent(f, new StanceIntent { TargetStance = StanceId.Crouched });
        h.World.AddComponent(f, new StanceStatus { CurrentStance = StanceId.Standing, Phase = StanceTransitionPhase.Idle });   // no blend has run (TransitionSeconds 0)
        var none = Single(Gather(h, 4.0), 2002);
        Assert.Equal((0.0, 0f, HrotStance.Crouched), (none.StanceChangedAt, none.StanceSeconds, none.StanceFrom));
    }

    [Fact]
    public void A_settled_stance_has_progress_one()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new StanceIntent { TargetStance = StanceId.Crouched });

        var d = Single(Gather(h, 1.0), 2001);

        Assert.Equal(HrotStance.Crouched, d.TargetStance);
        Assert.Equal(1f, d.StanceProgress);
    }

    [Fact]
    public void Held_item_and_mount_come_from_weapon_posture()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.SetComponent(e, new WeaponPosture { Kind = WeaponPostureKind.Ready, HeldItem = HeldItemKind.Throwable, ActiveMount = 2 });

        var d = Single(Gather(h, 1.0), 2001);

        Assert.Equal(HrotHeldItem.Throwable, d.HeldItem);
        Assert.Equal((byte)2, d.ActiveMount);
    }

    [Fact]
    public void Look_target_comes_from_look_state()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new LookState { Target = new Vector3(10, 20, 1), HasTarget = 1, HeadYaw = new Angle(0.5f) });

        var d = Single(Gather(h, 1.0), 2001);

        Assert.True(d.HasLookTarget);
        Assert.Equal(new HrotVec3(10, 20, 1), d.LookTarget);
        Assert.Equal(0.5f, d.HeadYaw);
    }

    [Fact]
    public void A_look_state_without_a_target_has_no_look_target()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new LookState { Target = new Vector3(10, 20, 1), HasTarget = 0, HeadYaw = new Angle(0.25f) });

        var d = Single(Gather(h, 1.0), 2001);

        Assert.False(d.HasLookTarget);
        Assert.Equal(HrotVec3.Zero, d.LookTarget);
        Assert.Equal(0.25f, d.HeadYaw);
    }

    [Fact]
    public void Gesture_is_published()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new Demeanour { Kind = GestureKind.Waving });

        Assert.Equal(HrotGesture.Waving, Single(Gather(h, 1.0), 2001).Gesture);
    }

    [Theory]
    [InlineData(GestureKind.PanicRun, HrotGesture.PanicRun, 11)]
    [InlineData(GestureKind.Treating, HrotGesture.Treating, 12)]
    [InlineData(GestureKind.PhoneCall, HrotGesture.PhoneCall, 13)]
    public void The_living_city_gestures_reach_the_person_detail_with_HROTs_numbers(GestureKind gesture, HrotGesture expected, int number)
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new Demeanour { Kind = gesture });

        var sent = Single(Gather(h, 1.0), 2001).Gesture;
        Assert.Equal((expected, number, number), (sent, (int)sent, (int)gesture));
    }

    /// <summary>DD-051 section 12: over seeded steps the gesture and held item are HROT's by name and number (an undeclared value is none), the partner is HROT's partner's network id or 0, a change of any alone is
    /// sent and an unchanged man sends nothing.</summary>
    [Fact]
    public void Gesture_held_item_and_partner_follow_HROT_and_a_change_of_any_alone_is_sent()
    {
        using var h = Live();
        h.World.RegisterComponent<Partner>();
        var man = Soldier(h, 2001);
        var first = h.AddHrotEntity(3001, new Vector3(2, 0, 0));
        var second = h.AddHrotEntity(3002, new Vector3(3, 0, 0));
        var dead = h.World.CreateEntity();
        h.World.DestroyEntity(dead);
        var unnamed = h.World.CreateEntity();
        (Entity Other, int Id)[] partners = [(first, 3001), (second, 3002), (Entity.Null, 0), (default, 0), (dead, 0), (unnamed, 0)];
        GestureKind[] gestures = [.. Enum.GetValues<GestureKind>(), (GestureKind)200];
        HeldItemKind[] items = [.. Enum.GetValues<HeldItemKind>(), (HeldItemKind)200];
        h.World.AddComponent(man, new Demeanour());
        Gather(h, 1.0);

        var rng = new Random(126);
        GestureKind gesture = GestureKind.None;
        HeldItemKind held = HeldItemKind.None;
        int partnerId = 0;
        bool hasPartner = false;
        var client = (Gesture: 0, Held: 0, Partner: 0);
        int sends = 0, quiet = 0, gestureAlone = 0, heldAlone = 0, partnerAlone = 0, withPartner = 0;
        var seenGestures = new HashSet<HrotGesture>();
        var seenItems = new HashSet<HrotHeldItem>();
        for (int step = 0; step < 3000; step++)
        {
            switch (rng.Next(5))
            {
                case 0:
                    gesture = gestures[rng.Next(gestures.Length)];
                    h.World.SetComponent(man, new Demeanour { Kind = gesture });
                    break;
                case 1:
                    held = items[rng.Next(items.Length)];
                    h.World.SetComponent(man, new WeaponPosture { Kind = WeaponPostureKind.Ready, HeldItem = held });
                    break;
                case 2:
                    var chosen = partners[rng.Next(partners.Length)];
                    partnerId = chosen.Id;
                    if (hasPartner) h.World.SetComponent(man, new Partner { Other = chosen.Other }); else h.World.AddComponent(man, new Partner { Other = chosen.Other });
                    hasPartner = true;
                    break;
                case 3:
                    if (rng.Next(4) == 0 && hasPartner) { h.World.RemoveComponent<Partner>(man); hasPartner = false; partnerId = 0; }
                    break;
            }

            var expected = (Gesture: Enum.IsDefined(gesture) ? (int)gesture : 0, Held: Enum.IsDefined(held) ? (int)held : 0, Partner: partnerId);
            var mine = Gather(h, 2.0 + step * 0.01).Where(d => d.Id == 2001).ToList();
            if (mine.Count == 0)
            {
                Assert.Equal(expected, client);
                quiet++;
                continue;
            }

            var sent = Assert.Single(mine);
            Assert.Equal(expected, ((int)sent.Gesture, (int)sent.HeldItem, sent.TalkPartnerId));
            Assert.Equal(Enum.IsDefined(gesture) ? gesture.ToString() : "None", sent.Gesture.ToString());
            Assert.Equal(Enum.IsDefined(held) ? held.ToString() : "None", sent.HeldItem.ToString());
            seenGestures.Add(sent.Gesture);
            seenItems.Add(sent.HeldItem);
            gestureAlone += expected.Gesture != client.Gesture ? 1 : 0;
            heldAlone += expected.Held != client.Held ? 1 : 0;
            partnerAlone += expected.Partner != client.Partner ? 1 : 0;
            withPartner += sent.TalkPartnerId != 0 ? 1 : 0;
            client = expected;
            sends++;
        }

        Assert.Equal((Enum.GetValues<HrotGesture>().Length, Enum.GetValues<HrotHeldItem>().Length), (seenGestures.Count, seenItems.Count));
        Assert.True(sends > 300 && quiet > 500 && gestureAlone > 100 && heldAlone > 100 && partnerAlone > 100 && withPartner > 100,
            $"sends {sends}, quiet {quiet}, gesture {gestureAlone}, held {heldAlone}, partner {partnerAlone}, with a partner {withPartner}");

        // a talking man with a partner, unchanged: the gather allocates nothing
        h.World.SetComponent(man, new Demeanour { Kind = GestureKind.Talking });
        if (hasPartner) h.World.SetComponent(man, new Partner { Other = first }); else h.World.AddComponent(man, new Partner { Other = first });
        var gather = new PersonDetailGather();
        Assert.True(gather.TryGather(h.World, h.TestTkb, man, 2001, 100.0, out var talking));
        Assert.Equal((HrotGesture.Talking, 3001), (talking.Gesture, talking.TalkPartnerId));
        for (int i = 0; i < 20; i++) gather.TryGather(h.World, h.TestTkb, man, 2001, 101.0 + i, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) gather.TryGather(h.World, h.TestTkb, man, 2001, 140.0 + i, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady talking gather allocated {allocated} B");
    }

    private static unsafe void Channel(PackHarness h, Entity who, ushort action, NodeStatus status, uint instance, Entity target)
    {
        var channel = new InteractionChannel { ActiveAction = action, Status = status, ActionInstanceId = instance };
        *(Entity*)channel.Params = target;
        if (h.World.HasComponent<InteractionChannel>(who))
        {
            h.World.SetComponent(who, channel);
        }
        else
        {
            h.World.AddComponent(who, channel);
        }
    }

    [Fact]
    public void Interaction_channel_running_open_door_gives_action_with_start_time()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        var door = h.AddHrotEntity(3001, new Vector3(5, 0, 0));
        Channel(h, e, BehaviorConstants.ActionIdOpenDoor, NodeStatus.Running, 1, door);

        var first = Single(Gather(h, 5.0), 2001);
        Assert.Equal(HrotAction.OpenDoor, first.Action);
        Assert.Equal(HrotActionState.Running, first.ActionState);
        Assert.Equal(3001, first.ActionTarget);
        Assert.Equal(5.0, first.ActionStartedAt);

        // still running later: nothing changed, nothing is sent
        Assert.Empty(Gather(h, 6.0));

        // it settles: the start time stays the time it was first seen running
        Channel(h, e, BehaviorConstants.ActionIdOpenDoor, NodeStatus.Success, 1, door);
        var done = Single(Gather(h, 7.0), 2001);
        Assert.Equal(HrotActionState.Success, done.ActionState);
        Assert.Equal(5.0, done.ActionStartedAt);

        // a new run of the same action restarts the clock
        Channel(h, e, BehaviorConstants.ActionIdOpenDoor, NodeStatus.Running, 2, door);
        Assert.Equal(9.0, Single(Gather(h, 9.0), 2001).ActionStartedAt);
    }

    [Fact]
    public void A_channel_with_no_action_gives_none()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        Channel(h, e, 0, NodeStatus.Success, 0, Entity.Null);

        var d = Single(Gather(h, 1.0), 2001);

        Assert.Equal(HrotAction.None, d.Action);
        Assert.Equal(HrotActionState.None, d.ActionState);
        Assert.Equal(0.0, d.ActionStartedAt);
    }

    [Fact]
    public void Embarked_soldier_has_vehicle_and_seat_role()
    {
        using var h = Live();
        var vehicle = h.AddHrotEntity(2100, new Vector3(3, 0, 0));
        var seats = new CarrierSeats { SeatCount = 2 };
        seats.Roles[0] = SeatRole.Driver;
        seats.Roles[1] = SeatRole.Gunner;
        h.World.AddComponent(vehicle, seats);
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new IsEmbarkedTag { VehicleEntity = vehicle, Seat = 1, Mode = CarryMode.Seated });

        var d = Single(Gather(h, 1.0), 2001);

        Assert.Equal(2100, d.SeatVehicle);
        Assert.Equal(HrotSeatRole.Gunner, d.SeatRole);
        Assert.Equal(HrotCarryMode.Seated, d.Carry);
    }

    [Fact]
    public void A_carried_casualty_has_the_carry_mode()
    {
        using var h = Live();
        var carrier = Soldier(h, 2002);
        var seats = new CarrierSeats { SeatCount = 1 };
        seats.Roles[0] = SeatRole.Passenger;
        h.World.AddComponent(carrier, seats);
        var casualty = Soldier(h, 2001);
        h.World.AddComponent(casualty, new IsEmbarkedTag { VehicleEntity = carrier, Seat = 0, Mode = CarryMode.Dragged });

        var d = Single(Gather(h, 1.0), 2001);

        Assert.Equal(2002, d.SeatVehicle);
        Assert.Equal(HrotSeatRole.Passenger, d.SeatRole);
        Assert.Equal(HrotCarryMode.Dragged, d.Carry);
    }

    [Fact]
    public void Vehicle_gets_no_person_detail()
    {
        using var h = Live();
        var tank = h.AddHrotEntity(2100, new Vector3(3, 0, 0));
        h.World.AddComponent(tank, new Demeanour { Kind = GestureKind.Waving });
        h.World.AddComponent(tank, new LookState { HasTarget = 1, Target = new Vector3(1, 2, 3) });

        Assert.Empty(Gather(h, 1.0));
    }

    [Fact]
    public void Unchanged_person_sends_nothing_again()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new Demeanour { Kind = GestureKind.HandsUp });

        Assert.Single(Gather(h, 1.0));
        Assert.Empty(Gather(h, 2.0));
        Assert.Empty(Gather(h, 3.0));

        h.World.SetComponent(e, new Demeanour { Kind = GestureKind.None });
        Assert.Equal(HrotGesture.None, Single(Gather(h, 4.0), 2001).Gesture);
    }

    [Fact]
    public void A_person_that_leaves_and_returns_is_sent_again()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        Assert.Single(Gather(h, 1.0));

        h.RemoveHrotEntity(e);
        Assert.Empty(Gather(h, 2.0));   // gone: the entity is removed, no detail
        Soldier(h, 2001);

        Assert.Single(Gather(h, 3.0));
    }

    // ---- DD-045 (T-108): a man on a crossing (HROT's LinkTraversal) ----

    private static LinkTraversal Crossing(TraversalKind kind, float elapsed, float duration, Vector3 from, Vector3 to) =>
        new() { Kind = kind, Phase = 1, From = from, To = to, Elapsed = elapsed, Duration = duration };

    /// <summary>
    /// A man given a Climb then a Ladder sends exactly one sample at each crossing's start with HROT's kind, ends and duration and start = now - Elapsed, NOTHING while either progresses over many frames (Elapsed grows, the sim clock runs),
    /// and one at each end (Walk, zero ends); a man with no crossing says Walk and zeros. Mutations: start not subtracting Elapsed fails the start equality; a diff that includes the start sends every frame and fails the empty-frames loop.
    /// </summary>
    [Fact]
    public void A_crossing_is_sent_at_its_start_never_while_it_progresses_and_once_at_its_end()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        var none = Single(Gather(h, 1.0), 2001);
        Assert.Equal((HrotTraversalKind.Walk, HrotVec3.Zero, HrotVec3.Zero, 0.0, 0f), (none.LinkKind, none.LinkFrom, none.LinkTo, none.LinkStart, none.LinkDuration));
        Assert.Empty(Gather(h, 1.1));

        foreach (var (kind, from, to, duration, now, elapsed) in new[]
        {
            (TraversalKind.Climb, new Vector3(10f, 20f, 0f), new Vector3(11.5f, 20f, 1.2f), 2.5f, 30.0, 0.05f),
            (TraversalKind.Ladder, new Vector3(40f, 8f, 0f), new Vector3(40f, 9.2f, 6f), 9f, 60.0, 0.3f),
        })
        {
            h.World.AddComponent(e, Crossing(kind, elapsed, duration, from, to));
            var start = Single(Gather(h, now), 2001);
            Assert.Equal(PivotEnum<HrotTraversalKind>.Of(kind), start.LinkKind);
            Assert.Equal((new HrotVec3(from.X, from.Y, from.Z), new HrotVec3(to.X, to.Y, to.Z), duration), (start.LinkFrom, start.LinkTo, start.LinkDuration));
            Assert.Equal(now - elapsed, start.LinkStart, 1e-6);   // HROT's wire: the start is now - Elapsed

            float e2 = elapsed;
            for (int i = 1; i <= 300; i++)   // it progresses over many frames: the clock runs, Elapsed grows (a float, so the derived start drifts)
            {
                e2 += 1f / 60f;
                h.World.SetComponent(e, Crossing(kind, Math.Min(e2, duration), duration, from, to));
                Assert.Empty(Gather(h, now + i / 60.0));
            }

            h.World.RemoveComponent<LinkTraversal>(e);
            var end = Single(Gather(h, now + 10.0), 2001);
            Assert.Equal((HrotTraversalKind.Walk, HrotVec3.Zero, HrotVec3.Zero, 0.0, 0f), (end.LinkKind, end.LinkFrom, end.LinkTo, end.LinkStart, end.LinkDuration));
            Assert.Empty(Gather(h, now + 11.0));
        }
    }

    /// <summary>Two crossings with the same kind, ends and duration back to back are two starts (the Walk between is a change). A kind that is not a man's crossing (a vault) is still stated as HROT has it.</summary>
    [Fact]
    public void Two_identical_crossings_back_to_back_are_both_sent()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        Single(Gather(h, 1.0), 2001);
        var from = new Vector3(1, 2, 0); var to = new Vector3(2, 2, 1.2f);
        h.World.AddComponent(e, Crossing(TraversalKind.Climb, 0f, 2.5f, from, to));
        Assert.Equal(HrotTraversalKind.Climb, Single(Gather(h, 5.0), 2001).LinkKind);
        h.World.RemoveComponent<LinkTraversal>(e);
        Assert.Equal(HrotTraversalKind.Walk, Single(Gather(h, 8.0), 2001).LinkKind);
        h.World.AddComponent(e, Crossing(TraversalKind.Climb, 0f, 2.5f, from, to));
        var again = Single(Gather(h, 12.0), 2001);
        Assert.Equal((HrotTraversalKind.Climb, 12.0), (again.LinkKind, again.LinkStart));
    }

    /// <summary>The crossing's kinds are mapped by NAME from HROT's enumeration, every member (a member HROT adds is Walk, never another member).</summary>
    [Fact]
    public void Every_HROT_traversal_kind_goes_to_the_pivot_member_of_its_name()
    {
        foreach (var k in Enum.GetValues<TraversalKind>())
        {
            Assert.Equal(k.ToString(), PivotEnum<HrotTraversalKind>.Of(k).ToString());
        }

        Assert.Equal(HrotTraversalKind.Walk, PivotEnum<HrotTraversalKind>.Of((TraversalKind)200));
    }

    /// <summary>A steady gather of a man on a crossing allocates nothing (the hot path, R-2084).</summary>
    [Fact]
    public void A_steady_gather_of_a_man_on_a_crossing_allocates_nothing()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, Crossing(TraversalKind.Ladder, 0.1f, 9f, new Vector3(1, 1, 0), new Vector3(1, 2, 6)));
        var gather = new PersonDetailGather();
        Assert.True(gather.TryGather(h.World, h.TestTkb, e, 2001, 10.0, out var first));
        Assert.Equal(HrotTraversalKind.Ladder, first.LinkKind);
        for (int i = 0; i < 50; i++)
        {
            h.World.SetComponent(e, Crossing(TraversalKind.Ladder, 0.1f + i * 0.02f, 9f, new Vector3(1, 1, 0), new Vector3(1, 2, 6)));
            Assert.False(gather.TryGather(h.World, h.TestTkb, e, 2001, 10.0 + i * 0.02, out _));
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            gather.TryGather(h.World, h.TestTkb, e, 2001, 12.0 + i * 0.02, out _);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady crossing gather allocated {allocated} B in 200 calls");
    }

    /// <summary>DD-045 s10: a man with an OverSide crossing sends LinkKind OverSide at its start (HROT's name, not the Walk fallback).</summary>
    [Fact]
    public void An_over_the_side_crossing_is_sent_as_OverSide()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        Single(Gather(h, 1.0), 2001);
        h.World.AddComponent(e, Crossing(TraversalKind.OverSide, 0f, 1.5f, new Vector3(5, 5, 1), new Vector3(6, 5, 0)));
        var d = Single(Gather(h, 2.0), 2001);
        Assert.Equal((HrotTraversalKind.OverSide, 1.5f), (d.LinkKind, d.LinkDuration));
    }

    /// <summary>DD-045 s10: Swimming 0 -> 1 -> 0 is exactly two changes, nothing in between over many frames, 0 B steady.</summary>
    [Fact]
    public void Swimming_is_sent_on_change_only_and_a_steady_swimmer_allocates_nothing()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        h.World.AddComponent(e, new StanceIntent { TargetStance = StanceId.Standing });
        h.World.AddComponent(e, new StanceStatus { CurrentStance = StanceId.Standing, Phase = StanceTransitionPhase.Idle });
        Assert.False(Single(Gather(h, 1.0), 2001).Swimming);
        for (int i = 0; i < 30; i++) Assert.Empty(Gather(h, 1.1 + i * 0.1));
        h.World.SetComponent(e, new StanceStatus { CurrentStance = StanceId.Standing, Phase = StanceTransitionPhase.Idle, Swimming = 1 });
        Assert.True(Single(Gather(h, 10.0), 2001).Swimming);
        for (int i = 0; i < 100; i++) Assert.Empty(Gather(h, 10.1 + i * 0.1));
        h.World.SetComponent(e, new StanceStatus { CurrentStance = StanceId.Standing, Phase = StanceTransitionPhase.Idle, Swimming = 0 });
        Assert.False(Single(Gather(h, 30.0), 2001).Swimming);
        Assert.Empty(Gather(h, 31.0));

        h.World.SetComponent(e, new StanceStatus { CurrentStance = StanceId.Standing, Phase = StanceTransitionPhase.Idle, Swimming = 1 });
        var gather = new PersonDetailGather();
        Assert.True(gather.TryGather(h.World, h.TestTkb, e, 2001, 40.0, out var first));
        Assert.True(first.Swimming);
        for (int i = 0; i < 50; i++) gather.TryGather(h.World, h.TestTkb, e, 2001, 40.0 + i, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) gather.TryGather(h.World, h.TestTkb, e, 2001, 100.0 + i, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady swimmer gather allocated {allocated} B");
    }

    private static void Affected(PackHarness h, Entity who, double knocked, double stunned = 0.0, double irritated = 0.0)
    {
        var state = new EffectState { KnockedDownUntil = (SimInstant)knocked, StunnedUntil = (SimInstant)stunned, IrritatedUntil = (SimInstant)irritated };
        if (h.World.HasComponent<EffectState>(who))
        {
            h.World.SetComponent(who, state);
        }
        else
        {
            h.World.AddComponent(who, state);
        }
    }

    /// <summary>
    /// DD-051 sections 10 and 11: seeded hits, extensions, shorter hits and expiry of the knockdown, the stun and the irritant, independent of each other, over several men; each sent value is HROT's while ahead and 0 after,
    /// and a sample only when one of them changes (an expiry's 0 once).
    /// </summary>
    [Fact]
    public void The_effect_times_follow_HROTs_hits_extensions_and_expiry_and_are_sent_only_on_a_change()
    {
        using var h = Live();
        int[] ids = [2001, 2002, 2003];
        var men = ids.ToDictionary(i => i, i => Soldier(h, i));
        var hrot = ids.ToDictionary(i => i, _ => new double[3]);
        var client = ids.ToDictionary(i => i, _ => new double[3]);
        h.World.SetSingleton(new GlobalTime { TotalTime = 1.0 });
        Gather(h, 1.0);

        var rng = new Random(119);
        double now = 1.0;
        int[] hits = new int[3], extensions = new int[3], expiries = new int[3];
        int quiet = 0, alone = 0;
        for (int step = 0; step < 1500; step++)
        {
            now += 0.25 * (1 + rng.Next(4));
            int id = ids[rng.Next(ids.Length)];
            if (rng.Next(2) == 0)
            {
                int which = rng.Next(3);
                double until = now + 0.5 * rng.Next(-2, 30);   // some already passed
                if (hrot[id][which] > now && until > hrot[id][which])
                {
                    extensions[which]++;
                }

                hits[which]++;
                hrot[id][which] = until;
                Affected(h, men[id], hrot[id][0], hrot[id][1], hrot[id][2]);
            }

            h.World.SetSingleton(new GlobalTime { TotalTime = now });   // HROT reads the lying stance of a knocked-down man off its own clock: the same as the gathered time, as on a node
            var sent = Gather(h, now);
            foreach (int man in ids)
            {
                var expected = hrot[man].Select(t => t > now ? t : 0.0).ToArray();
                if (expected.SequenceEqual(client[man]))
                {
                    Assert.DoesNotContain(sent, d => d.Id == man);
                    quiet++;
                    continue;
                }

                var d = Single(sent, man);
                Assert.Equal(expected, new[] { d.KnockedDownUntil, d.StunnedUntil, d.IrritatedUntil });
                int changed = 0;
                for (int f = 0; f < 3; f++)
                {
                    expiries[f] += expected[f] == 0.0 && client[man][f] != 0.0 ? 1 : 0;
                    changed += expected[f] != client[man][f] ? 1 : 0;
                }

                alone += changed == 1 ? 1 : 0;
                client[man] = expected;
            }
        }

        Assert.True(hits.Min() > 150 && extensions.Min() > 20 && expiries.Min() > 50 && quiet > 500 && alone > 300,
            $"hits {string.Join(',', hits)}, extensions {string.Join(',', extensions)}, expiries {string.Join(',', expiries)}, quiet {quiet}, one field alone {alone}");
    }

    /// <summary>DD-051 section 11: HROT's own systems (a lethal burst, then its health owner) write the times; the man sent is down, then unsteady 2.6 s longer (HROT CE-3930).</summary>
    [Fact]
    public void A_lethal_burst_by_HROTs_own_systems_leaves_him_unsteady_after_the_knockdown()
    {
        using var h = Live();
        var man = Soldier(h, 2001);
        const long Bomb = 6091;
        var bomb = new Fdp.Interfaces.TkbTemplate("test bomb", Bomb) { DisType = new DISEntityType { Kind = 2 } };
        bomb.AddDescriptor(new WarheadDto { Kind = WarheadKind.HighExplosive, ExplosiveKg = 2f, BlastLethalRadiusM = 2f, BlastInjuryRadiusM = 6f, BlastLethalDamage = 100f });
        h.TestTkb.Register(bomb);
        h.World.SetSingletonManaged<Fdp.Interfaces.ITkbDatabase>(h.TestTkb);
        h.World.SetSingletonManaged(new TerrainWorld { BoundsMin = new Vector2(-50, -50), BoundsMax = new Vector2(50, 50) });
        foreach (var register in new Action[]
        {
            () => h.World.RegisterComponent<Health>(), () => h.World.RegisterComponent<PhysicsCollider>(), () => h.World.RegisterComponent<StanceIntent>(), () => h.World.RegisterComponent<DoorState>(),
            () => h.World.RegisterManagedComponent<TerrainObjectKey>(), () => h.World.RegisterEvent<DetonationNotification>(), () => h.World.RegisterEvent<DamageAssessedEvent>(),
            () => h.World.RegisterEvent<DoorCommandEvent>(), () => h.World.RegisterEvent<ManDownedEvent>(),
        })
        {
            register();
        }

        h.World.SetComponent(man, new SimTransform { Position = new Vector3(9, 0, 0), Rotation = Quaternion.Identity });
        h.World.SetComponent(man, new Health { Current = 100f, Max = 100f });
        h.World.SetAuthority<Health>(man, true);   // HROT applies a hit on the node that claims Health
        h.World.SetSingleton(new GlobalTime { TotalTime = 100.0 });
        Gather(h, 100.0);

        h.World.Bus.Publish(new DetonationNotification { HitX = 0, HitY = 0, HitZ = 0.1f, Ammo = Bomb });
        h.World.Bus.SwapBuffers();
        new AreaEffectSystem().Execute(h.World, 0.016f);
        h.World.Bus.SwapBuffers();
        new HealthApplicationSystem().Execute(h.World, 0.016f);

        var d = Single(Gather(h, 100.0), 2001);
        Assert.True(d.KnockedDownUntil >= 100.0 + AreaEffectSystem.ShockRiseSeconds, $"knocked down until {d.KnockedDownUntil}");
        Assert.Equal(d.KnockedDownUntil + AreaEffectSystem.UnsteadySeconds, d.StunnedUntil, 3);
        Assert.Equal(0.0, d.IrritatedUntil);

        double up = d.KnockedDownUntil + 0.5;
        h.World.SetSingleton(new GlobalTime { TotalTime = up });
        var risen = Single(Gather(h, up), 2001);
        Assert.Equal((0.0, d.StunnedUntil), (risen.KnockedDownUntil, risen.StunnedUntil));   // on his feet, still unsteady
    }

    [Fact]
    public void A_steady_affected_man_allocates_nothing()
    {
        using var h = Live();
        var e = Soldier(h, 2001);
        Affected(h, e, 1000.0, 1002.6, 1003.0);
        var sent = Single(Gather(h, 1.0), 2001);
        Assert.Equal((1000.0, 1002.6, 1003.0), (sent.KnockedDownUntil, sent.StunnedUntil, sent.IrritatedUntil));
        var gather = new PersonDetailGather();
        Assert.True(gather.TryGather(h.World, h.TestTkb, e, 2001, 10.0, out _));
        for (int i = 0; i < 20; i++) gather.TryGather(h.World, h.TestTkb, e, 2001, 11.0 + i, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) gather.TryGather(h.World, h.TestTkb, e, 2001, 40.0 + i, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady affected gather allocated {allocated} B");
    }

    /// <summary>
    /// DD-053: seeded crossings (every HROT kind, doors none or any id, sides left / right / none, the crossing removed): after every gather the door is HROT's <c>OpeningIdPlus1 - 1</c> (255 = none), the side follows HROT's sign,
    /// both are reset when the crossing ends, and a sample goes out only when something changed, the door or the side alone included.
    /// </summary>
    [Fact]
    public void The_door_and_side_follow_HROTs_crossing_and_a_change_of_either_alone_is_sent()
    {
        using var h = Live();
        h.World.RegisterComponent<LinkTraversal>();
        var man = Soldier(h, 2001);
        // DD-053 section 9: the vehicle the crossing is through - two real ones, none, a destroyed one and one with no network id
        var first = h.AddHrotEntity(3001, new Vector3(20, 0, 0), tkb: 100);
        var second = h.AddHrotEntity(3002, new Vector3(30, 0, 0), tkb: 100);
        var dead = h.World.CreateEntity();
        h.World.DestroyEntity(dead);
        var unnamed = h.World.CreateEntity();
        (Entity Vehicle, int Id)[] vehicles = [(first, 3001), (second, 3002), (Entity.Null, 0), (default, 0), (dead, 0), (unnamed, 0)];
        int vehicleId = 0;
        Gather(h, 1.0);

        var kinds = Enum.GetValues<TraversalKind>();
        var rng = new Random(123);
        var link = default(LinkTraversal);
        bool has = false;
        var client = (Kind: HrotTraversalKind.Walk, Door: (byte)255, Side: HrotVehicleSide.None, To: HrotVec3.Zero, Vehicle: 0);
        int sends = 0, doorAlone = 0, sideAlone = 0, vehicleAlone = 0, withVehicle = 0, ends = 0, quiet = 0;
        var seen = new HashSet<TraversalKind>();
        for (int step = 0; step < 2000; step++)
        {
            switch (rng.Next(7))
            {
                case 0:
                    has = false;
                    break;
                case 1:
                    has = true;
                    var chosen = vehicles[rng.Next(vehicles.Length)];
                    vehicleId = chosen.Id;
                    link = new LinkTraversal { Kind = kinds[rng.Next(kinds.Length)], From = new Vector3(1, 0, 0), To = new Vector3(rng.Next(2, 5), 0, 0), Duration = 2f, OpeningIdPlus1 = (byte)rng.Next(0, 6), Side = (sbyte)(rng.Next(3) - 1), Vehicle = chosen.Vehicle };
                    break;
                case 6:
                    var other = vehicles[rng.Next(vehicles.Length)];
                    vehicleId = other.Id;
                    link.Vehicle = other.Vehicle;
                    break;
                case 2:
                    link.OpeningIdPlus1 = rng.Next(4) == 0 ? (byte)255 : (byte)rng.Next(0, 4);
                    break;
                case 3:
                    link.Side = (sbyte)(rng.Next(3) - 1);
                    break;
                default:
                    link.Elapsed = (float)rng.NextDouble();   // the crossing going on: no change
                    break;
            }

            if (has)
            {
                if (h.World.HasComponent<LinkTraversal>(man))
                {
                    h.World.SetComponent(man, link);
                }
                else
                {
                    h.World.AddComponent(man, link);
                }
            }
            else if (h.World.HasComponent<LinkTraversal>(man))
            {
                h.World.RemoveComponent<LinkTraversal>(man);
            }

            bool crossing = has && link.Kind != TraversalKind.Walk;
            if (crossing)
            {
                seen.Add(link.Kind);
            }

            var expected = crossing
                ? (Kind: (HrotTraversalKind)(byte)link.Kind, Door: link.OpeningIdPlus1 == 0 ? (byte)255 : (byte)(link.OpeningIdPlus1 - 1), Side: link.Side > 0 ? HrotVehicleSide.Left : link.Side < 0 ? HrotVehicleSide.Right : HrotVehicleSide.None,
                    To: new HrotVec3(link.To.X, link.To.Y, link.To.Z), Vehicle: vehicleId)
                : (Kind: HrotTraversalKind.Walk, Door: (byte)255, Side: HrotVehicleSide.None, To: HrotVec3.Zero, Vehicle: 0);
            var sent = Gather(h, 2.0 + step * 0.05);
            if (expected == client)
            {
                Assert.Empty(sent);
                quiet++;
                continue;
            }

            var d = Single(sent, 2001);
            Assert.Equal(expected, (d.LinkKind, d.LinkOpeningId, d.LinkSide, d.LinkTo, d.LinkVehicleId));
            withVehicle += d.LinkVehicleId != 0 ? 1 : 0;
            vehicleAlone += expected.Vehicle != client.Vehicle && (expected.Kind, expected.Door, expected.Side, expected.To) == (client.Kind, client.Door, client.Side, client.To) ? 1 : 0;
            sends++;
            doorAlone += expected.Door != client.Door && (expected.Kind, expected.Side, expected.To, expected.Vehicle) == (client.Kind, client.Side, client.To, client.Vehicle) ? 1 : 0;
            sideAlone += expected.Side != client.Side && (expected.Kind, expected.Door, expected.To, expected.Vehicle) == (client.Kind, client.Door, client.To, client.Vehicle) ? 1 : 0;
            ends += expected.Kind == HrotTraversalKind.Walk ? 1 : 0;
            client = expected;
        }

        Assert.True(seen.Count == kinds.Length - 1 && sends > 500 && doorAlone > 60 && sideAlone > 60 && vehicleAlone > 40 && withVehicle > 100 && ends > 100 && quiet > 500,
            $"kinds {seen.Count}, sends {sends}, door alone {doorAlone}, side alone {sideAlone}, vehicle alone {vehicleAlone}, with a vehicle {withVehicle}, ends {ends}, quiet {quiet}");
    }

    /// <summary>DD-053 section 9: HROT takes a man off his seat at the start of an EXIT crossing, so only the crossing names the vehicle.</summary>
    [Fact]
    public void An_exit_crossing_of_a_man_with_no_seat_still_carries_the_vehicle()
    {
        using var h = Live();
        h.World.RegisterComponent<LinkTraversal>();
        var man = Soldier(h, 2001);
        var car = h.AddHrotEntity(3001, new Vector3(20, 0, 0), tkb: 100);
        h.World.AddComponent(man, new LinkTraversal { Kind = TraversalKind.ExitVehicle, From = new Vector3(20, 0, 1), To = new Vector3(20, 1, 0), Duration = 2f, OpeningIdPlus1 = 1, Side = 1, Vehicle = car });

        var d = Single(Gather(h, 1.0), 2001);

        Assert.Equal((HrotTraversalKind.ExitVehicle, 0, 3001), (d.LinkKind, d.SeatVehicle, d.LinkVehicleId));

        var gather = new PersonDetailGather();
        Assert.True(gather.TryGather(h.World, h.TestTkb, man, 2001, 2.0, out _));
        for (int i = 0; i < 20; i++) gather.TryGather(h.World, h.TestTkb, man, 2001, 3.0 + i, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) gather.TryGather(h.World, h.TestTkb, man, 2001, 40.0 + i, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady boarding gather allocated {allocated} B");
    }
}

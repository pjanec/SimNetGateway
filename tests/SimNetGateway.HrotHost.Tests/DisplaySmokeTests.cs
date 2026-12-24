using System.Numerics;
using Fdp.Core;
using Fdp.Interfaces;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Behavior.Possession;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Motion;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-048 (T-113): the display smoke over HROT's REAL component, request and system - <c>DisplaySmoke</c> on the vehicle's look (never <c>OwnRgba</c>), a client's <c>SmokeSeq</c> as one <c>DisplaySmoke.Request</c>, and both ends together.
/// </summary>
public class DisplaySmokeTests
{
    private const int SeatStation = PackHarness.LocalNodeId | (1 << 16);
    private const long Mb339 = 419;

    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

        public List<T> Of<T>() => All.OfType<T>().ToList();
    }

    private sealed class Stage : PackHarness
    {
        private long _ms = 1_000;
        private double _now = 1000;
        private uint _seq;

        public Stage()
            : base(dis: true)
        {
            foreach (var template in Hrot.Map.Common.HrotEnvironment.CreateTkb().GetAll())
            {
                TestTkb.Register(template);
            }

            RegisterTemplate(300, 3);
            World.SetSingletonManaged<ITkbDatabase>(TestTkb);
            World.RegisterComponent<DisplaySmoke>();
            World.RegisterEvent<DisplaySmokeRequestEvent>();
            Station.NowMs = () => _ms;
            Steps(3);
        }

        public HrotPlayerStation Station => System.PlayerStation;

        public Entity Jet(int id, uint own = 0x009246FFu) => Add(id, Mb339, new DisplaySmoke { OwnRgba = own });

        private Entity Add(int id, long type, DisplaySmoke smoke)
        {
            var e = AddHrotEntity(id, new Vector3(id % 100, 0, 500), tkb: type);
            World.AddComponent(e, smoke);
            return e;
        }

        public Entity Person(int id) => AddHrotEntity(id, new Vector3(0, 0, 0), tkb: 300);

        /// <summary>A control frame of the client; everything but the smoke is idle.</summary>
        public void Send(byte smokeSeq, int target = 0, bool on = false, uint rgba = 0) => Station.Control(new PlayerControl(
            ++_seq, 0f, 0f, 0f, 0f, 0f, 0, false, 0, HrotVec3.Zero, 0, 0, 0, 0, 0, 0, 0, 0, 0f, false, HrotVec3.Zero, HrotVec3.Zero, 0,
            SmokeSeq: smokeSeq, SmokeTarget: target, SmokeOn: on, SmokeRgba: rgba));

        public List<DisplaySmokeRequestEvent> Requests()
        {
            World.Bus.SwapBuffers();
            var list = new List<DisplaySmokeRequestEvent>();
            foreach (ref readonly var e in World.ReadEvents<DisplaySmokeRequestEvent>())
            {
                list.Add(e);
            }

            return list;
        }

        public Entity Play()
        {
            var man = Person(1001);
            World.AddComponent(man, new Hrot.Common.Playable { Side = ForceId.Friend, SlotName = new FixedString32("Pilot") });
            Steps(2);
            Assert.True(Station.Join(new PlayerJoin(PlayerJoinKind.Unit, 1001, null)));
            if (!World.IsComponentTypeRegistered<PossessedBy>())
            {
                World.RegisterComponent<PossessedBy>();
            }

            World.AddComponent(man, new PossessedBy { StationNodeId = (StationId)SeatStation, Mode = PossessionMode.Fps, Epoch = 1 });
            Steps(2);
            Assert.Equal(PlayerSlotState.Playing, Station.Slot.State);
            return man;
        }

        public Capture Gather(double simTime = 1.0)
        {
            var inbound = new InMemoryInbound(new SourceId(99), "test");
            _now += 0.1;
            Adapter.GatherEntities(World, inbound, _now, simTime);
            var sink = new Capture();
            inbound.Drain(sink, int.MaxValue);
            return sink;
        }
    }

    [Fact]
    public void The_look_follows_HROTs_DisplaySmoke_through_random_switches_and_is_sent_only_on_a_change()
    {
        using var h = new Stage();
        var ids = new[] { 2001, 2002, 2003 };
        var colours = new uint[] { 0, 0xFFFFFFFF, 0x00A000FF, 0xC00000FF };
        var jets = ids.ToDictionary(i => i, i => h.Jet(i, own: 0x11000000u + (uint)i));
        var last = new Dictionary<int, HrotVehicleLook>();
        foreach (var l in h.Gather().Of<HrotVehicleLook>())
        {
            last[l.Id] = l;
        }

        var rng = new Random(48);
        int changes = 0;
        double now = 10.0;
        for (int step = 0; step < 500; step++)
        {
            now += rng.NextDouble();
            int id = ids[rng.Next(ids.Length)];
            var before = h.World.GetComponentRO<DisplaySmoke>(jets[id]);
            if (rng.Next(5) != 0)
            {
                DisplaySmoke.Switch(h.World, jets[id], rng.Next(2) == 0, colours[rng.Next(colours.Length)], now);
            }
            else if (rng.Next(2) == 0)
            {
                var own = before;
                own.OwnRgba = (uint)rng.Next();   // never drawn: must not resend
                h.World.SetComponent(jets[id], own);
            }

            var after = h.World.GetComponentRO<DisplaySmoke>(jets[id]);
            bool changed = after.On != before.On || after.Rgba != before.Rgba || after.Since != before.Since;
            var looks = h.Gather(now).Of<HrotVehicleLook>();
            Assert.Equal(changed ? [id] : [], looks.Select(l => l.Id));
            foreach (var l in looks)
            {
                last[l.Id] = l;
                changes++;
            }

            foreach (int i in ids)
            {
                var s = h.World.GetComponentRO<DisplaySmoke>(jets[i]);
                var l = last[i];
                Assert.Equal((s.On != 0, s.Rgba, s.Since), (l.DisplaySmokeOn, l.DisplaySmokeRgba, l.DisplaySmokeSince));
            }
        }

        Assert.True(changes > 150, "changes: " + changes);
    }

    [Fact]
    public void OwnRgba_is_never_on_the_wire_and_a_vehicle_without_the_component_is_off()
    {
        using var h = new Stage();
        h.Jet(2001, own: 0x0000FFFFu);
        var plain = h.AddHrotEntity(2002, Vector3.Zero, tkb: Mb339);
        var looks = h.Gather().Of<HrotVehicleLook>().ToDictionary(l => l.Id);
        Assert.Equal((false, 0u, 0.0), (looks[2001].DisplaySmokeOn, looks[2001].DisplaySmokeRgba, looks[2001].DisplaySmokeSince));
        Assert.Equal((false, 0u, 0.0), (looks[2002].DisplaySmokeOn, looks[2002].DisplaySmokeRgba, looks[2002].DisplaySmokeSince));
        Assert.True(h.World.IsAlive(plain));
    }

    /// <summary>Off and on again between two gathers: on and colour read the same, only <c>Since</c> moved - the trail starts a new stretch, so the look is sent.</summary>
    [Fact]
    public void A_new_Since_alone_is_sent()
    {
        using var h = new Stage();
        var jet = h.Jet(2001);
        DisplaySmoke.Switch(h.World, jet, true, 0xFF0000FF, 3.0);
        h.Gather();
        DisplaySmoke.Switch(h.World, jet, false, 0, 4.0);
        DisplaySmoke.Switch(h.World, jet, true, 0xFF0000FF, 5.0);
        var look = Assert.Single(h.Gather().Of<HrotVehicleLook>());
        Assert.Equal((true, 0xFF0000FFu, 5.0), (look.DisplaySmokeOn, look.DisplaySmokeRgba, look.DisplaySmokeSince));
    }

    [Fact]
    public void A_changed_SmokeSeq_is_one_request_with_the_latest_values()
    {
        using var h = new Stage();
        var jet = h.Jet(2001);
        h.Steps(2);
        h.Send(7, 2001, true, 0x00A000FF);   // the first frame only adopts the counter
        Assert.Empty(h.Requests());
        h.Send(7, 2001, true, 0x00A000FF);
        h.Send(7, 2001, true, 0x00A000FF);
        Assert.Empty(h.Requests());

        h.Send(8, 2001, true, 0x00A000FF);
        var one = Assert.Single(h.Requests());
        Assert.Equal((jet, true, 0x00A000FFu, Entity.Null), (one.Target, one.On, one.Rgba, one.Actor));   // no seat unit: an observer drives the show
        h.Send(8, 2001, true, 0x00A000FF);
        Assert.Empty(h.Requests());

        h.Send(13, 2001, false, 0);   // frames lost: one request, the latest values; rgba 0 stays 0
        var lost = Assert.Single(h.Requests());
        Assert.Equal((jet, false, 0u), (lost.Target, lost.On, lost.Rgba));
        h.Send(0, 2001, true, 0);     // the counter wraps: still one change
        Assert.Single(h.Requests());
        Assert.DoesNotContain(h.Log, l => l.Contains("display smoke"));
    }

    [Fact]
    public void Target_0_is_the_seats_vehicle_and_the_actor_is_the_seats_unit()
    {
        using var h = new Stage();
        var man = h.Play();
        var jet = h.Jet(2001);
        h.Steps(1);
        h.Send(1);
        h.Send(2, 0, true, 0xFF0000FF);   // he walks: his own unit
        var own = Assert.Single(h.Requests());
        Assert.Equal((man, man), (own.Target, own.Actor));

        if (!h.World.IsComponentTypeRegistered<IsEmbarkedTag>())
        {
            h.World.RegisterComponent<IsEmbarkedTag>();
        }

        h.World.AddComponent(man, new IsEmbarkedTag { VehicleEntity = jet });
        h.Send(3, 0, true, 0);
        var seated = Assert.Single(h.Requests());
        Assert.Equal((jet, man, 0u), (seated.Target, seated.Actor, seated.Rgba));
    }

    [Fact]
    public void An_unknown_or_destroyed_target_is_no_request_and_one_warning()
    {
        using var h = new Stage();
        var wreck = h.Jet(2002);
        h.World.AddComponent(wreck, new Health { Current = 0f, Max = 100f });
        h.Steps(2);
        h.Send(1, 9999);
        for (byte i = 2; i < 6; i++)
        {
            h.Send(i, 9999, true, 1);
            h.Send(i, 2002, true, 1);   // (same counter: nothing)
        }

        Assert.Empty(h.Requests());
        Assert.Single(h.Log, l => l.Contains("display smoke") && l.Contains("9999") && l.StartsWith("dps: warning:", StringComparison.Ordinal));
        h.Send(6, 2002, true, 1);
        h.Send(7, 2002, true, 1);
        Assert.Empty(h.Requests());
        Assert.Single(h.Log, l => l.Contains("display smoke of entity 2002"));
        h.Send(8, 0);   // an observer with target 0 has no vehicle
        Assert.Empty(h.Requests());
        Assert.Single(h.Log, l => l.Contains("display smoke of entity 0"));
    }

    [Fact]
    public void A_request_from_a_client_switches_the_jet_the_same_world_moves_and_the_look_follows()
    {
        using var h = new Stage();
        var jet = h.Jet(2001, own: 0x009246FF);
        h.Gather();
        h.Send(1);
        h.Send(2, 2001, true, 0);
        h.World.Bus.SwapBuffers();
        new DisplaySmokeSystem().Execute(h.World, 0.02f);
        var smoke = h.World.GetComponentRO<DisplaySmoke>(jet);
        Assert.Equal((1, 0x009246FFu), (smoke.On, smoke.Rgba));   // 0 = its own colour, resolved by HROT
        var look = Assert.Single(h.Gather().Of<HrotVehicleLook>());
        Assert.Equal((true, 0x009246FFu, smoke.Since), (look.DisplaySmokeOn, look.DisplaySmokeRgba, look.DisplaySmokeSince));

        h.Send(3, 2001, false, 0);
        h.World.Bus.SwapBuffers();
        new DisplaySmokeSystem().Execute(h.World, 0.02f);
        Assert.False(Assert.Single(h.Gather().Of<HrotVehicleLook>()).DisplaySmokeOn);
    }

    [Fact]
    public void A_steady_smoke_and_a_repeating_counter_allocate_0_B()
    {
        using var h = new Stage();
        var jet = h.Jet(2001);
        DisplaySmoke.Switch(h.World, jet, true, 0xFF0000FF, 3.0);
        h.Gather();
        var looks = new VehicleLookGather();
        var station = h.Station;
        h.Send(1, 2001);
        var frame = new PlayerControl(1, 0f, 0f, 0f, 0f, 0f, 0, false, 0, HrotVec3.Zero, 0, 0, 0, 0, 0, 0, 0, 0, 0f, false, HrotVec3.Zero, HrotVec3.Zero, 0, SmokeSeq: 1, SmokeTarget: 2001);
        for (int i = 0; i < 60; i++)
        {
            looks.TryGather(h.World, h.TestTkb, jet, 2001, 10.0 + i, out _);
            station.Control(in frame);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++)
        {
            looks.TryGather(h.World, h.TestTkb, jet, 2001, 100.0 + i, out _);
            station.Control(in frame);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady smoke gather allocated {allocated} B in 300 frames");
    }
}

using System.Numerics;
using Fdp.Core;
using Fdp.Interfaces;
using Fdp.Toolkit.Motion;
using Fdp.Toolkit.Navigation;
using Fdp.Toolkit.Tkb.Domain;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-047 (T-112): the airborne descent over HROT's REAL component and rules - <c>Descent</c> on <c>PersonState</c>'s pivot (every field, sent on a change only), the helicopter's ropes on its look (HROT's anchors and length,
/// out while it ropes or a man is still on one), and 0 B steady.
/// </summary>
public class AirborneDescentTests
{
    private const long Helo = 101, BareHelo = 102, NoCarrier = 100, ManyRopes = 103, Man = 300, ParachutistMan = 301;

    private static readonly Vector3[] HeloAnchors = [new(1.5f, 1.6f, 0.4f), new(1.5f, -1.6f, 0.4f), new(-1f, 1.6f, 0.4f)];

    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

        public List<T> Of<T>() => All.OfType<T>().ToList();
    }

    private sealed class Stage : PackHarness
    {
        private double _now = 100;

        public Stage()
            : base(dis: true)
        {
            Template(NoCarrier, 1);
            var helo = Template(Helo, 1);
            var def = new CarrierDefDto { RopeLengthM = 18.3f };
            foreach (var a in HeloAnchors)
            {
                def.RopeAnchors.Add(new RopeAnchorDto { X = a.X, Y = a.Y, Z = a.Z });
            }

            helo.AddDescriptor(def);
            Template(BareHelo, 1).AddDescriptor(new CarrierDefDto());
            var many = new CarrierDefDto { RopeLengthM = 25f };
            for (int i = 0; i < 11; i++)
            {
                many.RopeAnchors.Add(new RopeAnchorDto { X = i, Y = 1f, Z = 0f });
            }

            Template(ManyRopes, 1).AddDescriptor(many);
            Template(Man, 3);
            Template(ParachutistMan, 3).AddDescriptor(new ParachuteDto { Canopy = CanopyKind.RamAir, OpenSeconds = 2.5f });
            World.SetSingletonManaged<ITkbDatabase>(TestTkb);
            if (!World.IsComponentTypeRegistered<Descent>())
            {
                World.RegisterComponent<Descent>();
            }

            if (!World.IsComponentTypeRegistered<NavigationStatus>())
            {
                World.RegisterComponent<NavigationStatus>();
            }

            Steps(3);
        }

        private TkbTemplate Template(long id, byte disKind)
        {
            RegisterTemplate(id, disKind);
            TestTkb.TryGetByType(new TkbTypeId(id), out var t);
            return t;
        }

        public Entity Vehicle(int id, long type, Vector3 at = default) => AddHrotEntity(id, at, tkb: type);

        public Entity Soldier(int id, long type = Man) => AddHrotEntity(id, new Vector3(0, 0, 0), tkb: type);

        public void Set<T>(Entity e, T component)
            where T : unmanaged
        {
            if (World.HasComponent<T>(e))
            {
                World.SetComponent(e, component);
            }
            else
            {
                World.AddComponent(e, component);
            }
        }

        public void Hold(Entity e, NavigationPhase phase) => Set(e, new NavigationStatus { Phase = phase });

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

    private sealed record Facts(HrotDescentKind Kind, HrotDescentPhase Phase, HrotCanopyKind Canopy, double Start, int Anchor, byte Index, float Open)
    {
        public static readonly Facts None = new(HrotDescentKind.None, HrotDescentPhase.Exit, HrotCanopyKind.NoCanopy, 0.0, 0, 0, 0f);

        public static Facts Of(HrotPersonDetail d) => new(d.DescentKind, d.DescentPhase, d.Canopy, d.DescentPhaseStart, d.DescentAnchor, d.DescentAnchorIndex, d.CanopyOpenSeconds);
    }

    [Fact]
    public void A_mans_descent_follows_HROTs_Descent_through_random_descents_and_is_sent_only_when_it_changes()
    {
        using var h = new Stage();
        var anchors = new[] { 2001, 2002 };
        var anchorEntities = anchors.ToDictionary(a => a, a => h.Vehicle(a, Helo));
        var types = new Dictionary<int, long> { [3001] = Man, [3002] = ParachutistMan, [3003] = Man, [3004] = ParachutistMan };
        var men = types.Keys.ToArray();
        var entities = men.ToDictionary(m => m, m => h.Soldier(m, types[m]));
        var last = new Dictionary<int, HrotPersonDetail>();
        foreach (var d in h.Gather().Of<HrotPersonDetail>())
        {
            last[d.Id] = d;
        }

        var model = men.ToDictionary(m => m, _ => Facts.None);
        Assert.All(men, m => Assert.Equal(Facts.None, Facts.Of(last[m])));
        var rng = new Random(47);
        var kinds = Enum.GetValues<DescentKind>();
        var phases = Enum.GetValues<DescentPhase>();
        var canopies = Enum.GetValues<CanopyKind>();
        double sim = 2.0;
        int sends = 0;
        for (int step = 0; step < 800; step++)
        {
            sim += rng.NextDouble();
            int man = men[rng.Next(men.Length)];
            var e = entities[man];
            var want = model[man];
            int move = rng.Next(6);
            if (move == 0 && h.World.HasComponent<Descent>(e))
            {
                h.World.RemoveComponent<Descent>(e);   // landed for his landing time: HROT removes it
                want = Facts.None;
            }
            else if (move <= 3)
            {
                var d = h.World.HasComponent<Descent>(e) ? h.World.GetComponentRO<Descent>(e) : default;
                int anchor = d.Anchor.IsNull ? 0 : LookIds.NetworkIdOf(h.World, d.Anchor);
                if (move == 1 || !h.World.HasComponent<Descent>(e))   // a new descent
                {
                    anchor = rng.Next(3) == 0 ? 0 : anchors[rng.Next(anchors.Length)];
                    d = new Descent
                    {
                        Kind = kinds[rng.Next(kinds.Length)], Phase = phases[rng.Next(phases.Length)], Canopy = canopies[rng.Next(canopies.Length)], AnchorIndex = (byte)rng.Next(4),
                        PhaseSince = new SimInstant(sim), Anchor = anchor == 0 ? Entity.Null : anchorEntities[anchor],
                    };
                }
                else if (move == 2)   // the next phase
                {
                    d.Phase = phases[rng.Next(phases.Length)];
                    d.PhaseSince = new SimInstant(sim);
                }
                else   // the landing point moves (not on the wire)
                {
                    d.Target = new Vector3((float)sim, 0f, 0f);
                }

                h.Set(e, d);
                want = d.Kind == DescentKind.None
                    ? Facts.None
                    : new Facts((HrotDescentKind)(byte)d.Kind, (HrotDescentPhase)(byte)d.Phase, (HrotCanopyKind)(byte)d.Canopy, d.PhaseSince.Seconds, anchor, d.AnchorIndex,
                        d.Canopy == CanopyKind.NoCanopy || d.Kind == DescentKind.FastRope ? 0f : ParachuteModel.Of(h.World, e, d.Canopy).OpenSeconds);
            }
            // moves 4 and 5: only time passes

            var details = h.Gather(sim).Of<HrotPersonDetail>();
            Assert.Equal(want != model[man] ? [man] : [], details.Select(d => d.Id));
            sends += details.Count;
            model[man] = want;
            foreach (var d in details)
            {
                last[d.Id] = d;
            }

            foreach (int m in men)
            {
                Assert.Equal(model[m], Facts.Of(last[m]));
            }
        }

        Assert.True(sends > 200, "sends: " + sends);
    }

    [Fact]
    public void The_canopys_open_seconds_are_the_types_or_HROTs_default_and_0_on_a_rope_or_without_a_canopy()
    {
        using var h = new Stage();
        var plain = h.Soldier(3001);
        var trained = h.Soldier(3002, ParachutistMan);
        h.Gather();
        HrotPersonDetail Of(Entity e, int id, DescentKind kind, CanopyKind canopy)
        {
            h.Set(e, new Descent { Kind = kind, Phase = DescentPhase.Deploying, Canopy = canopy, PhaseSince = new SimInstant(1.0) });
            return Assert.Single(h.Gather().Of<HrotPersonDetail>(), d => d.Id == id);
        }

        Assert.Equal(4f, Of(plain, 3001, DescentKind.StaticLine, CanopyKind.Round).CanopyOpenSeconds);      // HROT's round default
        Assert.Equal(3f, Of(plain, 3001, DescentKind.FreeFall, CanopyKind.RamAir).CanopyOpenSeconds);       // HROT's ram-air default
        Assert.Equal(2.5f, Of(trained, 3002, DescentKind.FreeFall, CanopyKind.RamAir).CanopyOpenSeconds);   // his own parachute
        Assert.Equal(0f, Of(trained, 3002, DescentKind.FastRope, CanopyKind.Round).CanopyOpenSeconds);
        Assert.Equal(0f, Of(plain, 3001, DescentKind.Ejection, CanopyKind.NoCanopy).CanopyOpenSeconds);
    }

    [Fact]
    public void The_contracts_descent_enums_have_HROTs_names_and_numbers()
    {
        static (string, int)[] Of<T>(string prefix)
            where T : struct, Enum => Enum.GetValues<T>().Select(v => (v.ToString()[prefix.Length..], Convert.ToInt32(v))).ToArray();

        Assert.Equal(Of<DescentKind>(""), Of<Protocol.DdsPlayer.DescentKind>("DescentKind"));
        Assert.Equal(Of<DescentPhase>(""), Of<Protocol.DdsPlayer.DescentPhase>("DescentPhase"));
        Assert.Equal(Of<CanopyKind>(""), Of<Protocol.DdsPlayer.CanopyKind>("CanopyKind"));
    }

    private static Dictionary<int, HrotVehicleLook> Looks(Capture c) => c.Of<HrotVehicleLook>().ToDictionary(l => l.Id);

    private static void AssertRopes(Stage h, Entity vehicle, HrotVehicleLook look, int count)
    {
        Assert.True(look.RopesOut);
        Assert.Equal(DescentRules.RopeLength(h.World, vehicle), look.RopeLength);
        Assert.Equal(count, look.RopeAnchors!.Count);
        var tf = h.World.GetComponentRO<SimTransform>(vehicle);
        for (int i = 0; i < count; i++)
        {
            // the sent place in the vehicle frame, turned by the vehicle's pose, is where HROT hangs rope i
            Assert.True(DescentRules.TryAnchor(h.World, new Descent { Anchor = vehicle, AnchorIndex = (byte)i }, out var point, out _, out _));
            var a = look.RopeAnchors[i];
            var turned = tf.Position + Vector3.Transform(new Vector3((float)a.X, (float)a.Y, (float)a.Z), tf.Rotation);
            Assert.True(Vector3.Distance(point, turned) < 1e-3f, $"rope {i}: {point} vs {turned}");
        }
    }

    [Fact]
    public void A_roping_carriers_ropes_are_HROTs_anchors_and_length_or_two_default_ones()
    {
        using var h = new Stage();
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.0f);
        var helo = h.Vehicle(2001, Helo, new Vector3(50, 60, 20));
        h.World.SetComponent(helo, new SimTransform { Position = new Vector3(50, 60, 20), Rotation = turned });
        var bare = h.Vehicle(2002, BareHelo, new Vector3(10, 10, 20));
        var other = h.Vehicle(2003, NoCarrier, new Vector3(20, 20, 20));
        var many = h.Vehicle(2004, ManyRopes, new Vector3(30, 30, 20));
        var before = Looks(h.Gather());
        Assert.All(before.Values, l => Assert.Equal((false, 0f, true), (l.RopesOut, l.RopeLength, l.RopeAnchors is null)));

        foreach (var v in new[] { helo, bare, other, many })
        {
            h.Hold(v, NavigationPhase.Roping);
        }

        var looks = Looks(h.Gather());
        AssertRopes(h, helo, looks[2001], 3);
        Assert.Equal(18.3f, looks[2001].RopeLength);
        Assert.Equal(HeloAnchors.Select(a => new HrotVec3(a.X, a.Y, a.Z)), looks[2001].RopeAnchors!);
        foreach (var (v, id) in new[] { (bare, 2002), (other, 2003) })
        {
            AssertRopes(h, v, looks[id], 2);
            Assert.Equal(18f, looks[id].RopeLength);
            Assert.Equal([new HrotVec3(0, 1.2f, 0.5f), new HrotVec3(0, -1.2f, 0.5f)], looks[id].RopeAnchors!);
        }

        AssertRopes(h, many, looks[2004], 8);   // the contract's bound
        Assert.Empty(h.Gather().Of<HrotVehicleLook>());   // steady: nothing

        h.World.SetComponent(helo, new Fdp.Toolkit.Combat.Components.Health { Current = 0f, Max = 100f });
        Assert.False(Looks(h.Gather())[2001].RopesOut);   // HROT hangs no rope from a dead carrier
    }

    [Fact]
    public void Ropes_follow_Roping_and_stay_while_a_man_is_still_on_one()
    {
        using var h = new Stage();
        var helo = h.Vehicle(2001, Helo, new Vector3(0, 0, 20));
        var other = h.Vehicle(2002, Helo, new Vector3(100, 0, 20));
        var man = h.Soldier(3001);
        h.Gather();

        void Man(DescentKind kind, DescentPhase phase) => h.Set(man, new Descent { Kind = kind, Phase = phase, Anchor = helo, PhaseSince = new SimInstant(1.0) });

        h.Hold(helo, NavigationPhase.Roping);
        Assert.True(Looks(h.Gather())[2001].RopesOut);
        Man(DescentKind.FastRope, DescentPhase.Grip);
        Assert.Empty(h.Gather().Of<HrotVehicleLook>());

        h.Hold(helo, NavigationPhase.Landing);   // the hold is over, the man still slides
        Assert.Empty(h.Gather().Of<HrotVehicleLook>());
        Man(DescentKind.FastRope, DescentPhase.Brake);
        Assert.Empty(h.Gather().Of<HrotVehicleLook>());

        Man(DescentKind.FastRope, DescentPhase.Landed);
        var gone = Assert.Single(h.Gather().Of<HrotVehicleLook>());
        Assert.Equal((2001, false, 0f, true), (gone.Id, gone.RopesOut, gone.RopeLength, gone.RopeAnchors is null));

        Man(DescentKind.FastRope, DescentPhase.Slide);   // on a rope with no hold at all
        Assert.True(Assert.Single(h.Gather().Of<HrotVehicleLook>()).RopesOut);
        Man(DescentKind.FastRope, DescentPhase.Falling);   // he lost it
        Assert.False(Assert.Single(h.Gather().Of<HrotVehicleLook>()).RopesOut);
        Man(DescentKind.StaticLine, DescentPhase.Exit);   // a jumper from that door hangs no rope
        Assert.Empty(h.Gather().Of<HrotVehicleLook>());
        h.World.RemoveComponent<Descent>(man);
        Assert.Empty(h.Gather().Of<HrotVehicleLook>());
        Assert.True(h.World.IsAlive(other));
    }

    [Fact]
    public void A_steady_gather_with_descending_men_and_a_roping_helicopter_allocates_0_B()
    {
        using var h = new Stage();
        var helo = h.Vehicle(2001, Helo, new Vector3(0, 0, 20));
        h.Hold(helo, NavigationPhase.Roping);
        var roper = h.Soldier(3001);
        var jumper = h.Soldier(3002, ParachutistMan);
        h.Set(roper, new Descent { Kind = DescentKind.FastRope, Phase = DescentPhase.Slide, Anchor = helo, PhaseSince = new SimInstant(1.0) });
        h.Set(jumper, new Descent { Kind = DescentKind.FreeFall, Phase = DescentPhase.Canopy, Canopy = CanopyKind.RamAir, Anchor = helo, PhaseSince = new SimInstant(1.0) });
        h.Gather();

        var looks = new VehicleLookGather();
        var people = new PersonDetailGather();
        for (int i = 0; i < 60; i++)
        {
            looks.Begin(h.World);
            looks.TryGather(h.World, h.TestTkb, helo, 2001, 1.0 + i, out _);
            people.TryGather(h.World, h.TestTkb, roper, 3001, 1.0 + i, out _);
            people.TryGather(h.World, h.TestTkb, jumper, 3002, 1.0 + i, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++)
        {
            looks.Begin(h.World);
            looks.TryGather(h.World, h.TestTkb, helo, 2001, 100.0 + i, out _);
            people.TryGather(h.World, h.TestTkb, roper, 3001, 100.0 + i, out _);
            people.TryGather(h.World, h.TestTkb, jumper, 3002, 100.0 + i, out _);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady descent gather allocated {allocated} B in 300 frames");
    }
}

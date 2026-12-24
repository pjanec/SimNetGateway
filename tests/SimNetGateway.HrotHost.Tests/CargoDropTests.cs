using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Motion;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-049 (T-114): a vehicle's cargo drop over HROT's REAL components and rules - its <c>Descent</c> and <c>CargoRig</c> on the vehicle's look: <c>CargoRig.Holds</c>, the failed canopies, the de-rig progress in steps of 0.05, and 0 B steady.
/// </summary>
public class CargoDropTests
{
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
            RegisterTemplate(100, 1);
            if (!World.IsComponentTypeRegistered<Descent>())
            {
                World.RegisterComponent<Descent>();
            }

            World.RegisterComponent<CargoRig>();
            Steps(3);
        }

        public Entity Vehicle(int id) => AddHrotEntity(id, new Vector3(id % 100, 0, 300), tkb: 100);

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

    /// <summary>The fields except the de-rig progress, which is sent in steps.</summary>
    private sealed record Facts(HrotDescentKind Kind, HrotDescentPhase Phase, double Start, float Open, bool Rigged, byte Failed, bool Down)
    {
        public static Facts Of(HrotVehicleLook l) => new(l.DescentKind, l.DescentPhase, l.DescentPhaseStart, l.CanopyOpenSeconds, l.CargoRigged, l.CargoFailedCanopies, l.CargoTouchedDown);

        public static Facts Hrot(Stage h, Entity e)
        {
            var d = h.World.HasComponent<Descent>(e) ? h.World.GetComponentRO<Descent>(e) : default;
            var rig = h.World.HasComponent<CargoRig>(e) ? h.World.GetComponentRO<CargoRig>(e) : default;
            bool none = d.Kind == DescentKind.None;
            return new(none ? HrotDescentKind.None : (HrotDescentKind)(byte)d.Kind, none ? HrotDescentPhase.Exit : (HrotDescentPhase)(byte)d.Phase, none ? 0.0 : d.PhaseSince.Seconds,
                d.Kind == DescentKind.CargoDrop ? CargoDrop.OpenSeconds : 0f, CargoRig.Holds(h.World, e), rig.FailedCanopies, rig.TouchdownMps > 0f);
        }
    }

    private static float DeRig(Stage h, Entity e) => h.World.HasComponent<CargoRig>(e) ? h.World.GetComponentRO<CargoRig>(e).DeRigged01 : 0f;

    [Fact]
    public void The_look_follows_HROTs_Descent_and_CargoRig_through_random_cargo_drops()
    {
        using var h = new Stage();
        var ids = new[] { 2001, 2002, 2003 };
        var vehicles = ids.ToDictionary(i => i, i => h.Vehicle(i));
        var last = new Dictionary<int, HrotVehicleLook>();
        foreach (var l in h.Gather().Of<HrotVehicleLook>())
        {
            last[l.Id] = l;
        }

        Assert.All(ids, i => Assert.Equal(new Facts(HrotDescentKind.None, HrotDescentPhase.Exit, 0.0, 0f, false, 0, false), Facts.Of(last[i])));
        var rng = new Random(49);
        var phases = new[] { DescentPhase.Exit, DescentPhase.Deploying, DescentPhase.Canopy, DescentPhase.Landed };
        int sends = 0, derigOnly = 0, freed = 0;
        double sim = 5.0;
        for (int step = 0; step < 1500; step++)
        {
            sim += rng.NextDouble();
            int id = ids[rng.Next(ids.Length)];
            var e = vehicles[id];
            var beforeFacts = Facts.Hrot(h, e);
            float beforeDeRig = last[id].CargoDeRig01;
            switch (rng.Next(9))
            {
                case 0:
                    h.Set(e, new Descent { Kind = DescentKind.CargoDrop, Phase = phases[rng.Next(phases.Length)], Canopy = CanopyKind.Round, PhaseSince = new SimInstant(sim) });
                    break;
                case 1:
                    if (h.World.HasComponent<Descent>(e))
                    {
                        h.World.RemoveComponent<Descent>(e);
                    }

                    break;
                case 2:
                    if (rng.Next(8) != 0 && h.World.HasComponent<CargoRig>(e))
                    {
                        break;
                    }

                    h.Set(e, new CargoRig { FailedCanopies = (byte)rng.Next(4) });   // rigged anew (rarely, so a crew gets through now and then)
                    break;
                case 3:
                    if (h.World.HasComponent<CargoRig>(e))
                    {
                        var r = h.World.GetComponentRO<CargoRig>(e);
                        r.TouchdownMps = rng.Next(3) == 0 ? 0f : 5f + (float)rng.NextDouble() * 5f;
                        h.Set(e, r);
                    }

                    break;
                case 4:
                    if (h.World.HasComponent<CargoRig>(e))
                    {
                        var r = h.World.GetComponentRO<CargoRig>(e);
                        r.FailedCanopies = (byte)rng.Next(4);
                        h.Set(e, r);
                    }

                    break;
                case 5:
                    if (h.World.HasComponent<CargoRig>(e))
                    {
                        if (rng.Next(20) == 0)
                        {
                            h.World.RemoveComponent<CargoRig>(e);
                        }
                        else
                        {
                            var r = h.World.GetComponentRO<CargoRig>(e);
                            r.DeRigged01 = MathF.Min(1f, r.DeRigged01 + (rng.Next(4) == 0 ? 0.05f : 0.004f + (float)rng.NextDouble() * 0.02f));
                            h.Set(e, r);
                        }
                    }

                    break;
                default:
                    if (h.World.HasComponent<CargoRig>(e))   // the crew works on: small steps
                    {
                        var r = h.World.GetComponentRO<CargoRig>(e);
                        r.DeRigged01 = MathF.Min(1f, r.DeRigged01 + (rng.Next(2) == 0 ? 0.006f : 0.04f));
                        h.Set(e, r);
                    }

                    break;
            }

            var facts = Facts.Hrot(h, e);
            float deRig = DeRig(h, e);
            bool stepped = MathF.Abs(deRig - beforeDeRig) >= 0.05f - 1e-5f || (deRig >= 1f && beforeDeRig < 1f);
            bool expect = facts != beforeFacts || stepped;
            var looks = h.Gather(sim).Of<HrotVehicleLook>();
            Assert.Equal(expect ? [id] : [], looks.Select(l => l.Id));
            foreach (var l in looks)
            {
                last[l.Id] = l;
                sends++;
                Assert.Equal(DeRig(h, vehicles[l.Id]), l.CargoDeRig01);
                derigOnly += facts == beforeFacts ? 1 : 0;
                freed += l.CargoDeRig01 >= 1f && beforeDeRig < 1f ? 1 : 0;
            }

            foreach (int i in ids)
            {
                Assert.Equal(Facts.Hrot(h, vehicles[i]), Facts.Of(last[i]));
                float hrot = DeRig(h, vehicles[i]);
                Assert.True(MathF.Abs(hrot - last[i].CargoDeRig01) < 0.05f && !(hrot >= 1f && last[i].CargoDeRig01 < 1f), $"de-rig {hrot} sent {last[i].CargoDeRig01}");
            }
        }

        Assert.True(sends > 300 && derigOnly > 20 && freed > 1, $"sends {sends}, de-rig only {derigOnly}, freed {freed}");
    }

    [Fact]
    public void A_creeping_de_rig_is_sent_in_steps_of_5_percent_and_at_free()
    {
        using var h = new Stage();
        var jeep = h.Vehicle(2001);
        h.Set(jeep, new CargoRig { TouchdownMps = 7f });
        var first = Assert.Single(h.Gather().Of<HrotVehicleLook>());
        Assert.Equal((true, true, 0f), (first.CargoRigged, first.CargoTouchedDown, first.CargoDeRig01));
        var sent = new List<HrotVehicleLook>();
        for (int i = 1; i <= 100; i++)
        {
            h.Set(jeep, new CargoRig { TouchdownMps = 7f, DeRigged01 = i >= 100 ? 1f : i * 0.01f });
            sent.AddRange(h.Gather().Of<HrotVehicleLook>());
        }

        Assert.Equal(20, sent.Count);
        Assert.Equal(1f, sent[^1].CargoDeRig01);
        Assert.False(sent[^1].CargoRigged);   // HROT's Holds: freed
        Assert.True(sent.Take(19).All(l => l.CargoRigged));
    }

    /// <summary>The last 2 percent are less than a step: freeing is still sent.</summary>
    [Fact]
    public void Reaching_1_is_sent_even_within_a_step()
    {
        using var h = new Stage();
        var jeep = h.Vehicle(2001);
        h.Set(jeep, new CargoRig { TouchdownMps = 7f, DeRigged01 = 0.98f });
        Assert.Equal(0.98f, Assert.Single(h.Gather().Of<HrotVehicleLook>()).CargoDeRig01);
        h.Set(jeep, new CargoRig { TouchdownMps = 7f, DeRigged01 = 1f });
        var free = Assert.Single(h.Gather().Of<HrotVehicleLook>());
        Assert.Equal((false, 1f), (free.CargoRigged, free.CargoDeRig01));
    }

    [Fact]
    public void A_steady_cargo_look_allocates_0_B()
    {
        using var h = new Stage();
        var jeep = h.Vehicle(2001);
        h.Set(jeep, new Descent { Kind = DescentKind.CargoDrop, Phase = DescentPhase.Canopy, Canopy = CanopyKind.Round, PhaseSince = new SimInstant(1.0) });
        h.Set(jeep, new CargoRig { FailedCanopies = 1, DeRigged01 = 0.2f, TouchdownMps = 6f });
        h.Gather();
        var looks = new VehicleLookGather();
        for (int i = 0; i < 60; i++)
        {
            looks.TryGather(h.World, h.TestTkb, jeep, 2001, 10.0 + i, out _);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++)
        {
            looks.TryGather(h.World, h.TestTkb, jeep, 2001, 100.0 + i, out _);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady cargo look allocated {allocated} B in 300 frames");
    }
}

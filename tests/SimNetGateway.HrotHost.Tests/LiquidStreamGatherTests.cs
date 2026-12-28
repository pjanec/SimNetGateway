using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Spatial.Eqs;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-050 (T-116): the liquid streams over HROT's REAL component, stream law and building keys - every field copied when HROT's <c>SameAs</c> says it changed (<c>Active</c> 0 included), removed once with the thrower or the component,
/// <c>Building</c> as <c>BuildingDamages.KeyOf</c>, the arc of HROT's own trace ending at <c>Landing</c>, and 0 B steady.
/// </summary>
public class LiquidStreamGatherTests
{
    private const string Houses = """
        { "type": "FeatureCollection", "features": [
          { "type": "Feature", "properties": { "kind": "building", "label": "W1",
              "building": { "footprint": [[0,0],[10,0],[10,8],[0,8]],
                "storeys": [ { "height": 3, "walls": [
                  { "from": [0,0], "to": [10,0], "thickness": 0.3, "material": "brick", "openings": [ { "kind": "window", "at": 3, "width": 3 } ] },
                  { "from": [10,0], "to": [10,8], "thickness": 0.3, "material": "brick" },
                  { "from": [10,8], "to": [0,8], "thickness": 0.3, "material": "brick" }, { "from": [0,8], "to": [0,0], "thickness": 0.3, "material": "brick" } ] } ] } },
              "geometry": { "type": "Point", "coordinates": [0,0] } },
          { "type": "Feature", "properties": { "kind": "building", "label": "W2",
              "building": { "footprint": [[30,0],[36,0],[36,6],[30,6]],
                "storeys": [ { "height": 3, "walls": [
                  { "from": [30,0], "to": [36,0], "thickness": 0.3, "material": "brick" }, { "from": [36,0], "to": [36,6], "thickness": 0.3, "material": "brick" },
                  { "from": [36,6], "to": [30,6], "thickness": 0.3, "material": "brick" }, { "from": [30,6], "to": [30,0], "thickness": 0.3, "material": "brick" } ] } ] } },
              "geometry": { "type": "Point", "coordinates": [30,0] } } ] }
        """;

    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);
    }

    private sealed class Stage : PackHarness
    {
        private readonly InMemoryInbound _inbound = new(new SourceId(99), "test");

        public Stage()
            : base(dis: true)
        {
            World.RegisterComponent<LiquidStream>();
            Terrain = Load("range");
            World.SetSingletonManaged(Terrain);
            Steps(3);
        }

        public TerrainWorld Terrain { get; private set; }

        public LiquidStreamGather Gatherer { get; } = new();

        public static TerrainWorld Load(string name)
        {
            var t = TerrainWorldParser.Parse(Houses, name);
            return new TerrainWorld
            {
                Name = name, BoundsMin = new Vector2(-100f), BoundsMax = new Vector2(100f), Panels = t.Panels, Buildings = t.Buildings, Prisms = t.Prisms, Walkables = t.Walkables, Doors = t.Doors,
                Height = new TerrainHeightGrid(new Vector2(-100f, -100f), 4f, 60, 60, new float[60 * 60]),
            };
        }

        public void NewTerrain(TerrainWorld t)
        {
            Terrain = t;
            World.SetSingletonManaged(t);
        }

        public Entity Thrower(int id, Vector3 at = default) => AddHrotEntity(id, at, tkb: 100);

        public void Set(Entity e, LiquidStream s)
        {
            if (World.HasComponent<LiquidStream>(e))
            {
                World.SetComponent(e, s);
            }
            else
            {
                World.AddComponent(e, s);
            }
        }

        public List<object> Gather()
        {
            Gatherer.Gather(World, _inbound);
            var sink = new Capture();
            _inbound.Drain(sink, int.MaxValue);
            return sink.All;
        }
    }

    private static string KeyOf(Stage h, int building) => (uint)building < (uint)WallGroups.Count(h.Terrain) ? BuildingDamages.KeyOf(h.Terrain, building) : string.Empty;

    /// <summary>The message against the component, field by field (compared here by hand, not through the gateway's mapper).</summary>
    private static void AssertSame(Stage h, Entity e, HrotLiquidStream m)
    {
        var s = h.World.GetComponentRO<LiquidStream>(e);
        var o = s.Origin.AsVector3;
        var l = s.Landing.AsVector3;
        Assert.Equal((s.Active != 0, (int)s.Kind, s.Mount, (int)s.LandedOn), (m.Active, (int)m.Kind, m.Mount, (int)m.LandedOn));
        Assert.Equal((new HrotVec3(o.X, o.Y, o.Z), new HrotVec3(s.Velocity.X, s.Velocity.Y, s.Velocity.Z), s.FlightSeconds, new HrotVec3(l.X, l.Y, l.Z)), (m.Origin, m.Velocity, m.FlightSeconds, m.Landing));
        Assert.Equal((KeyOf(h, s.Building), s.Room, s.FlowLps, s.SplashRadiusM, s.Intensity, s.BurnSeconds, s.HalfAngleRad),
            (m.Building, m.Room, m.FlowLps, m.SplashRadiusM, m.Intensity, m.BurnSeconds, m.HalfAngleRad));
    }

    private static LiquidStream Random(Random rng) => new()
    {
        Active = (byte)rng.Next(2), Kind = (byte)rng.Next(2), Mount = (byte)rng.Next(3), LandedOn = (byte)rng.Next(6),
        Origin = new WorldPoint(rng.Next(50), rng.Next(50), 1.5f), Velocity = new Vector3(rng.Next(-20, 20), rng.Next(-20, 20), rng.Next(10)),
        FlightSeconds = (float)rng.NextDouble() * 3f, Landing = new WorldPoint(rng.Next(50), rng.Next(50), rng.Next(4)),
        Building = rng.Next(4) - 1, Room = rng.Next(3) - 1, FlowLps = rng.Next(20), SplashRadiusM = rng.Next(1, 3), Intensity = (float)rng.NextDouble(), BurnSeconds = rng.Next(10), HalfAngleRad = 0.05f * rng.Next(1, 4),
    };

    [Fact]
    public void Every_field_follows_HROTs_component_through_random_streams_and_is_sent_only_on_a_change()
    {
        using var h = new Stage();
        var ids = new[] { 2001, 2002, 2003 };
        var throwers = ids.ToDictionary(i => i, i => h.Thrower(i));
        var model = new Dictionary<int, LiquidStream>();
        var last = new Dictionary<int, HrotLiquidStream>();
        var rng = new Random(50);
        int sends = 0, offs = 0, removals = 0, inside = 0;
        for (int step = 0; step < 1500; step++)
        {
            int id = ids[rng.Next(ids.Length)];
            var e = throwers[id];
            bool expectSend = false, expectRemove = false;
            switch (rng.Next(10))
            {
                case 0:
                    if (model.Remove(id))
                    {
                        h.World.RemoveComponent<LiquidStream>(e);
                        expectRemove = true;
                    }

                    break;
                case 1:
                    if (rng.Next(3) == 0)
                    {
                        expectRemove = model.Remove(id);
                        h.RemoveHrotEntity(e);
                        throwers[id] = h.Thrower(id);
                    }

                    break;
                case 2:
                    if (model.TryGetValue(id, out var same))
                    {
                        h.Set(e, same);   // written again, nothing changed
                    }

                    break;
                case 3:
                    if (model.TryGetValue(id, out var toggle))
                    {
                        toggle.Active ^= 1;
                        h.Set(e, toggle);
                        model[id] = toggle;
                        expectSend = true;
                    }

                    break;
                default:
                    var next = Random(rng);
                    expectSend = !model.TryGetValue(id, out var was) || !was.SameAs(in next);
                    h.Set(e, next);
                    model[id] = next;
                    break;
            }

            var sent = h.Gather();
            var streams = sent.OfType<HrotLiquidStream>().ToList();
            var gone = sent.OfType<HrotLiquidStreamRemoved>().ToList();
            Assert.Equal(expectSend ? [id] : [], streams.Select(m => m.Id));
            Assert.Equal(expectRemove ? [id] : [], gone.Select(m => m.Id));
            foreach (var m in streams)
            {
                last[m.Id] = m;
                sends++;
                offs += m.Active ? 0 : 1;
                inside += m.Building.Length > 0 ? 1 : 0;
                AssertSame(h, throwers[m.Id], m);
            }

            foreach (var m in gone)
            {
                last.Remove(m.Id);
                removals++;
            }

            Assert.Equal(model.Keys.Order(), last.Keys.Order());
            foreach (var key in model.Keys)
            {
                AssertSame(h, throwers[key], last[key]);
            }
        }

        Assert.True(sends > 500 && offs > 100 && removals > 100 && inside > 100, $"sends {sends}, off {offs}, removals {removals}, in a building {inside}");
    }

    [Fact]
    public void The_building_key_is_the_buildings_of_the_current_terrain_and_changes_with_it()
    {
        using var h = new Stage();
        var e = h.Thrower(2001);
        h.Set(e, new LiquidStream { Active = 1, LandedOn = (byte)StreamLanding.Inside, Building = 1, Room = 0 });
        Assert.Equal("range/W2", Assert.Single(h.Gather().OfType<HrotLiquidStream>()).Building);
        Assert.Empty(h.Gather());
        h.NewTerrain(Stage.Load("range"));
        Assert.Empty(h.Gather());   // the same keys in the new instance
        h.NewTerrain(Stage.Load("harbour"));
        Assert.Equal("harbour/W2", Assert.Single(h.Gather().OfType<HrotLiquidStream>()).Building);
        h.Set(e, new LiquidStream { Active = 1, Building = 7 });
        Assert.Equal("", Assert.Single(h.Gather().OfType<HrotLiquidStream>()).Building);   // no such group
        h.Set(e, new LiquidStream { Active = 1, Building = -1 });
        Assert.Equal("", Assert.Single(h.Gather().OfType<HrotLiquidStream>()).Building);
    }

    [Fact]
    public void Streams_HROTs_own_law_traces_arrive_with_an_arc_that_ends_at_the_landing()
    {
        using var h = new Stage();
        var thrower = h.Thrower(2001, new Vector3(5, -12, 0));
        var sight = new TerrainLosService(h.Terrain);
        var seen = new HashSet<HrotStreamLanding>();
        var rng = new Random(3);
        for (int i = 0; i < 300; i++)
        {
            h.World.SetComponent(thrower, new SimTransform { Position = new Vector3(5 + rng.Next(-8, 8), -rng.Next(4, 20), 0), Rotation = Quaternion.Identity });
            var aim = new Vector3(rng.Next(-5, 40), rng.Next(-20, 10), (float)rng.NextDouble() * 2.5f);
            bool water = rng.Next(2) == 0;
            var jet = new FlameJets.Jet(0, Entity.Null, (WorldPoint)aim, 40f, 0.06f, 0.8f, 1.0, 10f, water ? FlameJets.StreamKind.Water : FlameJets.StreamKind.Flame, 18f + rng.Next(8), 8f, 1.5f);
            var stream = LiquidStreams.Of(h.World, thrower, in jet, sight, h.Terrain);
            h.Set(thrower, stream);
            var m = h.Gather().OfType<HrotLiquidStream>().SingleOrDefault();
            if (m.Id == 0)
            {
                continue;   // the same stream as the last one
            }

            seen.Add(m.LandedOn);
            AssertSame(h, thrower, m);
            double t = m.FlightSeconds;
            var end = new Vector3((float)(m.Origin.X + m.Velocity.X * t), (float)(m.Origin.Y + m.Velocity.Y * t), (float)(m.Origin.Z + m.Velocity.Z * t - 0.5 * 9.81 * t * t));
            Assert.True(Vector3.Distance(end, new Vector3((float)m.Landing.X, (float)m.Landing.Y, (float)m.Landing.Z)) <= 0.01f, $"{m.LandedOn}: arc ends at {end}, landing {m.Landing}");
            if (m.LandedOn is HrotStreamLanding.Inside or HrotStreamLanding.Wall)
            {
                Assert.StartsWith("range/W", m.Building);
            }
        }

        Assert.Superset(new HashSet<HrotStreamLanding> { HrotStreamLanding.Inside, HrotStreamLanding.Wall, HrotStreamLanding.Aim }, seen);
    }

    [Fact]
    public void A_steady_gather_allocates_0_B()
    {
        using var h = new Stage();
        var a = h.Thrower(2001);
        var b = h.Thrower(2002);
        h.Set(a, new LiquidStream { Active = 1, Building = 0, Room = 0, Kind = 1 });
        h.Set(b, new LiquidStream { Active = 0, Building = -1 });
        Assert.Equal(2, h.Gather().Count);
        var inbound = new InMemoryInbound(new SourceId(98), "steady");
        for (int i = 0; i < 50; i++)
        {
            h.Gatherer.Gather(h.World, inbound);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++)
        {
            h.Gatherer.Gather(h.World, inbound);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(0, inbound.Drain(new Capture(), int.MaxValue));
    }
}

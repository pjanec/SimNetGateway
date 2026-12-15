using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-043 (T-101, R-173): the solid buildings HROT collapsed, as state keyed like a house, over HROT's REAL rules - the real <c>SolidDamage</c> record and <c>CollapsedSolids</c> view, <c>SolidBuildings.LabelKeyOf</c> / <c>RubbleOf</c> on the
/// solid-yard terrain's own garage, roof cap and sheds (the geometry and labels of HROT's <c>assets/terrain/solid-yard</c>). Properties: a collapse arrives keyed <c>solid-yard/&lt;body label&gt;</c> (the roof cap never names it) with the record's time,
/// cause and blast and HROT's heap height; a steady gather sends nothing and allocates 0 B; a collapse that leaves the set (a seek back) is ended once; a new world sends the set again; a stale key naming no solid is skipped; the adapter's own gather carries it.
/// 🔴 Mutations: the cap's label sent; the end dropped; the heap height computed here; the hash gate dropped (the 0 B rail).
/// </summary>
public class SolidCollapseGatherTests
{
    // HROT assets/terrain/solid-yard (CE-11116): Garage 1 + its roof cap, Shed 1, Solid House 1 (same labels and geometry)
    private const string Yard = """
        {"type":"FeatureCollection","hrot":{"schemaVersion":1,"bounds":[0,0,400,200],"groundZ":0},"features":[
         {"type":"Feature","properties":{"kind":"building","label":"Garage 1","height":2.6,"material":"brick"},"geometry":{"type":"Polygon","coordinates":[[[100,38],[106,38],[106,41.5],[100,41.5],[100,38]]]}},
         {"type":"Feature","properties":{"kind":"building","label":"Garage 1-roof","height":0.9,"baseZ":2.6,"floors":0,"material":"brick"},"geometry":{"type":"Polygon","coordinates":[[[100,38],[106,38],[106,41.5],[100,41.5],[100,38]]]}},
         {"type":"Feature","properties":{"kind":"building","label":"Shed 1","height":2.3,"material":"brick"},"geometry":{"type":"Polygon","coordinates":[[[100,68],[104,68],[104,71],[100,71],[100,68]]]}},
         {"type":"Feature","properties":{"kind":"building","label":"Solid House 1","height":3.0,"material":"brick"},"geometry":{"type":"Polygon","coordinates":[[[100,90],[110,90],[110,100],[100,100],[100,90]]]}}]}
        """;

    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

        public List<HrotSolidCollapse> Collapses() => All.OfType<HrotSolidCollapse>().ToList();

        public List<HrotSolidCollapseEnded> Ends() => All.OfType<HrotSolidCollapseEnded>().ToList();
    }

    private sealed class Stage : PackHarness
    {
        private readonly InMemoryInbound _inbound = new(new SourceId(99), "test");
        private double _now = 1000;

        public Stage()
            : base(dis: true)
        {
            Terrain = TerrainWorldParser.Parse(Yard, "solid-yard");
            World.SetSingletonManaged(Terrain);
            Steps(3);
        }

        public TerrainWorld Terrain { get; }

        public SolidCollapseGather Gatherer { get; } = new();

        public TerrainPrism Solid(string label) => Terrain.Prisms.First(p => p.Label == label);

        /// <summary>HROT's record of one collapsed solid: its own entity with a <c>SolidDamage</c> of the prism's cell.</summary>
        public Entity Collapse(TerrainPrism prism, float at, BreachCause cause, float bx, float by, float bz)
        {
            var key = SolidBuildings.KeyOf(prism);
            return Collapse(key, at, cause, bx, by, bz);
        }

        public Entity Collapse((int X, int Y) key, float at, BreachCause cause, float bx, float by, float bz)
        {
            var cell = SolidBuildings.CellOf(key);
            var d = new SolidDamage { CellX = cell.X, CellY = cell.Y };
            Assert.True(SolidDamages.Add(ref d, new Fdp.Toolkit.Terrain.SolidCollapse { X = key.X, Y = key.Y, At = at, Cause = (byte)cause, BlastX = bx, BlastY = by, BlastZ = bz }, out _));
            var e = World.CreateEntity();
            World.AddComponent(e, d);
            return e;
        }

        public Capture Gather()
        {
            Gatherer.Gather(World, _inbound);
            var sink = new Capture();
            _inbound.Drain(sink, int.MaxValue);
            return sink;
        }

        public Capture GatherAdapter()
        {
            _now += 0.1;
            Adapter.GatherEntities(World, _inbound, _now, 1.0);
            var sink = new Capture();
            _inbound.Drain(sink, int.MaxValue);
            return sink;
        }
    }

    [Fact]
    public void A_collapsed_garage_arrives_keyed_by_the_terrain_and_BODY_label_with_the_records_time_cause_blast_and_HROTs_heap_height()
    {
        using var h = new Stage();
        var garage = h.Solid("Garage 1");
        h.Collapse(garage, 12.5f, BreachCause.Detonation, 103f, 39.75f, 1.5f);
        var got = Assert.Single(h.Gather().Collapses());
        Assert.Equal("solid-yard/Garage 1", got.Key);   // the BODY's label, never "Garage 1-roof"
        Assert.Equal((12.5, HrotBreachCause.Detonation, new HrotVec3(103, 39.75, 1.5)), (got.CollapsedAt, got.Cause, got.Blast));
        var mound = SolidBuildings.RubbleOf(h.Terrain, garage)!;
        Assert.Equal(mound.TopZ - mound.BaseZ, got.RubbleHeight, 4);   // HROT's rule for that prism ...
        Assert.Equal(2.6f * SolidCollapseTable.Of(h.Terrain).RubbleFraction, got.RubbleHeight, 3);   // ... its fraction of the garage's height
    }

    [Fact]
    public void The_roof_cap_never_names_a_key_and_a_stale_key_that_names_no_solid_is_skipped()
    {
        using var h = new Stage();
        h.Collapse(h.Solid("Garage 1-roof"), 3f, BreachCause.Ram, 0, 0, 0);   // the cap shares the body's key
        h.Collapse((1234, 5678), 4f, BreachCause.Detonation, 0, 0, 0);          // a record of another terrain
        var sent = h.Gather().Collapses();
        Assert.Equal(["solid-yard/Garage 1"], sent.Select(c => c.Key).ToArray());
        Assert.Equal(HrotBreachCause.Ram, sent[0].Cause);
    }

    [Fact]
    public void A_steady_gather_sends_nothing_allocates_nothing_and_a_change_is_sent_once()
    {
        using var h = new Stage();
        h.Collapse(h.Solid("Shed 1"), 5f, BreachCause.Detonation, 102f, 69.5f, 1f);
        Assert.Single(h.Gather().Collapses());
        for (int i = 0; i < 5; i++) Assert.Empty(h.Gather().All);   // steady: nothing sent
        var inbound = new InMemoryInbound(new SourceId(97), "steady");
        for (int i = 0; i < 5; i++) h.Gatherer.Gather(h.World, inbound);   // warm
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) h.Gatherer.Gather(h.World, inbound);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - start);   // the hash gate: one compare per frame
        h.Collapse(h.Solid("Garage 1"), 9f, BreachCause.Ram, 0, 0, 0);       // a second collapse: only it is sent
        Assert.Equal(["solid-yard/Garage 1"], h.Gather().Collapses().Select(c => c.Key).ToArray());
    }

    [Fact]
    public void A_collapse_that_leaves_the_set_is_ended_once_and_a_new_world_sends_the_set_again()
    {
        using var h = new Stage();
        var a = h.Collapse(h.Solid("Garage 1"), 2f, BreachCause.Detonation, 1, 2, 3);
        h.Collapse(h.Solid("Shed 1"), 3f, BreachCause.Ram, 0, 0, 0);
        Assert.Equal(2, h.Gather().Collapses().Count);
        h.World.DestroyEntity(a);   // a seek back before the garage fell: its record is gone
        var after = h.Gather();
        Assert.Equal(["solid-yard/Garage 1"], after.Ends().Select(e => e.Key).ToArray());
        Assert.Empty(after.Collapses());
        Assert.Empty(h.Gather().All);   // ended once
        h.Gatherer.Clear();   // a world boundary
        Assert.Equal(["solid-yard/Shed 1"], h.Gather().Collapses().Select(c => c.Key).ToArray());
    }

    [Fact]
    public void The_adapters_own_gather_carries_the_collapse_and_its_record_entity_is_no_unit_row()
    {
        using var h = new Stage();
        h.Collapse(h.Solid("Garage 1"), 2f, BreachCause.Detonation, 1, 2, 3);
        var sink = h.GatherAdapter();
        Assert.Equal(["solid-yard/Garage 1"], sink.Collapses().Select(c => c.Key).ToArray());
    }
}

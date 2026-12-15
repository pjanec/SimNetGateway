using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-042 (T-098, R-174): the trees HROT felled, per 64 m cell, with their fall - over HROT's REAL record (<c>TreeDamage</c>, <c>TreeDamages.Add</c>/<c>CellOf</c>, <c>CE-11110</c>'s per-trunk <c>FelledAt</c>/<c>FallYaw</c>). Properties: a cell
/// arrives keyed "&lt;cellX&gt;,&lt;cellY&gt;" with every trunk's key, time and yaw, a trunk of a loaded save (<c>FelledAt</c> 0) has <c>HasFall</c> false; a second trunk resends the cell, an untouched cell is never sent; a steady gather sends nothing
/// and allocates 0 B; a cell whose record goes is ended once; a new world sends again; a cell that overflowed into two records is united with nothing lost and a trunk both hold is sent once with its earliest known fall.
/// 🔴 Mutations: the fall not copied; HasFall wrong for At 0; the end dropped; the change gate dropped.
/// </summary>
public class FelledTreesGatherTests
{
    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

        public List<HrotFelledTrees> Cells() => All.OfType<HrotFelledTrees>().ToList();

        public List<HrotFelledTreesEnded> Ends() => All.OfType<HrotFelledTreesEnded>().ToList();
    }

    private sealed class Stage : PackHarness
    {
        private readonly InMemoryInbound _inbound = new(new SourceId(99), "test");
        private double _now = 1000;

        public Stage()
            : base(dis: true) => Steps(3);

        public FelledTreesGather Gatherer { get; } = new();

        /// <summary>HROT's record of one cell: its own entity with a <c>TreeDamage</c> of the trunks' cell, added by HROT's <c>TreeDamages.Add</c> rule.</summary>
        public Entity Record(params FelledTrunk[] trunks)
        {
            var cell = TreeDamages.CellOf(trunks[0].Key);
            var d = new TreeDamage { CellX = cell.X, CellY = cell.Y };
            foreach (var t in trunks) Assert.True(TreeDamages.Add(ref d, in t, out _));
            var e = World.CreateEntity();
            World.AddComponent(e, d);
            return e;
        }

        public void Add(Entity record, FelledTrunk t)
        {
            ref var d = ref World.GetComponentRW<TreeDamage>(record);
            Assert.True(TreeDamages.Add(ref d, in t, out _));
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

    // cell (1,0): x 64..128 m = 6400..12800 cm
    private static FelledTrunk T(int x, int y, float yaw, double at) => new(x, y, yaw, at);

    [Fact]
    public void A_cell_arrives_with_every_trunks_key_time_and_yaw_and_a_loaded_saves_trunk_has_no_fall()
    {
        using var h = new Stage();
        h.Record(T(7000, 500, 1.25f, 12.5), T(7300, 600, -2.5f, 13.0), T(7500, 700, 0f, 0.0));
        var cell = Assert.Single(h.Gather().Cells());
        Assert.Equal("1,0", cell.Cell);
        Assert.Equal(
            [new HrotFelledTree(7000, 500, 12.5, 1.25f, true), new HrotFelledTree(7300, 600, 13.0, -2.5f, true), new HrotFelledTree(7500, 700, 0.0, 0f, false)],
            cell.Trees.ToArray());
    }

    [Fact]
    public void A_second_trunk_resends_the_cell_an_untouched_cell_is_never_sent_and_a_steady_gather_sends_nothing_and_allocates_nothing()
    {
        using var h = new Stage();
        var rec = h.Record(T(7000, 500, 1f, 5.0));
        h.Record(T(-3000, -400, 0.5f, 6.0));   // another cell, never touched again
        Assert.Equal(2, h.Gather().Cells().Count);
        for (int i = 0; i < 5; i++) Assert.Empty(h.Gather().All);
        var inbound = new InMemoryInbound(new SourceId(97), "steady");
        for (int i = 0; i < 5; i++) h.Gatherer.Gather(h.World, inbound);
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) h.Gatherer.Gather(h.World, inbound);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - start);   // 0 B steady

        h.Add(rec, T(7200, 800, 2f, 9.0));
        var after = h.Gather().Cells();
        Assert.Equal(["1,0"], after.Select(c => c.Cell).ToArray());   // only the changed cell
        Assert.Equal(2, after[0].Trees.Count);
    }

    [Fact]
    public void A_cell_whose_record_goes_is_ended_once_and_a_new_world_sends_the_set_again()
    {
        using var h = new Stage();
        var a = h.Record(T(7000, 500, 1f, 5.0));
        h.Record(T(-3000, -400, 0.5f, 6.0));
        Assert.Equal(2, h.Gather().Cells().Count);
        h.World.DestroyEntity(a);   // a seek back before the first felling
        var after = h.Gather();
        Assert.Equal(["1,0"], after.Ends().Select(e => e.Cell).ToArray());
        Assert.Empty(after.Cells());
        Assert.Empty(h.Gather().All);
        h.Gatherer.Clear();   // a world boundary
        Assert.Equal(["-1,-1"], h.Gather().Cells().Select(c => c.Cell).ToArray());
    }

    [Fact]
    public void A_cell_that_overflowed_into_two_records_is_united_with_nothing_lost_and_a_trunk_both_hold_is_sent_once_with_its_earliest_known_fall()
    {
        using var h = new Stage();
        var first = Enumerable.Range(0, 16).Select(i => T(6500 + i * 100, 100, 0.1f * i, 10.0 + i)).ToArray();
        h.Record(first);                                                         // a full record
        h.Record(T(8200, 100, 1f, 30.0), T(6500, 100, 9f, 99.0), T(6600, 100, 9f, 0.0));   // the overflow: 1 new + two trunks the first holds (a later fall; an unknown fall)
        var cell = Assert.Single(h.Gather().Cells());
        Assert.Equal(17, cell.Trees.Count);
        Assert.Equal(first.Select(t => (t.X, t.Y)).Append((8200, 100)).OrderBy(k => k.Item1).ToArray(), cell.Trees.Select(t => (t.X, t.Y)).ToArray());
        var dup = cell.Trees.Single(t => t.X == 6500);
        Assert.Equal((10.0, 0f, true), (dup.FelledAt, dup.FallYaw, dup.HasFall));   // the earlier fall stays
        Assert.Equal(11.0, cell.Trees.Single(t => t.X == 6600).FelledAt);
    }

    [Fact]
    public void The_adapters_own_gather_carries_the_cell_and_its_record_entity_is_no_unit_row()
    {
        using var h = new Stage();
        h.Record(T(7000, 500, 1f, 5.0));
        Assert.Equal(["1,0"], h.GatherAdapter().Cells().Select(c => c.Cell).ToArray());
    }
}

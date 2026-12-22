using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;
using HrotDoor = Fdp.Toolkit.Terrain.DoorState;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-041 (T-096): the doors of the terrain as state, sent on change, over HROT's real model (an entity per door with <c>DoorState</c> + <c>TerrainObjectKey</c>, the terrain's <c>TerrainWorld.Doors</c>). Properties: an opened, a locked and a destroyed
/// door are each written once with the terrain's key and state; a door still in its initial state is never written; a door that returns to its initial state is written once; a steady gather writes nothing and allocates 0 B; a new world starts again
/// from the terrain; over seeded random sequences what was written, replayed over the terrain's initial states, equals the live state after EVERY step and no door is written twice for one state.
/// </summary>
public class DoorGatherTests
{
    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

        public List<HrotDoorState> Doors() => All.OfType<HrotDoorState>().ToList();
    }

    private sealed class Stage : PackHarness
    {
        private readonly InMemoryInbound _inbound = new(new SourceId(99), "test");
        private double _now = 1000;

        /// <summary>The doors of the terrain; a door whose key is in <paramref name="noEntity"/> has no entity yet.</summary>
        public Stage(IReadOnlySet<string>? noEntity = null, params (string Key, TerrainDoorState Initial)[] doors)
            : base(dis: true)
        {
            if (!World.IsComponentTypeRegistered<HrotDoor>())
            {
                World.RegisterComponent<HrotDoor>();
            }

            World.RegisterManagedComponent<TerrainObjectKey>();
            Doors = new TerrainWorld { Name = "range", Doors = doors.Select(d => new TerrainDoorDef { Key = d.Key, Initial = d.Initial }).ToArray() };
            World.SetSingletonManaged(Doors);
            foreach (var (key, initial) in doors)
            {
                if (noEntity?.Contains(key) == true)
                {
                    continue;
                }

                Entities[key] = Door(key, initial);
            }

            Steps(3);
        }

        public TerrainWorld Doors { get; private set; }

        public Dictionary<string, Entity> Entities { get; } = new();

        public DoorGather Gatherer { get; } = new();

        public Entity Door(string key, TerrainDoorState state)
        {
            var e = World.CreateEntity();
            World.AddComponent(e, new HrotDoor { State = state });
            World.AddComponent(e, new TerrainObjectKey { Key = key });
            return e;
        }

        public void Set(string key, TerrainDoorState state) => World.GetComponentRW<HrotDoor>(Entities[key]).State = state;

        /// <summary>One gather of the DoorGather alone.</summary>
        public List<HrotDoorState> Gather(double simTime = 1.0)
        {
            Gatherer.Gather(World, _inbound, simTime);
            var sink = new Capture();
            _inbound.Drain(sink, int.MaxValue);
            return sink.Doors();
        }

        /// <summary>One gather of the whole adapter (the wiring).</summary>
        public List<HrotDoorState> GatherAdapter(double simTime = 1.0)
        {
            _now += 0.1;
            Adapter.GatherEntities(World, _inbound, _now, simTime);
            var sink = new Capture();
            _inbound.Drain(sink, int.MaxValue);
            return sink.Doors();
        }
    }

    private static Stage Range() => new(null, ("range/H1/d1", TerrainDoorState.Closed), ("range/H1/d2", TerrainDoorState.Closed), ("range/H2/d1", TerrainDoorState.Closed), ("range/H2/d2", TerrainDoorState.Open));

    [Fact]
    public void An_opened_a_locked_and_a_destroyed_door_are_each_written_once_with_the_terrains_key_and_state_and_an_untouched_door_never()
    {
        using var h = Range();
        Assert.Empty(h.Gather());   // all in their initial states: nothing, ever, from the terrain's own doors

        h.Set("range/H1/d1", TerrainDoorState.Open);
        h.Set("range/H1/d2", TerrainDoorState.Locked);
        h.Set("range/H2/d1", TerrainDoorState.Destroyed);
        var sent = h.Gather(12.5);

        Assert.Equal(
            [("range/H1/d1", HrotDoorStateKind.Open), ("range/H1/d2", HrotDoorStateKind.Locked), ("range/H2/d1", HrotDoorStateKind.Destroyed)],
            sent.Select(d => (d.Key, d.State)).OrderBy(d => d.Key, StringComparer.Ordinal));
        Assert.All(sent, d => Assert.Equal(12.5, d.SimTime));
        Assert.DoesNotContain(sent, d => d.Key == "range/H2/d2");   // the untouched one (Initial Open) is not sent
        Assert.Empty(h.Gather());   // and once only
    }

    [Fact]
    public void A_door_that_returns_to_its_initial_state_is_written_once_with_that_state()
    {
        using var h = Range();
        h.Set("range/H1/d1", TerrainDoorState.Open);
        Assert.Single(h.Gather());
        h.Set("range/H1/d1", TerrainDoorState.Closed);
        var back = Assert.Single(h.Gather(3.0));
        Assert.Equal(("range/H1/d1", HrotDoorStateKind.Closed, 3.0), (back.Key, back.State, back.SimTime));
        Assert.Empty(h.Gather());

        // a door whose terrain state is Open: closing it is the change, opening it again returns it
        h.Set("range/H2/d2", TerrainDoorState.Closed);
        Assert.Equal(HrotDoorStateKind.Closed, Assert.Single(h.Gather()).State);
        h.Set("range/H2/d2", TerrainDoorState.Open);
        Assert.Equal(HrotDoorStateKind.Open, Assert.Single(h.Gather()).State);
    }

    [Fact]
    public void A_steady_gather_writes_nothing_and_allocates_nothing()
    {
        using var h = Range();
        h.Set("range/H1/d1", TerrainDoorState.Open);
        h.Set("range/H2/d1", TerrainDoorState.Destroyed);
        Assert.Equal(2, h.Gather().Count);
        for (int i = 0; i < 50; i++)
        {
            Assert.Empty(h.Gather());
        }

        var inbound = new InMemoryInbound(new SourceId(98), "alloc");
        var gather = h.Gatherer;
        for (int i = 0; i < 50; i++)
        {
            gather.Gather(h.World, inbound, 1.0);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++)
        {
            gather.Gather(h.World, inbound, 1.0);
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(0, inbound.Drain(new Capture(), int.MaxValue));
    }

    [Fact]
    public void A_new_world_starts_again_from_the_terrain()
    {
        using var h = Range();
        h.Set("range/H1/d1", TerrainDoorState.Open);
        h.Set("range/H2/d2", TerrainDoorState.Closed);
        Assert.Equal(2, h.Gather().Count);
        Assert.Empty(h.Gather());

        h.Gatherer.Clear();   // a world boundary: the gateway is new, so the doors that differ from the terrain are stated again, the others still not
        Assert.Equal(["range/H1/d1", "range/H2/d2"], h.Gather().Select(d => d.Key).Order(StringComparer.Ordinal));
        Assert.Empty(h.Gather());

        // another terrain object (a reload) re-baselines too: d1 is Open now, the new terrain starts it Closed, so it is stated; d2 is Closed, the new terrain starts it Closed, so it is not
        var next = new TerrainWorld { Name = "range2", Doors = [new TerrainDoorDef { Key = "range/H1/d1", Initial = TerrainDoorState.Closed }, new TerrainDoorDef { Key = "range/H1/d2", Initial = TerrainDoorState.Closed }] };
        h.World.SetSingletonManaged(next);
        var restated = Assert.Single(h.Gather());
        Assert.Equal(("range/H1/d1", HrotDoorStateKind.Open), (restated.Key, restated.State));
        Assert.Empty(h.Gather());
    }

    [Fact]
    public void The_adapter_gathers_the_doors_and_its_reset_starts_again_from_the_terrain()
    {
        using var h = Range();
        Assert.Empty(h.GatherAdapter());
        h.Set("range/H1/d2", TerrainDoorState.Destroyed);
        var sent = Assert.Single(h.GatherAdapter(7.0));
        Assert.Equal(("range/H1/d2", HrotDoorStateKind.Destroyed, 7.0), (sent.Key, sent.State, sent.SimTime));
        Assert.Empty(h.GatherAdapter());
        h.Adapter.Reset(h.World);
        Assert.Equal("range/H1/d2", Assert.Single(h.GatherAdapter()).Key);
    }

    [Fact]
    public void A_key_the_terrain_does_not_list_a_world_without_terrain_and_a_terrain_without_doors_send_nothing()
    {
        using var h = Range();
        h.Door("range/other/d9", TerrainDoorState.Destroyed);
        Assert.Empty(h.Gather());

        using var none = new Stage(null);   // a terrain with no doors
        none.Door("range/H1/d1", TerrainDoorState.Destroyed);
        Assert.Empty(none.Gather());

        using var bare = new PackHarness(dis: true);
        var gather = new DoorGather();
        var inbound = new InMemoryInbound(new SourceId(97), "bare");
        gather.Gather(bare.World, inbound, 1.0);
        Assert.Equal(0, inbound.Drain(new Capture(), int.MaxValue));
    }

    /// <summary>DD-046: a vehicle's doors beside the terrain's: each under its own key, stated when first seen, restated for a new terrain object; a re-created door entity of the same key keeps its remembered state.</summary>
    [Fact]
    public void A_vehicles_doors_beside_the_terrains_keep_their_own_keys_and_states()
    {
        using var h = Range();
        var a = h.Door("frame/2001/0", TerrainDoorState.Closed);
        h.Door("frame/2002/1", TerrainDoorState.Open);
        h.Door("frame/notanumber/1", TerrainDoorState.Open);
        Assert.Equal([("frame/2001/0", HrotDoorStateKind.Closed), ("frame/2002/1", HrotDoorStateKind.Open)], h.Gather().Select(d => (d.Key, d.State)).OrderBy(d => d.Key, StringComparer.Ordinal));
        h.Set("range/H1/d2", TerrainDoorState.Open);
        Assert.Equal("range/H1/d2", Assert.Single(h.Gather()).Key);

        h.World.DestroyEntity(a);
        h.Steps(2);
        h.Door("frame/2001/0", TerrainDoorState.Closed);
        Assert.Empty(h.Gather());   // the same door, the same state
        h.World.SetSingletonManaged(new TerrainWorld { Name = "range2", Doors = [new TerrainDoorDef { Key = "range/H1/d1", Initial = TerrainDoorState.Closed }] });
        Assert.Equal(["frame/2001/0", "frame/2002/1"], h.Gather().Select(d => d.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_door_whose_entity_appears_late_is_sent_when_it_is_there()
    {
        using var h = new Stage(new HashSet<string> { "range/H1/d1" }, ("range/H1/d1", TerrainDoorState.Closed), ("range/H1/d2", TerrainDoorState.Closed));
        Assert.Empty(h.Gather());
        h.Entities["range/H1/d1"] = h.Door("range/H1/d1", TerrainDoorState.Destroyed);
        var sent = Assert.Single(h.Gather());
        Assert.Equal(("range/H1/d1", HrotDoorStateKind.Destroyed), (sent.Key, sent.State));
    }

    [Fact]
    public void A_reused_entity_slot_belongs_to_the_door_its_new_entity_carries()
    {
        using var h = new Stage(new HashSet<string> { "range/H9/late" }, ("range/H1/d1", TerrainDoorState.Closed), ("range/H9/late", TerrainDoorState.Closed));
        h.Set("range/H1/d1", TerrainDoorState.Open);
        Assert.Equal("range/H1/d1", Assert.Single(h.Gather()).Key);   // d1's entity is cached by its index
        int index = h.Entities["range/H1/d1"].Index;
        h.World.DestroyEntity(h.Entities["range/H1/d1"]);
        h.Steps(3);
        var late = h.Door("range/H9/late", TerrainDoorState.Destroyed);
        Assert.Equal(index, late.Index);   // the precondition of this rail: the engine hands the freed index to the next entity
        var sent = Assert.Single(h.Gather());
        Assert.Equal(("range/H9/late", HrotDoorStateKind.Destroyed), (sent.Key, sent.State));   // not d1's key: the cache is checked by entity, generation included
    }

    /// <summary>R-064: seeded random sequences of changes (some doors untouched for long, some flipping every step, a recreated entity, a world boundary now and then); after EVERY step the written samples, replayed over the terrain's initial states, equal the
    /// live states, a gather writes exactly the doors that differ from what was written, and none twice for one state.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(20260101)]
    public void Over_random_sequences_what_was_written_equals_the_last_differing_state_of_every_door_after_every_step(int seed)
    {
        var rnd = new Random(seed);
        const int n = 40;
        var all = Enumerable.Range(0, n).Select(i => ($"range/B{i / 4}/d{i % 4}", (TerrainDoorState)rnd.Next(0, 4))).ToArray();
        using var h = new Stage(null, all);
        var initial = all.ToDictionary(d => d.Item1, d => d.Item2);
        var live = new Dictionary<string, TerrainDoorState>(initial);
        var written = new Dictionary<string, TerrainDoorState>(initial);   // the replay of what was sent, over the terrain's initial states
        for (int step = 0; step < 300; step++)
        {
            int changes = rnd.Next(0, 4);
            for (int c = 0; c < changes; c++)
            {
                string key = all[rnd.Next(n)].Item1;
                var state = (TerrainDoorState)rnd.Next(0, 4);
                live[key] = state;
                h.Set(key, state);
            }

            bool boundary = rnd.Next(0, 40) == 0;
            if (boundary)
            {
                h.Gatherer.Clear();
                written = new Dictionary<string, TerrainDoorState>(initial);   // the new world: the client starts from the terrain
            }

            var expected = live.Where(kv => kv.Value != written[kv.Key]).Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Key, StringComparer.Ordinal).ToArray();
            var sent = h.Gather(step);
            Assert.Equal(expected.Length, sent.Count);   // exactly the doors that differ, none twice
            Assert.Equal(expected.Select(e => e.Key), sent.Select(s => s.Key).OrderBy(k => k, StringComparer.Ordinal));
            foreach (var s in sent)
            {
                Assert.Equal(live[s.Key].ToString(), s.State.ToString());
                written[s.Key] = live[s.Key];
            }

            Assert.Equal(live.OrderBy(kv => kv.Key, StringComparer.Ordinal), written.OrderBy(kv => kv.Key, StringComparer.Ordinal));   // the client's picture equals HROT's
        }
    }
}

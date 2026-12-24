using System.Numerics;
using System.Reflection;
using Fdp.Core;
using Fdp.Toolkit.Replication;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-046 (T-110): moving buildings over HROT's REAL templates (lcm-well, c130-hold) and rules - a vehicle's layout once per template and terrain, <c>VehicleLook.Layout</c>, the man aboard from <c>Aboard</c>, a vehicle's
/// breaches keyed <c>frame/&lt;id&gt;</c>, its doors, and a steady gather of all of it in 0 B.
/// </summary>
public class MovingBuildingTests
{
    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

        public List<T> Of<T>() => All.OfType<T>().ToList();
    }

    private static string HrotRoot() => typeof(MovingBuildingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "HrotRoot").Value!;

    private static TerrainWorld World0(string name, string? folder = null) => new()
    {
        Name = name, BoundsMin = new Vector2(-500f), BoundsMax = new Vector2(500f), SourceFolder = folder ?? Path.Combine(HrotRoot(), "assets", "terrain", "coast"),
        Height = new TerrainHeightGrid(new Vector2(-500f), 10f, 101, 101, new float[101 * 101]),
    };

    private sealed class Stage : PackHarness
    {
        private double _now = 100;

        public Stage(string terrain = "coast", string? folder = null)
            : base(dis: true)
        {
            RegisterTemplate(100, 1);
            RegisterTemplate(300, 3);
            World.RegisterComponent<FramedBuilding>();
            World.RegisterComponent<Aboard>();
            World.RegisterComponent<BuildingDamage>();
            World.RegisterComponent<DoorState>();
            World.RegisterManagedComponent<TerrainObjectKey>();
            Terrain = World0(terrain, folder);
            World.SetSingletonManaged(Terrain);
            Steps(3);
        }

        public TerrainWorld Terrain { get; private set; }

        public void NewTerrain(TerrainWorld t)
        {
            Terrain = t;
            World.SetSingletonManaged(t);
        }

        public Entity Vehicle(int id, string? template = null)
        {
            var e = AddHrotEntity(id, new Vector3(id % 100, 0, 0), tkb: 100);
            if (template is not null)
            {
                World.AddComponent(e, new FramedBuilding { Template = template });
            }

            return e;
        }

        public Entity Man(int id) => AddHrotEntity(id, new Vector3(0, 0, 0), tkb: 300);

        public Entity Damage(int frameId, params WallBreach[] breaches)
        {
            var d = new BuildingDamage { FrameId = frameId, Count = (byte)breaches.Length };
            for (int i = 0; i < breaches.Length; i++)
            {
                d.Set(i, breaches[i]);
            }

            var e = World.CreateEntity();
            World.AddComponent(e, d);
            return e;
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

    private static TerrainAssets Assets() => TerrainAssets.ForFolder(Path.Combine(HrotRoot(), "assets", "terrain", "coast"), Path.Combine(HrotRoot(), "assets", "buildings"));

    /// <summary>The layout sample against HROT's record, field by field (compared here by hand, not through the gateway's mapper).</summary>
    private static void AssertLayout(HrotBuildingPanels sent, BuildingRecord r, string terrain, string template)
    {
        Assert.Equal((terrain + "/frame/" + template, "frame/" + template, template, r.BaseZ, r.Storeys), (sent.Key, sent.Label, sent.Template, sent.BaseZ, sent.Storeys));
        Assert.Equal(r.Panels.Count, sent.Panels.Count);
        int opening = 0;
        for (int i = 0; i < r.Panels.Count; i++)
        {
            var p = r.Panels[i];
            var s = sent.Panels[i];
            Assert.Equal((p.A.X, p.A.Y, p.B.X, p.B.Y, p.Base, p.Top, p.Thickness, p.Storey, p.Material, p.Merged), (s.AX, s.AY, s.BX, s.BY, s.Base, s.Top, s.Thickness, s.Storey, s.Material, s.Merged));
            Assert.Equal((opening, p.Openings.Count), (s.OpeningsFirst, s.OpeningsCount));
            foreach (var o in p.Openings)
            {
                var so = sent.Openings[opening++];
                Assert.Equal((o.Kind == "door" ? HrotOpeningKind.Door : o.Kind == "window" ? HrotOpeningKind.Window : HrotOpeningKind.Gap, o.At, o.Width, o.Sill, o.Head, o.Glazed, o.DoorIndex), (so.Kind, so.At, so.Width, so.Sill, so.Head, so.Glazed, so.DoorIndex));
                Assert.Equal(string.Empty, so.DoorKey);   // D-4: the live door is the vehicle's frame/<id>/<index>
            }
        }

        Assert.Equal(sent.Openings.Count, opening);
        Assert.Equal(r.Walkables.Count, sent.Walkables.Count);
        for (int i = 0; i < r.Walkables.Count; i++)
        {
            var w = r.Walkables[i];
            var s = sent.Walkables[i];
            Assert.Equal((w.Kind == "ramp" ? HrotWalkableKind.Ramp : HrotWalkableKind.Slab, w.Merged), (s.Kind, s.Merged));
            Assert.Equal(w.Vertices.Select(v => new HrotVec3(v.X, v.Y, v.Z)), sent.Vertices.Skip(s.VerticesFirst).Take(s.VerticesCount));
            Assert.Equal(w.Triangles, sent.Triangles.Skip(s.TrianglesFirst).Take(s.TrianglesCount));
        }

        Assert.Equal((r.Ladders ?? []).Select(l => new HrotBuildingLadder(new HrotVec3(l.At.X, l.At.Y, l.At.Z), l.TopZ, l.Facing.X, l.Facing.Y)), sent.Ladders ?? []);
    }

    [Fact]
    public void A_layout_is_HROTs_record_field_by_field_with_the_hull_marked_merged()
    {
        using var h = new Stage();
        h.Vehicle(2001, "lcm-well");
        h.Vehicle(2002, "c130-hold");
        var layouts = h.Gather().Of<HrotBuildingPanels>().ToDictionary(l => l.Template);
        Assert.Equal(2, layouts.Count);

        var assets = Assets();
        var lcm = layouts["lcm-well"];
        AssertLayout(lcm, FrameLayouts.RecordsOf(assets, "lcm-well")[0], "coast", "lcm-well");
        Assert.All(lcm.Panels, p => Assert.True(p.Merged));
        Assert.All(lcm.Walkables, w => Assert.True(w.Merged));
        Assert.NotEmpty(lcm.Panels);
        Assert.NotEmpty(lcm.Walkables);

        var c130 = layouts["c130-hold"];
        AssertLayout(c130, FrameLayouts.RecordsOf(assets, "c130-hold")[0], "coast", "c130-hold");
        Assert.All(c130.Panels, p => Assert.True(p.Merged));   // the hull walls
        // the cargo floor, the flight deck and the stair are drawn by the client; the roof (the top slab) is the hull's
        double roof = c130.Vertices.Max(v => v.Z);
        foreach (var w in c130.Walkables)
        {
            bool isRoof = c130.Vertices.Skip(w.VerticesFirst).Take(w.VerticesCount).All(v => v.Z == roof);
            Assert.Equal(isRoof, w.Merged);
        }

        Assert.Equal(3, c130.Walkables.Count(w => !w.Merged));
        Assert.Contains(c130.Walkables, w => w.Kind == HrotWalkableKind.Ramp && !w.Merged);
        Assert.Equal([0, 1], c130.Openings.Where(o => o.Kind == HrotOpeningKind.Door).Select(o => o.DoorIndex));   // HROT CE-13159: the two para doors (the rear ramp is the aircraft's own opening, CE-3785)
    }

    [Fact]
    public void A_template_is_published_once_whatever_the_number_of_vehicles_and_again_only_for_a_new_terrain()
    {
        using var h = new Stage();
        h.Vehicle(2001, "lcm-well");
        h.Vehicle(2002, "lcm-well");
        h.Vehicle(2003, "lcm-well");
        Assert.Equal("coast/frame/lcm-well", Assert.Single(h.Gather().Of<HrotBuildingPanels>()).Key);
        h.Vehicle(2004, "lcm-well");
        Assert.Empty(h.Gather().Of<HrotBuildingPanels>());
        h.Vehicle(2005, "c130-hold");
        Assert.Equal("coast/frame/c130-hold", Assert.Single(h.Gather().Of<HrotBuildingPanels>()).Key);
        Assert.Empty(h.Gather().Of<HrotBuildingPanels>());

        h.NewTerrain(World0("coast"));   // the same terrain re-baked: the client has these
        var same = h.Gather();
        Assert.Empty(same.Of<HrotBuildingPanels>());
        Assert.Empty(same.Of<HrotBuildingPanelsRemoved>());

        h.NewTerrain(World0("range"));
        var other = h.Gather();
        Assert.Equal(["range/frame/c130-hold", "range/frame/lcm-well"], other.Of<HrotBuildingPanels>().Select(p => p.Key).Order(StringComparer.Ordinal));
        Assert.Equal(["coast/frame/c130-hold", "coast/frame/lcm-well"], other.Of<HrotBuildingPanelsRemoved>().Select(p => p.Key).Order(StringComparer.Ordinal));
        Assert.Empty(h.Gather().Of<HrotBuildingPanels>());

        h.Adapter.Reset(h.World);   // a world boundary: forget, the new world states them again
        h.World.SetSingletonManaged(h.Terrain);
        Assert.Equal(2, h.Gather().Of<HrotBuildingPanels>().Count);
    }

    [Fact]
    public void A_template_that_cannot_load_is_logged_once_and_its_vehicles_have_no_layout()
    {
        using var h = new Stage();
        h.Vehicle(2001, "no-such-template");
        h.Vehicle(2002, "no-such-template");
        h.Vehicle(2003, "lcm-well");
        var sent = h.Gather();
        Assert.Equal("lcm-well", Assert.Single(sent.Of<HrotBuildingPanels>()).Template);
        for (int i = 0; i < 5; i++)
        {
            h.Gather();
        }

        Assert.Single(h.Log, l => l.Contains("no-such-template") && l.StartsWith("dps: warning:", StringComparison.Ordinal));
        var looks = sent.Of<HrotVehicleLook>().ToDictionary(l => l.Id);
        Assert.Equal(("", "", "coast/frame/lcm-well"), (looks[2001].Layout, looks[2002].Layout, looks[2003].Layout));
    }

    [Fact]
    public void The_vehicle_look_names_the_layout_and_is_sent_again_when_it_changes()
    {
        using var h = new Stage();
        h.Vehicle(2001, "lcm-well");
        var plain = h.Vehicle(2002);
        var first = h.Gather().Of<HrotVehicleLook>().ToDictionary(l => l.Id);
        Assert.Equal("coast/frame/lcm-well", first[2001].Layout);
        Assert.Equal("", first[2002].Layout);
        Assert.Empty(h.Gather().Of<HrotVehicleLook>());

        h.World.AddComponent(plain, new FramedBuilding { Template = "c130-hold" });
        var changed = Assert.Single(h.Gather().Of<HrotVehicleLook>());
        Assert.Equal((2002, "coast/frame/c130-hold"), (changed.Id, changed.Layout));

        h.NewTerrain(World0("range"));
        var renamed = h.Gather().Of<HrotVehicleLook>().ToDictionary(l => l.Id);
        Assert.Equal(("range/frame/lcm-well", "range/frame/c130-hold"), (renamed[2001].Layout, renamed[2002].Layout));
    }

    [Fact]
    public void A_man_aboard_follows_HROTs_Aboard_through_random_boarding_moving_and_leaving()
    {
        using var h = new Stage();
        var vehicles = new[] { 2001, 2002, 2003 };
        foreach (int v in vehicles)
        {
            h.Vehicle(v, "lcm-well");
        }

        var men = new[] { 3001, 3002, 3003, 3004 };
        var entities = men.ToDictionary(m => m, m => h.Man(m));
        var sent = new Dictionary<int, HrotPersonDetail>();
        var model = men.ToDictionary(m => m, _ => (Vehicle: 0, Local: Vector3.Zero, Yaw: 0f));
        foreach (var d in h.Gather().Of<HrotPersonDetail>())
        {
            sent[d.Id] = d;
        }

        var rng = new Random(46);
        for (int step = 0; step < 600; step++)
        {
            int man = men[rng.Next(men.Length)];
            var e = entities[man];
            var now = model[man];
            bool expectSample = false;
            int move = rng.Next(5);
            if (move == 0 || (now.Vehicle == 0 && move < 3))   // board (or change vehicle)
            {
                now = (vehicles[rng.Next(vehicles.Length)], new Vector3((float)rng.NextDouble() * 4f, (float)rng.NextDouble() * 2f, 0.27f), (float)(rng.NextDouble() * 6.0 - 3.0));
                expectSample = true;
            }
            else if (move == 1 && now.Vehicle != 0)   // walk, beyond HROT's thresholds
            {
                now = (now.Vehicle, now.Local + new Vector3(0.2f + (float)rng.NextDouble(), 0f, 0f), now.Yaw);
                expectSample = true;
            }
            else if (move == 2 && now.Vehicle != 0)   // turn, beyond HROT's threshold
            {
                now = (now.Vehicle, now.Local, now.Yaw + 0.1f);
                expectSample = true;
            }
            else if (move == 3 && now.Vehicle != 0)   // below the thresholds: the same place for HROT, no sample
            {
                h.World.SetComponent(e, new Aboard { Frame = new EntityRef(now.Vehicle), Local = now.Local + new Vector3(0.01f, 0.01f, 0f), LocalYaw = now.Yaw + 0.01f });
                Assert.DoesNotContain(h.Gather().Of<HrotPersonDetail>(), d => d.Id == man);
                h.World.SetComponent(e, new Aboard { Frame = new EntityRef(now.Vehicle), Local = now.Local, LocalYaw = now.Yaw });
                Assert.DoesNotContain(h.Gather().Of<HrotPersonDetail>(), d => d.Id == man);
                continue;
            }
            else if (move == 4)   // leave
            {
                expectSample = now.Vehicle != 0;
                now = (0, Vector3.Zero, 0f);
            }
            else
            {
                continue;
            }

            if (now.Vehicle == 0)
            {
                if (h.World.HasComponent<Aboard>(e))
                {
                    h.World.RemoveComponent<Aboard>(e);
                }
            }
            else if (h.World.HasComponent<Aboard>(e))
            {
                h.World.SetComponent(e, new Aboard { Frame = new EntityRef(now.Vehicle), Local = now.Local, LocalYaw = now.Yaw });
            }
            else
            {
                h.World.AddComponent(e, new Aboard { Frame = new EntityRef(now.Vehicle), Local = now.Local, LocalYaw = now.Yaw });
            }

            model[man] = now;
            var details = h.Gather().Of<HrotPersonDetail>();
            Assert.Equal(expectSample ? [man] : [], details.Select(d => d.Id));
            foreach (var d in details)
            {
                sent[d.Id] = d;
            }

            foreach (int m in men)
            {
                var (vehicle, local, yaw) = model[m];
                var d = sent[m];
                Assert.Equal((vehicle, new HrotVec3(local.X, local.Y, local.Z), yaw), (d.AboardVehicle, d.AboardLocal, d.AboardYaw));
            }
        }
    }

    private static WallBreach Hole(int panel, float from, float to) => new(panel, from, to, 0.5f, 1.5f, BreachKind.Hole);

    [Fact]
    public void A_vehicles_breaches_are_keyed_frame_id_on_the_layouts_panels_and_never_on_a_world_building()
    {
        using var h = new Stage();
        h.Vehicle(2001, "c130-hold");
        h.Gather();
        var local = FramePieces.Of(Assets(), "c130-hold").Local;
        var damage = h.Damage(2001, Hole(0, 1f, 2f), Hole(2, 1f, 2f));
        var sent = Assert.Single(h.Gather().Of<HrotBuildingDamage>());
        Assert.Equal("frame/2001", sent.Building);
        Assert.False(sent.Collapsed);
        Assert.Empty(sent.Windows);
        Assert.Equal([0, 2], sent.Breaches.Select(b => b.Panel));
        foreach (var b in sent.Breaches)
        {
            int global = BuildingPanelIndex.ToGlobal(local, 0, b.Panel);
            var c = WallGroups.BreachCentre(local, new WallBreach(global, b.From, b.To, b.Bottom, b.Top, BreachKind.Hole));
            var n = WallGroups.OutwardNormal(local, global);
            Assert.Equal((new HrotVec3(c.X, c.Y, c.Z), new HrotVec3(n.X, n.Y, 0)), (b.Centre, b.Normal));
        }

        Assert.Empty(h.Gather().Of<HrotBuildingDamage>());

        // the second damage entity of the same vehicle adds its own and a duplicate merges, as HROT's world slots do
        h.Damage(2001, Hole(0, 1f, 2f), Hole(1, 0f, 1f));
        Assert.Equal([0, 1, 2], Assert.Single(h.Gather().Of<HrotBuildingDamage>()).Breaches.Select(b => b.Panel));

        // the vehicle goes: its record is disposed once, although the damage entity stays
        h.RemoveHrotEntity(h.Map.TryGetEntity(2001, out var vehicle) ? vehicle : default);
        var gone = Assert.Single(h.Gather().Of<HrotBuildingDamage>());
        Assert.Equal(("frame/2001", 0, 0), (gone.Building, gone.Breaches.Count, gone.Windows.Count));
        Assert.Empty(h.Gather().Of<HrotBuildingDamage>());
        h.World.DestroyEntity(damage);
        Assert.Empty(h.Gather().Of<HrotBuildingDamage>());
    }

    [Fact]
    public void A_breach_of_a_vehicle_the_gateway_does_not_see_is_still_keyed_by_its_id_without_a_place()
    {
        using var h = new Stage();
        h.Damage(4711, Hole(2, 1f, 2f));
        var sent = Assert.Single(h.Gather().Of<HrotBuildingDamage>());
        Assert.Equal(("frame/4711", 2, default(HrotVec3)), (sent.Building, sent.Breaches[0].Panel, sent.Breaches[0].Centre));
        h.Vehicle(4711, "lcm-well");
        var placed = Assert.Single(h.Gather().Of<HrotBuildingDamage>());
        Assert.NotEqual(default, placed.Breaches[0].Centre);
    }

    [Fact]
    public void Random_breaches_of_several_vehicles_stay_under_their_own_keys_and_empty_when_their_record_goes()
    {
        using var h = new Stage();
        var ids = new[] { 2001, 2002, 2003 };
        foreach (int id in ids)
        {
            h.Vehicle(id, id == 2003 ? "c130-hold" : "lcm-well");
        }

        h.Gather();
        var records = new Dictionary<int, List<Entity>>();
        var rng = new Random(7);
        var last = new Dictionary<string, HrotBuildingDamage>();
        for (int step = 0; step < 100; step++)
        {
            int id = ids[rng.Next(ids.Length)];
            if (!records.TryGetValue(id, out var list))
            {
                records[id] = list = new List<Entity>();
            }

            if (list.Count > 0 && rng.Next(4) == 0)
            {
                foreach (var e in list)
                {
                    h.World.DestroyEntity(e);
                }

                list.Clear();
            }
            else if (list.Count < 4)
            {
                int panel = rng.Next(3);
                float from = rng.Next(6);
                list.Add(h.Damage(id, Hole(panel, from, from + 0.5f)));
            }

            foreach (var d in h.Gather().Of<HrotBuildingDamage>())
            {
                last[d.Building] = d;
            }

            foreach (int v in ids)
            {
                var expected = records.TryGetValue(v, out var l)
                    ? l.Select(e => h.World.GetComponentRO<BuildingDamage>(e).Get(0)).Distinct().Count() : 0;
                int have = last.TryGetValue("frame/" + v, out var s) ? s.Breaches.Count : 0;
                Assert.Equal(expected, have);
            }

            Assert.All(last.Keys, k => Assert.StartsWith("frame/", k));
        }
    }

    [Fact]
    public void A_vehicles_doors_are_stated_when_first_seen_and_on_change_under_their_frame_key()
    {
        using var h = new Stage();
        h.Vehicle(2001, "c130-hold");
        var door = h.World.CreateEntity();
        h.World.AddComponent(door, new DoorState { State = TerrainDoorState.Closed });
        h.World.SetManagedComponent(door, new TerrainObjectKey { Key = FrameDoors.KeyOf(2001, 0) });
        var first = Assert.Single(h.Gather(5.0).Of<HrotDoorState>());
        Assert.Equal(("frame/2001/0", HrotDoorStateKind.Closed, 5.0), (first.Key, first.State, first.SimTime));
        Assert.Empty(h.Gather().Of<HrotDoorState>());
        h.World.SetComponent(door, new DoorState { State = TerrainDoorState.Open });
        Assert.Equal(HrotDoorStateKind.Open, Assert.Single(h.Gather().Of<HrotDoorState>()).State);
        Assert.Empty(h.Gather().Of<HrotDoorState>());
    }

    [Fact]
    public void A_steady_world_of_layouts_riders_and_breaches_allocates_0_B()
    {
        using var h = new Stage();
        var vehicle = h.Vehicle(2001, "c130-hold");
        h.Vehicle(2002, "lcm-well");
        var man = h.Man(3001);
        h.World.AddComponent(man, new Aboard { Frame = new EntityRef(2001), Local = new Vector3(1, 0, -1.6f), LocalYaw = 0.5f });
        h.Damage(2001, Hole(0, 1f, 2f));
        h.Gather();

        var layouts = new FrameLayoutGather();
        var looks = new VehicleLookGather(layouts);
        var damage = new BuildingDamageGather(layouts);
        var people = new PersonDetailGather();
        var inbound = new InMemoryInbound(new SourceId(99), "steady");
        for (int i = 0; i < 60; i++)
        {
            layouts.Gather(h.World, inbound);
            looks.TryGather(h.World, h.TestTkb, vehicle, 2001, 1.0, out _);
            damage.Gather(h.World, inbound);
            people.TryGather(h.World, h.TestTkb, man, 3001, 1.0, out _);
        }

        inbound.Drain(new Capture(), int.MaxValue);
        Assert.Equal("coast/frame/c130-hold", layouts.KeyOf(2001));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++)
        {
            layouts.Gather(h.World, inbound);
            looks.TryGather(h.World, h.TestTkb, vehicle, 2001, 1.0, out _);
            damage.Gather(h.World, inbound);
            people.TryGather(h.World, h.TestTkb, man, 3001, 1.0, out _);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"a steady moving-building gather allocated {allocated} B in 300 frames");
        Assert.Equal(0, inbound.Drain(new Capture(), int.MaxValue));
    }
}

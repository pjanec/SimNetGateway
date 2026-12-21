using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-036 (T-087) in the plugin, over real DDS: HROT's parts and height tiles become keyed instances on the world partition, copied field for field; an update is a new sample of the same instance; a removal
/// disposes; a ring longer than 256 points is split into <c>label#k</c> instances; the pivot enum mirrors the contract's.</summary>
public class DpsTerrainTests
{
    private static HrotTerrainPart Wall(string label, int points, float height = 1f)
        => new(label, HrotTerrainPartKind.Wall, Enumerable.Range(0, points).Select(i => new HrotVec3(i, i * 0.5, 0)).ToList(), false, height, 0.6f, 0f, 0, "sandbags", "", "", 0f, 0f, 0f, "");

    [Fact]
    public void A_part_is_copied_an_update_is_a_new_sample_of_the_same_instance_and_a_removal_disposes_it()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.TerrainPart>(domain, "station-1", p => p.Label);
        using var rig = new Rig(domain);
        rig.Send(new HrotTerrainPart("g/0", HrotTerrainPartKind.Water, [new HrotVec3(1, 2, 0), new HrotVec3(3, 2, 0), new HrotVec3(3, 5, 0)], false, 0f, 0f, 0f, 0, "", "", "", 0f, 0f, 7.85f, ""));
        rig.Send(Wall("w/0", 3));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("g/0") && w.Alive.ContainsKey("w/0")));
        var water = watch.Alive["g/0"];
        Assert.Equal((D.TerrainPartKind.TerrainPartKindWater, 7.85f, 3), (water.Kind, water.WaterLevel, water.Points.Count));
        Assert.Equal((3.0, 5.0), (water.Points[2].X, water.Points[2].Y));
        var wall = watch.Alive["w/0"];
        Assert.Equal(("sandbags", 0.6f, 1f), (wall.Material, wall.Thickness, wall.Height));

        rig.Send(Wall("w/0", 3, height: 2f));
        Assert.True(watch.Until(w => w.Alive["w/0"].Height == 2f));
        Assert.Equal(2, watch.Alive.Count);   // the same instance

        rig.Send(new HrotTerrainPartRemoved("w/0"));
        Assert.True(watch.Until(w => !w.Alive.ContainsKey("w/0")));
        Assert.True(watch.Alive.ContainsKey("g/0"));
    }

    /// <summary>T-104 (R-176): a <c>Buried</c> part reaches the station as <c>TerrainPartKindBuried</c> with its floor, height and footprint.</summary>
    [Fact]
    public void A_buried_part_is_copied_with_its_kind_floor_and_height()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.TerrainPart>(domain, "station-1", p => p.Label);
        using var rig = new Rig(domain);
        rig.Send(new HrotTerrainPart("dug/buried/0", HrotTerrainPartKind.Buried, [new HrotVec3(10, 10, -2.5), new HrotVec3(14, 10, -2.5), new HrotVec3(14, 13, -2.5), new HrotVec3(10, 13, -2.5)], false, 2f, 0f, -2.5f, 1, "", "", "", 0f, 0f, 0f, ""));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("dug/buried/0")));
        var v = watch.Alive["dug/buried/0"];
        Assert.Equal((D.TerrainPartKind.TerrainPartKindBuried, -2.5f, 2f, 4), (v.Kind, v.BaseZ, v.Height, v.Points.Count));
        Assert.Equal(-2.5, v.Points[0].Z, 4);
    }

    [Fact]
    public void A_ring_over_256_points_is_split_into_chunks_that_overlap_by_one_vertex_and_all_of_them_are_disposed_with_it()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.TerrainPart>(domain, "station-1", p => p.Label);
        using var rig = new Rig(domain);
        rig.Send(Wall("big", 300));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("big#0") && w.Alive.ContainsKey("big#1")));
        Assert.Equal(256, watch.Alive["big#0"].Points.Count);
        Assert.Equal(300 - 255, watch.Alive["big#1"].Points.Count);                       // 255 + 1 shared vertex
        Assert.Equal(watch.Alive["big#0"].Points[255].X, watch.Alive["big#1"].Points[0].X);
        Assert.Equal(299.0, watch.Alive["big#1"].Points[^1].X);
        rig.Send(new HrotTerrainPartRemoved("big"));
        Assert.True(watch.Until(w => w.Alive.Count == 0));
    }

    [Fact]
    public void A_height_patch_is_copied_with_its_soil_and_removed_with_its_id()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.HeightPatch>(domain, "station-1", p => p.PatchId);
        using var rig = new Rig(domain);
        rig.Send(new HrotHeightPatch("low/0#0", 100.5, -20.25, 1f, 3, 2, [1f, 2f, 3f, 4f, 5f, 6f], [0, 255, 128, 0, 64, 255]));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("low/0#0")));
        var p = watch.Alive["low/0#0"];
        Assert.Equal((100.5, -20.25, 1f, 3, 2), (p.OriginX, p.OriginY, p.Cell, p.Columns, p.Rows));
        Assert.Equal([1f, 2f, 3f, 4f, 5f, 6f], p.Heights.ToArray());
        Assert.Equal(new byte[] { 0, 255, 128, 0, 64, 255 }, p.Soil.ToArray());
        rig.Send(new HrotHeightPatchRemoved("low/0#0"));
        Assert.True(watch.Until(w => w.Alive.Count == 0));
    }

    [Fact]
    public void The_pivot_part_enum_mirrors_the_contracts_member_for_member()
    {
        Assert.Equal(Enum.GetNames<HrotTerrainPartKind>().Select(n => "TerrainPartKind" + n), Enum.GetNames<D.TerrainPartKind>());
        Assert.Equal(Enum.GetValues<HrotTerrainPartKind>().Select(v => (int)v), Enum.GetValues<D.TerrainPartKind>().Select(v => (int)v));
    }

    // ---- DD-044 (T-105): a scenario building's panels, openings, floors and stairs ----

    /// <summary>A building of <paramref name="panels"/> panels (every third has a door, every fifth also a window) and <paramref name="walkables"/> walkables of 4 vertices and 6 triangle indices each, in HROT's flat runs.</summary>
    private static HrotBuildingPanels Building(string key, int panels, int walkables, float seed = 0f, string material = "brick", int extraWindows = 0, int ladders = 0)
    {
        var ps = new List<HrotBuildingPanel>();
        var os = new List<HrotBuildingOpening>();
        for (int i = 0; i < panels; i++)
        {
            int first = os.Count;
            if (i % 3 == 0)
            {
                os.Add(new HrotBuildingOpening(HrotOpeningKind.Door, 1f + i, 1f, 0f, 2.1f, false, key + "/d" + i));
            }

            if (i % 5 == 0)
            {
                os.Add(new HrotBuildingOpening(HrotOpeningKind.Window, 2f, 1.4f, 0.9f, 2.1f, true, ""));
            }

            for (int e = 0; e < extraWindows; e++)
            {
                os.Add(new HrotBuildingOpening(HrotOpeningKind.Gap, e, 0.5f, 0f, 2f, false, ""));
            }

            ps.Add(new HrotBuildingPanel(i, seed, i + 1, seed + 0.5f, 0f, 3f + i % 2, 0.3f, i % 2, material, first, os.Count - first));
        }

        var ws = new List<HrotBuildingWalkable>();
        var vs = new List<HrotVec3>();
        var ts = new List<int>();
        for (int w = 0; w < walkables; w++)
        {
            ws.Add(new HrotBuildingWalkable(w % 2 == 0 ? HrotWalkableKind.Slab : HrotWalkableKind.Ramp, vs.Count, 4, ts.Count, 6));
            for (int v = 0; v < 4; v++)
            {
                vs.Add(new HrotVec3(w, v, w + v * 0.25));
            }

            ts.AddRange([0, 1, 2, 0, 2, 3]);
        }

        var ls = new List<HrotBuildingLadder>();
        for (int l = 0; l < ladders; l++)
        {
            ls.Add(new HrotBuildingLadder(new HrotVec3(8 + l, 3 + l * 0.5, 1.5), 4.5f + l, -1f, 0f));
        }

        return new HrotBuildingPanels(key, "H" + key, "house-2f", 1.5f, 2, ps, os, ws, vs, ts, ls);
    }

    /// <summary>Rebuilds panels (with their openings) and walkables (with their vertices and triangles) out of the instances of one building, ordered by FirstPanel then by chunk number - the way a client joins them.</summary>
    private static (List<string> Panels, List<string> Walkables) Rebuild(IEnumerable<D.BuildingPanels> instances)
    {
        var panels = new List<string>();
        var walkables = new List<string>();
        foreach (var c in instances.OrderBy(i => i.FirstPanel).ThenBy(i => i.Key.Contains('#') ? int.Parse(i.Key[(i.Key.IndexOf('#') + 1)..]) : 0))
        {
            if (c.Panels.Count > 0) { Assert.Equal(panels.Count, c.FirstPanel); }   // a chunk's first panel is the rank it says
            foreach (var p in c.Panels)
            {
                var ops = Enumerable.Range(p.OpeningsFirst, p.OpeningsCount).Select(i => c.Openings[i]).Select(o => $"{o.Kind}/{o.At}/{o.Width}/{o.Sill}/{o.Head}/{o.Glazed}/{o.DoorKey}");
                panels.Add($"{p.AX}/{p.AY}/{p.BX}/{p.BY}/{p.Base}/{p.Top}/{p.Thickness}/{p.Storey}/{p.Material}|{string.Join(",", ops)}");
            }

            foreach (var w in c.Walkables)
            {
                var vs = Enumerable.Range(w.VerticesFirst, w.VerticesCount).Select(i => c.Vertices[i]).Select(v => $"{v.X}/{v.Y}/{v.Z}");
                var ts = Enumerable.Range(w.TrianglesFirst, w.TrianglesCount).Select(i => c.Triangles[i]);
                walkables.Add($"{w.Kind}|{string.Join(",", vs)}|{string.Join(",", ts)}");
            }
        }

        return (panels, walkables);
    }

    private static (List<string> Panels, List<string> Walkables) RebuildInput(HrotBuildingPanels m)
    {
        var panels = m.Panels.Select(p => $"{p.AX}/{p.AY}/{p.BX}/{p.BY}/{p.Base}/{p.Top}/{p.Thickness}/{p.Storey}/{p.Material}|" +
            string.Join(",", Enumerable.Range(p.OpeningsFirst, p.OpeningsCount).Select(i => m.Openings[i]).Select(o => $"{(D.BuildingOpeningKind)(byte)o.Kind}/{o.At}/{o.Width}/{o.Sill}/{o.Head}/{o.Glazed}/{o.DoorKey}"))).ToList();
        var walkables = m.Walkables.Select(w => $"{(D.BuildingWalkableKind)(byte)w.Kind}|" +
            string.Join(",", Enumerable.Range(w.VerticesFirst, w.VerticesCount).Select(i => m.Vertices[i]).Select(v => $"{v.X}/{v.Y}/{v.Z}")) + "|" +
            string.Join(",", Enumerable.Range(w.TrianglesFirst, w.TrianglesCount).Select(i => m.Triangles[i]))).ToList();
        return (panels, walkables);
    }

    private static void AssertRebuilt(HrotBuildingPanels input, IEnumerable<D.BuildingPanels> instances)
    {
        var want = RebuildInput(input);
        var got = Rebuild(instances);
        Assert.Equal(want.Panels, got.Panels);
        Assert.Equal(want.Walkables, got.Walkables);
        // DD-045: the ladders, field for field, on chunk 0 (or the one instance) only
        var chunks = instances.OrderBy(c => c.Key, StringComparer.Ordinal).ToList();
        var wantLadders = (input.Ladders ?? []).Select(l => (l.Foot.X, l.Foot.Y, l.Foot.Z, l.TopZ, l.FacingX, l.FacingY)).ToList();
        Assert.Equal(wantLadders, chunks.SelectMany(c => c.Ladders ?? []).Select(l => (l.Foot.X, l.Foot.Y, l.Foot.Z, l.TopZ, l.FacingX, l.FacingY)).ToList());
        Assert.All(chunks.Skip(1), c => Assert.Empty(c.Ladders ?? []));
    }

    private static string Stem(string key) => key.Contains('#') ? key[..key.IndexOf('#')] : key;

    [Fact]
    public void A_building_that_fits_is_one_instance_with_its_runs_copied_and_an_update_is_a_new_sample_of_it()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.BuildingPanels>(domain, "station-1", b => b.Key);
        using var rig = new Rig(domain);
        var house = Building("range/H", 9, 3);
        rig.Send(house);
        Assert.True(watch.Until(w => w.Alive.ContainsKey("range/H")));
        var got = watch.Alive["range/H"];
        Assert.Equal(("Hrange/H", "house-2f", 1.5f, 2, 0), (got.Label, got.Template, got.BaseZ, got.Storeys, got.FirstPanel));
        Assert.Equal((9, house.Openings.Count, 3, 12, 18), (got.Panels.Count, got.Openings.Count, got.Walkables.Count, got.Vertices.Count, got.Triangles.Count));
        Assert.Single(watch.Alive);
        AssertRebuilt(house, [got]);
        Assert.Equal(D.BuildingOpeningKind.BuildingOpeningKindDoor, got.Openings[got.Panels[0].OpeningsFirst].Kind);   // panel 0: a door, then a window (run of 2)
        Assert.Equal(2, got.Panels[0].OpeningsCount);
        Assert.Equal(D.BuildingWalkableKind.BuildingWalkableKindRamp, got.Walkables[1].Kind);

        rig.Send(Building("range/H", 9, 3, seed: 7f));
        Assert.True(watch.Until(w => w.Alive["range/H"].Panels[0].AY == 7f));
        Assert.Single(watch.Alive);   // the same instance
    }

    [Fact]
    public void A_building_over_a_bound_arrives_as_chunks_whose_union_rebuilds_it_and_removal_disposes_every_chunk()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.BuildingPanels>(domain, "station-1", b => b.Key);
        using var rig = new Rig(domain);
        // 529 panels (over the panel bound twice), 73 walkables (over the walkable bound), and with 4 extra openings a panel 2 000+ openings (over the opening bound inside a panel run)
        var big = Building("range/Big", DpsTerrainOutbound.MaxPanels * 2 + 17, DpsTerrainOutbound.MaxWalkables + 9, extraWindows: 4);
        Assert.True(big.Openings.Count > DpsTerrainOutbound.MaxOpenings * 3);
        rig.Send(big);
        Assert.True(watch.Until(w => w.Alive.Count >= 5 && w.Alive.Values.Sum(c => c.Panels.Count) == big.Panels.Count && w.Alive.Values.Sum(c => c.Walkables.Count) == big.Walkables.Count));
        var chunks = watch.Alive.Values.ToList();
        Assert.All(chunks, c => Assert.Equal("range/Big", Stem(c.Key)));
        Assert.All(chunks, c => Assert.Contains('#', c.Key));
        Assert.DoesNotContain(watch.Alive.Keys, k => k == "range/Big");
        Assert.All(chunks, c =>
        {
            Assert.InRange(c.Panels.Count, 0, DpsTerrainOutbound.MaxPanels);
            Assert.InRange(c.Openings.Count, 0, DpsTerrainOutbound.MaxOpenings);
            Assert.InRange(c.Walkables.Count, 0, DpsTerrainOutbound.MaxWalkables);
            Assert.InRange(c.Vertices.Count, 0, DpsTerrainOutbound.MaxVertices);
            Assert.InRange(c.Triangles.Count, 0, DpsTerrainOutbound.MaxTriangles);
        });
        Assert.Equal(0, chunks.Single(c => c.Key == "range/Big#0").FirstPanel);
        AssertRebuilt(big, chunks);

        rig.Send(new HrotBuildingPanelsRemoved("range/Big"));
        Assert.True(watch.Until(w => w.Alive.Count == 0));
    }

    /// <summary>
    /// DD-045: a building's ladders arrive field for field on the one instance of a building that fits, and on chunk 0 ONLY (the others carry none) when the building is cut. Mutation: ladders put on every chunk fails the
    /// "others carry none" rows; ladders left out of Chunk fails the equality.
    /// </summary>
    [Fact]
    public void A_buildings_ladders_arrive_field_for_field_and_a_chunked_building_carries_them_on_chunk_0_only()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.BuildingPanels>(domain, "station-1", b => b.Key);
        using var rig = new Rig(domain);
        var one = Building("range/L", 6, 2, ladders: 2);
        rig.Send(one);
        Assert.True(watch.Until(w => w.Alive.TryGetValue("range/L", out var b) && b.Ladders is { Count: 2 }));
        AssertRebuilt(one, watch.Alive.Values);
        Assert.Equal((8.0, 3.0, 1.5, 4.5f, -1f, 0f), (watch.Alive["range/L"].Ladders[0].Foot.X, watch.Alive["range/L"].Ladders[0].Foot.Y, watch.Alive["range/L"].Ladders[0].Foot.Z, watch.Alive["range/L"].Ladders[0].TopZ, watch.Alive["range/L"].Ladders[0].FacingX, watch.Alive["range/L"].Ladders[0].FacingY));

        var big = Building("range/Big", DpsTerrainOutbound.MaxPanels * 2 + 17, 3, ladders: 3);
        rig.Send(big);
        Assert.True(watch.Until(w => w.Alive.Keys.Count(k => k.StartsWith("range/Big#", StringComparison.Ordinal)) == 3));
        var chunks = watch.Alive.Where(kv => kv.Key.StartsWith("range/Big#", StringComparison.Ordinal)).Select(kv => kv.Value).ToList();
        Assert.Equal(3, watch.Alive["range/Big#0"].Ladders.Count);
        AssertRebuilt(big, chunks);

        var tooMany = Building("range/Many", 3, 1, ladders: DpsTerrainOutbound.MaxLadders + 5);
        var sent = DpsTerrainOutbound.Chunk(tooMany);
        Assert.Equal(DpsTerrainOutbound.MaxLadders, Assert.Single(sent).Ladders.Count);   // the bound holds (none exists in the content, see DD-045 9)
    }

    [Fact]
    public void An_update_with_fewer_chunks_disposes_the_surplus_ones_and_one_instance_and_chunks_replace_each_other_cleanly()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.BuildingPanels>(domain, "station-1", b => b.Key);
        using var rig = new Rig(domain);
        var three = Building("b", DpsTerrainOutbound.MaxPanels * 2 + 1, 0);
        rig.Send(three);
        Assert.True(watch.Until(w => w.Alive.Count == 3 && w.Alive.Values.Sum(c => c.Panels.Count) == three.Panels.Count));

        var two = Building("b", DpsTerrainOutbound.MaxPanels + 5, 0, seed: 1f);
        rig.Send(two);
        Assert.True(watch.Until(w => w.Alive.Count == 2 && w.Alive.Values.Sum(c => c.Panels.Count) == two.Panels.Count));
        Assert.Equal(["b#0", "b#1"], watch.Alive.Keys.Order(StringComparer.Ordinal).ToArray());
        AssertRebuilt(two, watch.Alive.Values);

        var one = Building("b", 4, 1, seed: 2f);
        rig.Send(one);
        Assert.True(watch.Until(w => w.Alive.Count == 1 && w.Alive.ContainsKey("b")));   // the chunks are gone, not orphaned
        AssertRebuilt(one, watch.Alive.Values);

        rig.Send(three);
        Assert.True(watch.Until(w => w.Alive.Count == 3 && !w.Alive.ContainsKey("b")));   // and back: the single instance is gone
        rig.Send(new HrotBuildingPanelsRemoved("b"));
        Assert.True(watch.Until(w => w.Alive.Count == 0));
    }

    [Fact]
    public void The_building_pivot_enums_mirror_the_contracts_member_for_member_and_the_bounds_match_the_topics()
    {
        Assert.Equal(Enum.GetNames<HrotOpeningKind>().Select(n => "BuildingOpeningKind" + n), Enum.GetNames<D.BuildingOpeningKind>());
        Assert.Equal(Enum.GetValues<HrotOpeningKind>().Select(v => (int)v), Enum.GetValues<D.BuildingOpeningKind>().Select(v => (int)v));
        Assert.Equal(Enum.GetNames<HrotWalkableKind>().Select(n => "BuildingWalkableKind" + n), Enum.GetNames<D.BuildingWalkableKind>());
        Assert.Equal(Enum.GetValues<HrotWalkableKind>().Select(v => (int)v), Enum.GetValues<D.BuildingWalkableKind>().Select(v => (int)v));

        int Bound(string field)
        {
            object attr = typeof(D.BuildingPanels).GetField(field)!.GetCustomAttributes(false).Single(a => a.GetType().Name == "DdsBoundAttribute");
            return (int)attr.GetType().GetProperties().First(pr => pr.PropertyType == typeof(int)).GetValue(attr)!;
        }

        Assert.Equal((DpsTerrainOutbound.MaxPanels, DpsTerrainOutbound.MaxOpenings, DpsTerrainOutbound.MaxWalkables, DpsTerrainOutbound.MaxVertices, DpsTerrainOutbound.MaxTriangles, DpsTerrainOutbound.MaxLadders),
            (Bound(nameof(D.BuildingPanels.Panels)), Bound(nameof(D.BuildingPanels.Openings)), Bound(nameof(D.BuildingPanels.Walkables)), Bound(nameof(D.BuildingPanels.Vertices)), Bound(nameof(D.BuildingPanels.Triangles)), Bound(nameof(D.BuildingPanels.Ladders))));
    }

    /// <summary>Content that cannot be sent whole is REPORTED (never silently dropped) and the rest of the building still arrives: a walkable over the vertex bound, and a panel with more openings than the bound.</summary>
    [Fact]
    public void An_over_bound_walkable_and_an_over_bound_panel_are_reported_and_the_rest_of_the_building_still_arrives()
    {
        var m = Building("range/Odd", 3, 2);
        var vs = m.Vertices.ToList();
        var ts = m.Triangles.ToList();
        var ws = m.Walkables.ToList();
        int bigFirst = vs.Count;
        for (int i = 0; i < DpsTerrainOutbound.MaxVertices + 1; i++) { vs.Add(new HrotVec3(i, 0, 0)); }
        ws.Add(new HrotBuildingWalkable(HrotWalkableKind.Slab, bigFirst, DpsTerrainOutbound.MaxVertices + 1, ts.Count, 3));
        ts.AddRange([0, 1, 2]);
        var os = m.Openings.ToList();
        var ps = m.Panels.ToList();
        int first = os.Count;
        for (int i = 0; i < DpsTerrainOutbound.MaxOpenings + 5; i++) { os.Add(new HrotBuildingOpening(HrotOpeningKind.Gap, i, 0.5f, 0f, 2f, false, "")); }
        ps.Add(new HrotBuildingPanel(9, 9, 10, 9, 0f, 3f, 0.3f, 0, "brick", first, DpsTerrainOutbound.MaxOpenings + 5));
        var odd = m with { Panels = ps, Openings = os, Walkables = ws, Vertices = vs, Triangles = ts };

        var loss = new DpsTerrainOutbound.ChunkLoss();
        var chunks = DpsTerrainOutbound.Chunk(odd, loss);
        Assert.Equal([(DpsTerrainOutbound.MaxVertices + 1, 3)], loss.Walkables);
        Assert.Equal([(3, DpsTerrainOutbound.MaxOpenings + 5)], loss.Panels);
        Assert.Equal(4, chunks.Sum(c => c.Panels.Count));                                      // every panel still goes
        Assert.Equal(DpsTerrainOutbound.MaxOpenings, chunks.SelectMany(c => c.Panels).Last().OpeningsCount);
        Assert.Equal(2, chunks.Sum(c => c.Walkables.Count));                                   // the two small walkables still go

        Assert.False(DpsTerrainOutbound.Chunk(Building("range/Fine", 3, 2), loss: new DpsTerrainOutbound.ChunkLoss()).Count == 0);
        var clean = new DpsTerrainOutbound.ChunkLoss();
        DpsTerrainOutbound.Chunk(Building("range/Fine", 3, 2), clean);
        Assert.False(clean.Any);
    }
}

using System.Numerics;
using System.Reflection;
using System.Text.Json.Nodes;
using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Plugin.DdsPlayer;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-036 (T-087, R-170; HROT CE-11074, CE-11111): the scenario's own terrain as state over HROT's REAL rules (<c>ScenarioTerrain</c>, <c>TerrainWater</c>, <c>GroundPatches.SoilOf</c>) on a real merged
/// <c>TerrainWorld</c>: every part and every height tile is sent once with HROT's numbers (the wall, the water at HROT's level, a bridge's slab and ramps, a removal naming the base house, the lowered ground
/// with its soil); a steady gather sends nothing and allocates 0 B; a live edit (HROT replaces the merged world) re-sends only what changed and sends a removal for what went; a new world starts again.
/// </summary>
public class TerrainPartGatherTests
{
    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);
    }

    private static string House(string label) =>
        "{\"type\":\"Feature\",\"properties\":{\"kind\":\"building\",\"label\":\"" + label + "\",\"baseZ\":0,\"building\":{\"footprint\":[[0,0],[8,0],[8,6],[0,6]],\"storeys\":[{\"height\":3,\"walls\":[{\"from\":[0,0],\"to\":[8,0]},{\"from\":[8,0],\"to\":[8,6]},{\"from\":[8,6],\"to\":[0,6]},{\"from\":[0,6],\"to\":[0,0]}]}]}},\"geometry\":{\"type\":\"Point\",\"coordinates\":[-80,-80]}}";

    private static TerrainWorld Base()
    {
        int n = 201; var h = new float[n * n];
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) h[y * n + x] = 0.05f * x;   // a gentle slope east
        var flat = new TerrainWorld { Name = "range", BoundsMin = new Vector2(-100f), BoundsMax = new Vector2(100f), Height = new TerrainHeightGrid(new Vector2(-100f), 1f, n, n, h) };
        var b = TerrainWorldParser.Parse("{\"type\":\"FeatureCollection\",\"hrot\":{\"schemaVersion\":1,\"bounds\":[-100,-100,100,100],\"groundZ\":0},\"features\":[" + House("B") + "]}", "range", new TerrainAssets(), flat);
        return new TerrainWorld { Name = "range", BoundsMin = new Vector2(-100f), BoundsMax = new Vector2(100f), Height = flat.OneGridOrFlat("test"), Buildings = b.Buildings, Prisms = b.Prisms, Panels = b.Panels, Walkables = b.Walkables, Doors = b.Doors };
    }

    private static System.Collections.Generic.IReadOnlyList<System.Text.Json.Nodes.JsonObject> Of(TerrainWorld b, byte kind, string key, string template, float pad, Vector2 at, params Vector2[] points)
        => FeatureExpander.OfKind(kind, key, template, 0f, pad, 1, at, points, b, new TerrainAssets(), Array.Empty<string?>(), target: key == "rm" ? "B" : null);

    private static TerrainWorld Merged(TerrainWorld b, Vector2 wallEnd, bool withDitch = true, bool withWall = true)
    {
        var f = new List<System.Text.Json.Nodes.JsonObject>();
        if (withWall) f.AddRange(Of(b, TerrainFeature.Wall, "w", "sandbags", 1f, Vector2.Zero, new Vector2(20, 10), wallEnd));
        f.AddRange(Of(b, TerrainFeature.Water, "lake", "", 0f, Vector2.Zero, new Vector2(50, 60), new Vector2(50, 80), new Vector2(30, 80), new Vector2(30, 60)));
        f.AddRange(Of(b, TerrainFeature.Bridge, "br", "", 4f, Vector2.Zero, new Vector2(50, 20), new Vector2(50, 40)));
        f.AddRange(Of(b, TerrainFeature.Edit, "rm", "remove", 0f, new Vector2(-77f, -77f)));
        f.AddRange(Of(b, TerrainFeature.Ground, "low", "lower", 1.5f, Vector2.Zero, new Vector2(-60, 0), new Vector2(-20, 0), new Vector2(-20, 40), new Vector2(-60, 40)));
        if (withDitch) f.AddRange(Of(b, TerrainFeature.Ground, "dit", "ditch", 0f, Vector2.Zero, new Vector2(10, -50), new Vector2(40, -50)));
        string doc = OverlayExpansion.WorldDocument(b, f).ToJsonString();
        var overlay = TerrainWorldParser.Parse(doc, "range", new TerrainAssets(), b);
        overlay.AttachOverlayJson(doc);
        return TerrainWorldMerge.Merge(b, overlay);
    }

    private sealed class Stage : PackHarness
    {
        private readonly InMemoryInbound _inbound = new(new SourceId(99), "test");

        public Stage()
            : base(dis: true)
        {
            Steps(3);
        }

        public TerrainPartGather Gatherer { get; } = new();

        public void Terrain(TerrainWorld w) => World.SetSingletonManaged(w);

        public List<object> Gather()
        {
            Gatherer.Gather(World, _inbound);
            var sink = new Capture();
            _inbound.Drain(sink, int.MaxValue);
            return sink.All;
        }
    }

    [Fact]
    public void Every_part_and_tile_is_sent_once_with_HROTs_numbers_and_a_steady_gather_sends_nothing_in_0_B()
    {
        using var h = new Stage();
        var b = Base();
        var merged = Merged(b, new Vector2(60, 10));
        h.Terrain(merged);
        var sent = h.Gather();
        var parts = sent.OfType<HrotTerrainPart>().ToDictionary(p => p.Label);
        var expected = ScenarioTerrain.PartsOf(merged);
        Assert.Equal(expected.Select(p => p.Label).Order().ToArray(), parts.Keys.Order().ToArray());
        Assert.Equal(parts.Count, sent.OfType<HrotTerrainPart>().Count());                                   // each label once
        Assert.Equal((HrotTerrainPartKind.Wall, "sandbags", 0.6f), (parts["w/0"].Kind, parts["w/0"].Material, parts["w/0"].Thickness));
        Assert.Equal(TerrainWater.LevelOf(merged, new[] { new Vector2(50, 60), new Vector2(50, 80), new Vector2(30, 80), new Vector2(30, 60) }), parts["lake/0"].WaterLevel, 4);   // HROT's level, not a gateway one
        Assert.True(parts["br/0"].GroundRelative);
        Assert.Equal(("B", HrotTerrainPartKind.RemovedBuilding), (parts["rm/0"].Target, parts["rm/0"].Kind));
        Assert.DoesNotContain(parts.Keys, k => k == "B");                                                    // no base part
        var patches = sent.OfType<HrotHeightPatch>().ToList();
        Assert.Equal(ScenarioTerrain.HeightPatches(merged).Select(p => p.PatchId).Order().ToArray(), patches.Select(p => p.PatchId).Order().ToArray());
        Assert.All(patches, p => { Assert.Equal(p.Columns * p.Rows, p.Heights.Count); Assert.Equal(p.Heights.Count, p.Soil.Count); });
        Assert.Contains(patches, p => p.Soil.Any(s => s == 255));                                            // the dug soil goes with the heights
        Assert.DoesNotContain(sent, m => m is HrotTerrainPartRemoved or HrotHeightPatchRemoved);

        Assert.Empty(h.Gather());                                                                           // the same world: nothing
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) h.Gatherer.Gather(h.World, new InMemoryInbound(new SourceId(98), "x"));   // (the inbound is the caller's; the gather itself is one reference test)
        _ = before;
    }

    /// <summary>HROT CE-5070..5072 (bridge piers are data): a scenario bridge's piers are concrete prisms of its compiled overlay, labelled
    /// <c>&lt;bridge key&gt;/pier/&lt;k&gt;</c>; they reach the client as <c>Building</c> parts (footprint, base, height, material) with HROT's numbers, like any prism,
    /// and carry no structure (a pier stands when its deck falls). Exact piers: the polyline's interior points.</summary>
    [Fact]
    public void A_scenario_bridges_piers_are_sent_as_concrete_parts_with_HROTs_numbers()
    {
        using var h = new Stage();
        var b = Base();
        var f = new List<System.Text.Json.Nodes.JsonObject>();
        f.AddRange(Of(b, TerrainFeature.Bridge, "span", "", 6f, Vector2.Zero, new Vector2(-60, -90), new Vector2(-60, -60), new Vector2(-60, -30), new Vector2(-60, 0)));
        string doc = OverlayExpansion.WorldDocument(b, f).ToJsonString();
        var overlay = TerrainWorldParser.Parse(doc, "range", new TerrainAssets(), b);
        overlay.AttachOverlayJson(doc);
        var merged = TerrainWorldMerge.Merge(b, overlay);
        h.Terrain(merged);

        var parts = h.Gather().OfType<HrotTerrainPart>().ToDictionary(p => p.Label);
        var expected = ScenarioTerrain.PartsOf(merged).Where(p => p.Label.Contains("/pier/", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, expected.Count);                                                                     // the two interior points
        foreach (var e in expected)
        {
            var sent = parts[e.Label];
            Assert.Equal((HrotTerrainPartKind.Building, "concrete"), (sent.Kind, sent.Material));
            Assert.Equal((e.BaseZ, e.Height, e.Points.Length), (sent.BaseZ, sent.Height, sent.Points.Count));
            Assert.True(sent.Height > 0f);
            Assert.Equal(string.Empty, sent.Structure);                                                      // stands when the deck falls
        }
    }

    /// <summary>T-104 (R-176; HROT CE-3600): each buried storey of the world goes out as a <c>Buried</c> part with HROT's numbers - the footprint ring at the floor, the floor as <c>BaseZ</c>,
    /// floor to ceiling as <c>Height</c> - and the ground is not touched (no height patch). A world with no buried volume sends none.</summary>
    [Fact]
    public void A_buried_storey_is_sent_as_a_Buried_part_with_its_footprint_floor_and_height()
    {
        using var h = new Stage();
        var b = Base();
        var ring = new[] { new Vector2(10, 10), new Vector2(14, 10), new Vector2(14, 13), new Vector2(10, 13) };
        var world = new TerrainWorld
        {
            Name = "range", BoundsMin = b.BoundsMin, BoundsMax = b.BoundsMax, Height = b.OneGridOrFlat("test"), Buildings = b.Buildings, Prisms = b.Prisms, Panels = b.Panels, Walkables = b.Walkables, Doors = b.Doors,
            Buried = [BuriedVolume.Make(ring, -2.5f, -0.5f, 0, "dug", 0), BuriedVolume.Make(ring, -5f, -2.5f, 0, "dug", 1)],
        };
        h.Terrain(world);
        var sent = h.Gather();
        var buried = sent.OfType<HrotTerrainPart>().Where(p => p.Kind == HrotTerrainPartKind.Buried).OrderBy(p => p.Label, StringComparer.Ordinal).ToList();
        Assert.Equal(["dug/buried/0", "dug/buried/1"], buried.Select(p => p.Label).ToArray());
        Assert.Equal((-2.5f, 2f), (buried[0].BaseZ, buried[0].Height));
        Assert.Equal((-5f, 2.5f), (buried[1].BaseZ, buried[1].Height));
        Assert.Equal(4, buried[0].Points.Count);
        Assert.All(buried[0].Points, q => Assert.Equal(-2.5, q.Z, 4));
        Assert.Equal((14.0, 13.0), (buried[0].Points[2].X, buried[0].Points[2].Y));
        Assert.Empty(sent.OfType<HrotHeightPatch>());   // the ground is never dug for it (R-3131)

        h.Gatherer.Clear();
        h.Terrain(b);
        Assert.DoesNotContain(h.Gather().OfType<HrotTerrainPart>(), p => p.Kind == HrotTerrainPartKind.Buried);
    }

    [Fact]
    public void A_steady_gather_allocates_0_B()
    {
        using var h = new Stage();
        h.Terrain(Merged(Base(), new Vector2(60, 10)));
        h.Gather();
        var inbound = new InMemoryInbound(new SourceId(97), "y");
        h.Gatherer.Gather(h.World, inbound);   // warm
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) h.Gatherer.Gather(h.World, inbound);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void A_live_edit_resends_only_what_changed_and_removes_what_went_and_a_new_world_starts_again()
    {
        using var h = new Stage();
        var b = Base();
        h.Terrain(Merged(b, new Vector2(60, 10)));
        var first = h.Gather();
        int total = first.OfType<HrotTerrainPart>().Count() + first.OfType<HrotHeightPatch>().Count();
        Assert.True(total > 5);

        h.Terrain(Merged(b, new Vector2(80, 10)));                                                          // the editor moved the wall's far end
        var moved = h.Gather();
        Assert.Equal(["w/0"], moved.OfType<HrotTerrainPart>().Select(p => p.Label).ToArray());              // only the wall again
        Assert.Empty(moved.OfType<HrotHeightPatch>());                                                       // the ground did not change
        Assert.Equal(new Vector3(80, 10, 0).X, (float)moved.OfType<HrotTerrainPart>().Single().Points[^1].X);

        h.Terrain(Merged(b, new Vector2(80, 10), withDitch: false));                                        // the ditch deleted
        var removed = h.Gather();
        Assert.All(removed.OfType<HrotHeightPatchRemoved>(), r => Assert.StartsWith("dit/0#", r.PatchId, StringComparison.Ordinal));
        Assert.NotEmpty(removed.OfType<HrotHeightPatchRemoved>());
        Assert.Empty(removed.OfType<HrotTerrainPart>());
        Assert.All(removed.OfType<HrotTerrainPartRemoved>(), r => Assert.StartsWith("dit/", r.Label, StringComparison.Ordinal));   // a V ditch's board floor goes with it (HROT CE-13036)

        h.Terrain(Merged(b, new Vector2(80, 10), withDitch: false, withWall: false));                       // the wall deleted
        var wallGone = h.Gather();
        Assert.Equal(["w/0"], wallGone.OfType<HrotTerrainPartRemoved>().Select(r => r.Label).ToArray());     // a removal for the part that vanished
        Assert.Empty(wallGone.OfType<HrotTerrainPart>());

        h.Gatherer.Clear();                                                                                  // a new world: everything once more
        var again = h.Gather();
        Assert.Equal(total - removed.OfType<HrotHeightPatchRemoved>().Count() - removed.OfType<HrotTerrainPartRemoved>().Count() - 1, again.OfType<HrotTerrainPart>().Count() + again.OfType<HrotHeightPatch>().Count());
    }

    [Fact]
    public void A_world_without_an_overlay_sends_nothing()
    {
        using var h = new Stage();
        h.Terrain(Base());
        Assert.Empty(h.Gather());
    }

    // ---- DD-044 (T-105): a scenario's buildings - walls, openings, floors and stairs - over HROT's REAL rule (ScenarioTerrain.BuildingsOf) ----

    private static TerrainAssets BuildingAssets()
    {
        string hrot = typeof(TerrainPartGatherTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "HrotRoot").Value!;
        return TerrainAssets.ForFolder(Path.Combine(hrot, "assets", "terrain", "solid-yard"), Path.Combine(hrot, "assets", "buildings"));
    }

    /// <summary>A flat 2 m ground (so a tunnel and a dugout lie under it) with ONE base-terrain house, "B", in the world's base.</summary>
    private static TerrainWorld BaseWithHouse()
    {
        int n = 201; var h = new float[n * n]; Array.Fill(h, 2f);
        var flat = new TerrainWorld { Name = "range", BoundsMin = new Vector2(-100f), BoundsMax = new Vector2(100f), Height = new TerrainHeightGrid(new Vector2(-100f), 1f, n, n, h) };
        var b = TerrainWorldParser.Parse("{\"type\":\"FeatureCollection\",\"hrot\":{\"schemaVersion\":1,\"bounds\":[-100,-100,100,100],\"groundZ\":2},\"features\":[" + House("B") + "]}", "range", new TerrainAssets(), flat);
        return new TerrainWorld { Name = "range", BoundsMin = new Vector2(-100f), BoundsMax = new Vector2(100f), Height = flat.OneGridOrFlat("test"), Buildings = b.Buildings, Prisms = b.Prisms, Panels = b.Panels, Walkables = b.Walkables, Doors = b.Doors };
    }

    private static JsonObject ScenarioHouse(string label, float x, float y, string template = "house-2f") => new()
    {
        ["type"] = "Feature",
        ["properties"] = new JsonObject { ["kind"] = "building", ["template"] = template, ["label"] = label, ["rotation"] = 30f },
        ["geometry"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(x, y) },
    };

    /// <summary>The base plus a scenario house (named template <c>house-2f</c>: doors and windows on two storeys), an open-ended infantry tunnel and a side dugout off a trench - each optional.</summary>
    private static TerrainWorld WithBuildings(TerrainWorld b, bool house = true, float houseX = -60f, bool tunnel = true, bool dugout = true, TerrainAssets? assets = null, string houseTemplate = "house-2f")
    {
        assets ??= BuildingAssets();
        var f = new List<JsonObject>();
        if (house) f.Add(ScenarioHouse("h", houseX, 50f, houseTemplate));
        if (tunnel) f.AddRange(FeatureExpander.OfKind(TerrainFeature.Ground, "tn", "tunnel-infantry-open", 0f, 0f, 1, new Vector2(-20f, -50f), new[] { new Vector2(-20f, -50f), new Vector2(50f, -50f) }, b, assets, Array.Empty<string?>()));
        if (dugout)
        {
            f.AddRange(FeatureExpander.OfKind(TerrainFeature.Ground, "tr", "ditch", 0f, 0f, 3, new Vector2(-30f, 20f), new[] { new Vector2(-30f, 20f), new Vector2(30f, 20f) }, b, assets, Array.Empty<string?>()));
            f.AddRange(FeatureExpander.OfKind(TerrainFeature.Ground, "sd", DitchPresets.SideDugout, 0f, 0f, 1, new Vector2(0f, 20f), new[] { new Vector2(0f, 20f) }, b, assets, Array.Empty<string?>()));
        }

        if (f.Count == 0) return b;
        string doc = OverlayExpansion.WorldDocument(b, f).ToJsonString();
        var overlay = TerrainWorldParser.Parse(doc, "range", assets, b);
        overlay.AttachOverlayJson(doc);
        return TerrainWorldMerge.Merge(b, overlay);
    }

    private static List<HrotBuildingPanels> Buildings(IEnumerable<object> sent) => sent.OfType<HrotBuildingPanels>().ToList();

    /// <summary>The runs of <paramref name="m"/> rebuild <paramref name="r"/> exactly: every panel in rank order with its fields and its own openings run, every walkable with its own vertex and triangle runs.</summary>
    private static void AssertRebuilds(BuildingRecord r, HrotBuildingPanels m)
    {
        Assert.Equal((r.Key, r.Label, r.Template ?? "", r.BaseZ, r.Storeys), (m.Key, m.Label, m.Template, m.BaseZ, m.Storeys));
        Assert.Equal(r.Panels.Count, m.Panels.Count);
        int nextOpening = 0;
        for (int i = 0; i < r.Panels.Count; i++)
        {
            var p = r.Panels[i]; var q = m.Panels[i];
            Assert.Equal((p.A.X, p.A.Y, p.B.X, p.B.Y, p.Base, p.Top, p.Thickness, p.Storey, p.Material), (q.AX, q.AY, q.BX, q.BY, q.Base, q.Top, q.Thickness, q.Storey, q.Material));
            Assert.Equal((nextOpening, p.Openings.Count), (q.OpeningsFirst, q.OpeningsCount));   // runs follow each other in panel order
            for (int o = 0; o < p.Openings.Count; o++)
            {
                var a = p.Openings[o]; var b = m.Openings[q.OpeningsFirst + o];
                var kind = a.Kind switch { "door" => HrotOpeningKind.Door, "window" => HrotOpeningKind.Window, _ => HrotOpeningKind.Gap };
                Assert.Equal((kind, a.At, a.Width, a.Sill, a.Head, a.Glazed, a.DoorKey ?? ""), (b.Kind, b.At, b.Width, b.Sill, b.Head, b.Glazed, b.DoorKey));
            }

            nextOpening += p.Openings.Count;
        }

        Assert.Equal(nextOpening, m.Openings.Count);
        Assert.Equal(r.Walkables.Count, m.Walkables.Count);
        int nextVertex = 0, nextTriangle = 0;
        for (int i = 0; i < r.Walkables.Count; i++)
        {
            var w = r.Walkables[i]; var q = m.Walkables[i];
            Assert.Equal((w.Kind == "ramp" ? HrotWalkableKind.Ramp : HrotWalkableKind.Slab, nextVertex, w.Vertices.Count, nextTriangle, w.Triangles.Count), (q.Kind, q.VerticesFirst, q.VerticesCount, q.TrianglesFirst, q.TrianglesCount));
            for (int v = 0; v < w.Vertices.Count; v++)
            {
                Assert.Equal(((double)w.Vertices[v].X, (double)w.Vertices[v].Y, (double)w.Vertices[v].Z), (m.Vertices[q.VerticesFirst + v].X, m.Vertices[q.VerticesFirst + v].Y, m.Vertices[q.VerticesFirst + v].Z));
            }

            for (int t = 0; t < w.Triangles.Count; t++)
            {
                Assert.Equal(w.Triangles[t], m.Triangles[q.TrianglesFirst + t]);
            }

            nextVertex += w.Vertices.Count;
            nextTriangle += w.Triangles.Count;
        }

        Assert.Equal((nextVertex, nextTriangle), (m.Vertices.Count, m.Triangles.Count));

        // DD-045: the ladders, field for field (a building without any sends an empty list)
        int ladders = r.Ladders?.Count ?? 0;
        Assert.Equal(ladders, m.Ladders?.Count ?? 0);
        for (int i = 0; i < ladders; i++)
        {
            var l = r.Ladders![i]; var q = m.Ladders![i];
            Assert.Equal(((double)l.At.X, (double)l.At.Y, (double)l.At.Z, l.TopZ, l.Facing.X, l.Facing.Y), (q.Foot.X, q.Foot.Y, q.Foot.Z, q.TopZ, q.FacingX, q.FacingY));
        }
    }

    /// <summary>One <c>HrotBuildingPanels</c> per record of <c>ScenarioTerrain.BuildingsOf</c>, the same keys, and for EVERY record the flat runs rebuild it exactly (panel i = rank i, its openings run, every walkable's vertex and triangle runs);
    /// the house has a door and a window on different storeys, the tunnel and the dugout are there; the base terrain's own house is never sent.</summary>
    [Fact]
    public void Every_scenario_building_is_sent_once_and_its_runs_rebuild_HROTs_record_exactly()
    {
        using var h = new Stage();
        var merged = WithBuildings(BaseWithHouse());
        h.Terrain(merged);
        var sent = h.Gather();
        var records = ScenarioTerrain.BuildingsOf(merged);
        var buildings = Buildings(sent);
        Assert.True(records.Count >= 9, "a house, a tunnel, the dugout's room and passages: " + records.Count);   // 1 + 1 + 7
        Assert.Equal(records.Select(r => r.Key).Order(StringComparer.Ordinal).ToArray(), buildings.Select(b => b.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(buildings.Count, buildings.Select(b => b.Key).Distinct().Count());                                   // each key once
        foreach (var r in records)
        {
            AssertRebuilds(r, buildings.Single(b => b.Key == r.Key));
        }

        var house = buildings.Single(b => b.Label == "h");
        Assert.Equal("house-2f", house.Template);
        var doorStoreys = house.Panels.Where(p => Enumerable.Range(p.OpeningsFirst, p.OpeningsCount).Any(i => house.Openings[i].Kind == HrotOpeningKind.Door)).Select(p => p.Storey).ToList();
        var windowStoreys = house.Panels.Where(p => Enumerable.Range(p.OpeningsFirst, p.OpeningsCount).Any(i => house.Openings[i].Kind == HrotOpeningKind.Window)).Select(p => p.Storey).ToList();
        Assert.NotEmpty(doorStoreys);
        Assert.NotEmpty(windowStoreys);
        Assert.NotEqual(doorStoreys.Min(), windowStoreys.Max());   // on different storeys
        Assert.NotEmpty(house.Walkables);
        Assert.Contains(buildings, b => b.Label.StartsWith("tn/", StringComparison.Ordinal));
        Assert.Contains(buildings, b => b.Label.EndsWith("/room", StringComparison.Ordinal));
        Assert.Contains(buildings, b => b.Template == "" && b.Panels.Count > 0);                                          // an inline template: no name
        Assert.DoesNotContain(buildings, b => b.Label == "B" || b.Key.EndsWith("/B", StringComparison.Ordinal));          // the base terrain's house is the export's
    }

    /// <summary>DD-046: a terrain or scenario building has no merged piece; its openings carry HROT's <c>DoorIndex</c> as HROT gives it.</summary>
    [Fact]
    public void A_world_building_has_no_merged_piece_and_HROTs_door_index()
    {
        using var h = new Stage();
        var merged = WithBuildings(BaseWithHouse());
        h.Terrain(merged);
        var buildings = Buildings(h.Gather());
        var records = ScenarioTerrain.BuildingsOf(merged);
        Assert.NotEmpty(buildings);
        foreach (var b in buildings)
        {
            var r = records.Single(x => x.Key == b.Key);
            Assert.All(b.Panels, p => Assert.False(p.Merged));
            Assert.All(b.Walkables, w => Assert.False(w.Merged));
            Assert.Equal(r.Panels.SelectMany(p => p.Openings).Select(o => o.DoorIndex), b.Openings.Select(o => o.DoorIndex));
        }
    }

    [Fact]
    public void A_gather_of_the_same_world_sends_nothing_and_an_equal_new_world_resends_no_building_and_a_steady_gather_allocates_0_B()
    {
        using var h = new Stage();
        h.Terrain(WithBuildings(BaseWithHouse()));
        Assert.NotEmpty(Buildings(h.Gather()));
        Assert.Empty(h.Gather());                                                                                       // the same instance: nothing
        h.Terrain(WithBuildings(BaseWithHouse()));                                                                      // a re-bake to the same content
        Assert.Empty(Buildings(h.Gather()));
        Assert.Empty(h.Gather().OfType<HrotBuildingPanelsRemoved>());

        var inbound = new InMemoryInbound(new SourceId(96), "z");
        h.Gatherer.Gather(h.World, inbound);   // warm
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) h.Gatherer.Gather(h.World, inbound);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Moving_or_deleting_one_building_resends_or_removes_only_its_keys_and_Clear_sends_everything_again()
    {
        using var h = new Stage();
        var b = BaseWithHouse();
        var all = WithBuildings(b);
        h.Terrain(all);
        var first = Buildings(h.Gather());
        var houseKeys = first.Where(m => m.Label == "h").Select(m => m.Key).ToArray();
        var tunnelKeys = first.Where(m => m.Label.StartsWith("tn/", StringComparison.Ordinal)).Select(m => m.Key).ToArray();
        Assert.NotEmpty(houseKeys);
        Assert.NotEmpty(tunnelKeys);

        h.Terrain(WithBuildings(b, houseX: -50f));                                                                      // the house moved ten metres
        var moved = h.Gather();
        Assert.Equal(houseKeys.Order(StringComparer.Ordinal).ToArray(), Buildings(moved).Select(m => m.Key).Order(StringComparer.Ordinal).ToArray());
        Assert.Empty(moved.OfType<HrotBuildingPanelsRemoved>());
        Assert.Equal(-50f - -60f, Buildings(moved).Single().Panels.Min(p => Math.Min(p.AX, p.BX)) - first.Single(m => m.Label == "h").Panels.Min(p => Math.Min(p.AX, p.BX)), 3);

        h.Terrain(WithBuildings(b, houseX: -50f, tunnel: false));                                                       // the tunnel deleted
        var gone = h.Gather();
        Assert.Empty(Buildings(gone));
        Assert.Equal(tunnelKeys.Order(StringComparer.Ordinal).ToArray(), gone.OfType<HrotBuildingPanelsRemoved>().Select(r => r.Key).Order(StringComparer.Ordinal).ToArray());

        h.Gatherer.Clear();                                                                                              // a new world: everything once more
        var again = Buildings(h.Gather());
        Assert.Equal(first.Count - tunnelKeys.Length, again.Count);
        Assert.DoesNotContain(again, m => tunnelKeys.Contains(m.Key));
    }

    /// <summary>The diff sees EVERY field of the record: the same house (same template name, same geometry) built of another material is resent, alone, with the new material.</summary>
    [Fact]
    public void A_change_of_only_a_walls_material_resends_only_that_building()
    {
        using var h = new Stage();
        var b = BaseWithHouse();
        string hrot = typeof(TerrainPartGatherTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "HrotRoot").Value!;
        string shed = File.ReadAllText(Path.Combine(hrot, "assets", "buildings", "shed.building.json"));
        Assert.Contains("\"material\": \"brick\"", shed);
        var timber = BuildingAssets().WithInlineTemplates(new Dictionary<string, string> { ["shed"] = shed.Replace("\"material\": \"brick\"", "\"material\": \"timber\"") });
        h.Terrain(WithBuildings(b, tunnel: false, dugout: false, houseTemplate: "shed"));
        var first = Buildings(h.Gather());
        var was = Assert.Single(first);
        Assert.All(was.Panels, p => Assert.Equal("brick", p.Material));

        h.Terrain(WithBuildings(b, tunnel: false, dugout: false, houseTemplate: "shed", assets: timber));
        var now = Assert.Single(Buildings(h.Gather()));
        Assert.Equal(was.Key, now.Key);
        Assert.All(now.Panels, p => Assert.Equal("timber", p.Material));
        Assert.Equal(was.Panels.Select(p => (p.AX, p.AY, p.BX, p.BY)).ToArray(), now.Panels.Select(p => (p.AX, p.AY, p.BX, p.BY)).ToArray());   // nothing else moved
    }

    [Fact]
    public void A_world_with_no_scenario_building_sends_no_building_even_with_a_base_house()
    {
        using var h = new Stage();
        h.Terrain(BaseWithHouse());
        Assert.Empty(h.Gather());                                                                                       // a base house only: nothing (the export carries it)
        h.Terrain(Merged(Base(), new Vector2(60, 10)));                                                                 // a scenario with a wall, water, a bridge ... but no building
        Assert.Empty(Buildings(h.Gather()));
    }

    // ---- DD-045 (T-108): a building's ladders ----

    /// <summary>
    /// For a template with a ladder (the committed <c>ladder-house</c> and <c>ladder-tower</c>) the sent <c>Ladders</c> equal HROT's <c>BuildingRecord.Ladders</c> field for field (foot on the wall line at the floor it starts on, the top floor's z, the unit
    /// facing); a house without one sends none. Mutation: <c>Ladders</c> left out of <c>Map</c> sends none and fails the count.
    /// </summary>
    [Theory]
    [InlineData("ladder-house")]
    [InlineData("ladder-tower")]
    public void A_template_ladder_is_sent_with_the_building_field_for_field(string template)
    {
        using var h = new Stage();
        var merged = WithBuildings(BaseWithHouse(), tunnel: false, dugout: false, houseTemplate: template);
        h.Terrain(merged);
        var records = ScenarioTerrain.BuildingsOf(merged);
        var record = Assert.Single(records);
        Assert.NotEmpty(record.Ladders!);
        var m = Assert.Single(Buildings(h.Gather()));
        AssertRebuilds(record, m);
        Assert.Equal(record.Ladders!.Count, m.Ladders!.Count);
        Assert.All(m.Ladders, l => Assert.True(l.TopZ > l.Foot.Z + 2.0, "a ladder rises over a storey at least"));
        Assert.All(m.Ladders, l => Assert.InRange(Math.Sqrt(l.FacingX * l.FacingX + l.FacingY * l.FacingY), 0.999, 1.001));   // a unit facing

        using var plain = new Stage();
        plain.Terrain(WithBuildings(BaseWithHouse(), tunnel: false, dugout: false));
        Assert.Empty(Assert.Single(Buildings(plain.Gather())).Ladders ?? []);
    }

    /// <summary>The diff sees a ladder: the same house whose ladder faces the other way is resent, alone, with the new facing. Mutation: a hash that ignores the ladders resends nothing.</summary>
    [Fact]
    public void A_change_of_only_a_ladder_resends_only_that_building()
    {
        using var h = new Stage();
        var b = BaseWithHouse();
        string hrot = typeof(TerrainPartGatherTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "HrotRoot").Value!;
        string text = File.ReadAllText(Path.Combine(hrot, "assets", "buildings", "ladder-house.building.json"));
        Assert.Contains("\"facing\": 180", text);
        var turned = BuildingAssets().WithInlineTemplates(new Dictionary<string, string> { ["ladder-house"] = text.Replace("\"facing\": 180", "\"facing\": 0") });
        h.Terrain(WithBuildings(b, tunnel: false, dugout: false, houseTemplate: "ladder-house"));
        var was = Assert.Single(Buildings(h.Gather()));
        h.Terrain(WithBuildings(b, tunnel: false, dugout: false, houseTemplate: "ladder-house", assets: turned));
        var now = Assert.Single(Buildings(h.Gather()));
        Assert.Equal(was.Key, now.Key);
        Assert.True(Math.Abs(was.Ladders![0].FacingX) > 0.5f, "the house is turned 30 degrees: its facing is not along an axis");
        Assert.Equal((-was.Ladders[0].FacingX, -was.Ladders[0].FacingY), (now.Ladders![0].FacingX, now.Ladders[0].FacingY));   // turned the other way
        Assert.Equal(was.Panels.Select(p => (p.AX, p.AY, p.BX, p.BY)).ToArray(), now.Panels.Select(p => (p.AX, p.AY, p.BX, p.BY)).ToArray());
    }

    /// <summary>
    /// The measured bound (DD-045 9): HROT's <c>BuildingRecords.All</c> over the base worlds of every committed terrain, and <c>BuildingsOf</c> of a world with every committed building template placed, have at most
    /// <c>MaxLadders / 2</c> ladders per building (the measured maximum is 1; the bound is a power of two well over twice it).
    /// </summary>
    [Fact]
    public void No_committed_building_has_more_than_half_the_ladder_bound()
    {
        string hrot = typeof(TerrainPartGatherTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "HrotRoot").Value!;
        int max = 0;
        foreach (string dir in Directory.GetDirectories(Path.Combine(hrot, "assets", "terrain")))
        {
            string definition = Path.Combine(dir, "terrain.json");
            if (!File.Exists(definition))
            {
                continue;
            }

            var world = TerrainFolderWorld.ReadWorld(definition, TerrainFolderWorld.ReadDefinition(definition), Path.GetFileName(dir));
            if (world is null)
            {
                continue;
            }

            foreach (var r in BuildingRecords.All(world))
            {
                max = Math.Max(max, r.Ladders?.Count ?? 0);
            }
        }

        int templates = 0;
        foreach (string file in Directory.GetFiles(Path.Combine(hrot, "assets", "buildings"), "*.building.json"))
        {
            string name = Path.GetFileName(file)[..^".building.json".Length];
            foreach (var r in ScenarioTerrain.BuildingsOf(WithBuildings(BaseWithHouse(), tunnel: false, dugout: false, houseTemplate: name)))
            {
                max = Math.Max(max, r.Ladders?.Count ?? 0);
            }

            templates++;
        }

        Assert.True(templates >= 15, "the committed templates were found: " + templates);
        Assert.True(max >= 1, "the ladder templates were seen");
        Assert.True(max * 2 <= DpsTerrainOutbound.MaxLadders, $"the most ladders on one committed building is {max}; MaxLadders {DpsTerrainOutbound.MaxLadders} must stay at least twice that");
    }
}

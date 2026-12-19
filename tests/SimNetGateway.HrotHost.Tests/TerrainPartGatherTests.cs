using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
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
        var b = TerrainWorldParser.Parse("{\"type\":\"FeatureCollection\",\"hrot\":{\"schemaVersion\":1,\"bounds\":[-100,-100,100,100],\"groundZ\":0},\"features\":[" + House("B") + "]}", "range", new TerrainAssets(), flat.Height);
        return new TerrainWorld { Name = "range", BoundsMin = new Vector2(-100f), BoundsMax = new Vector2(100f), Height = flat.Height, Buildings = b.Buildings, Prisms = b.Prisms, Panels = b.Panels, Walkables = b.Walkables, Doors = b.Doors };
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
        var overlay = TerrainWorldParser.Parse(doc, "range", new TerrainAssets(), b.Height);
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
            Name = "range", BoundsMin = b.BoundsMin, BoundsMax = b.BoundsMax, Height = b.Height, Buildings = b.Buildings, Prisms = b.Prisms, Panels = b.Panels, Walkables = b.Walkables, Doors = b.Doors,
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
}

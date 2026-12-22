using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-036 (T-087, R-170): a scenario's own terrain as STATE. HROT states it (CE-11074): <c>ScenarioTerrain.PartsOf</c> (the expanded parts of the scenario's overlay, water at <c>TerrainWater.LevelOf</c>) and
/// <c>ScenarioTerrain.HeightPatches</c> (the reshaped ground as the merged grid's heights, with the dug soil of <c>GroundPatches.SoilOf</c>, CE-11111); this gather decides nothing about geometry, it only sends what
/// changed. Both rules read the merged <see cref="TerrainWorld"/> singleton, which is replaced when the overlay changes (a load, the editor's live re-bake), so a steady gather is ONE reference comparison and sends
/// nothing, 0 B. On a new world instance it asks the rules once and diffs by key: a part or tile never sent, or whose content hash moved, is sent; one that vanished is sent as removed. A world boundary
/// (<see cref="Clear"/>) starts again, so every part of the new world is sent once. No base part is ever sent: the rules know only the overlay. Main thread only.
/// DD-044 (T-105, R-177): the same trigger also asks <c>ScenarioTerrain.BuildingsOf</c> (the walls, openings, floors and stairs of the overlay's and the base's placed features' buildings, HROT's <c>BuildingRecord</c>) and
/// diffs them by key with a content hash: <see cref="HrotBuildingPanels"/> for a new or changed building, <see cref="HrotBuildingPanelsRemoved"/> for one that went. No second change detector.
/// </summary>
internal sealed class TerrainPartGather
{
    private TerrainWorld? _terrain;
    private readonly Dictionary<string, ulong> _parts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _patches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _buildings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>How many parts, patches and buildings were sent (not removals), for the tests and the counters.</summary>
    public int Sent { get; private set; }

    /// <summary>A world boundary: forget what was sent, so the next gather sends every part of the new world once.</summary>
    public void Clear()
    {
        _terrain = null;
        _parts.Clear();
        _patches.Clear();
        _buildings.Clear();
    }

    public void Gather(EntityRepository world, InMemoryInbound inbound)
    {
        if (!world.HasSingletonManaged<TerrainWorld>() || world.GetSingletonManaged<TerrainWorld>() is not { } terrain || ReferenceEquals(terrain, _terrain))
        {
            return;
        }

        _terrain = terrain;
        var parts = ScenarioTerrain.PartsOf(terrain);
        _seen.Clear();
        foreach (var p in parts)
        {
            _seen.Add(p.Label);
            ulong h = Hash(p);
            if (_parts.TryGetValue(p.Label, out ulong had) && had == h)
            {
                continue;
            }

            _parts[p.Label] = h;
            Sent++;
            inbound.Enqueue(Map(p));
        }

        foreach (string label in _parts.Keys.Where(k => !_seen.Contains(k)).ToList())
        {
            _parts.Remove(label);
            inbound.Enqueue(new HrotTerrainPartRemoved(label));
        }

        _seen.Clear();
        foreach (var patch in ScenarioTerrain.HeightPatches(terrain))
        {
            _seen.Add(patch.PatchId);
            ulong h = Hash(patch);
            if (_patches.TryGetValue(patch.PatchId, out ulong had) && had == h)
            {
                continue;
            }

            _patches[patch.PatchId] = h;
            Sent++;
            inbound.Enqueue(new HrotHeightPatch(patch.PatchId, patch.OriginX, patch.OriginY, patch.Cell, patch.Columns, patch.Rows, patch.Heights, patch.Soil));
        }

        foreach (string id in _patches.Keys.Where(k => !_seen.Contains(k)).ToList())
        {
            _patches.Remove(id);
            inbound.Enqueue(new HrotHeightPatchRemoved(id));
        }

        _seen.Clear();
        foreach (var b in ScenarioTerrain.BuildingsOf(terrain))
        {
            _seen.Add(b.Key);
            ulong h = Hash(b);
            if (_buildings.TryGetValue(b.Key, out ulong had) && had == h)
            {
                continue;
            }

            _buildings[b.Key] = h;
            Sent++;
            inbound.Enqueue(Map(b));
        }

        foreach (string key in _buildings.Keys.Where(k => !_seen.Contains(k)).ToList())
        {
            _buildings.Remove(key);
            inbound.Enqueue(new HrotBuildingPanelsRemoved(key));
        }
    }

    /// <summary>HROT's record as flat runs (DD-044 3.2): panels in rank order, their openings in panel order, the walkables' vertices and triangle indices one after the other.</summary>
    internal static HrotBuildingPanels Map(BuildingRecord b, bool layout = false)
    {
        var panels = new List<HrotBuildingPanel>(b.Panels.Count);
        var openings = new List<HrotBuildingOpening>();
        foreach (var p in b.Panels)
        {
            panels.Add(new HrotBuildingPanel(p.A.X, p.A.Y, p.B.X, p.B.Y, p.Base, p.Top, p.Thickness, p.Storey, p.Material ?? string.Empty, openings.Count, p.Openings.Count, p.Merged));
            foreach (var o in p.Openings)
            {
                openings.Add(new HrotBuildingOpening(OpeningKind(o.Kind), o.At, o.Width, o.Sill, o.Head, o.Glazed, layout ? string.Empty : o.DoorKey ?? string.Empty, o.DoorIndex));
            }
        }

        var walkables = new List<HrotBuildingWalkable>(b.Walkables.Count);
        var vertices = new List<HrotVec3>();
        var triangles = new List<int>();
        foreach (var w in b.Walkables)
        {
            walkables.Add(new HrotBuildingWalkable(w.Kind switch { "slab" => HrotWalkableKind.Slab, "ramp" => HrotWalkableKind.Ramp, _ => HrotWalkableKind.Unknown }, vertices.Count, w.Vertices.Count, triangles.Count, w.Triangles.Count, w.Merged));
            foreach (var v in w.Vertices)
            {
                vertices.Add(new HrotVec3(v.X, v.Y, v.Z));
            }

            foreach (int t in w.Triangles)
            {
                triangles.Add(t);
            }
        }

        // DD-045: the building's ladders (CE-3725), field for field; none for a wall line or a building without any
        var ladders = new List<HrotBuildingLadder>(b.Ladders?.Count ?? 0);
        if (b.Ladders is not null)
        {
            foreach (var l in b.Ladders)
            {
                ladders.Add(new HrotBuildingLadder(new HrotVec3(l.At.X, l.At.Y, l.At.Z), l.TopZ, l.Facing.X, l.Facing.Y));
            }
        }

        return new HrotBuildingPanels(b.Key, b.Label ?? string.Empty, b.Template ?? string.Empty, b.BaseZ, b.Storeys, panels, openings, walkables, vertices, triangles, ladders);
    }

    private static HrotOpeningKind OpeningKind(string? kind) => kind switch { "door" => HrotOpeningKind.Door, "window" => HrotOpeningKind.Window, "gap" => HrotOpeningKind.Gap, _ => HrotOpeningKind.Unknown };

    internal static ulong Hash(BuildingRecord b)
    {
        ulong h = 14695981039346656037UL;
        void Mix(long v) { h = (h ^ (ulong)v) * 1099511628211UL; }
        void MixF(float f) => Mix(BitConverter.SingleToInt32Bits(f));
        void MixS(string? s) { if (s != null) { foreach (char c in s) { Mix(c); } } Mix(-1); }
        MixS(b.Key); MixS(b.Label); MixS(b.Template); MixF(b.BaseZ); Mix(b.Storeys); Mix(b.Panels.Count);
        foreach (var p in b.Panels)
        {
            MixF(p.A.X); MixF(p.A.Y); MixF(p.B.X); MixF(p.B.Y); MixF(p.Base); MixF(p.Top); MixF(p.Thickness); Mix(p.Storey); MixS(p.Material); Mix(p.Openings.Count); Mix(p.Merged ? 1 : 0);
            foreach (var o in p.Openings) { MixS(o.Kind); MixF(o.At); MixF(o.Width); MixF(o.Sill); MixF(o.Head); Mix(o.Glazed ? 1 : 0); MixS(o.DoorKey); Mix(o.DoorIndex); }
        }

        Mix(b.Walkables.Count);
        foreach (var w in b.Walkables)
        {
            MixS(w.Kind); Mix(w.Vertices.Count); Mix(w.Triangles.Count); Mix(w.Merged ? 1 : 0);
            foreach (var v in w.Vertices) { MixF(v.X); MixF(v.Y); MixF(v.Z); }
            foreach (int t in w.Triangles) { Mix(t); }
        }

        if (b.Ladders is not null)   // DD-045
        {
            Mix(b.Ladders.Count);
            foreach (var l in b.Ladders) { MixF(l.At.X); MixF(l.At.Y); MixF(l.At.Z); MixF(l.TopZ); MixF(l.Facing.X); MixF(l.Facing.Y); }
        }

        return h;
    }

    private static HrotTerrainPart Map(ScenarioPart p)
    {
        var points = new HrotVec3[p.Points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = new HrotVec3(p.Points[i].X, p.Points[i].Y, p.Points[i].Z);
        }

        return new HrotTerrainPart(p.Label, PivotEnum<HrotTerrainPartKind>.Of(p.Kind), points, p.GroundRelative, p.Height, p.Thickness, p.BaseZ, p.Floors, p.Material, p.Template, p.Structure,
            p.Density, p.Canopy, p.WaterLevel, p.Target);
    }

    private static ulong Hash(ScenarioPart p)
    {
        ulong h = 14695981039346656037UL;
        void Mix(long v) { h = (h ^ (ulong)v) * 1099511628211UL; }
        void MixF(float f) => Mix(BitConverter.SingleToInt32Bits(f));
        void MixS(string? s) { if (s != null) { foreach (char c in s) { Mix(c); } } Mix(-1); }
        Mix((long)p.Kind); Mix(p.GroundRelative ? 1 : 0); MixF(p.Height); MixF(p.Thickness); MixF(p.BaseZ); Mix(p.Floors); MixF(p.Density); MixF(p.Canopy); MixF(p.WaterLevel);
        MixS(p.Material); MixS(p.Template); MixS(p.Structure); MixS(p.Target);
        foreach (var q in p.Points) { MixF(q.X); MixF(q.Y); MixF(q.Z); }
        return h;
    }

    private static ulong Hash(ScenarioHeightPatch p)
    {
        ulong h = 14695981039346656037UL;
        void Mix(long v) { h = (h ^ (ulong)v) * 1099511628211UL; }
        Mix(BitConverter.DoubleToInt64Bits(p.OriginX)); Mix(BitConverter.DoubleToInt64Bits(p.OriginY)); Mix(BitConverter.SingleToInt32Bits(p.Cell)); Mix(p.Columns); Mix(p.Rows);
        foreach (float z in p.Heights) { Mix(BitConverter.SingleToInt32Bits(z)); }
        foreach (byte s in p.Soil) { Mix(s); }
        return h;
    }
}

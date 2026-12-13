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
/// </summary>
internal sealed class TerrainPartGather
{
    private TerrainWorld? _terrain;
    private readonly Dictionary<string, ulong> _parts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ulong> _patches = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>How many parts and patches were sent (not removals), for the tests and the counters.</summary>
    public int Sent { get; private set; }

    /// <summary>A world boundary: forget what was sent, so the next gather sends every part of the new world once.</summary>
    public void Clear()
    {
        _terrain = null;
        _parts.Clear();
        _patches.Clear();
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

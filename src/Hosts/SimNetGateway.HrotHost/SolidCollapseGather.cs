using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-043 (T-101, R-173): the SOLID buildings HROT collapsed (garages, sheds), as state keyed like a house. HROT's <c>CollapsedSolids</c> view (the union of every <c>SolidDamage</c> entity, <c>CE-11116</c>) holds each collapse by the prism's centre in
/// centimetres; the client files every building under <c>&lt;terrain&gt;/&lt;label&gt;</c>, so the key is HROT's own rule (<c>SolidBuildings.LabelKeyOf</c>: the BODY's label, never the roof cap's, the form of <c>BuildingDamages.KeyOf</c>) and the heap's height is
/// HROT's rubble rule for that prism (<c>SolidBuildings.RubbleOf</c>: top - base of the mound) - the gateway derives nothing (R-157). The view's <c>Hash</c> is compared once per frame (a steady frame allocates nothing); on a change the set is diffed by key: a new or
/// changed collapse is sent, a key that left the set (a seek back before it) is ended once. A key naming no solid of this terrain (a stale record) is skipped. Main thread only.
/// </summary>
internal sealed class SolidCollapseGather
{
    private readonly record struct Sent(double At, byte Cause, float BlastX, float BlastY, float BlastZ, float Rubble);

    private readonly Dictionary<string, Sent> _sent = new(StringComparer.Ordinal);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly List<string> _gone = new();
    private readonly List<int> _near = new();
    private TerrainWorld? _terrain;
    private ulong _hash;
    private bool _hadView;

    /// <summary>A world boundary: forget everything, so the next gather sends the new world's set (the transport ends the old instances).</summary>
    public void Clear()
    {
        _sent.Clear();
        _terrain = null;
        _hash = 0;
        _hadView = false;
    }

    public void Gather(EntityRepository world, InMemoryInbound inbound)
    {
        if (!world.IsComponentTypeRegistered<SolidDamage>() || !world.HasSingletonManaged<TerrainWorld>() || world.GetSingletonManaged<TerrainWorld>() is not { } terrain)
        {
            return;
        }

        if (!ReferenceEquals(_terrain, terrain))
        {
            _sent.Clear();   // another terrain: its keys are different ones
            _terrain = terrain;
            _hash = 0;
            _hadView = false;
        }

        var view = CollapsedSolids.Of(world);
        ulong hash = view?.Hash ?? 0UL;
        if (hash == _hash && _hadView == (view is not null))
        {
            return;   // the steady frame: one compare
        }

        _hash = hash;
        _hadView = view is not null;
        _seen.Clear();
        for (int i = 0; view is not null && i < view.Count; i++)
        {
            var c = view[i];
            string? key = SolidBuildings.LabelKeyOf(terrain, (c.X, c.Y));
            if (key is null || !_seen.Add(key))
            {
                continue;   // no solid of this terrain has that key / a second solid on one label: sent once
            }

            var now = new Sent(c.At, c.Cause, c.BlastX, c.BlastY, c.BlastZ, RubbleHeightOf(terrain, c.X, c.Y));
            if (_sent.TryGetValue(key, out var before) && before == now)
            {
                continue;
            }

            _sent[key] = now;
            inbound.Enqueue(new HrotSolidCollapse(key, now.At, PivotEnum<HrotBreachCause>.Of((BreachCause)now.Cause), new HrotVec3(now.BlastX, now.BlastY, now.BlastZ), now.Rubble));
        }

        _gone.Clear();
        foreach (string key in _sent.Keys)
        {
            if (!_seen.Contains(key))
            {
                _gone.Add(key);
            }
        }

        foreach (string key in _gone)
        {
            _sent.Remove(key);
            inbound.Enqueue(new HrotSolidCollapseEnded(key));
        }
    }

    /// <summary>The height of the heap HROT leaves of the solid with this centre key: top - base of <c>SolidBuildings.RubbleOf</c> (0 when the prism is not found).</summary>
    private float RubbleHeightOf(TerrainWorld terrain, int x, int y)
    {
        _near.Clear();
        SolidBuildings.Near(terrain, new Vector2(x * 0.01f, y * 0.01f), 1f, _near);
        foreach (int i in _near)
        {
            var p = terrain.Prisms[i];
            if (SolidBuildings.KeyOf(p) == (x, y) && SolidBuildings.RubbleOf(terrain, p) is { } mound)
            {
                return mound.TopZ - mound.BaseZ;
            }
        }

        return 0f;
    }
}

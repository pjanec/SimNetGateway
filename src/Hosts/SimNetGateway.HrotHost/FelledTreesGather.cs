using System.Globalization;
using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// The trees HROT felled, per 64 m ground cell (DD-042, T-098): HROT's runtime <c>TreeDamage</c> entities - one per cell and deciding node, at most 16 trunks each, a cell that overflows gets another entity, each trunk with its key (the
/// centre in centimetres) and its fall (<c>FelledAt</c> sim seconds, <c>FallYaw</c> ENU radians, <c>FelledAt</c> 0 = felled in a loaded save: no fall known) - united per cell the way <see cref="GroundDamageGather"/> unites craters. A trunk two
/// entities both hold is sent once with its earliest known fall (HROT keeps the first). The adapter's unit query leaves these entities out, so they are read here. Sent when a cell's list changes (compared field by field, a steady frame allocates
/// nothing); a cell whose record is gone (a seek back, a reload) is ended once. Main thread only.
/// </summary>
internal sealed class FelledTreesGather
{
    private readonly record struct Trunk(int X, int Y, double At, float Yaw);

    private sealed class Cell
    {
        public readonly List<Trunk> Trunks = new();
        public int Entities;
    }

    private readonly Dictionary<(int X, int Y), Trunk[]> _sent = new();
    private readonly Dictionary<(int X, int Y), Cell> _cells = new();
    private readonly List<(int X, int Y)> _gone = new();
    private EntityRepository? _queryWorld;
    private EntityQuery? _query;

    public void Clear() => _sent.Clear();

    public void Gather(EntityRepository world, InMemoryInbound inbound)
    {
        Bind(world);
        foreach (var cell in _cells.Values)
        {
            cell.Trunks.Clear();
            cell.Entities = 0;
        }

        if (_query is not null)
        {
            foreach (var e in _query)
            {
                ref readonly var d = ref world.GetComponentRO<TreeDamage>(e);
                int n = Math.Min((int)d.Count, TreeDamage.Capacity);
                if (n == 0)
                {
                    continue;
                }

                var key = (d.CellX, d.CellY);
                if (!_cells.TryGetValue(key, out var cell))
                {
                    _cells[key] = cell = new Cell();
                }

                cell.Entities++;
                for (int i = 0; i < n; i++)
                {
                    var t = d.Trunk(i);
                    Add(cell.Trunks, new Trunk(t.X, t.Y, t.At, t.Yaw));
                }
            }
        }

        foreach (var (key, cell) in _cells)
        {
            if (cell.Entities == 0)
            {
                continue;
            }

            if (cell.Entities > 1)
            {
                cell.Trunks.Sort(static (a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));   // independent of the order the entities are visited
            }

            if (_sent.TryGetValue(key, out var previous) && Matches(previous, cell.Trunks))
            {
                continue;
            }

            _sent[key] = cell.Trunks.ToArray();
            inbound.Enqueue(Map(key, cell.Trunks));
        }

        _gone.Clear();
        foreach (var key in _sent.Keys)
        {
            if (!_cells.TryGetValue(key, out var cell) || cell.Entities == 0)
            {
                _gone.Add(key);
            }
        }

        foreach (var key in _gone)
        {
            _sent.Remove(key);
            inbound.Enqueue(new HrotFelledTreesEnded(KeyOf(key)));
        }
    }

    /// <summary>A trunk two entities hold is one trunk; its earliest KNOWN fall wins (a known fall beats an unknown one).</summary>
    private static void Add(List<Trunk> into, in Trunk t)
    {
        for (int i = 0; i < into.Count; i++)
        {
            var have = into[i];
            if (have.X != t.X || have.Y != t.Y)
            {
                continue;
            }

            if (have.At == 0.0 && t.At > 0.0 || t.At > 0.0 && t.At < have.At)
            {
                into[i] = t;
            }

            return;
        }

        into.Add(t);
    }

    internal static string KeyOf((int X, int Y) cell) => string.Create(CultureInfo.InvariantCulture, $"{cell.X},{cell.Y}");

    private static HrotFelledTrees Map((int X, int Y) cell, List<Trunk> trunks)
    {
        var rows = new HrotFelledTree[trunks.Count];
        for (int i = 0; i < rows.Length; i++)
        {
            var t = trunks[i];
            rows[i] = new HrotFelledTree(t.X, t.Y, t.At, t.Yaw, t.At != 0.0);
        }

        return new HrotFelledTrees(KeyOf(cell), rows);
    }

    private static bool Matches(Trunk[] sent, List<Trunk> trunks)
    {
        if (sent.Length != trunks.Count)
        {
            return false;
        }

        for (int i = 0; i < sent.Length; i++)
        {
            if (sent[i] != trunks[i])
            {
                return false;
            }
        }

        return true;
    }

    private void Bind(EntityRepository world)
    {
        bool registered = world.IsComponentTypeRegistered<TreeDamage>();
        if (ReferenceEquals(_queryWorld, world) && (_query is not null || !registered))
        {
            return;
        }

        _queryWorld = world;
        _query = registered ? world.Query().With<TreeDamage>().Build() : null;
    }
}

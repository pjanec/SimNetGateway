using SimNetGateway.Engine;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Maps the felled trees of a ground cell (DD-042, T-098) to its state topic, beside <see cref="DpsGroundOutbound"/>: one instance per HROT cell, written on the world partition when the host sends the cell's list, disposed when it says the cell has none
/// (a seek back). The world boundary ends the rest with the transport's writers. Bounds: 128 trees per cell (HROT holds 16 per record and opens another for an overflowing cell: eight are carried; the later ones are cut, warned about once per cell) and a
/// 32-character key. One instance per gateway runtime.
/// </summary>
public sealed class DpsFelledTreesOutbound : IGatewayModule
{
    /// <summary>The bounds of the contract's sequence and of its key.</summary>
    public const int MaxTrees = 128, MaxKey = 32;

    private readonly DpsPorts _ports;
    private readonly HashSet<string> _written = new(StringComparer.Ordinal);
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private readonly Func<Action<string>> _log;

    internal DpsFelledTreesOutbound(DpsPorts ports, Func<Action<string>>? log = null)
    {
        _ports = ports;
        _log = log ?? (() => _ => { });
    }

    public string Name => nameof(DpsFelledTreesOutbound);

    public void Register(ModuleSetup setup)
    {
        setup.OnMessage<HrotFelledTrees>(OnTrees);
        setup.OnMessage<HrotFelledTreesEnded>(OnEnded);
    }

    private static string KeyOf(string? cell) => cell is { Length: > MaxKey } k ? k[..MaxKey] : cell ?? string.Empty;

    private void OnTrees(in HrotFelledTrees m, IngressContext ctx)
    {
        string key = KeyOf(m.Cell);
        if (key.Length == 0 || m.Trees.Count == 0)
        {
            return;
        }

        _written.Add(key);
        if (m.Trees.Count > MaxTrees && _warned.Add(key))
        {
            _log()($"dps: warning: ground cell '{key}' has {m.Trees.Count} felled trees; only the first {MaxTrees} are sent");
        }

        _ports.FelledTrees.Send(new DpsItem<D.FelledTrees>(new D.FelledTrees
        {
            Cell = key,
            Trees =
            [
                .. m.Trees.Take(MaxTrees).Select(t => new D.FelledTree
                {
                    X = t.X, Y = t.Y,
                    FelledAt = t.HasFall && double.IsFinite(t.FelledAt) ? t.FelledAt : 0d,
                    FallYaw = t.HasFall && float.IsFinite(t.FallYaw) ? t.FallYaw : 0f,
                    HasFall = t.HasFall && double.IsFinite(t.FelledAt) && float.IsFinite(t.FallYaw),
                }),
            ],
        }));
    }

    private void OnEnded(in HrotFelledTreesEnded m, IngressContext ctx)
    {
        string key = KeyOf(m.Cell);
        if (_written.Remove(key))
        {
            _ports.FelledTrees.Send(new DpsItem<D.FelledTrees>(new D.FelledTrees { Cell = key, Trees = [] }, true));
        }
    }
}

using SimNetGateway.Engine;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Writes <see cref="D.SolidCollapse"/> (DD-043, T-101): one state instance per collapsed solid building, keyed by the terrain label key HROT's rule gives (<c>&lt;terrain&gt;/&lt;label&gt;</c>, the key of <see cref="D.BuildingDamage"/>), written on the world
/// partition when the host sends a collapse and DISPOSED when it says the building stands again (a seek back). The world boundary ends the rest with the transport's writers. The host maps; this only copies. One instance per gateway runtime.
/// </summary>
public sealed class DpsSolidCollapseOutbound : IGatewayModule
{
    /// <summary>The bound of <see cref="D.SolidCollapse.Key"/>.</summary>
    public const int MaxKey = 256;

    private readonly DpsPorts _ports;
    private readonly HashSet<string> _written = new(StringComparer.Ordinal);

    internal DpsSolidCollapseOutbound(DpsPorts ports) => _ports = ports;

    public string Name => nameof(DpsSolidCollapseOutbound);

    public void Register(ModuleSetup setup)
    {
        setup.OnMessage<HrotSolidCollapse>(OnCollapse);
        setup.OnMessage<HrotSolidCollapseEnded>(OnEnded);
    }

    private static string KeyOf(string? key) => key is { Length: > MaxKey } k ? k[..MaxKey] : key ?? string.Empty;

    private void OnCollapse(in HrotSolidCollapse m, IngressContext ctx)
    {
        string key = KeyOf(m.Key);
        if (key.Length == 0 || !double.IsFinite(m.CollapsedAt))
        {
            return;   // a building without a key cannot be addressed
        }

        _written.Add(key);
        _ports.SolidCollapse.Send(new DpsItem<D.SolidCollapse>(new D.SolidCollapse
        {
            Key = key,
            CollapsedAt = m.CollapsedAt,
            CollapseCause = (D.BreachCause)(byte)m.Cause,
            CollapseBlast = new D.Vec3d { X = Fin(m.Blast.X), Y = Fin(m.Blast.Y), Z = Fin(m.Blast.Z) },
            RubbleHeight = float.IsFinite(m.RubbleHeight) ? m.RubbleHeight : 0f,
        }));
    }

    private void OnEnded(in HrotSolidCollapseEnded m, IngressContext ctx)
    {
        string key = KeyOf(m.Key);
        if (_written.Remove(key))
        {
            _ports.SolidCollapse.Send(new DpsItem<D.SolidCollapse>(new D.SolidCollapse { Key = key }, true));
        }
    }

    private static double Fin(double v) => double.IsFinite(v) ? v : 0d;
}

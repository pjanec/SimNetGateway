using System.Numerics;
using System.Runtime.InteropServices;
using Fdp.Toolkit.Diagnostics.Gizmos;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-037 (T-088): the interactive HUD of ONE device, read from the gateway's own gizmo frame. HROT's device HUD projector draws on the brain and the gizmo system wraps each device's primitives in a <c>HudScope</c> run keyed by its
/// network id (<see cref="HudScopes"/>); this gather slices out the run of the bound device (the scope's <c>HudScopeCount</c> primitives after its marker - the precedent of HROT's <c>RangefinderHudGizmoTests</c>; <c>HudScopes.Keep</c> would
/// also return every UNSCOPED primitive of the frame, which a seat must never receive) and turns it into canvas-space <see cref="GizmoPrimitiveData"/> and <see cref="HudButtonData"/>.
/// A hash of the run's bytes says whether it changed: a steady HUD costs a hash over its primitives and nothing else (0 B), and only a change rebuilds the lists. A run longer than <see cref="MaxPrimitives"/> is cut and logged once.
/// Main thread only.
/// </summary>
internal sealed class DeviceHudGather
{
    /// <summary>The most canvas primitives a HUD sends (the topic's bound).</summary>
    public const int MaxPrimitives = 512;

    /// <summary>The most hit zones a HUD sends (the topic's bound).</summary>
    public const int MaxButtons = 32;

    private readonly Action<string>? _log;
    private readonly List<GizmoPrimitiveData> _primitives = new();
    private readonly List<HudButtonData> _buttons = new();
    private ulong _hash;
    private long _source;
    private bool _cutLogged;

    public DeviceHudGather(Action<string>? log = null) => _log = log;

    /// <summary>The device the lists are of (a network id; 0 = none).</summary>
    public long Source => _source;

    /// <summary>The canvas primitives of the bound device's run; empty when none.</summary>
    public IReadOnlyList<GizmoPrimitiveData> Primitives => _primitives;

    /// <summary>The run's hit zones, in emission order (the topmost last).</summary>
    public IReadOnlyList<HudButtonData> Buttons => _buttons;

    /// <summary>How many times the lists were rebuilt (tests: a steady HUD does not move it).</summary>
    public int Rebuilds { get; private set; }

    /// <summary>The source is gone: nothing is held. True when something was held.</summary>
    public bool Clear()
    {
        bool had = _source != 0 || _primitives.Count > 0 || _buttons.Count > 0;
        _primitives.Clear();
        _buttons.Clear();
        _source = 0;
        _hash = 0;
        return had;
    }

    /// <summary>
    /// Reads the run of <paramref name="source"/> from this frame's primitives. True when the HUD changed (another device, another run, a run that is gone). A device whose projector drew nothing this frame (an un-operated device, another
    /// node's) has an empty run: its lists are empty, never another device's.
    /// </summary>
    public bool Update(ReadOnlySpan<DebugPrimitive> frame, long source)
    {
        if (source == 0)
        {
            return Clear();
        }

        var run = RunOf(frame, source);
        ulong hash = HashOf(run, source);
        if (hash == _hash && source == _source)
        {
            return false;
        }

        _hash = hash;
        _source = source;
        Rebuilds++;
        Rebuild(run);
        return true;
    }

    /// <summary>The primitives after the scope marker of <paramref name="source"/> (its <c>HudScopeCount</c>, clamped to the frame); empty when the frame holds no run of it.</summary>
    internal static ReadOnlySpan<DebugPrimitive> RunOf(ReadOnlySpan<DebugPrimitive> frame, long source)
    {
        for (int i = 0; i < frame.Length; i++)
        {
            if (HudScopes.IsScope(in frame[i]) && frame[i].HudScopeSource == source)
            {
                int end = HudScopes.After(frame, i);
                return frame.Slice(i + 1, end - i - 1);
            }
        }

        return default;
    }

    private static ulong HashOf(ReadOnlySpan<DebugPrimitive> run, long source)
    {
        ulong h = 14695981039346656037UL;
        h = (h ^ (ulong)source) * 1099511628211UL;
        var words = MemoryMarshal.Cast<DebugPrimitive, ulong>(run);
        for (int i = 0; i < words.Length; i++)
        {
            h = (h ^ words[i]) * 1099511628211UL;
        }

        return (h ^ (ulong)run.Length) * 1099511628211UL;
    }

    private void Rebuild(ReadOnlySpan<DebugPrimitive> run)
    {
        _primitives.Clear();
        _buttons.Clear();
        bool cut = false;
        for (int i = 0; i < run.Length; i++)
        {
            ref readonly var p = ref run[i];
            if (PanelButtons.Is(in p))
            {
                if (_buttons.Count < MaxButtons)
                {
                    _buttons.Add(new HudButtonData(PivotEnum<HrotDeviceElementKind>.Of((Fdp.Toolkit.Tkb.Domain.DeviceElementKind)p.PanelKind), p.PanelElement, p.PanelX, p.PanelY, p.PanelW, p.PanelH,
                        PivotEnum<HrotPanelButtonState>.Of(p.PanelState), p.PanelHotkey));
                }

                continue;
            }

            if (p.Space != CoordinateSpace.ViewCanvas || Convert(in p) is not { } data)
            {
                continue;   // a meta primitive or a shape the canvas has no word for
            }

            if (_primitives.Count >= MaxPrimitives)
            {
                cut = true;
                continue;
            }

            _primitives.Add(data);
        }

        if (cut && !_cutLogged)
        {
            _cutLogged = true;
            _log?.Invoke($"dps: the HUD run of device {_source} has more than {MaxPrimitives} primitives; the rest is not sent (DD-037)");
        }
    }

    /// <summary>One canvas primitive as the wire's data (the shapes HROT's HUD projectors draw: lines, texts, rects filled and outlined, discs, triangles); null for any other.</summary>
    internal static GizmoPrimitiveData? Convert(in DebugPrimitive p)
    {
        uint colour = HrotGizmoHost.Rgba(p.Color);
        switch (p.Shape)
        {
            case DebugPrimitiveShape.Line:
                return new GizmoPrimitiveData(GizmoPrimitiveShape.LineStrip, [Pt(p.LineStart.X, p.LineStart.Y), Pt(p.LineEnd.X, p.LineEnd.Y)], colour, p.Thickness, string.Empty,
                    GizmoPrimitiveSpace.ViewCanvas);
            case DebugPrimitiveShape.Box2D:
                return new GizmoPrimitiveData(GizmoPrimitiveShape.Box, [Pt(p.BoxCenterX, p.BoxCenterY), new HrotVec3(p.BoxExtentX, p.BoxExtentY, p.BoxAngleDeg)], colour, 0f, string.Empty,
                    GizmoPrimitiveSpace.ViewCanvas, FillRgba: HrotGizmoHost.Rgba(p.FillColor), Stroke: p.Thickness);
            case DebugPrimitiveShape.Sphere:
                return new GizmoPrimitiveData(GizmoPrimitiveShape.Circle, [Pt(p.SphereCenter.X, p.SphereCenter.Y)], colour, p.SphereRadius, string.Empty,
                    GizmoPrimitiveSpace.ViewCanvas, FillRgba: HrotGizmoHost.Rgba(p.FillColor), Stroke: p.Thickness);
            case DebugPrimitiveShape.FilledTriangle:
                return new GizmoPrimitiveData(GizmoPrimitiveShape.Polygon, [Pt(p.TriA.X, p.TriA.Y), Pt(p.TriB.X, p.TriB.Y), Pt(p.TriC.X, p.TriC.Y)], colour, 0f, string.Empty,
                    GizmoPrimitiveSpace.ViewCanvas);
            case DebugPrimitiveShape.Text:
                return new GizmoPrimitiveData(GizmoPrimitiveShape.Text, [Pt(p.TextX, p.TextY)], colour, p.ThicknessU16, p.TextContent.ToString(), GizmoPrimitiveSpace.ViewCanvas,
                    TextAlign: ViewCanvas.AlignOf(in p) switch { ViewCanvasAlign.Centre => GizmoPrimitiveAlign.Centre, ViewCanvasAlign.Right => GizmoPrimitiveAlign.Right, _ => GizmoPrimitiveAlign.Left },
                    TextStyle: p.TextStyle switch { GizmoTextStyle.Halo => GizmoPrimitiveTextStyle.Halo, GizmoTextStyle.HaloBold => GizmoPrimitiveTextStyle.HaloBold, _ => GizmoPrimitiveTextStyle.Plain });
            default:
                return null;
        }
    }

    private static HrotVec3 Pt(float x, float y) => new(x, y, 0);
}

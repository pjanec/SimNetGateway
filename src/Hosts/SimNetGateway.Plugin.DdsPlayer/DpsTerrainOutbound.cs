using SimNetGateway.Engine;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Writes <see cref="D.TerrainPart"/> and <see cref="D.HeightPatch"/> (DD-036, T-087): one keyed instance per part of the scenario's own terrain and per tile of its reshaped ground, written when HROT sends it (the
/// gather sends a part once per world and again only when it changed) and disposed when HROT says it is gone. A line or ring of more than <see cref="MaxPoints"/> points is split into consecutive instances
/// <c>&lt;label&gt;#k</c> (a line overlapping by one vertex, a ring in runs): the client joins them by the stem. Maps and writes only: the geometry is HROT's (R-157). One instance per gateway runtime.
/// </summary>
public sealed class DpsTerrainOutbound : IGatewayModule
{
    /// <summary>The bound of <see cref="D.TerrainPart.Points"/>.</summary>
    public const int MaxPoints = 256;

    /// <summary>The bound of <see cref="D.TerrainPart.Label"/> and <see cref="D.HeightPatch.PatchId"/>.</summary>
    public const int MaxKey = 96;

    /// <summary>The widest a height patch tile is (samples), and so the bound of its two sequences.</summary>
    public const int MaxSamples = 4096;

    private readonly DpsPorts _ports;
    private readonly Dictionary<string, int> _parts = new(StringComparer.Ordinal);   // label -> instances written (1, or the chunk count)
    private readonly HashSet<string> _patches = new(StringComparer.Ordinal);

    internal DpsTerrainOutbound(DpsPorts ports) => _ports = ports;

    public string Name => nameof(DpsTerrainOutbound);

    public void Register(ModuleSetup setup)
    {
        setup.OnMessage<HrotTerrainPart>(OnPart);
        setup.OnMessage<HrotTerrainPartRemoved>(OnPartRemoved);
        setup.OnMessage<HrotHeightPatch>(OnPatch);
        setup.OnMessage<HrotHeightPatchRemoved>(OnPatchRemoved);
    }

    internal static string Key(string? s, string suffix)
    {
        string k = s ?? string.Empty;
        int room = MaxKey - suffix.Length;
        return (k.Length > room ? k[..room] : k) + suffix;
    }

    private void OnPart(in HrotTerrainPart m, IngressContext ctx)
    {
        if (string.IsNullOrEmpty(m.Label))
        {
            return;
        }

        int chunks = Math.Max(1, (m.Points.Count + MaxPoints - 2) / (MaxPoints - 1));   // a line overlaps by one vertex between chunks
        if (m.Points.Count <= MaxPoints)
        {
            chunks = 1;
        }

        for (int k = 0; k < chunks; k++)
        {
            int from = k * (MaxPoints - 1), take = Math.Min(MaxPoints, m.Points.Count - from);
            var points = new List<D.Vec3d>(Math.Max(take, 0));
            for (int i = 0; i < take; i++)
            {
                var p = m.Points[from + i];
                points.Add(new D.Vec3d { X = p.X, Y = p.Y, Z = p.Z });
            }

            _ports.TerrainPart.Send(new DpsItem<D.TerrainPart>(new D.TerrainPart
            {
                Label = Key(m.Label, chunks > 1 ? "#" + k : string.Empty),
                Kind = (D.TerrainPartKind)(byte)m.Kind,
                GroundRelative = m.GroundRelative,
                Points = points,
                Height = m.Height,
                Thickness = m.Thickness,
                BaseZ = m.BaseZ,
                Floors = m.Floors,
                Material = Truncate(m.Material, 32),
                Template = Truncate(m.Template, 64),
                Structure = Truncate(m.Structure, MaxKey),
                Density = m.Density,
                Canopy = m.Canopy,
                WaterLevel = m.WaterLevel,
                Target = Truncate(m.Target, MaxKey),
            }));
        }

        if (_parts.TryGetValue(m.Label, out int had))
        {
            DisposeChunks(m.Label, chunks, had);   // it shrank: the surplus instances go
        }

        _parts[m.Label] = chunks;
    }

    private void OnPartRemoved(in HrotTerrainPartRemoved m, IngressContext ctx)
    {
        if (_parts.Remove(m.Label, out int had))
        {
            DisposeChunks(m.Label, 0, had);
        }
    }

    private void DisposeChunks(string label, int keep, int had)
    {
        for (int k = keep; k < had; k++)
        {
            _ports.TerrainPart.Send(new DpsItem<D.TerrainPart>(new D.TerrainPart { Label = Key(label, had > 1 ? "#" + k : string.Empty), Points = [] }, true));
        }
    }

    private void OnPatch(in HrotHeightPatch m, IngressContext ctx)
    {
        if (string.IsNullOrEmpty(m.PatchId) || m.Heights.Count > MaxSamples || m.Soil.Count > MaxSamples)
        {
            return;   // a tile is at most 64 x 64 (HROT's rule); anything bigger is not one
        }

        _patches.Add(m.PatchId);
        _ports.HeightPatch.Send(new DpsItem<D.HeightPatch>(new D.HeightPatch
        {
            PatchId = Key(m.PatchId, string.Empty),
            OriginX = m.OriginX,
            OriginY = m.OriginY,
            Cell = m.Cell,
            Columns = m.Columns,
            Rows = m.Rows,
            Heights = new List<float>(m.Heights),
            Soil = new List<byte>(m.Soil),
        }));
    }

    private void OnPatchRemoved(in HrotHeightPatchRemoved m, IngressContext ctx)
    {
        if (_patches.Remove(m.PatchId))
        {
            _ports.HeightPatch.Send(new DpsItem<D.HeightPatch>(new D.HeightPatch { PatchId = Key(m.PatchId, string.Empty), Heights = [], Soil = [] }, true));
        }
    }

    private static string Truncate(string? s, int max) => s is null ? string.Empty : s.Length <= max ? s : s[..max];
}

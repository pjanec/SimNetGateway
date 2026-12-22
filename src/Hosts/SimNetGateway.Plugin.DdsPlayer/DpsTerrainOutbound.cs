using SimNetGateway.Engine;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Writes <see cref="D.TerrainPart"/>, <see cref="D.HeightPatch"/> and <see cref="D.BuildingPanels"/> (DD-036, T-087; DD-044, T-105): one keyed instance per part of the scenario's own terrain and per tile of its reshaped ground, written when HROT sends it (the
/// gather sends a part once per world and again only when it changed) and disposed when HROT says it is gone. A line or ring of more than <see cref="MaxPoints"/> points is split into consecutive instances
/// <c>&lt;label&gt;#k</c> (a line overlapping by one vertex, a ring in runs): the client joins them by the stem. A building over a bound of <see cref="D.BuildingPanels"/> is cut into instances <c>&lt;key&gt;#k</c>, each a whole run of consecutive panels (with their openings, ranks kept by <c>FirstPanel</c>) and whole walkables (with their vertices and triangle indices). Maps and writes only: the geometry is HROT's (R-157). One instance per gateway runtime.
/// </summary>
public sealed class DpsTerrainOutbound : IGatewayModule
{
    /// <summary>The bound of <see cref="D.TerrainPart.Points"/>.</summary>
    public const int MaxPoints = 256;

    /// <summary>The bound of <see cref="D.TerrainPart.Label"/> and <see cref="D.HeightPatch.PatchId"/>.</summary>
    public const int MaxKey = 96;

    /// <summary>The widest a height patch tile is (samples), and so the bound of its two sequences.</summary>
    public const int MaxSamples = 4096;

    /// <summary>The bounds of <see cref="D.BuildingPanels"/>'s lists (DD-044 P-4; measured, see the design's as-built notes): a building over any of them is cut into <c>#k</c> instances.</summary>
    public const int MaxPanels = 256, MaxOpenings = 512, MaxWalkables = 64, MaxVertices = 512, MaxTriangles = 1024, MaxLadders = 16;

    private readonly DpsPorts _ports;
    private readonly Dictionary<string, int> _parts = new(StringComparer.Ordinal);   // label -> instances written (1, or the chunk count)
    private readonly HashSet<string> _patches = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _buildings = new(StringComparer.Ordinal);   // building key -> instances written (1, or the chunk count)

    private readonly Func<Action<string>> _log;

    internal DpsTerrainOutbound(DpsPorts ports, Func<Action<string>>? log = null)
    {
        _ports = ports;
        _log = log ?? (() => _ => { });
    }

    /// <summary>What <see cref="Chunk"/> could not send (DD-044): walkables over the vertex or triangle bound (vertices, triangle indices) and panels with more openings than the bound (rank, opening count).</summary>
    internal sealed class ChunkLoss
    {
        public List<(int Vertices, int Triangles)> Walkables { get; } = new();

        public List<(int Rank, int Openings)> Panels { get; } = new();

        public bool Any => Walkables.Count > 0 || Panels.Count > 0;
    }

    public string Name => nameof(DpsTerrainOutbound);

    public void Register(ModuleSetup setup)
    {
        setup.OnMessage<HrotTerrainPart>(OnPart);
        setup.OnMessage<HrotTerrainPartRemoved>(OnPartRemoved);
        setup.OnMessage<HrotHeightPatch>(OnPatch);
        setup.OnMessage<HrotHeightPatchRemoved>(OnPatchRemoved);
        setup.OnMessage<HrotBuildingPanels>(OnBuilding);
        setup.OnMessage<HrotBuildingPanelsRemoved>(OnBuildingRemoved);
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

    private void OnBuilding(in HrotBuildingPanels m, IngressContext ctx)
    {
        if (string.IsNullOrEmpty(m.Key))
        {
            return;
        }

        var loss = new ChunkLoss();
        var chunks = Chunk(m, loss);
        if (loss.Any)
        {
            var log = _log();
            foreach (var (v, t) in loss.Walkables)
            {
                log($"dps: warning: building '{m.Key}' has a walkable of {v} vertices / {t} triangle indices over the bound ({MaxVertices} / {MaxTriangles}); it is not sent");
            }

            foreach (var (rank, n) in loss.Panels)
            {
                log($"dps: warning: building '{m.Key}' panel {rank} has {n} openings; only the first {MaxOpenings} are sent");
            }
        }

        int count = chunks.Count;
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int k = 0; k < count; k++)
        {
            string name = ChunkKey(m.Key, k, count);
            names.Add(name);
            var c = chunks[k];
            c.Key = name;
            _ports.BuildingPanels.Send(new DpsItem<D.BuildingPanels>(c));
        }

        if (_buildings.TryGetValue(m.Key, out int had))
        {
            for (int k = 0; k < had; k++)
            {
                string old = ChunkKey(m.Key, k, had);
                if (!names.Contains(old))
                {
                    DisposeBuilding(old);   // it shrank (or went from one instance to chunks and back): the instances no longer written go
                }
            }
        }

        _buildings[m.Key] = count;
    }

    private void OnBuildingRemoved(in HrotBuildingPanelsRemoved m, IngressContext ctx)
    {
        if (_buildings.Remove(m.Key, out int had))
        {
            for (int k = 0; k < had; k++)
            {
                DisposeBuilding(ChunkKey(m.Key, k, had));
            }
        }
    }

    private void DisposeBuilding(string name)
        => _ports.BuildingPanels.Send(new DpsItem<D.BuildingPanels>(new D.BuildingPanels { Key = name, Label = string.Empty, Template = string.Empty, Panels = [], Openings = [], Walkables = [], Vertices = [], Triangles = [], Ladders = [] }, true));

    private static string ChunkKey(string key, int k, int count) => Key(key, count > 1 ? "#" + k : string.Empty);

    /// <summary>
    /// DD-044 3.4: the building as one or more samples within the bounds. A chunk is a whole run of consecutive panels (their openings with them, re-based to the chunk's own list) and whole walkables (their vertices and triangle
    /// indices with them, re-based); panels and walkables are cut independently and chunk k carries panel run k and walkable run k (either may be empty), so a chunk's <c>FirstPanel</c> is non-decreasing in k. A walkable that alone
    /// exceeds the vertex or triangle bound cannot be sent whole and is left out; so is the surplus of one panel with more openings than the bound (neither exists in HROT's content, see the design's measurements). The key is set by the caller.
    /// </summary>
    internal static List<D.BuildingPanels> Chunk(in HrotBuildingPanels m, ChunkLoss? loss = null)
    {
        var chunks = new List<D.BuildingPanels>();
        int pi = 0, wi = 0, reportedPanels = 0;
        do
        {
            var c = new D.BuildingPanels
            {
                Label = Truncate(m.Label, MaxKey),
                Template = Truncate(m.Template, 64),
                BaseZ = m.BaseZ,
                Storeys = m.Storeys,
                FirstPanel = pi,
                Panels = [],
                Openings = [],
                Walkables = [],
                Vertices = [],
                Triangles = [],
                Ladders = [],
            };
            if (chunks.Count == 0 && m.Ladders is not null)   // DD-045: the ladders ride chunk 0
            {
                for (int l = 0; l < m.Ladders.Count && l < MaxLadders; l++)
                {
                    var ladder = m.Ladders[l];
                    c.Ladders.Add(new D.BuildingLadder { Foot = new D.Vec3d { X = ladder.Foot.X, Y = ladder.Foot.Y, Z = ladder.Foot.Z }, TopZ = ladder.TopZ, FacingX = ladder.FacingX, FacingY = ladder.FacingY });
                }
            }

            while (pi < m.Panels.Count && c.Panels.Count < MaxPanels)
            {
                var p = m.Panels[pi];
                int take = Math.Min(p.OpeningsCount, MaxOpenings);
                if (take < p.OpeningsCount && pi >= reportedPanels)
                {
                    loss?.Panels.Add((pi, p.OpeningsCount));
                    reportedPanels = pi + 1;
                }

                if (c.Panels.Count > 0 && c.Openings.Count + take > MaxOpenings)
                {
                    break;
                }

                c.Panels.Add(new D.BuildingPanel
                {
                    AX = p.AX, AY = p.AY, BX = p.BX, BY = p.BY, Base = p.Base, Top = p.Top, Thickness = p.Thickness, Storey = p.Storey,
                    Material = Truncate(p.Material, 32), OpeningsFirst = c.Openings.Count, OpeningsCount = take, Merged = p.Merged,
                });
                for (int o = 0; o < take; o++)
                {
                    var op = m.Openings[p.OpeningsFirst + o];
                    c.Openings.Add(new D.BuildingOpening
                    {
                        Kind = (D.BuildingOpeningKind)(byte)op.Kind, At = op.At, Width = op.Width, Sill = op.Sill, Head = op.Head, Glazed = op.Glazed, DoorKey = Truncate(op.DoorKey, MaxKey), DoorIndex = op.DoorIndex,
                    });
                }

                pi++;
            }

            while (wi < m.Walkables.Count)
            {
                var w = m.Walkables[wi];
                if (w.VerticesCount > MaxVertices || w.TrianglesCount > MaxTriangles)
                {
                    loss?.Walkables.Add((w.VerticesCount, w.TrianglesCount));
                    wi++;   // cannot be sent whole
                    continue;
                }

                if (c.Walkables.Count >= MaxWalkables || c.Vertices.Count + w.VerticesCount > MaxVertices || c.Triangles.Count + w.TrianglesCount > MaxTriangles)
                {
                    break;
                }

                c.Walkables.Add(new D.BuildingWalkable
                {
                    Kind = (D.BuildingWalkableKind)(byte)w.Kind, VerticesFirst = c.Vertices.Count, VerticesCount = w.VerticesCount, TrianglesFirst = c.Triangles.Count, TrianglesCount = w.TrianglesCount, Merged = w.Merged,
                });
                for (int v = 0; v < w.VerticesCount; v++)
                {
                    var q = m.Vertices[w.VerticesFirst + v];
                    c.Vertices.Add(new D.Vec3d { X = q.X, Y = q.Y, Z = q.Z });
                }

                for (int t = 0; t < w.TrianglesCount; t++)
                {
                    c.Triangles.Add(m.Triangles[w.TrianglesFirst + t]);
                }

                wi++;
            }

            chunks.Add(c);
        }
        while (pi < m.Panels.Count || wi < m.Walkables.Count);
        return chunks;
    }

    private static string Truncate(string? s, int max) => s is null ? string.Empty : s.Length <= max ? s : s[..max];
}

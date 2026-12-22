using Fdp.Core;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-046 (T-110): the layouts of the moving buildings. A vehicle carries HROT's <c>FramedBuilding</c> (the template expanded once in the vehicle's own frame); HROT's <c>FrameLayouts.RecordsOf</c> gives the same
/// <c>BuildingRecord</c> a terrain building has, in vehicle coordinates, with <c>Merged</c> pieces marked. Each template in use is published ONCE per terrain as <see cref="HrotBuildingPanels"/>
/// keyed <c>&lt;terrain&gt;/frame/&lt;template&gt;</c> (DD-044's mapper, <see cref="TerrainPartGather.Map"/>; door keys are cleared - a layout is shared by every vehicle of the template, the live door is
/// <c>frame/&lt;vehicle&gt;/&lt;DoorIndex&gt;</c>). A new terrain instance republishes what differs and removes what it no longer has. The gather also keeps, per vehicle network id, which template it carries
/// (for <c>VehicleLook.Layout</c> and the breach centre of a frame record) and notices a vehicle that was there and is gone. A template that fails to load is logged once and publishes nothing.
/// A steady gather allocates nothing. Main thread only.
/// </summary>
internal sealed class FrameLayoutGather
{
    private sealed class Template
    {
        /// <summary>The layout's key; null when the template failed to load.</summary>
        public string? Key;
        public ulong Hash;
        public TerrainWorld? Local;
    }

    private struct Vehicle
    {
        public FixedString32 Template;
        public int Stamp;
    }

    private readonly Action<string> _log;
    private EntityRepository? _queryWorld;
    private EntityQuery? _query;
    private TerrainWorld? _terrain;
    private Dictionary<FixedString32, Template> _templates = new();
    private Dictionary<FixedString32, Template> _previous = new();   // of the terrain before, until this gather has re-published what still stands
    private readonly Dictionary<int, Vehicle> _vehicles = new();
    private int _stamp;

    public FrameLayoutGather(Action<string>? log = null) => _log = log ?? (_ => { });

    /// <summary>A world boundary: forget everything, so the next gather publishes every layout again.</summary>
    public void Clear()
    {
        _queryWorld = null;
        _query = null;
        _terrain = null;
        _templates.Clear();
        _previous.Clear();
        _vehicles.Clear();
    }

    /// <summary>The key of the layout of the vehicle with network id <paramref name="id"/>; empty when it has none.</summary>
    public string KeyOf(int id) => TryTemplate(id, out var t) ? t!.Key ?? string.Empty : string.Empty;

    /// <summary>The template's local world (vehicle frame) of the vehicle <paramref name="id"/>; null when the gather does not know it.</summary>
    public TerrainWorld? LocalOf(int id) => TryTemplate(id, out var t) ? t!.Local : null;

    /// <summary>Whether a vehicle with a layout was seen and is no longer in the world.</summary>
    public bool Gone(int id) => _vehicles.TryGetValue(id, out var v) && v.Stamp != _stamp;

    private bool TryTemplate(int id, out Template? template)
    {
        template = null;
        return _vehicles.TryGetValue(id, out var v) && v.Stamp == _stamp && _templates.TryGetValue(v.Template, out template);
    }

    public void Gather(EntityRepository world, InMemoryInbound inbound)
    {
        if (!world.HasSingletonManaged<TerrainWorld>() || world.GetSingletonManaged<TerrainWorld>() is not { } terrain)
        {
            return;
        }

        bool switched = !ReferenceEquals(terrain, _terrain);
        if (switched)
        {
            _terrain = terrain;
            (_templates, _previous) = (_previous, _templates);
            _templates.Clear();
        }

        _stamp++;
        if (Bind(world))
        {
            foreach (var e in _query!)
            {
                int id = world.GetComponentRO<NetworkIdentity>(e).Value;
                var name = world.GetComponentRO<FramedBuilding>(e).Template;
                if (id == 0 || name.Equals(default))
                {
                    continue;
                }

                _vehicles[id] = new Vehicle { Template = name, Stamp = _stamp };
                if (!_templates.ContainsKey(name))
                {
                    Publish(terrain, name, inbound);
                }
            }
        }

        if (switched && _previous.Count > 0)
        {
            foreach (var (name, old) in _previous)
            {
                if (old.Key is not null && !(_templates.TryGetValue(name, out var now) && now.Key == old.Key))
                {
                    inbound.Enqueue(new HrotBuildingPanelsRemoved(old.Key));
                }
            }

            _previous.Clear();
        }
    }

    private void Publish(TerrainWorld terrain, FixedString32 name, InMemoryInbound inbound)
    {
        var entry = new Template();
        _templates[name] = entry;
        string template = name.ToString();
        try
        {
            var pieces = FramePieces.Of(terrain.FrameAssets, template);
            var record = FrameLayouts.RecordsOf(pieces)[0];
            string label = "frame/" + template;
            string key = string.IsNullOrEmpty(terrain.Name) ? label : terrain.Name + "/" + label;
            var message = TerrainPartGather.Map(record, layout: true) with { Key = key, Label = label, Template = template };
            entry.Key = key;
            entry.Local = pieces.Local;
            entry.Hash = TerrainPartGather.Hash(record);
            if (_previous.TryGetValue(name, out var old) && old.Key == key && old.Hash == entry.Hash)
            {
                return;   // the same layout in the new terrain instance (a live re-bake): the client has it
            }

            inbound.Enqueue(message);
        }
        catch (Exception ex)
        {
            _log($"dps: warning: the layout of template '{template}' cannot be loaded, vehicles carrying it have none: {ex.Message}");
        }
    }

    private bool Bind(EntityRepository world)
    {
        if (ReferenceEquals(_queryWorld, world) && _query is not null)
        {
            return true;
        }

        if (!world.IsComponentTypeRegistered<FramedBuilding>() || !world.IsComponentTypeRegistered<NetworkIdentity>())
        {
            return false;
        }

        _queryWorld = world;
        _query = world.Query().With<FramedBuilding>().With<NetworkIdentity>().Build();
        return true;
    }
}

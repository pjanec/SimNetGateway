using Fdp.Core;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-041 (T-096, R-169): the doors of the terrain's buildings as STATE, sent on change. HROT keeps one entity per door carrying <c>DoorState</c> (the live state) and <c>TerrainObjectKey</c> (the terrain's door key); the terrain's
/// <c>TerrainWorld.Doors</c> lists every door with its <c>Initial</c> state. The gather builds a key to door-index map ONCE per terrain (a world boundary or another terrain starts it again) and keeps ONE BYTE per door: the state last sent, initialised
/// to the door's <c>Initial</c> (= "the client has it from the terrain"). Each gather compares the live <c>DoorState</c> of every door entity with that byte and writes a <see cref="HrotDoorState"/> only on a difference, then remembers it - so a door
/// still in its initial state is never sent, one that returns to it is sent once, and a steady gather sends nothing. The door entity is cached per door (by entity, checked by index and generation), so a steady gather reads no string and allocates
/// nothing; the key is read from the entity only when it is first seen. DD-046: a moving building's door (key <c>frame/&lt;vehicle&gt;/&lt;index&gt;</c>, not in the terrain) has no terrain initial state the client could know, so its
/// state is sent when first seen and then on change. Doors are NOT entity rows (T-073 removed them for cost). A door whose entity is not (yet) there sends nothing. Main thread only.
/// </summary>
internal sealed class DoorGather
{
    private EntityRepository? _world;
    private TerrainWorld? _terrain;
    private EntityQuery? _query;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly List<string> _frameKeys = new();   // the keys of the moving buildings' doors, in slot order after the terrain's
    private const byte Never = byte.MaxValue;
    private byte[] _sent = [];
    private Entity[] _entityOf = [];   // per door: the entity last seen carrying its key
    private int[] _slotOf = new int[256];   // per entity index: door index + 1 (0 = unknown)

    /// <summary>How many <see cref="HrotDoorState"/> were sent, for the tests and the counters.</summary>
    public int Sent { get; private set; }

    /// <summary>A world boundary: forget everything, so the next gather starts again from the terrain's initial states.</summary>
    public void Clear()
    {
        _world = null;
        _terrain = null;
        _query = null;
        _index.Clear();
        _frameKeys.Clear();
        _sent = [];
        _entityOf = [];
        Array.Clear(_slotOf);
    }

    public void Gather(EntityRepository world, InMemoryInbound inbound, double simTime)
    {
        if (!world.HasSingletonManaged<TerrainWorld>() || world.GetSingletonManaged<TerrainWorld>() is not { } terrain)
        {
            return;
        }

        if (!ReferenceEquals(_world, world) || !ReferenceEquals(_terrain, terrain))
        {
            Rebuild(world, terrain);
        }

        if (_query is null)
        {
            if (!world.IsComponentTypeRegistered<DoorState>())
            {
                return;   // no door entity can exist yet
            }

            _query = world.Query().With<DoorState>().WithManaged<TerrainObjectKey>().Build();
        }

        foreach (var e in _query)
        {
            int slot = e.Index < _slotOf.Length ? _slotOf[e.Index] - 1 : -1;
            if (slot < 0 || _entityOf[slot] != e)
            {
                slot = Resolve(world, e);
                if (slot < 0)
                {
                    continue;   // a key the terrain does not list
                }
            }

            var live = world.GetComponentRO<DoorState>(e).State;
            if ((byte)live != _sent[slot])
            {
                _sent[slot] = (byte)live;
                Sent++;
                string key = slot < terrain.Doors.Count ? terrain.Doors[slot].Key : _frameKeys[slot - terrain.Doors.Count];
                inbound.Enqueue(new HrotDoorState(key, PivotEnum<HrotDoorStateKind>.Of(live), simTime));
            }
        }
    }

    private void Rebuild(EntityRepository world, TerrainWorld terrain)
    {
        _world = world;
        _terrain = terrain;
        _query = null;
        _index.Clear();
        _frameKeys.Clear();
        int n = terrain.Doors.Count;
        _sent = new byte[n];
        _entityOf = new Entity[n];
        Array.Clear(_slotOf);
        for (int i = 0; i < n; i++)
        {
            _index[terrain.Doors[i].Key] = i;
            _sent[i] = (byte)terrain.Doors[i].Initial;
        }
    }

    private int Resolve(EntityRepository world, Entity e)
    {
        string key = world.GetComponent<TerrainObjectKey>(e).Key;
        if (!_index.TryGetValue(key, out int slot))
        {
            if (!FrameDoors.TryParse(key, out _, out _))
            {
                return -1;
            }

            slot = _sent.Length;
            Array.Resize(ref _sent, slot + 1);
            Array.Resize(ref _entityOf, slot + 1);
            _sent[slot] = Never;
            _index[key] = slot;
            _frameKeys.Add(key);
        }

        _entityOf[slot] = e;
        if (e.Index >= _slotOf.Length)
        {
            Array.Resize(ref _slotOf, Math.Max(_slotOf.Length * 2, e.Index + 1));
        }

        _slotOf[e.Index] = slot + 1;
        return slot;
    }
}

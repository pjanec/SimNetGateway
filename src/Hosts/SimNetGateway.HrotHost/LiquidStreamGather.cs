using Fdp.Core;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-050 (T-116): the liquid streams (a hose's water, a flamethrower's burning fuel) as STATE, the sibling of <see cref="FlameJetGather"/>. HROT traces the arc once and replicates it as <c>LiquidStream</c> on the thrower; this gather
/// copies it field for field when HROT's own <c>SameAs</c> says it changed (<c>Active</c> 0 is a change like any other) and names it removed when the thrower or its component goes. <c>Building</c> goes out as the client's key
/// (<c>BuildingDamages.KeyOf</c>, the key <c>BuildingDamage</c> and <c>BuildingPanels</c> use; empty = none), made once per building and terrain. A steady gather allocates nothing. Main thread only.
/// </summary>
internal sealed class LiquidStreamGather
{
    private sealed class Book
    {
        public LiquidStream Sent;
        public string Key = string.Empty;
        public bool Seen;
    }

    private readonly Dictionary<int, Book> _book = new();
    private readonly List<int> _gone = new();
    private readonly Dictionary<int, string> _keys = new();
    private EntityRepository? _queryWorld;
    private EntityQuery? _query;
    private TerrainWorld? _terrain;

    public void Clear()
    {
        _book.Clear();
        _keys.Clear();
        _terrain = null;
    }

    public void Gather(EntityRepository world, InMemoryInbound inbound)
    {
        Bind(world);
        foreach (var b in _book.Values)
        {
            b.Seen = false;
        }

        var terrain = world.HasSingletonManaged<TerrainWorld>() ? world.GetSingletonManaged<TerrainWorld>() : null;
        bool newTerrain = !ReferenceEquals(terrain, _terrain);
        if (newTerrain)
        {
            _terrain = terrain;
            _keys.Clear();   // building indices are the terrain's
        }

        if (_query is not null)
        {
            foreach (var e in _query)
            {
                int id = world.GetComponentRO<NetworkIdentity>(e).Value;
                if (id == 0)
                {
                    continue;
                }

                var s = world.GetComponentRO<LiquidStream>(e);
                bool known = _book.TryGetValue(id, out var book);
                if (known)
                {
                    book!.Seen = true;
                    if (book.Sent.SameAs(in s) && !(newTerrain && KeyOf(s.Building) != book.Key))
                    {
                        continue;
                    }
                }
                else
                {
                    _book[id] = book = new Book { Seen = true };
                }

                book!.Sent = s;
                book.Key = KeyOf(s.Building);
                inbound.Enqueue(Map(id, in s, book.Key));
            }
        }

        _gone.Clear();
        foreach (var (id, b) in _book)
        {
            if (!b.Seen)
            {
                _gone.Add(id);
            }
        }

        foreach (int id in _gone)
        {
            _book.Remove(id);
            inbound.Enqueue(new HrotLiquidStreamRemoved(id));
        }
    }

    /// <summary>The key of HROT's building <paramref name="building"/> of the current terrain; empty for none (-1) or an index the terrain does not have.</summary>
    private string KeyOf(int building)
    {
        if (_terrain is null || (uint)building >= (uint)WallGroups.Count(_terrain))
        {
            return string.Empty;
        }

        if (!_keys.TryGetValue(building, out var key))
        {
            _keys[building] = key = BuildingDamages.KeyOf(_terrain, building);
        }

        return key;
    }

    private static HrotLiquidStream Map(int id, in LiquidStream s, string building)
    {
        var origin = s.Origin.AsVector3;
        var landing = s.Landing.AsVector3;
        return new HrotLiquidStream(id, s.Active != 0, PivotEnum<HrotStreamKind>.Of((FlameJets.StreamKind)s.Kind), s.Mount, PivotEnum<HrotStreamLanding>.Of((StreamLanding)s.LandedOn),
            new HrotVec3(origin.X, origin.Y, origin.Z), new HrotVec3(s.Velocity.X, s.Velocity.Y, s.Velocity.Z), s.FlightSeconds, new HrotVec3(landing.X, landing.Y, landing.Z), building, s.Room,
            s.FlowLps, s.SplashRadiusM, s.Intensity, s.BurnSeconds, s.HalfAngleRad);
    }

    private void Bind(EntityRepository world)
    {
        if (_query is not null && ReferenceEquals(_queryWorld, world))
        {
            return;
        }

        _queryWorld = world;
        _query = null;
        if (!world.IsComponentTypeRegistered<LiquidStream>() || !world.IsComponentTypeRegistered<NetworkIdentity>())
        {
            return;
        }

        // the gateway's own DIS replicas are not HROT's to report
        var query = world.Query().With<LiquidStream>().With<NetworkIdentity>();
        _query = world.IsComponentTypeRegistered<ReplicationRoute>() ? query.Without<ReplicationRoute>().Build() : query.Build();
    }
}

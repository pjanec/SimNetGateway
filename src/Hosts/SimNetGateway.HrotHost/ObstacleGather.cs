using Fdp.Core;
using System.Numerics;
using Fdp.Toolkit.Navigation;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-035 (T-084): the size of a roadblock. A static obstacle of the SOLID kind (a sandbag wall, a concrete block, a jersey barrier, a barrel, a crate, a parked car, a guard booth) is an entity the adapter already publishes
/// (<c>Entity</c> + <c>EntityState</c>; a bulldozer's push drains its health, <c>ObstacleRemovalSystem</c> removes it at zero, so the removal reaches the client). What the entity does not say is its per-instance
/// <c>ObstacleShape</c> (Length along the heading, Width across, Height; <c>[PerInstanceValue]</c>: a scenario may stretch a wall), which is what this gather sends as <c>HrotObstacle</c>. HROT's prism
/// (<c>TerrainObstacles.PrismOf</c>) centres the box on the entity in plan and runs it from the entity's Z up by Height. A laid bridge (WalkableDeck) is no box: it has <see cref="DeckGather"/>.
/// Same bookkeeping as the deck (<see cref="PerEntitySent{TInputs}"/>), a steady obstacle allocates nothing and sends nothing.
/// DD-045: a PLACED LADDER (<c>ObstacleKind.Ladder</c>, TKB 8827) is the same kind of entity with the same shape (its Height is its reach) and also says where its ends are: HROT's own
/// <c>LadderLinks.TryPlaced</c> over the merged <c>TerrainWorld</c> (the entity is matched in <c>PlacedLadders</c>). The ends are computed once per terrain INSTANCE (a re-bake - a wall collapsing, a scenario edit - is a new
/// instance) and kept, so a steady frame does no search. Main thread only.
/// </summary>
internal sealed class ObstacleGather
{
    private readonly record struct Inputs(float Length, float Width, float Height, bool LadderLinked, Vector3 LadderFoot, Vector3 LadderTop);

    private readonly record struct Ends(bool Linked, Vector3 Foot, Vector3 Top);

    private static readonly Func<int, HrotObstacleEnded> Ended = id => new HrotObstacleEnded(id);

    private readonly PerEntitySent<Inputs> _sent = new();
    private readonly Dictionary<int, Ends> _ends = new();
    private TerrainWorld? _terrain;

    public void Clear()
    {
        _sent.Clear();
        _ends.Clear();
        _terrain = null;
    }

    /// <summary>Is <paramref name="e"/> a solid static obstacle (a box with a shape) or a placed ladder (its shape: Height = its reach)? A walkable deck is neither.</summary>
    public static bool IsSolid(EntityRepository world, Entity e) =>
        world.IsComponentTypeRegistered<StaticObstacle>() && world.IsComponentTypeRegistered<ObstacleShape>() && world.HasComponent<StaticObstacle>(e) && world.HasComponent<ObstacleShape>(e)
        && world.GetComponentRO<StaticObstacle>(e).Kind is ObstacleKind.Solid or ObstacleKind.Ladder;

    public void Begin() => _sent.Begin();

    /// <summary>The ends of a placed ladder: HROT's <c>LadderLinks.TryPlaced</c> over the world's <c>PlacedLadders</c> entry for the entity (nothing there yet: not linked, zero ends). Cached per terrain instance.</summary>
    private Ends EndsOf(EntityRepository world, Entity e, int id)
    {
        TerrainWorld? terrain = world.HasSingletonManaged<TerrainWorld>() ? world.GetSingletonManaged<TerrainWorld>() : null;
        if (!ReferenceEquals(terrain, _terrain))
        {
            _terrain = terrain;
            _ends.Clear();
        }

        if (terrain is null)
        {
            return default;
        }

        if (!_ends.TryGetValue(id, out var ends))
        {
            var placed = terrain.PlacedLadders;
            for (int i = 0; i < placed.Count; i++)
            {
                if (placed[i].Entity == e)
                {
                    bool linked = LadderLinks.TryPlaced(terrain, placed[i], out var foot, out var top);
                    ends = new Ends(linked, foot, top);
                    break;
                }
            }

            _ends[id] = ends;
        }

        return ends;
    }

    public void Gather(EntityRepository world, Entity e, int id, InMemoryInbound inbound)
    {
        var shape = world.GetComponentRO<ObstacleShape>(e);
        var ends = world.GetComponentRO<StaticObstacle>(e).Kind == ObstacleKind.Ladder ? EndsOf(world, e, id) : default;
        var now = new Inputs(shape.Length, shape.Width, shape.Height, ends.Linked, ends.Foot, ends.Top);
        if (!_sent.Changed(id, in now))
        {
            return;
        }

        inbound.Enqueue(new HrotObstacle(id, now.Length, now.Width, now.Height, now.LadderLinked, new HrotVec3(now.LadderFoot.X, now.LadderFoot.Y, now.LadderFoot.Z), new HrotVec3(now.LadderTop.X, now.LadderTop.Y, now.LadderTop.Z)));
    }

    /// <summary>Obstacles not seen this frame are gone (pushed down to zero health and removed, or left the world): sent ended once.</summary>
    public void End(InMemoryInbound inbound)
    {
        _sent.End(inbound, Ended);
    }
}

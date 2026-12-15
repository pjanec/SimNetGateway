using Fdp.Core;
using Fdp.Toolkit.Physics.BodyParts;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-039 (T-091, P-4, R-164): the marks on a body as STATE. Per published entity with HROT's <c>HitMarks</c> (the muscle's ring of the last 24 marks, replicated to every node) the gather sends <see cref="HrotHitMarks"/> - <c>NextSeq</c> and each
/// mark in the ring (sequence, part, the point inside the part's box un-quantised by HROT's own <c>HitMarks.Unquantise</c>, face, kind) - once when the entity is first seen and then ONLY when <c>NextSeq</c> changes (HROT writes a mark by
/// advancing it). HROT draws marks on persons only (<c>MarkStains</c>: part below <c>PersonPart.Count</c>); the gather sends what the ring holds. A steady frame allocates nothing (the input is one number); the message is built on a change.
/// An entity that loses its ring or leaves the world is sent ended once. Main thread only.
/// </summary>
internal sealed class HitMarksGather
{
    private readonly record struct Inputs(int NextSeq);

    private static readonly Func<int, HrotHitMarksEnded> Ended = id => new HrotHitMarksEnded(id);

    private readonly PerEntitySent<Inputs> _sent = new();

    public void Clear() => _sent.Clear();

    public void Begin() => _sent.Begin();

    /// <summary>Gathers one published entity (the adapter's loop calls it for every one); <paramref name="id"/> is its network id.</summary>
    public void Gather(EntityRepository world, Entity e, int id, InMemoryInbound inbound)
    {
        if (!world.IsComponentTypeRegistered<HitMarks>() || !world.HasComponent<HitMarks>(e))
        {
            return;
        }

        ref readonly var ring = ref world.GetComponentRO<HitMarks>(e);
        var now = new Inputs(ring.NextSeq);
        if (!_sent.Changed(id, in now))
        {
            return;
        }

        int count = ring.Count;
        var marks = new HrotHitMark[count];
        int written = 0;
        for (int seq = ring.NextSeq - count; seq < ring.NextSeq; seq++)   // oldest first
        {
            if (ring.TryGet(seq, out byte part, out var local, out byte face, out var kind))
            {
                var place = HitMarkPlace.Of(world, e, part, local, ring.BoxOf(seq), ring.DirOf(seq));   // HROT's ONE rule: the plan the part belongs to, its frame and the point in metres there (CE-11113)
                marks[written++] = new HrotHitMark(seq, PartOf(in place), local.X, local.Y, local.Z, face, PivotEnum<HrotHitMarkKind>.Of(kind),
                    PivotEnum<HrotMarkFrame>.Of(place.Frame), place.Metres.X, place.Metres.Y, place.Metres.Z, place.Dir.X, place.Dir.Y, place.Dir.Z);   // T-100 (CE-11119): the round's travel in the mark's frame
            }
        }

        if (written < count)
        {
            Array.Resize(ref marks, written);
        }

        inbound.Enqueue(new HrotHitMarks(id, ring.NextSeq, marks));
    }

    /// <summary>The contract's part by the struck body's PLAN (T-099): a person's table only for a person; a part the plan does not have is Unknown, never a person name.</summary>
    internal static HrotBodyPart PartOf(in HitMarkPlacement p) => p.Plan switch
    {
        BodyPlan.Person => HudGather.BodyPartOf(p.Part),
        BodyPlan.TrackedVehicle or BodyPlan.WheeledVehicle => p.Part switch
        {
            VehiclePart.Hull => HrotBodyPart.VehicleHull, VehiclePart.Turret => HrotBodyPart.VehicleTurret, VehiclePart.Gun => HrotBodyPart.VehicleGun,
            VehiclePart.RunningGearL => HrotBodyPart.VehicleRunningGearL, VehiclePart.RunningGearR => HrotBodyPart.VehicleRunningGearR, VehiclePart.Engine => HrotBodyPart.VehicleEngine,
            _ => HrotBodyPart.Unknown,
        },
        BodyPlan.WeaponSystem => p.Part switch
        {
            WeaponPart.Mount => HrotBodyPart.WeaponMount, WeaponPart.Traverse => HrotBodyPart.WeaponTraverse, WeaponPart.Weapon => HrotBodyPart.WeaponWeapon,
            _ => HrotBodyPart.Unknown,
        },
        BodyPlan.Rotorcraft or BodyPlan.FixedWing => p.Part switch
        {
            AircraftPart.Fuselage => HrotBodyPart.AircraftFuselage, AircraftPart.Cockpit => HrotBodyPart.AircraftCockpit, AircraftPart.Wing => HrotBodyPart.AircraftWing,
            AircraftPart.Engine => HrotBodyPart.AircraftEngine, AircraftPart.Tail => HrotBodyPart.AircraftTail, AircraftPart.Turret => HrotBodyPart.AircraftTurret,
            AircraftPart.Gun => HrotBodyPart.AircraftGun, AircraftPart.Stores => HrotBodyPart.AircraftStores,
            _ => HrotBodyPart.Unknown,
        },
        _ => HrotBodyPart.Unknown,
    };

    /// <summary>Entities not seen this frame are ended once.</summary>
    public void End(InMemoryInbound inbound) => _sent.End(inbound, Ended);
}

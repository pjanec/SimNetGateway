using SimNetGateway.Engine;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-046 (T-110) in the plugin, over real DDS: a layout's merged marks and door indices, the vehicle's layout key, the man aboard, and a vehicle's breach under <c>frame/&lt;id&gt;</c>.</summary>
public class DpsMovingBuildingTests
{
    private static readonly long TankDis = new DisTypeCode(1, 1, 225, 1, 1, 3, 0).Pack();
    private static readonly long PersonDis = new DisTypeCode(3, 1, 225, 1, 1, 0, 0).Pack();

    private static HrotEntityState State(int id, long dis, double simTime = 1.0) =>
        new(id, 103, dis, "x", 1, 0, new HrotVec3(1, 2, 0), HrotQuat.Identity, HrotVec3.Zero, HrotVec3.Zero, 100, 100, simTime, HrotStance.Standing, HrotWeaponPosture.None, HrotVec3.Zero, HrotInjury.Ok);

    [Fact]
    public void A_layout_carries_merged_and_door_indices_through_its_chunks()
    {
        var panels = Enumerable.Range(0, 300).Select(i => new HrotBuildingPanel(i, 0, i + 1, 0, 0, 2, 0.1f, 0, "hull-side", i, 1, i % 2 == 0)).ToList();
        var openings = Enumerable.Range(0, 300).Select(i => new HrotBuildingOpening(HrotOpeningKind.Door, 1, 1, 0, 2, false, "", i % 3 == 0 ? -1 : i)).ToList();
        var walkables = Enumerable.Range(0, 3).Select(i => new HrotBuildingWalkable(HrotWalkableKind.Slab, i * 3, 3, i * 3, 3, i == 1)).ToList();
        var vertices = Enumerable.Range(0, 9).Select(i => new HrotVec3(i, 0, 0)).ToList();
        var triangles = Enumerable.Range(0, 9).Select(i => i % 3).ToList();
        var chunks = DpsTerrainOutbound.Chunk(new HrotBuildingPanels("coast/frame/lcm-well", "frame/lcm-well", "lcm-well", 0, 1, panels, openings, walkables, vertices, triangles));

        Assert.True(chunks.Count > 1);
        Assert.Equal(panels.Select(p => p.Merged), chunks.SelectMany(c => c.Panels).Select(p => p.Merged));
        Assert.Equal(openings.Select(o => o.DoorIndex), chunks.SelectMany(c => c.Openings).Select(o => o.DoorIndex));
        Assert.Equal(walkables.Select(w => w.Merged), chunks.SelectMany(c => c.Walkables).Select(w => w.Merged));
    }

    [Fact]
    public void The_vehicle_look_the_rider_and_the_vehicles_breach_reach_the_station()
    {
        uint domain = Watch.NewDomain();
        using var looks = new Watch.Watch<D.VehicleLook>(domain, "station-1", e => e.EntityId.ToString());
        using var people = new Watch.Watch<D.PersonState>(domain, "station-1", e => e.EntityId.ToString());
        using var damage = new Watch.Watch<D.BuildingDamage>(domain, "station-1", e => e.Building);
        using var rig = new Rig(domain);
        rig.Send(State(2001, TankDis));
        rig.Send(State(1201, PersonDis));

        rig.Send(new HrotVehicleLook(2001, HrotKillKind.None, false, false, false, 0u, [], [], Layout: "coast/frame/lcm-well"));
        var detail = new HrotPersonDetail(1201, HrotStance.Standing, 1f, HrotHeldItem.None, 0, HrotVec3.Zero, false, 0f, HrotGesture.None, HrotAction.None, 0, HrotActionState.None, 0, 0, HrotSeatRole.None, HrotCarryMode.None,
            AboardVehicle: 2001, AboardLocal: new HrotVec3(1.5, -0.5, 0.27), AboardYaw: 0.75f);
        rig.Send(detail);
        rig.Send(new HrotBuildingDamage("frame/2001", false, [new HrotBreach(2, 1, 2, 0, 1, HrotBreachKind.Hole, 3.0, default, HrotBreachCause.Detonation, 1f, 7, new HrotVec3(1, 2, 3), new HrotVec3(0, 1, 0))], []));

        Assert.True(looks.Until(w => w.Alive.ContainsKey("2001")) && people.Until(w => w.Alive.ContainsKey("1201")) && damage.Until(w => w.Alive.ContainsKey("frame/2001")));
        Assert.Equal("coast/frame/lcm-well", looks.Alive["2001"].Layout);
        var p = people.Alive["1201"];
        Assert.Equal((2001, 1.5, -0.5, 0.27, 0.75f), (p.AboardVehicleId, p.AboardLocal.X, p.AboardLocal.Y, p.AboardLocal.Z, p.AboardYaw));
        Assert.Equal(2, damage.Alive["frame/2001"].Breaches[0].Panel);

        // only the place aboard changes: a new sample carries it; off the vehicle: zeros
        rig.Send(detail with { AboardLocal = new HrotVec3(2.5, -0.5, 0.27) });
        Assert.True(people.Until(w => w.Alive["1201"].AboardLocal.X == 2.5));
        rig.Send(detail with { AboardYaw = 1.25f, AboardLocal = new HrotVec3(2.5, -0.5, 0.27) });
        Assert.True(people.Until(w => w.Alive["1201"].AboardYaw == 1.25f));
        rig.Send(detail with { AboardVehicle = 0, AboardLocal = default, AboardYaw = 0f });
        Assert.True(people.Until(w => w.Alive["1201"].AboardVehicleId == 0));
        Assert.Equal((0.0, 0f), (people.Alive["1201"].AboardLocal.X, people.Alive["1201"].AboardYaw));

        rig.Send(new HrotBuildingDamage("frame/2001", false, [], []));
        Assert.True(damage.Until(w => !w.Alive.ContainsKey("frame/2001")));
    }
}

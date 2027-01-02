using SimNetGateway.Engine;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-053 (T-123) in the plugin, over real DDS: the boarding crossing's kind, door and side, and the searchlight on the vehicle's look.</summary>
public class DpsBoardingTests
{
    private static readonly long ManDis = new DisTypeCode(3, 1, 225, 1, 0, 0, 0).Pack();
    private static readonly long VanDis = new DisTypeCode(1, 1, 0, 81, 211, 0, 0).Pack();

    private static HrotEntityState State(int id, long dis)
        => new(id, 419, dis, "x", 1, 0, HrotVec3.Zero, HrotQuat.Identity, HrotVec3.Zero, HrotVec3.Zero, 100, 100, 1.0, HrotStance.Standing, HrotWeaponPosture.None, HrotVec3.Zero, HrotInjury.Ok);

    [Fact]
    public void The_boarding_crossing_reaches_the_station_and_the_door_or_the_side_alone_is_a_new_sample()
    {
        uint domain = Watch.NewDomain();
        using var people = new Watch.Watch<D.PersonState>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain, heartbeatSeconds: 1000);
        rig.Send(State(1201, ManDis));
        var detail = new HrotPersonDetail(1201, HrotStance.Standing, 1f, HrotHeldItem.None, 0, HrotVec3.Zero, false, 0f, HrotGesture.None, HrotAction.None, 0, HrotActionState.None, 0, 0, HrotSeatRole.None, HrotCarryMode.None,
            LinkKind: HrotTraversalKind.EnterVehicle, LinkDuration: 2f, LinkOpeningId: 0, LinkSide: HrotVehicleSide.Left, LinkVehicleId: 2001);
        rig.Send(detail);
        Assert.True(people.Until(w => w.Alive.ContainsKey("1201") && w.Alive["1201"].LinkKind == D.TraversalKind.TraversalKindEnterVehicle));
        Assert.Equal(((byte)0, D.VehicleSide.VehicleSideLeft, 2001), (people.Alive["1201"].LinkOpeningId, people.Alive["1201"].LinkSide, people.Alive["1201"].LinkVehicleId));

        int samples = people.Events.Count;
        rig.Send(detail);
        rig.Send(detail with { LinkOpeningId = 1 });
        Assert.True(people.Until(w => w.Alive["1201"].LinkOpeningId == 1));
        Assert.Equal(samples + 1, people.Events.Count);   // the unchanged one sent nothing
        rig.Send(detail with { LinkOpeningId = 1, LinkSide = HrotVehicleSide.Right });
        Assert.True(people.Until(w => w.Alive["1201"].LinkSide == D.VehicleSide.VehicleSideRight));
        samples = people.Events.Count;
        rig.Send(detail with { LinkOpeningId = 1, LinkSide = HrotVehicleSide.Right, LinkVehicleId = 2002 });   // the vehicle alone
        Assert.True(people.Until(w => w.Alive["1201"].LinkVehicleId == 2002));
        Assert.Equal(samples + 1, people.Events.Count);
        rig.Send(detail with { LinkKind = HrotTraversalKind.ExitVehicle, LinkOpeningId = 1, LinkSide = HrotVehicleSide.Right });
        Assert.True(people.Until(w => w.Alive["1201"].LinkKind == D.TraversalKind.TraversalKindExitVehicle));
        rig.Send(detail with { LinkKind = HrotTraversalKind.Walk, LinkDuration = 0f, LinkOpeningId = HrotPersonDetail.NoOpening, LinkSide = HrotVehicleSide.None, LinkVehicleId = 0 });
        Assert.True(people.Until(w => w.Alive["1201"].LinkKind == D.TraversalKind.TraversalKindWalk && w.Alive["1201"].LinkOpeningId == 255 && w.Alive["1201"].LinkSide == D.VehicleSide.VehicleSideNone && w.Alive["1201"].LinkVehicleId == 0));
    }

    [Fact]
    public void A_talking_man_and_whom_he_talks_with_reach_the_station()
    {
        uint domain = Watch.NewDomain();
        using var people = new Watch.Watch<D.PersonState>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain, heartbeatSeconds: 1000);
        rig.Send(State(1201, ManDis));
        var detail = new HrotPersonDetail(1201, HrotStance.Standing, 1f, HrotHeldItem.None, 0, HrotVec3.Zero, false, 0f, HrotGesture.Talking, HrotAction.None, 0, HrotActionState.None, 0, 0, HrotSeatRole.None, HrotCarryMode.None, TalkPartnerId: 1202);
        rig.Send(detail);
        Assert.True(people.Until(w => w.Alive.ContainsKey("1201") && w.Alive["1201"].Gesture == D.Gesture.GestureTalking));
        Assert.Equal(1202, people.Alive["1201"].TalkPartnerId);

        int samples = people.Events.Count;
        rig.Send(detail);
        rig.Send(detail with { TalkPartnerId = 1203 });   // the partner alone
        Assert.True(people.Until(w => w.Alive["1201"].TalkPartnerId == 1203));
        Assert.Equal(samples + 1, people.Events.Count);   // the unchanged one sent nothing
        rig.Send(detail with { Gesture = HrotGesture.SittingTalking, TalkPartnerId = 0 });
        Assert.True(people.Until(w => w.Alive["1201"].Gesture == D.Gesture.GestureSittingTalking && w.Alive["1201"].TalkPartnerId == 0));
    }

    [Fact]
    public void The_look_carries_the_searchlight_aim()
    {
        uint domain = Watch.NewDomain();
        using var looks = new Watch.Watch<D.VehicleLook>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain);
        rig.Send(State(2001, VanDis));
        var look = new HrotVehicleLook(2001, HrotKillKind.None, false, false, false, 0b100u, [], [], SearchAz: 1.25f, SearchEl: -0.5f);
        rig.Send(look);
        Assert.True(looks.Until(w => w.Alive.ContainsKey("2001")));
        Assert.Equal((1.25f, -0.5f), (looks.Alive["2001"].SearchAz, looks.Alive["2001"].SearchEl));
        rig.Send(look with { SearchEl = 0.25f });
        Assert.True(looks.Until(w => w.Alive["2001"].SearchEl == 0.25f));
    }
}

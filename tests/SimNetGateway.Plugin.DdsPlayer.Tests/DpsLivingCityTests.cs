using SimNetGateway.Engine;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-051 (T-117) in the plugin, over real DDS: the look's beacon and siren, and a living-city gesture on the person's state.</summary>
public class DpsLivingCityTests
{
    private static readonly long VanDis = new DisTypeCode(1, 1, 0, 81, 211, 0, 0).Pack();

    private static readonly long ManDis = new DisTypeCode(3, 1, 225, 1, 0, 0, 0).Pack();

    [Fact]
    public void The_look_carries_the_beacon_and_the_siren_over_DDS()
    {
        uint domain = Watch.NewDomain();
        using var looks = new Watch.Watch<D.VehicleLook>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain);
        rig.Send(new HrotEntityState(2001, 419, VanDis, "Ambulance", 1, 0, HrotVec3.Zero, HrotQuat.Identity, HrotVec3.Zero, HrotVec3.Zero, 100, 100, 1.0, HrotStance.Standing, HrotWeaponPosture.None, HrotVec3.Zero, HrotInjury.Ok));
        var look = new HrotVehicleLook(2001, HrotKillKind.None, false, false, false, 1u << 9, [], [], EmergencyBeacon: true, Siren: true);
        rig.Send(look);
        Assert.True(looks.Until(w => w.Alive.ContainsKey("2001")));
        Assert.Equal((true, true, 1u << 9), (looks.Alive["2001"].EmergencyBeacon, looks.Alive["2001"].Siren, looks.Alive["2001"].LightMask));
        rig.Send(look with { Siren = false });
        Assert.True(looks.Until(w => !w.Alive["2001"].Siren && w.Alive["2001"].EmergencyBeacon));
        rig.Send(look with { EmergencyBeacon = false, Siren = false });
        Assert.True(looks.Until(w => !w.Alive["2001"].EmergencyBeacon));
    }

    [Fact]
    public void The_person_state_carries_the_knockdown_time_and_an_extension_or_the_rise_alone_is_a_sample()
    {
        uint domain = Watch.NewDomain();
        using var people = new Watch.Watch<D.PersonState>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain);
        rig.Send(new HrotEntityState(1201, 419, ManDis, "Man", 1, 0, HrotVec3.Zero, HrotQuat.Identity, HrotVec3.Zero, HrotVec3.Zero, 100, 100, 1.0, HrotStance.Standing, HrotWeaponPosture.None, HrotVec3.Zero, HrotInjury.Ok));
        var detail = new HrotPersonDetail(1201, HrotStance.Standing, 1f, HrotHeldItem.None, 0, HrotVec3.Zero, false, 0f, HrotGesture.None, HrotAction.None, 0, HrotActionState.None, 0, 0, HrotSeatRole.None, HrotCarryMode.None,
            KnockedDownUntil: 4.5);
        rig.Send(detail);
        Assert.True(people.Until(w => w.Alive.ContainsKey("1201") && w.Alive["1201"].KnockedDownUntil == 4.5));
        rig.Send(detail with { KnockedDownUntil = 6.25 });
        Assert.True(people.Until(w => w.Alive["1201"].KnockedDownUntil == 6.25));
        rig.Send(detail with { KnockedDownUntil = 0.0 });
        Assert.True(people.Until(w => w.Alive["1201"].KnockedDownUntil == 0.0));
        rig.Send(detail with { KnockedDownUntil = 0.0, StunnedUntil = 7.1 });   // the stun alone
        Assert.True(people.Until(w => w.Alive["1201"].StunnedUntil == 7.1));
        rig.Send(detail with { KnockedDownUntil = 0.0, StunnedUntil = 7.1, IrritatedUntil = 9.5 });   // the irritant alone
        Assert.True(people.Until(w => w.Alive["1201"].IrritatedUntil == 9.5 && w.Alive["1201"].StunnedUntil == 7.1));
    }
}

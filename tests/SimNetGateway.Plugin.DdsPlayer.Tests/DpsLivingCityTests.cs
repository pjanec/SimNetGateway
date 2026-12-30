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
}

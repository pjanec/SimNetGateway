using SimNetGateway.Engine;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-049 (T-114) in the plugin: the cargo drop's fields reach the station on the vehicle's look, field for field.</summary>
public class DpsCargoDropTests
{
    [Fact]
    public void The_look_carries_the_cargo_drop_over_DDS()
    {
        uint domain = Watch.NewDomain();
        using var looks = new Watch.Watch<D.VehicleLook>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain);
        rig.Send(new HrotEntityState(2001, 103, new DisTypeCode(1, 1, 225, 1, 1, 3, 0).Pack(), "jeep", 1, 0, HrotVec3.Zero, HrotQuat.Identity, HrotVec3.Zero, HrotVec3.Zero, 100, 100, 1.0, HrotStance.Standing, HrotWeaponPosture.None, HrotVec3.Zero, HrotInjury.Ok));
        var look = new HrotVehicleLook(2001, HrotKillKind.None, false, false, false, 0u, [], [], DescentKind: HrotDescentKind.CargoDrop, DescentPhase: HrotDescentPhase.Deploying, DescentPhaseStart: 20.5, CanopyOpenSeconds: 4f,
            CargoRigged: true, CargoFailedCanopies: 1, CargoDeRig01: 0.25f, CargoTouchedDown: true);
        rig.Send(look);
        Assert.True(looks.Until(w => w.Alive.ContainsKey("2001")));
        var v = looks.Alive["2001"];
        Assert.Equal((D.DescentKind.DescentKindCargoDrop, D.DescentPhase.DescentPhaseDeploying, 20.5, 4f, true, (byte)1, 0.25f, true),
            (v.DescentKind, v.DescentPhase, v.DescentPhaseStart, v.CanopyOpenSeconds, v.CargoRigged, v.CargoFailedCanopies, v.CargoDeRig01, v.CargoTouchedDown));
        rig.Send(look with { DescentKind = HrotDescentKind.None, DescentPhase = HrotDescentPhase.Exit, DescentPhaseStart = 0.0, CanopyOpenSeconds = 0f, CargoRigged = false, CargoFailedCanopies = 0, CargoDeRig01 = 1f, CargoTouchedDown = false });
        Assert.True(looks.Until(w => w.Alive["2001"].DescentKind == D.DescentKind.DescentKindNone && !w.Alive["2001"].CargoRigged && w.Alive["2001"].CargoDeRig01 == 1f));
    }
}

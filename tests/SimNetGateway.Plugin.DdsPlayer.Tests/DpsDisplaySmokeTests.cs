using SimNetGateway.Engine;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-048 (T-113) in the plugin: the smoke on the vehicle's look reaches the station, and the control frame's smoke fields reach the seat's station.</summary>
public class DpsDisplaySmokeTests
{
    private static readonly long JetDis = new DisTypeCode(1, 2, 106, 40, 200, 0, 0).Pack();

    [Fact]
    public void The_look_carries_the_smoke_state_over_DDS()
    {
        uint domain = Watch.NewDomain();
        using var looks = new Watch.Watch<D.VehicleLook>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain);
        rig.Send(new HrotEntityState(2001, 419, JetDis, "MB-339", 1, 0, HrotVec3.Zero, HrotQuat.Identity, HrotVec3.Zero, HrotVec3.Zero, 100, 100, 1.0, HrotStance.Standing, HrotWeaponPosture.None, HrotVec3.Zero, HrotInjury.Ok));
        var look = new HrotVehicleLook(2001, HrotKillKind.None, false, false, false, 0u, [], [], DisplaySmokeOn: true, DisplaySmokeRgba: 0x00A000FFu, DisplaySmokeSince: 41.5);
        rig.Send(look);
        Assert.True(looks.Until(w => w.Alive.ContainsKey("2001")));
        var v = looks.Alive["2001"];
        Assert.Equal((true, 0x00A000FFu, 41.5), (v.DisplaySmokeOn, v.DisplaySmokeRgba, v.DisplaySmokeSince));
        rig.Send(look with { DisplaySmokeRgba = 0xC00000FFu, DisplaySmokeSince = 50.0 });
        Assert.True(looks.Until(w => w.Alive["2001"].DisplaySmokeRgba == 0xC00000FFu && w.Alive["2001"].DisplaySmokeSince == 50.0));
    }

    [Fact]
    public void The_control_frames_smoke_fields_reach_the_station_field_for_field()
    {
        var control = DpsInbound.ToControl(new D.ControlFrame { SmokeSeq = 9, SmokeTarget = 2001, SmokeOn = true, SmokeRgba = 0x00A000FFu });
        Assert.Equal(((byte)9, 2001, true, 0x00A000FFu), (control.SmokeSeq, control.SmokeTarget, control.SmokeOn, control.SmokeRgba));
        var none = DpsInbound.ToControl(new D.ControlFrame());
        Assert.Equal(((byte)0, 0, false, 0u), (none.SmokeSeq, none.SmokeTarget, none.SmokeOn, none.SmokeRgba));
    }
}

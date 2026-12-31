using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-052 (T-120) in the plugin, over real DDS: each blow is one sample, field for field.</summary>
public class DpsStrikeTests
{
    [Fact]
    public void Each_blow_reaches_the_station_once_field_for_field()
    {
        uint domain = Watch.NewDomain();
        using var strikes = new Watch.Watch<D.Strike>(domain, "station-1", s => s.StrikerId.ToString());
        using var rig = new Rig(domain);
        rig.Send(new HrotStrike(10.5, 2001, 2002, HrotMeleeWeapon.MeleeKnife));
        rig.Send(new HrotStrike(11.0, 2002, 0, HrotMeleeWeapon.MeleeBite));
        rig.Send(new HrotStrike(double.NaN, 3, 4, HrotMeleeWeapon.MeleeFist));   // not a time: dropped
        Assert.True(strikes.Until(w => w.Events.Count >= 2));
        Thread.Sleep(200);
        strikes.Pump();
        Assert.Equal([(10.5, 2001, 2002, D.MeleeWeapon.MeleeWeaponKnife), (11.0, 2002, 0, D.MeleeWeapon.MeleeWeaponBite)], strikes.Events.Select(s => (s.SimTime, s.StrikerId, s.TargetId, s.Weapon)));
    }
}

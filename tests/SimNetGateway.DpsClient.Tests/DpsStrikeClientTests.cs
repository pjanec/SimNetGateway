using System.Diagnostics;
using CycloneDDS.Runtime;
using SimNetGateway.DpsClient;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.DpsClient.Tests;

/// <summary>DD-052: the reference client keeps the blows it receives.</summary>
public class DpsStrikeClientTests
{
    [Fact]
    public void A_blow_is_kept_by_the_client()
    {
        uint domain = DpsTestDomains.Next();
        using var participant = new DdsParticipant(domain, defaultPartition: "st");
        using var writer = new DdsWriter<D.Strike>(participant);
        using var world = new DpsWorld(domain, "st");
        Thread.Sleep(300);   // volatile: the reader must be matched before the write
        writer.Write(new D.Strike { SimTime = 1.5, StrikerId = 7, TargetId = 8, Weapon = D.MeleeWeapon.MeleeWeaponBaton });
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 6000 && world.Strikes.Count == 0)
        {
            world.Pump();
            Thread.Sleep(20);
        }

        var s = Assert.Single(world.Strikes);
        Assert.Equal((1.5, 7, 8, D.MeleeWeapon.MeleeWeaponBaton), (s.SimTime, s.StrikerId, s.TargetId, s.Weapon));
    }
}

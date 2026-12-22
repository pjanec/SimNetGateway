using SimNetGateway.Engine;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-047 (T-112) in the plugin, over real DDS: a man's descent and a helicopter's ropes reach the station, each field alone is a new sample, and the vehicle's look is disposed with it.</summary>
public class DpsAirborneDescentTests
{
    private static readonly long TankDis = new DisTypeCode(1, 1, 225, 1, 1, 3, 0).Pack();
    private static readonly long PersonDis = new DisTypeCode(3, 1, 225, 1, 1, 0, 0).Pack();

    private static HrotEntityState State(int id, long dis) =>
        new(id, 103, dis, "x", 1, 0, new HrotVec3(1, 2, 0), HrotQuat.Identity, HrotVec3.Zero, HrotVec3.Zero, 100, 100, 1.0, HrotStance.Standing, HrotWeaponPosture.None, HrotVec3.Zero, HrotInjury.Ok);

    private static HrotPersonDetail Detail() => new(1201, HrotStance.Standing, 1f, HrotHeldItem.None, 0, HrotVec3.Zero, false, 0f, HrotGesture.None, HrotAction.None, 0, HrotActionState.None, 0, 0, HrotSeatRole.None, HrotCarryMode.None);

    [Fact]
    public void A_descent_reaches_the_station_and_each_field_alone_is_a_new_sample()
    {
        uint domain = Watch.NewDomain();
        using var people = new Watch.Watch<D.PersonState>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain, heartbeatSeconds: 1000);
        rig.Send(State(1201, PersonDis));
        var d = Detail();
        rig.Send(d);
        Assert.True(people.Until(w => w.Alive.ContainsKey("1201")));
        Assert.Equal(D.DescentKind.DescentKindNone, people.Alive["1201"].DescentKind);

        void Expect(HrotPersonDetail next, Func<D.PersonState, bool> seen)
        {
            d = next;
            rig.Send(d);
            Assert.True(people.Until(w => seen(w.Alive["1201"])), $"{d}");
        }

        Expect(d with { DescentKind = HrotDescentKind.Ejection }, p => p.DescentKind == D.DescentKind.DescentKindEjection);
        Expect(d with { DescentPhase = HrotDescentPhase.Falling }, p => p.DescentPhase == D.DescentPhase.DescentPhaseFalling);
        Expect(d with { Canopy = HrotCanopyKind.RamAir }, p => p.Canopy == D.CanopyKind.CanopyKindRamAir);
        Expect(d with { DescentPhaseStart = 61.5 }, p => p.DescentPhaseStart == 61.5);
        Expect(d with { DescentAnchor = 2001 }, p => p.DescentAnchorId == 2001);
        Expect(d with { DescentAnchorIndex = 3 }, p => p.DescentAnchorIndex == 3);
        Expect(d with { CanopyOpenSeconds = 2.5f }, p => p.CanopyOpenSeconds == 2.5f);
        Expect(Detail(), p => p.DescentKind == D.DescentKind.DescentKindNone && p.DescentAnchorId == 0 && p.CanopyOpenSeconds == 0f && p.DescentPhaseStart == 0.0);
    }

    [Fact]
    public void The_ropes_reach_the_station_and_the_look_is_disposed_with_the_vehicle()
    {
        uint domain = Watch.NewDomain();
        using var looks = new Watch.Watch<D.VehicleLook>(domain, "station-1", e => e.EntityId.ToString());
        using var rig = new Rig(domain);
        rig.Send(State(2001, TankDis));
        var anchors = new List<HrotVec3> { new(1.5, 1.6, 0.4), new(1.5, -1.6, 0.4) };
        rig.Send(new HrotVehicleLook(2001, HrotKillKind.None, false, false, false, 0u, [], [], RopesOut: true, RopeLength: 18.3f, RopeAnchors: anchors));
        Assert.True(looks.Until(w => w.Alive.ContainsKey("2001")));
        var v = looks.Alive["2001"];
        Assert.Equal((true, 18.3f), (v.RopesOut, v.RopeLength));
        Assert.Equal([(1.5f, 1.6f, 0.4f), (1.5f, -1.6f, 0.4f)], v.RopeAnchors.Select(a => (a.X, a.Y, a.Z)));

        rig.Send(new HrotVehicleLook(2001, HrotKillKind.None, false, false, false, 0u, [], []));
        Assert.True(looks.Until(w => !w.Alive["2001"].RopesOut && w.Alive["2001"].RopeAnchors.Count == 0));

        rig.Send(new HrotEntityRemoved(2001));
        Assert.True(looks.Until(w => !w.Alive.ContainsKey("2001")));
    }
}

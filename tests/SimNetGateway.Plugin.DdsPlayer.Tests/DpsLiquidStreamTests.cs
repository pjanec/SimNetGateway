using SimNetGateway.Engine;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-050 (T-116) in the plugin, over real DDS: the stream is copied field for field, <c>Active</c> false is a sample, and it is disposed exactly once when it or its thrower goes.</summary>
public class DpsLiquidStreamTests
{
    private static HrotLiquidStream Stream(int id, bool active = true) => new(id, active, HrotStreamKind.Water, 2, HrotStreamLanding.Inside, new HrotVec3(1.5, 2, 1.25), new HrotVec3(10, 0.5, 4), 0.9f, new HrotVec3(10.5, 2, 0.75),
        "range/H2", 3, 8f, 1.5f, 0.5f, 12f, 0.05f);

    [Fact]
    public void A_stream_is_copied_field_for_field_off_is_a_sample_and_it_is_disposed_once()
    {
        uint domain = Watch.NewDomain();
        using var streams = new Watch.Watch<D.LiquidStream>(domain, "station-1", s => s.EntityId.ToString());
        using var rig = new Rig(domain);
        rig.Send(Stream(2001));
        Assert.True(streams.Until(w => w.Alive.ContainsKey("2001")));
        var s = streams.Alive["2001"];
        Assert.Equal((true, D.StreamKind.StreamKindWater, (byte)2, D.StreamLanding.StreamLandingInside, 1.5, 2.0, 1.25, 10f, 0.5f, 4f, 0.9f, 10.5, 2.0, 0.75),
            (s.Active, s.Kind, s.Mount, s.LandedOn, s.Origin.X, s.Origin.Y, s.Origin.Z, s.Velocity.X, s.Velocity.Y, s.Velocity.Z, s.FlightSeconds, s.Landing.X, s.Landing.Y, s.Landing.Z));
        Assert.Equal(("range/H2", 3, 8f, 1.5f, 0.5f, 12f, 0.05f), (s.Building, s.Room, s.FlowLps, s.SplashRadiusM, s.Intensity, s.BurnSeconds, s.HalfAngleRad));

        rig.Send(Stream(2001, active: false));
        Assert.True(streams.Until(w => !w.Alive["2001"].Active));

        rig.Send(new HrotLiquidStreamRemoved(2001));
        Assert.True(streams.Until(w => !w.Alive.ContainsKey("2001")));
        rig.Send(new HrotEntityRemoved(2001));   // and the entity too: nothing left to dispose (the outbound remembers what it wrote)
        rig.Send(new HrotLiquidStreamRemoved(2001));

        rig.Send(Stream(2002));
        Assert.True(streams.Until(w => w.Alive.ContainsKey("2002")));
        rig.Send(new HrotEntityRemoved(2002));   // the thrower goes: its stream with it
        Assert.True(streams.Until(w => !w.Alive.ContainsKey("2002")));
    }
}

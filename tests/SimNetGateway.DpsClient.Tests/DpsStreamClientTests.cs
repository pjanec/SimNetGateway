using System.Diagnostics;
using CycloneDDS.Runtime;
using SimNetGateway.DpsClient;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.DpsClient.Tests;

/// <summary>DD-050: the reference client keeps the liquid streams by thrower and drops a disposed one.</summary>
public class DpsStreamClientTests
{
    [Fact]
    public void A_stream_is_kept_by_thrower_and_dropped_when_disposed()
    {
        uint domain = DpsTestDomains.Next();
        using var participant = new DdsParticipant(domain, defaultPartition: "ls");
        using var writer = new DdsWriter<D.LiquidStream>(participant);
        using var world = new DpsWorld(domain, "ls");
        bool Until(Func<bool> condition)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 6000)
            {
                world.Pump();
                if (condition())
                {
                    return true;
                }

                Thread.Sleep(20);
            }

            return false;
        }

        writer.Write(new D.LiquidStream { EntityId = 7, Active = true, Kind = D.StreamKind.StreamKindWater, FlightSeconds = 0.5f, Building = string.Empty });
        Assert.True(Until(() => world.Streams.ContainsKey(7)));
        Assert.Equal((true, 0.5f), (world.Streams[7].Active, world.Streams[7].FlightSeconds));
        writer.DisposeInstance(new D.LiquidStream { EntityId = 7, Building = string.Empty });
        Assert.True(Until(() => !world.Streams.ContainsKey(7)));
    }
}

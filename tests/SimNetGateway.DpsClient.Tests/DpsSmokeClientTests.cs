using System.Diagnostics;
using CycloneDDS.Runtime;
using SimNetGateway.DpsClient;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.DpsClient.Tests;

/// <summary>DD-048: the reference client's smoke switch - each call is a new counter value carried by the control frames.</summary>
public class DpsSmokeClientTests
{
    [Fact]
    public void SwitchSmoke_counts_and_the_next_control_frame_carries_it()
    {
        uint domain = DpsTestDomains.Next();
        using var participant = new DdsParticipant(domain, defaultPartition: "sm");
        using var reader = new DdsReader<D.ControlFrame>(participant);
        using var world = new DpsWorld(domain, "sm");
        var seen = new List<D.ControlFrame>();
        bool Until(Func<bool> condition)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 6000)
            {
                world.SendControl();
                using (var loan = reader.Take(64))
                {
                    foreach (var s in loan)
                    {
                        if (s.IsValid)
                        {
                            seen.Add(s.Data);
                        }
                    }
                }

                if (condition())
                {
                    return true;
                }

                Thread.Sleep(20);
            }

            return false;
        }

        world.SwitchSmoke(2001, true, 0x00A000FF);
        Assert.True(Until(() => seen.Any(f => f.SmokeSeq == 1)));
        var first = seen.First(f => f.SmokeSeq == 1);
        Assert.Equal((2001, true, 0x00A000FFu), (first.SmokeTarget, first.SmokeOn, first.SmokeRgba));
        world.SwitchSmoke(0, false);
        Assert.True(Until(() => seen.Any(f => f.SmokeSeq == 2)));
        var second = seen.First(f => f.SmokeSeq == 2);
        Assert.Equal((0, false, 0u), (second.SmokeTarget, second.SmokeOn, second.SmokeRgba));
    }
}

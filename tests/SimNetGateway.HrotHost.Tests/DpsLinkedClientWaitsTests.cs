using SimNetGateway.Gateway.HrotDis;
using Xunit;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// T-097 (item 4 of the Unreal lane's note): HROT's load step logged "the linked client's world is ready" with no client running, because <c>IsWorldReady</c> is true by design when nobody asks to be waited for.
/// The linked client now says whether anybody does (<c>WaitsForAnyone</c>), from the gate's <c>HasClientToWaitFor</c>; no dps side at all is "nobody" too.
/// 🔴 Mutation: the gate's answer not forwarded (always true) ⇒ the no-client rows read true ⇒ red.
/// </summary>
public class DpsLinkedClientWaitsTests
{
    private sealed class Gate : IClientWorldGate
    {
        public bool Anyone { get; set; }
        public bool HasClientToWaitFor => Anyone;
        public void BeginWorld(Guid loadId) { }
        public bool IsWorldReady(Guid loadId, out string? failure, out string? step) { failure = null; step = null; return true; }
    }

    [Fact]
    public void The_linked_client_waits_for_anyone_only_when_the_gate_has_a_client_that_asks()
    {
        var gate = new Gate();
        var client = new DpsLinkedClient(() => gate, () => null);
        Assert.False(client.WaitsForAnyone);                       // ready with no client running
        gate.Anyone = true;
        Assert.True(client.WaitsForAnyone);
        Assert.False(new DpsLinkedClient(() => null, () => null).WaitsForAnyone);   // the dps side is not running
    }
}

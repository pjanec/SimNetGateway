using CycloneDDS.Runtime;
using SimNetGateway.Engine;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Plugin.DdsPlayer;
using Xunit;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>
/// T-097 (DD-022 section 9, found live by the Unreal client): a load waited for ever for a client that was gone. MEASURED on the real rig (a client in its own process, killed with -9): with the player QoS the gateway
/// drops it in 2.0 s (the liveliness lease) - but a client whose writer died while NO ClientWorld reader existed (a world boundary rebuilt the runtime; the new reader never discovers a writer that is gone) stayed
/// in the table for ever (30 s measured, then abandoned). The table is now reconciled against the seat reader's live-writer COUNT (a state, never lost).
/// </summary>
public class DpsClientWorldReconcileTests
{
    private static D.ClientWorld Say(ulong id, uint epoch, D.ClientWorldState state, bool wait = true) =>
        new() { ClientId = id, WorldEpoch = epoch, State = state, Step = "", Reason = "", WaitForMe = wait };

    private const D.ClientWorldState Loading = D.ClientWorldState.ClientWorldStateLoading, Ready = D.ClientWorldState.ClientWorldStateReady;

    private sealed class Client : IDisposable
    {
        private readonly DdsParticipant _participant;
        private readonly DdsWriter<D.ClientWorld> _writer;

        public Client(uint domain, ulong id)
        {
            Id = id;
            _participant = new DdsParticipant(domain, defaultPartition: "station-1");
            _writer = new DdsWriter<D.ClientWorld>(_participant);
        }

        public ulong Id { get; }

        public Task<bool> Matched() => _writer.WaitForReaderAsync(TimeSpan.FromSeconds(5));

        public void Say(uint epoch, D.ClientWorldState state) => _writer.Write(DpsClientWorldReconcileTests.Say(Id, epoch, state));

        public void Dispose()
        {
            _writer.Dispose();
            _participant.Dispose();
        }
    }

    // ---- the table's own rule (no DDS) ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// A seat that holds more clients than live writers sheds the surplus - the longest silent first - but only after the surplus has stood for <see cref="DpsClientWorlds.SurplusMs"/>; a seat with enough
    /// writers loses nobody, and another seat's clients are never touched. 🔴 Mutations: the debounce dropped (a client whose sample beat its liveliness event is dropped), the oldest-first order reversed (the NEW
    /// client is dropped), the seat filter dropped (another seat's client goes).
    /// </summary>
    [Fact]
    public void A_seat_with_more_clients_than_live_writers_drops_the_longest_silent_after_the_debounce()
    {
        long now = 1000;
        var table = new DpsClientWorlds(() => now);
        table.Update(Say(1, 1, Ready), writer: 11, seat: 1);
        now += 10;
        table.Update(Say(2, 2, Ready), writer: 22, seat: 1);
        table.Update(Say(3, 2, Ready), writer: 33, seat: 2);

        Assert.Empty(table.Reconcile(1, alive: 2));            // as many writers as clients: nobody goes
        Assert.Empty(table.Reconcile(1, alive: 1));            // one too many - the surplus has just appeared
        now += DpsClientWorlds.SurplusMs - 1;
        Assert.Empty(table.Reconcile(1, alive: 1));            // not yet
        now += 2;
        Assert.Equal([1UL], table.Reconcile(1, alive: 1));     // the one heard longest ago
        Assert.Equal([2UL, 3UL], table.Clients.Select(c => c.ClientId).OrderBy(x => x).ToArray());   // the new client and the other seat's stay

        Assert.Empty(table.Reconcile(1, alive: 1));
        now += 10_000;
        Assert.Empty(table.Reconcile(1, alive: 1));            // nothing left to shed
        table.Update(Say(1, 2, Ready), writer: 11, seat: 1);   // it comes back (a live client speaks again) and is counted again
        Assert.Equal(3, table.Clients.Count);
    }

    /// <summary>T-097 (item 4): the gate says whether any client that asks to be waited for is in the table; a passive viewer (<c>WaitForMe</c> false) does not count.</summary>
    [Fact]
    public void The_gate_reports_a_client_to_wait_for_only_when_one_with_WaitForMe_is_present()
    {
        var service = (DpsHostService)new DdsPlayerPlugin().CreateHostService(new DpsSettings(), new PluginHostContext(_ => { }))!;
        var gate = (SimNetGateway.Gateway.HrotDis.IClientWorldGate)service;
        Assert.False(gate.HasClientToWaitFor);
        service.Worlds.Update(Say(5, 1, Ready, wait: false), writer: 1, seat: 1);
        Assert.False(gate.HasClientToWaitFor);
        service.Worlds.Update(Say(6, 1, Loading), writer: 2, seat: 1);
        Assert.True(gate.HasClientToWaitFor);
        service.Worlds.Remove(6);
        Assert.False(gate.HasClientToWaitFor);
        service.Dispose();
    }

    // ---- on the real rig -----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The measured defect: a client says Ready, the runtime is rebuilt (a world boundary), the client dies while NO reader exists, the next runtime's reader never learns of it. Before: it stayed in the table and
    /// blocked every later load. Now it is dropped once the new reader has discovered (the grace) and the live count says nobody is there, and the next world is ready.
    /// 🔴 Mutation: <c>Reconcile</c> not called from <c>Pump</c> ⇒ the client stays ⇒ red.
    /// </summary>
    [Fact]
    public async Task A_client_that_died_while_no_runtime_existed_is_dropped_and_the_next_load_is_not_blocked_by_it()
    {
        uint domain = DpsOutboundTests.NewDomain();
        var rig = new DpsOutboundTests.Rig(domain);
        var service = (DpsHostService)rig.Service!;
        var gone = new Client(domain, 77);
        Assert.True(await gone.Matched());
        gone.Say(1, Ready);
        Assert.True(DpsOutboundTests.WaitFor(() => { rig.Step(); return service.Worlds.Clients.Count == 1; }));
        rig.Dispose();                                           // the runtime goes: a world boundary
        gone.Dispose();                                          // the client dies - nobody is listening
        Thread.Sleep(12_000);                                    // longer than the discovery lease: a new reader will never hear of it
        using var next = new DpsOutboundTests.Rig(domain, service: service);
        Assert.Single(service.Worlds.Clients);                   // the stale entry the old table kept
        Assert.False(service.Worlds.Evaluate(2, out _, out _));  // ... and it blocks every later load
        Assert.True(DpsOutboundTests.WaitFor(() => { next.Step(); return service.Worlds.Clients.Count == 0; }, 20_000));
        Assert.True(service.Worlds.Evaluate(2, out _, out _));
    }

    /// <summary>
    /// Item 3: after the old client is gone a NEW client (another id) presents the asked epoch Ready the same second - the load must complete, not wait on its predecessor. The stale entry is the seat's surplus
    /// (two clients, one live writer) and goes, the new client's Ready counts. 🔴 Same mutation as above.
    /// </summary>
    [Fact]
    public async Task A_new_clients_ready_completes_the_load_the_dead_one_would_have_blocked()
    {
        uint domain = DpsOutboundTests.NewDomain();
        var rig = new DpsOutboundTests.Rig(domain);
        var service = (DpsHostService)rig.Service!;
        var old = new Client(domain, 77);
        Assert.True(await old.Matched());
        old.Say(2, Ready);
        Assert.True(DpsOutboundTests.WaitFor(() => { rig.Step(); return service.Worlds.Clients.Count == 1; }));
        rig.Dispose();
        old.Dispose();
        Thread.Sleep(12_000);
        using var next = new DpsOutboundTests.Rig(domain, service: service);
        using var fresh = new Client(domain, 88);
        Assert.True(await fresh.Matched());
        fresh.Say(3, Ready);
        Assert.True(DpsOutboundTests.WaitFor(() => { next.Step(); return service.Worlds.Clients.Any(c => c.ClientId == 88); }));
        Assert.False(service.Worlds.Evaluate(3, out _, out _));   // the stale client (Ready for epoch 2) still blocks epoch 3 - for now
        Assert.True(DpsOutboundTests.WaitFor(() => { next.Step(); return service.Worlds.Evaluate(3, out _, out _); }, 20_000));
        Assert.Equal([88UL], service.Worlds.Clients.Select(c => c.ClientId).ToArray());
    }

    /// <summary>No regression: a client that is alive but slow (Loading for longer than the grace and the debounce, writing nothing) is still waited for, and the load completes when it says Ready.</summary>
    [Fact]
    public async Task A_live_slow_client_still_blocks_the_load_until_it_says_ready()
    {
        uint domain = DpsOutboundTests.NewDomain();
        using var rig = new DpsOutboundTests.Rig(domain);
        var service = (DpsHostService)rig.Service!;
        using var slow = new Client(domain, 99);
        Assert.True(await slow.Matched());
        slow.Say(1, Loading);
        Assert.True(DpsOutboundTests.WaitFor(() => { rig.Step(); return service.Worlds.Clients.Count == 1; }));
        var until = DateTime.UtcNow.AddSeconds(DpsClientWorldInbound.DiscoveryGraceMs / 1000.0 + 4);
        while (DateTime.UtcNow < until)
        {
            rig.Step();
            Thread.Sleep(50);
        }

        Assert.Single(service.Worlds.Clients);
        Assert.False(service.Worlds.Evaluate(1, out _, out _));
        slow.Say(1, Ready);
        Assert.True(DpsOutboundTests.WaitFor(() => { rig.Step(); return service.Worlds.Evaluate(1, out _, out _); }));
    }
}

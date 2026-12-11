using CycloneDDS.Runtime;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>The player topics driving the player-station seam: join, control frames, leave, lost client, one player at a time, the slot and the unit published on change.</summary>
public class DpsInboundTests
{
    internal class RecordingStation : IPlayerStation
    {
        public List<PlayerJoin> Joins { get; } = new();

        public List<PlayerControl> Controls { get; } = new();

        public int Leaves { get; private set; }

        public bool JoinResult { get; set; } = true;

        public PlayerSlotSnapshot Slot { get; set; } = new(PlayerSlotState.Choosing, 0, 0.0, 1);

        public List<PlayerOffer> OfferList { get; } = new();

        public IReadOnlyList<PlayerOffer> Offers => OfferList;

        public PlayerUnitStatus Unit { get; set; } = PlayerUnitStatus.None;

        public bool Join(PlayerJoin request)
        {
            Joins.Add(request);
            return JoinResult;
        }

        public void Control(in PlayerControl frame) => Controls.Add(frame);

        public void Leave() => Leaves++;
    }

    /// <summary>A client: a participant in the station's partition with the three player writers.</summary>
    internal sealed class Client : IDisposable
    {
        private readonly DdsParticipant _participant;
        private readonly DdsWriter<D.JoinRequest> _join;
        private readonly DdsWriter<D.ControlFrame> _control;
        private readonly DdsWriter<D.Leave> _leave;
        private readonly DdsWriter<D.GizmoView> _view;

        private readonly ulong _id;

        public Client(uint domain, ulong id = 1, string partition = "station-1")
        {
            _id = id;
            _participant = new DdsParticipant(domain, defaultPartition: partition);
            _join = new DdsWriter<D.JoinRequest>(_participant);
            _control = new DdsWriter<D.ControlFrame>(_participant);
            _leave = new DdsWriter<D.Leave>(_participant);
            _view = new DdsWriter<D.GizmoView>(_participant);
        }

        public void Join(uint seq, int unit, D.JoinKind kind = D.JoinKind.JoinKindUnit, string role = "", byte side = 0, byte kit = 0, int areaId = 0) =>
            _join.Write(new D.JoinRequest { RequestSeq = seq, Kind = kind, UnitId = unit, Role = role, Side = side, Kit = kit, AreaId = areaId, ClientId = _id });

        public void Control(D.ControlFrame frame)
        {
            frame.ClientId = _id;
            _control.Write(frame);
        }

        public void View(string[] layers, int[]? selected = null, int[]? pinned = null, string[]? families = null, float rateHz = 10f) =>
            _view.Write(new D.GizmoView
            {
                Layers = [.. layers.Select(l => new D.NameItem { Name = l })],
                SelectedIds = [.. selected ?? []],
                PinnedIds = [.. pinned ?? []],
                PinnedFamilies = [.. (families ?? []).Select(f => new D.NameItem { Name = f })],
                RateHz = rateHz,
                ClientId = _id,
            });

        public void Leave(uint seq) => _leave.Write(new D.Leave { Seq = seq, ClientId = _id });

        public void Dispose()
        {
            _join.Dispose();
            _control.Dispose();
            _leave.Dispose();
            _view.Dispose();
            _participant.Dispose();
        }
    }

    /// <summary>Pumps the plugin (each step is one host frame) until the condition holds.</summary>
    internal static bool Until(Rig rig, Func<bool> condition, int timeoutMs = 6000) => Watch.WaitFor(() =>
    {
        rig.Step();
        return condition();
    }, timeoutMs);

    internal static void Frames(Rig rig, int n = 15)
    {
        for (int i = 0; i < n; i++)
        {
            rig.Step();
            Thread.Sleep(10);
        }
    }

    [Fact]
    public void Join_request_calls_join_once()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        using var rig = new Rig(domain, station: station);
        using var client = new Client(domain);

        client.Join(1, 1201);

        Assert.True(Until(rig, () => station.Joins.Count == 1));
        Frames(rig);
        Assert.Equal([new PlayerJoin(PlayerJoinKind.Unit, 1201, null)], station.Joins);

        client.Join(2, 0, D.JoinKind.JoinKindRole, "Rifleman");
        Assert.True(Until(rig, () => station.Joins.Count == 2));
        Assert.Equal(new PlayerJoin(PlayerJoinKind.Role, 0, "Rifleman"), station.Joins[1]);

        client.Join(3, 0, D.JoinKind.JoinKindObserve);
        Assert.True(Until(rig, () => station.Joins.Count == 3));
        Assert.Equal(PlayerJoinKind.Observe, station.Joins[2].Kind);
    }

    /// <summary>T-053: the join's Side, Kit and AreaId reach the seam (the deploy flow asks the server with them). Mutation: any of the three dropped from <c>DpsInbound</c>.</summary>
    [Fact]
    public void Join_carries_side_kit_and_area_to_the_seam()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        using var rig = new Rig(domain, station: station);
        using var client = new Client(domain);

        client.Join(1, 900, D.JoinKind.JoinKindRole, "Rifleman", side: 2, kit: 3, areaId: 911);

        Assert.True(Until(rig, () => station.Joins.Count == 1));
        Assert.Equal(new PlayerJoin(PlayerJoinKind.Role, 900, "Rifleman", Side: 2, Kit: 3, AreaId: 911), station.Joins[0]);
    }

    [Fact]
    public void Control_frame_is_passed_through_newest_seq_wins()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        using var rig = new Rig(domain, station: station);
        using var client = new Client(domain);
        client.Join(1, 1201);
        Assert.True(Until(rig, () => station.Joins.Count == 1));

        client.Control(new D.ControlFrame
        {
            Seq = 5, Forward = 1f, Lateral = -0.5f, Steer = 0.25f, Yaw = 0.75f, Vertical = 0.125f, Gait = 2, Trigger = 1, Mount = 1, AimPoint = new D.Vec3d { X = 10, Y = 20, Z = 30 },
            Stance = 3, ShotSeq = 4, CancelSeq = 5, AmmoSeq = 6, ShotTarget = 2002, UseSeq = 7, UseVerb = 1, UseTarget = 2003, Lean = 2, Binoculars = 1,
            LookFrom = new D.Vec3d { X = 1, Y = 2, Z = 3 }, LookDir = new D.Vec3f { Y = 1 }, FirePref = 2,
            SeatSeq = 3, RoundPickSeq = 4, RoundPick = new D.RoundPick { Slot = 1, Index = 2 },   // DD-040
        });
        Assert.True(Until(rig, () => station.Controls.Count == 1));
        var c = station.Controls[0];
        Assert.Equal((5u, 1f, -0.5f, 0.25f, 0.75f, 0.125f, (byte)2, true, (byte)1), (c.Seq, c.Forward, c.Lateral, c.Steer, c.Yaw, c.Vertical, c.Gait, c.Trigger, c.Mount));
        Assert.Equal(new HrotVec3(10, 20, 30), c.AimPoint);
        Assert.Equal(((byte)3, (byte)4, (byte)5, (byte)6, 2002, (byte)7, (byte)1, 2003), (c.Stance, c.ShotSeq, c.CancelSeq, c.AmmoSeq, c.ShotTarget, c.UseSeq, c.UseVerb, c.UseTarget));
        Assert.Equal((2f, true, (byte)2), (c.Lean, c.Binoculars, c.FirePref));
        Assert.Equal(new HrotVec3(1, 2, 3), c.LookFrom);
        Assert.Equal(new HrotVec3(0, 1, 0), c.LookDir);
        Assert.Equal(((byte)3, (byte)4, (byte)1, (byte)2), (c.SeatSeq, c.RoundPickSeq, c.RoundPickSlot, c.RoundPickIndex));   // DD-040: the seat press and the round pick are relayed as sent

        client.Control(new D.ControlFrame { Seq = 7, Forward = 0.5f });
        Assert.True(Until(rig, () => station.Controls.Count == 2));
        client.Control(new D.ControlFrame { Seq = 6, Forward = -1f });   // late: older than the one applied
        Frames(rig);

        Assert.Equal([5u, 7u], station.Controls.Select(f => f.Seq).ToArray());
        Assert.Equal(((byte)0, (byte)0, (byte)0, (byte)0), (station.Controls[1].SeatSeq, station.Controls[1].RoundPickSeq, station.Controls[1].RoundPickSlot, station.Controls[1].RoundPickIndex));   // an older client sends zeros: nothing is asked
    }

    [Fact]
    public void Leave_calls_leave()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        using var rig = new Rig(domain, station: station);
        using var client = new Client(domain);
        client.Join(1, 1201);
        Assert.True(Until(rig, () => station.Joins.Count == 1));

        client.Leave(1);

        Assert.True(Until(rig, () => station.Leaves == 1));
        Frames(rig);
        Assert.Equal(1, station.Leaves);
    }

    [Fact]
    public void Lost_client_releases_once_and_can_rejoin()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        using var rig = new Rig(domain, station: station);
        var first = new Client(domain);
        first.Join(1, 1201);
        first.Control(new D.ControlFrame { Seq = 1 });
        Assert.True(Until(rig, () => station.Joins.Count == 1 && station.Controls.Count == 1));

        first.Dispose();   // the client vanishes: no Leave, only the liveliness is lost

        Assert.True(Until(rig, () => station.Leaves == 1), "the lost client's unit is released");
        Frames(rig, 30);
        Assert.Equal(1, station.Leaves);   // exactly once

        using var second = new Client(domain, id: 2);
        second.Join(1, 1202);
        Assert.True(Until(rig, () => station.Joins.Count == 2), "the next client can join");
        Assert.Equal(1202, station.Joins[1].UnitId);
    }

    [Fact]
    public void Second_player_writer_is_ignored_with_one_warning()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        var log = new List<string>();
        using var rig = new Rig(domain, station: station, log: log.Add);
        using var first = new Client(domain);
        first.Join(1, 1201);
        Assert.True(Until(rig, () => station.Joins.Count == 1));

        using var second = new Client(domain, id: 2);
        second.Join(1, 1202);
        Frames(rig, 20);
        second.Join(2, 1203);
        Frames(rig, 20);

        Assert.Equal([1201], station.Joins.Select(j => j.UnitId).ToArray());
        Assert.Equal(1, log.Count(l => l.Contains("second player")));

        first.Join(2, 1204);   // the first keeps playing
        Assert.True(Until(rig, () => station.Joins.Count == 2));
        Assert.Equal(1204, station.Joins[1].UnitId);
    }

    [Fact]
    public void Second_client_cannot_steer_or_release_the_first()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        var log = new List<string>();
        using var rig = new Rig(domain, station: station, log: log.Add);
        using var a = new Client(domain, id: 1);
        a.Join(1, 1201);
        Assert.True(Until(rig, () => station.Joins.Count == 1));

        // B writes a control frame and a leave before A's first frame
        using var b = new Client(domain, id: 2);
        b.Control(new D.ControlFrame { Seq = 1, Forward = -1f });
        b.Leave(1);
        Frames(rig, 20);
        Assert.Empty(station.Controls);
        Assert.Equal(0, station.Leaves);

        a.Control(new D.ControlFrame { Seq = 1, Forward = 1f });
        Assert.True(Until(rig, () => station.Controls.Count == 1));
        b.Control(new D.ControlFrame { Seq = 9, Forward = -1f });
        b.Join(1, 1202);
        Frames(rig, 20);

        Assert.Equal([1f], station.Controls.Select(c => c.Forward).ToArray());
        Assert.Equal(0, station.Leaves);
        Assert.Equal([1201], station.Joins.Select(j => j.UnitId).ToArray());
        Assert.Equal(1, log.Count(l => l.Contains("client id 2")));   // one warning for the foreign client, whatever it wrote

        a.Leave(1);   // the player can still leave; then the station is free for B
        Assert.True(Until(rig, () => station.Leaves == 1));
        b.Join(2, 1202);
        Assert.True(Until(rig, () => station.Joins.Count == 2));
    }

    [Fact]
    public void Join_in_replay_is_refused_as_observing()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation { JoinResult = false, Slot = new PlayerSlotSnapshot(PlayerSlotState.Observing, 0, 0.0, 1) };
        using var slots = new Watch.Watch<D.PlayerSlot>(domain, "station-1", s => "slot");
        using var rig = new Rig(domain, station: station);
        using var client = new Client(domain);

        client.Join(1, 1201);

        Assert.True(Until(rig, () => station.Joins.Count == 1));
        Assert.True(slots.Until(w =>
        {
            rig.Step();
            return w.Alive.TryGetValue("slot", out var s) && s.State == D.SlotState.SlotStateObserving;
        }));
    }

    [Fact]
    public void Player_slot_and_offers_are_published_on_change()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        station.OfferList.Add(new PlayerOffer(1201, "Rifleman", 1));
        station.OfferList.Add(new PlayerOffer(1202, null, 2));
        using var slots = new Watch.Watch<D.PlayerSlot>(domain, "station-1", s => "slot");
        using var rig = new Rig(domain, station: station);

        Frames(rig);
        Assert.Equal(1, rig.Transport.PlayerSlot.Written);   // once, not every frame
        Assert.True(slots.Until(w => w.Alive.ContainsKey("slot")));
        var slot = slots.Alive["slot"];
        Assert.Equal(D.SlotState.SlotStateChoosing, slot.State);
        Assert.Equal([(1201, "Rifleman", (byte)1), (1202, "", (byte)2)], slot.Offers.Select(o => (o.Id, o.Name, o.Side)).ToArray());

        station.Slot = new PlayerSlotSnapshot(PlayerSlotState.Playing, 1201, 0.0, 2);
        Frames(rig);
        Assert.Equal(2, rig.Transport.PlayerSlot.Written);
        Assert.True(slots.Until(w => w.Alive["slot"].State == D.SlotState.SlotStatePlaying));
        Assert.Equal(1201, slots.Alive["slot"].UnitId);
        Assert.Equal((byte)1, slots.Alive["slot"].Side);

        station.OfferList.RemoveAt(1);   // the offers changed, the slot did not
        Frames(rig);
        Assert.Equal(3, rig.Transport.PlayerSlot.Written);
        Assert.True(slots.Until(w => w.Alive["slot"].Offers.Count == 1));
    }

    /// <summary>
    /// T-053: an offer's kind, role count / max, free, kits and an area's outline reach the client as the seam states them; the wire's bounds hold (8 kits of 32 characters, 32 outline points), the slot's side is the
    /// seam's. Mutations: the outline written empty for an area; Kind / Free / Count / Max dropped.
    /// </summary>
    [Fact]
    public void Offers_carry_kind_count_max_free_kits_and_the_outline_and_the_slot_its_side()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation { Slot = new PlayerSlotSnapshot(PlayerSlotState.Playing, 5000, 0.0, 1, null, Side: 2) };
        station.OfferList.Add(new PlayerOffer(2001, "Gunner", 2, Free: false));
        station.OfferList.Add(new PlayerOffer(900, "Rifleman", 1, PlayerOfferKind.Role, Count: 2, Max: 3, Free: true, Kits: ["Rifleman", "Medic", new string('x', 40)]));
        station.OfferList.Add(new PlayerOffer(910, "Area 910", 1, PlayerOfferKind.Area, Outline: [new HrotVec3(90, 190, 5), new HrotVec3(110, 190, 5), new HrotVec3(100, 215, 5)]));
        station.OfferList.Add(new PlayerOffer(911, "Big", 1, PlayerOfferKind.Area, Outline: [.. Enumerable.Range(0, 40).Select(i => new HrotVec3(i, 0, 0))]));
        station.OfferList.Add(new PlayerOffer(901, "Kitted", 1, PlayerOfferKind.Role, Kits: [.. Enumerable.Range(0, 12).Select(i => "k" + i)]));
        using var slots = new Watch.Watch<D.PlayerSlot>(domain, "station-1", s => "slot");
        using var rig = new Rig(domain, station: station);

        Frames(rig);
        Assert.True(slots.Until(w => w.Alive.ContainsKey("slot")));
        var slot = slots.Alive["slot"];
        Assert.Equal((byte)2, slot.Side);   // the seam's side, although the held unit (5000) is no offer
        var unit = slot.Offers.Single(o => o.Id == 2001);
        Assert.Equal((D.OfferKind.OfferKindUnit, false, "Gunner"), (unit.Kind, unit.Free, unit.Name));
        Assert.Empty(unit.Kits);
        Assert.Empty(unit.Outline);
        var role = slot.Offers.Single(o => o.Id == 900);
        Assert.Equal((D.OfferKind.OfferKindRole, true, 2, 3), (role.Kind, role.Free, role.Count, role.Max));
        Assert.Equal(["Rifleman", "Medic", new string('x', 32)], role.Kits.Select(k => k.Name).ToArray());
        var area = slot.Offers.Single(o => o.Id == 910);
        Assert.Equal(D.OfferKind.OfferKindArea, area.Kind);
        Assert.Equal([(90.0, 190.0, 5.0), (110.0, 190.0, 5.0), (100.0, 215.0, 5.0)], area.Outline.Select(p => (p.X, p.Y, p.Z)).ToArray());
        Assert.Equal(32, slot.Offers.Single(o => o.Id == 911).Outline.Count);
        Assert.Equal(8, slot.Offers.Single(o => o.Id == 901).Kits.Count);
    }

    private static PlayerWeapon Weapon(byte mount, long type, int rounds, string kind, string name) =>
        new(mount, kind, name, type, rounds, 0, -1, -1, false, false, 0);

    [Fact]
    public void Own_unit_carries_ammo_health_and_use_verdict()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation { Slot = new PlayerSlotSnapshot(PlayerSlotState.Playing, 1201, 0.0, 1) };
        station.Unit = new PlayerUnitStatus(80.0, 100.0, [Weapon(0, 77L, 30, "RIFLE", "5.56 mm"), Weapon(1, 0L, 5, "HANDS", "")], 3, 55);
        using var units = new Watch.Watch<D.OwnUnit>(domain, "station-1", u => "unit");
        using var rig = new Rig(domain, station: station);

        Frames(rig);

        Assert.True(units.Until(w => w.Alive.ContainsKey("unit")));
        var u = units.Alive["unit"];
        Assert.Equal((1201, 80f, 100f, true, (byte)3, 55), (u.UnitId, u.Health, u.MaxHealth, u.CanUse, u.UseVerb, u.UseTargetId));
        Assert.Equal([((byte)0, 30), ((byte)1, 5)], u.Ammo.Select(a => (a.Slot, a.Rounds)).ToArray());
        Assert.Equal(("RIFLE", "5.56 mm", 77L), (u.Ammo[0].Weapon, u.Ammo[0].AmmoType, u.Ammo[0].AmmoTypeId));
        Assert.Equal(1, rig.Transport.OwnUnit.Written);

        station.Unit = new PlayerUnitStatus(70.0, 100.0, [Weapon(0, 77L, 29, "RIFLE", "5.56 mm")], 0, 0);
        Frames(rig);
        Assert.Equal(2, rig.Transport.OwnUnit.Written);
        Assert.True(units.Until(w => w.Alive["unit"].Health == 70f));
        Assert.False(units.Alive["unit"].CanUse);
    }

    [Fact]
    public void No_player_station_means_view_only()
    {
        uint domain = Watch.NewDomain();
        using var slots = new Watch.Watch<D.PlayerSlot>(domain, "station-1", s => "slot");
        using var rig = new Rig(domain, station: null);
        using var client = new Client(domain);

        client.Join(1, 1201);
        client.Control(new D.ControlFrame { Seq = 1 });
        client.Leave(1);
        Frames(rig, 20);

        Assert.True(slots.Until(w => w.Alive.TryGetValue("slot", out var s) && s.State == D.SlotState.SlotStateObserving));
        Assert.Empty(slots.Alive["slot"].Offers);
        Assert.Equal(1, rig.Transport.PlayerSlot.Written);
    }

    /// <summary>The player topics are keyed by ClientId: KEEP_LAST 1 holds one sample per client, so another client's burst between two host frames displaces nothing of the player's.</summary>
    [Fact]
    public void Another_clients_samples_do_not_displace_the_players_frame_or_leave()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        using var rig = new Rig(domain, station: station);
        using var a = new Client(domain, id: 1);
        using var b = new Client(domain, id: 2);
        a.Join(1, 1201);
        Assert.True(Until(rig, () => station.Joins.Count == 1));
        Frames(rig, 20);   // B's writers are matched too

        // no host frame in between: A's frame first, then B's burst (on an unkeyed topic B's last sample would be the only one left)
        a.Control(new D.ControlFrame { Seq = 1, Forward = 1f });
        Thread.Sleep(200);
        for (uint i = 1; i <= 5; i++)
        {
            b.Control(new D.ControlFrame { Seq = 100 + i, Forward = -1f });
        }

        Thread.Sleep(200);
        Assert.True(Until(rig, () => station.Controls.Count == 1));
        Frames(rig);
        Assert.Equal([1f], station.Controls.Select(c => c.Forward).ToArray());

        a.Leave(1);
        Thread.Sleep(200);
        b.Leave(7);
        b.Join(3, 1202);
        Thread.Sleep(200);
        Assert.True(Until(rig, () => station.Leaves == 1), "A's leave is not displaced by B's");
        Frames(rig);
        Assert.Equal(1, station.Leaves);
    }

    /// <summary>A client writes a join and vanishes within one host frame: its join must not make a dead client the player (nobody would ever release the unit).</summary>
    [Fact]
    public void A_join_of_a_client_that_already_vanished_is_not_accepted()
    {
        uint domain = Watch.NewDomain();
        var station = new RecordingStation();
        using var rig = new Rig(domain, station: station);
        var ghost = new Client(domain, id: 7);
        Frames(rig, 20);   // matched

        ghost.Join(1, 1201);
        Thread.Sleep(200);
        ghost.Dispose();   // gone before the host's next frame: the sample and the loss arrive together
        Thread.Sleep(300);
        Frames(rig, 30);

        Assert.Equal(station.Joins.Count, station.Leaves);   // never accepted, or accepted and released at once
        Assert.Equal(0UL, rig.Transport.InboundOwner);

        using var next = new Client(domain, id: 8);
        next.Join(1, 1202);
        Assert.True(Until(rig, () => station.Joins.Any(j => j.UnitId == 1202)), "the station is free for the next client");
        Assert.True(Until(rig, () => rig.Transport.InboundOwner == 8));
    }

    [Fact]
    public void A_lease_shorter_than_the_contract_default_is_warned_about()
    {
        uint domain = Watch.NewDomain();
        var log = new List<string>();
        using (new Rig(domain, log: log.Add, leaseSeconds: 1.0))
        {
        }

        Assert.Single(log, l => l.Contains("warning: leaseSeconds"));

        log.Clear();
        using (new Rig(domain, log: log.Add, leaseSeconds: 2.0))
        {
        }

        Assert.DoesNotContain(log, l => l.Contains("warning"));
    }

    // ---- seats (DD-023): one world participant on <base>-*, one participant per seat on <base>-n ---------------------------------------

    /// <summary>A seat's station for the partition tests: its own slot, unit and offer, and a gizmo source that draws "seat k" so every product can be told from the other seats'.</summary>
    internal sealed class SeatStation : RecordingStation, IGizmoSource
    {
        private GizmoViewRequest? _view;

        public SeatStation(int k)
        {
            K = k;
            Slot = new PlayerSlotSnapshot(PlayerSlotState.Playing, 1000 + k, 0.0, 1);
            Unit = new PlayerUnitStatus(10.0 * k, 100.0, Array.Empty<PlayerWeapon>(), 0, 0);
            OfferList.Add(new PlayerOffer(1000 + k, null, 1));
        }

        public int K { get; }

        public void SetView(GizmoViewRequest? view) => _view = view;

        public IReadOnlyList<GizmoLayerFrame> Take() =>
            [.. (_view?.Layers ?? []).Select(l => new GizmoLayerFrame(l, [new GizmoPrimitiveData(GizmoPrimitiveShape.Text, [new HrotVec3(K, 0, 0)], 0u, 0f, "seat " + K)]))];
    }

    private static string SeatPartition(int k) => $"station-1-{k}";

    /// <summary>Everything one seat's client sees, read in the seat's own partition.</summary>
    private sealed class SeatView : IDisposable
    {
        public SeatView(uint domain, string partition)
        {
            Entities = new Watch.Watch<D.Entity>(domain, partition, e => e.EntityId.ToString());
            Sessions = new Watch.Watch<D.Session>(domain, partition, _ => "session");
            Slots = new Watch.Watch<D.PlayerSlot>(domain, partition, _ => "slot");
            Units = new Watch.Watch<D.OwnUnit>(domain, partition, _ => "unit");
            Frames = new Watch.Watch<D.GizmoFrame>(domain, partition, f => f.Producer + "/" + f.Layer);
        }

        public Watch.Watch<D.Entity> Entities { get; }

        public Watch.Watch<D.Session> Sessions { get; }

        public Watch.Watch<D.PlayerSlot> Slots { get; }

        public Watch.Watch<D.OwnUnit> Units { get; }

        public Watch.Watch<D.GizmoFrame> Frames { get; }

        public void Pump()
        {
            Entities.Pump();
            Sessions.Pump();
            Slots.Pump();
            Units.Pump();
            Frames.Pump();
        }

        public void Dispose()
        {
            Entities.Dispose();
            Sessions.Dispose();
            Slots.Dispose();
            Units.Dispose();
            Frames.Dispose();
        }
    }

    /// <summary>
    /// (DD-023 a) Three seats over real DDS: a world sample reaches every seat client exactly once; seat k's PlayerSlot / OwnUnit / GizmoFrame reach ONLY seat k's client; a JoinRequest,
    /// ControlFrame, GizmoView or Leave written on <c>base-k</c> reaches only seat k's station.
    /// </summary>
    [Fact]
    public void Three_seats_keep_every_world_sample_once_and_every_seat_and_client_topic_on_its_own_partition()
    {
        uint domain = Watch.NewDomain();
        var stations = Enumerable.Range(1, 3).Select(k => new SeatStation(k)).ToArray();
        var views = Enumerable.Range(1, 3).Select(k => new SeatView(domain, SeatPartition(k))).ToArray();
        using var rig = new Rig(domain, seats: 3, stations: stations);
        var clients = Enumerable.Range(1, 3).Select(k => new Client(domain, (ulong)k, SeatPartition(k))).ToArray();
        try
        {
            rig.Transport.EntityTopic.Send(new DpsItem<D.Entity>(new D.Entity { EntityId = 7, Name = "world" }));
            rig.Transport.Session.Send(new DpsItem<D.Session>(new D.Session { Terrain = "t", StationName = string.Empty }));
            for (int k = 1; k <= 3; k++)
            {
                clients[k - 1].View(["L"]);
                clients[k - 1].Join((uint)k, 100 + k);
                clients[k - 1].Control(new D.ControlFrame { Seq = (uint)(10 * k), Forward = k });
            }

            Assert.True(Until(rig, () => stations.All(s => s.Joins.Count == 1 && s.Controls.Count == 1)));
            Assert.True(Watch.WaitFor(() =>
            {
                rig.Step();
                foreach (var v in views)
                {
                    v.Pump();
                }

                return views.All(v => v.Entities.Alive.Count == 1 && v.Sessions.Events.Count >= 1 && v.Slots.Alive.Count == 1 && v.Units.Alive.Count == 1 && v.Frames.Alive.Count == 1);
            }));
            Frames(rig, 30);
            foreach (var v in views)
            {
                v.Pump();
            }

            for (int k = 1; k <= 3; k++)
            {
                var v = views[k - 1];

                // the world: once per client, never duplicated by a second writer
                Assert.Single(v.Entities.Events);
                Assert.Single(v.Sessions.Events);
                Assert.Equal("station-1", v.Sessions.Events[0].StationName);   // the BASE name, not the seat's partition

                // the seat's own products: only this client's
                Assert.All(v.Slots.Events, e => Assert.Equal(1000 + k, e.UnitId));
                Assert.All(v.Units.Events, e => Assert.Equal((1000 + k, 10f * k), (e.UnitId, e.Health)));
                Assert.Equal([SeatPartition(k) + "/L"], v.Frames.Alive.Keys.ToArray());
                Assert.All(v.Frames.Events, f => Assert.All(f.Primitives, p => Assert.Equal("seat " + k, p.Text)));

                // the client's own products: only this seat's station
                Assert.Equal([new PlayerJoin(PlayerJoinKind.Unit, 100 + k, null)], stations[k - 1].Joins);
                Assert.Equal([(uint)(10 * k)], stations[k - 1].Controls.Select(c => c.Seq).ToArray());
            }

            clients[1].Leave(1);
            Assert.True(Until(rig, () => stations[1].Leaves == 1));
            Frames(rig, 20);
            Assert.Equal([0, 1, 0], stations.Select(s => s.Leaves).ToArray());   // only seat 2's station heard it
        }
        finally
        {
            foreach (var c in clients)
            {
                c.Dispose();
            }

            foreach (var v in views)
            {
                v.Dispose();
            }
        }
    }

    /// <summary>
    /// (DD-023 a, D-10) A client on a partition with no seat SEES the world (the world participant's wildcard matches it) but is nobody's player: no seat reads its JoinRequest, ControlFrame
    /// or Leave.
    /// </summary>
    [Fact]
    public void A_client_on_a_partition_with_no_seat_sees_the_world_and_is_nobodys_player()
    {
        uint domain = Watch.NewDomain();
        var stations = Enumerable.Range(1, 2).Select(k => new SeatStation(k)).ToArray();
        using var stray = new SeatView(domain, "station-1-9");
        using var rig = new Rig(domain, seats: 2, stations: stations);
        using var client = new Client(domain, 99, "station-1-9");
        rig.Transport.EntityTopic.Send(new DpsItem<D.Entity>(new D.Entity { EntityId = 7, Name = "world" }));

        client.Join(1, 1001);
        client.Control(new D.ControlFrame { Seq = 1 });
        client.Leave(1);

        Assert.True(Watch.WaitFor(() =>
        {
            rig.Step();
            stray.Pump();
            return stray.Entities.Alive.Count == 1;
        }));
        Frames(rig, 40);
        Assert.All(stations, s => Assert.Equal((0, 0, 0), (s.Joins.Count, s.Controls.Count, s.Leaves)));
        Assert.All(rig.Transport.Seats, seat => Assert.Equal(0UL, seat.InboundOwner));
        stray.Pump();
        Assert.Empty(stray.Slots.Events);   // no seat's PlayerSlot or OwnUnit leaks onto a seat-less partition
        Assert.Empty(stray.Units.Events);
    }

    /// <summary>(DD-023 d) One seat is today's layout exactly: one participant, the partition is the base name itself, no suffix; the player is seat 1.</summary>
    [Fact]
    public void One_seat_is_todays_layout_exactly()
    {
        uint domain = Watch.NewDomain();
        var station = new SeatStation(1);
        using var rig = new Rig(domain, station: station);
        using var client = new Client(domain);
        using var view = new SeatView(domain, "station-1");

        Assert.Equal(("station-1", "station-1", 1), (rig.Transport.Partition, rig.Transport.WorldPartition, rig.Transport.SeatCount));
        Assert.Equal("station-1", Assert.Single(rig.Transport.Seats).Partition);

        client.View(["L"]);
        client.Join(1, 1201);
        Assert.True(Until(rig, () => station.Joins.Count == 1));
        Assert.True(Watch.WaitFor(() =>
        {
            rig.Step();
            view.Pump();
            return view.Slots.Alive.Count == 1 && view.Frames.Alive.ContainsKey("station-1/L");
        }));
    }

    /// <summary>(DD-023 D-5) <c>dps.seats</c> 1 .. 1024 is the whole valid range; anything else is a configuration error with a clear message, from the file and from a hand-built setting.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(1025)]
    public void Seats_outside_1_to_1024_are_a_configuration_error_with_a_clear_message(int seats)
    {
        var settings = new DpsSettings { Seats = seats };
        var ex = Assert.Throws<ArgumentException>(settings.Validate);
        Assert.Contains("dps.seats", ex.Message);
        Assert.Contains("1024", ex.Message);
        Assert.Contains(seats.ToString(), ex.Message);
        Assert.Contains("dps.seats", new DdsPlayerPlugin().Check(settings, new PluginHostContext(_ => { })));
        Assert.Throws<ArgumentException>(() => new DpsTransport(settings, "p", null, 1));

        var parsed = GatewayConfigurationFile.Parse($$"""{ "dps": { "seats": {{seats}} } }""", "test", SideRegistry.Empty.With(new DpsSide()));
        Assert.NotEmpty(parsed.Errors);
        Assert.Contains("seats", string.Join(" ", parsed.Errors));
    }

    [Fact]
    public void Seats_default_to_one_read_from_the_file_and_the_host_is_asked_for_that_many()
    {
        Assert.Equal(1, new DpsSettings().Seats);
        Assert.Null(new DdsPlayerPlugin().Check(new DpsSettings { Seats = 1024 }, new PluginHostContext(_ => { })));
        var parsed = GatewayConfigurationFile.Parse("""{ "dps": { "seats": 4 } }""", "test", SideRegistry.Empty.With(new DpsSide()));
        Assert.Empty(parsed.Errors);
        var settings = (DpsSettings)parsed.Configuration!.SettingsOf("dps")!;
        Assert.Equal(4, settings.Seats);
        Assert.Equal(4, new DdsPlayerPlugin().PlayerSeats(settings));
        Assert.Equal(1, new DdsPlayerPlugin().PlayerSeats(new DpsSettings()));
    }
}

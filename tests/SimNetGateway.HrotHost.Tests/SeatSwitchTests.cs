using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Behavior;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Behavior.Possession;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Tkb.Domain;
using Hrot.AI.Behaviors.Brains;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-040 (T-094; HROT CE-11099 / CE-11100) on the real HROT rig: a seat press moves the seat's slot through HROT's ONE seat rule (<c>SeatSwitch</c>, now in Hrot.Common) and the HUD reads the seat; a round pick and the round list
/// ride HROT's operator frame and the mount's loadout. The possession system is stood in for by <see cref="Apply"/> (as the Drive hand-over rails do); the brain and the weapon task are HROT's own, called by hand.
/// </summary>
public class SeatSwitchTests
{
    internal const int PickupId = PickupFixtures.PickupId, GunnerId = PickupFixtures.GunnerId, GunId = PickupFixtures.GunId;
    private const int SeatStation = PackHarness.LocalNodeId | (1 << 16);

    private sealed class Stage : PackHarness
    {
        private long _ms = 1_000;
        public Entity Pickup, Gunner, Gun;

        private readonly bool _closed;

        public Stage(bool closedGunnerSeat = false)
            : base(dis: true)
        {
            _closed = closedGunnerSeat;
            Station.NowMs = () => _ms;
            Steps(3);
            Prepare();
        }

        public HrotPlayerStation Station => System.PlayerStation;

        private void Prepare() => PickupFixtures.Build(this, out Pickup, out Gunner, out Gun, _closed);

        public void Hold(Entity e, int station = SeatStation, PossessionMode mode = PossessionMode.Fps)
        {
            var held = new PossessedBy { StationNodeId = (StationId)station, Mode = mode, Epoch = World.HasComponent<PossessedBy>(e) ? World.GetComponentRO<PossessedBy>(e).Epoch + 1 : 1 };
            if (World.HasComponent<PossessedBy>(e))
            {
                World.SetComponent(e, held);
            }
            else
            {
                World.AddComponent(e, held);
            }
        }

        public List<T> Read<T>()
            where T : unmanaged
        {
            var list = new List<T>();
            if (World.Bus.IsRegistered<T>())
            {
                foreach (ref readonly var e in World.ReadEvents<T>())
                {
                    list.Add(e);
                }
            }

            return list;
        }

        /// <summary>HROT's possession system as the harness stands in for it: every request granted (a new epoch), every release honoured, read from the last step or action.</summary>
        public void Apply()
        {
            World.Bus.SwapBuffers();
            foreach (var req in Read<PossessRequestEvent>())
            {
                Hold(req.Unit, req.StationNodeId, req.Mode);
            }

            foreach (var rel in Read<ReleasePossessionEvent>())
            {
                if (World.HasComponent<PossessedBy>(rel.Unit))
                {
                    World.RemoveComponent<PossessedBy>(rel.Unit);
                }
            }
        }

        /// <summary>Joins the pickup (its driver seat) and lets HROT grant it.</summary>
        public void PlayPickup()
        {
            Steps(2);
            Assert.True(Station.Join(new PlayerJoin(PlayerJoinKind.Unit, PickupId, null)));
            Hold(Pickup);
            Steps(2);
            Assert.Equal((PlayerSlotState.Playing, PickupId), (Station.Slot.State, Station.Slot.UnitId));
            World.Bus.SwapBuffers();
            Read<PossessRequestEvent>();
        }

        public static new PlayerControl Frame(uint seq, byte seat = 0, byte shot = 0, byte pick = 0, byte slot = 0, byte index = 0, byte ammo = 0, byte mount = 0) => PickupFixtures.Frame(seq, seat, shot, pick, slot, index, ammo, mount);
    }

    /// <summary>
    /// DD-040 D-1: a seat press on the pickup moves the slot to its gunner (HROT's <c>Possess(gunner, Fps)</c>, which lets the pickup go) and the next press brings it back; the first frame only sets the baseline. 🔴 Mutations:
    /// the press ignored ⇒ the slot never moves; the baseline not taken (a stale counter is a press) ⇒ the first frame moves it.
    /// </summary>
    [Fact]
    public void A_seat_press_moves_the_slot_to_the_gunner_and_back()
    {
        using var h = new Stage();
        h.PlayPickup();

        h.Station.Control(Stage.Frame(1, seat: 5));        // the first frame: the baseline (a client whose counter is already 5 pressed nothing)
        h.World.Bus.SwapBuffers();
        Assert.Empty(h.Read<PossessRequestEvent>());

        h.Station.Control(Stage.Frame(2, seat: 6));        // a press
        h.Apply();
        h.Steps(2);
        Assert.Equal((PlayerSlotState.Playing, GunnerId), (h.Station.Slot.State, h.Station.Slot.UnitId));
        Assert.False(h.World.HasComponent<PossessedBy>(h.Pickup));   // one Fps unit per station: the pickup went back to its brain

        h.Station.Control(Stage.Frame(3, seat: 7));        // the next press: round the ring to the vehicle again
        h.Apply();
        h.Steps(2);
        Assert.Equal((PlayerSlotState.Playing, PickupId), (h.Station.Slot.State, h.Station.Slot.UnitId));
    }

    /// <summary>DD-040 D-1: a seat another station holds is never taken (no request), a repeated counter is no press, and a unit in no vehicle or in a one-seat vehicle has no next seat.</summary>
    [Fact]
    public void A_seat_held_by_another_station_is_skipped_and_a_one_seat_unit_has_no_next()
    {
        using var h = new Stage();
        h.PlayPickup();
        h.Hold(h.Gunner, station: PackHarness.LocalNodeId | (2 << 16));   // another player plays the gunner
        h.World.Bus.SwapBuffers();
        h.Read<PossessRequestEvent>();
        h.Station.Control(Stage.Frame(1, seat: 0));
        h.Station.Control(Stage.Frame(2, seat: 1));
        h.World.Bus.SwapBuffers();
        Assert.Empty(h.Read<PossessRequestEvent>());               // the only other seat is his: nothing to go to
        Assert.Equal((PlayerSlotState.Playing, PickupId), (h.Station.Slot.State, h.Station.Slot.UnitId));

        h.World.RemoveComponent<PossessedBy>(h.Gunner);            // he left: the seat is free again
        h.Station.Control(Stage.Frame(3, seat: 1));                // (the same counter: still no press)
        h.World.Bus.SwapBuffers();
        Assert.Empty(h.Read<PossessRequestEvent>());
        h.Station.Control(Stage.Frame(4, seat: 2));
        h.World.Bus.SwapBuffers();
        Assert.Equal(h.Gunner, Assert.Single(h.Read<PossessRequestEvent>()).Unit);
    }

    /// <summary>DD-040 D-2: the HUD reads the seat through HROT's rule: the vehicle itself is Driver, the man in the operating seat Gunner, each with the seats he may go to (2); a man in no vehicle is None, 0. 🔴 Mutation: Seat always Driver.</summary>
    [Fact]
    public void The_own_unit_reports_the_seat_and_the_seat_count()
    {
        using var h = new Stage();
        h.PlayPickup();
        h.Steps(2);
        Assert.Equal(((byte)1, (byte)2), (h.Station.Unit.Seat, h.Station.Unit.SeatCount));

        h.Station.Control(Stage.Frame(1, seat: 0));
        h.Station.Control(Stage.Frame(2, seat: 1));
        h.Apply();
        h.Steps(2);
        Assert.Equal(((byte)2, (byte)2), (h.Station.Unit.Seat, h.Station.Unit.SeatCount));

        using var solo = new Stage();                              // a man in no vehicle
        var man = solo.AddHrotEntity(2401, Vector3.Zero, tkb: 321);
        solo.World.AddComponent(man, new Hrot.Common.Playable { Side = ForceId.Friend, SlotName = new FixedString32("Man") });
        solo.Steps(2);
        Assert.True(solo.Station.Join(new PlayerJoin(PlayerJoinKind.Unit, 2401, null)));
        solo.Hold(man);
        solo.Steps(2);
        Assert.Equal(((byte)0, (byte)0), (solo.Station.Unit.Seat, solo.Station.Unit.SeatCount));
    }

    /// <summary>DD-040 D-1: the seat switch re-bases the press counters on the client's, because the gunner's brain counts from 0: a shot press made BEFORE the switch (the client's ShotSeq 4) is not replayed on him, a new one is.</summary>
    [Fact]
    public void After_a_seat_switch_an_earlier_shot_press_is_not_replayed_on_the_gunner()
    {
        using var h = new Stage();
        h.PlayPickup();
        h.Station.Control(Stage.Frame(1, seat: 0, shot: 4));
        h.Station.Control(Stage.Frame(2, seat: 1, shot: 4));
        h.Apply();
        h.Steps(2);
        Assert.Equal(GunnerId, h.Station.Slot.UnitId);
        h.World.Bus.SwapBuffers();
        h.Read<OperatorControlFrameEvent>();
        h.Station.Control(Stage.Frame(3, seat: 1, shot: 4));
        h.Station.Control(Stage.Frame(4, seat: 1, shot: 5));       // a NEW press after the switch
        h.World.Bus.SwapBuffers();
        var frames = h.Read<OperatorControlFrameEvent>();
        Assert.Equal(GunnerId, h.Station.Slot.UnitId);
        Assert.Equal(new byte[] { 0, 1 }, frames.Where(f => f.Unit == h.Gunner).Select(f => f.ShotSeq).ToArray());
    }

    /// <summary>
    /// DD-040 D-3: the weapon's rounds in the loadout's order with the rounds left, and which one is loaded; a weapon whose loadout this node does not hold sends its one loaded round. 🔴 Mutation: the list not read ⇒ no rounds.
    /// </summary>
    [Fact]
    public void The_own_unit_lists_the_loadout_with_counts_and_the_loaded_index()
    {
        using var h = new Stage();
        var tank = AddGun(h, out _);
        h.Steps(2);
        Assert.True(h.Station.Join(new PlayerJoin(PlayerJoinKind.Unit, 2501, null)));
        h.Hold(tank);
        h.Steps(3);
        Assert.Equal((PlayerSlotState.Playing, 2501), (h.Station.Slot.State, h.Station.Slot.UnitId));
        var w = Assert.Single(h.Station.Unit.Ammo);
        Assert.Equal((byte)3, w.RoundCount);
        Assert.Equal(new[] { 20, 10, 12 }, Enumerable.Range(0, 3).Select(i => w.RoundAt(i).Count).ToArray());
        Assert.Equal(new[] { 9001L, 9002L, 9003L }, Enumerable.Range(0, 3).Select(i => w.RoundAt(i).AmmoTypeId).ToArray());
        Assert.All(Enumerable.Range(0, 3), i => Assert.False(string.IsNullOrEmpty(w.RoundAt(i).Name)));
        Assert.Equal((byte)0, w.LoadedIndex);
        h.World.GetComponentRW<AmmoLoadout>(tank).Loaded = 2;
        h.Steps(2);
        Assert.Equal((byte)2, h.Station.Unit.Ammo[0].LoadedIndex);
    }

    /// <summary>
    /// DD-040 D-4: a round pick in the control frame reaches HROT's operator frame, HROT's brain orders it and the weapon task loads the NAMED round after ONE reload; the same counter again picks nothing; an older client (zeros) changes nothing.
    /// 🔴 Mutations: the pick not forwarded ⇒ the round stays; the counter forwarded raw after a switch (see the re-base rail).
    /// </summary>
    [Fact]
    public void A_pick_loads_the_named_round_after_one_reload_and_zeros_change_nothing()
    {
        using var h = new Stage();
        var tank = AddGun(h, out var weaponTask);
        h.Steps(2);
        Assert.True(h.Station.Join(new PlayerJoin(PlayerJoinKind.Unit, 2501, null)));
        h.Hold(tank);
        h.Steps(3);
        Assert.Equal((PlayerSlotState.Playing, 2501), (h.Station.Slot.State, h.Station.Slot.UnitId));
        h.World.Bus.SwapBuffers();
        h.Read<PossessRequestEvent>();
        var brain = default(OperatorControlBehavior.ManualControlState);
        void Frame(PlayerControl c)
        {
            h.Station.Control(c);
            h.World.Bus.SwapBuffers();
            foreach (var f in h.Read<OperatorControlFrameEvent>().Where(f => f.Unit == tank))
            {
                PossessionSystem.ApplyFrame(h.World, in f);
            }

            OperatorControlBehavior.OperateWeaponWith(h.World, tank, ref brain, 0u, h.World.GetComponentRO<OperatorInput>(tank));
            weaponTask.Execute(tank, ref h.World.GetComponentRW<WeaponChannel>(tank), h.World, 1f / 60f);
        }

        Frame(Stage.Frame(1));                                      // an older client: all zeros
        Assert.Equal(9001L, AmmoChoice.LoadedAmmo(h.World, tank));
        Frame(Stage.Frame(2, pick: 1, slot: 0, index: 2));          // pick the third round
        Assert.Equal(9003L, AmmoChoice.LoadedAmmo(h.World, tank));
        Assert.True(h.World.GetComponentRO<AmmoLoadout>(tank).SwitchRemaining > 0f, "one reload, as a switch");
        h.World.GetComponentRW<AmmoLoadout>(tank).SwitchRemaining = 0f;
        Frame(Stage.Frame(3, pick: 1, slot: 0, index: 0));          // the same counter: no new press
        Assert.Equal(9003L, AmmoChoice.LoadedAmmo(h.World, tank));
        Frame(Stage.Frame(4, pick: 2, slot: 0, index: 7));          // an unknown index: ignored
        Assert.Equal((9003L, 0f), (AmmoChoice.LoadedAmmo(h.World, tank), h.World.GetComponentRO<AmmoLoadout>(tank).SwitchRemaining));
    }

    /// <summary>A unit with a three-round main gun (20 / 10 / 12) and the HUD mirror, as HROT's M1 carries them.</summary>
    private static Entity AddGun(Stage h, out Fdp.Toolkit.Combat.Executors.AimAndFireExecutor weaponTask)
    {
        weaponTask = new Fdp.Toolkit.Combat.Executors.AimAndFireExecutor();
        foreach (var (id, name) in new[] { (9001L, "120mm APFSDS"), (9002L, "120mm HEAT-MP"), (9003L, "tank HE-FRAG") })
        {
            if (!h.TestTkb.TryGetByType(id, out _))
            {
                h.TestTkb.Register(new Fdp.Interfaces.TkbTemplate(name, id));
            }
        }

        var e = h.AddHrotEntity(2501, new Vector3(5, 5, 0), "M1", tkb: 322);
        h.World.AddComponent(e, new Hrot.Common.Playable { Side = ForceId.Friend, SlotName = new FixedString32("M1") });
        h.World.AddComponent(e, new WeaponState { Ammo = 42, MaxAmmo = 42, MagazineSize = 1, MagazineRounds = 1, ReloadSeconds = 6f });
        h.World.AddComponent(e, new AmmoLoadout());
        ref var load = ref h.World.GetComponentRW<AmmoLoadout>(e);
        load = AmmoLoadout.From(new List<AmmoLoadDto> { new() { AmmoGuid = 9001, Rounds = 20 }, new() { AmmoGuid = 9002, Rounds = 10 }, new() { AmmoGuid = 9003, Rounds = 12 } });
        h.World.AddComponent(e, new WeaponAmmo { Count = 1, Load0 = 9001, Ammo0 = 42 });
        h.World.AddComponent(e, new WeaponChannel());
        return e;
    }

    /// <summary>
    /// DD-040 D-5 (CE-11107): the slots are HROT's ONE shared rule. An EXPOSED gunner (the M2 pickup's) lists his rifle (slot 0) AND the gun he controls (32); a CLOSED seat's gunner (an RWS operator) lists the gun only. The seat
    /// starts on the gun (HROT's CE-1307): the client's Mount 0 (it has no idea) reaches the brain as 32; a Mount the client then PICKS (a different one) is honoured. 🔴 Mutations: the closed-seat rule dropped ⇒ the rifle
    /// is listed; the default dropped ⇒ the brain gets 0 (his rifle) - the live RWS defect.
    /// </summary>
    [Theory]
    [InlineData(false, new int[] { 0, 32 })]
    [InlineData(true, new int[] { 32 })]
    public void The_seated_gunners_slots_follow_the_shared_rule_and_the_seat_starts_on_the_gun(bool closed, int[] expectedSlots)
    {
        using var h = new Stage(closed);
        h.PlayPickup();
        h.Station.Control(Stage.Frame(1, seat: 0));
        h.Station.Control(Stage.Frame(2, seat: 1));         // G: the gunner
        h.Apply();
        h.Steps(2);
        Assert.Equal(GunnerId, h.Station.Slot.UnitId);
        Assert.Equal((false, h.Gunner), (h.World.HasComponent<PossessedBy>(h.Pickup), Fdp.Toolkit.Combat.WeaponSystems.ControllerOf(h.World, h.Gun)));   // the seat's man controls the gun
        Assert.Equal(expectedSlots, h.Station.Unit.Ammo.Select(a => (int)a.Mount).ToArray());
        h.World.Bus.SwapBuffers();
        h.Read<OperatorControlFrameEvent>();
        h.Station.Control(Stage.Frame(3, seat: 1, mount: 0));   // the client knows nothing of slot 32 and sends 0
        h.World.Bus.SwapBuffers();
        Assert.Equal((byte)32, h.Read<OperatorControlFrameEvent>().Last(f => f.Unit == h.Gunner).Mount);
        h.Station.Control(Stage.Frame(4, seat: 1, mount: 9));   // a pick of its own
        h.World.Bus.SwapBuffers();
        Assert.Equal((byte)9, h.Read<OperatorControlFrameEvent>().Last(f => f.Unit == h.Gunner).Mount);
        h.Station.Control(Stage.Frame(5, seat: 1, mount: 0));   // and back to slot 0 on purpose: a pick, not the default any more
        h.World.Bus.SwapBuffers();
        Assert.Equal((byte)0, h.Read<OperatorControlFrameEvent>().Last(f => f.Unit == h.Gunner).Mount);
    }
}

/// <summary>HROT's pickup (driver seat 0, gunner seat 1, a pintle station 2 operated by seat 1 holding an M2) with a man in the gunner seat, as HROT's own seat rails build it, in a harness world (DD-040 rails).</summary>
internal static class PickupFixtures
{
    public const int PickupId = 2301, GunnerId = 2302, GunId = 2303;

    public static PlayerControl Frame(uint seq, byte seat = 0, byte shot = 0, byte pick = 0, byte slot = 0, byte index = 0, byte ammo = 0, byte mount = 0)
        => new(seq, 0f, 0f, 0f, 0f, 0f, 0, false, mount, default, 0, shot, 0, ammo, 0, 0, 0, 0, 0f, false, default, default, 0, SeatSeq: seat, RoundPickSeq: pick, RoundPickSlot: slot, RoundPickIndex: index);

    private static void Reg<T>(PackHarness h)
        where T : unmanaged
    {
        if (!h.World.IsComponentTypeRegistered<T>())
        {
            h.World.RegisterComponent<T>();
        }
    }

    public static void Build(PackHarness h, out Entity pickup, out Entity gunner, out Entity gun, bool closedGunnerSeat = false)
    {
        Reg<PassengerBuffer>(h); Reg<CarrierSeats>(h); Reg<CarrierStations>(h); Reg<OpenPassengerCabin>(h); Reg<PersonCarrier>(h); Reg<IsEmbarkedTag>(h); Reg<IsAssistingTag>(h); Reg<OperatorUseStatus>(h); Reg<PossessedBy>(h);
        Reg<ActorCapabilityState>(h); Reg<Mountable>(h); Reg<WeaponSystemParams>(h); Reg<Hrot.Common.Playable>(h); Reg<OperatorInput>(h); Reg<WeaponAmmo>(h); Reg<AmmoLoadout>(h); Reg<WeaponState>(h); Reg<OperatorWeaponOrders>(h); Reg<WeaponChannel>(h);
        var pickupType = new Fdp.Interfaces.TkbTemplate("Technical", 320) { DisType = new DISEntityType { Kind = 1, Domain = 1, Country = 225, Category = 1 } };
        pickupType.AddDescriptor(new CarrierDefDto
        {
            Exposure = PassengerExposure.Open,
            Seats =
            {
                new SeatDto { Role = SeatRole.Driver },
                new SeatDto { Role = SeatRole.Gunner, X = -1.5f, Z = 1.4f, Pose = SeatPose.Stand, Exposed = closedGunnerSeat ? false : null },
                new SeatDto { Role = SeatRole.Station, Accepts = MountKinds.Pintle, OperatedBy = 1, NeedsGunner = true, X = -1.5f, Z = 1.4f },
            },
        });
        var man = new Fdp.Interfaces.TkbTemplate("Rifleman", 321);
        man.AddDescriptor(CarrierDefDto.PersonCarrier());
        man.AddDescriptor(new InjuryDefDto());
        var gunType = new Fdp.Interfaces.TkbTemplate("M2", 322);
        gunType.AddDescriptor(new WeaponSystemDto { MountKinds = MountKinds.Pintle, NeedsOperator = true });
        h.TestTkb.Register(pickupType); h.TestTkb.Register(man); h.TestTkb.Register(gunType);
        h.World.SetSingletonManaged<Fdp.Interfaces.ITkbDatabase>(h.TestTkb);
        h.World.SetSingletonManaged(h.Map);
        Entity Make(int id, long type, Fdp.Interfaces.TkbTemplate template)
        {
            var e = h.AddHrotEntity(id, new Vector3(2, 2, 0), template.Name, tkb: type);
            new Fdp.Toolkit.Behavior.Translators.CarrierTkbTranslator().Inject(h.World, e, template);
            new WeaponSystemTkbTranslator().Inject(h.World, e, template);
            new Fdp.Toolkit.Combat.Translators.InjuryTkbTranslator().Inject(h.World, e, template);
            return e;
        }

        pickup = Make(PickupId, 320, pickupType);
        gunner = Make(GunnerId, 321, man);
        gun = Make(GunId, 322, gunType);
        h.World.AddComponent(gunner, new ActorCapabilityState { Capabilities = ActorCapabilities.CanMove | ActorCapabilities.CanShoot | ActorCapabilities.CanInteract });
        h.World.AddComponent(pickup, new Hrot.Common.Playable { Side = ForceId.Friend, SlotName = new FixedString32("Technical") });
        // his own rifle (mount 0), as a rifleman has it
        h.World.AddComponent(gunner, new WeaponState { Ammo = 30, MaxAmmo = 30, MagazineSize = 30, MagazineRounds = 30 });
        h.World.AddComponent(gunner, new WeaponAmmo { Count = 1, Ammo0 = 30, Max0 = 30 });
        Assert.Equal(EmbarkResult.Applied, Embarkation.TryEmbark(h.World, gunner, pickup, SeatRole.Gunner));
        Assert.Equal(EmbarkResult.Applied, Embarkation.TryEmbark(h.World, gun, pickup));
    }
}

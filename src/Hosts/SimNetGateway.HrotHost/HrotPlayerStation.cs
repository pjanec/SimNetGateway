using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Behavior.Possession;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Perception.Radar;
using Fdp.Toolkit.Time;
using Fdp.Toolkit.Tkb.Domain;
using Fdp.Toolkit.Replication.Components;
using Hrot.Common;
using Hrot.Common.Orders;
using Hrot.Look.Hud;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using IGizmoSource = SimNetGateway.Gateway.HrotDis.IGizmoSource;

namespace SimNetGateway.HrotHost;

/// <summary>
/// Where the slot comes from (DD-017 3.2b): step 1 derives it from possession of placed playable units on this node (<see cref="PossessionFlow"/>, where no deploy server runs); step 2
/// is HROT's deploy flow over the node's deploy server (<see cref="DeployFlowPlayerFlow"/>, T-053). The station facade owns the version, the control frames and the unit status; a flow owns the
/// state machine and the offers.
/// </summary>
internal interface IPlayerFlow
{
    PlayerSlotState State { get; }

    int UnitId { get; }

    double RespawnAt { get; }

    IReadOnlyList<PlayerOffer> Offers { get; }

    /// <summary>HROT's own text for the last refused join or timeout of this seat (empty = none); cleared by the next join.</summary>
    string Reason { get; }

    /// <summary>The DIS force of the side the seat plays while it holds a unit (0 = not stated; the slot then derives it from the offer of the unit).</summary>
    byte Side { get; }

    /// <summary>The DIS force of the side the seat last asked for (joined or observed), also before it holds a unit (0 = none asked; a flow with no such notion says 0).</summary>
    byte RequestedSide { get; }

    /// <summary>DD-039: where the seat's trainee stands in HROT's training flow (None = the seat has no training flow).</summary>
    HrotTrainingFlowState Training => HrotTrainingFlowState.None;

    /// <summary>DD-039: the trainee's display name (null = nobody is checked in at the seat's desk).</summary>
    string? Trainee => null;

    /// <summary>Wall milliseconds; tests replace it to move the timeouts.</summary>
    Func<long> NowMs { get; set; }

    /// <summary>Called once per frame on the main thread; <paramref name="live"/> = a scenario runs, <paramref name="replaying"/> = a recording is shown.</summary>
    void Frame(EntityRepository world, bool live, bool replaying);

    bool Join(PlayerJoin request);

    void Leave();

    /// <summary>The world boundary: forget everything about the old world.</summary>
    void Boundary();
}

/// <summary>
/// The host's <see cref="IPlayerStation"/> over HROT's player mode (DD-017 3.6, step 1: the editor node is the station). The flow is
/// <see cref="PossessionFlow"/>; control frames go through HROT's own <c>EntityOrders.Control</c>.
/// </summary>
public sealed class HrotPlayerStation : IPlayerStation, IGizmoSource
{
    private readonly HrotGizmoHost _gizmos;
    private readonly SeatDeviceStation _devices;
    private readonly HrotServices _services;
    private readonly Action<string>? _log;
    private IPlayerFlow _flow;
    private Func<long>? _nowMs;
    private bool _choose = true;
    private bool? _logged;
    private EntityRepository? _world;
    private EntityOrders? _orders;
    private PlayerSlotSnapshot _slot = new(PlayerSlotState.Waiting, 0, 0.0, 0);
    private PlayerUnitStatus _unit = PlayerUnitStatus.None;
    private int _useTarget;
    private byte _mount, _firePref;
    // DD-040 D-5 (CE-11107): the slot a seat that works a weapon STARTS on (HROT's CE-1307 rule, OperatorSlots.SeatDefault) and the client's own Mount when it was taken: while the client keeps sending that
    // one it has not chosen, so the default stands; a different Mount is its pick and is honoured
    private int _seatDefault = -1, _clientMountAtDefault = -1;
    private bool _substituting;
    private bool _detached;
    private readonly List<PlayerWeapon> _ammo = new();
    private readonly UseAction[] _actions = new UseAction[OperatorUseActions.MaxActions];
    private readonly UseAction[] _pressActions = new UseAction[OperatorUseActions.MaxActions];
    private readonly List<PlayerUseAction> _useList = new();
    private readonly DriveHandOver _handOver;
    private long _stepMs = -1;
    private int _controlUnit;
    private byte _clientUseSeq, _fwdUseSeq, _getOutSeq;
    // DD-040: the seat press counter last seen (null = none yet: the first frame only sets the baseline), the unit the seat was playing when it switched (0 = no switch to settle), and the client's press
    // counters at that moment - the NEW unit's brain counts presses from 0, so the counters it is sent are the client's minus these (a press made before the switch is never replayed on the gunner)
    private byte? _clientSeatSeq;
    // DD-048: the display smoke counter last seen (null = none yet: the first frame only adopts it) and the targets already warned about for this client
    private byte? _clientSmokeSeq;
    private readonly HashSet<int> _smokeWarned = new();
    private int _switchedFrom;
    private byte _baseShot, _baseCancel, _baseAmmo, _basePick;
    private readonly List<Entity> _seats = new();
    private string _seatReason = string.Empty;   // DD-040: why the last seat switch was refused (the slot's Reason while the flow states none); cleared by the next accepted switch, a join, a leave and a boundary

    /// <summary>The station number of seat <paramref name="seat"/> (1 ..) of the node <paramref name="node"/> (DD-023 D-11): the node in the low 16 bits, the seat in the high 16; seat 0 is the node itself (the editor's own user).</summary>
    public static int StationOf(int node, int seat) => node | (seat << 16);

    /// <param name="services">What the station reads from the node.</param>
    /// <param name="station">The station this seat possesses as (<see cref="StationOf"/>): the one number every "is this mine" check and the orders' <c>Station</c> use.</param>
    /// <param name="log">Where the one-line decision of the seat's flow goes (null = nowhere).</param>
    /// <param name="traineeDesk">DD-039: the <c>stations.json</c> desk of a seat that is an instructor-led trainee station (null = a game player): the seat then runs <see cref="TraineePlayerFlow"/> over HROT's own training flow of station <c>seat + 1</c>.</param>
    public HrotPlayerStation(HrotServices services, int station, Action<string>? log = null, string? traineeDesk = null)
    {
        _log = log;
        TraineeDesk = traineeDesk;
        _gizmos = new HrotGizmoHost(log);
        _devices = new SeatDeviceStation(station, _gizmos);   // DD-037: this seat's devices, their view and HUD (the HUD is read from the seat's own gizmo host)
        _services = services ?? throw new ArgumentNullException(nameof(services));
        Station = station;
        // ⭐ DD-029 D-1 — HROT's own hand-over (CE-11041), one per seat, over this seat's orders (its station number is the identity)
        _handOver = new DriveHandOver(() => _world, () => Orders);
        _flow = traineeDesk is { Length: > 0 } ? new TraineePlayerFlow(services, station, traineeDesk, _handOver) : new PossessionFlow(services, () => Orders, station, _handOver);
        _gizmos.AnchorMapped = IsPublishedEntity;
    }

    /// <summary>A card's anchor is an entity of the node's map that is alive and not a replica: those are the entities the gateway publishes to DPS under their network id.</summary>
    private bool IsPublishedEntity(int id)
    {
        var map = _services.EntityMap;
        var world = _world;
        if (map is null || world is null)
        {
            return id != 0;
        }

        return map.TryGetEntity(id, out var e) && world.IsAlive(e)
            && !(world.IsComponentTypeRegistered<ReplicationRoute>() && world.HasComponent<ReplicationRoute>(e));
    }

    /// <summary>The station number of this seat.</summary>
    public int Station { get; }

    /// <summary>DD-039: the <c>stations.json</c> desk this seat is bound to as an instructor-led trainee station; null = a game player.</summary>
    public string? TraineeDesk { get; }

    /// <summary>Wall milliseconds; tests replace it to move the timeouts.</summary>
    internal Func<long> NowMs
    {
        get => _flow.NowMs;
        set
        {
            _nowMs = value;
            _flow.NowMs = value;
        }
    }

    /// <summary>The seat's flow (tests read it): <see cref="DeployFlowPlayerFlow"/> where the node serves the deploy flow, else today's <see cref="PossessionFlow"/>.</summary>
    internal IPlayerFlow Flow => _flow;

    private EntityOrders? Orders => _orders;

    public PlayerSlotSnapshot Slot => _slot;

    public IReadOnlyList<PlayerOffer> Offers => _flow.Offers;

    public PlayerUnitStatus Unit => _unit;

    /// <inheritdoc />
    public SeatDevices? Devices => _devices.State;

    /// <summary>The seat's device station (tests read its encoder, counters and the devices it operates).</summary>
    internal SeatDeviceStation DeviceStation => _devices;

    /// <summary>Once per frame, from the host's system: follows HROT's own player state and refreshes the unit status.</summary>
    internal void Frame(EntityRepository world, bool live, bool replaying)
    {
        if (!ReferenceEquals(world, _world))
        {
            _world = world;
            var map = _services.EntityMap;
            _orders = map is null ? null : new EntityOrders(world, map, null) { Station = Station };
            _flow.Boundary();
            _choose = true;
        }

        if (_choose)
        {
            ChooseFlow(world);
        }

        StepHandOver(live && !replaying);
        _flow.Frame(world, live, replaying);
        // DD-037: the seat's devices first (they say which HUD the gizmo host draws), then the host's projector pass, then the HUD it read becomes the seat's
        _devices.Frame(world, HeldBody(world), _flow.NowMs());
        _gizmos.Frame(world, System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
        _devices.AfterGizmos();
        _unit = _flow.State == PlayerSlotState.Playing ? ReadUnit(world) : PlayerUnitStatus.None;
        Refresh();
    }

    /// <summary>
    /// THE decision point of the seat's flow (T-053, once per world and after every boundary, logged once): the deploy flow when the node composed the deploy server over its in-process hub
    /// (the editor, HROT Q114-B), else today's placed-unit possession. The flow it replaces is ended first (its client end closes; a deploy flow frees the seat's slot on the server).
    /// </summary>
    private void ChooseFlow(EntityRepository world)
    {
        _choose = false;
        if (TraineeDesk is not null)
        {
            if (_flow is not TraineePlayerFlow)
            {
                _flow.Boundary();
                _flow = new TraineePlayerFlow(_services, Station, TraineeDesk, _handOver);
                if (_nowMs is not null)
                {
                    _flow.NowMs = _nowMs;
                }
            }

            if (_logged != true)
            {
                _logged = true;
                _log?.Invoke($"player seat {Station}: an instructor-led trainee station of HROT's training station {(Station >> 16) + 1} at desk '{TraineeDesk}'");
            }

            return;
        }

        bool deploy = _services.EntityMap is not null && DeployServer.Exists(world);
        if (deploy != _flow is DeployFlowPlayerFlow)
        {
            _flow.Boundary();
            _flow = deploy ? new DeployFlowPlayerFlow(_services, () => Orders, Station, _handOver) : new PossessionFlow(_services, () => Orders, Station, _handOver);
            if (_nowMs is not null)
            {
                _flow.NowMs = _nowMs;
            }
        }

        if (_logged is { } said && said == deploy)
        {
            return;   // the same decision as the one already logged (a boundary that changes nothing says nothing)
        }

        _logged = deploy;
        _log?.Invoke($"player seat {Station}: {(deploy ? "the deploy flow of HROT's deploy server" : "possession of placed playable units (no deploy server on this node)")}");
    }

    /// <summary>The unit the seat holds as an entity (<see cref="Entity.Null"/> while it holds none): the body whose station is the seat's (HROT's <c>OperatedDevices.StationOf</c> reads its <c>PossessedBy</c> row).</summary>
    private Entity HeldBody(EntityRepository world)
    {
        var map = _services.EntityMap;
        return _flow.State == PlayerSlotState.Playing && map is not null && map.TryGetEntity(_flow.UnitId, out var unit) && world.IsAlive(unit) ? unit : Entity.Null;
    }

    /// <summary>The world boundary: the slot starts over and the gizmo view ends (its client re-sends it to the next runtime, DD-017 3.11).</summary>
    internal void Boundary()
    {
        _flow.Boundary();
        _choose = true;
        _gizmos.SetView(null);
        _devices.Reset();
        _useTarget = 0;
        _mount = 0;
        _seatDefault = -1;
        _substituting = false;
        _firePref = 0;
        ResetPress();
        _handOver.Reset();
        _unit = PlayerUnitStatus.None;
        Refresh();
    }

    /// <summary>
    /// The node's teardown: from now on the station never reads or writes the world (it may run after the simulation thread stopped). Join answers false, Control and
    /// Leave do nothing, the gizmo view ends and no new one is taken. Called before the gateway's farewell tick, whose plugin pumps still call the seam.
    /// </summary>
    internal void Detach()
    {
        _detached = true;
        _orders = null;
        _world = null;
        _gizmos.SetView(null);
        _devices.Reset();
    }

    /// <inheritdoc />
    public void SetView(GizmoViewRequest? view)
    {
        if (!_detached)
        {
            _gizmos.SetView(view);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<GizmoLayerFrame> Take() => _gizmos.Take();

    internal HrotGizmoHost Gizmos => _gizmos;

    /// <inheritdoc />
    /// <remarks>HROT's one addressing rule (<c>PlayerMessageAddressing.Addressed</c>) over this seat's viewer: the unit it holds (Playing), its side (the held unit's, else the side the seat asked for, else Neutral) and its station. No second filter here: the only work is the contract's DIS force back to HROT's force id.</remarks>
    public bool Addressed(string kind, int value)
    {
        int unit = _flow.State == PlayerSlotState.Playing ? _flow.UnitId : 0;
        byte dis = _flow.Side;
        if (dis == 0 && unit != 0)
        {
            var offers = _flow.Offers;
            for (int i = 0; i < offers.Count; i++)
            {
                if (offers[i].UnitId == unit)
                {
                    dis = (byte)offers[i].Force;
                }
            }
        }

        if (dis == 0)
        {
            dis = _flow.RequestedSide;   // a seat that has not deployed: the side it chose (T-055)
        }

        var side = dis switch { 1 => ForceId.Friend, 2 => ForceId.Hostile, _ => ForceId.Neutral };
        if (kind == "Side")
        {
            value = value switch { 1 => (int)ForceId.Friend, 2 => (int)ForceId.Hostile, _ => (int)ForceId.Neutral };
        }

        return Hrot.Common.Messages.PlayerMessageAddressing.Addressed(kind, value, new Hrot.Common.Messages.MessageViewer(unit, side, (StationId)Station));
    }

    public bool Join(PlayerJoin request)
    {
        if (_detached)
        {
            return false;
        }

        bool ok = _flow.Join(request);
        Refresh();
        return ok;
    }

    public void Leave()
    {
        if (_detached)
        {
            return;
        }

        _flow.Leave();
        _devices.Reset();
        _useTarget = 0;
        _mount = 0;
        _seatDefault = -1;
        _substituting = false;
        _firePref = 0;
        ResetPress();
        Refresh();
    }

    /// <summary>
    /// DD-040 D-5 (CE-11107): the Mount the brain gets. A seat that works a weapon starts on its first controlled slot (<see cref="OperatorSlots.SeatDefault"/>, set by <see cref="ReadUnit"/>); the client's Mount is
    /// honoured once it differs from the one it sent when the default was taken (its own pick).
    /// </summary>
    private byte ResolveMount(byte sent)
    {
        if (!_substituting || _seatDefault < 0)
        {
            return sent;
        }

        if (_clientMountAtDefault < 0)
        {
            _clientMountAtDefault = sent;
        }

        if (sent == _clientMountAtDefault)
        {
            return (byte)_seatDefault;
        }

        _substituting = false;   // the client chose: its Mount stands until the next seat default
        return sent;
    }

    public void Control(in PlayerControl frame)
    {
        if (_detached)
        {
            return;
        }

        SmokePress(in frame);   // DD-048: any joined client, also one that only observes, may switch a display's smoke
        if (_flow.State != PlayerSlotState.Playing || _orders is null)
        {
            return;
        }

        _useTarget = frame.UseTarget;
        _mount = ResolveMount(frame.Mount);
        _firePref = frame.FirePref;
        _devices.Control(in frame, _world);   // DD-037: the view's device, the look and the HUD presses
        byte useVerb = ResolveVerb(in frame);
        int useTarget = frame.UseTarget;
        byte useSeq = HandOverPress(in frame, ref useVerb, ref useTarget);
        SeatPress(in frame);
        _orders.Control(_flow.UnitId, new Fdp.Toolkit.Behavior.Possession.OperatorControlFrameEvent
        {
            Seq = frame.Seq,
            Forward = frame.Forward,
            Lateral = frame.Lateral,
            Steer = frame.Steer,
            Yaw = frame.Yaw,
            Vertical = frame.Vertical,
            Gait = frame.Gait,
            Trigger = (byte)(frame.Trigger ? 1 : 0),
            Mount = _mount,
            AimPoint = V(frame.AimPoint),
            Stance = frame.Stance,
            ShotSeq = unchecked((byte)(frame.ShotSeq - _baseShot)),
            CancelSeq = unchecked((byte)(frame.CancelSeq - _baseCancel)),
            AmmoSeq = unchecked((byte)(frame.AmmoSeq - _baseAmmo)),
            ShotTarget = frame.ShotTarget,
            UseSeq = useSeq,
            UseVerb = useVerb,
            UseTarget = useTarget,
            Lean = (byte)Math.Clamp((int)MathF.Round(frame.Lean), 0, 2),
            // DD-037 (V-9, HROT D-75): the control frame carries no Binoculars flag any more - HROT replaced it by the binoculars DEVICE the seat views (ViewedDevice, raised by Viewed)
            LookFrom = V(frame.LookFrom),
            LookDir = V(frame.LookDir),
            FirePref = frame.FirePref,
            RoundPickSeq = unchecked((byte)(frame.RoundPickSeq - _basePick)),   // DD-040 D-4: HROT's operator frame carries the pick; its brain orders it, the weapon task loads it
            RoundPickSlot = frame.RoundPickSlot,
            RoundPickIndex = frame.RoundPickIndex,
        });
    }

    /// <summary>
    /// DD-040 D-1: a NEW press (the client's <c>SeatSeq</c> moved) moves the seat to the next seat of the vehicle, by HROT's one seat rule (<see cref="SeatSwitch.Next"/>: the vehicle itself, then each manned gun; a seat
    /// another station holds is skipped, a one-seat vehicle has no next). It is a possession like a join - <c>Possess(next, Fps)</c> through the same order path, which also lets the unit he leaves go back to its brain
    /// (HROT's C-8) - and the slot follows the unit the seat now holds (<see cref="SeatDrives"/>, the rule the Drive hand-over uses; no second mechanism). The first frame of a seat only sets the baseline, so a stale counter is no press.
    /// Once the slot has moved, the press counters are re-based on the client's, because the gunner's brain starts them at 0.
    /// </summary>
    private void SeatPress(in PlayerControl frame)
    {
        var world = _world;
        var map = _services.EntityMap;
        bool press = _clientSeatSeq is { } seen && frame.SeatSeq != seen;
        _clientSeatSeq = frame.SeatSeq;
        if (_switchedFrom != 0 && _flow.UnitId != _switchedFrom)
        {
            _switchedFrom = 0;
            _baseShot = frame.ShotSeq;
            _baseCancel = frame.CancelSeq;
            _baseAmmo = frame.AmmoSeq;
            _basePick = frame.RoundPickSeq;
        }

        if (!press || _orders is null || world is null || map is null || !map.TryGetEntity(_flow.UnitId, out var unit) || !world.IsAlive(unit))
        {
            return;
        }

        var next = SeatSwitch.Next(world, unit);
        if (next.IsNull || !map.TryGetNetworkId(next, out int id))
        {
            return;
        }

        // HROT answers a refusal at once (a seat another station holds, a unit not possessable): the driver's possession stays (Possess lets nothing go when it refuses) and the reason is the slot's, never a drop to Choosing
        var result = _orders.Possess(id, PossessionMode.Fps);
        if (!result.Accepted)
        {
            _seatReason = result.Detail ?? string.Empty;
            _log?.Invoke($"player seat {Station}: seat switch {_flow.UnitId} -> {id} REFUSED: {_seatReason}");
            return;
        }

        _seatReason = string.Empty;
        _switchedFrom = _flow.UnitId;
        _log?.Invoke($"player seat {Station}: seat switch {_flow.UnitId} -> {id}");
    }

    /// <summary>
    /// DD-048 (D-3, D-4, D-5): a NEW <c>SmokeSeq</c> asks HROT's <c>DisplaySmoke.Request</c> once with the frame's latest values - the node that moves the entity switches it, the gateway never writes the component. The first frame
    /// only adopts the counter. Target 0 is the seat's vehicle (the unit itself when it walks or drives no vehicle) and the actor is the seat's unit. A target that is unknown or dead, or a request HROT does not take, does nothing but one
    /// warning per target.
    /// </summary>
    private void SmokePress(in PlayerControl frame)
    {
        bool press = _clientSmokeSeq is { } seen && frame.SmokeSeq != seen;
        _clientSmokeSeq = frame.SmokeSeq;
        if (!press)
        {
            return;
        }

        var world = _world;
        var map = _services.EntityMap;
        var actor = world is null ? Entity.Null : HeldBody(world);
        var target = Entity.Null;
        if (world is not null && map is not null)
        {
            if (frame.SmokeTarget != 0)
            {
                map.TryGetEntity(frame.SmokeTarget, out target);
            }
            else if (!actor.IsNull)
            {
                target = world.IsComponentTypeRegistered<IsEmbarkedTag>() && world.HasComponent<IsEmbarkedTag>(actor) ? world.GetComponentRO<IsEmbarkedTag>(actor).VehicleEntity : actor;
            }
        }

        if (world is not null && !target.IsNull && world.IsAlive(target) && !IsDead(world, target)
            && Fdp.Toolkit.Motion.DisplaySmoke.Request(world, target, frame.SmokeOn, frame.SmokeRgba, actor))
        {
            return;
        }

        if (_smokeWarned.Add(frame.SmokeTarget))
        {
            _log?.Invoke($"dps: warning: player seat {Station}: the display smoke of entity {frame.SmokeTarget} cannot be switched (unknown or destroyed, or this node has no smoke switching)");
        }
    }

    private static bool IsDead(EntityRepository world, Entity e) =>
        world.IsComponentTypeRegistered<Fdp.Toolkit.Combat.Components.Health>() && world.HasComponent<Fdp.Toolkit.Combat.Components.Health>(e)
        && world.GetComponentRO<Fdp.Toolkit.Combat.Components.Health>(e).Current <= 0f;

    /// <summary>Wall seconds since the last step, through the seat's own clock (<see cref="NowMs"/>: tests move it), into HROT's hand-over (DD-029 D-1).</summary>
    private void StepHandOver(bool running)
    {
        long now = _flow.NowMs();
        float dt = _stepMs < 0 ? 0f : Math.Max(0, now - _stepMs) / 1000f;
        _stepMs = now;
        if (running && !_detached)
        {
            _handOver.Step(dt);
        }
    }

    private void ResetPress()
    {
        _controlUnit = 0;
        _clientUseSeq = 0;
        _fwdUseSeq = 0;
        _clientSeatSeq = null;
        _clientSmokeSeq = null;
        _smokeWarned.Clear();
        _switchedFrom = 0;
        _seatReason = string.Empty;
        _baseShot = _baseCancel = _baseAmmo = _basePick = 0;
    }

    /// <summary>
    /// The use press of a control frame against HROT's hand-over (DD-029 D-1; the same three rules as HROT's own station, <c>PossessionStation</c> §8h.9):
    /// a NEW press (the client's <c>UseSeq</c> moved) while the seat drives a vehicle with its soldier aboard is Get out (<see cref="DriveHandOver.TryGetOut"/>) and is not
    /// forwarded; the soldier's first frame after it carries that press (his only action aboard); a press that resolves to Drive or Pilot arms the hand-over. Returns the
    /// <c>UseSeq</c> to forward: the client's own, except where a press is withheld or the unit just changed (then the new unit's own counter, so a stale press is not replayed on it).
    /// </summary>
    private byte HandOverPress(in PlayerControl frame, ref byte useVerb, ref int useTarget)
    {
        var map = _services.EntityMap;
        var world = _world;
        if (map is null || world is null || !map.TryGetEntity(_flow.UnitId, out var unit) || !world.IsAlive(unit))
        {
            _clientUseSeq = frame.UseSeq;
            _fwdUseSeq = frame.UseSeq;
            return frame.UseSeq;
        }

        bool press = frame.UseSeq != _clientUseSeq;
        _clientUseSeq = frame.UseSeq;
        if (_controlUnit != _flow.UnitId)
        {
            // the seat now plays another unit (the vehicle after the hand-over, the soldier after a Get out): its brain counts presses per unit
            _controlUnit = _flow.UnitId;
            _fwdUseSeq = world.IsComponentTypeRegistered<OperatorUseStatus>() && world.HasComponent<OperatorUseStatus>(unit)
                ? world.GetComponentRO<OperatorUseStatus>(unit).UseSeq : (byte)0;
        }

        if (!_handOver.GetOutRider.IsNull && _handOver.GetOutRider == unit)
        {
            // back in the soldier after a Get out: his first frame carries the Get-out press, as HROT's station queues it
            int vehicle = world.IsComponentTypeRegistered<IsEmbarkedTag>() && world.HasComponent<IsEmbarkedTag>(unit)
                && map.TryGetNetworkId(world.GetComponentRO<IsEmbarkedTag>(unit).VehicleEntity, out int v) ? v : 0;
            _handOver.GetOutSent();
            useVerb = 0;
            useTarget = vehicle;
            _fwdUseSeq = _getOutSeq;
            return _fwdUseSeq;
        }

        if (!press)
        {
            return _fwdUseSeq;
        }

        if (_handOver.TryGetOut(unit))
        {
            _getOutSeq = frame.UseSeq;   // the press is Get out: withheld from the vehicle, sent by the soldier's first frame
            return _fwdUseSeq;
        }

        // the action the press resolves to, the way HROT's brain resolves it (the verb is an index into the offered list)
        map.TryGetEntity(useTarget, out var target);
        int n = OperatorUseActions.For(world, unit, target, _pressActions);
        if (useVerb < n && _pressActions[useVerb] is { Available: true, Verb: UseVerbKind.Drive or UseVerbKind.Pilot } drive && !drive.Target.IsNull)
        {
            _handOver.Arm(unit, drive.Target);
        }

        _fwdUseSeq = frame.UseSeq;
        return _fwdUseSeq;
    }

    private static Vector3 V(HrotVec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    /// <summary>The index a press that names no offered verb is sent with: past every list (at most <see cref="OperatorUseActions.MaxActions"/> long), so HROT's brain answers Refused / NothingToDo for it.</summary>
    internal const byte NotOffered = 255;

    /// <summary>
    /// The verb of a frame as HROT's brain reads it: the POSITION in the list <c>OperatorUseActions.For</c> offers for the frame's target (DD-029 / T-071). A named verb
    /// (<c>ControlFrame.Verb</c>, DD-020 3.3) is the position of its first entry in <paramref name="offered"/>; one the list does not hold, or a verb HROT has no such member for,
    /// is <see cref="NotOffered"/> (the brain refuses it with its own reason; a client never gets a different action than it asked for). No name (None) = the old byte,
    /// which is a raw index (0 = the primary).
    /// </summary>
    internal static byte UseVerbIndexOf(in PlayerControl frame, ReadOnlySpan<UseAction> offered)
    {
        if (frame.Verb == HrotUseVerb.None)
        {
            return frame.UseVerb;
        }

        // the pivot verb into HROT's by member name (a table built once, 0 B); one HROT has no member for is not another verb
        if (!HrotEnum<UseVerbKind>.Has(frame.Verb))
        {
            return NotOffered;
        }

        var verb = HrotEnum<UseVerbKind>.Of(frame.Verb);

        for (int i = 0; i < offered.Length; i++)
        {
            if (offered[i].Verb == verb)
            {
                return (byte)i;
            }
        }

        return NotOffered;
    }

    /// <summary>The frame's verb as an index into the list HROT offers for its target: the list is computed only when the frame names a verb.</summary>
    private byte ResolveVerb(in PlayerControl frame)
    {
        if (frame.Verb == HrotUseVerb.None)
        {
            return frame.UseVerb;
        }

        var map = _services.EntityMap;
        var world = _world;
        int n = 0;
        if (map is not null && world is not null && map.TryGetEntity(_flow.UnitId, out var unit) && world.IsAlive(unit))
        {
            map.TryGetEntity(frame.UseTarget, out var target);
            n = OperatorUseActions.For(world, unit, target, _pressActions);
        }

        return UseVerbIndexOf(in frame, _pressActions.AsSpan(0, n));
    }

    private void Refresh()
    {
        string reason = _flow.Reason is { Length: > 0 } flowReason ? flowReason : _seatReason;
        byte side = _flow.Side;
        var training = _flow.Training;
        string? trainee = _flow.Trainee;
        if (_slot.State != _flow.State || _slot.UnitId != _flow.UnitId || _slot.RespawnAt != _flow.RespawnAt || (_slot.Reason ?? string.Empty) != reason || _slot.Side != side || _slot.Training != training || _slot.Trainee != trainee)
        {
            _slot = new PlayerSlotSnapshot(_flow.State, _flow.UnitId, _flow.RespawnAt, _slot.Version + 1, reason, side, training, trainee);
        }
    }

    /// <summary>
    /// DD-040 D-3: the weapon's rounds in the loadout's order - the mount's <c>AmmoLoadout</c> (up to 4: HROT's <c>HudWords.RoundName</c>, the type id, the rounds left) and which one is loaded. A mount whose loadout this node
    /// does not hold (a unit another node owns: the loadout is not replicated, only the loaded round is, in <c>WeaponAmmo</c>) or that has none sends its one loaded round. Value fields, no list: 0 B on a steady frame.
    /// </summary>
    private static PlayerWeapon WithRounds(EntityRepository world, in PlayerWeapon weapon, Entity mountEntity)
    {
        if (!mountEntity.IsNull && world.IsComponentTypeRegistered<AmmoLoadout>() && world.HasComponent<AmmoLoadout>(mountEntity))
        {
            ref readonly var load = ref world.GetComponentRO<AmmoLoadout>(mountEntity);
            int n = Math.Min((int)load.Count, 4);
            if (n > 0)
            {
                return weapon with
                {
                    RoundCount = (byte)n,
                    LoadedIndex = load.Loaded,
                    Round0 = RoundOf(world, in load, 0),
                    Round1 = n > 1 ? RoundOf(world, in load, 1) : default,
                    Round2 = n > 2 ? RoundOf(world, in load, 2) : default,
                    Round3 = n > 3 ? RoundOf(world, in load, 3) : default,
                };
            }
        }

        return weapon.AmmoTypeId == 0
            ? weapon
            : weapon with { RoundCount = 1, LoadedIndex = 0, Round0 = new PlayerRound(weapon.AmmoName, weapon.AmmoTypeId, weapon.Rounds) };
    }

    private static PlayerRound RoundOf(EntityRepository world, in AmmoLoadout load, int index)
        => new(HudWords.RoundName(world, load.AmmoAt(index)) ?? string.Empty, load.AmmoAt(index), load.RoundsAt(index));

    /// <summary>Health, ammunition per mount and the use verdict of the held unit, each from HROT's own readers; a missing component leaves its part empty.</summary>
    private PlayerUnitStatus ReadUnit(EntityRepository world)
    {
        var map = _services.EntityMap;
        if (map is null || !map.TryGetEntity(_flow.UnitId, out var unit) || !world.IsAlive(unit))
        {
            return PlayerUnitStatus.None;
        }

        double health = 0.0, max = 0.0;
        if (world.IsComponentTypeRegistered<Health>() && world.HasComponent<Health>(unit))
        {
            var h = world.GetComponentRO<Health>(unit);
            health = h.Current;
            max = h.Max;
        }

        double now = SimClock.TotalTimeOf(world);
        var ammo = _ammo;   // reused: the consumer copies what it keeps (hot path: no allocation per frame)
        ammo.Clear();
        // DD-040 D-5 (CE-11107): the slots are HROT's ONE shared rule (OperatorSlots.Slots) - his own mounts, then the weapons he controls as slot 32+k; a closed seat's station gunner is offered the latter only
        Span<int> slots = stackalloc int[OperatorSlots.MaxSlots];
        int slotCount = OperatorSlots.Slots(world, unit, slots);
        for (int i = 0; i < slotCount; i++)
        {
            var (slotHolder, slotLocal) = OperatorSlots.Resolve(world, unit, slots[i]);
            if (slotHolder.IsNull || !world.IsAlive(slotHolder))
            {
                continue;
            }

            if (world.IsComponentTypeRegistered<WeaponAmmo>() && world.HasComponent<WeaponAmmo>(slotHolder) && slotLocal < world.GetComponentRO<WeaponAmmo>(slotHolder).Count && slotLocal < WeaponAmmo.MaxMounts)
            {
                // the weapon line of HROT's HUD (Hud.WeaponLine), field by field
                var a = world.GetComponentRO<WeaponAmmo>(slotHolder);
                var dto = CombatTkb.MountOf(world, slotHolder, slotLocal);
                long loaded = a.LoadedOf(slotLocal) != 0 ? a.LoadedOf(slotLocal) : unchecked((long)(dto?.AmmoGuid ?? 0UL));
                string kind = dto is { Hands: true } ? HudWords.HandsKind : HudWords.KindOf(dto?.Category ?? WeaponCategory.Unknown);
                var weapon = new PlayerWeapon((byte)slots[i], kind, HudWords.RoundName(world, loaded) ?? string.Empty, loaded, a.AmmoOf(slotLocal), a.MaxOf(slotLocal), a.MagazineOf(slotLocal), a.LoadedRoundsOf(slotLocal),
                    a.IsBusy(slotLocal), a.IsHot(slotLocal), a.HeatPercentAt(slotLocal, now));
                ammo.Add(WithRounds(world, weapon, WeaponMountQuery.MountEntity(world, slotHolder, slotLocal)));
            }
            else if (slotHolder != unit)
            {
                // a controlled weapon system that carries no WeaponAmmo: its WeaponState says what it holds
                var state = world.IsComponentTypeRegistered<WeaponState>() && world.HasComponent<WeaponState>(slotHolder) ? world.GetComponentRO<WeaponState>(slotHolder) : default;
                var dto = CombatTkb.MountOf(world, slotHolder, 0);
                long loaded = unchecked((long)(dto?.AmmoGuid ?? 0UL));
                string kind = HudWords.KindOf(dto?.Category ?? WeaponCategory.Unknown);
                ammo.Add(WithRounds(world, new PlayerWeapon((byte)slots[i], kind, HudWords.RoundName(world, loaded) ?? string.Empty, loaded, state.Ammo, state.MaxAmmo, state.MagazineRounds, -1, false, false, 0),
                    Entity.Null));
            }
        }

        int seatDefault = OperatorSlots.SeatDefault(slots[..slotCount]);
        if (seatDefault != _seatDefault)
        {
            _seatDefault = seatDefault;
            _substituting = seatDefault >= 0;   // a new seat default: it stands until the client sends something other than what it sent when it was taken
            _clientMountAtDefault = -1;
        }

        byte verb = 0;
        int useTarget = 0;
        string useLabel = string.Empty;
        var target = Entity.Null;
        if (_useTarget != 0)
        {
            map.TryGetEntity(_useTarget, out target);
        }

        int actions = OperatorUseActions.For(world, unit, target, _actions);   // the span overload, into a reused buffer
        var useList = _useList;   // reused: the whole offered list in HROT's order (DD-029 D-3), the consumer copies what it keeps
        useList.Clear();
        for (int i = 0; i < actions; i++)
        {
            var offered = _actions[i];
            useList.Add(new PlayerUseAction(PivotEnum<HrotUseVerb>.Of(offered.Verb), HudWords.Label(world, offered), offered.Available, PivotEnum<HrotUseReason>.Of(offered.Reason), offered.HoldOnly));
        }

        for (int i = 0; i < actions; i++)
        {
            var action = _actions[i];
            if (action.Available)
            {
                verb = (byte)action.Verb;
                useLabel = HudWords.Label(world, action);
                if (!action.Target.IsNull && world.IsAlive(action.Target) && world.HasComponent<NetworkIdentity>(action.Target))
                {
                    useTarget = world.GetComponentRO<NetworkIdentity>(action.Target).Value;
                }

                break;
            }
        }

        // the selected weapon: a controlled weapon system's mount 0 for a slot of 32 or more, else the unit's own mount
        var (holder, local) = OperatorSlots.Resolve(world, unit, _mount);
        var fireMode = HrotFireMode.Sight;
        float spread = 0f;
        if (!holder.IsNull && world.IsAlive(holder))
        {
            var mount = CombatTkb.MountOf(world, holder, local);
            fireMode = PivotEnum<HrotFireMode>.Of(OperatorFireModes.Of(world, holder, mount, 0L, _firePref));
            spread = HitModel.Sigma(world, holder, mount, now);
        }

        // the use press the brain last answered, shown by the client when it is its own last press
        byte useSeq = 0;
        var outcome = HrotUseOutcome.None;
        var reason = HrotUseReason.Unknown;
        if (world.IsComponentTypeRegistered<OperatorUseStatus>() && world.HasComponent<OperatorUseStatus>(unit))
        {
            var status = world.GetComponentRO<OperatorUseStatus>(unit);
            useSeq = status.UseSeq;
            outcome = PivotEnum<HrotUseOutcome>.Of(status.Outcome);
            reason = PivotEnum<HrotUseReason>.Of(status.Reason);
        }

        // the aircraft warnings; a missile warning is a launch cue while its time to impact (counted from its arrival) has not run out, as HROT's fighter HUD reads it
        var radar = HrotRadarWarningLevel.None;
        float radarBearing = 0f;
        if (world.IsComponentTypeRegistered<RadarWarning>() && world.HasComponent<RadarWarning>(unit))
        {
            var warning = world.GetComponentRO<RadarWarning>(unit);
            radar = PivotEnum<HrotRadarWarningLevel>.Of(warning.Level);
            radarBearing = warning.BearingDeg;
        }

        bool launch = false;
        float missileBearing = 0f, timeToImpact = 0f;
        var seeker = HrotMissileSeeker.Unknown;
        if (world.IsComponentTypeRegistered<MissileWarning>() && world.HasComponent<MissileWarning>(unit))
        {
            var warning = world.GetComponentRO<MissileWarning>(unit);
            float left = warning.TimeToImpactS - (float)(now - warning.At.Seconds);
            if (left > 0f)
            {
                launch = true;
                missileBearing = warning.BearingDeg;
                timeToImpact = left;
                seeker = PivotEnum<HrotMissileSeeker>.Of(warning.Seeker);
            }
        }

        // DD-040 D-2: the seat the player holds and how many seats he may go to - HROT's one seat rule (SeatSwitch), read into a reused list
        byte seat = 0, seatCount = 0;
        var vehicle = SeatSwitch.VehicleOf(world, unit);
        if (!vehicle.IsNull)
        {
            SeatSwitch.SeatsFor(world, unit, _seats);
            seatCount = _seats.Count >= 2 ? (byte)Math.Min(_seats.Count, 255) : (byte)0;
            seat = unit == vehicle ? (byte)1 : SeatSwitch.StationOf(world, unit, out _, out _, out _) ? (byte)2 : (byte)0;
        }

        return new PlayerUnitStatus(health, max, ammo, verb, useTarget, _mount, fireMode, useLabel, useSeq, outcome, reason, spread, radar, radarBearing, launch, missileBearing,
            timeToImpact, seeker, verb == 0 ? HrotUseVerb.None : PivotEnum<HrotUseVerb>.Of((UseVerbKind)verb), useList, seat, seatCount);
    }
}

/// <summary>
/// DD-029 D-2, ONE rule for both flows (T-072): the unit a seat that is Playing reports is the unit it DRIVES, the Fps unit HROT's hand-over holds for the seat's station
/// (<see cref="DriveHandOver.HeldHere(out int)"/>); while nothing is held as Fps (between the hand-over's steps) the flow's own unit stays. The possession flow stores the answer
/// in its <c>UnitId</c>; the deploy flow, whose unit is HROT's deploy flow's (the soldier it deployed), overlays it.
/// </summary>
internal static class SeatDrives
{
    public static int UnitOf(DriveHandOver? handOver, int flowUnit)
    {
        if (handOver is null || flowUnit == 0)
        {
            return flowUnit;
        }

        var held = handOver.HeldHere(out int id);
        return !held.IsNull && id != flowUnit ? id : flowUnit;
    }
}

/// <summary>
/// Step 1: the editor node is the station. Offers are the placed units carrying <c>Playable</c>; joining a unit is HROT's <c>EntityOrders.Possess</c> and the
/// slot follows <c>PossessedBy</c> (TakingControl until this station holds the unit, Playing, Dead when the unit is out of the fight). Roles come with the deploy flow.
/// </summary>
internal sealed class PossessionFlow : IPlayerFlow
{
    private const long TimeoutMs = 10_000;

    private readonly HrotServices _services;
    private readonly Func<EntityOrders?> _orders;
    private readonly int _station;
    private readonly DriveHandOver? _handOver;
    private readonly List<PlayerOffer> _offers = new();
    private EntityRepository? _world;
    private EntityQuery? _query;
    private bool _live, _replaying;
    private long _deadline;
    private int _releaseUnit;
    private long _releaseDeadline;
    private bool _sweep;
    private readonly Dictionary<int, long> _sweepAsked = new();

    // Units a player of this station has asked to possess; kept across world boundaries, so the sweep never releases a unit this node holds for another reason
    // (the editor operator possessing a playable unit, or a host where no player plugin is installed).
    private readonly HashSet<int> _joined = new();

    /// <param name="handOver">The seat's HROT hand-over (DD-029 D-2): the unit the slot reports follows the unit the seat DRIVES (<see cref="DriveHandOver.HeldHere(out int)"/>), so after a Drive the slot names the vehicle. Null = the slot only follows its joined unit.</param>
    public PossessionFlow(HrotServices services, Func<EntityOrders?> orders, int station, DriveHandOver? handOver = null)
    {
        _services = services;
        _orders = orders;
        _station = station;
        _handOver = handOver;
        NowMs = () => Environment.TickCount64;
    }

    public Func<long> NowMs { get; set; }

    /// <summary>The seat's side is not tracked here: the slot derives it from the offer of the held unit.</summary>
    public byte Side => 0;

    public byte RequestedSide => 0;

    public PlayerSlotState State { get; private set; } = PlayerSlotState.Waiting;

    public int UnitId { get; private set; }

    public double RespawnAt => 0.0;

    /// <summary>HROT's own text for the last refused join of this station (empty = none); cleared by the next join.</summary>
    public string Reason { get; private set; } = string.Empty;

    public IReadOnlyList<PlayerOffer> Offers => _offers;

    public void Boundary()
    {
        _world = null;
        _query = null;
        _offers.Clear();
        _releaseUnit = 0;
        UnitId = 0;
        State = PlayerSlotState.Waiting;
        _sweep = true;
        _sweepAsked.Clear();
    }

    public void Frame(EntityRepository world, bool live, bool replaying)
    {
        _live = live;
        _replaying = replaying;
        if (!ReferenceEquals(world, _world))
        {
            _world = world;
            if (!world.IsComponentTypeRegistered<Playable>())
            {
                world.RegisterComponent<Playable>();
            }

            _query = world.Query().With<Playable>().With<NetworkIdentity>().Build();
        }

        if (!live)
        {
            _offers.Clear();
            UnitId = 0;
            _releaseUnit = 0;
            _replayObserving = false;
            State = PlayerSlotState.Waiting;
            return;
        }

        if (replaying)
        {
            // a recording is shown: no HROT call, the player only observes
            _offers.Clear();
            UnitId = 0;
            _releaseUnit = 0;
            _replayObserving = true;
            State = PlayerSlotState.Observing;
            return;
        }

        if (State == PlayerSlotState.Waiting || (State == PlayerSlotState.Observing && _replayObserving))
        {
            State = PlayerSlotState.Choosing;
        }

        _replayObserving = false;
        RefreshOffers(world);
        Sweep(world);
        FollowDriven();
        Follow(world);
        LetGoOfLateGrant(world);
    }

    private bool _replayObserving;

    // T-082: the buffer the offers are rebuilt into every step (grown, never shrunk) and the slot names already turned into strings (a name is a string once, not per step)
    private readonly List<PlayerOffer> _fresh = new();
    private readonly Dictionary<FixedString32, string?> _slotNames = new();

    /// <summary>Rebuilds the offers every step into a reused buffer, sorted by unit id (an insertion sort: the set is small and nearly sorted), and replaces <c>_offers</c> only when it differs. 0 B in the steady state.</summary>
    private void RefreshOffers(EntityRepository world)
    {
        var fresh = _fresh;
        fresh.Clear();
        foreach (var e in _query!)
        {
            if (!world.IsAlive(e))
            {
                continue;
            }

            var playable = world.GetComponentRO<Playable>(e);
            int force = playable.Side switch { ForceId.Friend => 1, ForceId.Hostile => 2, _ => 3 };
            if (!_slotNames.TryGetValue(playable.SlotName, out var name))
            {
                string text = playable.SlotName.ToString();
                _slotNames[playable.SlotName] = name = string.IsNullOrEmpty(text) ? null : text;
            }

            var offer = new PlayerOffer(world.GetComponentRO<NetworkIdentity>(e).Value, name, force);
            int at = fresh.Count;
            fresh.Add(offer);
            while (at > 0 && fresh[at - 1].UnitId > offer.UnitId)
            {
                fresh[at] = fresh[at - 1];
                at--;
            }

            fresh[at] = offer;
        }

        bool same = fresh.Count == _offers.Count;
        for (int i = 0; same && i < fresh.Count; i++)
        {
            same = fresh[i].Equals(_offers[i]);
        }

        if (!same)
        {
            _offers.Clear();
            _offers.AddRange(fresh);
        }
    }

    /// <summary>
    /// DD-029 D-2: a seat that is Playing reports the unit it DRIVES. HROT's hand-over (Drive: the soldier rides, the vehicle is possessed; Get out: the other way) moves the Fps
    /// possession from one unit to another; the slot names whichever unit the station holds as Fps now. While the hand-over is between its steps nothing is held as Fps and the
    /// slot stays on its unit.
    /// </summary>
    private void FollowDriven()
    {
        if (_handOver is null || State != PlayerSlotState.Playing || UnitId == 0)
        {
            return;
        }

        UnitId = SeatDrives.UnitOf(_handOver, UnitId);
    }

    /// <summary>The slot follows HROT's own possession state of the unit.</summary>
    private void Follow(EntityRepository world)
    {
        if (State is not (PlayerSlotState.TakingControl or PlayerSlotState.Playing or PlayerSlotState.Dead))
        {
            return;
        }

        var map = _services.EntityMap;
        bool known = map is not null && map.TryGetEntity(UnitId, out _);
        Entity unit = default;
        if (known)
        {
            map!.TryGetEntity(UnitId, out unit);
        }

        bool gone = !known || !world.IsAlive(unit);
        switch (State)
        {
            case PlayerSlotState.TakingControl:
                if (!gone && !PossessionSystem.Alive(world, unit))
                {
                    State = PlayerSlotState.Dead;
                }
                else if (!gone && PossessionSystem.HolderOf(world, unit) == _station)
                {
                    State = PlayerSlotState.Playing;
                }
                else if (!gone && PossessionSystem.HolderOf(world, unit) is { } other && other != _station && _orders() is { } orders
                    && StationClaims.ForPossess(world, unit, _station, out _) != ClaimRefusal.None)
                {
                    // the race of two seats for one unit (DD-023 5b): the other station was granted it. Asking again is refused with HROT's own text (a refused possess changes nothing)
                    // and the seat is back to choosing at once instead of waiting out the timeout.
                    var refused = orders.Possess(UnitId);
                    Reason = refused.Accepted ? string.Empty : refused.Detail ?? string.Empty;
                    UnitId = 0;
                    State = PlayerSlotState.Choosing;
                }
                else if (gone || NowMs() >= _deadline)
                {
                    if (!gone)
                    {
                        _releaseUnit = UnitId;   // a grant that comes late is let go again
                        _releaseDeadline = NowMs() + TimeoutMs;
                    }

                    UnitId = 0;
                    State = PlayerSlotState.Choosing;
                }

                break;
            case PlayerSlotState.Playing:
                if (gone)
                {
                    UnitId = 0;
                    State = PlayerSlotState.Choosing;
                }
                else if (!PossessionSystem.Alive(world, unit))
                {
                    State = PlayerSlotState.Dead;
                }
                else if (PossessionSystem.HolderOf(world, unit) != _station && _handOver is not { Handing: true })   // a hand-over in progress moves the possession between two units: wait for it
                {
                    UnitId = 0;   // released by HROT or taken by another station
                    State = PlayerSlotState.Choosing;
                }

                break;
            case PlayerSlotState.Dead:
                if (gone)
                {
                    UnitId = 0;
                    State = PlayerSlotState.Choosing;
                }

                break;
        }
    }

    /// <summary>
    /// After a world boundary nobody plays here, but an in-place restore (a checkpoint, a keyframe, the end of a dry run) puts back the world's <c>PossessedBy</c>, which
    /// HROT keeps in its binary snapshots: a playable unit held by this node would stay possessed, its AI paused, with no player. So on the live frames after a boundary
    /// every playable unit this node holds that a player of this station once joined - other than the one a new player is taking - is released, asked again at most
    /// once a second (HROT applies a release only while time runs), until none is held. Units no player joined are not this station's to release.
    /// </summary>
    private void Sweep(EntityRepository world)
    {
        if (!_sweep)
        {
            return;
        }

        bool held = false;
        foreach (var e in _query!)
        {
            if (!world.IsAlive(e) || PossessionSystem.HolderOf(world, e) != _station)
            {
                continue;
            }

            int id = world.GetComponentRO<NetworkIdentity>(e).Value;
            if (!_joined.Contains(id))
            {
                continue;   // held by this node, but not through a player of this station
            }

            if (id == UnitId || id == _releaseUnit)
            {
                continue;   // the new player's unit, or one already being let go
            }

            held = true;
            long now = NowMs();
            if (!_sweepAsked.TryGetValue(id, out long asked) || now - asked >= 1000)
            {
                _sweepAsked[id] = now;
                _orders()?.Unpossess(id);
            }
        }

        if (!held)
        {
            _sweep = false;
            _sweepAsked.Clear();
        }
    }

    private void LetGoOfLateGrant(EntityRepository world)
    {
        if (_releaseUnit == 0)
        {
            return;
        }

        var map = _services.EntityMap;
        if (map is not null && map.TryGetEntity(_releaseUnit, out var unit) && world.IsAlive(unit) && PossessionSystem.HolderOf(world, unit) == _station)
        {
            _orders()?.Unpossess(_releaseUnit);
            _releaseUnit = 0;
        }
        else if (NowMs() >= _releaseDeadline)
        {
            _releaseUnit = 0;
        }
    }

    public bool Join(PlayerJoin request)
    {
        if (_replaying)
        {
            State = PlayerSlotState.Observing;
            return false;
        }

        if (!_live || State is not (PlayerSlotState.Choosing or PlayerSlotState.Observing or PlayerSlotState.Dead))
        {
            return false;
        }

        switch (request.Kind)
        {
            case PlayerJoinKind.Observe:
                UnitId = 0;
                State = PlayerSlotState.Observing;
                return true;
            case PlayerJoinKind.Unit:
                if (!_offers.Any(o => o.UnitId == request.UnitId) || _orders() is not { } orders)
                {
                    return false;
                }

                var asked = orders.Possess(request.UnitId);
                if (!asked.Accepted)
                {
                    Reason = asked.Detail ?? string.Empty;   // HROT's refusal text (a unit another station holds, the wrong side ...)
                    return false;
                }

                Reason = string.Empty;

                _joined.Add(request.UnitId);
                UnitId = request.UnitId;
                _deadline = NowMs() + TimeoutMs;
                State = PlayerSlotState.TakingControl;
                return true;
            default:
                return false;   // roles come with the deploy flow of a player node
        }
    }

    public void Leave()
    {
        switch (State)
        {
            case PlayerSlotState.Playing:
                _orders()?.Unpossess(UnitId);
                break;
            case PlayerSlotState.TakingControl:
                _releaseUnit = UnitId;
                _releaseDeadline = NowMs() + TimeoutMs;
                break;
            case PlayerSlotState.Observing or PlayerSlotState.Dead:
                break;
            default:
                return;
        }

        UnitId = 0;
        State = PlayerSlotState.Choosing;
    }
}

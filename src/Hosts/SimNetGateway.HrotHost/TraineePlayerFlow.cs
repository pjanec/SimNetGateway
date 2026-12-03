using Fdp.Core;
using Hrot.Common.Orders;
using Hrot.Gameplay;
using Hrot.Training.Station;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using GwState = SimNetGateway.Gateway.HrotDis.PlayerSlotState;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-039 (T-091, P-5): a seat that is an instructor-led TRAINEE station - the third <see cref="IPlayerFlow"/>. It does not deploy by itself and holds no copy of HROT's training flow (R-157): it binds HROT's training station <c>seat + 1</c> (the seat's own
/// station id, <c>StationId.Of(node, seat)</c> = <c>HrotPlayerStation.StationOf(node, seat)</c>) to its configured desk (<see cref="TrainingSeats.Bind"/>) and reads HROT's own <see cref="TrainingFlow"/> of that station (<see cref="TrainingSeats.FlowOf"/>)
/// and the <see cref="LocalSeat"/> under it (<see cref="TrainingSeats.SeatOf"/>). HROT's flow listens for a check-in at the desk (the armoury kiosk, the instructor's web app) and, while the instructor's scenario is live, sends the trainee's deploy request
/// with his check-in and devices through that seat; the deploy server validates, spawns, outfits and records him. This class only MAPS what HROT shows onto the seam: the slot's state follows the seat's deploy flow (Requesting, TakingControl, Playing, Dead; Waiting
/// otherwise), the unit is the man the seat holds (as <see cref="DeployFlowPlayerFlow"/> reads it), <see cref="Training"/> is the flow's own state and <see cref="Trainee"/> the key of the trainee who checked in. The seats are ticked by HROT's host (the editor's
/// <c>TrainingStationCore.Tick</c>), never here. A refusal HROT states (a check-in refused, the load failed) is the slot's reason. No training seats on the node, or an unknown desk: the slot stays Waiting and says why. A seat of the station is bound once per world
/// (a boundary closes it: the flow and the seat are disposed, the gate binding dropped). Main thread only.
/// </summary>
internal sealed class TraineePlayerFlow : IPlayerFlow
{
    private readonly HrotServices _services;
    private readonly int _station;
    private readonly string _desk;
    private readonly DriveHandOver? _handOver;
    private EntityRepository? _world;
    private TrainingSeats? _seats;
    private TrainingFlow? _flow;
    private LocalSeat? _seat;
    private string _problem = string.Empty;
    private byte _requestedSide;

    /// <param name="station">The seat's station id (<see cref="HrotPlayerStation.StationOf"/>); HROT's training station is its index + 1.</param>
    /// <param name="desk">The <c>stations.json</c> id of the desk the seat is bound to.</param>
    public TraineePlayerFlow(HrotServices services, int station, string desk, DriveHandOver? handOver = null)
    {
        _services = services;
        _station = station;
        _desk = desk;
        _handOver = handOver;
        NowMs = () => Environment.TickCount64;
    }

    /// <summary>HROT's training station number of this seat (1-based): <c>StationId.Of(node, n - 1)</c> is the seat's own station, so <c>n = seat index + 1</c>.</summary>
    public int TrainingStation => (int)((uint)_station >> 16) + 1;

    /// <summary>The desk this seat is bound to.</summary>
    public string Desk => _desk;

    /// <summary>HROT's flow of this seat's station (null until the first frame found training seats; tests read it).</summary>
    internal TrainingFlow? Flow => _flow;

    public Func<long> NowMs { get; set; }

    public HrotTrainingFlowState Training => _flow is null ? HrotTrainingFlowState.None : PivotEnum<HrotTrainingFlowState>.Of(_flow.State);

    public string? Trainee => _flow?.Snapshot().Trainee;

    public GwState State => (_seat?.Flow.State) switch
    {
        DeployFlowState.Requesting => GwState.Requesting,
        DeployFlowState.TakingControl => GwState.TakingControl,
        DeployFlowState.Playing => GwState.Playing,
        DeployFlowState.Dead => GwState.Dead,
        _ => GwState.Waiting,   // nothing held: waiting for the check-in, the instructor's scenario, the deploy request
    };

    public int UnitId => _seat?.Flow is { State: DeployFlowState.TakingControl or DeployFlowState.Playing or DeployFlowState.Dead } f
        ? (f.State == DeployFlowState.Playing ? SeatDrives.UnitOf(_handOver, f.UnitNetId) : f.UnitNetId) : 0;

    public double RespawnAt => _seat?.Flow.RespawnAtSim ?? 0.0;

    /// <summary>HROT's own refusal text (the flow's, else the seat's), else why this seat cannot train.</summary>
    public string Reason => _flow is { LastRefusal.Length: > 0 } f ? f.LastRefusal : _seat?.Flow.LastRefusal is { Length: > 0 } s ? s : _problem;

    public byte Side => UnitId == 0 || _seat is null ? (byte)0 : DisForce(_seat.Flow.Side);

    public byte RequestedSide => _requestedSide;

    /// <summary>A trainee does not choose: HROT's flow requests the deploy from the instructor's scenario.</summary>
    public IReadOnlyList<PlayerOffer> Offers => Array.Empty<PlayerOffer>();

    public void Frame(EntityRepository world, bool live, bool replaying)
    {
        if (!ReferenceEquals(world, _world))
        {
            Drop();
            _world = world;
        }

        if (_flow is null)
        {
            Bind();
        }
        else if (_seats is not null && !ReferenceEquals(_seats.ExistingFlow(TrainingStation), _flow))
        {
            Drop();   // HROT closed the station (Reset / Close): bind it again next frame
        }

        if (_seat is { } seat && seat.Flow.Side != ForceId.Neutral)
        {
            _requestedSide = DisForce(seat.Flow.Side);
        }
    }

    private void Bind()
    {
        _seats = _services.TrainingSeats();
        if (_seats is null)
        {
            _problem = "this node has no training seats";
            return;
        }

        try
        {
            _seats.Bind(TrainingStation, _desk);
            _flow = _seats.FlowOf(TrainingStation);
            _seat = _seats.SeatOf(TrainingStation);
            _problem = string.Empty;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _problem = ex.Message.Length > 64 ? ex.Message[..64] : ex.Message;   // no flow environment yet (the node is not up), a desk the gate refuses ...
            _seats = null;
        }
    }

    private void Drop()
    {
        _flow = null;
        _seat = null;
        _seats = null;
    }

    /// <summary>A trainee seat accepts any join as "I am here" (HROT's flow is bound already and listens at the desk); it deploys nobody by itself.</summary>
    public bool Join(PlayerJoin request)
    {
        _requestedSide = request.Side;
        return _flow is not null;
    }

    /// <summary>The trainee leaves: HROT's flow gives the run up while it runs (the attempt is judged; the server despawns what it made for him); at any other state there is nothing to give up.</summary>
    public void Leave()
    {
        if (_flow is { State: TrainingFlowState.Running })
        {
            _flow.GiveUp();
        }
    }

    /// <summary>The world boundary: HROT's station is closed (its flow and seat disposed, the gate binding dropped); the next world binds it again.</summary>
    public void Boundary()
    {
        if (_seats is not null && _flow is not null)
        {
            _seats.Close(TrainingStation);
        }

        Drop();
        _world = null;
        _problem = string.Empty;
        _requestedSide = 0;
    }

    private static byte DisForce(ForceId f) => f switch { ForceId.Friend => 1, ForceId.Hostile => 2, _ => 3 };
}

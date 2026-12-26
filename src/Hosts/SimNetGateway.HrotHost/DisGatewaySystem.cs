using Fdp.Core;
using Fdp.ModuleHost.Abstractions;
using Fdp.Toolkit.Orchestration;
using Fdp.Toolkit.Replay;
using Fdp.Toolkit.Replication.Services;
using Fdp.Toolkit.Time;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// The gateway's one system: in the Input phase, every frame on the main thread -
/// gather (HROT entities and last frame's events to messages), tick (the gateway engine), apply (replicas and events), pose (replicas, only
/// while the clock advances). Gated like ingress while the node restores a recording (<see cref="IReplayRestoreGated"/>); resets everything it
/// holds at a world boundary (<see cref="WorldEpoch.Moved"/>).
/// </summary>
[UpdateInPhase(SystemPhase.Input)]
[TickMode(TickPolicy.EveryFrame)]
public sealed class DisGatewaySystem : IEcsModuleSystem, Fdp.Interfaces.IReplayRestoreGated, IDisposable
{
    private readonly HrotServices _services;
    private readonly HrotPlayerStation[] _seatArray;
    private readonly Func<IReadOnlyList<Gateway.HrotDis.IPlayerStation>, GatewayRuntime> _factory;
    private readonly EcsHrotAdapter _adapter;
    private readonly ReplicaPoser _poser;
    private readonly bool _allowZeroOrigin;
    private readonly double _gatherPeriod;
    private readonly Action<string> _error;
    private readonly Action? _beforeFrame;

    private GatewayRuntime? _runtime;
    private EntityRepository? _world;
    private int _epoch;
    private bool _restored;
    private bool _wasReplaying;
    private bool _failed;
    private bool _disposed;
    private ClusterPhase? _failedPhase;
    private HrotGeoRef? _sentGeoRef;
    private HrotOrigin? _origin;
    private int _originGeneration;
    private ClusterPhase? _sentPhase;
    private bool _sentAdvancing;
    private double _lastGather = double.NegativeInfinity;
    private readonly HrotClockGather _clockGather;
    private HrotTerrain _sentTerrain;
    private HrotScenarioClock _sentClock;

    public DisGatewaySystem(HrotServices services, Gateway.HrotDis.GatewayConfiguration config, Func<GatewayRuntime> factory, Action<string>? error = null, Action? beforeFrame = null)
        : this(services, config, factory is null ? throw new ArgumentNullException(nameof(factory)) : _ => factory(), error, beforeFrame)
    {
    }

    /// <summary>One seat: the factory gets the node's player station (seat 1), to hand to the plugins that play (<see cref="GatewayRuntime.Create"/>).</summary>
    public DisGatewaySystem(HrotServices services, Gateway.HrotDis.GatewayConfiguration config, Func<Gateway.HrotDis.IPlayerStation, GatewayRuntime> factory, Action<string>? error = null,
        Action? beforeFrame = null)
        : this(services, config, 1, factory is null ? throw new ArgumentNullException(nameof(factory)) : seats => factory(seats[0]), error, beforeFrame)
    {
    }

    /// <summary>
    /// <paramref name="seats"/> player seats (DD-023): one <see cref="HrotPlayerStation"/> each, station <c>node | n &lt;&lt; 16</c> for seat n = 1 .. seats, each framed, bounded and
    /// detached like the one was; the factory gets all of them in seat order. <paramref name="traineeDesk"/> (DD-039) names the <c>stations.json</c> desk of a seat that is an instructor-led trainee station (null = a game player).
    /// </summary>
    public DisGatewaySystem(HrotServices services, Gateway.HrotDis.GatewayConfiguration config, int seats, Func<IReadOnlyList<Gateway.HrotDis.IPlayerStation>, GatewayRuntime> factory,
        Action<string>? error = null, Action? beforeFrame = null, Action<string>? log = null, Func<int, string?>? traineeDesk = null)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        ArgumentOutOfRangeException.ThrowIfLessThan(seats, 1);
        var stations = new HrotPlayerStation[seats];
        for (int i = 0; i < seats; i++)
        {
            stations[i] = new HrotPlayerStation(services, HrotPlayerStation.StationOf(services.LocalNodeId, i + 1), log, traineeDesk?.Invoke(i + 1));
        }

        PlayerSeats = stations;
        _seatArray = stations;
        PlayerStation = stations[0];
        _adapter = new EcsHrotAdapter(services, config, log);
        _allowZeroOrigin = config.Hrot.AllowZeroOrigin;
        _poser = new ReplicaPoser(_allowZeroOrigin);
        _gatherPeriod = 1.0 / Math.Max(0.1, config.Hrot.SampleRateHz);
        _error = error ?? (line => Console.Error.WriteLine("[SimNetGateway] " + line));
        _beforeFrame = beforeFrame;
        _clockGather = new HrotClockGather(services);
    }

    /// <inheritdoc />
    public Func<bool>? IsReplayRestoring { get; set; }

    /// <summary>The node's player station (DD-017 3.6): the slot, the offers and the control path of the player mode.</summary>
    public HrotPlayerStation PlayerStation { get; }

    /// <summary>Every player seat in seat order (DD-023): element 0 is seat 1 = <see cref="PlayerStation"/>.</summary>
    public IReadOnlyList<HrotPlayerStation> PlayerSeats { get; }

    /// <summary>The adapter (the replica book and the counters).</summary>
    public EcsHrotAdapter Adapter => _adapter;

    /// <summary>The running gateway; null while idle or after a failed start.</summary>
    public GatewayRuntime? Runtime => _runtime;

    /// <summary>How many times the gateway engine was built (a world boundary rebuilds it).</summary>
    public int Builds { get; private set; }

    /// <summary>How many frames the system ran (diagnostics).</summary>
    public long Executions { get; private set; }

    /// <summary>The geo reference last sent to the gateway (null until one was).</summary>
    public HrotOrigin? LastOrigin => _origin;

    /// <summary>The generation of <see cref="LastOrigin"/>: grows with every change of any field of the geo reference.</summary>
    public int OriginGeneration => _originGeneration;

    /// <summary>Replicas written by the poser in the last frame.</summary>
    public int LastPosed { get; private set; }

    public void Execute(ISimulationView view, float deltaTime)
    {
        if (view is not EntityRepository world)
        {
            throw new InvalidOperationException($"{nameof(DisGatewaySystem)} needs the live EntityRepository, not {view.GetType().Name}.");
        }

        if (_disposed)
        {
            return;   // the node is ending: nothing is started again
        }

        Executions++;

        // the plugins' host services belong to the capability and are serviced every frame, also while no gateway runs (Idle) or a recording is restored
        _beforeFrame?.Invoke();

        // While this node restores its own recording (the controller wires this gate for the WHOLE replay of an own recording, not for moments of it) the recording owns the world:
        // nothing enters it (like any replay: no replica ingress, no poser) but the gateway keeps showing what the recording holds - HROT is the source of the other protocols.
        bool restoring = IsReplayRestoring?.Invoke() == true;

        if (!ReferenceEquals(world, _world))
        {
            bool replaced = _world is not null;
            _world = world;
            EcsHrotAdapter.EnsureRegistered(world);
            _epoch = 0;
            WorldEpoch.Moved(world, ref _epoch);   // takes the world's current epoch as the baseline
            if (replaced)
            {
                Boundary(world);
            }
        }
        else if (WorldEpoch.Moved(world, ref _epoch) | (_restored && !restoring))
        {
            Boundary(world);   // the world moved, or the restore ended and the maps hold ids of the recording's world
        }

        _restored = restoring;

        var state = _services.State();
        var phase = PhaseOf(state);
        bool replaying = ClusterStates.IsReplaying(state) || ReplayState.IsActive(world) || restoring;
        if (replaying && !_wasReplaying)
        {
            _adapter.RemoveAllReplicas(world);   // replicas are NoReplay: the recording shows only what it recorded
        }

        _wasReplaying = replaying;
        foreach (var seat in _seatArray)
        {
            seat.Frame(world, phase != ClusterPhase.Idle, replaying);
        }

        if (_runtime is null)
        {
            if (phase == ClusterPhase.Idle || (_failed && _failedPhase == phase))
            {
                return;
            }

            if (!Start(phase))
            {
                return;
            }
        }

        var runtime = _runtime!;
        var clock = SimClock.Of(world);
        // the terrain goes BEFORE the session: the first Session of a runtime's world epoch must already name the resident terrain (T-050 finding A: a client that is truthful about
        // the world it holds answers Ready to a Session that names none; an empty Terrain means "no terrain", never "not sent yet")
        GatherTerrain(world, runtime.HrotIn);
        GatherScenarioClock(world, runtime.HrotIn);
        PublishFrame(runtime, phase, clock, _services.GeoReference());
        _clockGather.Read(runtime.HrotIn, replaying, clock.TotalTime);
        double now = runtime.Clock.Now;
        if (phase != ClusterPhase.Idle)
        {
            if (_clockGather.HasSteps || _clockGather.HasJump)   // D-J5: a new epoch gathers the world at once too, jumps always (outside a job the dps side drops the jump)
            {
                _lastGather = double.NegativeInfinity;   // a step: the world gathers this frame, so its state goes out before the step does
            }

            if (now - _lastGather >= _gatherPeriod)
            {
                _lastGather = now;
                _adapter.GatherEntities(world, runtime.HrotIn, now, clock.TotalTime);
                _adapter.GatherTurrets(world, runtime.HrotIn, now);
            }

            // the gateway gathers in a replay when the shared flag says so or a running plugin wants events then; every side keeps its own gate on what it sends
            if (!replaying || runtime.EventsInReplay)
            {
                _adapter.GatherEvents(world, runtime.HrotIn);
                _adapter.GatherEffects(world, runtime.HrotIn, clock.TotalTime, replaying);
            }

            // a replay does not play events back: fire and detonations come from what the recorded world remembers
            if (replaying)
            {
                if (runtime.EventsInReplay)
                {
                    _adapter.GatherReplayEffects(world, runtime.HrotIn, clock.TotalTime);
                }
            }
            else
            {
                _adapter.ForgetReplayEffects();
            }
        }

        _clockGather.Flush(runtime.HrotIn, clock.TotalTime);
        runtime.Tick();
        _adapter.Apply(world, runtime.HrotOut, ingress: !replaying);

        LastPosed = 0;
        if (clock.IsAdvancing && !replaying && phase != ClusterPhase.Idle)
        {
            LastPosed = _poser.Pose(world, _adapter.Replicas.Values, _origin, now);
        }
    }

    /// <summary>The resident terrain (name and the two content hashes) goes to the gateway when it differs from what this runtime was told; no terrain says nothing until there was one.</summary>
    private void GatherTerrain(EntityRepository world, SimNetGateway.Engine.InMemory.InMemoryInbound hrotIn)
    {
        var terrain = HrotTerrainGather.Read(world);
        if (terrain != _sentTerrain)
        {
            _sentTerrain = terrain;
            hrotIn.Enqueue(terrain);
        }
    }

    /// <summary>The scenario's UTC start (DD-038: what the sun, the moon and the thermal model run on) goes to the gateway when it differs from what this runtime was told; none says nothing until there was one.</summary>
    internal void GatherScenarioClock(EntityRepository world, SimNetGateway.Engine.InMemory.InMemoryInbound hrotIn)
    {
        var clock = Fdp.Toolkit.Weather.ScenarioTime.TryClock(world, out var c) ? new HrotScenarioClock(c.StartUtcTicks) : default;
        if (clock != _sentClock)
        {
            _sentClock = clock;
            hrotIn.Enqueue(clock);
        }
    }

    private void PublishFrame(GatewayRuntime runtime, ClusterPhase phase, ISimClock clock, HrotGeoRef? geoRef)
    {
        // (0, 0, 0) with a frame is the pre-frame "not set" of a bare transform: not sent unless allowed
        bool notSet = geoRef is { HasFrame: true, LatDeg: 0.0, LonDeg: 0.0, AltM: 0.0 } && !_allowZeroOrigin;
        if (geoRef is { } g && !notSet && geoRef != _sentGeoRef)
        {
            _sentGeoRef = g;
            _originGeneration++;
            _origin = g.HasFrame
                ? HrotOrigin.Utm(g.LatDeg, g.LonDeg, g.AltM, _originGeneration, g.ZoneOverride, g.SouthOverride)
                : HrotOrigin.None(_originGeneration);
            runtime.HrotIn.Enqueue(_origin.Value);
        }

        bool advancing = clock.IsAdvancing;
        if (_sentPhase != phase || _sentAdvancing != advancing)
        {
            _sentPhase = phase;
            _sentAdvancing = advancing;
            runtime.HrotIn.Enqueue(new HrotSession(phase, advancing, clock.TimeScale, clock.TotalTime));
        }
    }

    private bool Start(ClusterPhase phase)
    {
        try
        {
            _runtime = _factory(PlayerSeats);
            Builds++;
            _failed = false;
            _failedPhase = null;
            _sentGeoRef = null;
            _origin = null;
            _sentPhase = null;
            _lastGather = double.NegativeInfinity;
            _clockGather.Reset();
            _sentClock = default;
            _sentTerrain = default;   // a new runtime (a world boundary) says the terrain again, when there is one
            return true;
        }
        catch (Exception ex)
        {
            // a port in use or a socket error: reported once, idle until the phase changes (the editor keeps running)
            _failed = true;
            _failedPhase = phase;
            _error($"the gateway could not start: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>The world was put back: forget the books, sweep restored replicas, rebuild the engine (its maps hold ids of the old world).</summary>
    private void Boundary(EntityRepository world)
    {
        _adapter.Reset(world);
        foreach (var seat in _seatArray)
        {
            seat.Boundary();
        }

        StopRuntime(farewell: false);
        _failed = false;
        _failedPhase = null;
        _wasReplaying = false;
    }

    private void StopRuntime(bool farewell)
    {
        var runtime = _runtime;
        _runtime = null;
        if (runtime is null)
        {
            return;
        }

        try
        {
            if (farewell)
            {
                runtime.HrotIn.Enqueue(new HrotSession(ClusterPhase.Idle, false, 1.0, 0.0));   // final Deactivated states
                runtime.Tick();
            }
        }
        catch (Exception ex)
        {
            _error($"the final tick failed: {ex.Message}");
        }
        finally
        {
            runtime.Dispose();
        }
    }

    /// <summary>The session phase of a cluster state (loading, operating and unloading of one family are the same phase).</summary>
    public static ClusterPhase PhaseOf(ClusterState state) => state switch
    {
        ClusterState.Idle => ClusterPhase.Idle,
        ClusterState.LoadingEdit or ClusterState.OperatingEdit or ClusterState.UnloadingEdit => ClusterPhase.Edit,
        ClusterState.LoadingPreview or ClusterState.OperatingPreview or ClusterState.UnloadingPreview => ClusterPhase.Preview,
        ClusterState.LoadingLive or ClusterState.OperatingLive or ClusterState.UnloadingLive => ClusterPhase.Live,
        ClusterState.LoadingReplay or ClusterState.OperatingReplay or ClusterState.UnloadingReplay => ClusterPhase.Replay,
        ClusterState.LoadingReview or ClusterState.OperatingReview or ClusterState.UnloadingReview => ClusterPhase.Review,
        _ => ClusterPhase.Degraded,
    };

    /// <summary>
    /// The node's teardown (HROT disposes the extension's capability, which disposes this system, BEFORE the world and the context): the final Deactivated states (a closing tick of the engine; a plugin's transport may dispose what it wrote), the DIS socket and its receive thread (bounded join) are closed. The world is not touched (it dies with the process; replicas are swept
    /// at a world boundary, on the simulation thread). Idempotent; a system whose gateway never started does nothing; a failure in one part is reported and does not stop the next.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        // the process-teardown path never reads or writes the world: it dies with the process, and on a threaded node this runs on the main thread after the simulation
        // thread stopped (the world guard flags such a read). Replicas are swept where the system runs on the simulation thread: at a world boundary and when a replay begins.
        // The farewell tick still runs the plugins' pumps, and a player plugin calls the station from its pump (a pending control frame, a join, a leave): the station is
        // detached first, so none of those calls reaches the world.
        foreach (var seat in _seatArray)
        {
            seat.Detach();
        }

        StopRuntime(farewell: true);
    }
}

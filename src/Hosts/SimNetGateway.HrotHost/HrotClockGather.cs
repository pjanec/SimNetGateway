using Fdp.Core;
using Fdp.ModuleHost.Time;
using Fdp.Toolkit.Time.Domain;
using Fdp.Toolkit.Time.Messages;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// The simulation clock of the node as pivot messages (DD-022 3b, 3c): HROT's time events on the node's bus, read-only (<c>Read</c> / <c>ReadManaged</c> do not consume, other readers are
/// unaffected), become <see cref="HrotClockAnchor"/> (the master's time-mode switch: boot, pause, resume, snap, jump) and <see cref="HrotStep"/> (the advance-frame order of a step).
/// HROT announces nothing when the scale of a running clock changes (finding F-H1): this re-anchors itself at that frame, from the controller's own state, so a client's formula stays
/// continuous across the change. A gateway that starts late (a world boundary rebuilds it) takes the controller's current state as its first anchor. Only the bus domain events are used,
/// never HROT's wire DTOs (R-134). A step is held back by <see cref="Read"/> and sent by <see cref="Flush"/> after the frame's world gather, so a client reads a step's state before
/// its clock step (D-B3).
/// <para>DD-022 3j (R-184): while the node replays, the states carry the WORLD's time (HROT restores <c>GlobalTime</c>) and the controller's time is another base, so the anchor is (wall now, world time, the world's own rate):
/// re-anchored on the first replay frame, a new <c>TimelineEpoch</c>, a pause or resume of the world's time and whenever a client's prediction would be more than <see cref="DriftSeconds"/> off; never the controller's time.
/// Leaving the replay sends one controller anchor at once. No allocation while nothing changes.</para>
/// </summary>
internal sealed class HrotClockGather
{
    /// <summary>The station's wall tick and the controller's tick may differ by this much (100 ns) before the controller's pair is not trusted as a real-clock pair (after stepping its wall ticks are synthetic).</summary>
    private const long TrustedDifferenceTicks = 2 * TimeSpan.TicksPerSecond;

    /// <summary>DD-022 3j: a client's predicted time may be this far from the world's before a review is re-anchored (s).</summary>
    private const double DriftSeconds = 0.1;

    /// <summary>The window the world's rate is measured over, and how long a world time must not move to be taken as standing still (100 ns).</summary>
    private const long RateWindowTicks = TimeSpan.TicksPerSecond / 4, StillTicks = TimeSpan.TicksPerSecond * 3 / 20;

    /// <summary>A measured rate within this share of the controller's scale is taken as that scale.</summary>
    private const double RateSnap = 0.05;

    /// <summary>A world time that moves more than this between two frames (or backwards) is a seek, not a rate (s).</summary>
    private const double SeekSeconds = 1.0;

    private readonly HrotServices _services;
    private readonly List<HrotStep> _steps = new();
    private bool _anchored;
    private bool _stepped;
    private float _scale = 1f;
    private float _fixedDelta;
    private long _epochSeen = long.MinValue;
    private long _jumpEpoch;
    private bool _jumped;

    // DD-022 3j: the review's anchor (what a client predicts from) and the samples the world's rate is measured from: the window starts at (_windowWall, _windowSim), the next one at (_nextWall, _nextSim)
    private bool _inReplay;
    private long _anchorWall, _anchorEpoch, _windowWall, _nextWall, _movedWall;
    private double _anchorSim, _windowSim, _nextSim, _lastSim;
    private float _anchorRate, _rate;

    public HrotClockGather(HrotServices services) => _services = services;

    /// <summary>True when the last <see cref="Read"/> found steps, so the world gather of this frame must run before they are sent.</summary>
    public bool HasSteps => _steps.Count > 0;

    /// <summary>
    /// DD-022 3i (D-J5): the controller's <c>TimelineEpoch</c> GREW in the last <see cref="Read"/> (a seek landed, a snap), so the world gathers in this frame - the jump's states are then in
    /// the segment its step closes. Only an increase counts: the first, old-epoch anchor of a seek's pair moves no epoch, and the first epoch a runtime sees is a baseline, not a jump.
    /// </summary>
    public bool HasJump => _jumped;

    /// <summary>The gateway runtime is new: its first frame anchors the clock again (a client of the new runtime has no anchor yet).</summary>
    public void Reset()
    {
        _anchored = false;
        _steps.Clear();
        _epochSeen = long.MinValue;
        _jumped = false;
        _inReplay = false;
    }

    /// <summary>
    /// Reads this frame's time events: anchors are sent at once, steps are kept for <see cref="Flush"/>. While <paramref name="replaying"/>, the anchor is made from <paramref name="worldSimTime"/> (the world's <c>SimClock.TotalTime</c>)
    /// instead of the controller (DD-022 3j).
    /// </summary>
    public void Read(InMemoryInbound inbound, bool replaying, double worldSimTime)
    {
        var bus = _services.EventBus;
        var controller = _services.TimeController();
        if (bus is null && controller is null && !replaying)
        {
            return;
        }

        if (!replaying && _inReplay)
        {
            _inReplay = false;
            _anchored = false;   // D-R4: live again - the controller's anchor goes out at once, as to a late gateway
            _stepped = false;
        }

        long epoch = controller?.TimelineEpoch ?? 0;
        bool anchorSent = false;
        _jumped = false;
        if (controller is not null)
        {
            if (_epochSeen != long.MinValue && epoch > _epochSeen)
            {
                _jumped = true;
                _jumpEpoch = epoch;
            }

            _epochSeen = epoch;
        }

        if (replaying)
        {
            Review(inbound, worldSimTime, controller, epoch);
            anchorSent = true;
        }
        else if (bus is not null && bus.IsRegistered<SwitchTimeModeEvent>())
        {
            SwitchTimeModeEvent last = default;
            bool any = false;
            foreach (ref readonly var e in bus.Read<SwitchTimeModeEvent>())
            {
                last = e;   // several in one frame (a snap, then a resume): the last one is where the clock is
                any = true;
            }

            if (any)
            {
                float scale = last.TimeScale > 0f ? last.TimeScale : controller?.GetTimeScale() ?? _scale;
                long wall = last.BarrierWallTicks > 0 ? last.BarrierWallTicks : _services.WallTicks();
                Send(inbound, new HrotClockAnchor(last.TargetMode == TimeMode.Deterministic, wall, last.SimTimeSnapshot, scale, last.FixedDelta, epoch));
                anchorSent = true;
            }
        }

        if (!anchorSent && !_anchored && controller is not null)
        {
            // no event was seen (the clock booted before this gateway did): the controller's own state is the anchor
            Send(inbound, FromController(controller, epoch, stepped: controller.GetMode() == TimeMode.Deterministic));
            anchorSent = true;
        }

        if (bus is not null)
        {
            var intents = bus.ReadManaged<AdvanceFrameIntent>();
            for (int i = 0; i < intents.Count; i++)
            {
                var step = intents[i];
                float scale = controller?.GetTimeScale() ?? _scale;
                _steps.Add(new HrotStep(step.FrameID, step.FixedDelta, step.TargetSimTime, scale, epoch));
                _stepped = true;
                _scale = scale;
            }
        }

        // F-H1: a running clock whose scale changed has no anchor from HROT
        if (!anchorSent && _anchored && !_stepped && controller is not null && controller.GetMode() == TimeMode.Continuous && controller.GetTimeScale() != _scale)
        {
            Send(inbound, FromController(controller, epoch, stepped: false));
        }
    }

    /// <summary>
    /// Sends the steps <see cref="Read"/> kept, then the jump when the epoch grew; call after the frame's world state was gathered. <paramref name="worldSimTime"/> is the world's sim time of that
    /// gather (<c>SimClock.TotalTime</c>), never an anchor's time (DD-022 3i, D-J1).
    /// </summary>
    public void Flush(InMemoryInbound inbound, double worldSimTime)
    {
        foreach (var step in _steps)
        {
            inbound.Enqueue(step);
        }

        _steps.Clear();
        if (_jumped)
        {
            _jumped = false;
            inbound.Enqueue(new HrotJump(_jumpEpoch, worldSimTime, _services.TimeController()?.GetTimeScale() ?? _scale));
        }
    }

    /// <summary>
    /// DD-022 3j (D-R1 .. D-R3): the review's anchor. Sends one only when a client's formula would no longer give the world's time: the first replay frame, a new epoch (a seek), the world's time standing still or moving again,
    /// or a drift over <see cref="DriftSeconds"/>. The rate is the world's advance over the wall time of the last quarter second or more, snapped to the controller's scale when close; 0 while the world stands still.
    /// </summary>
    private void Review(InMemoryInbound inbound, double worldSimTime, ITimeController? controller, long epoch)
    {
        long wall = _services.WallTicks();
        float scale = controller?.GetTimeScale() ?? _scale;
        bool first = !_inReplay;
        bool seek = !first && (epoch != _anchorEpoch || worldSimTime < _lastSim || worldSimTime - _lastSim > SeekSeconds);
        if (first || seek)
        {
            _inReplay = true;
            if (first)
            {
                _rate = scale > 0f ? scale : 1f;   // provisional until the window has measured it
            }

            _windowWall = _nextWall = _movedWall = wall;
            _windowSim = _nextSim = _lastSim = worldSimTime;
        }

        bool moved = worldSimTime != _lastSim;
        if (moved)
        {
            _movedWall = wall;
        }

        _lastSim = worldSimTime;
        bool still = !moved && wall - _movedWall >= StillTicks;
        if (still)
        {
            _windowWall = _nextWall = wall;   // a pause is not part of any rate
            _windowSim = _nextSim = worldSimTime;
        }
        else if (wall - _nextWall >= RateWindowTicks)
        {
            (_windowWall, _windowSim) = (_nextWall, _nextSim);
            (_nextWall, _nextSim) = (wall, worldSimTime);
        }

        if (!still && wall - _windowWall >= RateWindowTicks)
        {
            double measured = Math.Max(0.0, (worldSimTime - _windowSim) / ((wall - _windowWall) / (double)TimeSpan.TicksPerSecond));
            if (measured > 0.0)
            {
                _rate = scale > 0f && Math.Abs(measured - scale) <= RateSnap * scale ? scale : (float)measured;
            }
        }

        float rate = still || (!first && !moved && _anchorRate == 0f) ? 0f : _rate;   // a seek while paused stays paused
        double predicted = _anchorSim + (wall - _anchorWall) / (double)TimeSpan.TicksPerSecond * _anchorRate;
        bool resumed = moved && _anchorRate == 0f;
        if (first || epoch != _anchorEpoch || (still && _anchorRate != 0f) || resumed || Math.Abs(predicted - worldSimTime) > DriftSeconds)
        {
            _anchorWall = wall;
            _anchorSim = worldSimTime;
            _anchorRate = rate;
            _anchorEpoch = epoch;
            Send(inbound, new HrotClockAnchor(false, wall, worldSimTime, rate, _fixedDelta, epoch));
        }
    }

    private HrotClockAnchor FromController(ITimeController controller, long epoch, bool stepped)
    {
        var state = controller.GetCurrentState();
        long now = _services.WallTicks();
        // the controller's (wall, sim) pair belongs to its last update: use it while its wall ticks are the real clock's (running, or just resumed); else the station's now
        long wall = Math.Abs(state.TotalWallTicks - now) <= TrustedDifferenceTicks ? state.TotalWallTicks : now;
        return new HrotClockAnchor(stepped, wall, state.TotalTime, controller.GetTimeScale(), _fixedDelta, epoch);
    }

    private void Send(InMemoryInbound inbound, HrotClockAnchor anchor)
    {
        _anchored = true;
        _stepped = anchor.Stepped;
        _scale = anchor.TimeScale;
        _fixedDelta = anchor.FixedDelta;
        inbound.Enqueue(anchor);
    }
}

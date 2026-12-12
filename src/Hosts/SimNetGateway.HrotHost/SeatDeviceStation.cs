using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Behavior.Devices;
using Fdp.Toolkit.Diagnostics.Gizmos;
using Fdp.Toolkit.Tkb.Domain;
using Hrot.Look.Devices;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using Quaternion = System.Numerics.Quaternion;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-037 (T-088): the simulated devices of ONE seat, the gateway as a per-client station of HROT's device input. Every frame (paused or not: the gateway's system is EveryFrame) it
/// <list type="number">
/// <item>finds the devices the seat's unit operates with HROT's own rule - <c>OperatedDevices.Of</c> for the station <c>OperatedDevices.StationOf(body, own seat station)</c> - and keeps the device the client looks through
/// (<c>ControlFrame.ViewedDevice</c>; a device that leaves the list drops the view back to the eye and is not bound again until the client's request changes);</item>
/// <item>stages for every operated device the WORLD look from the seat's control-frame look (<c>SetWorldLook</c>) and <c>SetViewed</c> for the bound one, the presses of the client's HUD (<see cref="RemotePanelAdapter"/>), and flushes
/// them through the seat's one <see cref="DeviceInputEncoder"/> (source Virtual) - what HROT's <c>PossessionStation.SendDeviceFrames</c> does;</item>
/// <item>says what the seat shows in <see cref="State"/>: the device list (HROT's label rule <c>DeviceSources.Of</c>, the sensors it can show, the element table of each type), the view through the bound device (<c>DevicePoses.TryWorld</c>,
/// <c>DeviceOptics.FovOf</c>, its sensor mode) sent when it moved beyond a small threshold and once a second, and its HUD (<see cref="DeviceHudGather"/> of the seat's gizmo host, which runs while a device is bound).</item>
/// </list>
/// A steady frame allocates nothing and bumps no version. Main thread only.
/// </summary>
internal sealed class SeatDeviceStation
{
    private const int Max = 8;
    private const float PositionThresholdM = 0.01f;
    private const float AngleThreshold = 4e-7f;   // 1 - |dot| of two orientations: about 0.1 degree
    private const float FovThresholdDeg = 0.01f;
    private const long HeartbeatMs = 1000;

    private readonly int _station;
    private readonly HrotGizmoHost _gizmos;
    private readonly Entity[] _devices = new Entity[Max];
    private int _count;

    // what the client asked for
    private int _requested;
    private int _boundId;
    private Quaternion _look;
    private bool _hasLook;

    // what the seat shows
    private readonly DeviceEntryData[] _scratch = new DeviceEntryData[Max];
    private readonly List<DeviceEntryData> _entries = new(Max);
    private readonly List<DeviceTypeData> _types = new(Max);
    private readonly Dictionary<long, DeviceTypeData> _typeCache = new();
    private readonly List<long> _typeScratch = new(Max);
    private EntityRepository? _typeWorld;
    private DeviceViewData _sentView;
    private bool _hasSentView;
    private long _viewAt;
    private int _hudSourceSeen;
    private int _hudRebuildsSeen;

    public SeatDeviceStation(int station, HrotGizmoHost gizmos)
    {
        _station = station;
        _gizmos = gizmos;
        Panel = new RemotePanelAdapter(Max);
        State.Devices = _entries;
        State.Types = _types;
        State.HudPrimitives = gizmos.Hud.Primitives;
        State.HudButtons = gizmos.Hud.Buttons;
    }

    /// <summary>What the seat shows (read by the plugin).</summary>
    public SeatDevices State { get; } = new();

    /// <summary>The seat's input source (tests read its encoder and counters).</summary>
    internal RemotePanelAdapter Panel { get; }

    /// <summary>The network id of the device the seat looks through now (0 = the eye).</summary>
    public int BoundId => _boundId;

    /// <summary>The devices the seat operates now (tests).</summary>
    internal ReadOnlySpan<Entity> Operated => _devices.AsSpan(0, _count);

    /// <summary>One control frame: the client's choice of view, the look it sends and its presses (staged now for the devices of the last frame, flushed with this frame's).</summary>
    public void Control(in PlayerControl frame, EntityRepository? world)
    {
        if (frame.ViewedDevice != _requested)
        {
            _requested = frame.ViewedDevice;
            _boundId = frame.ViewedDevice;   // a new choice: the eye (0) or a device; a vanished device is dropped by the next Frame
        }

        var dir = new Vector3((float)frame.LookDir.X, (float)frame.LookDir.Y, (float)frame.LookDir.Z);
        float length = dir.Length();
        if (length > 1e-3f)
        {
            dir /= length;
            _look = DeviceInputEncoder.Look(MathF.Atan2(dir.Y, dir.X), MathF.Asin(Math.Clamp(dir.Z, -1f, 1f)));
            _hasLook = true;
        }

        if (world is not null)
        {
            Panel.Apply(world, Operated, frame.DevicePresses);
        }
    }

    /// <summary>
    /// The seat's devices for this frame; call BEFORE the seat's gizmo host runs (it sets what HUD the host draws). <paramref name="body"/> is the unit the seat holds (<see cref="Entity.Null"/> = none), <paramref name="nowMs"/> the
    /// seat's wall clock.
    /// </summary>
    public void Frame(EntityRepository world, Entity body, long nowMs)
    {
        var station = OperatedDevices.StationOf(world, body, (StationId)_station);
        _count = station is { } s ? OperatedDevices.Of(world, s, _devices) : 0;
        var span = _devices.AsSpan(0, _count);

        // a device that left the list drops the view back to the eye
        Entity bound = Entity.Null;
        if (_boundId != 0)
        {
            for (int i = 0; i < _count; i++)
            {
                if (OperatedDevices.NetIdOf(world, _devices[i]) == _boundId)
                {
                    bound = _devices[i];
                    break;
                }
            }

            if (bound.IsNull)
            {
                _boundId = 0;
            }
        }

        if (station is { } sourcesStation)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_hasLook)
                {
                    Panel.Encoder.SetWorldLook(world, _devices[i], _look);
                }

                Panel.Encoder.SetViewed(_devices[i], _devices[i] == bound);
            }

            Panel.Encoder.Flush(world, sourcesStation, span);
        }

        GatherList(world, span);
        GatherView(world, bound, nowMs);
        _gizmos.HudSource = bound.IsNull ? 0 : _boundId;
    }

    /// <summary>After the seat's gizmo host ran: the HUD it read becomes the seat's, with its version.</summary>
    public void AfterGizmos()
    {
        var hud = _gizmos.Hud;
        int source = (int)hud.Source;
        if (source != _hudSourceSeen || hud.Rebuilds != _hudRebuildsSeen)
        {
            _hudSourceSeen = source;
            _hudRebuildsSeen = hud.Rebuilds;
            State.HudDevice = source;
            State.HudVersion++;
        }
    }

    /// <summary>The seat holds nothing now (a boundary, the node's end, a player who left): no devices, no view, no HUD, the client's choices and counters forgotten.</summary>
    public void Reset()
    {
        _requested = 0;
        _boundId = 0;
        _hasLook = false;
        _count = 0;
        Panel.Forget();
        _gizmos.HudSource = 0;
        if (_entries.Count > 0 || _types.Count > 0)
        {
            _entries.Clear();
            _types.Clear();
            State.ListVersion++;
        }

        if (State.HasView)
        {
            State.HasView = false;
            State.ViewVersion++;
        }

        _hasSentView = false;
        AfterGizmos();
    }

    private void GatherList(EntityRepository world, ReadOnlySpan<Entity> devices)
    {
        if (!ReferenceEquals(_typeWorld, world))
        {
            _typeWorld = world;
            _typeCache.Clear();
        }

        bool changed = devices.Length != _entries.Count;
        for (int i = 0; i < devices.Length; i++)
        {
            var device = devices[i];
            var look = DeviceSources.Of(world, device);
            long type = world.GetComponentRO<DeviceInfo>(device).DeviceType;
            byte mask = 0;
            var modes = DeviceSensors.ModesOfDevice(world, device);
            for (int m = 0; m < modes.Length; m++)
            {
                mask |= (byte)(1 << (byte)modes[m]);
            }

            var entry = new DeviceEntryData((int)OperatedDevices.NetIdOf(world, device), type, look.Label, look.Short, PivotEnum<HrotSourceGlyph>.Of(look.Glyph),
                ((uint)look.Colour.R << 24) | ((uint)look.Colour.G << 16) | ((uint)look.Colour.B << 8) | look.Colour.A, mask, PivotEnum<HrotViewSensor>.Of(DeviceSensors.Of(world, device)));
            _scratch[i] = entry;
            if (!changed && _entries[i] != entry)
            {
                changed = true;
            }
        }

        if (!changed)
        {
            return;
        }

        _entries.Clear();
        _typeScratch.Clear();
        for (int i = 0; i < devices.Length; i++)
        {
            _entries.Add(_scratch[i]);
            if (!_typeScratch.Contains(_scratch[i].TypeId))
            {
                _typeScratch.Add(_scratch[i].TypeId);
                if (!_typeCache.ContainsKey(_scratch[i].TypeId))
                {
                    _typeCache[_scratch[i].TypeId] = ElementsOf(world, devices[i], _scratch[i].TypeId);
                }
            }
        }

        _types.Clear();
        for (int i = 0; i < _typeScratch.Count; i++)
        {
            _types.Add(_typeCache[_typeScratch[i]]);
        }

        State.ListVersion++;
    }

    /// <summary>The element table of a device's TYPE as HROT's descriptor has it (its index within each kind counted as HROT's panel does); built once per type.</summary>
    private static DeviceTypeData ElementsOf(EntityRepository world, Entity device, long typeId)
    {
        var elements = new List<DeviceElementData>();
        if (DeviceTypes.Of(world, device) is { } def)
        {
            Span<int> counts = stackalloc int[3];
            foreach (var e in def.Elements)
            {
                byte index = (byte)counts[(int)e.Kind]++;
                elements.Add(new DeviceElementData(e.Name ?? string.Empty, PivotEnum<HrotDeviceElementKind>.Of(e.Kind), index, e.Hotkey ?? string.Empty, HudPanel.HotkeyCode(e.Hotkey),
                    PivotEnum<HrotDeviceWheelRole>.Of(e.Wheel)));
            }
        }

        return new DeviceTypeData(typeId, elements);
    }

    private void GatherView(EntityRepository world, Entity bound, long nowMs)
    {
        if (bound.IsNull || !DevicePoses.TryWorld(world, bound, out var position, out var rotation))
        {
            if (State.HasView)
            {
                State.HasView = false;
                State.ViewVersion++;
            }

            _hasSentView = false;
            return;
        }

        // DD-037 / CE-11109: a WEAPON-SIGHT view (an RWS console) is HROT's own one function - the weapon's sight head (ShotOrigin.Eye on the roof) looking along the console's lay - never the console's pose in the cab
        if (DeviceViews.WeaponSightPose(world, bound, out var sightEye, out var sightDir))
        {
            position = sightEye;
            rotation = DeviceViews.LookRotation(sightDir);
        }

        float fov = DeviceOptics.FovOf(world, bound);
        var sensor = DeviceSensors.TryViewOf(world, bound, out var mode) ? mode : ViewSensor.Eye;
        var now = new DeviceViewData(_boundId, new HrotVec3(position.X, position.Y, position.Z), new HrotQuat(rotation.X, rotation.Y, rotation.Z, rotation.W), fov,
            PivotEnum<HrotViewSensor>.Of(sensor), fov > 0f ? DeviceOptics.ApparentFieldDegrees / fov : 1f);
        if (_hasSentView && !Moved(in _sentView, in now) && nowMs - _viewAt < HeartbeatMs && State.HasView)
        {
            return;
        }

        _sentView = now;
        _hasSentView = true;
        _viewAt = nowMs;
        State.View = now;
        State.HasView = true;
        State.ViewVersion++;
    }

    private static bool Moved(in DeviceViewData a, in DeviceViewData b)
    {
        if (a.DeviceId != b.DeviceId || a.Sensor != b.Sensor || a.Magnification != b.Magnification || MathF.Abs(a.FovDeg - b.FovDeg) > FovThresholdDeg)
        {
            return true;
        }

        double dx = a.Position.X - b.Position.X, dy = a.Position.Y - b.Position.Y, dz = a.Position.Z - b.Position.Z;
        if (dx * dx + dy * dy + dz * dz > PositionThresholdM * PositionThresholdM)
        {
            return true;
        }

        double dot = a.Orientation.X * b.Orientation.X + a.Orientation.Y * b.Orientation.Y + a.Orientation.Z * b.Orientation.Z + a.Orientation.W * b.Orientation.W;
        return 1.0 - Math.Abs(dot) > AngleThreshold;
    }
}

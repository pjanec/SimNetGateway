using System.Numerics;
using Fdp.Core;
using Fdp.Interfaces;
using Fdp.Toolkit.Behavior;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Behavior.Devices;
using Fdp.Toolkit.Behavior.Possession;
using Fdp.Toolkit.Blueprints.Partitioning;
using Fdp.Toolkit.Diagnostics.Gizmos;
using Fdp.Toolkit.Diagnostics.Gizmos.Settings;
using Fdp.Toolkit.Diagnostics.Gizmos.Systems;
using Fdp.Toolkit.Orchestration;
using Fdp.Toolkit.Tkb.Domain;
using Hrot.AI.Behaviors.Devices.Binoculars;
using Hrot.AI.Behaviors.Devices.Designator;
using Hrot.AI.Behaviors.Devices.Rangefinder;
using Hrot.Common;
using Hrot.Map.Common;
using Hrot.Map.Definitions.Behavior;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using Fdp.Toolkit.Replication.Components;
using Quaternion = System.Numerics.Quaternion;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-037 (T-088): the gateway as a per-client station of HROT's simulated devices, against HROT's REAL devices (the binoculars, the laser rangefinder and the laser designator: their TKB types, their behaviours' logic ticked each
/// frame as HROT's device tick does, their HUD projectors found by the gizmo host's reflection) in a world with two player seats. The properties: a seat binds a device by the control frame and the device is VIEWED on that device only;
/// the view's field of view, sensor and pose are HROT's own rules'; the seat's HUD is the bound device's run and nothing else (checked against an independent run of HROT's projectors) and its hit zones are the run's buttons;
/// press COUNTERS are differenced (a repeated frame presses nothing) and reach the device through HROT's one click rule; the world look follows the control frame's look; all of it also in pause; a steady frame allocates nothing.
/// </summary>
public class DeviceStationTests
{
    private const int Seat1 = PackHarness.LocalNodeId | (1 << 16);
    private const int Seat2 = PackHarness.LocalNodeId | (2 << 16);
    private const int UnitA = 2001, UnitB = 2002;
    private const int Binos = 5001, Finder = 5002, Designator = 5003, OtherFinder = 5004;

    /// <summary>The world of the tests: a bare repository with the components of the devices, HROT's own TKB, the seats' units held by the seats' stations and the device logic of HROT ticked after every gateway frame.</summary>
    internal sealed class Stage : PackHarness
    {
        private long _ms = 1_000;
        private readonly DeviceInputMerge _merge = new();
        private readonly List<Action> _logic = new();

        public Stage(int seats = 1)
            : base(dis: true, seats: seats)
        {
            Touch();
            RegisterTemplate(300, 3);
            foreach (var seat in System.PlayerSeats)
            {
                seat.NowMs = () => _ms;
            }

            Register<DeviceInfo>();
            Register<DeviceInput>();
            Register<DevicePose>();
            Register<DeviceSensor>();
            Register<PossessedBy>();
            Register<BehaviorState>();
            Register<LaserPointing>();
            Register<LaserSpot>();
            BlueprintTierTable.RegisterAll(World);
            if (!World.Bus.IsRegistered<DeviceInputEvent>())
            {
                World.Bus.Register<DeviceInputEvent>();
            }

            World.SetSingletonManaged<ITkbDatabase>(Real);
            _merge.Clock = () => SimTime;
            Steps(3);
        }

        /// <summary>Loads the behaviours' assembly (the gizmo host finds the HUD projectors by reflection over the loaded assemblies).</summary>
        private static void Touch() => _ = typeof(RangefinderHudGizmo).Assembly;

        public ITkbDatabase Real { get; } = HrotEnvironment.CreateTkb();

        /// <summary>The descriptor of a device type in HROT's own TKB.</summary>
        public DeviceDefDto Def(long type) => Real.TryGetByType(type, out var t) ? t.GetDescriptor<DeviceDefDto>()! : throw new InvalidOperationException("no TKB type " + type);

        public HrotPlayerStation Seat(int index = 0) => System.PlayerSeats[index];

        public void AdvanceMs(long ms) => _ms += ms;

        private void Register<T>()
            where T : unmanaged
        {
            if (!World.IsComponentTypeRegistered<T>())
            {
                World.RegisterComponent<T>();
            }
        }

        /// <summary>A playable man the seat holds (as HROT's possession system does once it applied the request).</summary>
        public Entity Play(int seat, int unit, int station)
        {
            var e = AddHrotEntity(unit, new Vector3(1, 2, 0), tkb: 300);
            World.AddComponent(e, new Playable { Side = ForceId.Friend, SlotName = new Fdp.Core.FixedString32("Rifleman") });
            Steps(2);
            Assert.True(Seat(seat).Join(new PlayerJoin(PlayerJoinKind.Unit, unit, null)));
            World.AddComponent(e, new PossessedBy { StationNodeId = (StationId)station, Mode = PossessionMode.Fps, Epoch = 1 });
            Steps(2);
            Assert.Equal(PlayerSlotState.Playing, Seat(seat).Slot.State);
            return e;
        }

        /// <summary>A device of HROT's TKB type <paramref name="type"/> running its behaviour, operated by <paramref name="station"/> (the row HROT's <c>DeviceOperators</c> writes) and carried at <paramref name="at"/>.</summary>
        public Entity AddDevice(int id, long type, int station, Vector3 at = default)
        {
            var def = Def(type);
            var e = World.CreateEntity();
            World.AddComponent(e, new NetworkIdentity(id));
            World.AddComponent(e, new SimTransform { Position = at, Rotation = Quaternion.Identity });
            World.AddComponent(e, new BehaviorState());
            World.SetAuthority<BehaviorState>(e, true);
            World.AddComponent(e, new DeviceInfo { DeviceType = type, Behavior = new FixedString64(def.Behavior) });
            World.AddComponent(e, new PossessedBy { StationNodeId = (StationId)station, Mode = PossessionMode.Operated, Epoch = 1 });
            Map.Register(id, e);
            switch (def.Behavior)
            {
                case BehaviorNames.DeviceBinoculars:
                {
                    var bb = default(BinocularsBehavior.BinocularsBlackboard);
                    BinocularsBehavior.Resolve(new BinocularsParamsJsonDto { Sensors = SensorSet.DayNightVisionThermal }, ref bb, World, e);   // the one binoculars: its params name Day, NightVision and Thermal
                    _logic.Add(() => BinocularsBehavior.Tick(ref bb.Params, ref bb.Work, e, World));
                    break;
                }

                case BehaviorNames.DeviceRangefinder:
                {
                    var bb = default(RangefinderBehavior.RangefinderBlackboard);
                    RangefinderBehavior.Resolve(new NoParams(), ref bb, World, e);
                    _logic.Add(() => RangefinderBehavior.Tick(ref bb.Params, ref bb.Work, e, World));
                    break;
                }

                case BehaviorNames.DeviceDesignator:
                {
                    var bb = default(DesignatorBehavior.DesignatorBlackboard);
                    DesignatorBehavior.Resolve(new NoParams(), ref bb, World, e);
                    _logic.Add(() => DesignatorBehavior.Tick(ref bb.Params, ref bb.Work, e, World));
                    break;
                }
            }

            return e;
        }

        /// <summary>HROT's device tick, as far as the gateway's input reaches it: this frame's input events merged into the device's input, then each device's logic once (HROT's <c>DeviceTickSystem</c>, without its behaviour registry).</summary>
        protected override void AfterSystem(float dt)
        {
            foreach (ref readonly var f in World.ReadEvents<DeviceInputEvent>())
            {
                if (!DeviceMarker.IsDevice(World, f.Device) || !World.HasComponent<PossessedBy>(f.Device))
                {
                    continue;
                }

                var row = World.GetComponentRO<PossessedBy>(f.Device);
                if (row.Mode != PossessionMode.Operated || row.StationNodeId != f.Station)
                {
                    continue;   // the gate: the station the device's row names
                }

                bool has = World.HasComponent<DeviceInput>(f.Device);
                if (!has)
                {
                    _merge.Forget(f.Device);
                }

                var input = has ? World.GetComponentRO<DeviceInput>(f.Device) : default;
                if (!_merge.Apply(in f, ref input))
                {
                    continue;
                }

                if (has)
                {
                    World.SetComponent(f.Device, input);
                }
                else
                {
                    World.AddComponent(f.Device, input);
                }
            }

            foreach (var tick in _logic)
            {
                tick();
            }
        }

        /// <summary>The device input as the device sees it (default when none arrived).</summary>
        public DeviceControl ControlOf(Entity device) => World.HasComponent<DeviceInput>(device) ? World.GetComponentRO<DeviceInput>(device).Control : default;

        /// <summary>What HROT's <c>DeviceOperators.Sync</c> does when a device loses its operator: the row goes, and the device's input with it (the new station starts clean).</summary>
        public void Release(Entity device)
        {
            World.RemoveComponent<PossessedBy>(device);
            if (World.HasComponent<DeviceInput>(device))
            {
                World.RemoveComponent<DeviceInput>(device);
            }
        }

        public int ViewedCount()
        {
            int n = 0;
            var q = World.Query().With<DeviceInfo>().Build();
            foreach (var e in q)
            {
                n += ControlOf(e).Viewed != 0 ? 1 : 0;
            }

            return n;
        }
    }

    internal static PlayerControl Ctl(uint seq, int viewed = 0, IReadOnlyList<DevicePress>? presses = null, HrotVec3? look = null) => new(
        Seq: seq, Forward: 0f, Lateral: 0f, Steer: 0f, Yaw: 0f, Vertical: 0f, Gait: 0, Trigger: false, Mount: 0, AimPoint: default, Stance: 0, ShotSeq: 0, CancelSeq: 0, AmmoSeq: 0, ShotTarget: 0, UseSeq: 0,
        UseVerb: 0, UseTarget: 0, Lean: 0f, Binoculars: false, LookFrom: new HrotVec3(0, 0, 1.7), LookDir: look ?? new HrotVec3(1, 0, 0), FirePref: 0, ViewedDevice: viewed, DevicePresses: presses);

    private static IReadOnlyList<DevicePress> Press(int device, string element, byte count, Stage h, long type)
    {
        var def = h.Def(type);
        Assert.True(def.TryElement(element, out var kind, out int index));
        return [new DevicePress(device, kind == DeviceElementKind.Button ? HrotDeviceElementKind.Button : HrotDeviceElementKind.Switch, (byte)index, count)];
    }

    private static Stage Operated(out Entity binos, out Entity finder, out Entity designator)
    {
        var h = new Stage();
        h.Play(0, UnitA, Seat1);
        binos = h.AddDevice(Binos, TkbEntityTypes.Device_Binoculars, Seat1, new Vector3(1, 2, 0));
        finder = h.AddDevice(Finder, TkbEntityTypes.Device_LaserRangefinder, Seat1, new Vector3(1, 2, 0));
        designator = h.AddDevice(Designator, TkbEntityTypes.Device_LaserDesignator, Seat1, new Vector3(1, 2, 0));
        h.Steps(3);
        return h;
    }

    // ---- the list -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_list_is_HROTs_operated_devices_with_its_label_rule_its_sensors_and_the_element_table_of_each_type()
    {
        using var h = Operated(out var binos, out var finder, out var designator);
        var state = h.Seat().Devices!;

        Assert.Equal([Binos, Finder, Designator], state.Devices.Select(d => d.Id).ToArray());   // OperatedDevices.Of: network id ascending
        foreach (var (entry, device) in state.Devices.Zip(new[] { binos, finder, designator }))
        {
            var look = Hrot.Look.Devices.DeviceSources.Of(h.World, device);
            Assert.Equal((look.Label, look.Short, (byte)look.Glyph), (entry.Label, entry.Short, (byte)entry.Glyph));
            Assert.Equal(((uint)look.Colour.R << 24 | (uint)look.Colour.G << 16 | (uint)look.Colour.B << 8 | look.Colour.A), entry.ColourRgba);
            Assert.Equal(h.World.GetComponentRO<DeviceInfo>(device).DeviceType, entry.TypeId);
            byte mask = 0;
            foreach (var m in DeviceSensors.ModesOfDevice(h.World, device))
            {
                mask |= (byte)(1 << (byte)m);
            }

            Assert.Equal(mask, entry.SensorMask);
            Assert.Equal((byte)DeviceSensors.Of(h.World, device), (byte)entry.Mode);
        }

        Assert.Equal((byte)7, state.Devices[0].SensorMask);   // the one binoculars: Day, NightVision and Thermal
        Assert.Equal((byte)3, state.Devices[2].SensorMask);   // the designator: Day and NightVision

        // the element table of a type is its descriptor's: the index counted WITHIN the kind, the hotkey name and HROT's key number, the wheel role
        Assert.Equal(3, state.Types.Count);
        foreach (var type in state.Types)
        {
            var def = h.Def(type.TypeId);
            Assert.Equal(def.Elements.Count, type.Elements.Count);
            var counts = new int[3];
            for (int i = 0; i < def.Elements.Count; i++)
            {
                var e = def.Elements[i];
                var got = type.Elements[i];
                Assert.Equal((e.Name, (byte)e.Kind, (byte)counts[(int)e.Kind]++, e.Hotkey, HudPanel.HotkeyCode(e.Hotkey), (byte)e.Wheel), (got.Name, (byte)got.Kind, got.Index, got.Hotkey, got.HotkeyCode, (byte)got.Wheel));
            }
        }

        var zoomIn = state.Types.First(t => t.TypeId == TkbEntityTypes.Device_Binoculars).Elements.First(e => e.Name == "ZOOM IN");
        Assert.Equal(HrotDeviceWheelRole.Up, zoomIn.Wheel);   // the wheel zooms by ROLE
        Assert.NotEqual((ushort)0, zoomIn.HotkeyCode);
    }

    [Fact]
    public void A_steady_list_is_one_version_and_a_device_that_joins_or_leaves_or_changes_its_mode_is_a_new_one()
    {
        using var h = Operated(out var binos, out _, out _);
        var state = h.Seat().Devices!;
        int v = state.ListVersion;
        h.Steps(5);
        Assert.Equal(v, state.ListVersion);

        h.Seat().Control(Ctl(1, presses: Press(Binos, "SENSOR", 1, h, TkbEntityTypes.Device_Binoculars)));
        h.Steps(2);
        Assert.True(state.ListVersion > v);
        Assert.Equal(HrotViewSensor.NightVision, state.Devices.First(d => d.Id == Binos).Mode);   // the mode is in the list
        v = state.ListVersion;

        var extra = h.AddDevice(OtherFinder, TkbEntityTypes.Device_LaserRangefinder, Seat1);
        h.Steps(2);
        Assert.Equal(v + 1, state.ListVersion);
        Assert.Equal(4, state.Devices.Count);
        h.Release(extra);   // taken by nobody now
        h.Steps(2);
        Assert.Equal(v + 2, state.ListVersion);
        Assert.Equal([Binos, Finder, Designator], state.Devices.Select(d => d.Id).ToArray());
    }

    // ---- the view ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// DD-037 / CE-11109: a WEAPON-SIGHT view (an RWS console's) is sent at the weapon's sight head looking along the console's lay - HROT's one <c>DeviceViews.WeaponSightPose</c> - never the console's own pose in the cab.
    /// 🔴 Mutation: <c>GatherView</c> without the WeaponSight branch ⇒ the device's own position ⇒ red.
    /// </summary>
    [Fact]
    public void A_weapon_sight_view_is_sent_at_the_guns_sight_and_not_at_the_device()
    {
        using var h = Operated(out _, out var finder, out _);
        var gun = h.AddHrotEntity(6001, new Vector3(5f, 5f, 2f), tkb: 0);
        if (!h.World.IsComponentTypeRegistered<DeviceView>()) { h.World.RegisterComponent<DeviceView>(); }
        h.World.AddComponent(finder, new DeviceView { Entity = gun, Mode = DeviceViewMode.WeaponSight });
        if (!h.World.IsComponentTypeRegistered<FireControl>()) { h.World.RegisterComponent<FireControl>(); }
        h.World.AddComponent(finder, new FireControl { LayDir = Vector3.Normalize(new Vector3(0.7f, 0.6f, 0.15f)) });
        var state = h.Seat().Devices!;
        h.Seat().Control(Ctl(1, viewed: Finder));
        h.Steps(3);
        Assert.True(DeviceViews.WeaponSightPose(h.World, finder, out var eye, out var dir));
        Assert.True(DevicePoses.TryWorld(h.World, finder, out var at, out _));
        Assert.NotEqual(at, eye);
        Assert.Equal(new HrotVec3(eye.X, eye.Y, eye.Z), state.View.Position);
        var look = Vector3.Transform(Vector3.UnitX, new System.Numerics.Quaternion((float)state.View.Orientation.X, (float)state.View.Orientation.Y, (float)state.View.Orientation.Z, (float)state.View.Orientation.W));
        Assert.True(Vector3.Distance(look, dir) < 1e-3f, $"looks {look}, lay {dir}");
    }

    [Fact]
    public void A_seat_that_binds_a_device_views_THAT_device_only_with_HROTs_field_of_view_and_sensor_and_dropping_it_returns_to_the_eye()
    {
        using var h = Operated(out var binos, out var finder, out var designator);
        var state = h.Seat().Devices!;
        Assert.Equal(0, h.ViewedCount());
        Assert.False(state.HasView);

        h.Seat().Control(Ctl(1, viewed: Finder));
        h.Steps(3);
        Assert.Equal(Finder, h.Seat().DeviceStation.BoundId);
        Assert.Equal((1, 0, 0), (h.ControlOf(finder).Viewed, h.ControlOf(binos).Viewed, h.ControlOf(designator).Viewed));   // SetViewed on THAT device only
        Assert.True(state.HasView);
        Assert.Equal(Finder, state.View.DeviceId);
        Assert.Equal(DeviceOptics.FovOf(h.World, finder), state.View.FovDeg);
        Assert.True(state.View.FovDeg > 0f);
        Assert.Equal(DeviceSensors.TryViewOf(h.World, finder, out var mode) ? (byte)mode : (byte)0, (byte)state.View.Sensor);
        Assert.True(DevicePoses.TryWorld(h.World, finder, out var at, out var rot));
        Assert.Equal(new HrotVec3(at.X, at.Y, at.Z), state.View.Position);
        Assert.Equal(new HrotQuat(rot.X, rot.Y, rot.Z, rot.W), state.View.Orientation);
        Assert.Equal(DeviceOptics.ApparentFieldDegrees / state.View.FovDeg, state.View.Magnification, 3);
        Assert.Equal(Finder, state.HudDevice);

        // the binoculars next: Viewed moves with the view, the FOV is the binoculars' own, the sensor follows its SENSOR button
        h.Seat().Control(Ctl(2, viewed: Binos));
        h.Steps(3);
        Assert.Equal((0, 1, 0), (h.ControlOf(finder).Viewed, h.ControlOf(binos).Viewed, h.ControlOf(designator).Viewed));
        Assert.Equal(DeviceOptics.FovOf(h.World, binos), state.View.FovDeg);
        Assert.Equal(BinocularsZoom.FovDegrees(BinocularsZoom.DefaultStep), state.View.FovDeg);
        Assert.Equal(HrotViewSensor.Eye, state.View.Sensor);
        h.Seat().Control(Ctl(3, viewed: Binos, presses: Press(Binos, "SENSOR", 1, h, TkbEntityTypes.Device_Binoculars)));
        h.Steps(3);
        Assert.Equal(ViewSensor.NightVision, h.World.GetComponentRO<DeviceSensor>(binos).Mode);
        Assert.Equal(HrotViewSensor.NightVision, state.View.Sensor);   // DeviceView.Sensor = the device's DeviceSensor.Mode

        // dropping the device: the eye - HUD empty, the view disposed, Viewed false
        int viewVersion = state.ViewVersion;
        h.Seat().Control(Ctl(4, viewed: 0));
        h.Steps(3);
        Assert.False(state.HasView);
        Assert.True(state.ViewVersion > viewVersion);
        Assert.Equal(0, state.HudDevice);
        Assert.Empty(state.HudPrimitives);
        Assert.Empty(state.HudButtons);
        Assert.Equal(0, h.ViewedCount());
        Assert.Equal(0, h.Seat().DeviceStation.BoundId);
    }

    [Fact]
    public void A_device_that_leaves_the_list_drops_the_view_to_the_eye_and_is_not_bound_again_until_the_request_changes()
    {
        using var h = Operated(out _, out var finder, out _);
        var state = h.Seat().Devices!;
        h.Seat().Control(Ctl(1, viewed: Finder));
        h.Steps(3);
        Assert.True(state.HasView);

        h.Release(finder);   // taken, dropped, handed over
        h.Seat().Control(Ctl(2, viewed: Finder));       // the client still says it
        h.Steps(3);
        Assert.False(state.HasView);
        Assert.Equal(0, state.HudDevice);
        Assert.Equal(0, h.Seat().DeviceStation.BoundId);
        Assert.Equal(0, h.ViewedCount());

        h.World.AddComponent(finder, new PossessedBy { StationNodeId = (StationId)Seat1, Mode = PossessionMode.Operated, Epoch = 2 });   // it is back
        h.Seat().Control(Ctl(3, viewed: Finder));   // the same request: not a new choice
        h.Steps(3);
        Assert.False(state.HasView);

        h.Seat().Control(Ctl(4, viewed: 0));
        h.Seat().Control(Ctl(5, viewed: Finder));   // a new choice binds it
        h.Steps(3);
        Assert.True(state.HasView);
        Assert.Equal(Finder, state.View.DeviceId);
    }

    [Fact]
    public void A_view_is_sent_when_the_device_moved_beyond_the_threshold_and_not_when_it_stood()
    {
        using var h = Operated(out _, out var finder, out _);
        var state = h.Seat().Devices!;
        h.Seat().Control(Ctl(1, viewed: Finder));
        h.Steps(3);
        int v = state.ViewVersion;
        h.Steps(10);
        Assert.Equal(v, state.ViewVersion);   // standing: nothing

        h.World.SetComponent(finder, new SimTransform { Position = new Vector3(1.005f, 2, 0), Rotation = Quaternion.Identity });
        h.Steps(2);
        Assert.Equal(v, state.ViewVersion);   // half a centimetre: inside the threshold

        h.World.SetComponent(finder, new SimTransform { Position = new Vector3(3, 2, 0), Rotation = Quaternion.Identity });
        h.Steps(2);
        Assert.Equal(v + 1, state.ViewVersion);
        Assert.Equal(3.0, state.View.Position.X, 3);

        h.AdvanceMs(1_500);   // the heartbeat
        h.Steps(2);
        Assert.Equal(v + 2, state.ViewVersion);
    }

    // ---- the world look -------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_devices_world_look_follows_the_control_frames_look_every_tick()
    {
        using var h = Operated(out var binos, out var finder, out _);
        var state = h.Seat().Devices!;
        foreach (var (look, yaw, pitch) in new[] { (new HrotVec3(0, 1, 0), MathF.PI / 2, 0f), (new HrotVec3(1, 1, 0), MathF.PI / 4, 0f), (new HrotVec3(1, 0, 1), 0f, MathF.PI / 4) })
        {
            h.Seat().Control(Ctl(1, viewed: Finder, look: look));
            h.Steps(3);
            var want = DeviceInputEncoder.Look(yaw, pitch);
            foreach (var device in new[] { binos, finder })   // every operated device, bound or not
            {
                var got = h.World.GetComponentRO<DevicePose>(device).Orientation;
                Assert.True(MathF.Abs(Quaternion.Dot(got, want)) > 0.9999f, $"{look}: {got} vs {want}");
            }

            Assert.True(DevicePoses.TryWorld(h.World, finder, out _, out var rot));
            var forward = Vector3.Transform(Vector3.UnitX, rot);
            var dir = Vector3.Normalize(new Vector3((float)look.X, (float)look.Y, (float)look.Z));
            Assert.True(Vector3.Dot(forward, dir) > 0.9999f);
            Assert.True(state.HasView);
            Assert.True(Quaternion.Dot(new Quaternion((float)state.View.Orientation.X, (float)state.View.Orientation.Y, (float)state.View.Orientation.Z, (float)state.View.Orientation.W), rot) > 0.9999f);
        }
    }

    // ---- the HUD -------------------------------------------------------------------------------------------------------------

    /// <summary>An independent run of HROT's projectors in the same world (its own registry, buffer and system, only the HUD layer active) sliced as HROT's <c>HudScopes.Keep</c> does: what the bound device's HUD IS.</summary>
    private static DebugPrimitive[] Oracle(Stage h, long source)
    {
        var buffer = new DebugPrimitiveBuffer(8192);
        var registry = new StatelessGizmoRegistry();
        GizmoReflectionRegistrar.RegisterAll(new GizmoRegistry(), registry, new GizmoSettingsRegistry(), _ => null, _ => null, _ => { });
        var system = new StatelessGizmoSystem(registry, buffer);
        var mask = default(LayerMask256);
        mask.SetBit(DebugTraceLayers.DeviceHud);
        buffer.SetActiveLayers(in mask);
        buffer.EndFrame(0f);
        system.Execute(h.World, 0f);
        DebugPrimitive[] scratch = [];
        return HudScopes.Keep(buffer.GetFrame(), source, ref scratch).ToArray();
    }

    private static void AssertHudIsTheRun(HrotPlayerStation seat, DebugPrimitive[] run)
    {
        var hud = seat.Devices!;
        var buttons = run.Where(p => PanelButtons.Is(in p)).ToArray();
        Assert.NotEmpty(buttons);
        Assert.Equal(buttons.Length, hud.HudButtons.Count);   // HudButtons equal the run's PanelButtons, in order (topmost last)
        for (int i = 0; i < buttons.Length; i++)
        {
            var b = buttons[i];
            Assert.Equal(new HudButtonData((HrotDeviceElementKind)b.PanelKind, b.PanelElement, b.PanelX, b.PanelY, b.PanelW, b.PanelH, (HrotPanelButtonState)(byte)b.PanelState, b.PanelHotkey), hud.HudButtons[i]);
        }

        Assert.All(run, p => Assert.True(PanelButtons.Is(in p) || HudScopes.IsScope(in p) || Fdp.Toolkit.Diagnostics.Gizmos.PrimitiveKind.IsMeta(p.Shape) || DeviceHudGather.Convert(in p) is not null, $"a {p.Shape} of the run has no canvas conversion"));   // nothing of the run is dropped (a meta primitive is never drawn: HROT now puts a SpatialAnchor into a HUD run, pin 644bff496)
        var canvas = run.Where(p => !PanelButtons.Is(in p) && p.Space == CoordinateSpace.ViewCanvas && DeviceHudGather.Convert(in p) is not null).ToArray();
        Assert.Equal(canvas.Length, hud.HudPrimitives.Count);
        for (int i = 0; i < canvas.Length; i++)
        {
            Assert.Equal(DeviceHudGather.Convert(in canvas[i])!.Value.Text, hud.HudPrimitives[i].Text);
            Assert.Equal(GizmoPrimitiveSpace.ViewCanvas, hud.HudPrimitives[i].Space);
        }

        Assert.Contains(hud.HudPrimitives, p => p.Shape == GizmoPrimitiveShape.Text && p.Text.Length > 0);
    }

    [Fact]
    public void The_seats_HUD_is_exactly_the_bound_devices_run_never_another_devices_and_its_hit_zones_are_the_runs_buttons_sent_only_on_change()
    {
        using var h = Operated(out _, out _, out _);
        var seat = h.Seat();
        var state = seat.Devices!;
        h.Seat().Control(Ctl(1, viewed: Finder));
        h.Steps(3);
        Assert.Equal(Finder, state.HudDevice);
        AssertHudIsTheRun(seat, Oracle(h, Finder));
        int v = state.HudVersion;
        h.Steps(10);
        Assert.Equal(v, state.HudVersion);   // a steady HUD is not re-sent

        // the binoculars: its own run (other texts and other buttons than the rangefinder's), not the rangefinder's
        var finderTexts = state.HudPrimitives.Where(p => p.Shape == GizmoPrimitiveShape.Text).Select(p => p.Text).ToHashSet();
        h.Seat().Control(Ctl(2, viewed: Binos));
        h.Steps(3);
        Assert.Equal(Binos, state.HudDevice);
        Assert.True(state.HudVersion > v);
        AssertHudIsTheRun(seat, Oracle(h, Binos));
        var binoTexts = state.HudPrimitives.Where(p => p.Shape == GizmoPrimitiveShape.Text).Select(p => p.Text).ToHashSet();
        Assert.Contains("LASER RANGEFINDER", finderTexts);
        Assert.DoesNotContain("LASER RANGEFINDER", binoTexts);

        // the designator and a run that is empty
        h.Seat().Control(Ctl(3, viewed: Designator));
        h.Steps(3);
        AssertHudIsTheRun(seat, Oracle(h, Designator));
    }

    [Fact]
    public void The_HUD_runs_whatever_the_clients_gizmo_view_asks_and_the_clients_layers_never_carry_the_canvas_primitives()
    {
        using var h = Operated(out _, out _, out _);
        var seat = h.Seat();
        var state = seat.Devices!;
        h.Seat().Control(Ctl(1, viewed: Finder));

        // a client view of the HUD layer itself: its frame has no canvas primitive (they belong to the seat's DeviceHud), and the HUD is the same
        seat.SetView(new GizmoViewRequest(["DeviceHud", "Contacts"], [], [], 60.0));
        var frames = new List<GizmoLayerFrame>();
        for (int i = 0; i < 6; i++)
        {
            h.Steps(1);
            frames.AddRange(seat.Take().Select(f => new GizmoLayerFrame(f.Layer, f.Primitives.ToArray())));
        }

        Assert.NotEmpty(frames);
        Assert.All(frames, f => Assert.DoesNotContain(f.Primitives, p => p.Space == GizmoPrimitiveSpace.ViewCanvas));
        Assert.Equal(Finder, state.HudDevice);
        AssertHudIsTheRun(seat, Oracle(h, Finder));

        // a view that asks for nothing of it, and then none at all: the HUD is not the client's to switch off
        seat.SetView(new GizmoViewRequest(["Contacts"], [], [], 1.0));
        h.Steps(3);
        AssertHudIsTheRun(seat, Oracle(h, Finder));
        seat.SetView(null);
        h.Steps(3);
        Assert.Equal(Finder, state.HudDevice);
        AssertHudIsTheRun(seat, Oracle(h, Finder));
        Assert.True(seat.Gizmos.Runs >= 12);
    }

    [Fact]
    public void Two_seats_each_get_only_their_own_devices_run_though_both_hosts_draw_every_operated_devices_HUD()
    {
        using var h = new Stage(seats: 2);
        h.Play(0, UnitA, Seat1);
        h.Play(1, UnitB, Seat2);
        h.AddDevice(Finder, TkbEntityTypes.Device_LaserRangefinder, Seat1);
        h.AddDevice(OtherFinder, TkbEntityTypes.Device_LaserRangefinder, Seat2);
        h.AddDevice(Binos, TkbEntityTypes.Device_Binoculars, Seat2);
        h.Steps(3);
        Assert.Equal([Finder], h.Seat(0).Devices!.Devices.Select(d => d.Id).ToArray());   // a device belongs to ONE seat: another seat never lists it
        Assert.Equal([Binos, OtherFinder], h.Seat(1).Devices!.Devices.Select(d => d.Id).ToArray());

        h.Seat(0).Control(Ctl(1, viewed: Finder));
        h.Seat(1).Control(Ctl(1, viewed: OtherFinder));
        h.Steps(3);
        AssertHudIsTheRun(h.Seat(0), Oracle(h, Finder));
        AssertHudIsTheRun(h.Seat(1), Oracle(h, OtherFinder));
        Assert.Equal(Finder, h.Seat(0).Devices!.HudDevice);
        Assert.Equal(OtherFinder, h.Seat(1).Devices!.HudDevice);
        Assert.Equal(2, h.ViewedCount());   // one device per seat is viewed

        // seat 0 asks for seat 1's device: not in its list, so the eye
        h.Seat(0).Control(Ctl(2, viewed: OtherFinder));
        h.Steps(3);
        Assert.Equal(0, h.Seat(0).Devices!.HudDevice);
        Assert.False(h.Seat(0).Devices!.HasView);
    }

    [Fact]
    public void The_HUD_gather_slices_the_run_after_its_scope_and_never_returns_the_unscoped_frame_or_another_run()
    {
        DebugPrimitive Text(string s) => ViewCanvas.Text(10, 20, new Fdp.Toolkit.Diagnostics.Gizmos.FixedString32(s), new Rgba32(255, 255, 255), 12f, DebugTraceLayers.DeviceHud, ViewCanvasAlign.Centre, GizmoTextStyle.HaloBold);
        var world = DebugPrimitive.MakeLine(new Vector3(0, 0, 0), new Vector3(5, 5, 5), new Rgba32(1, 2, 3), 1f);
        var button = PanelButtons.Make(1, 3, new Vector2(10, 20), new Vector2(30, 40), PanelButtonState.Lit, 77, DebugTraceLayers.DeviceHud);
        DebugPrimitive[] frame =
        [
            world, Text("UNSCOPED"),
            HudScopes.Make(41, 3), Text("A1"), Text("A2"), button,
            HudScopes.Make(42, 1), Text("B1"),
            Text("TAIL"),
        ];
        var gather = new DeviceHudGather();

        Assert.True(gather.Update(frame, 41));
        Assert.Equal(["A1", "A2"], gather.Primitives.Select(p => p.Text).ToArray());
        Assert.Equal(new HudButtonData(HrotDeviceElementKind.Switch, 3, 10, 20, 30, 40, HrotPanelButtonState.Lit, 77), Assert.Single(gather.Buttons));
        Assert.Equal((GizmoPrimitiveAlign.Centre, GizmoPrimitiveTextStyle.HaloBold, 12f, GizmoPrimitiveSpace.ViewCanvas), (gather.Primitives[0].TextAlign, gather.Primitives[0].TextStyle, gather.Primitives[0].Width, gather.Primitives[0].Space));
        int rebuilds = gather.Rebuilds;
        Assert.False(gather.Update(frame, 41));   // the same run: no change
        Assert.Equal(rebuilds, gather.Rebuilds);

        Assert.True(gather.Update(frame, 42));
        Assert.Equal(["B1"], gather.Primitives.Select(p => p.Text).ToArray());
        Assert.Empty(gather.Buttons);

        Assert.True(gather.Update(frame, 43));   // a device that drew nothing: an empty run, never someone else's
        Assert.Empty(gather.Primitives);
        Assert.True(gather.Update(frame, 0));
        Assert.Equal(0, gather.Source);
        Assert.False(gather.Update(frame, 0));

        // a scope that runs past the frame's end is clamped to it
        Assert.True(gather.Update([HudScopes.Make(7, 99), Text("X")], 7));
        Assert.Equal(["X"], gather.Primitives.Select(p => p.Text).ToArray());
    }

    [Fact]
    public void The_HUD_gather_converts_every_shape_HROTs_projectors_draw_in_canvas_space_and_cuts_a_run_over_512_once()
    {
        var log = new List<string>();
        var gather = new DeviceHudGather(log.Add);
        byte layer = DebugTraceLayers.DeviceHud;
        var white = new Rgba32(255, 255, 255);
        var rect = ViewCanvas.Rect(new Vector2(10, 20), new Vector2(100, 50), new Rgba32(1, 2, 3, 4), new Rgba32(9, 8, 7), 2f, layer);
        var disc = ViewCanvas.Disc(new Vector2(640, 360), 5f, new Rgba32(10, 20, 30), new Rgba32(40, 50, 60), 1.5f, layer);
        var tri = ViewCanvas.Triangle(new Vector2(1, 2), new Vector2(3, 4), new Vector2(5, 6), white, layer);
        var line = ViewCanvas.Line(new Vector2(1, 2), new Vector2(30, 40), white, 2.5f, layer);
        var text = ViewCanvas.Text(100, 200, new Fdp.Toolkit.Diagnostics.Gizmos.FixedString32("452 m"), white, 24f, layer, ViewCanvasAlign.Right, GizmoTextStyle.Halo);
        gather.Update([HudScopes.Make(9, 5), rect, disc, tri, line, text], 9);

        Assert.Equal([GizmoPrimitiveShape.Box, GizmoPrimitiveShape.Circle, GizmoPrimitiveShape.Polygon, GizmoPrimitiveShape.LineStrip, GizmoPrimitiveShape.Text], gather.Primitives.Select(p => p.Shape).ToArray());
        var box = gather.Primitives[0];
        Assert.Equal((new HrotVec3(60, 45, 0), new HrotVec3(50, 25, 0), 0x090807FFu, 0x01020304u, 2f), (box.Points[0], box.Points[1], box.ColourRgba, box.FillRgba, box.Stroke));   // centre, half extents, outline, fill, outline width
        var circle = gather.Primitives[1];
        Assert.Equal((new HrotVec3(640, 360, 0), 5f, 0x28323CFFu, 0x0A141EFFu, 1.5f), (circle.Points[0], circle.Width, circle.ColourRgba, circle.FillRgba, circle.Stroke));
        Assert.Equal([new HrotVec3(1, 2, 0), new HrotVec3(3, 4, 0), new HrotVec3(5, 6, 0)], gather.Primitives[2].Points);
        Assert.Equal([new HrotVec3(1, 2, 0), new HrotVec3(30, 40, 0)], gather.Primitives[3].Points);
        Assert.Equal(2.5f, gather.Primitives[3].Width);
        var t = gather.Primitives[4];
        Assert.Equal((new HrotVec3(100, 200, 0), 24f, "452 m", GizmoPrimitiveAlign.Right, GizmoPrimitiveTextStyle.Halo), (t.Points[0], t.Width, t.Text, t.TextAlign, t.TextStyle));

        var big = new List<DebugPrimitive> { HudScopes.Make(9, 600) };
        for (int i = 0; i < 600; i++)
        {
            big.Add(ViewCanvas.Line(new Vector2(i, 0), new Vector2(i, 1), white, 1f, layer));
        }

        gather.Update(big.ToArray(), 9);
        Assert.Equal(DeviceHudGather.MaxPrimitives, gather.Primitives.Count);
        big[1] = ViewCanvas.Line(new Vector2(0, 5), new Vector2(0, 6), white, 1f, layer);
        gather.Update(big.ToArray(), 9);   // another change: still cut, said once
        Assert.Single(log);
    }

    // ---- the presses ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_press_counter_of_the_binoculars_SENSOR_element_steps_its_sensor_a_repeated_frame_presses_nothing_and_a_skipped_count_presses_all()
    {
        using var h = Operated(out var binos, out _, out _);
        long type = TkbEntityTypes.Device_Binoculars;
        Assert.Equal(ViewSensor.Eye, DeviceSensors.Of(h.World, binos));

        h.Seat().Control(Ctl(1, viewed: Binos, presses: Press(Binos, "SENSOR", 1, h, type)));
        h.Steps(2);
        Assert.Equal(ViewSensor.NightVision, DeviceSensors.Of(h.World, binos));   // end to end: the click rule, the encoder, the event, the device's merge, its own logic

        for (uint seq = 2; seq < 8; seq++)   // the same counter in every frame: nothing more
        {
            h.Seat().Control(Ctl(seq, viewed: Binos, presses: Press(Binos, "SENSOR", 1, h, type)));
            h.Steps(2);
        }

        Assert.Equal(ViewSensor.NightVision, DeviceSensors.Of(h.World, binos));
        Assert.Equal(1, h.Seat().DeviceStation.Panel.Pressed);

        h.Seat().Control(Ctl(8, viewed: Binos, presses: Press(Binos, "SENSOR", 2, h, type)));   // the counter went 1 to 2: one more
        h.Steps(2);
        Assert.Equal(ViewSensor.Thermal, DeviceSensors.Of(h.World, binos));
        h.Seat().Control(Ctl(9, viewed: Binos, presses: Press(Binos, "SENSOR", 4, h, type)));   // frames were lost: 2 to 4 is two presses (Thermal, Eye, NightVision)
        h.Steps(2);
        Assert.Equal(ViewSensor.NightVision, DeviceSensors.Of(h.World, binos));
        Assert.Equal(4, h.Seat().DeviceStation.Panel.Pressed);

        h.Seat().Control(Ctl(10, viewed: Binos, presses: Press(Binos, "SENSOR", 1, h, type)));   // the counter wrapped: 4 to 1 is 253 presses, a client never does this - but the difference is the byte's
        Assert.Equal(4 + unchecked((byte)(1 - 4)), h.Seat().DeviceStation.Panel.Pressed);
    }

    [Fact]
    public void A_press_of_the_rangefinders_MODE_changes_its_state_and_a_disabled_button_is_still_sent_and_pressable()
    {
        using var h = Operated(out _, out var finder, out _);
        long type = TkbEntityTypes.Device_LaserRangefinder;
        h.Seat().Control(Ctl(1, viewed: Finder));
        h.Steps(3);
        var state = h.Seat().Devices!;
        var def = h.Def(type);
        int select = def.ButtonOf("SELECT");
        // SELECT is greyed while the menu is closed (it would do nothing): the chip is in the HUD all the same, as Disabled
        var disabled = state.HudButtons.Single(b => b.Kind == HrotDeviceElementKind.Button && b.Element == select);
        Assert.Equal(HrotPanelButtonState.Disabled, disabled.State);

        Assert.Equal(RangefinderMode.Single, UnitMemory.Get<RangefinderState>(h.World, finder).Mode);
        h.Seat().Control(Ctl(2, viewed: Finder, presses: Press(Finder, "MODE", 1, h, type)));
        h.Steps(3);
        Assert.Equal(RangefinderMode.Continuous, UnitMemory.Get<RangefinderState>(h.World, finder).Mode);   // the device's mode, through the click rule
        Assert.Contains("CONTINUOUS", state.HudPrimitives.Select(p => p.Text));   // and its HUD says so (resent on the change)

        // the Disabled button is pressed too: the press goes in, the device (its menu closed) does nothing with it
        long before = h.Seat().DeviceStation.Panel.Pressed;
        h.Seat().Control(Ctl(3, viewed: Finder, presses: [.. Press(Finder, "MODE", 1, h, type), .. Press(Finder, "SELECT", 1, h, type)]));
        h.Steps(3);
        Assert.Equal(before + 1, h.Seat().DeviceStation.Panel.Pressed);
        Assert.Equal(RangefinderMode.Continuous, UnitMemory.Get<RangefinderState>(h.World, finder).Mode);
        Assert.Equal(HrotPanelButtonState.Disabled, state.HudButtons.Single(b => b.Kind == HrotDeviceElementKind.Button && b.Element == select).State);
    }

    [Fact]
    public void A_press_on_a_device_the_seat_does_not_operate_is_ignored_and_the_counters_start_again_after_a_boundary()
    {
        using var h = Operated(out var binos, out _, out _);
        long type = TkbEntityTypes.Device_Binoculars;
        h.Seat().Control(Ctl(1, presses: [new DevicePress(OtherFinder, HrotDeviceElementKind.Button, 0, 1), .. Press(Binos, "SENSOR", 1, h, type)]));
        h.Steps(2);
        Assert.Equal(1, h.Seat().DeviceStation.Panel.Pressed);   // the binoculars' press only: no device 5004 here
        Assert.Equal(ViewSensor.NightVision, DeviceSensors.Of(h.World, binos));

        h.Seat().Leave();   // the player leaves: the client's counters start at 0 for the next one
        h.Seat().Join(new PlayerJoin(PlayerJoinKind.Unit, UnitA, null));
        h.Steps(3);
        h.Seat().Control(Ctl(2, presses: Press(Binos, "SENSOR", 1, h, type)));   // counter 1 again = a new press
        h.Steps(2);
        Assert.Equal(ViewSensor.Thermal, DeviceSensors.Of(h.World, binos));
    }

    [Fact]
    public void Random_control_frames_keep_the_invariants_the_view_is_one_operated_device_Viewed_is_set_on_it_alone_and_presses_equal_the_counter_differences()
    {
        var rng = new Random(88);
        using var h = Operated(out var binos, out var finder, out var designator);
        var state = h.Seat().Devices!;
        long type = TkbEntityTypes.Device_Binoculars;
        var def = h.Def(type);
        int zoomIn = def.ButtonOf("ZOOM IN"), zoomOut = def.ButtonOf("ZOOM OUT");
        int top = BinocularsZoom.Steps.Length - 1;
        int zoom = BinocularsZoom.DefaultStep;
        byte inCount = 0, outCount = 0;
        long expectedPresses = 0;
        var operated = new Dictionary<int, Entity> { [Binos] = binos, [Finder] = finder, [Designator] = designator };
        uint seq = 0;
        for (int step = 0; step < 240; step++)
        {
            int roll = rng.Next(10);
            if (roll == 0 && operated.Count > 1)
            {
                int gone = operated.Keys.Where(k => k != Binos).ElementAt(rng.Next(operated.Count - 1));   // a device leaves
                h.Release(operated[gone]);
                operated.Remove(gone);
            }
            else if (roll == 1 && operated.Count < 3)
            {
                int back = new[] { Finder, Designator }.First(k => !operated.ContainsKey(k));   // and comes back
                var e = back == Finder ? finder : designator;
                h.World.AddComponent(e, new PossessedBy { StationNodeId = (StationId)Seat1, Mode = PossessionMode.Operated, Epoch = (uint)(step + 2) });
                operated[back] = e;
            }

            int viewed = rng.Next(4) switch { 0 => 0, 1 => Binos, 2 => Finder, _ => Designator };
            int dIn = rng.Next(3) == 0 ? rng.Next(0, 3) : 0, dOut = rng.Next(3) == 0 ? rng.Next(0, 3) : 0;
            inCount = (byte)(inCount + dIn);
            outCount = (byte)(outCount + dOut);
            // a repeated frame most of the time, so the counters are differenced against many identical frames
            var presses = new List<DevicePress>();
            if (inCount != 0 || dIn != 0) presses.Add(new DevicePress(Binos, HrotDeviceElementKind.Button, (byte)zoomIn, inCount));
            if (outCount != 0 || dOut != 0) presses.Add(new DevicePress(Binos, HrotDeviceElementKind.Button, (byte)zoomOut, outCount));
            h.Seat().Control(Ctl(++seq, viewed, presses));
            expectedPresses += dIn + dOut;
            zoom = Math.Clamp(zoom + dIn - dOut, 0, top);   // the binoculars' own rule: the net of the frame's presses, clamped
            h.Steps(2);

            Assert.Equal(expectedPresses, h.Seat().DeviceStation.Panel.Pressed);
            int bound = h.Seat().DeviceStation.BoundId;
            Assert.True(bound == 0 || operated.ContainsKey(bound), $"step {step}: bound {bound} is not operated");
            Assert.Equal(bound != 0, state.HasView);
            Assert.Equal(bound, state.HudDevice);
            Assert.Equal(bound == 0 ? 0 : 1, h.ViewedCount());
            if (bound != 0)
            {
                Assert.Equal(1, h.ControlOf(operated[bound]).Viewed);
                Assert.Equal(DeviceOptics.FovOf(h.World, operated[bound]), state.View.FovDeg);
            }

            Assert.Equal(operated.Keys.OrderBy(k => k).ToArray(), state.Devices.Select(d => d.Id).ToArray());
            Assert.Equal(BinocularsBehavior.StepOf(BinocularsZoom.Magnification(zoom)), UnitMemory.Get<BinocularsState>(h.World, binos).Zoom);
        }
    }

    // ---- pause -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void In_a_paused_HROT_a_press_still_changes_the_device_and_the_HUD_and_the_view_and_the_look_are_sent()
    {
        using var h = Operated(out var binos, out var finder, out _);
        var state = h.Seat().Devices!;
        h.Seat().Control(Ctl(1, viewed: Finder));
        h.Steps(3);
        h.Advancing = false;   // the clock stands: dt 0
        h.Steps(3);
        int hudVersion = state.HudVersion;

        h.Seat().Control(Ctl(2, viewed: Finder, presses: Press(Finder, "MODE", 1, h, TkbEntityTypes.Device_LaserRangefinder)));
        h.Steps(3);
        Assert.Equal(RangefinderMode.Continuous, UnitMemory.Get<RangefinderState>(h.World, finder).Mode);   // the device answers in pause
        Assert.True(state.HudVersion > hudVersion);   // and its HUD is resent
        Assert.Contains("CONTINUOUS", state.HudPrimitives.Select(p => p.Text));

        h.Seat().Control(Ctl(3, viewed: Binos, look: new HrotVec3(0, 1, 0)));   // the view and the look in pause too
        h.Steps(3);
        Assert.Equal(Binos, state.View.DeviceId);
        Assert.True(MathF.Abs(Quaternion.Dot(h.World.GetComponentRO<DevicePose>(binos).Orientation, DeviceInputEncoder.Look(MathF.PI / 2, 0f))) > 0.9999f);
        Assert.Equal(1, h.ControlOf(binos).Viewed);
    }

    // ---- 0 B -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_steady_frame_of_the_devices_allocates_nothing_with_a_bound_device_and_without()
    {
        using var h = Operated(out _, out _, out _);
        var station = h.Seat();
        var devices = station.DeviceStation;
        var body = h.Map.TryGetEntity(UnitA, out var unit) ? unit : Entity.Null;
        station.Control(Ctl(1, viewed: Finder, presses: Press(Finder, "MODE", 1, h, TkbEntityTypes.Device_LaserRangefinder)));
        h.Steps(30);
        station.Control(Ctl(2, viewed: Finder, presses: Press(Finder, "MODE", 1, h, TkbEntityTypes.Device_LaserRangefinder)));   // a repeated frame
        h.Steps(30);

        long Measure(Action frame)
        {
            for (int i = 0; i < 5; i++) frame();   // warm
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) frame();
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        long Pass() => Measure(() =>
        {
            devices.Frame(h.World, body, 1_000);
            station.Gizmos.Frame(h.World, 0.0);
            devices.AfterGizmos();
        });

        int runs = station.Gizmos.Runs;
        long bound = Pass();
        Assert.Equal(25, station.Gizmos.Runs - runs);   // the projector pass really ran every frame, for the HUD alone (the client has no gizmo view)
        Assert.Equal(0, bound);
        var frame = Ctl(4, viewed: Finder, presses: Press(Finder, "MODE", 1, h, TkbEntityTypes.Device_LaserRangefinder));
        station.Control(frame);
        Assert.Equal(0, Measure(() => devices.Control(in frame, h.World)));

        station.Control(Ctl(5, viewed: 0));
        Assert.Equal(0, Pass());   // the eye
    }
}

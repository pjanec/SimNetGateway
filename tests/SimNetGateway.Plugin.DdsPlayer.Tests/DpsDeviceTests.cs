using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>
/// DD-037 (T-088) in the plugin, over real DDS: the control frame's <c>ViewedDevice</c> and press counters reach the seam (the counters are the client's, the list reused: the station must read it in the same call); the seat's
/// <c>DeviceList</c>, <c>DeviceView</c> and <c>DeviceHud</c> are written on the seat's own partition when the host's versions move and never in a steady frame, the view is disposed and the HUD emptied when the seat looks with the eye;
/// the lasers of the host become <c>Laser</c> instances, disposed when they end; the pivot enums mirror the contract's.
/// </summary>
public class DpsDeviceTests
{
    /// <summary>A station that keeps what the plugin handed it (a COPY of the reused press list) and says what its devices are.</summary>
    internal sealed class DeviceStation : IPlayerStation
    {
        public List<(PlayerControl Frame, DevicePress[] Presses)> Controls { get; } = new();

        public SeatDevices State { get; } = new();

        public PlayerSlotSnapshot Slot => default;

        public IReadOnlyList<PlayerOffer> Offers => [];

        public PlayerUnitStatus Unit => PlayerUnitStatus.None;

        public SeatDevices? Devices => State;

        public bool Join(PlayerJoin request) => true;

        public void Control(in PlayerControl frame) => Controls.Add((frame, frame.DevicePresses?.ToArray() ?? []));

        public void Leave()
        {
        }
    }

    [Fact]
    public void A_control_frame_carries_the_viewed_device_and_the_press_counters_to_the_seam_and_a_frame_without_presses_carries_none()
    {
        uint domain = Watch.NewDomain();
        var station = new DeviceStation();
        using var rig = new Rig(domain, station: station);
        using var client = new DpsInboundTests.Client(domain);
        client.Join(1, 1201);
        Assert.True(DpsInboundTests.Until(rig, () => true));
        var presses = Enumerable.Range(0, 8).Select(i => new D.DevicePress { DeviceId = 5000 + i, Kind = (D.DeviceElementKind)(i % 3), Element = (byte)(3 * i), PressCount = (byte)(250 + i) }).ToList();

        client.Control(new D.ControlFrame { Seq = 1, ViewedDevice = 5002, DevicePresses = presses });
        Assert.True(DpsInboundTests.Until(rig, () => station.Controls.Count == 1));
        var (frame, got) = station.Controls[0];
        Assert.Equal(5002, frame.ViewedDevice);
        Assert.Equal(presses.Select(p => (p.DeviceId, (byte)p.Kind, p.Element, p.PressCount)), got.Select(p => (p.DeviceId, (byte)p.Kind, p.Element, p.PressCount)));
        Assert.Equal(HrotDeviceElementKind.Switch, got[1].Kind);   // the contract's kind as the pivot's, by number: a rail below pins the mirror

        client.Control(new D.ControlFrame { Seq = 2, ViewedDevice = 0 });   // an old client: no list at all
        Assert.True(DpsInboundTests.Until(rig, () => station.Controls.Count == 2));
        Assert.Equal((0, 0), (station.Controls[1].Frame.ViewedDevice, station.Controls[1].Presses.Length));
        Assert.Null(station.Controls[1].Frame.DevicePresses);
        Assert.Equal(8, station.Controls[0].Presses.Length);   // the first frame's copy did not alias the reused list

        client.Control(new D.ControlFrame { Seq = 3, DevicePresses = Enumerable.Range(0, 8).Select(i => new D.DevicePress { DeviceId = 1 + i, PressCount = 1 }).Take(8).ToList() });
        Assert.True(DpsInboundTests.Until(rig, () => station.Controls.Count == 3));
        Assert.Equal(8, station.Controls[2].Presses.Length);
    }

    [Fact]
    public void The_pivot_device_enums_mirror_the_contracts_member_for_member()
    {
        Assert.Equal(Enum.GetNames<HrotViewSensor>().Select(n => "ViewSensor" + n), Enum.GetNames<D.ViewSensor>());
        Assert.Equal(Enum.GetNames<HrotDeviceElementKind>().Select(n => "DeviceElementKind" + n), Enum.GetNames<D.DeviceElementKind>());
        Assert.Equal(Enum.GetNames<HrotDeviceWheelRole>().Select(n => "DeviceWheelRole" + n), Enum.GetNames<D.DeviceWheelRole>());
        Assert.Equal(Enum.GetNames<HrotSourceGlyph>().Select(n => "SourceGlyph" + n), Enum.GetNames<D.SourceGlyph>());
        Assert.Equal(Enum.GetNames<HrotPanelButtonState>().Select(n => "PanelButtonState" + n), Enum.GetNames<D.PanelButtonState>());
        Assert.Equal(Enum.GetNames<GizmoPrimitiveAlign>().Select(n => "GizmoTextAlign" + n), Enum.GetNames<D.GizmoTextAlign>());
        Assert.Equal(Enum.GetNames<GizmoPrimitiveTextStyle>().Select(n => "GizmoTextStyle" + n), Enum.GetNames<D.GizmoTextStyle>());
        Assert.Equal(Enum.GetNames<GizmoPrimitiveSpace>().Select(n => "GizmoSpace" + n), Enum.GetNames<D.GizmoSpace>());
    }

    /// <summary>Steps the host (one frame each time) until the watch's condition holds.</summary>
    private static bool Wait<T>(Rig rig, Watch.Watch<T> watch, Func<Watch.Watch<T>, bool> condition)
        where T : struct => Watch.WaitFor(() =>
        {
            rig.Step();
            return watch.Until(condition, 50);
        });

    private static void Fill(SeatDevices d)
    {
        d.Devices =
        [
            new DeviceEntryData(5001, 641, "BINOCULARS", "binoculars", HrotSourceGlyph.Binoculars, 0x3EC6B0FFu, 7, HrotViewSensor.NightVision),
            new DeviceEntryData(5002, 640, "LASER RANGEFINDER", "rangefinder", HrotSourceGlyph.Crosshairs, 0xE65555FFu, 0, HrotViewSensor.Eye),
        ];
        d.Types =
        [
            new DeviceTypeData(641, [new DeviceElementData("ZOOM IN", HrotDeviceElementKind.Button, 0, "Add", 7, HrotDeviceWheelRole.Up), new DeviceElementData("SENSOR", HrotDeviceElementKind.Button, 2, "S", 83, HrotDeviceWheelRole.None)]),
            new DeviceTypeData(640, [new DeviceElementData("RANGE", HrotDeviceElementKind.Button, 0, "R", 82, HrotDeviceWheelRole.None)]),
        ];
        d.ListVersion++;
    }

    [Fact]
    public void The_seats_list_view_and_HUD_are_written_when_their_version_moves_never_in_a_steady_frame_and_the_view_is_disposed_and_the_HUD_emptied_with_the_eye()
    {
        uint domain = Watch.NewDomain();
        var station = new DeviceStation();
        using var lists = new Watch.Watch<D.DeviceList>(domain, "station-1", _ => "seat");
        using var views = new Watch.Watch<D.DeviceView>(domain, "station-1", _ => "seat");
        using var huds = new Watch.Watch<D.DeviceHud>(domain, "station-1", _ => "seat");
        using var rig = new Rig(domain, station: station);

        // the first frame: the seat says it has no device and no HUD (an empty list, an empty HUD) and no view
        Assert.True(Wait(rig, lists, w => w.Alive.ContainsKey("seat")));
        Assert.True(Wait(rig, huds, w => w.Alive.ContainsKey("seat")));
        Assert.Empty(lists.Alive["seat"].Devices);
        Assert.Equal((0, 0, 0), (huds.Alive["seat"].DeviceId, huds.Alive["seat"].Primitives.Count, huds.Alive["seat"].Buttons.Count));
        Assert.Empty(views.Alive);

        Fill(station.State);
        Assert.True(Wait(rig, lists, w => w.Alive["seat"].Devices.Count == 2));
        var list = lists.Alive["seat"];
        Assert.Equal((5001, 641L, "BINOCULARS", "binoculars", D.SourceGlyph.SourceGlyphBinoculars, 0x3EC6B0FFu, (byte)7, D.ViewSensor.ViewSensorNightVision),
            (list.Devices[0].DeviceId, list.Devices[0].TypeId, list.Devices[0].Label, list.Devices[0].Short, list.Devices[0].Glyph, list.Devices[0].ColourRgba, list.Devices[0].SensorMask, list.Devices[0].Mode));
        Assert.Equal((2, 2, 1), (list.Types.Count, list.Types[0].Elements.Count, list.Types[1].Elements.Count));
        var zoom = list.Types[0].Elements[0];
        Assert.Equal(("ZOOM IN", D.DeviceElementKind.DeviceElementKindButton, (byte)0, "Add", (ushort)7, D.DeviceWheelRole.DeviceWheelRoleUp), (zoom.Name, zoom.Kind, zoom.Index, zoom.Hotkey, zoom.HotkeyCode, zoom.Wheel));

        // the view: written, a steady frame writes nothing, the eye disposes it
        station.State.View = new DeviceViewData(5001, new HrotVec3(1, 2, 3), new HrotQuat(0, 0, 0.5, 0.5), 7.14f, HrotViewSensor.Thermal, 7f);
        station.State.HasView = true;
        station.State.ViewVersion++;
        Assert.True(Wait(rig, views, w => w.Alive.ContainsKey("seat")));
        var view = views.Alive["seat"];
        Assert.Equal((5001, 3.0, 7.14f, D.ViewSensor.ViewSensorThermal, 7f, 0.5f), (view.DeviceId, view.Position.Z, view.FovDeg, view.Sensor, view.Magnification, view.Orientation.W));
        int events = views.Events.Count;
        for (int i = 0; i < 20; i++)
        {
            rig.Step();
        }

        views.Pump();
        Assert.Equal(events, views.Events.Count);   // steady: 0 samples
        station.State.HasView = false;
        station.State.ViewVersion++;
        Assert.True(Wait(rig, views, w => !w.Alive.ContainsKey("seat")));   // disposed

        // the HUD: canvas primitives and the hit zones, written once per change
        station.State.HudDevice = 5002;
        station.State.HudPrimitives =
        [
            new GizmoPrimitiveData(GizmoPrimitiveShape.Text, [new HrotVec3(640, 600, 0)], 0xFFD700FFu, 24f, "452 m", GizmoPrimitiveSpace.ViewCanvas, TextAlign: GizmoPrimitiveAlign.Centre, TextStyle: GizmoPrimitiveTextStyle.HaloBold),
            new GizmoPrimitiveData(GizmoPrimitiveShape.Box, [new HrotVec3(60, 45, 0), new HrotVec3(50, 25, 0)], 0x090807FFu, 0f, string.Empty, GizmoPrimitiveSpace.ViewCanvas, FillRgba: 0x01020304u, Stroke: 2f),
        ];
        station.State.HudButtons = [new HudButtonData(HrotDeviceElementKind.Button, 3, 10, 20, 30, 40, HrotPanelButtonState.Disabled, 83)];
        station.State.HudVersion++;
        Assert.True(Wait(rig, huds, w => w.Alive["seat"].DeviceId == 5002));
        var hud = huds.Alive["seat"];
        Assert.Equal(2, hud.Primitives.Count);
        var t = hud.Primitives[0];
        Assert.Equal((D.GizmoShape.GizmoShapeText, D.GizmoSpace.GizmoSpaceViewCanvas, "452 m", 24f, D.GizmoTextAlign.GizmoTextAlignCentre, D.GizmoTextStyle.GizmoTextStyleHaloBold, 0xFFD700FFu, 600.0),
            (t.Shape, t.Space, t.Text, t.Width, t.TextAlign, t.TextStyle, t.ColourRgba, t.Points[0].Y));
        var box = hud.Primitives[1];
        Assert.Equal((D.GizmoShape.GizmoShapeBox, 0x01020304u, 2f, 25.0), (box.Shape, box.FillRgba, box.StrokeWidth, box.Points[1].Y));
        var b = Assert.Single(hud.Buttons);
        Assert.Equal((D.DeviceElementKind.DeviceElementKindButton, (byte)3, 10f, 20f, 30f, 40f, D.PanelButtonState.PanelButtonStateDisabled, (ushort)83), (b.Kind, b.Element, b.X, b.Y, b.W, b.H, b.State, b.Hotkey));
        events = huds.Events.Count;
        for (int i = 0; i < 20; i++)
        {
            rig.Step();
        }

        huds.Pump();
        Assert.Equal(events, huds.Events.Count);   // a steady HUD is not re-sent

        station.State.HudDevice = 0;
        station.State.HudPrimitives = [];
        station.State.HudButtons = [];
        station.State.HudVersion++;
        Assert.True(Wait(rig, huds, w => w.Alive["seat"].DeviceId == 0 && w.Alive["seat"].Primitives.Count == 0 && w.Alive["seat"].Buttons.Count == 0));   // the eye: an empty HUD
    }

    [Fact]
    public void Each_seat_writes_its_devices_on_its_own_partition_keyed_by_its_number()
    {
        uint domain = Watch.NewDomain();
        var a = new DeviceStation();
        var b = new DeviceStation();
        using var inSeat1 = new Watch.Watch<D.DeviceList>(domain, "station-1-1", _ => "seat");
        using var inSeat2 = new Watch.Watch<D.DeviceList>(domain, "station-1-2", _ => "seat");
        using var rig = new Rig(domain, seats: 2, stations: [a, b]);

        Fill(a.State);
        b.State.Devices = [new DeviceEntryData(6001, 640, "LASER RANGEFINDER", "rangefinder", HrotSourceGlyph.Crosshairs, 0xE65555FFu, 0, HrotViewSensor.Eye)];
        b.State.ListVersion++;
        Assert.True(Wait(rig, inSeat1, w => w.Alive.TryGetValue("seat", out var l) && l.Devices.Count == 2));
        Assert.True(Wait(rig, inSeat2, w => w.Alive.TryGetValue("seat", out var l) && l.Devices.Count == 1));
        Assert.Equal(6001, inSeat2.Alive["seat"].Devices[0].DeviceId);
        Assert.Equal(5001, inSeat1.Alive["seat"].Devices[0].DeviceId);
        Assert.Equal((1, 2), (inSeat1.Alive["seat"].Seat, inSeat2.Alive["seat"].Seat));   // the key is the seat number
        Assert.Equal(1, inSeat1.Alive.Count);   // seat 1's reader never saw seat 2's list
    }

    [Fact]
    public void A_laser_is_copied_field_for_field_a_change_is_a_new_sample_and_the_end_disposes_it()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.Laser>(domain, "station-1", l => l.EmitterId.ToString());
        using var rig = new Rig(domain);
        var sent = new HrotLaser(7001, new HrotVec3(1, 2, 3), new HrotVec3(0, 1, 0), 2, true, 0f, 0.2f, 0f, 9000f, 10000f,
        [
            new HrotLaserPoint(new HrotVec3(1, 102, 3), 100f, 0f, 0.1f, 0f),
            new HrotLaserPoint(new HrotVec3(1, 202, 3), 200f, 0f, 0.05f, 0f),
        ]);

        rig.Send(sent);
        Assert.True(watch.Until(w => w.Alive.ContainsKey("7001")));
        var l = watch.Alive["7001"];
        Assert.Equal((7001, 3.0, 1f, (byte)2, true, 0f, 0.2f, 0f, 9000f, 10000f, 2), (l.EmitterId, l.Origin.Z, l.Direction.Y, l.Band, l.Preview, l.BeamEye, l.BeamNight, l.BeamThermal, l.FadeLengthM, l.MaxRangeM, l.Points.Count));
        Assert.Equal((202.0, 200f, 0.05f), (l.Points[1].At.Y, l.Points[1].RangeM, l.Points[1].SpotNight));

        rig.Send(sent with { Preview = false, BeamNight = 0.3f });
        Assert.True(watch.Until(w => w.Alive["7001"].BeamNight == 0.3f && !w.Alive["7001"].Preview));
        rig.Send(new HrotLaserEnded(7001));
        Assert.True(watch.Until(w => !w.Alive.ContainsKey("7001")));
        rig.Send(new HrotLaserEnded(7001));   // never written twice, never a dispose of an instance not written
        rig.Send(new HrotLaserEnded(7999));
    }

    [Fact]
    public void The_gizmo_frame_hash_sees_the_canvas_fields()
    {
        GizmoPrimitiveData P(GizmoPrimitiveAlign align = GizmoPrimitiveAlign.Left, GizmoPrimitiveTextStyle style = GizmoPrimitiveTextStyle.Plain, float stroke = 0f) =>
            new(GizmoPrimitiveShape.Text, [new HrotVec3(1, 2, 0)], 1u, 12f, "x", GizmoPrimitiveSpace.ViewCanvas, TextAlign: align, TextStyle: style, Stroke: stroke);
        ulong Hash(GizmoPrimitiveData p) => DpsGizmoFrames.ContentHash(new GizmoLayerFrame("L", [p]), 1);
        var baseline = Hash(P());
        Assert.NotEqual(baseline, Hash(P(align: GizmoPrimitiveAlign.Centre)));
        Assert.NotEqual(baseline, Hash(P(style: GizmoPrimitiveTextStyle.Halo)));
        Assert.NotEqual(baseline, Hash(P(stroke: 1f)));
        Assert.Equal(baseline, Hash(P()));
    }
}

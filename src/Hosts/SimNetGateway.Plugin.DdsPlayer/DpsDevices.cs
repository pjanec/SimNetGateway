using SimNetGateway.Gateway.HrotDis;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// The simulated devices of ONE seat on its partition (DD-037, T-088): <c>DeviceList</c> (the devices its unit operates and each type's element table), <c>DeviceView</c> (the view through the bound device; disposed while the seat looks with the
/// naked eye) and <c>DeviceHud</c> (the bound device's canvas run and hit zones; empty while no device is bound). The host's seat says what changed by version (<see cref="SeatDevices"/>), so a steady frame writes nothing and builds nothing: a
/// part is written when its version moved, and the list and the HUD say themselves once at the start (an empty list, an empty HUD) so a client always finds the seat's state. Main thread only.
/// </summary>
internal sealed class DpsDevices
{
    private readonly int _seat;
    private readonly IPlayerStation? _station;
    private readonly DpsChannel<D.DeviceList> _list;
    private readonly DpsChannel<D.DeviceView> _view;
    private readonly DpsChannel<D.DeviceHud> _hud;
    private int _listVersion = -1;
    private int _viewVersion = -1;
    private int _hudVersion = -1;
    private bool _viewWritten;

    public DpsDevices(int seat, IPlayerStation? station, DpsChannel<D.DeviceList> list, DpsChannel<D.DeviceView> view, DpsChannel<D.DeviceHud> hud)
    {
        _seat = seat;
        _station = station;
        _list = list;
        _view = view;
        _hud = hud;
    }

    public void Pump()
    {
        if (_station?.Devices is not { } d)
        {
            return;
        }

        if (d.ListVersion != _listVersion)
        {
            _listVersion = d.ListVersion;
            _list.Send(new DpsItem<D.DeviceList>(ListOf(_seat, d)));
        }

        if (d.ViewVersion != _viewVersion)
        {
            _viewVersion = d.ViewVersion;
            if (d.HasView)
            {
                _viewWritten = true;
                _view.Send(new DpsItem<D.DeviceView>(ViewOf(_seat, d.View)));
            }
            else if (_viewWritten)
            {
                _viewWritten = false;
                _view.Send(new DpsItem<D.DeviceView>(new D.DeviceView { Seat = _seat }, true));
            }
        }

        if (d.HudVersion != _hudVersion)
        {
            _hudVersion = d.HudVersion;
            _hud.Send(new DpsItem<D.DeviceHud>(HudOf(_seat, d)));
        }
    }

    private static D.DeviceList ListOf(int seat, SeatDevices d)
    {
        var devices = new List<D.DeviceEntry>(d.Devices.Count);
        for (int i = 0; i < d.Devices.Count && i < 8; i++)
        {
            var e = d.Devices[i];
            devices.Add(new D.DeviceEntry
            {
                DeviceId = e.Id,
                TypeId = e.TypeId,
                Label = Cut(e.Label, 32),
                Short = Cut(e.Short, 24),
                Glyph = (D.SourceGlyph)(byte)e.Glyph,
                ColourRgba = e.ColourRgba,
                SensorMask = e.SensorMask,
                Mode = (D.ViewSensor)(byte)e.Mode,
            });
        }

        var types = new List<D.DeviceTypeElements>(d.Types.Count);
        for (int i = 0; i < d.Types.Count && i < 8; i++)
        {
            var t = d.Types[i];
            var elements = new List<D.DeviceElement>(t.Elements.Count);
            for (int k = 0; k < t.Elements.Count && k < 32; k++)
            {
                var e = t.Elements[k];
                elements.Add(new D.DeviceElement
                {
                    Name = Cut(e.Name, 32),
                    Kind = (D.DeviceElementKind)(byte)e.Kind,
                    Index = e.Index,
                    Hotkey = Cut(e.Hotkey, 16),
                    HotkeyCode = e.HotkeyCode,
                    Wheel = (D.DeviceWheelRole)(byte)e.Wheel,
                });
            }

            types.Add(new D.DeviceTypeElements { TypeId = t.TypeId, Elements = elements });
        }

        return new D.DeviceList { Seat = seat, Devices = devices, Types = types };
    }

    private static D.DeviceView ViewOf(int seat, in DeviceViewData v) => new()
    {
        Seat = seat,
        DeviceId = v.DeviceId,
        Position = new D.Vec3d { X = v.Position.X, Y = v.Position.Y, Z = v.Position.Z },
        Orientation = new D.Quat { X = (float)v.Orientation.X, Y = (float)v.Orientation.Y, Z = (float)v.Orientation.Z, W = (float)v.Orientation.W },
        FovDeg = v.FovDeg,
        Sensor = (D.ViewSensor)(byte)v.Sensor,
        Magnification = v.Magnification,
    };

    private static D.DeviceHud HudOf(int seat, SeatDevices d)
    {
        int n = Math.Min(d.HudPrimitives.Count, 512);
        var primitives = new List<D.GizmoPrimitive>(n);
        for (int i = 0; i < n; i++)
        {
            var p = d.HudPrimitives[i];
            var points = new List<D.Vec3d>(p.Points.Count);
            for (int k = 0; k < p.Points.Count && k < 64; k++)
            {
                points.Add(new D.Vec3d { X = p.Points[k].X, Y = p.Points[k].Y, Z = p.Points[k].Z });
            }

            primitives.Add(DpsGizmoFrames.ToPrimitive(in p, points));
        }

        var buttons = new List<D.HudButton>(d.HudButtons.Count);
        for (int i = 0; i < d.HudButtons.Count && i < 32; i++)
        {
            var b = d.HudButtons[i];
            buttons.Add(new D.HudButton
            {
                Kind = (D.DeviceElementKind)(byte)b.Kind,
                Element = b.Element,
                X = b.X,
                Y = b.Y,
                W = b.W,
                H = b.H,
                State = (D.PanelButtonState)(byte)b.State,
                Hotkey = b.Hotkey,
            });
        }

        return new D.DeviceHud { Seat = seat, DeviceId = d.HudDevice, Primitives = primitives, Buttons = buttons };
    }

    private static string Cut(string? s, int max) => s is null ? string.Empty : s.Length <= max ? s : s[..max];
}

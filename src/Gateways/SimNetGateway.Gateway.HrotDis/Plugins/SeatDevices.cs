using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.Gateway.HrotDis;

/// <summary>One input element of a device type (DD-037): HROT's descriptor entry. <see cref="HotkeyCode"/> is HROT's key number of <see cref="Hotkey"/> (0 = none or unknown).</summary>
public readonly record struct DeviceElementData(string Name, HrotDeviceElementKind Kind, byte Index, string Hotkey, ushort HotkeyCode, HrotDeviceWheelRole Wheel);

/// <summary>The elements one device type accepts (DD-037).</summary>
public sealed record DeviceTypeData(long TypeId, IReadOnlyList<DeviceElementData> Elements);

/// <summary>
/// One device a seat's unit operates (DD-037): its network id, its TKB type, HROT's label, short name, glyph and colour (0xRRGGBBAA) of the view source, the sensors it can show as a bit mask
/// (bit <c>1 &lt;&lt; (byte)HrotViewSensor</c>; 0 = the eye only) and the sensor it shows now.
/// </summary>
public readonly record struct DeviceEntryData(int Id, long TypeId, string Label, string Short, HrotSourceGlyph Glyph, uint ColourRgba, byte SensorMask, HrotViewSensor Mode);

/// <summary>The view through the bound device (DD-037): its world pose, vertical field of view (degrees, 0 = no optic), sensor and magnification.</summary>
public readonly record struct DeviceViewData(int DeviceId, HrotVec3 Position, HrotQuat Orientation, float FovDeg, HrotViewSensor Sensor, float Magnification);

/// <summary>One hit zone of the bound device's HUD (DD-037): HROT's <c>PanelButton</c> in canvas pixels.</summary>
public readonly record struct HudButtonData(HrotDeviceElementKind Kind, byte Element, float X, float Y, float W, float H, HrotPanelButtonState State, ushort Hotkey);

/// <summary>
/// What a seat shows of its simulated devices (DD-037), filled by the host once per frame and read by a plugin: the devices its unit operates, the view through the bound one and its HUD. Every part has a version that grows
/// when it changes (the part a plugin writes on change only); the lists are REUSED, so a plugin reads them in the same frame. Main thread only.
/// </summary>
public sealed class SeatDevices
{
    /// <summary>The devices of the seat, network id ascending.</summary>
    public IReadOnlyList<DeviceEntryData> Devices { get; set; } = Array.Empty<DeviceEntryData>();

    /// <summary>The element table of each type in <see cref="Devices"/>.</summary>
    public IReadOnlyList<DeviceTypeData> Types { get; set; } = Array.Empty<DeviceTypeData>();

    /// <summary>Grows when <see cref="Devices"/> or <see cref="Types"/> changed (a device joined or left, a mode changed).</summary>
    public int ListVersion { get; set; }

    /// <summary>Whether the seat looks through a device now.</summary>
    public bool HasView { get; set; }

    public DeviceViewData View { get; set; }

    /// <summary>Grows when <see cref="HasView"/> or <see cref="View"/> changed beyond the threshold (or the heartbeat is due).</summary>
    public int ViewVersion { get; set; }

    /// <summary>The device the HUD is of (0 = none: the lists are empty).</summary>
    public int HudDevice { get; set; }

    /// <summary>The HUD's primitives in canvas space (at most 512).</summary>
    public IReadOnlyList<GizmoPrimitiveData> HudPrimitives { get; set; } = Array.Empty<GizmoPrimitiveData>();

    /// <summary>The HUD's hit zones, topmost last (at most 32).</summary>
    public IReadOnlyList<HudButtonData> HudButtons { get; set; } = Array.Empty<HudButtonData>();

    /// <summary>Grows when the bound device or its HUD run changed.</summary>
    public int HudVersion { get; set; }
}

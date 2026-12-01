using Fdp.Core;
using Fdp.Toolkit.Behavior.Devices;
using Fdp.Toolkit.Tkb.Domain;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-037 (T-088, V-4, V-5): the remote client's virtual panel of ONE seat, an <see cref="IDevicePanelIo"/> of source <see cref="DeviceInputSource.Virtual"/> that writes the operated devices through HROT's one
/// <see cref="DeviceInputEncoder"/> exactly as HROT's own station does (<c>VirtualPanelAdapter</c>): a press of an element goes through <c>DevicePanelClick.Press</c> (a button pressed, a switch stepped from the position the DEVICE holds now),
/// the same bytes a click, a hotkey, a replica's button or a scenario's <c>press</c> make. The client sends element press COUNTERS, not events, so the adapter keeps the last count it applied per (device, kind, element) and presses the
/// DIFFERENCE: a repeated frame presses nothing, a frame that skipped counts presses them all (latest-wins safe, DD-029's rule). Counters are assumed to start at 0 (an element never seen is based at 0, so its first press counts); a
/// world boundary or a leaving player <see cref="Forget"/>s them. A press on a device the seat does not operate is ignored (its counter is still taken). Main thread only; 0 B for a steady frame.
/// </summary>
internal sealed class RemotePanelAdapter : IDevicePanelIo
{
    private const int MaxCounters = 64;

    private struct Counter
    {
        public int Device;
        public HrotDeviceElementKind Kind;
        public byte Element;
        public byte Last;
        public bool Used;
    }

    private readonly Counter[] _counters = new Counter[MaxCounters];
    private int _next;

    public RemotePanelAdapter(int maxDevices = 8) => Encoder = new DeviceInputEncoder(DeviceInputSource.Virtual, maxDevices);

    /// <inheritdoc />
    public DeviceInputSource Source => DeviceInputSource.Virtual;

    /// <inheritdoc />
    public DeviceInputEncoder Encoder { get; }

    /// <summary>Presses applied to a device (tests, diagnostics).</summary>
    public long Pressed { get; private set; }

    /// <summary>Forgets every counter (a world boundary, the player left): the client's counters start again at 0.</summary>
    public void Forget() => Array.Clear(_counters);

    /// <summary>
    /// Stages the presses of one control frame for <paramref name="devices"/> (the devices the seat operates now; a device is found by its network id). Each press whose counter moved presses its element once per count of the difference.
    /// </summary>
    public void Apply(EntityRepository world, ReadOnlySpan<Entity> devices, IReadOnlyList<DevicePress>? presses)
    {
        if (presses is null)
        {
            return;
        }

        for (int i = 0; i < presses.Count; i++)
        {
            var press = presses[i];
            int diff = Difference(in press);
            if (diff <= 0)
            {
                continue;
            }

            for (int d = 0; d < devices.Length; d++)
            {
                if (OperatedDevices.NetIdOf(world, devices[d]) != press.DeviceId)
                {
                    continue;
                }

                var device = devices[d];
                var type = DeviceTypes.Of(world, device);
                var kind = PivotKind(press.Kind);
                for (int k = 0; k < diff; k++)
                {
                    DevicePanelClick.Press(world, Encoder, device, type, kind, press.Element);
                }

                Pressed += diff;
                break;
            }
        }
    }

    /// <summary>The counter of the press against the last applied (0 = unchanged); the table keeps the new count.</summary>
    private int Difference(in DevicePress press)
    {
        for (int i = 0; i < MaxCounters; i++)
        {
            ref var c = ref _counters[i];
            if (c.Used && c.Device == press.DeviceId && c.Kind == press.Kind && c.Element == press.Element)
            {
                int diff = (byte)(press.PressCount - c.Last);
                c.Last = press.PressCount;
                return diff;
            }
        }

        // an element never seen: based at 0, so the first press counts; the oldest entry goes when the table is full
        int at = -1;
        for (int i = 0; i < MaxCounters; i++)
        {
            if (!_counters[i].Used)
            {
                at = i;
                break;
            }
        }

        if (at < 0)
        {
            at = _next++ % MaxCounters;
        }

        _counters[at] = new Counter { Device = press.DeviceId, Kind = press.Kind, Element = press.Element, Last = press.PressCount, Used = true };
        return press.PressCount;
    }

    private static DeviceElementKind PivotKind(HrotDeviceElementKind kind) => HrotEnum<DeviceElementKind>.Of(kind);
}

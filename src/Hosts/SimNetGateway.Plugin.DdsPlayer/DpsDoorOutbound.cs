using SimNetGateway.Engine;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Writes <see cref="D.DoorState"/> (DD-041, T-096): one state instance per terrain door that left its initial state, keyed by the terrain's door key, written once on the world partition when the host sends a change (the host decides what changed; this module
/// only maps and writes). A door is never disposed while the world lives; the world boundary ends the instances with the transport's writers. One instance per gateway runtime.
/// </summary>
public sealed class DpsDoorOutbound : IGatewayModule
{
    /// <summary>The bound of <see cref="D.DoorState.Key"/>.</summary>
    public const int MaxKey = 96;

    private readonly DpsPorts _ports;

    internal DpsDoorOutbound(DpsPorts ports) => _ports = ports;

    public string Name => nameof(DpsDoorOutbound);

    public void Register(ModuleSetup setup) => setup.OnMessage<HrotDoorState>(OnDoor);

    private void OnDoor(in HrotDoorState m, IngressContext ctx)
    {
        string key = m.Key ?? string.Empty;
        if (key.Length == 0)
        {
            return;   // a door without a key cannot be addressed
        }

        _ports.DoorState.Send(new DpsItem<D.DoorState>(new D.DoorState
        {
            Key = key.Length > MaxKey ? key[..MaxKey] : key,
            State = (D.DoorStateKind)(byte)m.State,
            SimTime = m.SimTime,
        }));
    }
}

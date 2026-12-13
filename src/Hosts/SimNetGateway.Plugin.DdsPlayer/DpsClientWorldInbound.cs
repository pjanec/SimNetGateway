using System.Collections.Concurrent;
using CycloneDDS.Runtime;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Reads <c>ClientWorld</c> (DD-022 3g) into the host service's table: the newest sample of each client; a client whose writer's liveliness is lost, or whose instance goes away,
/// is dropped. The listener only records; the table is touched in <see cref="Pump"/> on the host's main thread.
/// </summary>
internal sealed class DpsClientWorldInbound : IDisposable
{
    private readonly record struct Liveliness(long Handle, int AliveChange, int NotAliveChange);

    private readonly DdsReader<D.ClientWorld> _reader;
    private readonly DpsClientWorlds _worlds;
    private readonly ConcurrentQueue<Liveliness> _liveliness = new();
    private readonly int _seat;
    private readonly Action<string>? _log;
    private readonly long _createdMs = Environment.TickCount64;
    private long _checkedMs;

    /// <summary>A new reader needs this long to discover the writers that already exist before its live count means anything (T-097).</summary>
    internal const long DiscoveryGraceMs = 5000;

    /// <summary>How often the live count is compared with the table.</summary>
    internal const long CheckEveryMs = 500;

    public DpsClientWorldInbound(DdsParticipant participant, DpsSettings settings, DpsClientWorlds worlds, int seat = 0, Action<string>? log = null)
    {
        _worlds = worlds;
        _seat = seat;
        _log = log;
        var options = new DdsReaderOptions { LivelinessLeaseDuration = TimeSpan.FromSeconds(settings.LeaseSeconds) };
        _reader = new DdsReader<D.ClientWorld>(participant, null, options, null);
        _reader.LivelinessChanged += (_, st) => _liveliness.Enqueue(new Liveliness(st.LastPublicationHandle, st.AliveCountChange, st.NotAliveCountChange));
    }

    public void Pump()
    {
        using (var loan = _reader.Take(64))
        {
            foreach (var sample in loan)
            {
                if (!sample.IsValid)
                {
                    // a disposed instance carries only its key
                    if (sample.Info.InstanceState != DdsInstanceState.Alive && sample.Data.ClientId != 0)
                    {
                        _worlds.Remove(sample.Data.ClientId);
                    }

                    continue;
                }

                if (sample.Info.InstanceState == DdsInstanceState.Alive)
                {
                    _worlds.Update(sample.Data, sample.Info.PublicationHandle, _seat);
                }
                else
                {
                    _worlds.Remove(sample.Data.ClientId);
                }
            }
        }

        while (_liveliness.TryDequeue(out var e))
        {
            if (e.NotAliveChange > 0 || e.AliveChange < 0)
            {
                _worlds.WriterLost(e.Handle);
            }
        }

        Reconcile();
    }

    /// <summary>
    /// T-097: a lost liveliness event (the client died while no reader existed, or the event never arrived) must not leave a client in the table for ever. The reader's CURRENT live writer count is a state, never lost:
    /// once the reader has had <see cref="DiscoveryGraceMs"/> to discover, a seat that holds more clients than live writers sheds the surplus (<see cref="DpsClientWorlds.Reconcile"/>).
    /// </summary>
    private void Reconcile()
    {
        long now = Environment.TickCount64;
        if (now - _createdMs < DiscoveryGraceMs || now - _checkedMs < CheckEveryMs)
        {
            return;
        }

        _checkedMs = now;
        int alive = (int)_reader.LivelinessChangedStatus.AliveCount;
        foreach (ulong id in _worlds.Reconcile(_seat, alive))
        {
            _log?.Invoke($"[dps] client {id} dropped from the world-readiness table: seat {_seat} sees {alive} live ClientWorld writer(s) (its writer is gone; a lost liveliness event)");
        }
    }

    public void Dispose() => _reader.Dispose();
}

using System.Numerics;
using Fdp.Core;
using Fdp.Toolkit.Perception.Signatures;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-038 (T-089, V-3): the sun's heating over a UTC day for each weather area, HROT's <c>DayForcing.Of(utc, lat, lon, 1)</c> at cloud cut 1 (the client scales it by the cut of the area's cover above). Sent once per simulation day
/// and area (the scenario's UTC date, the area's latitude and longitude are its key), again after a world boundary, and withdrawn once when the area is gone. A steady gather computes nothing but the date. Main thread only.
/// </summary>
internal sealed class ThermalForcingGather
{
    private readonly record struct Key(int Day, double Lat, double Lon);

    private sealed class Book
    {
        public Key Sent;
        public bool Seen;
    }

    private static readonly Func<int, HrotThermalForcingEnded> Ended = id => new HrotThermalForcingEnded(id);
    private readonly Dictionary<int, Book> _book = new();
    private readonly List<int> _gone = new();

    /// <summary>How many forcings were sent (the tests and the counters).</summary>
    public int SentCount { get; private set; }

    public void Clear() => _book.Clear();

    public void Begin()
    {
        foreach (var b in _book.Values)
        {
            b.Seen = false;
        }
    }

    /// <summary>The area <paramref name="id"/> exists at (<paramref name="lat"/>, <paramref name="lon"/>) on the UTC day of <paramref name="utc"/>.</summary>
    public void Consider(InMemoryInbound inbound, int id, DateTime utc, double lat, double lon)
    {
        var key = new Key((int)(utc.Date.Ticks / TimeSpan.TicksPerDay), lat, lon);
        if (_book.TryGetValue(id, out var book))
        {
            book.Seen = true;
            if (book.Sent.Equals(key))
            {
                return;
            }

            book.Sent = key;
        }
        else
        {
            _book[id] = new Book { Sent = key, Seen = true };
        }

        var f = ThermalScene.DayForcing.Of(utc, lat, lon, 1f);
        inbound.Enqueue(new HrotThermalForcing(id, key.Day, lat, lon, f.MeanWm2, f.AmpWm2, f.PeakSolarHour, f.SolarOffsetHours, f.DniWm2));
        SentCount++;
    }

    /// <summary>The areas not considered since <see cref="Begin"/> are gone: their forcing is withdrawn once.</summary>
    public void End(InMemoryInbound inbound)
    {
        _gone.Clear();
        foreach (var (id, b) in _book)
        {
            if (!b.Seen)
            {
                _gone.Add(id);
            }
        }

        foreach (int id in _gone)
        {
            _book.Remove(id);
            inbound.Enqueue(Ended(id));
        }
    }
}

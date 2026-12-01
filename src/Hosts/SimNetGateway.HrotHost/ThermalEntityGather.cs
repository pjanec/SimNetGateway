using Fdp.Core;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Combat.Components;
using Fdp.Toolkit.Perception.Sensors;
using Fdp.Toolkit.Perception.Signatures;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-038 (T-089, R-161): what an entity's heat depends on, never a temperature. Per entity with a <c>ThermalState</c>: its TYPE's parameters once (<see cref="HrotThermalType"/>, again only if they change) and its heat DRIVERS
/// (<see cref="HrotHeatDrivers"/>) only when they change. The drivers are what HROT itself replicates and computes the heat from, gathered by HROT's own <c>UnitThermalDrivers.Of</c> (the <c>HeatSource</c> state and its two times, the
/// time of death of a dead BODY - one rule, never a copy) plus the barrel records: each mount's last shot (<c>WeaponAmmo</c>: the heat just after it, when, the cooling) of the unit's own mounts and of the station weapons it carries (the
/// records <c>ThermalDriversOps.StationBarrelHeat</c> reads), up to four. HROT writes a mount's record on EVERY shot, so a unit sends a sample per shot (R-163: plain change detection like every other driver; cooling alone changes nothing and sends nothing). A parked unit sends
/// nothing; a steady gather allocates nothing (the inputs are value-equal structs, a book is made when an entity is first seen). Fire is not here: HROT's fire is a <c>FireState</c>, which <c>FireSpots</c> already carries with each spot's
/// start, length and intensity. A unit gone (or without a thermal state) is ended once. Main thread only.
/// </summary>
internal sealed class ThermalEntityGather
{
    private readonly record struct Slot(float Heat, double LastShotAt, float Cool)
    {
        public static Slot None => new(0f, double.NegativeInfinity, 0f);
    }

    private readonly record struct Slots(Slot S0, Slot S1, Slot S2, Slot S3)
    {
        public static Slots None => new(Slot.None, Slot.None, Slot.None, Slot.None);

    }

    private readonly record struct Source(HeatSourceState State, double Since, double MotionSince, double DiedAt);

    private readonly record struct TypeRec(bool HasPowerPlant, float Idle, float Running, float Warm, float Cool, float Reference, byte HotEnd, byte PowerClass);

    private sealed class Book
    {
        public bool HasSent;
        public Source Sent;
        public Slots SentSlots = Slots.None;
        public bool Seen;
    }

    private static readonly Func<int, HrotHeatDriversEnded> Ended = id => new HrotHeatDriversEnded(id);
    private readonly Dictionary<int, Book> _book = new();
    private readonly Dictionary<long, TypeRec> _types = new();
    private readonly List<int> _gone = new();
    private readonly Slot[] _candidates = new Slot[64];
    private int _count;

    /// <summary>How many <see cref="HrotHeatDrivers"/> were sent, for the tests and the counters.</summary>
    public int SentCount { get; private set; }

    /// <summary>How many <see cref="HrotThermalType"/> were sent.</summary>
    public int TypesSent { get; private set; }

    public void Clear()
    {
        _book.Clear();
        _types.Clear();
    }

    public void Begin()
    {
        foreach (var b in _book.Values)
        {
            b.Seen = false;
        }
    }

    /// <summary>Gathers one entity (the adapter's loop calls it for every published entity); <paramref name="simTime"/> is the simulation time in seconds.</summary>
    public void Gather(EntityRepository world, Entity e, int id, long tkbType, double simTime, InMemoryInbound inbound)
    {
        if (!world.IsComponentTypeRegistered<ThermalState>() || !world.HasComponent<ThermalState>(e))
        {
            return;
        }

        ref readonly var ts = ref world.GetComponentRO<ThermalState>(e);
        var type = new TypeRec(ts.HasPowerPlant, ts.IdleHeat, ts.RunningHeat, ts.RunningHeatPerSecond, ts.CooldownPerSecond, ts.ReferenceSpeed, ts.HotEnd, ts.PowerClass);
        if (!_types.TryGetValue(tkbType, out var known) || known != type)
        {
            _types[tkbType] = type;
            inbound.Enqueue(new HrotThermalType(tkbType, type.HasPowerPlant, type.Idle, type.Running, type.Warm, type.Cool, type.Reference,
                PivotEnum<HrotHeatMarkEnd>.Of((HeatMarkEnd)type.HotEnd), PivotEnum<HrotHeatPowerClass>.Of((ThermalPowerClass)type.PowerClass)));
            TypesSent++;
        }

        var d = UnitThermalDrivers.Of(world, e, in ts, simTime, sources: true, fires: false);
        var src = d.HasSource ? new Source(d.Source.State, d.Source.Since.Seconds, d.Source.MotionSince.Seconds, d.DiedAt) : new Source(HeatSourceState.None, 0.0, 0.0, double.NaN);
        var current = Barrels(world, e);

        if (!_book.TryGetValue(id, out var book))
        {
            _book[id] = book = new Book();
        }

        book.Seen = true;
        bool send = !book.HasSent || book.Sent != src || current != book.SentSlots;
        if (!send)
        {
            return;
        }

        book.HasSent = true;
        book.Sent = src;
        book.SentSlots = current;
        var f = current;
        inbound.Enqueue(new HrotHeatDrivers(id, PivotEnum<HrotHeatSource>.Of(src.State), src.Since, src.MotionSince, src.DiedAt, M(f.S0), M(f.S1), M(f.S2), M(f.S3)));
        SentCount++;
    }

    /// <summary>The entities not gathered since <see cref="Begin"/> are gone (or lost their thermal state): ended once.</summary>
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

    private static HrotHeatMount M(Slot s) => new(s.Heat, s.LastShotAt, s.Cool);

    /// <summary>The barrel records of the unit: its own mounts that fired, then those of the station weapons it carries (the passengers' own <c>WeaponAmmo</c>, as <c>StationBarrelHeat</c> walks them); the four hottest after their last shot when more.</summary>
    private Slots Barrels(EntityRepository world, Entity e)
    {
        _count = 0;
        if (world.IsComponentTypeRegistered<WeaponAmmo>())
        {
            if (world.HasComponent<WeaponAmmo>(e))
            {
                AddMounts(in world.GetComponentRO<WeaponAmmo>(e));
            }

            if (world.IsComponentTypeRegistered<PassengerBuffer>() && world.HasComponent<PassengerBuffer>(e))
            {
                ref readonly var list = ref world.GetComponentRO<PassengerBuffer>(e);
                for (int i = 0; i < PassengerBuffer.Capacity; i++)
                {
                    var item = list.Passengers[i];
                    if (item.IsNull || item == e || !world.IsAlive(item) || !world.HasComponent<WeaponAmmo>(item))
                    {
                        continue;
                    }

                    AddMounts(in world.GetComponentRO<WeaponAmmo>(item));
                }
            }
        }

        if (_count > 4)
        {
            // keep the four with the most heat after their last shot (a fixed choice between shots: the records do not change while a barrel cools)
            for (int i = 0; i < 4; i++)
            {
                int best = i;
                for (int j = i + 1; j < _count; j++)
                {
                    if (_candidates[j].Heat > _candidates[best].Heat || (_candidates[j].Heat == _candidates[best].Heat && _candidates[j].LastShotAt > _candidates[best].LastShotAt))
                    {
                        best = j;
                    }
                }

                (_candidates[i], _candidates[best]) = (_candidates[best], _candidates[i]);
            }

            _count = 4;
        }

        return new Slots(At(0), At(1), At(2), At(3));
    }

    private Slot At(int i) => i < _count ? _candidates[i] : Slot.None;

    private void AddMounts(in WeaponAmmo a)
    {
        for (int m = 0; m < a.Count && m < WeaponAmmo.MaxMounts && _count < _candidates.Length; m++)
        {
            var (heat, last, cool) = m switch
            {
                0 => (a.HeatAtLastShot0, a.LastShotAt0, a.CoolPerSecond0),
                1 => (a.HeatAtLastShot1, a.LastShotAt1, a.CoolPerSecond1),
                2 => (a.HeatAtLastShot2, a.LastShotAt2, a.CoolPerSecond2),
                _ => (a.HeatAtLastShot3, a.LastShotAt3, a.CoolPerSecond3),
            };
            if (heat > 0f && double.IsFinite(last) && float.IsFinite(cool))
            {
                _candidates[_count++] = new Slot(heat, last, cool);   // a barrel that never fired (or has no model) is cold for ever: HROT's rule reads 0
            }
        }
    }
}

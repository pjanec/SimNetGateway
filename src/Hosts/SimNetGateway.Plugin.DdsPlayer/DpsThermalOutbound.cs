using SimNetGateway.Engine;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// Maps the thermal view's messages (DD-038, T-089) to their topics: <c>ThermalModel</c> (once per session; a keyless state, written again after a world boundary), <c>ThermalType</c> (per entity type, once), <c>ThermalForcing</c> (per weather
/// area, once per simulation day, disposed with the area) and <c>HeatDrivers</c> (per entity, only when HROT's drivers change, disposed with the entity). Every field is copied; the host decided WHEN. The mapping is
/// <c>internal static</c> so a conformance test can build the wire data a client reads from the gather's messages. One instance per gateway runtime.
/// </summary>
public sealed class DpsThermalOutbound : IGatewayModule
{
    private readonly DpsPorts _ports;
    private readonly HashSet<int> _forcing = new();
    private readonly HashSet<int> _drivers = new();

    internal DpsThermalOutbound(DpsPorts ports) => _ports = ports;

    public string Name => nameof(DpsThermalOutbound);

    public void Register(ModuleSetup setup)
    {
        setup.OnMessage<HrotThermalModel>(OnModel);
        setup.OnMessage<HrotThermalType>(OnType);
        setup.OnMessage<HrotThermalForcing>(OnForcing);
        setup.OnMessage<HrotThermalForcingEnded>(OnForcingEnded);
        setup.OnMessage<HrotHeatDrivers>(OnDrivers);
        setup.OnMessage<HrotHeatDriversEnded>(OnDriversEnded);
    }

    private void OnModel(in HrotThermalModel m, IngressContext ctx) => _ports.ThermalModel.Send(new DpsItem<D.ThermalModel>(Map(in m)));

    private void OnType(in HrotThermalType m, IngressContext ctx) => _ports.ThermalType.Send(new DpsItem<D.ThermalType>(Map(in m)));

    private void OnForcing(in HrotThermalForcing m, IngressContext ctx)
    {
        _forcing.Add(m.Id);
        _ports.ThermalForcing.Send(new DpsItem<D.ThermalForcing>(Map(in m)));
    }

    private void OnForcingEnded(in HrotThermalForcingEnded m, IngressContext ctx)
    {
        if (_forcing.Remove(m.Id))
        {
            _ports.ThermalForcing.Send(new DpsItem<D.ThermalForcing>(new D.ThermalForcing { Id = m.Id }, true));
        }
    }

    private void OnDrivers(in HrotHeatDrivers m, IngressContext ctx)
    {
        _drivers.Add(m.Id);
        _ports.HeatDrivers.Send(new DpsItem<D.HeatDrivers>(Map(in m)));
    }

    private void OnDriversEnded(in HrotHeatDriversEnded m, IngressContext ctx)
    {
        if (_drivers.Remove(m.Id))
        {
            _ports.HeatDrivers.Send(new DpsItem<D.HeatDrivers>(new D.HeatDrivers { EntityId = m.Id }, true));
        }
    }

    /// <summary>The topic sample of the thermal model: the constants by name, the class table and the two name maps (bounded by the topic).</summary>
    internal static D.ThermalModel Map(in HrotThermalModel m)
    {
        var k = m.Constants;
        var classes = new List<D.ThermalClass>(Math.Min(m.Classes.Count, 16));
        for (int i = 0; i < m.Classes.Count && i < 16; i++)
        {
            var c = m.Classes[i];
            classes.Add(new D.ThermalClass { Id = c.Id, Name = Truncate(c.Name, 24), Absorption = c.Absorption, InertiaHours = c.InertiaHours, Emissivity = c.Emissivity, Pin = c.Pin });
        }

        return new D.ThermalModel
        {
            ModelVersion = Truncate(m.ModelVersion, 32),
            SunGainKPerWm2 = k.SunGainKPerWm2,
            NightCoolK = k.NightCoolK,
            NightPinShare = k.NightPinShare,
            WindDamping = k.WindDamping,
            RainFactor = k.RainFactor,
            AirAmplitudeMinK = k.AirAmplitudeMinK,
            AirAmplitudeClearExtraK = k.AirAmplitudeClearExtraK,
            AirPeakHour = k.AirPeakHour,
            NightBase = k.NightBase,
            NightPerSinElevation = k.NightPerSinElevation,
            CoolBase = k.CoolBase,
            CoolLagShare = k.CoolLagShare,
            SnowMaxC = k.SnowMaxC,
            MaxOctas = k.MaxOctas,
            CloudCutDepth = k.CloudCutDepth,
            CloudCutExponent = k.CloudCutExponent,
            SkyClearDropK = k.SkyClearDropK,
            SkyOvercastDropK = k.SkyOvercastDropK,
            ClothingC = k.ClothingC,
            BodyRiseK = k.BodyRiseK,
            EngineRiseK = k.EngineRiseK,
            BarrelRiseK = k.BarrelRiseK,
            FireC = k.FireC,
            CoreC = k.CoreC,
            CorpseCoolPerSecond = k.CorpseCoolPerSecond,
            FallbackReferenceSpeed = k.FallbackReferenceSpeed,
            FallbackWarmRate = k.FallbackWarmRate,
            FallbackCoolRate = k.FallbackCoolRate,
            MoveOffSpeed = k.MoveOffSpeed,
            GroundWarmUpSeconds = k.GroundWarmUpSeconds,
            MarkRateNumerator = k.MarkRateNumerator,
            MarkWindRateShare = k.MarkWindRateShare,
            MarkPrecipRateFactor = k.MarkPrecipRateFactor,
            ColdAfterCarSeconds = k.ColdAfterCarSeconds,
            ColdAfterTruckSeconds = k.ColdAfterTruckSeconds,
            ColdAfterDefaultSeconds = k.ColdAfterDefaultSeconds,
            StandMarkK = k.StandMarkK,
            BurnedMarkK = k.BurnedMarkK,
            ImprintMarkK = k.ImprintMarkK,
            StandCoolShare = k.StandCoolShare,
            CloudRiseK = k.CloudRiseK,
            DecalRiseK = k.DecalRiseK,
            SmokeRiseK = k.SmokeRiseK,
            DustRiseK = k.DustRiseK,
            FlareTrailRiseK = k.FlareTrailRiseK,
            SootRiseK = k.SootRiseK,
            UnownedBodyRiseK = k.UnownedBodyRiseK,
            GearRiseK = k.GearRiseK,
            ExposedSkinC = k.ExposedSkinC,
            Extensions = k.Extensions,
            Classes = classes,
            Materials = Names(m.Materials, 64),
            Surfaces = Names(m.Surfaces, 16),
        };
    }

    internal static D.ThermalType Map(in HrotThermalType m) => new()
    {
        TypeId = m.TypeId,
        HasPowerPlant = m.HasPowerPlant,
        IdleHeat = m.IdleHeat,
        RunningHeat = m.RunningHeat,
        WarmRatePerSecond = m.WarmRatePerSecond,
        CoolRatePerSecond = m.CoolRatePerSecond,
        ReferenceSpeed = m.ReferenceSpeed,
        HotEnd = (D.HeatMarkEnd)(byte)m.HotEnd,
        PowerClass = (D.HeatPowerClass)(byte)m.PowerClass,
    };

    internal static D.ThermalForcing Map(in HrotThermalForcing m) => new()
    {
        Id = m.Id,
        DayNumber = m.DayNumber,
        LatitudeDeg = m.LatitudeDeg,
        LongitudeDeg = m.LongitudeDeg,
        MeanWm2 = m.MeanWm2,
        AmpWm2 = m.AmpWm2,
        PeakSolarHour = m.PeakSolarHour,
        SolarOffsetHours = m.SolarOffsetHours,
        DniWm2 = m.DniWm2,
    };

    internal static D.HeatDrivers Map(in HrotHeatDrivers m) => new()
    {
        EntityId = m.Id,
        SourceState = (D.HeatSourceKind)(byte)m.State,
        Since = m.Since,
        MotionSince = m.MotionSince,
        DiedAt = m.DiedAt,
        Mount0 = Mount(m.Mount0),
        Mount1 = Mount(m.Mount1),
        Mount2 = Mount(m.Mount2),
        Mount3 = Mount(m.Mount3),
    };

    private static D.HeatMount Mount(HrotHeatMount m) => new() { HeatAtLastShot = m.HeatAtLastShot, LastShotAt = m.LastShotAt, CoolPerSecond = m.CoolPerSecond };

    private static List<D.ThermalNameClass> Names(IReadOnlyList<HrotThermalNameClass> names, int bound)
    {
        var list = new List<D.ThermalNameClass>(Math.Min(names.Count, bound));
        for (int i = 0; i < names.Count && i < bound; i++)
        {
            list.Add(new D.ThermalNameClass { Name = Truncate(names[i].Name, 32), ClassId = names[i].ClassId });
        }

        return list;
    }

    private static string Truncate(string? s, int max) => s is null ? string.Empty : s.Length > max ? s[..max] : s;
}

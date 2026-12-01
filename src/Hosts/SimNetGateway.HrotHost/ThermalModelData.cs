using Fdp.Core;
using Fdp.Toolkit.Perception.Signatures;
using Fdp.Toolkit.Terrain;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-038 (T-089): THE thermal model as data, once per session. The model is a versioned contract (<see cref="Version"/>): every number of HROT's formulas (<c>ThermalScene</c>, <c>ThermalDriversOps</c>, <c>GroundHeatMarkRules</c>) is
/// sent by NAME, so the client runs the producer's temperature model and HROT can retune a number without a client change; a new formula is a new version. The values are HROT's own constants where HROT has them
/// (<c>ThermalScene.SunGainKPerWm2</c>, the class arrays, <c>ThermalDriversOps.CorpseCoolPerSecond</c>, ...); the few that are literals inside HROT's formulas (the air's 2 / 4 K amplitude and 14.5 h peak, the twilight clamp, the cooling's
/// 0.5 + 0.5a, the cloud cut's 0.75 and 3.4, the sky's 25 / 3 K, <c>SourceHeat</c>'s 5 m/s / 0.05 / 0.02 fallbacks, the mark's 3 / 0.1 / 2) are stated once in <see cref="Literals"/> with the HROT line they come from, and the conformance vectors
/// (generated from HROT's own functions, reproduced from the wire data alone) fail when one of them is wrong. The class table and the maps from the session's materials and ground surfaces to classes are HROT's
/// (<c>ThermalScene.Absorption</c> ..., <c>TerrainMaterial.ThermalClass</c>, <c>ThermalScene.SurfaceClass</c>). Sent at the start, after a world boundary and when the material library changes. Main thread only.
/// </summary>
internal sealed class ThermalModelData
{
    /// <summary>The model's version: the formulas of the client guide's Thermal section.</summary>
    public const string Version = "hrot-thermal/1";

    /// <summary>T-090 (DD-038 section 9): the extension bits of <c>ThermalModel.Extensions</c>, appended to model v1 so a v1 client that knows neither keeps drawing: running gear (<c>ThermalScene.Unit.GearC</c>), exposed skin (<c>SkinC</c>).</summary>
    public const uint ExtensionRunningGear = 1u, ExtensionExposedSkin = 2u;

    /// <summary>The ground surfaces the map names, in the order sent; <c>road</c> is asphalt (HROT's <c>ThermalBackground</c> maps its road class so, with no library entry).</summary>
    private static readonly string[] SurfaceNames = ["ground", "open", "scrub", "forest", "water"];

    /// <summary>Literals of HROT's formulas, with where they live (Fdp.Toolkits/Perception/Signatures/ThermalScene.cs unless said otherwise).</summary>
    internal static class Literals
    {
        public const float AirAmplitudeMinK = 2f, AirAmplitudeClearExtraK = 4f;   // ClassTemperatures: amp = 2 + 4 (1 - cover); Weather/WeatherField.cs At: the same
        public const float AirPeakHour = 14.5f;                                    // ClassTemperatures: cos(w (h - 14.5) - phi); WeatherField.At DiurnalPhase
        public const float NightBase = 0.5f, NightPerSinElevation = 8f;            // ClassTemperatures: night = clamp(0.5 - sinEl x 8, 0, 1)
        public const float CoolBase = 0.5f, CoolLagShare = 0.5f;                   // ClassTemperatures: cool = ... x (0.5 + 0.5 a) x night
        public const float SnowMaxC = 0f;                                          // ClassTemperatures: snow = min(flat, 0)
        public const float MaxOctas = 8f;                                          // octas / 8 everywhere
        public const float CloudCutDepth = 0.75f, CloudCutExponent = 3.4f;         // ThermalScene.CloudCut: 1 - 0.75 (N/8)^3.4
        public const float SkyClearDropK = 25f, SkyOvercastDropK = 3f;             // SkyC: air - 25 (1 - cover) - 3 cover
        public const float FallbackReferenceSpeed = 5f;                            // ThermalDriversOps.SourceHeat: reference > 0 ? reference : 5
        public const double FallbackWarmRate = 0.05, FallbackCoolRate = 0.02;      // SourceHeat: warm rate > 0 ? rate : 0.05, cool rate > 0 ? rate : 0.02
        public const double MarkRateNumerator = 3.0, MarkWindRateShare = 0.1, MarkPrecipRateFactor = 2.0;   // ThermalDriversOps.MarkWarmth: rate = 3 / ColdAfter, x (1 + 0.1 wind), x 2 in rain or snow
        public const float SolarHeightAboveGroundM = 1.7f;                         // ThermalBackground.Prepare: the sample is taken 1.7 m above the ground
    }

    private TerrainMaterialLibrary? _sentLibrary;
    private bool _sent;

    /// <summary>A world boundary: state the model again.</summary>
    public void Clear()
    {
        _sent = false;
        _sentLibrary = null;
    }

    /// <summary>Sends the model when it has not been sent for this world or its material library changed.</summary>
    public void Gather(EntityRepository world, InMemoryInbound inbound)
    {
        var library = LibraryOf(world);
        if (_sent && ReferenceEquals(library, _sentLibrary))
        {
            return;
        }

        _sent = true;
        _sentLibrary = library;
        inbound.Enqueue(Build(library));
    }

    /// <summary>The material library of the session: the terrain world's, else the shared one (HROT's own fallback, <c>ThermalBackground.Prepare</c>).</summary>
    public static TerrainMaterialLibrary LibraryOf(EntityRepository world)
        => world.HasSingletonManaged<TerrainWorld>() && world.GetSingletonManaged<TerrainWorld>() is { } terrain ? terrain.Materials ?? TerrainMaterialLibrary.Shared : TerrainMaterialLibrary.Shared;

    /// <summary>The constants as HROT has them.</summary>
    public static HrotThermalConstants Constants() => new()
    {
        SunGainKPerWm2 = ThermalScene.SunGainKPerWm2,
        NightCoolK = ThermalScene.NightCoolK,
        NightPinShare = ThermalScene.NightPinShare,
        WindDamping = ThermalScene.WindDamping,
        RainFactor = ThermalScene.RainFactor,
        AirAmplitudeMinK = Literals.AirAmplitudeMinK,
        AirAmplitudeClearExtraK = Literals.AirAmplitudeClearExtraK,
        AirPeakHour = Literals.AirPeakHour,
        NightBase = Literals.NightBase,
        NightPerSinElevation = Literals.NightPerSinElevation,
        CoolBase = Literals.CoolBase,
        CoolLagShare = Literals.CoolLagShare,
        SnowMaxC = Literals.SnowMaxC,
        MaxOctas = Literals.MaxOctas,
        CloudCutDepth = Literals.CloudCutDepth,
        CloudCutExponent = Literals.CloudCutExponent,
        SkyClearDropK = Literals.SkyClearDropK,
        SkyOvercastDropK = Literals.SkyOvercastDropK,
        ClothingC = ThermalScene.ClothingC,
        BodyRiseK = ThermalScene.BodyRiseK,
        EngineRiseK = ThermalScene.EngineRiseK,
        BarrelRiseK = ThermalScene.BarrelRiseK,
        FireC = ThermalScene.FireC,
        CoreC = ThermalScene.CoreC,
        CorpseCoolPerSecond = ThermalDriversOps.CorpseCoolPerSecond,
        FallbackReferenceSpeed = Literals.FallbackReferenceSpeed,
        FallbackWarmRate = Literals.FallbackWarmRate,
        FallbackCoolRate = Literals.FallbackCoolRate,
        MoveOffSpeed = HeatSourceSystem.MoveOffSpeed,
        GroundWarmUpSeconds = ThermalDriversOps.GroundWarmUpSeconds,
        MarkRateNumerator = Literals.MarkRateNumerator,
        MarkWindRateShare = Literals.MarkWindRateShare,
        MarkPrecipRateFactor = Literals.MarkPrecipRateFactor,
        ColdAfterCarSeconds = GroundHeatMarkRules.ColdAfterSeconds(ThermalPowerClass.Car),
        ColdAfterTruckSeconds = GroundHeatMarkRules.ColdAfterSeconds(ThermalPowerClass.Truck),
        ColdAfterDefaultSeconds = GroundHeatMarkRules.ColdAfterSeconds(ThermalPowerClass.NoPowerClass),
        StandMarkK = ThermalScene.StandMarkK,
        BurnedMarkK = ThermalScene.BurnedMarkK,
        ImprintMarkK = ThermalScene.ImprintMarkK,
        StandCoolShare = ThermalScene.StandCoolShare,
        CloudRiseK = ThermalScene.CloudRiseK,
        DecalRiseK = ThermalScene.DecalRiseK,
        SmokeRiseK = ThermalScene.SmokeRiseK,
        DustRiseK = ThermalScene.DustRiseK,
        FlareTrailRiseK = ThermalScene.FlareTrailRiseK,
        SootRiseK = ThermalScene.SootRiseK,
        UnownedBodyRiseK = ThermalScene.UnownedBodyRiseK,
        GearRiseK = ThermalScene.GearRiseK,
        ExposedSkinC = ThermalScene.ExposedSkinC,
        Extensions = ExtensionRunningGear | ExtensionExposedSkin,
    };

    /// <summary>The class table: HROT's per-class arrays, named by <c>TerrainThermalClass.All</c> and the painted-metal hull.</summary>
    public static HrotThermalClass[] Classes()
    {
        var all = TerrainThermalClass.All;
        var rows = new HrotThermalClass[ThermalScene.ClassCount];
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i] = new HrotThermalClass((byte)i, i < all.Length ? all[i] : "painted-metal", ThermalScene.Absorption[i], ThermalScene.InertiaHours[i], ThermalScene.Emissivity[i], ThermalScene.Pin[i]);
        }

        return rows;
    }

    public static HrotThermalModel Build(TerrainMaterialLibrary library)
    {
        var materials = new List<HrotThermalNameClass>();
        foreach (var m in library.All.OrderBy(m => m.Name, StringComparer.Ordinal))
        {
            materials.Add(new HrotThermalNameClass(m.Name, (byte)ThermalScene.FromName(m.ThermalClass)));
        }

        var surfaces = new List<HrotThermalNameClass>();
        foreach (string s in SurfaceNames)
        {
            surfaces.Add(new HrotThermalNameClass(s, (byte)ThermalScene.SurfaceClass(library, s)));
        }

        surfaces.Add(new HrotThermalNameClass("road", (byte)ThermalClassId.Asphalt));
        return new HrotThermalModel(Version, Constants(), Classes(), materials, surfaces);
    }
}

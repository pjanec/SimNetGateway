using System.Reflection;
using CycloneDDS.Runtime;
using CycloneDDS.Schema;
using SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Protocol.DdsPlayer.Tests;

/// <summary>DD-038 (T-089): the thermal topics are APPENDED (the old order and fields did not move), state their rate classes and keys, and survive the wire with -infinity and NaN times.</summary>
public class DpsThermalTopicTests
{
    private static uint NewDomain() => (uint)(55 + (Environment.ProcessId % 20));

    private static T RoundTrip<T>(T value, string partition) where T : struct
    {
        using var participant = new DdsParticipant(NewDomain(), defaultPartition: partition);
        using var writer = new DdsWriter<T>(participant);
        using var reader = new DdsReader<T>(participant);
        Assert.True(writer.WaitForReaderAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult());
        writer.Write(value);
        T? got = null;
        var until = DateTime.UtcNow.AddSeconds(6);
        while (got is null && DateTime.UtcNow < until)
        {
            using var loan = reader.Take(8);
            foreach (var sample in loan)
            {
                if (sample.IsValid)
                {
                    got = sample.Data;
                }
            }

            Thread.Sleep(20);
        }

        Assert.NotNull(got);
        return got!.Value;
    }

    private static string[] Keys(Type t) => t.GetFields().Where(f => f.GetCustomAttribute<DdsKeyAttribute>() is not null).Select(f => f.Name).ToArray();

    [Fact]
    public void The_four_topics_are_appended_with_their_rate_classes_and_keys()
    {
        Assert.Equal(["DPS_ThermalModel", "DPS_ThermalType", "DPS_ThermalForcing", "DPS_HeatDrivers"], DpsProtocol.AllTopics.SkipLast(10).TakeLast(4).ToArray());   // DD-039 appended three more and DD-041 one after these
        Assert.Equal(["DPS_DeviceList", "DPS_DeviceView", "DPS_DeviceHud", "DPS_Laser"], DpsProtocol.AllTopics.SkipLast(14).TakeLast(4).ToArray());   // the order before did not move
        Assert.Equal(DpsRateClass.Fixed, typeof(ThermalModel).GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        Assert.Equal(DpsRateClass.Fixed, typeof(ThermalType).GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        Assert.Equal(DpsRateClass.Discrete, typeof(ThermalForcing).GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        Assert.Equal(DpsRateClass.Discrete, typeof(HeatDrivers).GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        Assert.Empty(Keys(typeof(ThermalModel)));
        Assert.Equal(["TypeId"], Keys(typeof(ThermalType)));
        Assert.Equal(["Id"], Keys(typeof(ThermalForcing)));
        Assert.Equal(["EntityId"], Keys(typeof(HeatDrivers)));
    }

    [Fact]
    public void Weather_Session_and_GroundMark_gain_fields_at_the_end_and_the_old_ones_did_not_move()
    {
        // DD-045 appended the sea state after the thermal fields; neither group moved
        Assert.Equal(["WaveHeightM", "WavePeriodS", "WaveFromDeg"], typeof(Weather).GetFields().Select(f => f.Name).TakeLast(3).ToArray());
        Assert.Equal(["AirTemperatureC", "SunElevationDeg", "SunAzimuthDeg", "IrradianceWm2", "MoonElevationDeg", "MoonAzimuthDeg", "MoonIllumination", "CloudOctasTotal", "CloudOctasAbove", "DiurnalPhase", "ThermalWindSpeedMps"],
            typeof(Weather).GetFields().Select(f => f.Name).SkipLast(3).TakeLast(11).ToArray());
        Assert.Equal(["CloudBaseM", "GroundTemperatureC", "RelativeHumidity"], typeof(Weather).GetFields().Select(f => f.Name).SkipLast(14).TakeLast(3).ToArray());
        Assert.Equal("ScenarioStartUtcTicks", typeof(Session).GetFields().Last().Name);
        Assert.Equal("TerrainOverlayHash", typeof(Session).GetFields().SkipLast(1).Last().Name);
        Assert.Equal(["EngineOnSeconds", "PowerClass"], typeof(GroundMark).GetFields().Select(f => f.Name).TakeLast(2).ToArray());
        Assert.Equal(["StandSince", "LeftAt"], typeof(GroundMark).GetFields().Select(f => f.Name).SkipLast(2).TakeLast(2).ToArray());
        Assert.Equal(["HeatMarkEnd", "HeatMarkKind"], new[] { typeof(HeatMarkEnd).Name, typeof(HeatMarkKind).Name }.OrderBy(x => x).ToArray());   // untouched
        Assert.Equal(["HeatSourceKindNone", "HeatSourceKindOff", "HeatSourceKindIdle", "HeatSourceKindRunning", "HeatSourceKindDead", "HeatSourceKindStanding", "HeatSourceKindMoving"], Enum.GetNames<HeatSourceKind>());
        Assert.Equal(["HeatPowerClassUnknown", "HeatPowerClassCar", "HeatPowerClassTruck", "HeatPowerClassTank", "HeatPowerClassAircraft"], Enum.GetNames<HeatPowerClass>());
    }

    [Fact]
    public void Heat_drivers_with_never_and_alive_times_round_trip_and_so_do_the_model_and_the_forcing()
    {
        var d = RoundTrip(new HeatDrivers
        {
            EntityId = 7, SourceState = HeatSourceKind.HeatSourceKindMoving, Since = 12.5, MotionSince = double.NegativeInfinity, DiedAt = double.NaN,
            Mount0 = new HeatMount { HeatAtLastShot = 0.75f, LastShotAt = 99.5, CoolPerSecond = 0.0167f },
            Mount1 = new HeatMount { HeatAtLastShot = 0f, LastShotAt = double.NegativeInfinity, CoolPerSecond = 0f },
            Mount2 = new HeatMount { HeatAtLastShot = 0f, LastShotAt = double.NegativeInfinity, CoolPerSecond = 0f },
            Mount3 = new HeatMount { HeatAtLastShot = 0.1f, LastShotAt = 3.0, CoolPerSecond = 0.5f },
        }, "t89-drivers");
        Assert.Equal((7, HeatSourceKind.HeatSourceKindMoving, 12.5), (d.EntityId, d.SourceState, d.Since));
        Assert.True(double.IsNegativeInfinity(d.MotionSince) && double.IsNaN(d.DiedAt) && double.IsNegativeInfinity(d.Mount1.LastShotAt));
        Assert.Equal((0.75f, 99.5, 0.0167f, 0.1f, 3.0), (d.Mount0.HeatAtLastShot, d.Mount0.LastShotAt, d.Mount0.CoolPerSecond, d.Mount3.HeatAtLastShot, d.Mount3.LastShotAt));

        var f = RoundTrip(new ThermalForcing { Id = 3, DayNumber = 20625, LatitudeDeg = 50.0, LongitudeDeg = 14.4, MeanWm2 = 1f, AmpWm2 = 2f, PeakSolarHour = 12.5f, SolarOffsetHours = -0.25f, DniWm2 = 1020.75f }, "t89-forcing");
        Assert.Equal((3, 20625, 50.0, 14.4, 1f, 2f, 12.5f, -0.25f, 1020.75f), (f.Id, f.DayNumber, f.LatitudeDeg, f.LongitudeDeg, f.MeanWm2, f.AmpWm2, f.PeakSolarHour, f.SolarOffsetHours, f.DniWm2));

        var m = RoundTrip(new ThermalModel
        {
            ModelVersion = "hrot-thermal/1", SunGainKPerWm2 = 0.04f, CorpseCoolPerSecond = 1.0 / 1800.0, ColdAfterTruckSeconds = 5400.0, UnownedBodyRiseK = 6f, GearRiseK = 20f, ExposedSkinC = 33f, Extensions = 3u,
            Classes = [.. Enumerable.Range(0, 16).Select(i => new ThermalClass { Id = (byte)i, Name = new string('n', 24), Absorption = i, InertiaHours = 2 * i, Emissivity = 0.9f, Pin = 0.1f })],
            Materials = [.. Enumerable.Range(0, 64).Select(i => new ThermalNameClass { Name = new string('m', 32), ClassId = (byte)(i % 14) })],
            Surfaces = [new ThermalNameClass { Name = "road", ClassId = 0 }],
        }, "t89-model");
        Assert.Equal(("hrot-thermal/1", 0.04f, 1.0 / 1800.0, 5400.0, 6f), (m.ModelVersion, m.SunGainKPerWm2, m.CorpseCoolPerSecond, m.ColdAfterTruckSeconds, m.UnownedBodyRiseK));
        Assert.Equal((20f, 33f, 3u), (m.GearRiseK, m.ExposedSkinC, m.Extensions));
        Assert.Equal((16, 64, 1), (m.Classes.Count, m.Materials.Count, m.Surfaces.Count));
        Assert.Equal((15, 30f, new string('n', 24)), (m.Classes[15].Id, m.Classes[15].InertiaHours, m.Classes[15].Name));
    }

    [Fact]
    public void An_old_weather_row_without_the_new_fields_reads_them_as_zero_and_a_new_mark_round_trips()
    {
        var w = RoundTrip(new Weather { Id = 1, Outline = [], WindSpeedMps = 3f, CloudOctas = 4, AirTemperatureC = -2.5f, SunElevationDeg = 33.25f, DiurnalPhase = 0.5f }, "t89-weather");
        Assert.Equal((3f, (byte)4, -2.5f, 33.25f, 0.5f, 0f), (w.WindSpeedMps, w.CloudOctas, w.AirTemperatureC, w.SunElevationDeg, w.DiurnalPhase, w.ThermalWindSpeedMps));
        var g = RoundTrip(new GroundMarks { EntityId = 4, Marks = [new GroundMark { Kind = HeatMarkKind.HeatMarkKindVehicleStand, EngineOnSeconds = 321.5f, PowerClass = HeatPowerClass.HeatPowerClassAircraft, LeftAt = 9.0 }] }, "t89-marks");
        Assert.Equal((321.5f, HeatPowerClass.HeatPowerClassAircraft, 9.0), (g.Marks[0].EngineOnSeconds, g.Marks[0].PowerClass, g.Marks[0].LeftAt));
        var s = RoundTrip(new Session { ProtocolMajor = 1, ScenarioStartUtcTicks = 639_000_000_000_000_000L, Terrain = "t", StationName = "s", Vocabulary = "", TerrainFormat = "", TerrainBaseHash = "", TerrainOverlayHash = "" }, "t89-session");
        Assert.Equal(639_000_000_000_000_000L, s.ScenarioStartUtcTicks);
    }
}

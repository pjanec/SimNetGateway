using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-038 (T-089, P-6): the conformance of the thermal model. <c>docs/clients/thermal-vectors-v1.json</c> is generated from HROT's OWN functions (<c>ThermalScene.ClassTemperatures</c> - through the thermal AI's <c>ThermalBackground</c> too -,
/// <c>ThermalPerception.UnitC</c> / <c>ThermalDriversOps.SourceHeat</c> / <c>BarrelHeat.At</c>, <c>ThermalDriversOps.MarkWarmth</c>) over a grid of weather, day, unit and mark states, with every INPUT taken from the DPS topic structs the gateway's own gathers
/// and mappers produced from a staged HROT world. <see cref="ThermalReferencePort"/> then recomputes every expected number from the file's wire data ALONE (no HROT type) and must agree within 0.1 K: if a vector cannot be
/// reproduced, the wire lacks a field. A regenerated file that differs from the committed one fails (run with <c>THERMAL_VECTORS_WRITE=1</c> to write it).
/// </summary>
public class ThermalConformanceTests
{
    private static readonly Lazy<ThermalVectors.File> Generated = new(ThermalVectors.Generate);

    private static string VectorsPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SimNetGateway.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("no repository root"), "docs", "clients", "thermal-vectors-v1.json");
    }

    [Fact]
    public void The_committed_vector_file_is_what_HROTs_functions_give_today()
    {
        string text = ThermalVectors.Write(Generated.Value);
        string path = VectorsPath();
        if (Environment.GetEnvironmentVariable("THERMAL_VECTORS_WRITE") == "1")
        {
            File.WriteAllText(path, text.Replace("\r\n", "\n"), new System.Text.UTF8Encoding(false));
        }

        Assert.True(File.Exists(path), "docs/clients/thermal-vectors-v1.json is missing: run with THERMAL_VECTORS_WRITE=1");
        Assert.True(text == File.ReadAllText(path).Replace("\r\n", "\n"), "docs/clients/thermal-vectors-v1.json is not what HROT's functions give: regenerate it with THERMAL_VECTORS_WRITE=1 (and bump the model version when a FORMULA changed)");
    }

    [Fact]
    public void The_grid_covers_every_class_state_source_state_barrel_death_fire_and_mark_kind()
    {
        var f = Generated.Value;
        Assert.True(f.ClassCases.Count >= 90);
        Assert.Contains(f.ClassCases, c => c.Weather.Precipitation == D.PrecipitationKind.PrecipitationKindRain);
        Assert.Contains(f.ClassCases, c => c.Weather.Precipitation == D.PrecipitationKind.PrecipitationKindSnow);
        Assert.Contains(f.ClassCases, c => c.Weather.ThermalWindSpeedMps > 1f);
        Assert.Contains(f.ClassCases, c => c.Weather.CloudOctasTotal >= 7.9f);
        Assert.Contains(f.ClassCases, c => c.Weather.SunElevationDeg < -10f);   // a night
        Assert.Contains(f.ClassCases, c => c.Weather.SunElevationDeg > 50f);    // a summer noon
        foreach (var kind in Enum.GetValues<D.HeatSourceKind>().Where(k => k != D.HeatSourceKind.HeatSourceKindNone))
        {
            Assert.Contains(f.UnitCases, u => u.Drivers.SourceState == kind);
        }

        Assert.Contains(f.UnitCases, u => u.Drivers.SourceState == D.HeatSourceKind.HeatSourceKindNone);
        Assert.Contains(f.UnitCases, u => !double.IsNaN(u.Drivers.DiedAt));
        Assert.Contains(f.UnitCases, u => u.Drivers.Mount0.HeatAtLastShot > 0f && u.Drivers.Mount1.HeatAtLastShot > 0f && u.Drivers.Mount2.HeatAtLastShot > 0f);
        Assert.Contains(f.UnitCases, u => u.Fire is { Spots.Count: > 0 });
        Assert.Contains(f.UnitCases, u => u.Type.ReferenceSpeed == 0f);   // the model's fallbacks
        foreach (var kind in new[] { D.HeatMarkKind.HeatMarkKindVehicleStand, D.HeatMarkKind.HeatMarkKindBurnedArea, D.HeatMarkKind.HeatMarkKindBodyImprint })
        {
            Assert.Contains(f.MarkCases, m => m.Mark.Kind == kind);
        }

        foreach (var power in Enum.GetValues<D.HeatPowerClass>())
        {
            Assert.Contains(f.MarkCases, m => m.Mark.PowerClass == power);
        }

        Assert.Contains(f.MarkCases, m => m.Expect.Warmth == 0f);   // a cold one
        Assert.Contains(f.MarkCases, m => m.Expect.Warmth > 0.5f);  // a warm one
        // and the values are not all the same number (a vacuous grid would pass any port)
        Assert.True(f.ClassCases.SelectMany(c => c.Expect.ApparentC).Distinct().Count() > 300);
        Assert.True(f.UnitCases.Select(u => u.Expect.BodyC).Distinct().Count() > 20);
        Assert.True(f.UnitCases.Select(u => u.Expect.GearC).Distinct().Count() > 10);   // T-090: the running gear moves with drive and stop
        Assert.Contains(f.UnitCases, u => u.Expect.SkinC > u.Expect.BodyC + 1f);       // a living man's exposed skin is warmer than his clothing
        Assert.Contains(f.UnitCases, u => u.Name.StartsWith("tank that never moved") && u.Expect.GearC == u.Expect.BodyC);
        Assert.Equal(3u, f.ThermalModel.Extensions);
    }

    [Fact]
    public void The_reference_port_reproduces_every_vector_of_the_committed_file_from_the_wire_data_alone_within_a_tenth_of_a_kelvin()
    {
        var f = ThermalVectors.Read(File.ReadAllText(VectorsPath()));
        Assert.Equal("hrot-thermal/1", f.ThermalModel.ModelVersion);
        Assert.Equal(f.Model, f.ThermalModel.ModelVersion);
        double tol = f.ToleranceK;
        double worst = 0;
        int numbers = 0;

        void Check(string what, double port, double expect)
        {
            double diff = Math.Abs(port - expect);
            worst = Math.Max(worst, diff);
            numbers++;
            Assert.True(diff <= tol, $"{what}: the port gives {port}, HROT {expect} (off by {diff} K)");
        }

        var scenes = new List<ThermalReferencePort.Scene>();
        foreach (var c in f.ClassCases)
        {
            var scene = ThermalReferencePort.Classes(f.ThermalModel, c.Weather, c.Forcing, c.ScenarioStartUtcTicks, c.SimTime);
            scenes.Add(scene);
            var utc = ThermalReferencePort.Utc(c.ScenarioStartUtcTicks, c.SimTime);
            Assert.Equal((int)(utc.Date.Ticks / TimeSpan.TicksPerDay), c.Forcing.DayNumber);   // the forcing the client holds is for the day it is
            for (int i = 0; i < ThermalReferencePort.ClassCount; i++)
            {
                Check($"{c.Name} class {i} flat", scene.FlatC[i], c.Expect.FlatC[i]);
                Check($"{c.Name} class {i} apparent", scene.ApparentC[i], c.Expect.ApparentC[i]);
                Check($"{c.Name} class {i} emissivity", scene.Emissivity[i], c.Expect.Emissivity[i]);
                // the sun's gain is a temperature per unit of facing: the same tolerance
                Check($"{c.Name} class {i} sun gain", scene.SunGainC[i], c.Expect.SunGainC[i]);
            }

            Check($"{c.Name} sky", scene.SkyC, c.Expect.SkyC);
            Check($"{c.Name} air", scene.AirC, c.Expect.AirC);
            Check($"{c.Name} hull", scene.HullC, c.Expect.HullC);
        }

        foreach (var u in f.UnitCases)
        {
            var (body, hot, barrel, gear, skin) = ThermalReferencePort.Unit(f.ThermalModel, u.Type, u.Drivers, u.Speed, u.Now, u.Fire, scenes[u.ClassCase]);
            Check($"{u.Name} body", body, u.Expect.BodyC);
            Check($"{u.Name} hot end", hot, u.Expect.HotEndC);
            Check($"{u.Name} barrel", barrel, u.Expect.BarrelC);
            Check($"{u.Name} gear", gear, u.Expect.GearC);
            Check($"{u.Name} skin", skin, u.Expect.SkinC);
        }

        foreach (var m in f.MarkCases)
        {
            float warmth = ThermalReferencePort.MarkWarmth(f.ThermalModel, m.Mark, m.Now, m.Weather);
            Assert.True(Math.Abs(warmth - m.Expect.Warmth) <= 1e-4, $"{m.Name}: warmth {warmth} against {m.Expect.Warmth}");
            Check($"{m.Name} rise", ThermalReferencePort.MarkRiseK(f.ThermalModel, m.Mark, m.Now, m.Weather), m.Expect.RiseK);
        }

        Assert.True(numbers > 2000, $"only {numbers} numbers compared");
        Assert.True(worst < 0.01, $"the port is off by {worst} K at worst: a tolerance of {tol} K would hide a wrong formula");
    }

    [Fact]
    public void The_dps_weather_the_forcing_and_the_drivers_the_vectors_use_are_the_mappers_output_for_the_gathered_messages()
    {
        // the wire data of a vector is what DpsWeatherOutbound / DpsThermalOutbound make of the gather's messages, not hand-built structs
        using var h = new ThermalStage();
        h.Environment(ThermalStage.Weather(meanC: 15f, octas: 3, windMps: 2f), new DateTime(2026, 6, 21, 0, 0, 0, DateTimeKind.Utc));
        h.Unit(2001, ThermalStage.TankType, ThermalStage.Tank(), ThermalStage.Source(Fdp.Toolkit.Perception.Signatures.HeatSourceState.Running, 100.0, 100.0), velocity: new System.Numerics.Vector3(5, 0, 0));
        var g = h.Gather(43_000.0);
        var weather = g.Of<HrotWeather>().Single();
        var w = SimNetGateway.Plugin.DdsPlayer.DpsWeatherOutbound.Map(in weather);
        Assert.Equal((weather.AirTemperatureC, weather.SunElevationDeg, weather.DiurnalPhase, weather.ThermalWindSpeedMps, weather.CloudOctasTotal), (w.AirTemperatureC, w.SunElevationDeg, w.DiurnalPhase, w.ThermalWindSpeedMps, w.CloudOctasTotal));
        var d = g.Of<HrotHeatDrivers>().Single();
        Assert.Equal((D.HeatSourceKind.HeatSourceKindRunning, 100.0, 100.0), (SimNetGateway.Plugin.DdsPlayer.DpsThermalOutbound.Map(in d).SourceState, d.Since, d.MotionSince));
    }
}

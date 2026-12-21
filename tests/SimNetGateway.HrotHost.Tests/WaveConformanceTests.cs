using System.Globalization;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-045 (T-108, P-5): the conformance of the wave function. <c>docs/clients/wave-vectors-v1.json</c> is generated from HROT's OWN <c>WaterSurface.WaveAt</c> (through <c>SeaState.Of</c> of a <c>WeatherConditions</c>, the three values the
/// gateway carries on the Weather topic) over a grid of sea states, depths (including the damping over the last 3 m), points and times. A regenerated file that differs from the committed one fails (run with <c>WAVE_VECTORS_WRITE=1</c> to write
/// it). <see cref="ReferencePort"/> recomputes every number from the file's own data ALONE, from the formula the client guide states, and must agree: a client that ports the guide's formula reproduces HROT's water.
/// </summary>
public class WaveConformanceTests
{
    private static readonly Lazy<WaveVectors.File> Generated = new(WaveVectors.Generate);

    private static string VectorsPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SimNetGateway.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("no repository root"), "docs", "clients", "wave-vectors-v1.json");
    }

    [Fact]
    public void The_committed_vector_file_is_what_HROTs_wave_function_gives_today()
    {
        string text = WaveVectors.Write(Generated.Value);
        string path = VectorsPath();
        if (Environment.GetEnvironmentVariable("WAVE_VECTORS_WRITE") == "1")
        {
            File.WriteAllText(path, text.Replace("\r\n", "\n"), new System.Text.UTF8Encoding(false));
        }

        Assert.True(File.Exists(path), "docs/clients/wave-vectors-v1.json is missing: run with WAVE_VECTORS_WRITE=1");
        Assert.True(text == File.ReadAllText(path).Replace("\r\n", "\n"), "docs/clients/wave-vectors-v1.json is not what HROT's WaterSurface.WaveAt gives: regenerate it with WAVE_VECTORS_WRITE=1 (and bump the model version when the FORMULA changed)");
    }

    /// <summary>The file is culture-neutral: it is the same text under a decimal-comma culture, and carries no comma between digits.</summary>
    [Fact]
    public void The_file_text_is_the_same_under_a_decimal_comma_culture()
    {
        string invariant = WaveVectors.Write(Generated.Value);
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("cs-CZ");
            Assert.Equal(invariant, WaveVectors.Write(WaveVectors.Generate()));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void The_grid_covers_calm_every_depth_band_and_moving_water_and_is_not_vacuous()
    {
        var f = Generated.Value;
        Assert.Equal(WaveVectors.Version, f.Model);
        Assert.Contains(f.Seas, s => s.WaveHeightM == 0f);
        Assert.Contains(f.Seas, s => s.WavePeriodS == 0f && s.WaveHeightM > 0f && s.ResolvedPeriodS > 0f);   // the height's own period resolved
        Assert.Contains(f.Seas, s => s.WavePeriodS > 0f && s.WaveFromDeg > 100f);
        foreach (float depth in new[] { 0.5f, 1f, 2f, 3f, 5f, 20f })
        {
            Assert.Contains(f.Cases, c => c.DepthM == depth);
        }

        Assert.Contains(f.Cases, c => c.DepthM >= 100f);
        Assert.All(f.Cases.Where(c => f.Seas[c.Sea].WaveHeightM == 0f), c => Assert.Equal(0f, c.WaveM));           // calm: flat
        Assert.All(f.Cases.Where(c => c.DepthM == 0f), c => Assert.Equal(0f, c.WaveM));                             // a beach: dead
        Assert.True(f.Cases.Select(c => c.WaveM).Distinct().Count() > 300);
        foreach (var c in f.Cases)                                                                                  // the crest-to-trough span never exceeds the stated height
        {
            Assert.True(Math.Abs(c.WaveM) <= f.Seas[c.Sea].WaveHeightM * 0.5f + 1e-4f, $"sea {c.Sea} depth {c.DepthM}: {c.WaveM}");
        }

        Assert.Contains(f.Cases, c => c.DepthM == 1f && Math.Abs(c.WaveM) > 0f);                                   // damped, not zero
        Assert.True(f.Cases.Where(c => c.DepthM >= 5f).Max(c => Math.Abs(c.WaveM)) > f.Cases.Where(c => c.DepthM == 0.5f).Max(c => Math.Abs(c.WaveM)));
    }

    /// <summary>The formula as the client guide states it, from the file's own numbers alone (no HROT type).</summary>
    internal static double ReferencePort(WaveVectors.File f, WaveVectors.Case c)
    {
        var sea = f.Seas[c.Sea];
        if (sea.WaveHeightM <= 0f || sea.ResolvedPeriodS <= 0f)
        {
            return 0.0;
        }

        double shoal = Math.Clamp(c.DepthM / (double)f.ShoalMetres, 0.0, 1.0);
        if (shoal <= 0.0)
        {
            return 0.0;
        }

        double[] turnDeg = [0.0, 25.0, -25.0], periodFactor = [1.0, 0.75, 1.3], share = [0.6, 0.25, 0.15], phase = [0.0, 2.1, 4.4];
        double half = sea.WaveHeightM * 0.5, sum = 0.0;
        for (int i = 0; i < 3; i++)
        {
            double toward = (sea.WaveFromDeg + 180.0 + turnDeg[i]) * Math.PI / 180.0;
            double omega = 2.0 * Math.PI / (sea.ResolvedPeriodS * periodFactor[i]);
            double k = omega * omega / 9.80665;
            sum += share[i] * half * Math.Sin(k * (Math.Sin(toward) * c.X + Math.Cos(toward) * c.Y) - omega * c.T + phase[i]);
        }

        return sum * shoal;
    }

    [Fact]
    public void A_port_of_the_guides_formula_reproduces_every_vector_from_the_file_alone()
    {
        var f = Generated.Value;
        foreach (var c in f.Cases)
        {
            double got = ReferencePort(f, c);
            Assert.True(Math.Abs(got - c.WaveM) <= f.ToleranceM, $"sea {c.Sea} depth {c.DepthM} ({c.X},{c.Y}) t={c.T}: port {got} vs HROT {c.WaveM}");
        }
    }
}

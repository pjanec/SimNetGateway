using System.Globalization;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-047 (T-112, P-2): the conformance of the descent drawing arithmetic. <c>docs/clients/descent-vectors-v1.json</c> is generated from HROT's OWN <c>DescentDraw.Opening</c>, <c>Collapse</c> and <c>Rope</c>; a regenerated file that differs
/// from the committed one fails (run with <c>DESCENT_VECTORS_WRITE=1</c> to write it). The DPS client's reproduction is checked against the file in the client's own tests.
/// </summary>
public class DescentConformanceTests
{
    private static string VectorsPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SimNetGateway.sln")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new InvalidOperationException("no repository root"), "docs", "clients", "descent-vectors-v1.json");
    }

    [Fact]
    public void The_committed_vector_file_is_what_HROTs_descent_functions_give_today()
    {
        string text = DescentVectors.Write(DescentVectors.Generate());
        string path = VectorsPath();
        if (Environment.GetEnvironmentVariable("DESCENT_VECTORS_WRITE") == "1")
        {
            File.WriteAllText(path, text, new System.Text.UTF8Encoding(false));
        }

        Assert.True(File.Exists(path), "docs/clients/descent-vectors-v1.json is missing: run with DESCENT_VECTORS_WRITE=1");
        Assert.True(text == File.ReadAllText(path).Replace("\r\n", "\n"), "docs/clients/descent-vectors-v1.json is not what HROT's DescentDraw gives: regenerate it with DESCENT_VECTORS_WRITE=1 (and bump the model version when a FORMULA changed)");
    }

    [Fact]
    public void The_file_text_is_the_same_under_a_decimal_comma_culture()
    {
        string invariant = DescentVectors.Write(DescentVectors.Generate());
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("cs-CZ");
            Assert.Equal(invariant, DescentVectors.Write(DescentVectors.Generate()));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void The_grid_covers_every_branch_and_is_not_vacuous()
    {
        var f = DescentVectors.Generate();
        Assert.Contains(f.Openings, c => c.Opening == -1f);
        Assert.Contains(f.Openings, c => c.Opening == 0.05f);
        Assert.Contains(f.Openings, c => c.Opening == 1f);
        Assert.Contains(f.Openings, c => c.Opening > 0.05f && c.Opening < 1f);
        Assert.Contains(f.Collapses, c => c.Collapse > 0f && c.Collapse < 1f);
        Assert.Contains(f.Collapses, c => c.Collapse == 1f);
        Assert.Contains(f.Ropes, r => r.Spare > 0f && r.BottomZ == r.SurfaceZ);   // coiled on the surface
        Assert.Contains(f.Ropes, r => r.Spare == 0f && r.BottomZ > r.SurfaceZ);   // hanging free
        Assert.Contains(f.Ropes, r => r.TopZ <= r.SurfaceZ);                       // anchor at or under the surface
        Assert.Contains(f.CargoCollapses, c => c.Collapse > 0f && c.Collapse < 1f);
        Assert.Contains(f.CargoCollapses, c => c.Collapse == 1f);
        Assert.All(f.CargoCollapses.Where(c => c.Phase != (int)Fdp.Toolkit.Motion.DescentPhase.Landed), c => Assert.Equal(0f, c.Collapse));
    }
}

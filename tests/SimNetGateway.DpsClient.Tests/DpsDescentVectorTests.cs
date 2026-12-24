using System.Text.Json;
using SimNetGateway.DpsClient;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.DpsClient.Tests;

/// <summary>DD-047 (R-161): the client's three formulas reproduce every row of HROT's vectors (<c>docs/clients/descent-vectors-v1.json</c>).</summary>
public class DpsDescentVectorTests
{
    private static JsonElement Vectors()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SimNetGateway.sln")))
        {
            dir = dir.Parent;
        }

        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "docs", "clients", "descent-vectors-v1.json"))).RootElement;
    }

    [Fact]
    public void Every_vector_is_reproduced_by_the_clients_formulas()
    {
        var f = Vectors();
        Assert.Equal("hrot-descent/1", f.GetProperty("Model").GetString());
        Assert.Equal(DpsDescent.CollapseSeconds, f.GetProperty("CollapseSeconds").GetSingle());
        double tolerance = f.GetProperty("Tolerance").GetDouble();
        int rows = 0;
        foreach (var c in f.GetProperty("Openings").EnumerateArray())
        {
            float got = DpsDescent.Opening((D.DescentKind)c.GetProperty("Kind").GetInt32(), (D.DescentPhase)c.GetProperty("Phase").GetInt32(), (D.CanopyKind)c.GetProperty("Canopy").GetInt32(),
                c.GetProperty("PhaseStart").GetDouble(), c.GetProperty("Now").GetDouble(), c.GetProperty("OpenSeconds").GetSingle());
            Assert.True(Math.Abs(got - c.GetProperty("Opening").GetSingle()) <= tolerance, $"opening {c.GetRawText()}: {got}");
            rows++;
        }

        foreach (var c in f.GetProperty("Collapses").EnumerateArray())
        {
            float got = DpsDescent.Collapse((D.DescentPhase)c.GetProperty("Phase").GetInt32(), c.GetProperty("PhaseStart").GetDouble(), c.GetProperty("Now").GetDouble());
            Assert.True(Math.Abs(got - c.GetProperty("Collapse").GetSingle()) <= tolerance, $"collapse {c.GetRawText()}: {got}");
            rows++;
        }

        foreach (var c in f.GetProperty("Ropes").EnumerateArray())
        {
            var (bottom, spare) = DpsDescent.Rope(c.GetProperty("TopZ").GetSingle(), c.GetProperty("SurfaceZ").GetSingle(), c.GetProperty("Length").GetSingle());
            Assert.True(Math.Abs(bottom - c.GetProperty("BottomZ").GetSingle()) <= tolerance && Math.Abs(spare - c.GetProperty("Spare").GetSingle()) <= tolerance, $"rope {c.GetRawText()}: {bottom} {spare}");
            rows++;
        }

        int cargo = 0;
        foreach (var c in f.GetProperty("CargoCollapses").EnumerateArray())
        {
            float got = DpsDescent.CargoCollapse((D.DescentPhase)c.GetProperty("Phase").GetInt32(), c.GetProperty("PhaseStart").GetDouble(), c.GetProperty("Now").GetDouble());
            Assert.True(Math.Abs(got - c.GetProperty("Collapse").GetSingle()) <= tolerance, $"cargo collapse {c.GetRawText()}: {got}");
            cargo++;
        }

        Assert.True(cargo > 100, "cargo rows: " + cargo);
        Assert.True(rows > 500, "rows: " + rows);
    }
}

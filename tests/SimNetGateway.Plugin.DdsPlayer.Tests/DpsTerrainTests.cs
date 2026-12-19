using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-036 (T-087) in the plugin, over real DDS: HROT's parts and height tiles become keyed instances on the world partition, copied field for field; an update is a new sample of the same instance; a removal
/// disposes; a ring longer than 256 points is split into <c>label#k</c> instances; the pivot enum mirrors the contract's.</summary>
public class DpsTerrainTests
{
    private static HrotTerrainPart Wall(string label, int points, float height = 1f)
        => new(label, HrotTerrainPartKind.Wall, Enumerable.Range(0, points).Select(i => new HrotVec3(i, i * 0.5, 0)).ToList(), false, height, 0.6f, 0f, 0, "sandbags", "", "", 0f, 0f, 0f, "");

    [Fact]
    public void A_part_is_copied_an_update_is_a_new_sample_of_the_same_instance_and_a_removal_disposes_it()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.TerrainPart>(domain, "station-1", p => p.Label);
        using var rig = new Rig(domain);
        rig.Send(new HrotTerrainPart("g/0", HrotTerrainPartKind.Water, [new HrotVec3(1, 2, 0), new HrotVec3(3, 2, 0), new HrotVec3(3, 5, 0)], false, 0f, 0f, 0f, 0, "", "", "", 0f, 0f, 7.85f, ""));
        rig.Send(Wall("w/0", 3));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("g/0") && w.Alive.ContainsKey("w/0")));
        var water = watch.Alive["g/0"];
        Assert.Equal((D.TerrainPartKind.TerrainPartKindWater, 7.85f, 3), (water.Kind, water.WaterLevel, water.Points.Count));
        Assert.Equal((3.0, 5.0), (water.Points[2].X, water.Points[2].Y));
        var wall = watch.Alive["w/0"];
        Assert.Equal(("sandbags", 0.6f, 1f), (wall.Material, wall.Thickness, wall.Height));

        rig.Send(Wall("w/0", 3, height: 2f));
        Assert.True(watch.Until(w => w.Alive["w/0"].Height == 2f));
        Assert.Equal(2, watch.Alive.Count);   // the same instance

        rig.Send(new HrotTerrainPartRemoved("w/0"));
        Assert.True(watch.Until(w => !w.Alive.ContainsKey("w/0")));
        Assert.True(watch.Alive.ContainsKey("g/0"));
    }

    /// <summary>T-104 (R-176): a <c>Buried</c> part reaches the station as <c>TerrainPartKindBuried</c> with its floor, height and footprint.</summary>
    [Fact]
    public void A_buried_part_is_copied_with_its_kind_floor_and_height()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.TerrainPart>(domain, "station-1", p => p.Label);
        using var rig = new Rig(domain);
        rig.Send(new HrotTerrainPart("dug/buried/0", HrotTerrainPartKind.Buried, [new HrotVec3(10, 10, -2.5), new HrotVec3(14, 10, -2.5), new HrotVec3(14, 13, -2.5), new HrotVec3(10, 13, -2.5)], false, 2f, 0f, -2.5f, 1, "", "", "", 0f, 0f, 0f, ""));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("dug/buried/0")));
        var v = watch.Alive["dug/buried/0"];
        Assert.Equal((D.TerrainPartKind.TerrainPartKindBuried, -2.5f, 2f, 4), (v.Kind, v.BaseZ, v.Height, v.Points.Count));
        Assert.Equal(-2.5, v.Points[0].Z, 4);
    }

    [Fact]
    public void A_ring_over_256_points_is_split_into_chunks_that_overlap_by_one_vertex_and_all_of_them_are_disposed_with_it()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.TerrainPart>(domain, "station-1", p => p.Label);
        using var rig = new Rig(domain);
        rig.Send(Wall("big", 300));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("big#0") && w.Alive.ContainsKey("big#1")));
        Assert.Equal(256, watch.Alive["big#0"].Points.Count);
        Assert.Equal(300 - 255, watch.Alive["big#1"].Points.Count);                       // 255 + 1 shared vertex
        Assert.Equal(watch.Alive["big#0"].Points[255].X, watch.Alive["big#1"].Points[0].X);
        Assert.Equal(299.0, watch.Alive["big#1"].Points[^1].X);
        rig.Send(new HrotTerrainPartRemoved("big"));
        Assert.True(watch.Until(w => w.Alive.Count == 0));
    }

    [Fact]
    public void A_height_patch_is_copied_with_its_soil_and_removed_with_its_id()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.HeightPatch>(domain, "station-1", p => p.PatchId);
        using var rig = new Rig(domain);
        rig.Send(new HrotHeightPatch("low/0#0", 100.5, -20.25, 1f, 3, 2, [1f, 2f, 3f, 4f, 5f, 6f], [0, 255, 128, 0, 64, 255]));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("low/0#0")));
        var p = watch.Alive["low/0#0"];
        Assert.Equal((100.5, -20.25, 1f, 3, 2), (p.OriginX, p.OriginY, p.Cell, p.Columns, p.Rows));
        Assert.Equal([1f, 2f, 3f, 4f, 5f, 6f], p.Heights.ToArray());
        Assert.Equal(new byte[] { 0, 255, 128, 0, 64, 255 }, p.Soil.ToArray());
        rig.Send(new HrotHeightPatchRemoved("low/0#0"));
        Assert.True(watch.Until(w => w.Alive.Count == 0));
    }

    [Fact]
    public void The_pivot_part_enum_mirrors_the_contracts_member_for_member()
    {
        Assert.Equal(Enum.GetNames<HrotTerrainPartKind>().Select(n => "TerrainPartKind" + n), Enum.GetNames<D.TerrainPartKind>());
        Assert.Equal(Enum.GetValues<HrotTerrainPartKind>().Select(v => (int)v), Enum.GetValues<D.TerrainPartKind>().Select(v => (int)v));
    }
}

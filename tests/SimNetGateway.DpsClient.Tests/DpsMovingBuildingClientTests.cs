using System.Diagnostics;
using CycloneDDS.Runtime;
using SimNetGateway.DpsClient;
using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.DpsClient.Tests;

/// <summary>DD-046: the client builds a vehicle's layout (the chunks of its <c>Layout</c> key) and places a man aboard at the vehicle's pose times his place in it.</summary>
public class DpsMovingBuildingClientTests
{
    private static bool Until(DpsWorld world, Func<bool> condition, int timeoutMs = 6000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            world.Pump();
            if (condition())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        world.Pump();
        return condition();
    }

    [Fact]
    public void A_vehicle_gets_its_layout_and_a_rider_stands_at_its_pose_times_his_place()
    {
        uint domain = DpsTestDomains.Next();
        using var participant = new DdsParticipant(domain, defaultPartition: "mb");
        using var entities = new DdsWriter<D.Entity>(participant);
        using var states = new DdsWriter<D.EntityState>(participant);
        using var people = new DdsWriter<D.PersonState>(participant);
        using var looks = new DdsWriter<D.VehicleLook>(participant);
        using var buildings = new DdsWriter<D.BuildingPanels>(participant);
        using var world = new DpsWorld(domain, "mb", clock: () => 0.0);

        entities.Write(new D.Entity { EntityId = 2001, Name = "LCM" });
        double half = Math.PI / 4;   // the vehicle is turned 90 degrees about up: its +X points north
        states.Write(new D.EntityState { EntityId = 2001, SimTime = 1, Position = new D.Vec3d { X = 100, Y = 200, Z = 5 }, Orientation = new D.Quat { X = 0, Y = 0, Z = (float)Math.Sin(half), W = (float)Math.Cos(half) } });
        looks.Write(new D.VehicleLook { EntityId = 2001, Layout = "coast/frame/lcm-well", Parts = [], Openings = [] });
        buildings.Write(new D.BuildingPanels { Key = "coast/frame/lcm-well#1", Label = "frame/lcm-well", Template = "lcm-well", FirstPanel = 2, Panels = [new D.BuildingPanel { Merged = true, Material = "hull" }], Openings = [], Walkables = [], Vertices = [], Triangles = [], Ladders = [] });
        buildings.Write(new D.BuildingPanels { Key = "coast/frame/lcm-well#0", Label = "frame/lcm-well", Template = "lcm-well", Panels = [new D.BuildingPanel { Material = "hull" }, new D.BuildingPanel { Material = "hull" }], Openings = [], Walkables = [], Vertices = [], Triangles = [], Ladders = [] });
        buildings.Write(new D.BuildingPanels { Key = "coast/frame/lcm-welder", Label = "x", Template = "x", Panels = [], Openings = [], Walkables = [], Vertices = [], Triangles = [], Ladders = [] });
        people.Write(new D.PersonState { EntityId = 3001, AboardVehicleId = 2001, AboardLocal = new D.Vec3d { X = 2, Y = 1, Z = 0.27 }, AboardYaw = 0.5f });

        Assert.True(Until(world, () => world.LayoutOf(2001).Count == 2 && world.AboardPositionOf(3001, 0.0) is not null));
        var layout = world.LayoutOf(2001);
        Assert.Equal([0, 2], layout.Select(c => c.FirstPanel));
        Assert.Equal([false, false, true], layout.SelectMany(c => c.Panels).Select(p => p.Merged));
        var at = world.AboardPositionOf(3001, 0.0)!.Value;
        Assert.Equal(99, at.X, 3);    // local +X is north, local +Y is west
        Assert.Equal(202, at.Y, 3);
        Assert.Equal(5.27, at.Z, 3);
        Assert.Equal(0.5f, world.People[3001].AboardYaw);

        people.Write(new D.PersonState { EntityId = 3001 });
        Assert.True(Until(world, () => world.People[3001].AboardVehicleId == 0));
        Assert.Null(world.AboardPositionOf(3001, 0.0));
    }
}

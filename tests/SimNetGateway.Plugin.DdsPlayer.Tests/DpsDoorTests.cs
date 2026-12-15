using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>DD-041 (T-096) in the plugin, over real DDS: the host's <c>HrotDoorState</c> becomes a keyed instance on the world partition (key, state and time copied, a change is a new sample of the same instance, never disposed), a key longer than the bound is cut,
/// the pivot enum mirrors the contract's.</summary>
public class DpsDoorTests
{
    [Fact]
    public void A_door_state_is_copied_a_change_is_a_new_sample_of_the_same_instance_and_two_doors_are_two_instances()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.DoorState>(domain, "station-1", d => d.Key);
        using var rig = new Rig(domain);
        rig.Send(new HrotDoorState("range/H1/d1", HrotDoorStateKind.Open, 12.5));
        rig.Send(new HrotDoorState("range/H1/d2", HrotDoorStateKind.Destroyed, 13.0));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("range/H1/d1") && w.Alive.ContainsKey("range/H1/d2")));
        var a = watch.Alive["range/H1/d1"];
        Assert.Equal((D.DoorStateKind.DoorStateKindOpen, 12.5), (a.State, a.SimTime));
        Assert.Equal(D.DoorStateKind.DoorStateKindDestroyed, watch.Alive["range/H1/d2"].State);

        rig.Send(new HrotDoorState("range/H1/d1", HrotDoorStateKind.Closed, 20.0));
        Assert.True(watch.Until(w => w.Alive["range/H1/d1"].State == D.DoorStateKind.DoorStateKindClosed));
        Assert.Equal(2, watch.Alive.Count);   // the same instance, not a third; nothing disposed
        Assert.Equal(D.DoorStateKind.DoorStateKindDestroyed, watch.Alive["range/H1/d2"].State);
    }

    [Fact]
    public void A_key_over_the_bound_is_cut_and_an_empty_key_is_not_written()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.DoorState>(domain, "station-1", d => d.Key);
        using var rig = new Rig(domain);
        string longKey = "t/" + new string('x', 120);
        rig.Send(new HrotDoorState(string.Empty, HrotDoorStateKind.Open, 1.0));
        rig.Send(new HrotDoorState(longKey, HrotDoorStateKind.Locked, 1.0));
        Assert.True(watch.Until(w => w.Alive.Count > 0));
        var only = Assert.Single(watch.Alive);
        Assert.Equal(DpsDoorOutbound.MaxKey, only.Key.Length);
        Assert.Equal(longKey[..DpsDoorOutbound.MaxKey], only.Key);
    }

    [Fact]
    public void The_pivot_door_enum_mirrors_the_contracts_member_for_member()
    {
        Assert.Equal(Enum.GetNames<HrotDoorStateKind>().Select(n => "DoorStateKind" + n), Enum.GetNames<D.DoorStateKind>());
        Assert.Equal(Enum.GetValues<HrotDoorStateKind>().Select(v => (int)v), Enum.GetValues<D.DoorStateKind>().Select(v => (int)v));
    }
}

/// <summary>DD-043 (T-101) in the plugin, over real DDS: the host's <c>HrotSolidCollapse</c> becomes a keyed state instance on the world partition (key, time, cause, blast and heap height copied), a late joiner gets every collapsed solid
/// (transient-local), <c>HrotSolidCollapseEnded</c> disposes only that instance. 🔴 Mutations: the dispose dropped; the heap height not copied.</summary>
public class DpsSolidCollapseTests
{
    [Fact]
    public void A_solid_collapse_is_copied_a_late_joiner_gets_it_and_the_end_disposes_only_that_instance()
    {
        uint domain = Watch.NewDomain();
        using var rig = new Rig(domain);
        rig.Send(new HrotSolidCollapse("solid-yard/Garage 1", 12.5, HrotBreachCause.Detonation, new HrotVec3(103, 39.75, 1.5), 0.468f));
        rig.Send(new HrotSolidCollapse("solid-yard/Shed 1", 13.0, HrotBreachCause.Ram, new HrotVec3(0, 0, 0), 0.414f));
        using var late = new Watch.Watch<D.SolidCollapse>(domain, "station-1", c => c.Key);   // joins AFTER the writes
        Assert.True(late.Until(w => w.Alive.ContainsKey("solid-yard/Garage 1") && w.Alive.ContainsKey("solid-yard/Shed 1")));
        var g = late.Alive["solid-yard/Garage 1"];
        Assert.Equal((12.5, D.BreachCause.BreachCauseDetonation, 103.0, 39.75, 1.5, 0.468f), (g.CollapsedAt, g.CollapseCause, g.CollapseBlast.X, g.CollapseBlast.Y, g.CollapseBlast.Z, g.RubbleHeight));
        Assert.Equal((D.BreachCause.BreachCauseRam, 0.414f), (late.Alive["solid-yard/Shed 1"].CollapseCause, late.Alive["solid-yard/Shed 1"].RubbleHeight));

        rig.Send(new HrotSolidCollapseEnded("solid-yard/Garage 1"));   // a seek back before the garage fell
        Assert.True(late.Until(w => !w.Alive.ContainsKey("solid-yard/Garage 1")));
        Assert.True(late.Alive.ContainsKey("solid-yard/Shed 1"));
        rig.Send(new HrotSolidCollapseEnded("solid-yard/Garage 1"));   // twice: nothing happens
        rig.Send(new HrotSolidCollapse(string.Empty, 1.0, HrotBreachCause.Ram, default, 0f));   // no key: not written
        rig.Send(new HrotSolidCollapse("solid-yard/" + new string('x', 300), 1.0, HrotBreachCause.Ram, default, 0f));
        Assert.True(late.Until(w => w.Alive.Count == 2));
        Assert.Contains(late.Alive.Keys, k => k.Length == DpsSolidCollapseOutbound.MaxKey);
    }
}

/// <summary>DD-042 (T-098) in the plugin, over real DDS: the host's <c>HrotFelledTrees</c> becomes a keyed state instance per ground cell on the world partition (keys, time, yaw and the fall flag copied, a changed list a new sample of the same
/// instance), a late joiner gets every cell (transient-local), <c>HrotFelledTreesEnded</c> disposes only that cell. 🔴 Mutations: the dispose dropped; the fall not copied.</summary>
public class DpsFelledTreesTests
{
    [Fact]
    public void A_cells_felled_trees_are_copied_a_late_joiner_gets_them_a_change_is_a_new_sample_and_the_end_disposes_only_that_cell()
    {
        uint domain = Watch.NewDomain();
        using var rig = new Rig(domain);
        rig.Send(new HrotFelledTrees("1,0", [new HrotFelledTree(7000, 500, 12.5, 1.25f, true), new HrotFelledTree(7500, 700, 0, 0, false)]));
        rig.Send(new HrotFelledTrees("-1,-1", [new HrotFelledTree(-3000, -400, 6.0, -0.5f, true)]));
        using var late = new Watch.Watch<D.FelledTrees>(domain, "station-1", c => c.Cell);   // joins AFTER the writes
        Assert.True(late.Until(w => w.Alive.ContainsKey("1,0") && w.Alive.ContainsKey("-1,-1")));
        var t = late.Alive["1,0"].Trees;
        Assert.Equal((7000, 500, 12.5, 1.25f, true), (t[0].X, t[0].Y, t[0].FelledAt, t[0].FallYaw, t[0].HasFall));
        Assert.Equal((7500, 700, 0.0, 0f, false), (t[1].X, t[1].Y, t[1].FelledAt, t[1].FallYaw, t[1].HasFall));

        rig.Send(new HrotFelledTrees("1,0", [new HrotFelledTree(7000, 500, 12.5, 1.25f, true), new HrotFelledTree(7500, 700, 0, 0, false), new HrotFelledTree(7600, 710, 20.0, 3f, true)]));
        Assert.True(late.Until(w => w.Alive["1,0"].Trees.Count == 3));
        Assert.Equal(2, late.Alive.Count);   // the same instance, not a third

        rig.Send(new HrotFelledTreesEnded("1,0"));   // a seek back before the first felling
        Assert.True(late.Until(w => !w.Alive.ContainsKey("1,0")));
        Assert.True(late.Alive.ContainsKey("-1,-1"));
        rig.Send(new HrotFelledTreesEnded("1,0"));   // twice: nothing happens
        rig.Send(new HrotFelledTrees("2,2", [new HrotFelledTree(1, 2, double.NaN, float.PositiveInfinity, true)]));   // not finite: sent as no fall
        Assert.True(late.Until(w => w.Alive.ContainsKey("2,2")));
        Assert.False(late.Alive["2,2"].Trees[0].HasFall);
    }
}

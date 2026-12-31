using DISnet;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using EngineConfiguration = SimNetGateway.Engine.GatewayConfiguration;

namespace SimNetGateway.Gateway.HrotDis.Tests;

/// <summary>The profile and the configurations registry (R-051, R-052): ports, modules, the configuration decides what runs.</summary>
public class ProfileTests
{
    [Fact]
    public void The_registry_builds_the_profile_from_a_gateway_configuration()
    {
        Assert.Equal("hrot-dis/default", HrotDisConfigurations.Default.Name);
        Assert.IsType<HrotDisProfile>(HrotDisConfigurations.Default.Profile);
        Assert.Contains(HrotDisConfigurations.Default, HrotDisConfigurations.All);
        var settings = Assert.IsType<HrotDisSettings>(HrotDisConfigurations.Default.Settings);
        Assert.True(settings.Config.DisRuns);
        Assert.Equal(1, settings.Config.Dis!.ExerciseId);

        var config = GatewayConfiguration.CreateDefault(9);
        var built = HrotDisConfigurations.For(config, "mine");
        Assert.Equal("mine", built.Name);
        Assert.Same(config, Assert.IsType<HrotDisSettings>(built.Settings).Config);
        Assert.Equal("hrot-dis", built.Profile.Name);
    }

    [Fact]
    public void The_default_configuration_builds_a_gateway_with_the_hrot_and_dis_ports()
    {
        var builder = HrotDisConfigurations.Default.CreateBuilder(new ManualClock());
        var hrot = builder.RequireInbound("hrot");
        var dis = builder.RequireInbound("dis");
        builder.BindInbound("hrot", new InMemoryInbound(hrot.Source, "hrot"));
        builder.BindInbound("dis", new InMemoryInbound(dis.Source, "dis"));
        builder.BindOutbound<IGatewayToHrotMessage>("hrot", new InMemoryOutbound<IGatewayToHrotMessage>());
        builder.BindOutbound<Pdu>("dis", new InMemoryOutbound<Pdu>());
        var binding = builder.Build();
        Assert.Empty(binding.Validation.Errors);
        Assert.Equal(["hrot", "dis"], binding.InboundPorts.Select(p => p.Name).ToArray());
        Assert.Equal(["dis", "hrot"], binding.OutboundPorts.Select(p => p.Name).Order().ToArray());
        Assert.Equal(typeof(IGatewayToHrotMessage), binding.OutboundPorts.Single(p => p.Name == "hrot").MessageType);
        Assert.Equal(typeof(Pdu), binding.OutboundPorts.Single(p => p.Name == "dis").MessageType);
    }

    [Fact]
    public void A_wrongly_typed_dis_channel_is_a_build_problem()
    {
        var builder = HrotDisConfigurations.Default.CreateBuilder(new ManualClock());
        var hrot = builder.RequireInbound("hrot");
        var dis = builder.RequireInbound("dis");
        builder.BindInbound("hrot", new InMemoryInbound(hrot.Source, "hrot"));
        builder.BindInbound("dis", new InMemoryInbound(dis.Source, "dis"));
        builder.BindOutbound<IGatewayToHrotMessage>("hrot", new InMemoryOutbound<IGatewayToHrotMessage>());
        builder.BindOutbound<string>("dis", new InMemoryOutbound<string>());
        Assert.Throws<GatewayBuildException>(() => builder.Build());
    }

    [Fact]
    public void Without_a_dis_section_there_are_no_dis_ports()
    {
        var config = GatewayConfiguration.CreateDefault() with { Dis = null, Hla = new HlaConfiguration { Federation = "F" } };
        var h = new HrotDisHarness(config);
        // the HLA side runs (T-024, DD-009): its "rpr" port is declared, the dis ports are not
        Assert.Equal(["hrot", "rpr"], h.Binding.InboundPorts.Select(p => p.Name).Order().ToArray());
        Assert.Equal(["hrot", "rpr"], h.Binding.OutboundPorts.Select(p => p.Name).Order().ToArray());
        Assert.Null(h.DisOut);
        // the HROT half still works
        h.GoLive();
        h.HrotStep(HrotDisHarness.State(1, new HrotVec3(1, 2, 3)));
        Assert.NotNull(h.EntityOfHrot(1));
    }

    [Fact]
    public void A_disabled_dis_side_declares_no_dis_ports_either()
    {
        var config = GatewayConfiguration.CreateDefault() with
        {
            Dis = new DisConfiguration { ExerciseId = 1, Enabled = false },
            Hla = new HlaConfiguration { Federation = "F" },
        };
        var h = new HrotDisHarness(config);
        Assert.Equal(["hrot", "rpr"], h.Binding.InboundPorts.Select(p => p.Name).Order().ToArray());
    }

    [Fact]
    public void A_configuration_without_a_running_side_is_not_instantiated()
    {
        var none = GatewayConfiguration.CreateDefault() with { Dis = new DisConfiguration { ExerciseId = 1, Enabled = false } };
        var ex = Assert.Throws<InvalidOperationException>(() => HrotDisConfigurations.For(none).CreateBuilder(new ManualClock()));
        Assert.Contains("not instantiated", ex.Message);
        Assert.Throws<InvalidOperationException>(() => HrotDisConfigurations.For(new GatewayConfiguration(new SharedConfiguration(), new HrotConfiguration(), null, null)).CreateBuilder(new ManualClock()));
    }

    [Fact]
    public void The_gateway_builds_without_validation_errors_and_every_message_of_the_contract_has_a_handler()
    {
        var h = new HrotDisHarness();
        Assert.Empty(h.Binding.Validation.Errors);
        h.GoLive();
        var messages = new IHrotToGatewayMessage[]
        {
            HrotOrigin.Utm(50, 14, 300, 1),
            new HrotSession(ClusterPhase.Live, true, 1, 0),
            HrotDisHarness.State(1),
            new HrotTurretPose(1, 1, 0, 0),
            new HrotPersonDetail(1, HrotStance.Standing, 1f, HrotHeldItem.None, 0, HrotVec3.Zero, false, 0f, HrotGesture.None, HrotAction.None, 0, HrotActionState.None, 0, 0,
                HrotSeatRole.None, HrotCarryMode.None),
            new HrotEffect(HrotEffectKind.Explosion, HrotEffectSize.Small, HrotEffectSurface.Ground, 0, 0, HrotVec3.Zero, HrotQuat.Identity, 0, 0, 1f, 1f),
            new HrotPersonAppearance(1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, "", "", "", "", "", "", "", "", false, false, false, false, false, false, false, false, 0f, 0f, 0f, 0, 0),
            new HrotVehicleLook(1, HrotKillKind.None, false, false, false, 0, [], []),
            new HrotFire(1, 0, 501, 0, default, default, 1),
            new HrotDetonation(1, 0, 501, 0, default, default),
            new HrotRound(1, 501, 0, default, false, -1f, false),
            new HrotMunitionLook(501, HrotMunitionShape.Shell, 0.1f, 0.03f, 0xFFFFFFFF, false, true, 0xFF9A30FF, false, false),
            new HrotFlameJet(1, 0, default, 0, 10f, 0.1f, 1f, 0.0, 5f),
            new HrotFlameJetRemoved(1, 0),
            new HrotLiquidStream(1, true, HrotStreamKind.Water, 0, HrotStreamLanding.Ground, HrotVec3.Zero, new HrotVec3(10, 0, 5), 1f, new HrotVec3(10, 0, 0), "", -1, 8f, 1f, 0f, 0f, 0.05f),
            new HrotLiquidStreamRemoved(1),
            new HrotStrike(1.0, 1, 2, HrotMeleeWeapon.MeleeBite),
            new HrotFireSpots(1, []),
            new HrotGroundMarks(1, []),
            new HrotManDowned(1.0, 1, 0, 0, HrotInjury.Dead, 0, 2),
            new HrotPlayerMessage(1, 0, HrotMessageAddress.All, 0, "x", 1f, 0, 1.0, 0),
            new HrotStatus(1, HrotObjectiveRole.Objective, HrotObjectiveState.Active, HrotTriggerState.Disarmed, false, 1, 0, 0, 0f, 0f, 0f, 0f, 0f, 0.0, "", "", "", "", 0, false, false, 0f, 0, 0, 0, 0f, 0f, 0.0, false, 0, default, 0f, false, 0, 0),
            new HrotStatusRemoved(1),
            new HrotExercise(HrotExercisePhase.Running, 0.0, "", default, default, default),
            new HrotTypeRecord(501, "T", "a/b", "1:1:225:1:1:3:0", "{}"),
            new HrotAnimal(1, HrotAnimalMode.Calm, 0, false, false, false, 0, 0, 0, HrotFlockMode.Unknown),
            new HrotBuildingDamage("range/H1", true, [], []),
            new HrotGroundDamage("0,0", []),
            new HrotCarried(1, 2, 3, true),
            new HrotCloud(1, HrotCloudKind.Smoke, 1.0, HrotVec3.Zero, HrotVec3.Zero, 5f, 6f, 0.1f, 0.0, 60f),
            new HrotCloudEnded(1),
            new HrotDeck(1, HrotDeckKind.Assault, 34f, 4f, 1.5f, []),
            new HrotDeckEnded(1),
            new HrotObstacle(1, 2f, 1f, 1f),
            new HrotObstacleEnded(1),
            new HrotLaser(1, HrotVec3.Zero, new HrotVec3(1, 0, 0), 2, false, 0f, 0.2f, 0f, 0f, 10000f, []),
            new HrotLaserEnded(1),
            new HrotTargetState(1, HrotTargetKind.PopUp, true, 4.5, 2, HrotTargetDownReason.None, true),
            new HrotTargetStateEnded(1),
            new HrotTargetHoles(1, [new HrotTargetHole(1, 31f, -12f, 2, 3.5, "10", 10)]),
            new HrotTargetHolesEnded(1),
            new HrotHitMarks(1, 1, [new HrotHitMark(0, HrotBodyPart.Torso, 0.1f, 0f, -0.2f, 1, HrotHitMarkKind.Bullet)]),
            new HrotHitMarksEnded(1),
            new HrotDoorState("range/H1/d1", HrotDoorStateKind.Open, 2.5),
            new HrotSolidCollapse("range/Garage 1", 3.5, HrotBreachCause.Detonation, new HrotVec3(1, 2, 3), 0.468f),
            new HrotSolidCollapseEnded("range/Garage 1"),
            new HrotFelledTrees("1,0", [new HrotFelledTree(7000, 500, 12.5, 1.25f, true)]),
            new HrotFelledTreesEnded("1,0"),
            new HrotTerrainPart("g/0", HrotTerrainPartKind.Wall, [new HrotVec3(0, 0, 0), new HrotVec3(5, 0, 0)], false, 1f, 0.6f, 0f, 0, "sandbags", "", "", 0f, 0f, 0f, ""),
            new HrotTerrainPartRemoved("g/0"),
            new HrotHeightPatch("g/1#0", 0, 0, 1f, 1, 1, [0f], [255]),
            new HrotHeightPatchRemoved("g/1#0"),
            new HrotBuildingPanels("range/H", "H", "house-2f", 0f, 1, [new HrotBuildingPanel(0, 0, 5, 0, 0f, 3f, 0.3f, 0, "brick", 0, 1)], [new HrotBuildingOpening(HrotOpeningKind.Door, 1f, 1f, 0f, 2.1f, false, "range/H/d1")], [new HrotBuildingWalkable(HrotWalkableKind.Slab, 0, 3, 0, 3)], [new HrotVec3(0, 0, 0), new HrotVec3(5, 0, 0), new HrotVec3(5, 4, 0)], [0, 1, 2]),
            new HrotBuildingPanelsRemoved("range/H"),
            new HrotMover(1, HrotMoverKind.Car, 8851, 0xFF, 0, 4f, 2f, HrotMoverSource.Sumo),
            new HrotMoverRemoved(1),
            new HrotMoverTracks(1.0, []),
            new HrotTrafficLight(1, default, 0f, HrotTrafficLightState.Red),
            new HrotTrafficLightRemoved(1),
            new HrotView(HrotViewSource.None, HrotViewMode.Unknown, 0, 0f, 0f, default, HrotQuat.Identity, 0f, "", 0.0),
            new HrotImpact(0.0, default, default, HrotEffectSurface.Unknown, HrotImpactKind.Stopped, 0, 0, ""),
            new HrotEntityRemoved(1),
            new HrotClockAnchor(false, 1, 1.0, 1f, 0f, 0),
            new HrotStep(1, 0.05f, 1.0, 1f, 0),
            new HrotJump(1, 1.0, 1f),
            new HrotTerrain("t", "b", "o"),
            new HrotEntityStatus(1, "", 60f, 100f, 0, 0, -1f, 0f, -1f, HrotMindBand.None),
            new HrotEntityStatusRemoved(1),
            new HrotUtterance(1, "Talk", 0, 1.0),
            new HrotReport(1, 0, 2, 0, 1, 1, 1, 0, 0, 0, 0, 0, false, 1.0),
            new HrotOrder(1, 2, "Attack", 1.0),
            new HrotAmbience(1, "battle.distant", 0.5f, false, HrotVec3.Zero, 0f, 0.0),
            new HrotAmbienceRemoved(1),
            new HrotWeather(1, null, 0f, 0f, 0f, 0f, 0, 0f, 20000f, 0f, 0f, 0, 0f, 15f, 0.6f),
            new HrotWeatherRemoved(1),
            new HrotScenarioClock(1),
            new HrotThermalModel("hrot-thermal/1", default, [], [], []),
            new HrotThermalForcing(1, 1, 50.0, 14.0, 1f, 1f, 14f, 0f, 1f),
            new HrotThermalForcingEnded(1),
            new HrotThermalType(1, true, 0.3f, 1f, 0.05f, 0.02f, 5f, HrotHeatMarkEnd.Rear, HrotHeatPowerClass.Tank),
            new HrotHeatDrivers(1, HrotHeatSource.Idle, 1.0, 1.0, double.NaN, HrotHeatMount.None, HrotHeatMount.None, HrotHeatMount.None, HrotHeatMount.None),
            new HrotHeatDriversEnded(1),
        };
        Assert.Equal(typeof(IHrotToGatewayMessage).Assembly.GetExportedTypes().Count(t => !t.IsInterface && typeof(IHrotToGatewayMessage).IsAssignableFrom(t)), messages.Length);
        foreach (var message in messages)
        {
            switch (message)
            {
                case HrotOrigin m: h.HrotStep(m); break;
                case HrotSession m: h.HrotStep(m); break;
                case HrotEntityState m: h.HrotStep(m); break;
                case HrotTurretPose m: h.HrotStep(m); break;
                case HrotPersonDetail m: h.HrotStep(m); break;
                case HrotEffect m: h.HrotStep(m); break;
                case HrotPersonAppearance m: h.HrotStep(m); break;
                case HrotVehicleLook m: h.HrotStep(m); break;
                case HrotFire m: h.HrotStep(m); break;
                case HrotDetonation m: h.HrotStep(m); break;
                case HrotEntityRemoved m: h.HrotStep(m); break;
                case HrotRound m: h.HrotStep(m); break;
                case HrotMunitionLook m: h.HrotStep(m); break;
                case HrotFlameJet m: h.HrotStep(m); break;
                case HrotFlameJetRemoved m: h.HrotStep(m); break;
                case HrotLiquidStream m: h.HrotStep(m); break;
                case HrotLiquidStreamRemoved m: h.HrotStep(m); break;
                case HrotStrike m: h.HrotStep(m); break;
                case HrotFireSpots m: h.HrotStep(m); break;
                case HrotGroundMarks m: h.HrotStep(m); break;
                case HrotManDowned m: h.HrotStep(m); break;
                case HrotPlayerMessage m: h.HrotStep(m); break;
                case HrotStatus m: h.HrotStep(m); break;
                case HrotStatusRemoved m: h.HrotStep(m); break;
                case HrotExercise m: h.HrotStep(m); break;
                case HrotTypeRecord m: h.HrotStep(m); break;
                case HrotAnimal m: h.HrotStep(m); break;
                case HrotBuildingDamage m: h.HrotStep(m); break;
                case HrotGroundDamage m: h.HrotStep(m); break;
                case HrotCarried m: h.HrotStep(m); break;
                case HrotCloud m: h.HrotStep(m); break;
                case HrotCloudEnded m: h.HrotStep(m); break;
                case HrotDeck m: h.HrotStep(m); break;
                case HrotDeckEnded m: h.HrotStep(m); break;
                case HrotLaser m: h.HrotStep(m); break;
                case HrotLaserEnded m: h.HrotStep(m); break;
                case HrotTargetState m: h.HrotStep(m); break;
                case HrotTargetStateEnded m: h.HrotStep(m); break;
                case HrotTargetHoles m: h.HrotStep(m); break;
                case HrotTargetHolesEnded m: h.HrotStep(m); break;
                case HrotHitMarks m: h.HrotStep(m); break;
                case HrotHitMarksEnded m: h.HrotStep(m); break;
                case HrotDoorState m: h.HrotStep(m); break;
                case HrotSolidCollapse m: h.HrotStep(m); break;
                case HrotSolidCollapseEnded m: h.HrotStep(m); break;
                case HrotFelledTrees m: h.HrotStep(m); break;
                case HrotFelledTreesEnded m: h.HrotStep(m); break;
                case HrotTerrainPart m: h.HrotStep(m); break;
                case HrotTerrainPartRemoved m: h.HrotStep(m); break;
                case HrotHeightPatch m: h.HrotStep(m); break;
                case HrotHeightPatchRemoved m: h.HrotStep(m); break;
                case HrotBuildingPanels m: h.HrotStep(m); break;
                case HrotBuildingPanelsRemoved m: h.HrotStep(m); break;
                case HrotObstacle m: h.HrotStep(m); break;
                case HrotObstacleEnded m: h.HrotStep(m); break;
                case HrotMover m: h.HrotStep(m); break;
                case HrotMoverRemoved m: h.HrotStep(m); break;
                case HrotMoverTracks m: h.HrotStep(m); break;
                case HrotTrafficLight m: h.HrotStep(m); break;
                case HrotTrafficLightRemoved m: h.HrotStep(m); break;
                case HrotView m: h.HrotStep(m); break;
                case HrotImpact m: h.HrotStep(m); break;
                case HrotClockAnchor m: h.HrotStep(m); break;
                case HrotJump m: h.HrotStep(m); break;
                case HrotStep m: h.HrotStep(m); break;
                case HrotTerrain m: h.HrotStep(m); break;
                case HrotEntityStatus m: h.HrotStep(m); break;
                case HrotEntityStatusRemoved m: h.HrotStep(m); break;
                case HrotUtterance m: h.HrotStep(m); break;
                case HrotReport m: h.HrotStep(m); break;
                case HrotOrder m: h.HrotStep(m); break;
                case HrotAmbience m: h.HrotStep(m); break;
                case HrotAmbienceRemoved m: h.HrotStep(m); break;
                case HrotWeather m: h.HrotStep(m); break;
                case HrotWeatherRemoved m: h.HrotStep(m); break;
                case HrotScenarioClock m: h.HrotStep(m); break;
                case HrotThermalModel m: h.HrotStep(m); break;
                case HrotThermalForcing m: h.HrotStep(m); break;
                case HrotThermalForcingEnded m: h.HrotStep(m); break;
                case HrotThermalType m: h.HrotStep(m); break;
                case HrotHeatDrivers m: h.HrotStep(m); break;
                case HrotHeatDriversEnded m: h.HrotStep(m); break;
                default: throw new InvalidOperationException(message.GetType().Name);
            }
        }

        Assert.Equal(0, h.Engine.Diagnostics.UnhandledMessages);
    }

    /// <summary>A message the contract might grow: neither handled by a module of the profile nor on its ignore list.</summary>
    private readonly record struct HrotFutureMessage(int Id) : IHrotToGatewayMessage;

    [Fact]
    public void Every_message_of_the_contract_is_handled_or_on_the_ignore_list_and_a_new_one_is_neither()
    {
        // the messages a module of the profile acts on; everything else of the contract must be on the one ignore list
        Type[] handled =
        [
            typeof(HrotOrigin), typeof(HrotSession), typeof(HrotEntityState), typeof(HrotEntityRemoved), typeof(HrotTurretPose), typeof(HrotFire), typeof(HrotDetonation),
        ];
        var contract = typeof(IHrotToGatewayMessage).Assembly.GetExportedTypes()
            .Where(t => !t.IsInterface && typeof(IHrotToGatewayMessage).IsAssignableFrom(t)).ToArray();
        Assert.Equal(contract.Select(t => t.Name).Order(), handled.Concat(HrotIgnoredIngress.Types).Select(t => t.Name).Order());
        Assert.Empty(handled.Intersect(HrotIgnoredIngress.Types));
        Assert.Equal(HrotIgnoredIngress.Types.Count, HrotIgnoredIngress.Types.Distinct().Count());

        // a message that is neither stays counted as unhandled
        var h = new HrotDisHarness();
        h.GoLive();
        h.HrotStep(new HrotFutureMessage(1));
        Assert.Equal(1, h.Engine.Diagnostics.UnhandledCount(typeof(HrotFutureMessage)));
        Assert.Equal(1, h.Engine.Diagnostics.UnhandledMessages);
    }

    [Fact]
    public void Each_message_kind_has_its_own_small_module()
    {
        var h = new HrotDisHarness();
        var modules = h.Engine.Rules.Select(r => r.Module).Distinct().ToList();
        string[] expected =
        [
            nameof(ReplicaStateEgress), nameof(ReplicaRemovedEgress), nameof(InjectFireEgress), nameof(InjectDetonationEgress), nameof(TimeRequestEgress),
        ];
        foreach (var name in expected)
        {
            Assert.Contains(name, modules);
        }

        Assert.Equal(["ReplicaStateEgress/Rebase", "ReplicaStateEgress/Reconcile", "ReplicaStateEgress/State"],
            h.Engine.Rules.Where(r => r.Module == nameof(ReplicaStateEgress)).Select(r => r.FullName).Order().ToArray());
    }

    [Fact]
    public void The_hrot_id_allocator_port_is_the_injected_one()
    {
        var allocator = new HrotIdRangeAllocator(7_000, 7_001);
        var builder = HrotDisConfigurations.For(GatewayConfiguration.CreateDefault(), "x", allocator).CreateBuilder(new ManualClock());
        var map = (IdentityMap<int>)builder.Identities.Find("hrot.entity")!;
        Assert.Same(allocator, map.Allocator);

        var defaults = HrotDisConfigurations.Default.CreateBuilder(new ManualClock());
        var defaultMap = (IdentityMap<int>)defaults.Identities.Find("hrot.entity")!;
        Assert.IsType<HrotIdRangeAllocator>(defaultMap.Allocator);
        Assert.NotSame(map.Allocator, defaultMap.Allocator);
        // two gateways built from the static default do not share an allocator
        var again = (IdentityMap<int>)HrotDisConfigurations.Default.CreateBuilder(new ManualClock()).Identities.Find("hrot.entity")!;
        Assert.NotSame(defaultMap.Allocator, again.Allocator);
    }

    [Fact]
    public void The_schema_registers_the_attributes_and_events_of_the_design_with_stable_ids()
    {
        var h = new HrotDisHarness();
        var s = h.Schema;
        var again = new PivotSchema(h.Engine.Attributes, h.Engine.EventTypes);
        Assert.Equal(s.Position, again.Position);
        var attributes = h.Engine.Attributes.ToDictionary(a => a.Name);
        (string Name, AttrKind Kind)[] expected =
        [
            ("Identity.EntityType", AttrKind.Int), ("Identity.Marking", AttrKind.String), ("Identity.Force", AttrKind.Int),
            ("Spatial.Position", AttrKind.Vec3), ("Spatial.Orientation", AttrKind.Vec3), ("Spatial.Velocity", AttrKind.Vec3),
            ("Spatial.Acceleration", AttrKind.Vec3), ("Spatial.AngularVelocity", AttrKind.Vec3), ("Spatial.DrAlgorithm", AttrKind.Int),
            ("Spatial.StateTime", AttrKind.Double), ("Status.Damage", AttrKind.Int), ("Status.Deactivated", AttrKind.Bool),
            ("Articulation.Parts", AttrKind.Object), ("Structure.Parent", AttrKind.EntityRef), ("Hrot.TkbType", AttrKind.Int),
            ("Hrot.Health", AttrKind.Vec3), ("Hrot.OwnerNode", AttrKind.Int), ("Hrot.MasterFlags", AttrKind.Int),
            ("Event.Id", AttrKind.Object), ("Event.Firing", AttrKind.EntityRef), ("Event.Target", AttrKind.EntityRef),
            ("Event.MunitionEntity", AttrKind.EntityRef), ("Event.MunitionType", AttrKind.Int), ("Event.MunitionTkb", AttrKind.Int),
            ("Event.Warhead", AttrKind.Int), ("Event.Fuse", AttrKind.Int), ("Event.Quantity", AttrKind.Int), ("Event.Rate", AttrKind.Int),
            ("Event.Location", AttrKind.Vec3), ("Event.Velocity", AttrKind.Vec3), ("Event.Range", AttrKind.Double),
            ("Event.RelativeLocation", AttrKind.Vec3), ("Event.Result", AttrKind.Int),
        ];
        foreach (var (name, kind) in expected)
        {
            Assert.True(attributes.TryGetValue(name, out var def), name + " is not registered");
            Assert.Equal(kind, def!.Kind);
        }

        Assert.Equal(AttrOptions.SpatialIndex, attributes["Spatial.Position"].Options);
        Assert.Equal(1000.0, attributes["Spatial.Position"].CellSize);
        Assert.Equal(AttrOptions.IndexReferences, attributes["Structure.Parent"].Options);
        Assert.Equal("WeaponFire", h.Engine.EventTypes.NameOf(s.WeaponFire));
        Assert.Equal("MunitionDetonation", h.Engine.EventTypes.NameOf(s.MunitionDetonation));
    }
}

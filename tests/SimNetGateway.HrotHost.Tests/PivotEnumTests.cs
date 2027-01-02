using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// T-080: HROT's enumerations reach the pivot as the pivot's ENUMS, mapped BY MEMBER NAME (never by number) through <see cref="PivotEnum{TPivot}"/>. Properties checked on every pair: a HROT member goes to the pivot member of
/// the same name (or the one named by a rename row: Entry to Entered, FixedKey to Fixed, Huge to Large ...), a member the pivot does not have goes to the pivot's unknown / none value (never to another member), every pivot member
/// except its own unknown / none values is the target of some HROT member (no dead mirror member), and a lookup allocates nothing.
/// </summary>
public class PivotEnumTests
{
    /// <summary>DD-053 (R-191): an undeclared value makes CycloneDDS drop the whole PersonState, so every HROT crossing kind must be in the contract's enum, by name and number.</summary>
    [Fact]
    public void Every_HROT_traversal_kind_is_declared_on_the_wire_by_name_and_number()
    {
        var wire = Enum.GetValues<SimNetGateway.Protocol.DdsPlayer.TraversalKind>().ToDictionary(k => k.ToString(), k => (int)k);
        foreach (var kind in Enum.GetValues<Fdp.Toolkit.Navigation.TraversalKind>())
        {
            string name = "TraversalKind" + kind;
            Assert.True(wire.TryGetValue(name, out int number), $"the DPS TraversalKind lacks HROT's {kind} ({(int)kind})");
            Assert.Equal((int)kind, number);
        }

        Assert.Equal(Enum.GetValues<SimNetGateway.Protocol.DdsPlayer.VehicleSide>().Select(v => ((int)v, v.ToString())), Enum.GetValues<HrotVehicleSide>().Select(v => ((int)v, "VehicleSide" + v)));
    }

    /// <summary>DD-051 section 12: the gesture and the held item the same way - every HROT member is declared on DPS (and in the pivot) by name and number.</summary>
    [Fact]
    public void Every_HROT_gesture_and_held_item_is_declared_on_the_wire_by_name_and_number()
    {
        Declared<Fdp.Toolkit.Combat.GestureKind, HrotGesture, SimNetGateway.Protocol.DdsPlayer.Gesture>("Gesture");
        Declared<Fdp.Toolkit.Combat.Components.HeldItemKind, HrotHeldItem, SimNetGateway.Protocol.DdsPlayer.HeldItem>("HeldItem");

        static void Declared<THrot, TPivot, TWire>(string prefix)
            where THrot : struct, Enum
            where TPivot : struct, Enum
            where TWire : struct, Enum
        {
            var wire = Enum.GetValues<TWire>().ToDictionary(v => v.ToString(), v => Convert.ToInt32(v));
            var pivot = Enum.GetValues<TPivot>().ToDictionary(v => v.ToString(), v => Convert.ToInt32(v));
            foreach (var value in Enum.GetValues<THrot>())
            {
                int number = Convert.ToInt32(value);
                Assert.True(wire.TryGetValue(prefix + value, out int onWire) && onWire == number, $"DPS {typeof(TWire).Name} lacks HROT's {value} ({number})");
                Assert.True(pivot.TryGetValue(value.ToString(), out int inPivot) && inPivot == number, $"the pivot {typeof(TPivot).Name} lacks HROT's {value} ({number})");
            }
        }
    }

    private static readonly (Type Hrot, Type Pivot)[] Pairs =
    [
        (typeof(Fdp.Toolkit.Combat.GestureKind), typeof(HrotGesture)),
        (typeof(Fdp.Toolkit.Combat.Components.HeldItemKind), typeof(HrotHeldItem)),
        (typeof(Fdp.Toolkit.Tkb.Domain.WeaponCategory), typeof(HrotWeaponCategory)),
        (typeof(Fdp.Toolkit.Civilians.CivilianMode), typeof(HrotCivilianMode)),
        (typeof(Fdp.Toolkit.Tkb.Domain.SeatPose), typeof(HrotSeatPose)),
        (typeof(Hrot.Look.Effects.EffectSurface), typeof(HrotEffectSurface)),
        (typeof(Fdp.Toolkit.Tkb.Domain.EffectKind), typeof(HrotEffectKind)),
        (typeof(Hrot.Core.Tkb.EffectTkbCatalog.CalibreClass), typeof(HrotEffectSize)),
        (typeof(Fdp.Toolkit.Combat.Components.DestructionKind), typeof(HrotKillKind)),
        (typeof(Fdp.Toolkit.Tkb.Domain.MunitionShape), typeof(HrotMunitionShape)),
        (typeof(Fdp.Toolkit.Terrain.HeatMarkKind), typeof(HrotHeatMarkKind)),
        (typeof(Fdp.Toolkit.Terrain.HeatMarkEnd), typeof(HrotHeatMarkEnd)),
        (typeof(Fdp.Toolkit.Perception.Signatures.HeatSourceState), typeof(HrotHeatSource)),
        (typeof(Fdp.Toolkit.Terrain.ThermalPowerClass), typeof(HrotHeatPowerClass)),
        (typeof(Fdp.Toolkit.Combat.InjuryState), typeof(HrotInjury)),
        (typeof(Fdp.Toolkit.Animals.AnimalMode), typeof(HrotAnimalMode)),
        (typeof(Fdp.Toolkit.Animals.FlockMode), typeof(HrotFlockMode)),
        (typeof(Fdp.Toolkit.Terrain.BreachKind), typeof(HrotBreachKind)),
        (typeof(Fdp.Toolkit.Terrain.BreachCause), typeof(HrotBreachCause)),
        (typeof(Fdp.Toolkit.Terrain.CraterKind), typeof(HrotCraterKind)),
        (typeof(Fdp.Toolkit.Combat.ImpactKind), typeof(HrotImpactKind)),
        (typeof(Hrot.Map.Common.Components.CameraSource), typeof(HrotViewSource)),
        (typeof(Hrot.Map.Common.Components.CameraMode), typeof(HrotViewMode)),
        (typeof(Fdp.Toolkit.ScenarioRules.ObjectiveRole), typeof(HrotObjectiveRole)),
        (typeof(Fdp.Toolkit.ScenarioRules.ObjectiveState), typeof(HrotObjectiveState)),
        (typeof(Fdp.Toolkit.ScenarioRules.TriggerState), typeof(HrotTriggerState)),
        (typeof(Fdp.Toolkit.ScenarioRules.ExercisePhase), typeof(HrotExercisePhase)),
        (typeof(Fdp.Toolkit.ScenarioRules.SideOutcome), typeof(HrotSideOutcome)),
        (typeof(Fdp.Toolkit.Behavior.Possession.UseVerbKind), typeof(HrotUseVerb)),
        (typeof(Fdp.Toolkit.Behavior.Possession.UseReason), typeof(HrotUseReason)),
        (typeof(Fdp.Toolkit.Behavior.Possession.UseOutcome), typeof(HrotUseOutcome)),
        (typeof(Fdp.Toolkit.Combat.OperatorFireMode), typeof(HrotFireMode)),
        (typeof(Fdp.Toolkit.Perception.Radar.RadarWarningLevel), typeof(HrotRadarWarningLevel)),
        (typeof(Fdp.Toolkit.Tkb.Domain.GuidanceKind), typeof(HrotMissileSeeker)),
        (typeof(Hrot.UI.Common.Map3D.BridgeLayerState), typeof(HrotBridgeLayer)),
        (typeof(Fdp.Toolkit.Terrain.TerrainWalkableKind), typeof(HrotDeckPartKind)),
        (typeof(Fdp.Toolkit.Behavior.Devices.ViewSensor), typeof(HrotViewSensor)),
        (typeof(Fdp.Toolkit.Tkb.Domain.DeviceElementKind), typeof(HrotDeviceElementKind)),
        (typeof(Fdp.Toolkit.Tkb.Domain.DeviceWheelRole), typeof(HrotDeviceWheelRole)),
        (typeof(Hrot.Look.Devices.SourceGlyph), typeof(HrotSourceGlyph)),
        (typeof(Fdp.Toolkit.Diagnostics.Gizmos.PanelButtonState), typeof(HrotPanelButtonState)),
        (typeof(Fdp.Toolkit.Physics.BodyParts.HitMarkKind), typeof(HrotHitMarkKind)),
        (typeof(Fdp.Toolkit.Physics.BodyParts.MarkFrame), typeof(HrotMarkFrame)),
        (typeof(Fdp.Toolkit.Terrain.TerrainDoorState), typeof(HrotDoorStateKind)),
        (typeof(Fdp.Toolkit.Terrain.ScenarioPartKind), typeof(HrotTerrainPartKind)),
        (typeof(Hrot.Training.Station.TrainingFlowState), typeof(HrotTrainingFlowState)),
        (typeof(Fdp.Toolkit.Navigation.TraversalKind), typeof(HrotTraversalKind)),
        (typeof(Fdp.Toolkit.Motion.DescentKind), typeof(HrotDescentKind)),
        (typeof(Fdp.Toolkit.Combat.FlameJets.StreamKind), typeof(HrotStreamKind)),
        (typeof(Fdp.Toolkit.Combat.StreamLanding), typeof(HrotStreamLanding)),
        (typeof(Fdp.Toolkit.Combat.MeleeWeapon), typeof(HrotMeleeWeapon)),
        (typeof(Fdp.Toolkit.Motion.DescentPhase), typeof(HrotDescentPhase)),
        (typeof(Fdp.Toolkit.Motion.CanopyKind), typeof(HrotCanopyKind)),
    ];

    /// <summary>The same rows as <c>PivotEnums.Renames</c>, restated here independently so a change of one is noticed.</summary>
    private static readonly Dictionary<(string Pivot, string Hrot), string> Renames = new()
    {
        [(nameof(HrotEffectSize), "Huge")] = "Large",
        [(nameof(HrotImpactKind), "Entry")] = "Entered",
        [(nameof(HrotImpactKind), "Exit")] = "Left",
        [(nameof(HrotImpactKind), "Stop")] = "Stopped",
        [(nameof(HrotViewMode), "FixedKey")] = "Fixed",
        [(nameof(HrotDeckPartKind), "Slab")] = "Deck",
        [(nameof(HrotEffectKind), "Decal")] = "GroundMark",
        [(nameof(HrotEffectKind), "Fire")] = "WreckFlame",
        [(nameof(HrotEffectKind), "Smoke")] = "WreckSmoke",
        [(nameof(HrotEffectKind), "Tracer")] = "Omitted",
        [(nameof(HrotEffectKind), "Flare")] = "Omitted",
        [(nameof(HrotEffectKind), "Chaff")] = "Omitted",
    };

    private static object Map(Type hrot, Type pivot, object value) =>
        typeof(PivotEnum<>).MakeGenericType(pivot).GetMethod("Of")!.MakeGenericMethod(hrot).Invoke(null, [value])!;

    [Fact]
    public void A_hrot_member_goes_to_the_pivot_member_of_its_name_and_an_unknown_one_to_the_unknown_value_never_to_another_member()
    {
        foreach (var (hrot, pivot) in Pairs)
        {
            var pivotNames = Enum.GetNames(pivot);
            string fallback = pivot == typeof(HrotKillKind) ? nameof(HrotKillKind.Unknown) : Enum.GetName(pivot, Enum.ToObject(pivot, 0))!;
            foreach (var value in Enum.GetValues(hrot))
            {
                string name = value.ToString()!;
                string want = Renames.TryGetValue((pivot.Name, name), out var renamed) ? renamed : name;
                string expected = pivotNames.Contains(want) ? want : fallback;
                Assert.True(expected == Map(hrot, pivot, value).ToString(), $"{hrot.Name}.{name} -> {pivot.Name}.{expected}");
            }
        }
    }

    [Fact]
    public void A_hrot_value_no_member_has_goes_to_the_unknown_value()
    {
        Assert.Equal(HrotKillKind.Unknown, PivotEnum<HrotKillKind>.Of((Fdp.Toolkit.Combat.Components.DestructionKind)200));
        Assert.Equal(HrotBreachCause.Unknown, PivotEnum<HrotBreachCause>.Of((Fdp.Toolkit.Terrain.BreachCause)99));
        Assert.Equal(HrotAnimalMode.Unknown, PivotEnum<HrotAnimalMode>.Of((Fdp.Toolkit.Animals.AnimalMode)250));
    }

    [Fact]
    public void Every_pivot_member_except_the_unknown_ones_is_reached_by_a_hrot_member()
    {
        foreach (var (hrot, pivot) in Pairs)
        {
            var reached = Enum.GetValues(hrot).Cast<object>().Select(v => Map(hrot, pivot, v).ToString()).ToHashSet();
            foreach (var name in Enum.GetNames(pivot))
            {
                if (Enum.Parse(pivot, name).Equals(Enum.ToObject(pivot, 0)) || name is "Unknown" or "None")
                {
                    continue;
                }

                Assert.True(reached.Contains(name), $"{pivot.Name}.{name} is never produced from {hrot.Name}");
            }
        }
    }

    [Fact]
    public void A_lookup_allocates_nothing()
    {
        var kind = Fdp.Toolkit.Combat.Components.DestructionKind.BurntOut;
        var mode = Fdp.Toolkit.Animals.AnimalMode.Alert;
        PivotEnum<HrotKillKind>.Of(kind);
        PivotEnum<HrotAnimalMode>.Of(mode);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            PivotEnum<HrotKillKind>.Of(kind);
            PivotEnum<HrotAnimalMode>.Of(mode);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"{allocated} B");
    }

    private static object Reverse(Type hrot, Type pivot, object value) =>
        typeof(HrotEnum<>).MakeGenericType(hrot).GetMethod("Of")!.MakeGenericMethod(pivot).Invoke(null, [value])!;

    /// <summary>T-081: the reverse mapper, pivot to HROT BY NAME, inverts the forward one: a pivot member reached by a HROT member goes back to a HROT member that maps to it (the same-named one when there is one), and one HROT has no member for is not found.</summary>
    [Fact]
    public void The_reverse_mapper_inverts_the_forward_one_by_name()
    {
        var hasMethod = typeof(HrotEnum<>);
        foreach (var (hrot, pivot) in Pairs)
        {
            foreach (var value in Enum.GetValues(pivot))
            {
                string name = value.ToString()!;
                var back = Reverse(hrot, pivot, value);
                bool has = (bool)hasMethod.MakeGenericType(hrot).GetMethod("Has")!.MakeGenericMethod(pivot).Invoke(null, [value])!;
                var sources = Enum.GetValues(hrot).Cast<object>().Where(h => Map(hrot, pivot, h).ToString() == name && !(Equals(Map(hrot, pivot, h), Enum.ToObject(pivot, 0)) && h.ToString() != name && !Renames.ContainsKey((pivot.Name, h.ToString()!)))).ToList();
                Assert.Equal(sources.Count > 0, has);
                if (has)
                {
                    Assert.Contains(back, sources);
                    Assert.Equal(name, Map(hrot, pivot, back).ToString());   // there and back is the identity on the pivot
                    if (sources.Any(h => h.ToString() == name))
                    {
                        Assert.Equal(name, back.ToString());   // a same-named member always wins over a renamed one
                    }
                }
            }
        }
    }

    [Fact]
    public void A_reverse_lookup_allocates_nothing()
    {
        PivotEnum<HrotUseVerb>.Of(Fdp.Toolkit.Behavior.Possession.UseVerbKind.Board);
        HrotEnum<Fdp.Toolkit.Behavior.Possession.UseVerbKind>.Of(HrotUseVerb.Board);
        HrotEnum<Fdp.Toolkit.Behavior.Possession.UseVerbKind>.Has(HrotUseVerb.Board);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            HrotEnum<Fdp.Toolkit.Behavior.Possession.UseVerbKind>.Of(HrotUseVerb.Board);
            HrotEnum<Fdp.Toolkit.Behavior.Possession.UseVerbKind>.Has(HrotUseVerb.Drop);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated == 0L, $"{allocated} B");
        Assert.Equal(Fdp.Toolkit.Behavior.Possession.UseVerbKind.Board, HrotEnum<Fdp.Toolkit.Behavior.Possession.UseVerbKind>.Of(HrotUseVerb.Board));
        Assert.False(HrotEnum<Fdp.Toolkit.Behavior.Possession.UseVerbKind>.Has((HrotUseVerb)200));
    }
}

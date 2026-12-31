using System.Reflection;
using CycloneDDS.Runtime;
using CycloneDDS.Schema;
using SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Protocol.DdsPlayer.Tests;

/// <summary>DD-039 (T-091): the three marksmanship topics are APPENDED (the old order did not move), state their rate classes and keys, and survive the wire at their bounds; <c>PlayerSlot</c> gains <c>Training</c> and <c>Trainee</c> at its end and an old slot stays valid.</summary>
public class DpsMarksmanshipTopicTests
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
    public void The_three_topics_are_appended_with_their_rate_classes_and_keys()
    {
        Assert.Equal(["DPS_TargetState", "DPS_TargetHoles", "DPS_HitMarks"], DpsProtocol.AllTopics.SkipLast(8).TakeLast(3).ToArray());
        Assert.Equal(["DPS_ThermalModel", "DPS_ThermalType", "DPS_ThermalForcing", "DPS_HeatDrivers"], DpsProtocol.AllTopics.SkipLast(11).TakeLast(4).ToArray());   // the order before did not move
        Assert.Equal(["DPS_DoorState", "DPS_TerrainPart", "DPS_HeightPatch", "DPS_SolidCollapse", "DPS_FelledTrees", "DPS_BuildingPanels"], DpsProtocol.AllTopics.SkipLast(2).TakeLast(6).ToArray());   // DD-041, DD-036, DD-043 and DD-044 appended (R-133)
        Assert.Equal(["Key"], Keys(typeof(BuildingPanels)));
        Assert.Equal(DpsRateClass.Discrete, typeof(BuildingPanels).GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        Assert.Equal(["Key"], Keys(typeof(SolidCollapse)));
        Assert.Equal(["Cell"], Keys(typeof(FelledTrees)));
        Assert.Equal(DpsRateClass.Discrete, typeof(FelledTrees).GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        Assert.Equal(DpsRateClass.Discrete, typeof(SolidCollapse).GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        Assert.Equal(["Label"], Keys(typeof(TerrainPart)));
        Assert.Equal(["PatchId"], Keys(typeof(HeightPatch)));
        Assert.Equal(DpsRateClass.Discrete, typeof(DoorState).GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        Assert.Equal(["Key"], Keys(typeof(DoorState)));
        foreach (var type in new[] { typeof(TargetState), typeof(TargetHoles), typeof(HitMarks) })
        {
            Assert.Equal(DpsRateClass.Discrete, type.GetCustomAttribute<DpsRateAttribute>()!.RateClass);
        }

        Assert.Equal(["EntityId"], Keys(typeof(TargetState)));
        Assert.Equal(["TargetId"], Keys(typeof(TargetHoles)));
        Assert.Equal(["EntityId"], Keys(typeof(HitMarks)));
    }

    [Fact]
    public void PlayerSlot_gains_Training_and_Trainee_at_its_end_and_an_old_slot_stays_valid()
    {
        Assert.Equal(["Training", "Trainee"], typeof(PlayerSlot).GetFields().Select(f => f.Name).TakeLast(2).ToArray());
        Assert.Equal(["Offers"], typeof(PlayerSlot).GetFields().Select(f => f.Name).SkipLast(2).TakeLast(1).ToArray());
        var old = RoundTrip(new PlayerSlot { State = SlotState.SlotStatePlaying, UnitId = 7, Reason = string.Empty, Offers = [] }, "t91-old-slot");
        Assert.Equal((TrainingFlowState.TrainingFlowStateNone, string.Empty), (old.Training, old.Trainee ?? string.Empty));
        var trainee = RoundTrip(new PlayerSlot { State = SlotState.SlotStatePlaying, UnitId = 7, Reason = string.Empty, Offers = [], Training = TrainingFlowState.TrainingFlowStateRunning, Trainee = new string('T', 64) }, "t91-trainee-slot");
        Assert.Equal((TrainingFlowState.TrainingFlowStateRunning, new string('T', 64)), (trainee.Training, trainee.Trainee));
    }

    [Fact]
    public void The_target_state_holes_and_marks_round_trip_at_their_bounds()
    {
        var state = RoundTrip(new TargetState { EntityId = 3001, Kind = TargetKind.TargetKindPopUp, Up = true, UpSince = 42.25, Exposure = 7, DownReason = TargetDownReason.TargetDownReasonTimeout, FallsWhenHit = true }, "t91-state");
        Assert.Equal((3001, TargetKind.TargetKindPopUp, true, 42.25, 7u, TargetDownReason.TargetDownReasonTimeout, true), (state.EntityId, state.Kind, state.Up, state.UpSince, state.Exposure, state.DownReason, state.FallsWhenHit));

        var holes = RoundTrip(new TargetHoles
        {
            TargetId = 3002, Holes = Enumerable.Range(0, 64).Select(i => new TargetHole { Seq = 100 + i, FaceXMm = -31.5f + i, FaceYMm = 12.25f - i, ShooterId = 5000 + i, FiredAt = 3.5 + i, Zone = new string('Z', 24), Score = i % 11 }).ToList(),
        }, "t91-holes");
        Assert.Equal(64, holes.Holes.Count);
        Assert.Equal((163, 31.5f, -50.75f, 5063, 66.5, new string('Z', 24), 8), (holes.Holes[63].Seq, holes.Holes[63].FaceXMm, holes.Holes[63].FaceYMm, holes.Holes[63].ShooterId, holes.Holes[63].FiredAt, holes.Holes[63].Zone, holes.Holes[63].Score));

        var marks = RoundTrip(new HitMarks
        {
            EntityId = 3003, NextSeq = 90, Marks = Enumerable.Range(0, 24).Select(i => new HitMarkEntry { Seq = 66 + i, Part = (BodyPart)(1 + i % 10), X = -0.5f + i * 0.04f, Y = 0.25f, Z = -0.125f, Face = (byte)(i % 6), Kind = (HitMarkKind)(1 + i % 6) }).ToList(),
        }, "t91-marks");
        Assert.Equal((90, 24), (marks.NextSeq, marks.Marks.Count));
        Assert.Equal((89, BodyPart.BodyPartForearmL, -0.5f + 23 * 0.04f, 0.25f, -0.125f, (byte)5, HitMarkKind.HitMarkKindBolt), (marks.Marks[23].Seq, marks.Marks[23].Part, marks.Marks[23].X, marks.Marks[23].Y, marks.Marks[23].Z, marks.Marks[23].Face, marks.Marks[23].Kind));
    }
}

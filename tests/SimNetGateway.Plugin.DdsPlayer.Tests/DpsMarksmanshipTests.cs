using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using D = SimNetGateway.Protocol.DdsPlayer;
using Rig = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests.Rig;
using Watch = SimNetGateway.Plugin.DdsPlayer.Tests.DpsOutboundTests;

namespace SimNetGateway.Plugin.DdsPlayer.Tests;

/// <summary>
/// DD-039 (T-091) in the plugin, over real DDS: the host's <c>TargetState</c> / <c>TargetHoles</c> / <c>HitMarks</c> messages become keyed instances on the world partition (copied field for field, a change is a new sample, the end disposes the instance
/// once, an end of something never written writes nothing); a seat's slot carries <c>Training</c> and <c>Trainee</c> and is rewritten when they change; the pivot enums mirror the contract's; the <c>dps.traineeDesks</c> setting is parsed, written and
/// validated and names the desk of a seat.
/// </summary>
public class DpsMarksmanshipTests
{
    [Fact]
    public void A_target_state_is_copied_field_for_field_a_change_is_a_new_sample_and_the_end_disposes_it_once()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.TargetState>(domain, "station-1", s => s.EntityId.ToString());
        using var rig = new Rig(domain);
        var sent = new HrotTargetState(3001, HrotTargetKind.PopUp, true, 42.25, 3, HrotTargetDownReason.None, true);
        rig.Send(sent);
        Assert.True(watch.Until(w => w.Alive.ContainsKey("3001")));
        var s = watch.Alive["3001"];
        Assert.Equal((3001, D.TargetKind.TargetKindPopUp, true, 42.25, 3u, D.TargetDownReason.TargetDownReasonNone, true), (s.EntityId, s.Kind, s.Up, s.UpSince, s.Exposure, s.DownReason, s.FallsWhenHit));

        rig.Send(sent with { Up = false, DownReason = HrotTargetDownReason.Hit });
        Assert.True(watch.Until(w => !w.Alive["3001"].Up && w.Alive["3001"].DownReason == D.TargetDownReason.TargetDownReasonHit));
        rig.Send(new HrotTargetStateEnded(3001));
        Assert.True(watch.Until(w => !w.Alive.ContainsKey("3001")));
        rig.Send(new HrotTargetStateEnded(3001));   // never disposed twice, never an instance not written
        rig.Send(new HrotTargetStateEnded(3999));
    }

    [Fact]
    public void The_holes_of_a_target_are_copied_in_order_the_newest_64_at_most_and_the_end_disposes_them()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.TargetHoles>(domain, "station-1", h => h.TargetId.ToString());
        using var rig = new Rig(domain);
        var holes = Enumerable.Range(1, 70).Select(i => new HrotTargetHole(i, i * 2f, -i, 5000 + i, i * 0.5, i % 2 == 0 ? "10" : "", i % 11)).ToArray();
        rig.Send(new HrotTargetHoles(3002, holes));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("3002")));
        var sent = watch.Alive["3002"].Holes;
        Assert.Equal(64, sent.Count);   // the contract's bound: the newest 64
        Assert.Equal((7, 14f, -7f, 5007, 3.5, string.Empty, 7), (sent[0].Seq, sent[0].FaceXMm, sent[0].FaceYMm, sent[0].ShooterId, sent[0].FiredAt, sent[0].Zone, sent[0].Score));
        Assert.Equal((70, "10"), (sent[63].Seq, sent[63].Zone));
        Assert.Equal(Enumerable.Range(7, 64), sent.Select(h => h.Seq));

        rig.Send(new HrotTargetHoles(3002, holes.Take(2).ToArray()));
        Assert.True(watch.Until(w => w.Alive["3002"].Holes.Count == 2));
        rig.Send(new HrotTargetHolesEnded(3002));
        Assert.True(watch.Until(w => !w.Alive.ContainsKey("3002")));
        rig.Send(new HrotTargetHolesEnded(3002));
    }

    /// <summary>T-100 (DD-039 section 11), over real DDS: a mark carries the round's direction in its frame; a mark with no direction (an older sender, a fragment) arrives 0,0,0; a non-finite one is sent as unknown.
    /// 🔴 Mutation: the direction not copied.</summary>
    [Fact]
    public void A_mark_carries_the_rounds_direction_in_its_frame_and_an_unknown_one_is_zero()
    {
        uint domain = Watch.NewDomain();
        using var rig = new Rig(domain);
        rig.Send(new HrotHitMarks(3006, 2, [
            new HrotHitMark(0, HrotBodyPart.VehicleTurret, 0.1f, -0.2f, 0.3f, 1, HrotHitMarkKind.Bullet, HrotMarkFrame.Turret, 0.5f, -1.25f, 0.75f, 0f, 0.6f, -0.8f),
            new HrotHitMark(1, HrotBodyPart.VehicleEngine, 0f, 0.4f, 0f, 3, HrotHitMarkKind.Bullet, HrotMarkFrame.Body, -2.5f, 0.2f, 1.5f),
            new HrotHitMark(2, HrotBodyPart.VehicleEngine, 0f, 0.4f, 0f, 3, HrotHitMarkKind.Bullet, HrotMarkFrame.Body, -2.5f, 0.2f, 1.5f, float.NaN, 1f, 0f)]));
        using var late = new Watch.Watch<D.HitMarks>(domain, "station-1", h => h.EntityId.ToString());
        Assert.True(late.Until(w => w.Alive.ContainsKey("3006")));
        var v = late.Alive["3006"].Marks;
        Assert.Equal((0f, 0.6f, -0.8f), (v[0].DirX, v[0].DirY, v[0].DirZ));
        Assert.Equal((0f, 0f, 0f), (v[1].DirX, v[1].DirY, v[1].DirZ));
        Assert.Equal((0f, 1f, 0f), (v[2].DirX, v[2].DirY, v[2].DirZ));
    }

    [Fact]
    public void The_marks_of_a_body_are_copied_with_their_sequence_part_point_face_and_kind_and_the_end_disposes_them()
    {
        uint domain = Watch.NewDomain();
        using var watch = new Watch.Watch<D.HitMarks>(domain, "station-1", h => h.EntityId.ToString());
        using var rig = new Rig(domain);
        rig.Send(new HrotHitMarks(3003, 31, [new HrotHitMark(29, HrotBodyPart.Head, -0.25f, 0.125f, 0.5f, 2, HrotHitMarkKind.Bullet), new HrotHitMark(30, HrotBodyPart.ThighR, 0f, 0f, -0.5f, 5, HrotHitMarkKind.Arrow)]));
        Assert.True(watch.Until(w => w.Alive.ContainsKey("3003")));
        var m = watch.Alive["3003"];
        Assert.Equal((31, 2), (m.NextSeq, m.Marks.Count));
        Assert.Equal((29, D.BodyPart.BodyPartHead, -0.25f, 0.125f, 0.5f, (byte)2, D.HitMarkKind.HitMarkKindBullet), (m.Marks[0].Seq, m.Marks[0].Part, m.Marks[0].X, m.Marks[0].Y, m.Marks[0].Z, m.Marks[0].Face, m.Marks[0].Kind));
        Assert.Equal((D.BodyPart.BodyPartThighR, D.HitMarkKind.HitMarkKindArrow), (m.Marks[1].Part, m.Marks[1].Kind));
        rig.Send(new HrotHitMarksEnded(3003));
        Assert.True(watch.Until(w => !w.Alive.ContainsKey("3003")));
        rig.Send(new HrotHitMarksEnded(3003));
    }

    /// <summary>
    /// T-099 (DD-039 section 10), over real DDS: a vehicle's marks arrive with the vehicle part names, the frame and the metre point (a turret mark in the Turret frame), a person's with Frame Unknown and 0; a reader that joins
    /// AFTER the write gets the whole ring with the new fields (transient-local). 🔴 Mutations: the frame or the metres not copied.
    /// </summary>
    [Fact]
    public void A_vehicles_marks_arrive_with_their_part_frame_and_metres_a_persons_do_not_and_a_late_joiner_gets_them_all()
    {
        uint domain = Watch.NewDomain();
        using var rig = new Rig(domain);
        rig.Send(new HrotHitMarks(3004, 3, [
            new HrotHitMark(0, HrotBodyPart.VehicleTurret, 0.1f, -0.2f, 0.3f, 1, HrotHitMarkKind.Bullet, HrotMarkFrame.Turret, 0.5f, -1.25f, 0.75f),
            new HrotHitMark(1, HrotBodyPart.VehicleEngine, 0f, 0.4f, 0f, 3, HrotHitMarkKind.Bullet, HrotMarkFrame.Body, -2.5f, 0.2f, 1.5f),
            new HrotHitMark(2, HrotBodyPart.AircraftTail, 0f, 0f, 0f, 3, HrotHitMarkKind.Bullet, HrotMarkFrame.Body, -4f, 0f, 2f)]));
        rig.Send(new HrotHitMarks(3005, 1, [new HrotHitMark(0, HrotBodyPart.Torso, 0.1f, 0.1f, 0.1f, 1, HrotHitMarkKind.Bullet)]));
        using var late = new Watch.Watch<D.HitMarks>(domain, "station-1", h => h.EntityId.ToString());   // joins after the write
        Assert.True(late.Until(w => w.Alive.ContainsKey("3004") && w.Alive.ContainsKey("3005")));
        var v = late.Alive["3004"].Marks;
        Assert.Equal(3, v.Count);
        Assert.Equal((D.BodyPart.BodyPartVehicleTurret, D.MarkFrame.MarkFrameTurret, 0.5f, -1.25f, 0.75f), (v[0].Part, v[0].Frame, v[0].BodyX, v[0].BodyY, v[0].BodyZ));
        Assert.Equal((D.BodyPart.BodyPartVehicleEngine, D.MarkFrame.MarkFrameBody, -2.5f), (v[1].Part, v[1].Frame, v[1].BodyX));
        Assert.Equal((D.BodyPart.BodyPartAircraftTail, D.MarkFrame.MarkFrameBody), (v[2].Part, v[2].Frame));
        var p = Assert.Single(late.Alive["3005"].Marks);
        Assert.Equal((D.BodyPart.BodyPartTorso, D.MarkFrame.MarkFrameUnknown, 0f, 0f, 0f), (p.Part, p.Frame, p.BodyX, p.BodyY, p.BodyZ));
    }

    [Fact]
    public void The_pivot_marksmanship_enums_mirror_the_contracts_member_for_member()
    {
        Assert.Equal(Enum.GetNames<HrotTargetKind>().Select(n => "TargetKind" + n), Enum.GetNames<D.TargetKind>());
        Assert.Equal(Enum.GetNames<HrotTargetDownReason>().Select(n => "TargetDownReason" + n), Enum.GetNames<D.TargetDownReason>());
        Assert.Equal(Enum.GetNames<HrotHitMarkKind>().Select(n => "HitMarkKind" + n), Enum.GetNames<D.HitMarkKind>());
        Assert.Equal(Enum.GetNames<HrotBodyPart>().Select(n => "BodyPart" + n), Enum.GetNames<D.BodyPart>());
        Assert.Equal(Enum.GetNames<HrotMarkFrame>().Select(n => "MarkFrame" + n), Enum.GetNames<D.MarkFrame>());
        Assert.Equal(Enum.GetNames<HrotTrainingFlowState>().Select(n => "TrainingFlowState" + n), Enum.GetNames<D.TrainingFlowState>());
    }

    private sealed class SlotStation : IPlayerStation
    {
        public PlayerSlotSnapshot Slot { get; set; } = new(PlayerSlotState.Waiting, 0, 0.0, 1, null, 0, HrotTrainingFlowState.Idle);

        public IReadOnlyList<PlayerOffer> Offers => [];

        public PlayerUnitStatus Unit => PlayerUnitStatus.None;

        public bool Join(PlayerJoin request) => true;

        public void Control(in PlayerControl frame)
        {
        }

        public void Leave()
        {
        }
    }

    [Fact]
    public void The_slot_carries_the_trainees_state_and_name_and_is_rewritten_when_they_change_and_only_then()
    {
        uint domain = Watch.NewDomain();
        var station = new SlotStation();
        using var watch = new Watch.Watch<D.PlayerSlot>(domain, "station-1", _ => "slot");
        using var rig = new Rig(domain, station: station);
        Assert.True(Watch.WaitFor(() => { rig.Step(); return watch.Until(w => w.Alive.ContainsKey("slot"), 50); }));
        Assert.Equal((D.TrainingFlowState.TrainingFlowStateIdle, string.Empty), (watch.Alive["slot"].Training, watch.Alive["slot"].Trainee ?? string.Empty));
        int written = rig.Transport.PlayerSlot.Written;
        for (int i = 0; i < 10; i++)
        {
            rig.Step();
        }

        Assert.Equal(written, rig.Transport.PlayerSlot.Written);   // nothing changed: nothing written

        station.Slot = new PlayerSlotSnapshot(PlayerSlotState.Playing, 5001, 0.0, 2, null, 1, HrotTrainingFlowState.Running, "dev-trainee-1");
        Assert.True(Watch.WaitFor(() => { rig.Step(); return watch.Until(w => w.Alive["slot"].Trainee == "dev-trainee-1", 50); }));
        var slot = watch.Alive["slot"];
        Assert.Equal((D.SlotState.SlotStatePlaying, 5001, D.TrainingFlowState.TrainingFlowStateRunning), (slot.State, slot.UnitId, slot.Training));
    }

    [Fact]
    public void The_trainee_desks_setting_is_parsed_written_validated_and_names_the_desk_of_a_seat()
    {
        var side = new DpsSide();
        var result = GatewayConfigurationFile.Parse("""{ "dps": { "seats": 3, "traineeDesks": { "2": "lane-3", "3": "desk-01" } } }""", "test", SideRegistry.Empty.With(side));
        Assert.Empty(result.Errors);
        var settings = (DpsSettings)result.Configuration!.SettingsOf("dps")!;
        var plugin = new DdsPlayerPlugin();
        Assert.Equal((null, "lane-3", "desk-01"), (plugin.TraineeDesk(settings, 1), plugin.TraineeDesk(settings, 2), plugin.TraineeDesk(settings, 3)));
        Assert.Null(plugin.Check(settings, new PluginHostContext(_ => { })));

        // written back and read again: the same desks
        using var stream = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            side.Write(w, settings);
            w.WriteEndObject();
        }

        string json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("\"traineeDesks\":{\"2\":\"lane-3\",\"3\":\"desk-01\"}", json);
        var again = (DpsSettings)GatewayConfigurationFile.Parse("{ \"dps\": " + json + " }", "test", SideRegistry.Empty.With(side)).Configuration!.SettingsOf("dps")!;
        Assert.Equal(settings.TraineeDesks.OrderBy(k => k.Key), again.TraineeDesks.OrderBy(k => k.Key));

        // none by default; a seat out of range or an empty desk is refused
        Assert.Null(plugin.TraineeDesk(new DpsSettings(), 1));
        Assert.Contains("seat", plugin.Check(new DpsSettings { Seats = 2, TraineeDesks = new Dictionary<string, string> { ["3"] = "d" } }, new PluginHostContext(_ => { }))!);
        Assert.Contains("empty", plugin.Check(new DpsSettings { Seats = 2, TraineeDesks = new Dictionary<string, string> { ["2"] = " " } }, new PluginHostContext(_ => { }))!);
    }
}

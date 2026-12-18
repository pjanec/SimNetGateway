using System.Numerics;
using System.Text.Json.Nodes;
using Fdp.Core;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Physics.BodyParts;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Tkb.Domain;
using Hrot.Core.Tkb;
using SimNetGateway.Engine;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;
using Quaternion = System.Numerics.Quaternion;
using Stage = SimNetGateway.HrotHost.Tests.DeviceStationTests.Stage;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-039 (T-091): marksmanship as state. Against HROT's REAL components (<c>TargetMechanism</c>, the <c>AimedShot</c> records, <c>HitMarks</c>) and HROT's real catalogue (the scoring faces of types 2015 and 2023..2027). The properties,
/// checked after every step of seeded random walks: a <c>TargetState</c> is sent exactly when one of the mechanism's six fields changes (never for its bookkeeping, never in a steady run) and carries HROT's fields; the holes sent for a target
/// equal the BRUTE-FORCE set of on-face Hit records of that target (an independent scan: newest 64, ordered by <c>FiredAt</c>, off-face / miss / figure records excluded, the zone's name from the face's descriptor); the marks sent equal HROT's
/// ring; a thing that loses its component or leaves the world is ended once; a new epoch and a late joiner get the current state; a steady frame of each gather allocates nothing. The type records carry the faces' zones.
/// </summary>
public class MarksmanshipGatherTests
{
    private sealed class Capture : IIngressSink
    {
        public readonly List<object> All = new();

        public void Deliver<T>(in T message, double? receivedAt = null) => All.Add(message!);

        public List<T> Of<T>() => All.OfType<T>().ToList();
    }

    private static void Reg<T>(Stage h)
        where T : unmanaged
    {
        if (!h.World.IsComponentTypeRegistered<T>())
        {
            h.World.RegisterComponent<T>();
        }
    }

    private static Stage Range()
    {
        var h = new Stage();
        Reg<TargetMechanism>(h);
        Reg<AimedShot>(h);
        Reg<ScoringTarget>(h);
        Reg<HitMarks>(h);
        Reg<global::CarKinem.Core.VehicleParams>(h);
        return h;
    }

    private static Entity Target(Stage h, int id, long type = Hrot.Map.Common.TkbEntityTypes.Urban_RoundTenRing)
    {
        var e = h.AddHrotEntity(id, new Vector3(id % 100, 0, 0), tkb: type);
        h.World.AddComponent(e, new ScoringTarget());
        return e;
    }

    // ---- TargetState ---------------------------------------------------------------------------------------------------------

    private static Capture Frame(TargetStateGather g, Stage h, params (int Id, Entity E)[] targets)
    {
        var inbound = new InMemoryInbound(new SourceId(99), "test");
        g.Begin();
        foreach (var (id, e) in targets)
        {
            if (h.World.IsAlive(e))
            {
                g.Gather(h.World, e, id, inbound);
            }
        }

        g.End(inbound);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        return sink;
    }

    private static TargetMechanism Mech(byte kind, bool up, double upSince, uint exposure, byte reason, bool falls) =>
        new() { Kind = kind, Up = (byte)(up ? 1 : 0), UpSince = upSince, Exposure = exposure, DownReason = reason, FallsWhenHit = (byte)(falls ? 1 : 0), Count = 3, Armed = 1, Origin = 5.0 };

    [Fact]
    public void A_target_state_is_sent_exactly_when_one_of_the_six_fields_changes_and_carries_HROTs_fields_over_a_seeded_walk()
    {
        using var h = Range();
        var rnd = new Random(9101);
        var ids = new[] { 3001, 3002, 3003 };
        var ents = ids.Select(id => (id, e: Target(h, id))).ToArray();
        var model = new Dictionary<int, TargetMechanism>();
        foreach (var (id, e) in ents)
        {
            var m = Mech(TargetMechanism.PopUp, false, 0, 0, TargetMechanism.NoReason, true);
            h.World.AddComponent(e, m);
        }

        var gather = new TargetStateGather();
        var first = Frame(gather, h, ents.Select(t => (t.id, t.e)).ToArray());
        Assert.Equal(3, first.Of<HrotTargetState>().Count);   // first sight: once each
        foreach (var (id, e) in ents)
        {
            model[id] = h.World.GetComponentRO<TargetMechanism>(e);
        }

        int sent = 0, quiet = 0;
        for (int step = 0; step < 600; step++)
        {
            var (id, e) = ents[rnd.Next(ents.Length)];
            var cur = h.World.GetComponentRO<TargetMechanism>(e);
            switch (rnd.Next(7))
            {
                case 0: break;   // nothing
                case 1: cur.Armed ^= 1; cur.Origin += 1.0; cur.Count = (byte)rnd.Next(1, 8); break;   // the mechanism's bookkeeping: not an input
                case 2: cur.Up ^= 1; break;
                case 3: cur.Exposure++; cur.UpSince = step * 0.25; cur.Up = 1; break;
                case 4: cur.DownReason = (byte)rnd.Next(3); break;
                case 5: cur.FallsWhenHit ^= 1; break;
                default: cur.Kind = (byte)rnd.Next(2); break;
            }

            h.World.SetComponent(e, cur);
            var frame = Frame(gather, h, ents.Select(t => (t.id, t.e)).ToArray());
            var messages = frame.Of<HrotTargetState>();
            var was = model[id];
            bool changed = was.Kind != cur.Kind || was.Up != cur.Up || was.FallsWhenHit != cur.FallsWhenHit || was.DownReason != cur.DownReason || was.Exposure != cur.Exposure || was.UpSince != cur.UpSince;
            Assert.Equal(changed ? 1 : 0, messages.Count);   // exactly when it changes
            if (changed)
            {
                var m = messages.Single();
                Assert.Equal(id, m.Id);
                Assert.Equal((cur.Kind == TargetMechanism.PopUp ? HrotTargetKind.PopUp : HrotTargetKind.Static, cur.Up != 0, cur.UpSince, cur.Exposure, cur.FallsWhenHit != 0),
                    (m.Kind, m.Up, m.UpSince, m.Exposure, m.FallsWhenHit));
                Assert.Equal(cur.DownReason switch { TargetMechanism.DownByHit => HrotTargetDownReason.Hit, TargetMechanism.DownByTimeout => HrotTargetDownReason.Timeout, _ => HrotTargetDownReason.None }, m.DownReason);
                sent++;
            }
            else
            {
                quiet++;
            }

            model[id] = cur;
            Assert.Empty(frame.Of<HrotTargetStateEnded>());
        }

        Assert.True(sent > 100 && quiet > 100, $"{sent} sent, {quiet} quiet: the walk must exercise both");

        // a target that leaves the world is ended once, a target that loses its mechanism likewise
        h.World.DestroyEntity(ents[0].e);
        Assert.Equal([3001], Frame(gather, h, ents.Select(t => (t.id, t.e)).ToArray()).Of<HrotTargetStateEnded>().Select(m => m.Id).ToArray());
        Assert.Empty(Frame(gather, h, ents.Select(t => (t.id, t.e)).ToArray()).All);
        h.World.RemoveComponent<TargetMechanism>(ents[1].e);
        Assert.Equal([3002], Frame(gather, h, ents.Select(t => (t.id, t.e)).ToArray()).Of<HrotTargetStateEnded>().Select(m => m.Id).ToArray());
    }

    [Fact]
    public void A_steady_run_of_target_state_sends_nothing_and_allocates_nothing_and_a_new_epoch_and_a_late_joiner_get_the_current_state()
    {
        using var h = Range();
        var e = Target(h, 3101);
        h.World.AddComponent(e, Mech(TargetMechanism.PopUp, true, 12.5, 2, TargetMechanism.DownByTimeout, true));
        var gather = new TargetStateGather();
        var inbound = new InMemoryInbound(new SourceId(98), "test");
        var sink = new Capture();
        void One()
        {
            gather.Begin();
            gather.Gather(h.World, e, 3101, inbound);
            gather.End(inbound);
        }

        One();
        inbound.Drain(sink, int.MaxValue);
        Assert.Single(sink.Of<HrotTargetState>());
        for (int i = 0; i < 5; i++) One();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) One();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        inbound.Drain(sink, int.MaxValue);
        Assert.Single(sink.Of<HrotTargetState>());   // nothing more

        gather.Clear();   // a new epoch (the adapter's Reset): the state is stated again
        One();
        inbound.Drain(sink, int.MaxValue);
        var again = sink.Of<HrotTargetState>();
        Assert.Equal(2, again.Count);
        Assert.Equal((HrotTargetKind.PopUp, true, 12.5, 2u, HrotTargetDownReason.Timeout), (again[1].Kind, again[1].Up, again[1].UpSince, again[1].Exposure, again[1].DownReason));
    }

    // ---- TargetHoles ---------------------------------------------------------------------------------------------------------

    private static Entity Shot(Stage h, Entity target, Entity man, double firedAt, byte outcome, short x, short y, short zone, short score)
    {
        var r = h.World.CreateEntity();
        h.World.AddComponent(r, new AimedShot { Target = target, Man = man, Outcome = outcome, FaceX = x, FaceY = y, Zone = zone, Score = score, FiredAt = (SimInstant)firedAt, Open = 0 });
        return r;
    }

    private static Capture Holes(TargetHolesGather g, Stage h, Func<int, bool>? replica = null)
    {
        var inbound = new InMemoryInbound(new SourceId(99), "test");
        g.Begin();
        g.Gather(h.World, inbound, replica ?? (_ => false));
        g.End(inbound);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        return sink;
    }

    private sealed record Hole(int Seq, short X, short Y, int Shooter, double FiredAt, string Zone, int Score);

    /// <summary>The independent scan: every on-face Hit record of every scoring target, newest 64 by (FiredAt, record), the face's own zone names.</summary>
    private static Dictionary<int, List<Hole>> BruteForce(Stage h, Dictionary<long, ScoringFaceDto> faces)
    {
        var byTarget = new Dictionary<int, List<(double T, int Rec, short X, short Y, short Zone, short Score, int Shooter, long Type)>>();
        var q = h.World.Query().With<AimedShot>().Build();
        foreach (var e in q)
        {
            var s = h.World.GetComponentRO<AimedShot>(e);
            if (s.Outcome != AimedShotOutcome.Hit || s.Zone == -2 || s.Target.IsNull || !h.World.IsAlive(s.Target) || !h.World.HasComponent<ScoringTarget>(s.Target))
            {
                continue;
            }

            int id = h.World.GetComponentRO<NetworkIdentity>(s.Target).Value;
            int shooter = !s.Man.IsNull && h.World.IsAlive(s.Man) ? h.World.GetComponentRO<NetworkIdentity>(s.Man).Value : 0;
            if (!byTarget.TryGetValue(id, out var list))
            {
                byTarget[id] = list = new();
            }

            list.Add(((double)s.FiredAt, e.Index, s.FaceX, s.FaceY, s.Zone, s.Score, shooter, h.World.GetComponentRO<TkbIdentity>(s.Target).TkbType.Value));
        }

        var result = new Dictionary<int, List<Hole>>();
        foreach (var (id, list) in byTarget)
        {
            var sorted = list.OrderBy(r => r.T).ThenBy(r => r.Rec).ToList();
            var holes = new List<Hole>();
            for (int i = Math.Max(0, sorted.Count - 64); i < sorted.Count; i++)
            {
                var r = sorted[i];
                string zone = r.Zone >= 0 ? faces[r.Type].Zones[r.Zone].Name : string.Empty;
                holes.Add(new Hole(i + 1, r.X, r.Y, r.Shooter, r.T, zone, r.Score));
            }

            result[id] = holes;
        }

        return result;
    }

    private static Dictionary<long, ScoringFaceDto> Faces(Stage h) =>
        new long[] { Hrot.Map.Common.TkbEntityTypes.Urban_RoundTenRing, Hrot.Map.Common.TkbEntityTypes.Urban_FullSilhouette }.ToDictionary(t => t, t => h.Real.GetByType(t).GetDescriptor<ScoringFaceDto>()!);

    [Fact]
    public void The_holes_sent_equal_the_brute_force_set_of_on_face_hits_of_each_target_after_every_step_of_a_seeded_walk()
    {
        using var h = Range();
        var faces = Faces(h);
        var rnd = new Random(9102);
        var targets = new[] { (Id: 3201, E: Target(h, 3201)), (Id: 3202, E: Target(h, 3202, Hrot.Map.Common.TkbEntityTypes.Urban_FullSilhouette)) };
        var figure = h.AddHrotEntity(3299, Vector3.Zero, tkb: 300);   // a man: a record at him is no hole
        var men = new[] { h.AddHrotEntity(3500, Vector3.Zero, tkb: 300), h.AddHrotEntity(3501, Vector3.Zero, tkb: 300), Entity.Null };
        var records = new List<Entity>();
        var gather = new TargetHolesGather();
        var state = new Dictionary<int, List<Hole>>();   // what a client holds: the last message per target, removed by an end
        double clock = 0;
        int messagesSent = 0, steps = 0;

        void Step()
        {
            var frame = Holes(gather, h);
            foreach (var m in frame.Of<HrotTargetHoles>())
            {
                state[m.Id] = [.. m.Holes.Select(x => new Hole(x.Seq, (short)x.FaceXMm, (short)x.FaceYMm, x.ShooterId, x.FiredAt, x.Zone, x.Score))];
                messagesSent++;
            }

            foreach (var m in frame.Of<HrotTargetHolesEnded>())
            {
                Assert.True(state.Remove(m.Id));
            }

            var want = BruteForce(h, faces);
            Assert.Equal(want.Keys.OrderBy(k => k), state.Keys.OrderBy(k => k));
            foreach (var (id, holes) in want)
            {
                Assert.Equal(holes, state[id]);
            }

            steps++;
        }

        for (int step = 0; step < 500; step++)
        {
            var (id, t) = targets[rnd.Next(targets.Length)];
            var man = men[rnd.Next(men.Length)];
            clock += rnd.NextDouble() < 0.2 ? 0 : rnd.NextDouble();   // equal times happen: the record order breaks the tie
            switch (rnd.Next(8))
            {
                case 0: break;
                case 1:   // an on-face hit in a zone
                {
                    var face = faces[h.World.GetComponentRO<TkbIdentity>(t).TkbType.Value];
                    int zone = rnd.Next(face.Zones.Count);
                    records.Add(Shot(h, t, man, clock, AimedShotOutcome.Hit, (short)rnd.Next(-300, 300), (short)rnd.Next(-300, 300), (short)zone, (short)face.Zones[zone].Score));
                    break;
                }

                case 2: records.Add(Shot(h, t, man, clock, AimedShotOutcome.Hit, (short)rnd.Next(-300, 300), (short)rnd.Next(-300, 300), -1, 0)); break;   // on the face in no zone: still a hole
                case 3: records.Add(Shot(h, t, man, clock, AimedShotOutcome.Hit, 900, 900, -2, 0)); break;   // off the face: no hole
                case 4: records.Add(Shot(h, t, man, clock, AimedShotOutcome.Miss, 5, 5, -1, 0)); break;
                case 5: records.Add(Shot(h, figure, man, clock, AimedShotOutcome.Hit, 0, 0, 1, 1)); break;   // a record at a figure
                case 6:   // a record removed
                    if (records.Count > 0)
                    {
                        int i = rnd.Next(records.Count);
                        h.World.DestroyEntity(records[i]);
                        records.RemoveAt(i);
                    }

                    break;
                default:   // a pending record becomes a hit in place (what the strike does)
                    if (records.Count > 0)
                    {
                        var r = records[rnd.Next(records.Count)];
                        var s = h.World.GetComponentRO<AimedShot>(r);
                        s.FaceX = (short)(s.FaceX + 1);
                        h.World.SetComponent(r, s);
                    }

                    break;
            }

            if (step == 250)
            {
                for (int k = 0; k < 90; k++)   // past the cap: 64 newest, the numbers keep counting
                {
                    clock += 0.1;
                    records.Add(Shot(h, targets[0].E, men[0], clock, AimedShotOutcome.Hit, (short)(k * 3), 7, 0, 10));
                }
            }

            Step();
        }

        Assert.True(steps == 500 && messagesSent > 150, $"{messagesSent} messages in {steps} steps");
        var big = BruteForce(h, faces)[3201];
        Assert.Equal(64, big.Count);
        Assert.True(big[0].Seq > 1, "the cap dropped the oldest and the first sent hole kept its place");

        // the targets leave: their holes are ended once
        h.World.DestroyEntity(targets[0].E);
        var ended = Holes(gather, h).Of<HrotTargetHolesEnded>();
        Assert.Equal([3201], ended.Select(m => m.Id).ToArray());
        Assert.Empty(Holes(gather, h).All);
    }

    [Fact]
    public void A_hole_carries_the_zones_name_and_the_man_survives_his_removal_and_a_replica_target_has_none()
    {
        using var h = Range();
        var face = h.Real.GetByType(Hrot.Map.Common.TkbEntityTypes.Urban_RoundTenRing).GetDescriptor<ScoringFaceDto>()!;
        var t = Target(h, 3301);
        var man = h.AddHrotEntity(3502, Vector3.Zero, tkb: 300);
        Shot(h, t, man, 1.0, AimedShotOutcome.Hit, 31, -12, 0, (short)face.Zones[0].Score);
        var gather = new TargetHolesGather();
        var first = Assert.Single(Holes(gather, h).Of<HrotTargetHoles>());
        var hole = Assert.Single(first.Holes);
        Assert.Equal((1, 31f, -12f, 3502, 1.0, face.Zones[0].Name, face.Zones[0].Score), (hole.Seq, hole.FaceXMm, hole.FaceYMm, hole.ShooterId, hole.FiredAt, hole.Zone, hole.Score));

        // the course stop removes the man; a second hole on the same target must not forget who fired the first
        h.World.DestroyEntity(man);
        Shot(h, t, Entity.Null, 2.0, AimedShotOutcome.Hit, 5, 5, -1, 0);
        var second = Assert.Single(Holes(gather, h).Of<HrotTargetHoles>());
        Assert.Equal([3502, 0], second.Holes.Select(x => x.ShooterId).ToArray());
        Assert.Equal([face.Zones[0].Name, string.Empty], second.Holes.Select(x => x.Zone).ToArray());

        var replica = new TargetHolesGather();
        Assert.Empty(Holes(replica, h, id => id == 3301).All);
    }

    [Fact]
    public void A_steady_run_of_holes_allocates_nothing_and_sends_nothing_and_a_new_epoch_states_them_again()
    {
        using var h = Range();
        var t = Target(h, 3401);
        for (int i = 0; i < 30; i++)
        {
            Shot(h, t, Entity.Null, i * 0.5, AimedShotOutcome.Hit, (short)i, (short)-i, 0, 10);
        }

        var gather = new TargetHolesGather();
        var inbound = new InMemoryInbound(new SourceId(98), "test");
        var sink = new Capture();
        Func<int, bool> notReplica = _ => false;
        void One()
        {
            gather.Begin();
            gather.Gather(h.World, inbound, notReplica);
            gather.End(inbound);
        }

        One();
        inbound.Drain(sink, int.MaxValue);
        Assert.Single(sink.Of<HrotTargetHoles>());
        for (int i = 0; i < 5; i++) One();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) One();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        inbound.Drain(sink, int.MaxValue);
        Assert.Single(sink.Of<HrotTargetHoles>());

        gather.Clear();
        One();
        inbound.Drain(sink, int.MaxValue);
        Assert.Equal(2, sink.Of<HrotTargetHoles>().Count);   // a late joiner / a new epoch gets the whole current set
        Assert.Equal(30, sink.Of<HrotTargetHoles>()[1].Holes.Count);
    }

    // ---- HitMarks ------------------------------------------------------------------------------------------------------------

    /// <summary>A real person for HROT's plan rule: a pedestrian (the class <c>PhysicsColliderReaders.IsPerson</c> reads).</summary>
    private static Entity Man(Stage h, int id)
    {
        var e = h.AddHrotEntity(id, Vector3.Zero, tkb: 300);
        h.World.AddComponent(e, new global::CarKinem.Core.VehicleParams { Class = global::CarKinem.Core.VehicleClass.Pedestrian });
        return e;
    }

    private static HrotHitMarks MarksOf(Stage h, Entity e, int id)
    {
        var gather = new HitMarksGather();
        var inbound = new InMemoryInbound(new SourceId(96), "test");
        gather.Begin();
        gather.Gather(h.World, e, id, inbound);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        return Assert.Single(sink.Of<HrotHitMarks>());
    }

    private static readonly HashSet<HrotBodyPart> PersonParts = [HrotBodyPart.Head, HrotBodyPart.Torso, HrotBodyPart.UpperArmL, HrotBodyPart.ForearmL, HrotBodyPart.UpperArmR, HrotBodyPart.ForearmR, HrotBodyPart.ThighL, HrotBodyPart.ShinL, HrotBodyPart.ThighR, HrotBodyPart.ShinR];

    /// <summary>
    /// T-100 (DD-039 section 11; HROT CE-11119): a mark on a REAL parked car (<c>Obstacle_Car</c>, its kit boxes) carries the round's direction in the Body frame - the travel turned by the car's heading, the same unit vector the
    /// round flew, within 2 degrees - and a ring written without a direction (a mark from before) is sent as 0,0,0. 🔴 Mutations: the direction not forwarded; the direction left in the world frame.
    /// </summary>
    [Fact]
    public void A_parked_cars_marks_carry_the_rounds_direction_in_the_cars_frame_and_an_old_mark_is_unknown()
    {
        using var h = Range();
        var tkb = Hrot.Map.Common.HrotEnvironment.CreateTkb();
        h.World.SetSingletonManaged<Fdp.Interfaces.ITkbDatabase>(tkb);
        var car = h.AddHrotEntity(3811, new Vector3(200, 80, 0), tkb: Hrot.Map.Common.TkbEntityTypes.Obstacle_Car);
        float yaw = 0.7f;
        h.World.SetComponent(car, new SimTransform { Position = new Vector3(200, 80, 0), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, yaw) });
        var tf = h.World.GetComponentRO<SimTransform>(car);
        Assert.NotNull(VehicleBody.Of(h.World, car));
        var scratch = new BodyBox[VehicleBody.MaxBoxes];
        var inv = Quaternion.Inverse(tf.Rotation);
        int written = 0;
        for (int az = 0; az < 360; az += 15)
        {
            float a = az * MathF.PI / 180f;
            var from = tf.Position + new Vector3(MathF.Cos(a), MathF.Sin(a), 0f) * 10f + new Vector3(0, 0, 0.8f);
            var to = tf.Position + new Vector3(0, 0, 0.7f);
            if (!BodyPartRay.TryHit(h.World, car, from, to, scratch, out var hit, out _)) continue;
            HitMarksWriter.Mark(h.World, car, hit.Part, hit.LocalPoint, (byte)hit.Face, HitMarkKind.Bullet, hit.Box, hit.Dir);
            written++;
        }

        Assert.True(written > 10);
        var sent = MarksOf(h, car, 3811);
        Assert.Equal(written, sent.Marks.Count);
        foreach (var m in sent.Marks)
        {
            Assert.Equal(HrotMarkFrame.Body, m.Frame);
            var dir = new Vector3(m.DirX, m.DirY, m.DirZ);
            Assert.InRange(dir.Length(), 0.98f, 1.02f);
        }

        // the direction must equal the travel of the ray that made the mark, in the car's body frame: re-cast and compare (azimuth 0 .. 345)
        int k = 0;
        for (int az = 0; az < 360; az += 15)
        {
            float a = az * MathF.PI / 180f;
            var from = tf.Position + new Vector3(MathF.Cos(a), MathF.Sin(a), 0f) * 10f + new Vector3(0, 0, 0.8f);
            var to = tf.Position + new Vector3(0, 0, 0.7f);
            if (!BodyPartRay.TryHit(h.World, car, from, to, scratch, out _, out _)) continue;
            var want = Vector3.Normalize(Vector3.Transform(to - from, inv));
            var got = new Vector3(sent.Marks[k].DirX, sent.Marks[k].DirY, sent.Marks[k].DirZ);
            Assert.True(MathF.Acos(Math.Clamp(Vector3.Dot(want, got), -1f, 1f)) < 2f * MathF.PI / 180f, $"mark {k}: direction {got} vs travel in the body frame {want}");
            k++;
        }

        // a mark with no direction (before this change) is sent as unknown
        HitMarksWriter.Mark(h.World, car, 0, new Vector3(0.1f, 0.1f, 0.1f), 1, HitMarkKind.Bullet);
        var old = MarksOf(h, car, 3811).Marks[^1];
        Assert.Equal((0f, 0f, 0f), (old.DirX, old.DirY, old.DirZ));
    }

    /// <summary>
    /// DD-039 section 10 (T-099, P-8; HROT CE-11113): over HROT's REAL rules on the real M1 tank and the real UH-60 - rounds fired through the real ray test and recorded in the ring - every mark of a vehicle is named by the
    /// VEHICLE table (never a person's), carries the frame and the metre point HROT's <c>HitMarkPlace</c> gives, a turret mark is in the Turret frame; an aircraft's marks name aircraft parts; a person's marks are the person table with
    /// Frame Unknown and 0 metres; a part the plan does not have is Unknown with Frame Unknown. 🔴 Mutations: the person table used for a vehicle (a hull is a thigh); the frame not forwarded; the metres not filled.
    /// </summary>
    [Fact]
    public void A_vehicles_and_an_aircrafts_marks_are_named_by_their_plan_with_the_frame_and_the_metres_and_a_persons_are_unchanged()
    {
        using var h = Range();
        var tkb = Hrot.Map.Common.HrotEnvironment.CreateTkb();
        h.World.SetSingletonManaged<Fdp.Interfaces.ITkbDatabase>(tkb);
        Reg<Fdp.Toolkit.Combat.Components.TurretPose>(h);
        Reg<PartMetadata>(h);
        foreach (var (id, type, expectTurret) in new[] { (3801, 100L, true), (3802, 400L, false) })
        {
            var e = h.AddHrotEntity(id, new Vector3(200, 80, 0), tkb: type);
            h.World.SetComponent(e, new SimTransform { Position = new Vector3(200, 80, 0), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.7f) });
            var turret = TurretParts.Ensure(h.World, e, 0);
            h.World.SetComponent(turret, new Fdp.Toolkit.Combat.Components.TurretPose { Azimuth = (Fdp.Core.Angle)1.0f, Elevation = default });
            var shape = VehicleBody.Of(h.World, e)!;
            var tf = h.World.GetComponentRO<SimTransform>(e);
            var scratch = new BodyBox[VehicleBody.MaxBoxes];
            var kinds = new HashSet<int>();
            for (int az = 0; az < 360; az += 5)
                for (float z = 0.3f; z < 4f; z += 0.5f)
                {
                    float a = az * MathF.PI / 180f;
                    var from = tf.Position + new Vector3(MathF.Cos(a), MathF.Sin(a), 0f) * 25f + new Vector3(0, 0, z);
                    if (BodyPartRay.TryHit(h.World, e, from, tf.Position + new Vector3(0, 0, z * 0.8f), scratch, out var hit, out _) && kinds.Add(hit.Part * 256 + hit.Box))   // one mark per part AND box: several boxes of a part are all struck
                        HitMarksWriter.Mark(h.World, e, hit.Part, hit.LocalPoint, (byte)hit.Face, HitMarkKind.Bullet, hit.Box, hit.Dir);   // T-100: the round's direction rides in the ring
                }

            var sent = MarksOf(h, e, id);
            Assert.NotEmpty(sent.Marks);
            var ring = h.World.GetComponentRO<HitMarks>(e);
            foreach (var m in sent.Marks)
            {
                Assert.True(ring.TryGet(m.Seq, out byte part, out var local, out _, out _));
                var place = HitMarkPlace.Of(h.World, e, part, local, ring.BoxOf(m.Seq), ring.DirOf(m.Seq));   // the box the round entered, as the ring records it (CE-11113), and its direction (CE-11119)
                Assert.DoesNotContain(m.Part, PersonParts);                                                       // never a person's name on a vehicle or an aircraft
                Assert.Equal(HitMarksGather.PartOf(in place), m.Part);
                Assert.NotEqual(HrotBodyPart.Unknown, m.Part);
                Assert.Equal((place.Frame == MarkFrame.Unknown ? HrotMarkFrame.Unknown : PivotEnum<HrotMarkFrame>.Of(place.Frame)), m.Frame);
                Assert.Equal((place.Metres.X, place.Metres.Y, place.Metres.Z), (m.BodyX, m.BodyY, m.BodyZ));
                Assert.NotEqual(HrotMarkFrame.Unknown, m.Frame);
                Assert.Equal((place.Dir.X, place.Dir.Y, place.Dir.Z), (m.DirX, m.DirY, m.DirZ));   // T-100: the direction in the mark's frame, as HitMarkPlace gives it
                Assert.InRange(MathF.Sqrt(m.DirX * m.DirX + m.DirY * m.DirY + m.DirZ * m.DirZ), 0.98f, 1.02f);   // a unit vector, never unknown for a ray that hit
                if (part == VehiclePart.Turret && expectTurret) Assert.Equal(HrotMarkFrame.Turret, m.Frame);
            }

            if (expectTurret)
            {
                Assert.Contains(sent.Marks, m => m.Part == HrotBodyPart.VehicleHull);
                Assert.Contains(sent.Marks, m => m.Part == HrotBodyPart.VehicleTurret);
                Assert.Contains(sent.Marks, m => m.Part == HrotBodyPart.VehicleRunningGearL || m.Part == HrotBodyPart.VehicleRunningGearR);
            }
            else Assert.All(sent.Marks, m => Assert.StartsWith("Aircraft", m.Part.ToString(), StringComparison.Ordinal));

            // a mark whose part id the plan does not have: Unknown, never a person's
            HitMarksWriter.Mark(h.World, e, 9, new Vector3(0.1f, 0.1f, 0.1f), 1, HitMarkKind.Bullet);
            var odd = MarksOf(h, e, id).Marks[^1];
            Assert.Equal((HrotBodyPart.Unknown, HrotMarkFrame.Unknown, 0f), (odd.Part, odd.Frame, odd.BodyX));
        }

        var man = Man(h, 3803);
        HitMarksWriter.Mark(h.World, man, PersonPart.Head, new Vector3(0.1f, -0.2f, 0.3f), 2, HitMarkKind.Bullet);
        var person = Assert.Single(MarksOf(h, man, 3803).Marks);
        Assert.Equal((HrotBodyPart.Head, HrotMarkFrame.Unknown, 0f, 0f, 0f), (person.Part, person.Frame, person.BodyX, person.BodyY, person.BodyZ));
        Assert.Equal((0f, 0f, 0f), (person.DirX, person.DirY, person.DirZ));   // T-100: a person's marks have no direction
        var old = MarksOf(h, man, 3803);   // a mark written before this change (no direction) reads 0,0,0
        Assert.Equal((0f, 0f, 0f), (old.Marks[0].DirX, old.Marks[0].DirY, old.Marks[0].DirZ));
        Assert.Equal(0.1f, person.X, 3); Assert.Equal(-0.2f, person.Y, 3); Assert.Equal(0.3f, person.Z, 3);   // HROT's own quantised point, as before
    }

    [Fact]
    public void The_marks_sent_equal_HROTs_ring_after_every_step_of_a_seeded_walk_and_a_steady_frame_allocates_nothing()
    {
        using var h = Range();
        var rnd = new Random(9103);
        var bodies = new[] { (Id: 3601, E: Man(h, 3601)), (Id: 3602, E: Man(h, 3602)) };
        var gather = new HitMarksGather();
        var inbound = new InMemoryInbound(new SourceId(97), "test");
        var held = new Dictionary<int, HrotHitMarks>();
        var kinds = Enum.GetValues<HitMarkKind>();
        var parts = new byte[] { PersonPart.Head, PersonPart.Torso, PersonPart.UpperArmL, PersonPart.ForearmR, PersonPart.ThighL, PersonPart.ShinR };
        int writes = 0;

        for (int step = 0; step < 300; step++)
        {
            var (id, e) = bodies[rnd.Next(bodies.Length)];
            if (rnd.Next(3) != 0)
            {
                var local = new Vector3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f);
                HitMarksWriter.Mark(h.World, e, parts[rnd.Next(parts.Length)], local, (byte)rnd.Next(6), kinds[rnd.Next(kinds.Length)]);
                writes++;
            }

            gather.Begin();
            foreach (var (bid, be) in bodies)
            {
                gather.Gather(h.World, be, bid, inbound);
            }

            gather.End(inbound);
            var sink = new Capture();
            inbound.Drain(sink, int.MaxValue);
            foreach (var m in sink.Of<HrotHitMarks>())
            {
                held[m.Id] = m;
            }

            foreach (var (bid, be) in bodies)
            {
                if (!h.World.HasComponent<HitMarks>(be))
                {
                    Assert.False(held.ContainsKey(bid));
                    continue;
                }

                var ring = h.World.GetComponentRO<HitMarks>(be);
                var sent = held[bid];
                Assert.Equal((int)ring.NextSeq, sent.NextSeq);
                var want = new List<(int, string, float, float, float, byte, string)>();
                for (int seq = ring.NextSeq - ring.Count; seq < ring.NextSeq; seq++)
                {
                    Assert.True(ring.TryGet(seq, out byte part, out var local, out byte face, out var kind));
                    want.Add((seq, PersonPart.NameOf(part), local.X, local.Y, local.Z, face, kind.ToString()));
                }

                Assert.Equal(want, sent.Marks.Select(k => (k.Seq, k.Part.ToString(), k.X, k.Y, k.Z, k.Face, k.Kind.ToString())).ToList());
            }
        }

        Assert.True(writes > 150, "the walk wrapped the ring of 24 several times");
        var sinkSteady = new Capture();
        void One()
        {
            gather.Begin();
            foreach (var (bid, be) in bodies)
            {
                gather.Gather(h.World, be, bid, inbound);
            }

            gather.End(inbound);
        }

        for (int i = 0; i < 5; i++) One();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) One();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        inbound.Drain(sinkSteady, int.MaxValue);
        Assert.Empty(sinkSteady.All);

        h.World.DestroyEntity(bodies[0].E);
        gather.Begin();
        gather.Gather(h.World, bodies[1].E, bodies[1].Id, inbound);
        gather.End(inbound);
        var gone = new Capture();
        inbound.Drain(gone, int.MaxValue);
        Assert.Equal([3601], gone.Of<HrotHitMarksEnded>().Select(m => m.Id).ToArray());
    }

    // ---- through the adapter ---------------------------------------------------------------------------------------------------

    [Fact]
    public void The_adapter_gathers_all_three_for_published_entities_and_a_boundary_states_them_again()
    {
        using var h = Range();
        var t = Target(h, 3701);
        h.World.AddComponent(t, Mech(TargetMechanism.PopUp, true, 3.0, 1, TargetMechanism.NoReason, true));
        var man = Man(h, 3702);
        Shot(h, t, man, 1.0, AimedShotOutcome.Hit, 10, 20, 0, 10);
        HitMarksWriter.Mark(h.World, man, PersonPart.Torso, new Vector3(0.1f, 0.2f, -0.3f), 1, HitMarkKind.Bullet);

        var first = Gather(h, 1.0);
        Assert.Equal(3701, Assert.Single(first.Of<HrotTargetState>()).Id);
        Assert.Equal(3701, Assert.Single(first.Of<HrotTargetHoles>()).Id);
        Assert.Equal(3702, Assert.Single(first.Of<HrotHitMarks>()).Id);
        var second = Gather(h, 1.1);
        Assert.Empty(second.Of<HrotTargetState>());
        Assert.Empty(second.Of<HrotTargetHoles>());
        Assert.Empty(second.Of<HrotHitMarks>());

        h.Adapter.Reset(h.World);   // a world boundary: everything is new to the next runtime
        var after = Gather(h, 2.0);
        Assert.Single(after.Of<HrotTargetState>());
        Assert.Single(after.Of<HrotTargetHoles>());
        Assert.Single(after.Of<HrotHitMarks>());
    }

    private static Capture Gather(Stage h, double now)
    {
        var inbound = new InMemoryInbound(new SourceId(99), "test");
        h.Adapter.GatherEntities(h.World, inbound, now, now);
        var sink = new Capture();
        inbound.Drain(sink, int.MaxValue);
        return sink;
    }

    // ---- the type records ------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_type_records_of_the_target_types_carry_their_faces_and_zones()
    {
        using var h = Range();
        foreach (long type in new long[] { Hrot.Map.Common.TkbEntityTypes.Urban_RoundTenRing, Hrot.Map.Common.TkbEntityTypes.Urban_FullSilhouette, Hrot.Map.Common.TkbEntityTypes.Urban_HalfSilhouette, Hrot.Map.Common.TkbEntityTypes.Urban_HeadTarget, Hrot.Map.Common.TkbEntityTypes.Urban_NoShootSilhouette })
        {
            var json = JsonNode.Parse(TkbPresentation.JsonOf(h.Real.GetByType(type)))!.AsObject();
            var face = json["descriptors"]!.AsArray().Single(d => (string)d!["type"]! == nameof(ScoringFaceDto))!["data"]!.AsObject();
            var want = h.Real.GetByType(type).GetDescriptor<ScoringFaceDto>()!;
            Assert.True(want.Zones.Count > 0);
            Assert.Equal(want.Zones.Count, face["Zones"]!.AsArray().Count);
            Assert.Equal(want.Zones.Select(z => z.Name), face["Zones"]!.AsArray().Select(z => (string)z!["Name"]!));
            Assert.Equal(want.NoShoot, (bool)face["NoShoot"]!);
            Assert.Equal((double)want.Width, (double)face["Width"]!, 5);
        }

        // type 2015 carries the archery shorthand (rings), which HROT's TargetScoring turns into ten circles
        var archery = JsonNode.Parse(TkbPresentation.JsonOf(h.Real.GetByType(Hrot.Map.Common.TkbEntityTypes.Urban_ArcheryTarget)))!["descriptors"]!.AsArray().Single(d => (string)d!["type"]! == nameof(ArcheryTargetDto))!["data"]!.AsObject();
        var dto = h.Real.GetByType(Hrot.Map.Common.TkbEntityTypes.Urban_ArcheryTarget).GetDescriptor<ArcheryTargetDto>()!;
        Assert.Equal(dto.Rings, (int)archery["Rings"]!);
        Assert.Equal((double)dto.RingWidthM, (double)archery["RingWidthM"]!, 5);
    }
}

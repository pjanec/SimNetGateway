using System.Numerics;
using System.Reflection;
using Quaternion = System.Numerics.Quaternion;
using Fdp.Core;
using Fdp.Toolkit.Behavior.Components;
using Fdp.Toolkit.Behavior.Possession;

using Fdp.Toolkit.Replication.Components;
using Hrot.Common;
using Hrot.Map.Common.Components;
using Hrot.Training.Contracts;
using Hrot.Training.Station;
using SimNetGateway.Gateway.HrotDis;
using SimNetGateway.Protocol.Hrot;
using HG = Hrot.Gameplay;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-039 (T-091, P-5): a seat that names a desk is an instructor-led TRAINEE station that drives HROT's REAL training flow - never a second copy of it. The composition is HROT's own, made small: a training NAS seeded from HROT's
/// <c>training/</c> and the scenario <c>tr-checkin-spawn</c> (its training block names the role <c>Trainee</c>), <c>TrainingComposition</c> (the host, the service, the <c>TrainingGate</c>), <c>TrainingSeats</c> with HROT's <c>TrainingFlow</c>
/// environment, HROT's real <c>DeployProcessorSystem</c> with that gate over the in-process hub and HROT's real <c>PossessionSystem</c>. The properties: the seat's HROT station is <c>seat + 1</c> (its own station id) bound to the desk; the slot says
/// <c>Idle</c> until a check-in at the desk, then the flow runs (WaitingLive, Spawning, Running) and the deploy request carries the trainee and his check-in, and the slot is Playing on the man with <c>Trainee</c> named; a seat without a desk is
/// unchanged and says no training; a node without training seats says why; the world boundary closes HROT's station.
/// </summary>
public class TraineeStationTests : IDisposable
{
    private const string Desk = "desk-01";
    private const int RoleId = 900, PointId = 910;

    private sealed class Box
    {
        public TrainingSeats? Seats;
    }

    private sealed class Range : PackHarness
    {
        private long _ms = 1_000;
        private int _nextMan = 5000;
        private readonly PossessionSystem _possession = new("OperatorControl");
        private readonly HG.ServerPlayerSlotReaderSystem _slots;
        private readonly Box _box;

        public readonly string Nas = Path.Combine(Path.GetTempPath(), "gw-trainee-" + Guid.NewGuid().ToString("N"));
        public readonly TrainingComposition Composition;
        public readonly HG.DeployProcessorSystem Processor;
        public readonly List<(long Tkb, IReadOnlyList<object> Components)> Spawns = new();
        public readonly Guid Exercise = Guid.NewGuid();

        public Range(Box box, Func<int, string?>? desk, bool withSeats = true)
            : base(seats: 2, traineeDesk: desk, trainingSeats: () => box.Seats)
        {
            _box = box;
            Seed();
            Composition = TrainingComposition.Compose(new TrainingCompositionOptions { NasRoot = Nas, NodeId = LocalNodeId, NodeName = () => "gw-test", HostRole = "editor" });
            Reg<Playable>();
            Reg<DeployRole>();
            Reg<SpawnArea>();
            Reg<BehaviorState>();
            Reg<PossessedBy>();
            Reg<OperatorInput>();
            Reg<GameplaySettings>();
            Reg<TraineeOf>();
            Reg<Fdp.Toolkit.Scenario.RefKey>();
            World.RegisterManagedComponent<EditablePolyline>();
            if (!World.Bus.IsRegistered<Fdp.Toolkit.Behavior.Events.ClearBehaviorEvent>())
            {
                World.Bus.Register<Fdp.Toolkit.Behavior.Events.ClearBehaviorEvent>();
            }

            World.RegisterManagedEvent<Fdp.Toolkit.Behavior.Events.AssignBehaviorEvent>();
            var end = HG.LocalGameplayHub.Of(World).ServerEnd();
            Processor = new HG.DeployProcessorSystem(end, Map, LocalNodeId, election: null, nowMs: () => _ms, spawner: Spawn, rng: new Random(7), training: Composition.Gate);
            _slots = new HG.ServerPlayerSlotReaderSystem(end);
            var role = World.CreateEntity();
            World.AddComponent(role, new NetworkIdentity { Value = RoleId });
            World.AddComponent(role, new DeployRole { Side = ForceId.Friend, PersonTkbType = (TkbTypeId)300, Name = new FixedString32("Trainee"), MaxCount = 0 });
            Map.Register(RoleId, role);
            var start = World.CreateEntity();   // the scenario's @Start: the role's spawn point
            World.AddComponent(start, new NetworkIdentity { Value = PointId });
            World.AddComponent(start, new Fdp.Toolkit.Scenario.RefKey("Start"));
            World.AddComponent(start, new EntityInfo { Name = new FixedString64("Start"), ForceId = ForceId.Friend });
            World.AddComponent(start, new SimTransform { Position = new Vector3(100, 100, 0), Rotation = Quaternion.Identity });
            World.AddComponent(start, new SpawnArea { Side = ForceId.Friend, FacingDeg = 90f });
            World.SetManagedComponent(start, new EditablePolyline { Points = [new(-2, -2), new(2, -2), new(2, 2), new(-2, 2)] });
            Map.Register(PointId, start);
            if (withSeats)
            {
                box.Seats = new TrainingSeats(() => World, () => Map, () => null, () => new NodeId(LocalNodeId), () => Composition.Gate, () => new TrainingFlowEnv(
                    World: () => World, State: () => State, ExerciseId: () => Exercise, LoadedScenario: () => "tr-checkin-spawn", Send: _ => { }, LoadFailed: _ => null,
                    Host: () => Composition.Host, Service: () => Composition.Host.Service, NowMs: () => _ms));
            }
        }

        public HrotPlayerStation Seat(int n) => System.PlayerSeats[n - 1];

        public TrainingSeats Seats => _box.Seats!;

        public void RunSteps(int n)
        {
            for (int i = 0; i < n; i++)
            {
                Step();
            }
        }

        private void Reg<T>()
            where T : unmanaged
        {
            if (!World.IsComponentTypeRegistered<T>())
            {
                World.RegisterComponent<T>();
            }
        }

        /// <summary>The NAS: HROT's own training/ tree and the check-in scenario, copied (the seed the editor starts from) and the evaluation macro.</summary>
        private void Seed()
        {
            string hrot = typeof(TraineeStationTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "HrotRoot").Value!;
            Copy(Path.Combine(hrot, "training"), Path.Combine(Nas, "training"));
            Copy(Path.Combine(hrot, "scenarios", "tests", "tr-checkin-spawn"), Path.Combine(Nas, "scenarios", "tests", "tr-checkin-spawn"));
            Copy(Path.Combine(hrot, "macros", "test", "tr-flow-eval"), Path.Combine(Nas, "macros", "test", "tr-flow-eval"));   // the evaluation macro the scenario's training block points at
        }

        private static void Copy(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string dst = Path.Combine(to, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(f, dst);
            }
        }

        protected override void AfterSystem(float dt)
        {
            _ms += 17;
            Processor?.Execute(World, dt);
            _slots?.Execute(World, dt);
            _possession.Execute(World, dt);
            _box.Seats?.Tick();   // HROT's host ticks its training seats (the editor's TrainingStationCore.Tick)
        }

        private int Spawn(long tkb, SimTransform at, IReadOnlyList<object> comps, int preAllocatedNetId = 0)
        {
            int id = preAllocatedNetId != 0 ? preAllocatedNetId : _nextMan++;
            Spawns.Add((tkb, comps));
            var e = AddHrotEntity(id, at.Position, tkb: 300);
            World.SetComponent(e, at);
            World.AddComponent(e, new BehaviorState());
            World.SetAuthority<BehaviorState>(e, true);
            return id;
        }

        public void Run(Func<bool> done, string what, int maxMs = 30_000)
        {
            long until = Environment.TickCount64 + maxMs;
            while (!done())
            {
                Assert.True(Environment.TickCount64 < until, "timed out: " + what + " :: " + string.Join(" | ", System.PlayerSeats.Select(s => $"{s.Station}:{s.Slot.State}/{s.Slot.Training}/'{s.Slot.Trainee}'/'{s.Slot.Reason}'")));
                Step();
                Thread.Sleep(2);
            }
        }

        public void DisposeNas()
        {
            Composition.Dispose();
            try { Directory.Delete(Nas, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private readonly List<Range> _ranges = new();

    public void Dispose()
    {
        foreach (var r in _ranges)
        {
            r.Dispose();
            r.DisposeNas();
        }
    }

    private Range Make(Func<int, string?>? desk, bool withSeats = true)
    {
        var r = new Range(new Box(), desk, withSeats);
        _ranges.Add(r);
        return r;
    }

    private static string? DeskOfSeat1(int seat) => seat == 1 ? Desk : null;

    [Fact]
    public void A_seat_with_a_desk_binds_HROTs_station_seat_plus_one_and_waits_for_a_check_in_while_the_other_seat_is_unchanged()
    {
        var h = Make(DeskOfSeat1);
        h.Run(() => h.Seat(1).Slot.Training == HrotTrainingFlowState.Idle, "the flow of the desk");
        var flow = Assert.IsType<TraineePlayerFlow>(h.Seat(1).Flow);
        Assert.Equal(2, flow.TrainingStation);   // gateway seat 1 = StationId.Of(node, 1) = HROT training station 2
        Assert.Equal(h.Seats.StationOf(2).Value, h.Seat(1).Station);   // the seat's own station id IS HROT's station 2
        Assert.Same(h.Seats.ExistingFlow(2), flow.Flow);   // the flow it reads is HROT's, made by HROT's seats
        Assert.Equal(Desk, flow.Flow!.Station);
        Assert.Equal(PlayerSlotState.Waiting, h.Seat(1).Slot.State);
        Assert.Equal(Desk, h.Composition.Gate.StationIdOf(h.Seat(1).Station));   // the seat's own station id is bound to the desk on HROT's gate
        Assert.Empty(h.Seat(1).Offers);
        // seat 2 has no desk: not a trainee, no training in its slot, HROT's station 3 never made
        Assert.IsNotType<TraineePlayerFlow>(h.Seat(2).Flow);
        Assert.Equal((HrotTrainingFlowState.None, (string?)null), (h.Seat(2).Slot.Training, h.Seat(2).Slot.Trainee));
        Assert.Null(h.Seats.ExistingFlow(3));
    }

    [Fact]
    public async Task A_check_in_at_the_desk_leads_to_a_deploy_request_carrying_the_trainee_and_his_check_in_and_a_Playing_slot_naming_him()
    {
        var h = Make(DeskOfSeat1);
        h.Run(() => h.Seat(1).Slot.Training == HrotTrainingFlowState.Idle, "the flow of the desk");
        var r = await h.Composition.Host.Service.CheckInAsync(new CheckInRequest("req-gw-1", Desk, "DEV-001", null, Array.Empty<string>(), null, CheckInMode.InstructorLed));
        Assert.True(r.Ok, r.Refusal?.Message);
        string checkIn = r.Value!.CheckIn;
        h.Run(() => h.Seat(1).Slot.State == PlayerSlotState.Playing, "the trainee plays");

        var slot = h.Seat(1).Slot;
        Assert.Equal("dev-trainee-1", slot.Trainee);
        Assert.Equal(HrotTrainingFlowState.Running, slot.Training);
        Assert.NotEqual(0, slot.UnitId);
        Assert.True(h.Map.TryGetEntity(slot.UnitId, out var man) && h.World.IsAlive(man));
        Assert.Equal(h.Seat(1).Station, PossessionSystem.HolderOf(h.World, man));   // possessed by the seat's own station: the control frames of the seat drive him

        // the ONE deploy request HROT's flow sent: the role's man made with TraineeOf (the trainee and the check-in)
        var spawn = Assert.Single(h.Spawns);
        var of = spawn.Components.OfType<TraineeOf>().Single();
        Assert.Equal(("dev-trainee-1", checkIn), (of.TraineeKey.ToString(), of.CheckIn.ToString()));

        // HROT's flow is the one that holds the station: its snapshot agrees with the slot
        var flow = ((TraineePlayerFlow)h.Seat(1).Flow).Flow!;
        var snap = flow.Snapshot();
        Assert.Equal((TrainingFlowMode.InstructorLed, "dev-trainee-1", Desk, slot.UnitId), (snap.Mode, snap.Trainee, snap.Station, flow.ManNetId));

        // the trainee leaves: HROT's flow gives the run up
        h.Seat(1).Leave();
        h.Run(() => flow.State is TrainingFlowState.Debriefing or TrainingFlowState.Saving, "the run is given up");
    }

    [Fact]
    public void A_node_without_training_seats_says_so_and_a_boundary_closes_HROTs_station()
    {
        var none = Make(DeskOfSeat1, withSeats: false);
        none.RunSteps(5);
        Assert.Equal((PlayerSlotState.Waiting, HrotTrainingFlowState.None, "this node has no training seats"), (none.Seat(1).Slot.State, none.Seat(1).Slot.Training, none.Seat(1).Slot.Reason));

        var h = Make(DeskOfSeat1);
        h.Run(() => h.Seat(1).Slot.Training == HrotTrainingFlowState.Idle, "the flow of the desk");
        var seats = h.Seats;
        Assert.NotNull(seats.ExistingFlow(2));
        h.Adapter.Reset(h.World);
        h.System.PlayerSeats[0].Boundary();
        Assert.Null(seats.ExistingFlow(2));   // closed: the flow and the seat disposed, the gate binding dropped
        Assert.Null(h.Composition.Gate.StationIdOf(h.Seat(1).Station));
        h.Run(() => h.Seat(1).Slot.Training == HrotTrainingFlowState.Idle, "bound again in the next world");
    }
}

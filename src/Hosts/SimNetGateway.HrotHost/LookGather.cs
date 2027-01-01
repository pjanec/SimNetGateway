using Fdp.Toolkit.Behavior.Components;
using System.Numerics;
using Fdp.Core;
using Fdp.Interfaces;
using Fdp.Toolkit.Behavior;
using Fdp.Toolkit.Combat;
using Fdp.Toolkit.Combat.Contracts;
using Fdp.Toolkit.Combat.Events;
using Fdp.Toolkit.Motion;
using Fdp.Toolkit.Navigation;
using Fdp.Toolkit.Tkb.Domain;
using Fdp.Toolkit.Physics.BodyParts;
using Fdp.Toolkit.Replication.Components;
using Fdp.Toolkit.Time;
using Hrot.Look;
using Hrot.Look.Effects;
using Hrot.Look.People;
using Hrot.Look.Vehicles;
using SimNetGateway.Engine.InMemory;
using SimNetGateway.Protocol.Hrot;

// HROT's look library (Hrot.Look) decides how the simulation looks; these gathers only call it and copy its answers into pivot messages (DD-017 3.10). No
// rule of HROT is copied here.
namespace SimNetGateway.HrotHost;

/// <summary>
/// Effects from STATE (HROT R-11007, DD-019 9 Round 6): every effect entity HROT's spawner made (live) or a recording holds (replay), rebuilt into an <see cref="EffectSpec"/> by
/// <c>EffectRules.SpecOf</c> and sent once, keyed on the entity and its birth time (never re-sent on a later frame). Entering or leaving a replay, a seek or any jump of the clock
/// only takes what is there as already sent. One path for live and replay: it needs the node to run HROT's effect spawner (every map host does).
/// </summary>
internal sealed class EffectGather
{
    private readonly HashSet<(Entity Entity, double BornAt)> _seen = new();
    private readonly HashSet<(Entity Entity, double BornAt)> _present = new();
    private EntityQuery? _query;
    private EntityRepository? _queryWorld;
    private bool _synced;
    private bool _replaying;
    private double _time;

    /// <summary>Effects sent since the last <see cref="Clear"/>.</summary>
    public long Sent { get; private set; }

    public void Clear()
    {
        _seen.Clear();
        _present.Clear();
        _synced = false;
        _query = null;
        _queryWorld = null;
        Sent = 0;
    }

    public int Gather(EntityRepository world, ITkbDatabase? tkb, InMemoryInbound inbound, double simNow, bool replaying, double jumpSeconds, TkbGather? types = null)
    {
        if (!world.IsComponentTypeRegistered<Lifespan>() || !world.IsComponentTypeRegistered<TkbIdentity>() || !world.IsComponentTypeRegistered<SimTransform>())
        {
            return 0;
        }

        if (!ReferenceEquals(_queryWorld, world))
        {
            _queryWorld = world;
            _query = world.Query().With<Lifespan>().With<TkbIdentity>().With<SimTransform>().Build();
        }

        bool baseline = !_synced || replaying != _replaying || simNow < _time - 1e-6 || simNow - _time > jumpSeconds;
        _synced = true;
        _replaying = replaying;
        _time = simNow;
        _present.Clear();
        int sent = 0;
        bool hasCause = world.IsComponentTypeRegistered<Hrot.Map.Common.Components.EffectCause>();
        foreach (var e in _query!)
        {
            var key = (e, (double)world.GetComponentRO<Lifespan>(e).BornAtSimSeconds);
            _present.Add(key);
            if (!_seen.Add(key) || baseline)
            {
                continue;
            }

            // a round's impact is read from what the entity says (T-051, HROT CE-11024 / R-11007): the SAME entity that gives the puff and the mark gives the Impact, once, live or restored
            if (hasCause)
            {
                PublishImpact(world, e, key.Item2, inbound, types);
            }

            if (!EffectRules.SpecOf(world, e, tkb, out var spec))
            {
                continue;
            }

            Publish(world, in spec, inbound);
            sent++;
        }

        _seen.IntersectWith(_present);
        Sent += sent;
        return sent;
    }

    /// <summary>
    /// One <see cref="HrotImpact"/> for an effect entity whose <c>EffectCause.Impact</c> is not 0 (kind = Impact - 1, HROT's <c>ImpactKind</c>; 0 = a detonation or a shot: no Impact). Position and time are the effect's own, the surface,
    /// material, munition and shooter are what the cause says; the normal is the cause's (HROT CE-11030; all 0 = not stated). HROT stamps ONE effect of a round's impact (its puff) with a non-zero Impact, so there is no folding here (T-057).
    /// </summary>
    private static void PublishImpact(EntityRepository world, Entity e, double bornAt, InMemoryInbound inbound, TkbGather? types)
    {
        if (!world.HasComponent<Hrot.Map.Common.Components.EffectCause>(e))
        {
            return;
        }

        var cause = world.GetComponentRO<Hrot.Map.Common.Components.EffectCause>(e);
        if (cause.Impact == 0)
        {
            return;
        }

        var at = (Vector3)world.GetComponentRO<SimTransform>(e).Position;
        types?.Reference(cause.Ammo);
        inbound.Enqueue(new HrotImpact(bornAt, new HrotVec3(at.X, at.Y, at.Z), new HrotVec3(cause.Normal.X, cause.Normal.Y, cause.Normal.Z), PivotEnum<HrotEffectSurface>.Of((EffectSurface)cause.Surface), PivotEnum<HrotImpactKind>.Of((ImpactKind)(cause.Impact - 1)), cause.Ammo,
            LookIds.NetworkIdOf(world, cause.Shooter), MaterialOf(cause.Material), LookIds.NetworkIdOf(world, cause.Target)));   // T-100 (CE-11119): the obstacle the round marked, 0 = the static world
    }

    /// <summary>The name of HROT's impact material ("" for Unknown and for a value HROT does not define).</summary>
    internal static string MaterialOf(byte material) =>
        material != 0 && Enum.IsDefined(typeof(ImpactMaterial), material) ? ((ImpactMaterial)material).ToString() : string.Empty;

    private static void Publish(EntityRepository world, in EffectSpec s, InMemoryInbound inbound)
    {
        int anchor = 0;
        byte mount = 0;
        if (s.Anchor is { } a)
        {
            anchor = LookIds.NetworkIdOf(world, a.Shooter);
            mount = (byte)a.WeaponIndex;
        }

        // HROT's enumerations go as the pivot's enums, mapped by member name (the plugins never decode HROT's numbers)
        var msg = new HrotEffect(PivotEnum<HrotEffectKind>.Of(s.Kind), PivotEnum<HrotEffectSize>.Of(s.SizeClass), PivotEnum<HrotEffectSurface>.Of(s.Surface), (ulong)s.MunitionDis.Value, s.EffectType, new HrotVec3(s.At.X, s.At.Y, s.At.Z),
            new HrotQuat(s.Rotation.X, s.Rotation.Y, s.Rotation.Z, s.Rotation.W), anchor, mount, s.Lifetime, s.Size, s.StartedAt);
        inbound.Enqueue(in msg);
    }
}

/// <summary>A person's outfit: <c>PersonLook.Of</c> when something it depends on may have changed, sent once and again only when the outfit differs.</summary>
internal sealed class AppearanceGather
{
    private sealed class Book
    {
        public long Type;
        public ForceId Side;
        public uint Colour;
        public bool HasColour;
        public PersonAppearance Last;
        public bool HasSent;
    }

    private readonly Dictionary<int, Book> _book = new();

    public void Forget(int id) => _book.Remove(id);

    public void Clear() => _book.Clear();

    public bool TryGather(EntityRepository world, ITkbDatabase? tkb, Entity e, int id, out HrotPersonAppearance message)
    {
        message = default;
        if (tkb is null || !world.IsComponentTypeRegistered<TkbIdentity>() || !world.HasComponent<TkbIdentity>(e))
        {
            return false;
        }

        long type = world.GetComponentRO<TkbIdentity>(e).TkbType;
        var side = PersonLook.SideOf(world, e);
        var colour = PersonLook.ColourOf(world, e, default);
        uint packed = Pack(colour);
        bool hasColour = PersonLook.HasEntityColour(world, e);
        if (_book.TryGetValue(id, out var book) && book.Type == type && book.Side == side && book.Colour == packed && book.HasColour == hasColour)
        {
            return false;   // nothing the outfit is drawn from changed
        }

        book ??= _book[id] = new Book();
        book.Type = type;
        book.Side = side;
        book.Colour = packed;
        book.HasColour = hasColour;
        if (PersonLook.Of(world, e, tkb) is not { } look)
        {
            return false;
        }

        if (book.HasSent && book.Last.Equals(look))
        {
            return false;   // HROT's outfit is the same: nothing to name, nothing to send
        }

        book.Last = look;
        book.HasSent = true;
        message = Map(id, in look);
        return true;
    }

    private static HrotPersonAppearance Map(int id, in PersonAppearance a)
    {
        var o = a.Outfit;
        byte side = a.Side switch { ForceId.Friend => 1, ForceId.Hostile => 2, _ => 3 };
        return new HrotPersonAppearance(id, a.Seed, side,
            Pack(o.Top), Pack(o.Sleeve), Pack(o.Bottom), Pack(o.Shin), Pack(o.Skin), Pack(o.Hair), Pack(o.Tie), Pack(o.HeadCloth), Pack(o.OverColour), Pack(o.ExtraColour),
            o.HairStyle.ToString(), o.Legwear.ToString(), o.Camo.ToString(), o.TopKind.ToString(), o.HeadKind.ToString(), o.OverKind.ToString(), o.ExtraKind.ToString(),
            o.Face.Beard.ToString(),
            o.Suit, o.Child, o.Soldier, o.Police, o.Riot, o.Woman, o.Dressed, o.FacePaint,
            o.Face.EyeSpacing, o.Face.MouthHalfWidth, o.Face.BrowHalfHeight, Pack(o.Face.EyeColour), Pack(o.Face.Lips));
    }

    private static uint Pack(Rgba c) => ((uint)c.R << 24) | ((uint)c.G << 16) | ((uint)c.B << 8) | c.A;
}

/// <summary>A vehicle's look: part conditions, kill kind, flames and smoke, openings, lights (with one <see cref="BrakeLights"/> tracker); sent when it changes.</summary>
internal sealed class VehicleLookGather
{
    private const float ProgressSteps = 50f;
    private const float DeRigStep = 0.05f;

    private readonly Dictionary<int, HrotVehicleLook> _sent = new();
    private readonly BrakeLights _brakes = new();
    private readonly List<(byte Part, byte State)> _parts = new();
    private readonly List<(byte Opening, float Progress)> _openings = new();
    private readonly List<byte> _crew = new();
    private readonly List<HrotOpeningMotion> _motions = new();

    private readonly FrameLayoutGather? _layouts;

    /// <summary>DD-047: the most rope anchors the contract carries.</summary>
    public const int MaxRopeAnchors = 8;

    private readonly HashSet<Entity> _ropeUsers = new();   // the carriers a man is on a rope of, this frame
    private readonly List<HrotVec3> _ropes = new(MaxRopeAnchors);
    private EntityRepository? _descentWorld;
    private EntityQuery? _descentQuery;

    public VehicleLookGather(FrameLayoutGather? layouts = null) => _layouts = layouts;

    public void Forget(int id) => _sent.Remove(id);

    public void Clear()
    {
        _sent.Clear();
        _ropeUsers.Clear();
        _descentWorld = null;
        _descentQuery = null;
    }

    /// <summary>DD-047: once per frame before the looks - who is on whose rope (HROT's own drawing rule: a FastRope descent that is not Landed and not Falling).</summary>
    public void Begin(EntityRepository world)
    {
        _ropeUsers.Clear();
        if (!ReferenceEquals(_descentWorld, world))
        {
            if (!world.IsComponentTypeRegistered<Descent>())
            {
                return;
            }

            _descentWorld = world;
            _descentQuery = world.Query().With<Descent>().Build();
        }

        foreach (var man in _descentQuery!)
        {
            var d = world.GetComponentRO<Descent>(man);
            if (d.Kind == DescentKind.FastRope && d.Phase is not (DescentPhase.Landed or DescentPhase.Falling) && !d.Anchor.IsNull)
            {
                _ropeUsers.Add(d.Anchor);
            }
        }
    }

    /// <summary>
    /// DD-047 (D-6): the ropes of a carrier - out while it holds at a Rope stop (<c>NavigationStatus.Phase == Roping</c>) or a man is on one, as long as HROT can anchor one (the carrier alive). Their places in the carrier's frame are
    /// HROT's: the type's <c>RopeAnchors</c>, else two (one per side door, HROT's own count) at <c>DescentRules.DefaultAnchor</c>. Fills <see cref="_ropes"/>.
    /// </summary>
    private bool RopesOf(EntityRepository world, Entity e, out float length)
    {
        length = 0f;
        _ropes.Clear();
        bool roping = world.IsComponentTypeRegistered<NavigationStatus>() && world.HasComponent<NavigationStatus>(e)
            && world.GetComponentRO<NavigationStatus>(e).Phase == NavigationPhase.Roping;
        if (!roping && !_ropeUsers.Contains(e))
        {
            return false;
        }

        if (!DescentRules.TryAnchor(world, new Descent { Anchor = e }, out _, out _, out _))
        {
            return false;   // a dead or unplaced carrier has no rope (HROT's own rule)
        }

        length = DescentRules.RopeLength(world, e);
        CarrierDefDto? def = null;
        if (Fdp.Toolkit.Combat.CombatTkb.TryGetTemplate(world, e, out var template))
        {
            def = template.GetDescriptor<CarrierDefDto>();
        }

        if (def is { RopeAnchors.Count: > 0 })
        {
            for (int i = 0; i < def.RopeAnchors.Count && i < MaxRopeAnchors; i++)
            {
                var a = def.RopeAnchors[i];
                _ropes.Add(new HrotVec3(a.X, a.Y, a.Z));
            }
        }
        else
        {
            for (int i = 0; i < 2; i++)
            {
                var a = DescentRules.DefaultAnchor(i);
                _ropes.Add(new HrotVec3(a.X, a.Y, a.Z));
            }
        }

        return true;
    }

    private static bool SameAnchors(IReadOnlyList<HrotVec3>? a, List<HrotVec3> b)
    {
        if ((a?.Count ?? 0) != b.Count)
        {
            return false;
        }

        for (int i = 0; i < b.Count; i++)
        {
            if (a![i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    public bool TryGather(EntityRepository world, ITkbDatabase? tkb, Entity e, int id, double now, out HrotVehicleLook message)
    {
        _parts.Clear();
        for (byte part = 0; part < PartDamage.MaxParts; part++)
        {
            var state = VehicleLook.PartState(world, e, part);
            if (state != PartLook.Intact)
            {
                _parts.Add((part, (byte)state));
            }
        }

        _openings.Clear();
        _crew.Clear();
        _motions.Clear();
        if (tkb is not null && world.IsComponentTypeRegistered<TkbIdentity>() && world.HasComponent<TkbIdentity>(e)
            && tkb.TryGetByType(world.GetComponentRO<TkbIdentity>(e).TkbType, out var template))
        {
            var catalog = VehicleOpeningsCatalog.Of(template);
            for (int slot = 0; slot < catalog.Length; slot++)
            {
                var opening = catalog[slot];
                float progress = MathF.Round(VehicleLook.OpeningProgress(world, e, opening.Id, now) * ProgressSteps) / ProgressSteps;
                _openings.Add((opening.Id, progress));
                _motions.Add(MotionOf(world, e, slot, opening));
                if (VehicleLook.CrewExposed(world, e, opening.Id))
                {
                    _crew.Add(opening.Id);
                }
            }
        }

        var destruction = PivotEnum<HrotKillKind>.Of(VehicleLook.Destruction(world, e));   // HROT's destruction kind, by member name
        bool turret = VehicleLook.TurretThrown(world, e), burning = VehicleLook.Burning(world, e, now), smoking = VehicleLook.Smoking(world, e, now);
        uint lights = VehicleLook.Lights(world, e, now, _brakes);
        bool airborne = Airborne.Of(world, e);   // T-079: HROT's one flight-state rule (the same call the animal gather makes)
        var bridgeLayer = PivotEnum<HrotBridgeLayer>.Of(Hrot.UI.Common.Map3D.BridgeLayerLook.Of(world, e));   // T-083: HROT's one rule for an engineer's span (NoSpan for every other vehicle)
        bool flail = Hrot.UI.Common.Map3D.FlailActivity.IsOn(world, e);   // HROT's own reader (the drum and the loop ask the same place)

        // the rotor / engine level spools at a constant rate: HROT's spool is sent as data (target, level at the change, when, seconds per full scale) and only a change of it
        // sends a message; a spool the rule does not describe this way would stay continuous (every HROT spool is this rule: HeatSource state + Since + spin seconds)
        float rotor = VehicleLook.RotorSpeed(world, e, now);
        var (rotorTarget, rotorFrom, rotorAt, rotorSeconds) = SpoolOf(world, tkb, e, id, now);
        string layout = _layouts?.KeyOf(id) ?? string.Empty;   // DD-046: the key of the vehicle's moving-building layout
        bool ropesOut = RopesOf(world, e, out float ropeLength);   // DD-047
        // DD-048: the display smoke, HROT's replicated state; OwnRgba only resolves a switch inside HROT and is never sent
        bool smokeOn = false;
        uint smokeRgba = 0u;
        double smokeSince = 0.0;
        if (world.IsComponentTypeRegistered<DisplaySmoke>() && world.HasComponent<DisplaySmoke>(e))
        {
            var smoke = world.GetComponentRO<DisplaySmoke>(e);
            smokeOn = smoke.On != 0;
            smokeRgba = smoke.Rgba;
            smokeSince = smoke.Since;
        }

        // DD-049: a vehicle's own descent (DD-047's enums) and its cargo rig, HROT's replicated Descent and CargoRig; none is None / false / 0
        var descentKind = HrotDescentKind.None;
        var descentPhase = HrotDescentPhase.Exit;
        double phaseStart = 0.0;
        float canopyOpenSeconds = 0f;
        if (world.IsComponentTypeRegistered<Descent>() && world.HasComponent<Descent>(e))
        {
            var d = world.GetComponentRO<Descent>(e);
            if (d.Kind != DescentKind.None)
            {
                descentKind = PivotEnum<HrotDescentKind>.Of(d.Kind);
                descentPhase = PivotEnum<HrotDescentPhase>.Of(d.Phase);
                phaseStart = d.PhaseSince.Seconds;
                canopyOpenSeconds = d.Kind == DescentKind.CargoDrop ? CargoDrop.OpenSeconds : 0f;
            }
        }

        bool rigged = CargoRig.Holds(world, e), touchedDown = false;
        byte failedCanopies = 0;
        float deRig = 0f;
        if (world.IsComponentTypeRegistered<CargoRig>() && world.HasComponent<CargoRig>(e))
        {
            var rig = world.GetComponentRO<CargoRig>(e);
            failedCanopies = rig.FailedCanopies;
            deRig = rig.DeRigged01;
            touchedDown = rig.TouchdownMps > 0f;
        }

        // DD-051: the emergency beacon and siren, HROT's replicated flags; the crew's switch bit is state, not an effect, and is never read
        bool beacon = false, siren = false;
        float searchAz = 0f, searchEl = 0f;   // DD-053: the searchlight's aim in the vehicle's frame, as HROT stores it
        if (world.IsComponentTypeRegistered<VehicleLights>() && world.HasComponent<VehicleLights>(e))
        {
            var emergency = world.GetComponentRO<VehicleLights>(e);
            beacon = emergency.Beacon;
            siren = emergency.Siren;
            searchAz = emergency.SearchAz;
            searchEl = emergency.SearchEl;
        }

        bool known = _sent.TryGetValue(id, out var previous);
        // the de-rigging creeps over minutes: sent in steps of DeRigStep; reaching 1 flips CargoRigged (HROT's Holds), so the last bit is sent too
        bool deRigMoved = known && MathF.Abs(deRig - previous.CargoDeRig01) >= DeRigStep - 1e-5f;
        if (known && previous.Destruction == destruction && previous.TurretThrown == turret && previous.Burning == burning
            && previous.Smoking == smoking && previous.Lights == lights && SameParts(previous.Parts, _parts) && SameMotions(previous.OpeningMotions, _motions)
            && previous.RotorTarget == rotorTarget && previous.RotorFrom == rotorFrom && previous.RotorChangedAt == rotorAt && previous.RotorSpoolSeconds == rotorSeconds
            && SameCrew(previous.CrewExposed, _crew) && previous.FlailActive == flail && previous.Airborne == airborne && previous.BridgeLayer == bridgeLayer && previous.Layout == layout
            && previous.RopesOut == ropesOut && previous.RopeLength == ropeLength && SameAnchors(previous.RopeAnchors, _ropes)
            && previous.DisplaySmokeOn == smokeOn && previous.DisplaySmokeRgba == smokeRgba && previous.DisplaySmokeSince == smokeSince
            && previous.DescentKind == descentKind && previous.DescentPhase == descentPhase && previous.DescentPhaseStart == phaseStart && previous.CanopyOpenSeconds == canopyOpenSeconds
            && previous.CargoRigged == rigged && previous.CargoFailedCanopies == failedCanopies && previous.CargoTouchedDown == touchedDown && !deRigMoved
            && previous.EmergencyBeacon == beacon && previous.Siren == siren
            && previous.SearchAz == searchAz && previous.SearchEl == searchEl)
        {
            message = default;
            return false;   // the steady path allocates nothing
        }

        message = new HrotVehicleLook(id, destruction, turret, burning, smoking, lights, _parts.ToArray(), _openings.ToArray(), rotor, _crew.Count == 0 ? null : _crew.ToArray(), flail,
            rotorTarget, rotorFrom, rotorAt, rotorSeconds, _motions.ToArray(), airborne, bridgeLayer, layout, ropesOut, ropeLength, _ropes.Count == 0 ? null : _ropes.ToArray(), smokeOn, smokeRgba, smokeSince,
            descentKind, descentPhase, phaseStart, canopyOpenSeconds, rigged, failedCanopies, deRig, touchedDown, beacon, siren, searchAz, searchEl);
        _sent[id] = message;
        return true;
    }


    /// <summary>
    /// An opening's timed motion from HROT's slot (<c>VehicleOpenings</c>: state + the time it began, progress derived by <c>VehicleOpenings.Progress</c> with the type's open
    /// seconds): Opening and Open go to 1, Closing and Closed to 0.
    /// </summary>
    private static HrotOpeningMotion MotionOf(EntityRepository world, Entity e, int slot, Fdp.Toolkit.Tkb.Domain.OpeningDto opening)
    {
        if (!world.IsComponentTypeRegistered<Fdp.Toolkit.Behavior.Components.VehicleOpenings>() || !world.HasComponent<Fdp.Toolkit.Behavior.Components.VehicleOpenings>(e))
        {
            return new HrotOpeningMotion(opening.Id, 0f, 0.0, opening.OpenSeconds);
        }

        ref readonly var openings = ref world.GetComponentRO<Fdp.Toolkit.Behavior.Components.VehicleOpenings>(e);
        if ((uint)slot >= openings.Count)
        {
            return new HrotOpeningMotion(opening.Id, 0f, 0.0, opening.OpenSeconds);
        }

        var s = openings.Slots[slot];
        float target = s.State is Fdp.Toolkit.Behavior.Components.OpeningState.Opening or Fdp.Toolkit.Behavior.Components.OpeningState.Open ? 1f : 0f;
        return new HrotOpeningMotion(opening.Id, target, s.Since, opening.OpenSeconds);
    }

    private static bool SameParts(IReadOnlyList<(byte Part, byte State)> a, List<(byte Part, byte State)> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < b.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameCrew(IReadOnlyList<byte>? a, List<byte> b)
    {
        if ((a?.Count ?? 0) != b.Count)
        {
            return false;
        }

        for (int i = 0; i < b.Count; i++)
        {
            if (a![i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameMotions(IReadOnlyList<HrotOpeningMotion>? a, List<HrotOpeningMotion> b)
    {
        if ((a?.Count ?? 0) != b.Count)
        {
            return false;
        }

        for (int i = 0; i < b.Count; i++)
        {
            if (a![i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The rotor / engine spool as data: the speed it moves to (HROT's own <c>VehicleLook.RotorSpeed</c> long after the change), the speed at the change (the same function
    /// at the change's time), when, and the seconds per full scale (the type's spin-up when rising, spin-down when falling). A state held from the start (no change time) is
    /// at its target at once.
    /// </summary>
    private static (float Target, float From, double ChangedAt, float Seconds) SpoolOf(EntityRepository world, ITkbDatabase? tkb, Entity e, int id, double now)
    {
        if (!world.IsComponentTypeRegistered<Fdp.Toolkit.Perception.Signatures.HeatSource>() || !world.HasComponent<Fdp.Toolkit.Perception.Signatures.HeatSource>(e))
        {
            return (0f, 0f, 0.0, 0f);
        }

        var src = world.GetComponentRO<Fdp.Toolkit.Perception.Signatures.HeatSource>(e);
        if (!src.IsEngine)
        {
            return (0f, 0f, 0.0, 0f);
        }

        double since = src.Since.Seconds;
        float target = VehicleLook.RotorSpeed(world, e, Math.Max(now, since) + 1.0e9);
        if (since <= 0.0)
        {
            return (target, target, 0.0, 0f);
        }

        float from = VehicleLook.RotorSpeed(world, e, since);
        Fdp.Interfaces.TkbTemplate? template = null;
        if (tkb is not null && world.IsComponentTypeRegistered<TkbIdentity>() && world.HasComponent<TkbIdentity>(e))
        {
            tkb.TryGetByType(world.GetComponentRO<TkbIdentity>(e).TkbType, out template);
        }

        var plant = Fdp.Toolkit.Perception.Signatures.ThermalDefaults.Of(template);
        float seconds = target >= from ? plant?.SpinUpSeconds ?? 0f : plant?.SpinDownSeconds ?? 0f;
        return (target, from, since, from == target ? 0f : seconds);
    }
}

internal static class LookIds
{
    public static int NetworkIdOf(EntityRepository world, Entity entity) =>
        !entity.IsNull && world.IsAlive(entity) && world.IsComponentTypeRegistered<NetworkIdentity>() && world.HasComponent<NetworkIdentity>(entity)
            ? world.GetComponentRO<NetworkIdentity>(entity).Value : 0;
}

using CycloneDDS.Schema;

namespace SimNetGateway.Protocol.DdsPlayer;

// The DPS topics (DD-017 sections 3 and 4). Frames: the simulation's local Cartesian frame in metres (x east, y north, z up),
// quaternion (x, y, z, w), simulation time in seconds. EntityId is the gateway's network id of the entity. Fields are only ever
// appended. Strings and sequences are bounded: names 64, kinds 32, colours as RGBA bytes.
//
// Rate classes (DpsRate attribute on each topic, DD-020 3.1): Fixed = once per instance or type; Discrete = on events, with no continuous field (a value that moves
// over time is a start time + target + duration); Continuous = by threshold plus a heartbeat, the client extrapolates; Event = as they happen. A new field goes into a
// topic of its class.
//
// Vocabulary: free strings that carry the producer's own names (garment kinds, camouflage, hair, objective kinds and groups, impact materials, weapon and ammunition
// names, effect types, gizmo layers and families) are names from the producer's vocabulary, which Session.Vocabulary names (e.g. "hrot/1"). TkbType and BuildingDamage
// are producer-specific extensions a client may ignore.
//
// QoS: state topics Reliable + TransientLocal + KeepLast 1 (a late joiner gets every live instance); event topics Reliable +
// Volatile + KeepLast 1024 (MoverTracks 16); player topics (client to gateway) Reliable + Volatile + KeepLast 1 with automatic liveliness.

#region Shared structs

[DdsStruct]
public partial struct Vec3d { public double X, Y, Z; }

[DdsStruct]
public partial struct Vec3f { public float X, Y, Z; }

[DdsStruct]
public partial struct Quat { public float X, Y, Z, W; }

/// <summary>A DIS entity type (7 fields).</summary>
[DdsStruct]
public partial struct DisType
{
    public byte Kind, Domain;
    public ushort Country;
    public byte Category, Subcategory, Specific, Extra;
}

[DdsStruct]
[DdsManaged]
public partial struct NameItem
{
    [MaxLength(32)] public string Name;
}

#endregion

#region World state (gateway to client)

/// <summary>One instance: the exercise and the geo reference.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Session)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Session
{
    public int ProtocolMajor, ProtocolMinor;
    public SessionMode Mode;
    /// <summary>The simulation time at the last change of the session (mode, running, origin), not a clock: a client takes the time from <c>EntityState.SimTime</c>.</summary>
    public double SimTime;
    public double TimeScale;
    /// <summary>Changes on a world boundary (a reload or an in-place restore): a client drops its caches, joins again and re-sends its <c>GizmoView</c> (DD-017 3.11).</summary>
    public uint WorldEpoch;
    [MaxLength(64)] public string Terrain;
    [MaxLength(64)] public string StationName;
    public int UtmZone;
    public bool UtmNorthern;
    public double OriginEasting, OriginNorthing;
    /// <summary>The producer vocabulary the free strings of this session come from, as "name/version" (e.g. "hrot/1"); empty = not stated. See the client guide for the lists.</summary>
    [MaxLength(32)] public string Vocabulary;
    /// <summary>The format of the terrain export that <see cref="BuildingDamage.Building"/> keys refer to, as "name/version" (e.g. "hrot-terrain/1"); empty = no such export.</summary>
    [MaxLength(32)] public string TerrainFormat;
    /// <summary>The content hash of the BASE terrain the exercise runs on; empty = not stated. With <see cref="Terrain"/> and <see cref="TerrainOverlayHash"/> a client picks its terrain bundle and fails its <c>ClientWorld</c> with a reason when it has none (T-048).</summary>
    [MaxLength(64)] public string TerrainBaseHash;
    /// <summary>The content hash of the overlay merged into the resident terrain; empty = no overlay.</summary>
    [MaxLength(64)] public string TerrainOverlayHash;
    /// <summary>The scenario's UTC clock (DD-038): UTC <c>DateTime.Ticks</c> (100 ns since 0001-01-01) at simulation time 0; the UTC of any simulation time is this + time, which is what the sun, the moon and the thermal model run on. 0 = not stated. Changes with the scenario's start time.</summary>
    public long ScenarioStartUtcTicks;
}

[DpsRate(DpsRateClass.Fixed)]
[DdsTopic(DpsProtocol.Entity)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Entity
{
    [DdsKey] public int EntityId;
    /// <summary>The simulation's type id (64-bit, as in the simulation's TKB).</summary>
    public long TypeId;
    public Domain Domain;
    public byte Side;
    [MaxLength(64)] public string Name;
    public DisType Dis;
    /// <summary>The unit a player can take (the simulation says so).</summary>
    public bool Playable;
    public int ParentId;
    /// <summary>A body-less commander (a squad, a platoon: an organisation with a position, the centroid of its members, and no body): the entity has no person, appearance or vehicle topics and a client must not give it a stand-in body. Its card (DD-024) is drawn at its position.</summary>
    public bool IsUnit;
}

[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.EntityState)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct EntityState
{
    [DdsKey] public int EntityId;
    public double SimTime;
    public Vec3d Position;
    public Quat Orientation;
    public Vec3f LinearVelocity, AngularVelocity;
    public Vec3f LinearAcceleration, AngularAcceleration;
    public PartCondition Damage;
    /// <summary>Roll about the body's forward axis in radians, right-hand rule: positive = the top toward the right, a left turn is negative. A two-wheeler's lean into a turn computed by the host; 0 for everything else. Orientation stays the simulation's.</summary>
    public float Bank;
}

/// <summary>A movable part of an entity (turret, gun, rotor, door ...).</summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.Articulation)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Articulation
{
    [DdsKey] public int EntityId;
    /// <summary>Identifies the part within its entity; opaque to a client (use <see cref="PartKind"/> and <see cref="Index"/> to know what it is).</summary>
    [DdsKey] public int PartId;
    /// <summary>Superseded by <see cref="PartKind"/>: the producer's name of the kind ("Turret"); kept equal to it.</summary>
    [MaxLength(32)] public string Kind;
    public double SimTime;
    /// <summary>Traverse in radians, counter-clockwise from the entity's forward (relative to the hull).</summary>
    public float Azimuth;
    /// <summary>Elevation in radians, up from the part's own plane.</summary>
    public float Elevation;
    /// <summary>Linear extension in meters; 0 = unused.</summary>
    public float Extension;
    /// <summary>Angular rate in radians per second; 0 = unused.</summary>
    public float Rate;
    /// <summary>What kind of part this is.</summary>
    public ArticulationKind PartKind;
    /// <summary>The part's ordinal among the parts of its kind on the entity, from 0 (the first turret is 0).</summary>
    public int Index;
}

/// <summary>What a person's body does; the client chooses clips, blends and IK (DD-017 3.5).</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.PersonState)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct PersonState
{
    [DdsKey] public int EntityId;
    public double SimTime;
    public Stance Stance, TargetStance;
    /// <summary>Superseded by <see cref="StanceChangedAt"/> + <see cref="StanceSeconds"/>: the transition's progress 0..1 as of the last sample (0 when a transition began, 1 when settled); never streamed.</summary>
    public float StanceProgress;
    public WeaponPosture Posture;
    /// <summary>Superseded by <see cref="PersonAim"/>: the aim point as of the last sample of this topic; not re-sent when it moves.</summary>
    public Vec3d AimPoint;
    public byte ActiveSlot;
    public HeldItem Held;
    /// <summary>Superseded by <see cref="PersonAim"/> (<c>HasLookTarget</c>, <c>LookTarget</c>, <c>HeadYaw</c>): the values as of the last sample of this topic; not re-sent when they change.</summary>
    public bool HasLookTarget;
    public Vec3d LookTarget;
    public float HeadYaw;
    public Gesture Gesture;
    public Injury Injury;
    public ActionKind Action;
    /// <summary>The entity or door the action is about (0 = none).</summary>
    public int ActionTargetId;
    public ActionState ActionState;
    /// <summary>The simulation time the action started running.</summary>
    public double ActionStartSimTime;
    public int SeatVehicleId;
    public SeatRole SeatRole;
    public CarryMode CarryMode;
    public int CarryOtherId;
    /// <summary>The person is on fire.</summary>
    public bool Burning;
    /// <summary>Fear and anger in quarters, 0 calm .. 4 extreme.</summary>
    public byte Fear, Anger;
    public CivilianMode CivilianMode;
    /// <summary>The vehicle seat slot of a man seated in a vehicle (255 = not seated).</summary>
    public byte SeatIndex;
    /// <summary>The seat is in the open (the man is seen and can be hit); false in an enclosed seat.</summary>
    public bool SeatExposed;
    /// <summary>How the man sits (the seat's pose); Unknown = not named.</summary>
    public SeatPose SeatPose;
    /// <summary>How the man is held, or what he carries (the producer's carriage rule). With <see cref="CarryOtherId"/> = his holder (a held or seated man) or what he carries.</summary>
    public CarryRole CarryRole;
    /// <summary>The other man of a pair carrying one load (a stretcher, a two-man weapon); 0 = none.</summary>
    public int PartnerId;
    /// <summary>Simulation time the current stance transition began (0 = none yet). The transition's progress is clamp((now - StanceChangedAt) / <see cref="StanceSeconds"/>, 0, 1), from <see cref="StanceFrom"/> toward <see cref="TargetStance"/>.</summary>
    public double StanceChangedAt;
    /// <summary>How long the transition lasts in seconds; 0 = not stated (use the client's own clip length).</summary>
    public float StanceSeconds;
    /// <summary>The stance the current transition leaves (equal to <see cref="TargetStance"/> when none is stated), so a client that first sees a man mid-transition knows what to blend from.</summary>
    public Stance StanceFrom;
    /// <summary>What is in his hands, as the producer draws it (DD-031): the look of the weapon he holds, a picked-up pistol or rifle included. Meaningful only while <see cref="Held"/> is Weapon.</summary>
    public HeldLook HeldLook;
    /// <summary>The weapon slung on his back that is not in his hands, where the producer shows one (a tube or a mortar; Rifle = none shown). Sent as the producer states it.</summary>
    public HeldLook SlungLook;
    /// <summary>A toy (looks like a rifle or pistol, fires nothing) or a less-lethal launcher; None otherwise.</summary>
    public HeldMarking HeldMarking;
    /// <summary>DD-045: what the man is crossing right now (Walk = nothing): a Climb over a trench's lip or a Ladder. Sent when a crossing starts, changes or ends, never as it progresses.</summary>
    public TraversalKind LinkKind;
    /// <summary>Where the crossing starts and ends (his feet), local frame; zero while <see cref="LinkKind"/> is Walk.</summary>
    public Vec3d LinkFrom, LinkTo;
    /// <summary>Simulation time the crossing began (the producer's now minus its elapsed). Its progress is clamp((now - LinkStart) / <see cref="LinkDuration"/>, 0, 1). It may differ by float rounding between samples.</summary>
    public double LinkStart;
    /// <summary>The crossing's length in seconds; 0 while <see cref="LinkKind"/> is Walk.</summary>
    public float LinkDuration;
    /// <summary>DD-045 section 10: he is swimming (deeper than 1.2 m): draw a swimmer with the HEAD at the entity's z, which is the water surface (the waves included); his speed tells swimming from treading water; no weapon. Sent on change only.</summary>
    public bool Swimming;
    /// <summary>DD-046: the network id of the vehicle he stands in (walks and fights in its layout; NOT a seat, see <see cref="SeatVehicleId"/>); 0 = not aboard. Draw him at the vehicle's pose times <see cref="AboardLocal"/>; <see cref="EntityState"/> keeps his world pose for a client that does not know layouts. Sent when the simulation's record changes (a move of more than 5 cm or 2 degrees). Appended (T-110).</summary>
    public int AboardVehicleId;
    /// <summary>His place in the vehicle's frame, metres (x forward, z up from the vehicle's origin); zero when not aboard. Appended (T-110).</summary>
    public Vec3d AboardLocal;
    /// <summary>His heading in the vehicle's frame, radians counter-clockwise from the vehicle's +X; 0 when not aboard. Appended (T-110).</summary>
    public float AboardYaw;
    /// <summary>DD-047: how he is coming down (None = not). He keeps his pose on <see cref="EntityState"/> (its roll is the canopy's bank). Appended (T-112).</summary>
    public DescentKind DescentKind;
    /// <summary>The phase of the descent: the animation key; meaningless while <see cref="DescentKind"/> is None. Sent when it changes. Appended (T-112).</summary>
    public DescentPhase DescentPhase;
    /// <summary>The canopy out or to open (NoCanopy on a fast rope). Appended (T-112).</summary>
    public CanopyKind Canopy;
    /// <summary>Simulation time the current phase began (the canopy's opening and collapse run from it, see the client guide); 0 while not descending. Appended (T-112).</summary>
    public double DescentPhaseStart;
    /// <summary>The network id of the aircraft he hangs from (a rope) or left (a jump); 0 none. Appended (T-112).</summary>
    public int DescentAnchorId;
    /// <summary>The rope or door of <see cref="DescentAnchorId"/>: an index into that vehicle's <see cref="VehicleLook.RopeAnchors"/> (modulo their count). Appended (T-112).</summary>
    public byte DescentAnchorIndex;
    /// <summary>The seconds his canopy takes to open (0 with no canopy and on a rope). Appended (T-112).</summary>
    public float CanopyOpenSeconds;
    /// <summary>He is knocked down while the simulation time is before this; 0 = not knocked down. Play the get-up so that it ends here. Appended (T-118).</summary>
    public double KnockedDownUntil;
    /// <summary>He is unsteady (stunned) while the simulation time is before this; 0 = not stunned. Appended (T-119).</summary>
    public double StunnedUntil;
    /// <summary>He is irritated (tear gas, pepper spray) while the simulation time is before this; 0 = not irritated. Appended (T-119).</summary>
    public double IrritatedUntil;
    /// <summary>The id of the vehicle's opening (the type's openings list) he crosses through while <see cref="LinkKind"/> is EnterVehicle / ExitVehicle; 255 = none. Appended (T-123).</summary>
    public byte LinkOpeningId;
    /// <summary>The vehicle's side of that door. Appended (T-123).</summary>
    public VehicleSide LinkSide;
    /// <summary>The network id of the vehicle whose door he crosses through while <see cref="LinkKind"/> is EnterVehicle / ExitVehicle; 0 = none or not known to this simulation node. Appended (T-124).</summary>
    public int LinkVehicleId;
    /// <summary>Whom he talks with or argues with (a network id), 0 = nobody; changes when a talk starts or ends. Not <see cref="PartnerId"/>, which is the other bearer of a load. Appended (T-126).</summary>
    public int TalkPartnerId;
}

/// <summary>
/// Where a person aims and looks, as intent (DD-020 3.2): a target entity, or a point only when there is no entity. While <see cref="AimTargetId"/> is not 0 the client takes
/// the aim point from that entity's own <see cref="EntityState"/> (its chest: 1 m above its position, in the simulation's up axis) every frame and no further sample is sent
/// as it moves; <see cref="AimPoint"/> is then the chest at the time of the sample, a fallback for a client that does not have the entity. With no target
/// entity, <see cref="AimPoint"/> is the point aimed at (all 0 = not aiming) and a new sample is sent when it moves. The look works the same way with
/// <see cref="LookTargetId"/> and <see cref="LookTarget"/> (an entity's position, not its chest); <see cref="HasLookTarget"/> is false when the head is straight on the body.
/// <see cref="HeadYaw"/> is the head's turn in radians off the body (positive = to his left, counter-clockwise from above) at the time of the sample; between samples a client derives
/// it from the targets. One instance per person, written when something other than a heartbeat changes.
/// </summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.PersonAim)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct PersonAim
{
    [DdsKey] public int EntityId;
    public double SimTime;
    /// <summary>The entity aimed at (0 = none, or a point aim).</summary>
    public int AimTargetId;
    /// <summary>The point aimed at in the local frame; see the type's comment.</summary>
    public Vec3d AimPoint;
    /// <summary>The entity looked at (0 = none, or a point look).</summary>
    public int LookTargetId;
    public bool HasLookTarget;
    /// <summary>The point looked at in the local frame.</summary>
    public Vec3d LookTarget;
    public float HeadYaw;
}

[DdsStruct]
[DdsManaged]
public partial struct AppearanceSlot
{
    /// <summary>The slot: Skin, Top, Legs, Over, Head, Hair, Beard, Extra.</summary>
    [MaxLength(32)] public string Slot;
    /// <summary>A garment kind name from the producer's vocabulary.</summary>
    [MaxLength(32)] public string Kind;
    /// <summary>Colour as 0xRRGGBBAA.</summary>
    public uint ColourRgba;
}

[DdsStruct]
[DdsManaged]
public partial struct EquipmentItem
{
    /// <summary>The slot: Helmet, Vest, Backpack, Weapon0 ... as far as the simulation provides them.</summary>
    [MaxLength(32)] public string Slot;
    /// <summary>The equipment kind, a name from the producer's vocabulary.</summary>
    [MaxLength(32)] public string Kind;
    public int TypeId;
    /// <summary>Attachments, comma separated.</summary>
    [MaxLength(64)] public string Attachments;
}

/// <summary>A person's resolved look (outfit colors and garment kinds, camouflage, face, flags).</summary>
[DpsRate(DpsRateClass.Fixed)]
[DdsTopic(DpsProtocol.Appearance)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Appearance
{
    [DdsKey] public int EntityId;
    public uint Seed;
    public byte Side;
    [DdsBound(16)] public List<AppearanceSlot> Slots;
    /// <summary>A camouflage pattern name from the producer's vocabulary.</summary>
    [MaxLength(32)] public string Camouflage;
    /// <summary>A hair style name from the producer's vocabulary.</summary>
    [MaxLength(32)] public string Hair;
    /// <summary>The beard kind (a name from the producer's vocabulary) and face traits as text.</summary>
    [MaxLength(64)] public string FaceTraits;
    public Sex Sex;
    public AgeClass AgeClass;
    public bool IsSoldier, IsChild, IsWoman, IsPolice;
    [DdsBound(16)] public List<EquipmentItem> Equipment;
}

[DdsStruct]
public partial struct PartLook
{
    public int PartId;
    public PartCondition State;
}

[DdsStruct]
public partial struct OpeningLook
{
    /// <summary>The simulation's opening id.</summary>
    public int OpeningId;
    /// <summary>0 closed .. 1 open as of the sample (for a client that only needs a value); not re-sent while the opening moves.</summary>
    public float Progress;
    /// <summary>A crewman's head is out of this opening.</summary>
    public bool CrewExposed;
    /// <summary>Where the opening is going: 1 = open, 0 = closed. It moves at a constant rate from the other end: progress = lerp(1 - target, target, clamp((now - ChangedAt) / Seconds, 0, 1)).</summary>
    public float TargetProgress;
    /// <summary>Simulation time the motion toward <see cref="TargetProgress"/> began (0 = from the start of the session: already there).</summary>
    public double ChangedAt;
    /// <summary>How long the whole motion takes in seconds; 0 = instant.</summary>
    public float Seconds;
}

/// <summary>A vehicle's look: part conditions, openings and lights (its look state).</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.VehicleLook)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct VehicleLook
{
    [DdsKey] public int EntityId;
    [DdsBound(32)] public List<PartLook> Parts;
    public KillKind KillKind;
    public bool TurretThrown;
    /// <summary>The vehicle burns; the client puts the fire on its own parts.</summary>
    public bool Burning;
    public bool Smoking;
    [DdsBound(16)] public List<OpeningLook> Openings;
    /// <summary>Effective light mask (headlights, brake lights, ...).</summary>
    public uint LightMask;
    /// <summary>0 stopped .. 1 full speed (rotor, engine level) as of the sample (for a client that only needs a value); not re-sent while it spools.</summary>
    public float RotorSpeed;
    /// <summary>Smoke launchers fired, 0 until the simulation provides it.</summary>
    public byte SmokeLaunchers;
    /// <summary>A mine clearer's flail is turning.</summary>
    public bool FlailActive;
    /// <summary>
    /// The speed the rotor is spooling to, 0..1. It moves at a constant rate from <see cref="RotorFrom"/>, a full scale per <see cref="RotorSpoolSeconds"/>:
    /// speed = RotorFrom moved toward RotorTarget by (now - <see cref="RotorChangedAt"/>) / RotorSpoolSeconds, not past the target.
    /// </summary>
    public float RotorTarget;
    /// <summary>The speed the spool started from, 0..1 (the speed at <see cref="RotorChangedAt"/>).</summary>
    public float RotorFrom;
    /// <summary>Simulation time the spool began (0 = from the start of the session: already at the target).</summary>
    public double RotorChangedAt;
    /// <summary>Seconds for a full scale (0 to 1 or 1 to 0) at the spool's rate; 0 = instant.</summary>
    public float RotorSpoolSeconds;
    /// <summary>The producer's own flight state: a flyer (a dragon, a helicopter) airborne, false on the ground or for a ground vehicle (a dragon folds its wings when landed). Appended (T-079).</summary>
    public bool Airborne;
    /// <summary>What a bridge-laying vehicle does with its span (DD-035): carrying it, laying it out, recovering it; NoSpan for every other vehicle and for an engineer whose span is laid (the laid span is the <see cref="Deck"/>). Appended (T-083).</summary>
    public BridgeLayer BridgeLayer;
    /// <summary>DD-046: the key of the <see cref="BuildingPanels"/> sample that is this vehicle's layout (a moving building; <c>&lt;terrain&gt;/frame/&lt;template&gt;</c>, coordinates in the vehicle's frame: x forward, z up from the vehicle's origin); empty = none. Appended (T-110).</summary>
    [MaxLength(96)] public string Layout;
    /// <summary>DD-047: fast ropes hang from this vehicle: it holds at a rope stop, or a man is still on one. Draw each of <see cref="RopeAnchors"/> (times the vehicle's pose) straight down to the surface, at most <see cref="RopeLength"/>. Appended (T-112).</summary>
    public bool RopesOut;
    /// <summary>The ropes' length in metres; 0 while <see cref="RopesOut"/> is false. Appended (T-112).</summary>
    public float RopeLength;
    /// <summary>The ropes' places in the vehicle's frame (x forward, y left, z up from the vehicle's origin); empty while no rope is out. A man's <see cref="PersonState.DescentAnchorIndex"/> picks one, modulo the count. Appended (T-112).</summary>
    [DdsBound(8)] public List<Vec3f> RopeAnchors;
    /// <summary>DD-048: the coloured display smoke is emitting. Appended (T-113).</summary>
    public bool DisplaySmokeOn;
    /// <summary>The smoke's colour now, 0xRRGGBBAA (0 = never switched). A change while on starts a new stretch of the trail. Appended (T-113).</summary>
    public uint DisplaySmokeRgba;
    /// <summary>Simulation time of the last change (on, off or colour); the trail of the current stretch starts here. Appended (T-113).</summary>
    public double DisplaySmokeSince;
    /// <summary>DD-049: the vehicle's own descent (a cargo drop); None = not coming down. See the client guide's "Cargo drop". Appended (T-114).</summary>
    public DescentKind DescentKind;
    /// <summary>The phase of that descent; meaningless while <see cref="DescentKind"/> is None. Appended (T-114).</summary>
    public DescentPhase DescentPhase;
    /// <summary>Simulation time the phase began; 0 while not descending. Appended (T-114).</summary>
    public double DescentPhaseStart;
    /// <summary>The seconds the cargo canopies take to open (0 while not a cargo drop). Appended (T-114).</summary>
    public float CanopyOpenSeconds;
    /// <summary>The vehicle is lashed to its airdrop platform (rigged and not yet freed). Appended (T-114).</summary>
    public bool CargoRigged;
    /// <summary>Of its three cargo canopies, those that do not open (streamers). Appended (T-114).</summary>
    public byte CargoFailedCanopies;
    /// <summary>How far the crew has freed it from its platform: 0 rigged .. 1 free; sent in steps of 0.05 and on reaching 1. Appended (T-114).</summary>
    public float CargoDeRig01;
    /// <summary>It has touched down. The platform is drawn while it comes down, and after this while <see cref="CargoRigged"/>. Appended (T-114).</summary>
    public bool CargoTouchedDown;
    /// <summary>DD-051: the emergency vehicle's beacon is lit (its type's EmergencyBeacon light group is set in <see cref="LightMask"/> too). Appended (T-117).</summary>
    public bool EmergencyBeacon;
    /// <summary>DD-051: its siren sounds. Appended (T-117).</summary>
    public bool Siren;
    /// <summary>The searchlight's azimuth in the vehicle's frame, radians, + to the left, as the simulation stores it; meaningful while the Searchlight light group's bit is set in <see cref="LightMask"/>. Appended (T-123).</summary>
    public float SearchAz;
    /// <summary>The searchlight's elevation in the vehicle's frame, radians, + up. Appended (T-123).</summary>
    public float SearchEl;
}

/// <summary>
/// A round with a look (tracer, shell, rocket, missile, grenade, bomb; ball ammo has none) beside its <see cref="Entity"/> (Domain Munition) and
/// <see cref="EntityState"/>. Sent on creation and on a change of <see cref="Lying"/> / <see cref="Stopped"/>; the client dead-reckons the pose and draws the look
/// (<see cref="MunitionLook"/>), the tracer streak and the smoke trail back toward <see cref="Muzzle"/>.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Round)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct Round
{
    [DdsKey] public int EntityId;
    public long MunitionTypeId;
    /// <summary>The entity that fired it (0 = unknown).</summary>
    public int ShooterId;
    /// <summary>The launch point (the round's own position when the simulation does not know it).</summary>
    public Vec3d Muzzle;
    public bool Lying;
    /// <summary>Seconds left on a time fuze; negative = no time fuze.</summary>
    public float FuzeLeftS;
    /// <summary>Frozen where it hit a wall or the ground.</summary>
    public bool Stopped;
    /// <summary>Simulation time the round was fired. For a round the simulation did not fire itself (a replicated copy, no ballistic record) it is the time the gateway first saw it.</summary>
    public double LaunchedAt;
    /// <summary>How long the missile's motor burns in seconds (the TKB missile record); 0 = no motor data. The trail is full while <c>now - LaunchedAt &lt; BurnSeconds</c>.</summary>
    public float BurnSeconds;
}

/// <summary>How a munition type's round looks: the simulation's resolved look, built-in looks included. Sent once per munition type that is fired or seen.</summary>
[DpsRate(DpsRateClass.Fixed)]
[DdsTopic(DpsProtocol.MunitionLook)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct MunitionLook
{
    [DdsKey] public long MunitionTypeId;
    public MunitionShape Shape;
    /// <summary>Body length and diameter in metres.</summary>
    public float Length, Diameter;
    /// <summary>Colour as 0xRRGGBBAA.</summary>
    public uint ColourRgba;
    public bool SmokeTrail;
    public bool Tracer;
    /// <summary>The tracer's glow as 0xRRGGBBAA.</summary>
    public uint TracerColourRgba;
    /// <summary>The round sticks where it stops (an arrow in a wall).</summary>
    public bool Sticks;
    /// <summary>A sticking round that is a crossbow bolt.</summary>
    public bool Bolt;
}

/// <summary>A lit flame jet of a unit's flamethrower mount; the instance exists while the jet is lit.</summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.FlameJet)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct FlameJet
{
    [DdsKey] public int EntityId;
    /// <summary>The unit's mount index, where the jet is anchored (its muzzle).</summary>
    [DdsKey] public int Mount;
    public Vec3d AimPoint;
    /// <summary>The aimed entity (0 = the aim point only).</summary>
    public int TargetId;
    public float RangeM;
    public float HalfAngleRad;
    /// <summary>0..1, how hard it burns.</summary>
    public float Intensity;
    /// <summary>The simulation time the burst began.</summary>
    public double BurstStartedAt;
    /// <summary>How long what it lights burns (0 = not stated).</summary>
    public float BurnSeconds;
}

/// <summary>
/// A thrower's liquid stream (DD-050, T-116): a fire hose's water or a flamethrower's burning fuel, as ONE ballistic arc the simulation traced once:
/// <c>P(t) = Origin + Velocity t - 1/2 (0, 0, 9.81) t^2</c> for t in [0, <see cref="FlightSeconds"/>]; <c>P(FlightSeconds)</c> = <see cref="Landing"/>. Do not trace further: the producer already stopped it. Keyed by the thrower
/// (a man, a vehicle, an aircraft); sent when it changes, <see cref="Active"/> false included (the other fields keep the last stream); disposed when the thrower goes.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.LiquidStream)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct LiquidStream
{
    [DdsKey] public int EntityId;
    /// <summary>True while it flows.</summary>
    public bool Active;
    public StreamKind Kind;
    /// <summary>The weapon mount (0 = primary).</summary>
    public byte Mount;
    public StreamLanding LandedOn;
    /// <summary>The nozzle, world metres.</summary>
    public Vec3d Origin;
    /// <summary>Launch velocity, m/s.</summary>
    public Vec3f Velocity;
    /// <summary>Seconds of flight from the nozzle to <see cref="Landing"/>.</summary>
    public float FlightSeconds;
    /// <summary>Where the stream ends: the splash, the fire, the steam.</summary>
    public Vec3d Landing;
    /// <summary>The building it came down in or against, the key <see cref="BuildingPanels"/> and <see cref="BuildingDamage"/> use; empty = none.</summary>
    [MaxLength(96)] public string Building;
    /// <summary>Inside a building: the room (the producer's index); -1 = none.</summary>
    public int Room;
    /// <summary>Water: litres per second (flame 0).</summary>
    public float FlowLps;
    /// <summary>Radius it wets, or splashes burning fuel, where it lands (m).</summary>
    public float SplashRadiusM;
    /// <summary>Flame: 0..1 how hard it burns (water 0).</summary>
    public float Intensity;
    /// <summary>Flame: how long what it lights burns, s (water 0).</summary>
    public float BurnSeconds;
    /// <summary>The stream's spread: its width grows by tan(this) per metre along the arc (radians).</summary>
    public float HalfAngleRad;
}

/// <summary>One burning spot, in world coordinates.</summary>
[DdsStruct]
public partial struct FireSpot
{
    public Vec3d Position;
    public float Radius;
    /// <summary>0..1, how hard it burns.</summary>
    public float Intensity;
    /// <summary>The simulation time it was lit and how long it burns.</summary>
    public double Since;
    public float Seconds;
}

/// <summary>The burning spots of one holder (a vehicle, a building, a terrain cell); the instance exists while any spot burns.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.FireSpots)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct FireSpots
{
    [DdsKey] public int EntityId;
    [DdsBound(8)] public List<FireSpot> Spots;
}

/// <summary>One ground heat mark: where something stood or burned.</summary>
[DdsStruct]
public partial struct GroundMark
{
    public HeatMarkKind Kind;
    /// <summary>The centre in the local frame; z is the ground height when the simulation provides it, else 0.</summary>
    public Vec3d Centre;
    /// <summary>Radians.</summary>
    public float Heading;
    public float Length, Width;
    public HeatMarkEnd HotEnd;
    /// <summary>The simulation time the stand began and ended.</summary>
    public double StandSince, LeftAt;
    /// <summary>How long the engine ran during the stand, seconds (DD-038): the warmth the ground took. 0 = not a warm stand.</summary>
    public float EngineOnSeconds;
    /// <summary>The size of the heat source: how long the mark stays warm (<c>ThermalModel.ColdAfter...</c>).</summary>
    public HeatPowerClass PowerClass;
}

/// <summary>The heat marks of one terrain cell; a renderer draws BurnedArea as a scorch, an infrared renderer all kinds.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.GroundMarks)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct GroundMarks
{
    [DdsKey] public int EntityId;
    [DdsBound(16)] public List<GroundMark> Marks;
}

/// <summary>An animal's state (behavior mode, fear, flock); for animals only, beside their <see cref="Entity"/> (Domain Animal). The species is the entity's type.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Animal)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct Animal
{
    [DdsKey] public int EntityId;
    public AnimalMode Mode;
    /// <summary>0 calm, 1 uneasy, 2 frightened, 3 panic.</summary>
    public byte FearBand;
    /// <summary>A ridden horse bolting.</summary>
    public bool Bolting;
    /// <summary>Attacking right now.</summary>
    public bool Dangerous;
    /// <summary>Calling (a moo, a bark): the mouth may open.</summary>
    public bool Calling;
    /// <summary>A flock is one entity drawn as <see cref="FlockCount"/> birds from <see cref="FlockSeed"/>; count 0 = a single body.</summary>
    public int FlockCount, FlockInitialCount;
    public uint FlockSeed;
    public FlockMode FlockMode;
    /// <summary>The simulation's own flying state: a flock whose mode is Flying. A single body (a lone bird) has no such state in the simulation and reads false.</summary>
    public bool Airborne;
}

/// <summary>
/// A producer-specific extension, optional for a client. One type-database record as the running simulation has it (a scenario may replace the database, so a file shipped with a client would drift from the run). <see cref="Json"/> is the
/// simulation's own serialization of the template, restricted to its presentation descriptors; <see cref="ContentHash"/> is the FNV-1a 64 of <see cref="Json"/> (UTF-8).
/// Published once per type when first referenced by an entity, a fire, a round or a loaded weapon.
/// </summary>
[DpsRate(DpsRateClass.Fixed)]
[DdsTopic(DpsProtocol.TkbType)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct TkbType
{
    [DdsKey] public long TypeId;
    [MaxLength(64)] public string Name;
    [MaxLength(128)] public string CategoryPath;
    /// <summary>The DIS entity type as text.</summary>
    [MaxLength(64)] public string DisType;
    /// <summary>The shape of <see cref="Json"/>, a producer-specific name and version (e.g. "hrot/1"); a client that does not know it ignores <see cref="Json"/>.</summary>
    [MaxLength(16)] public string Schema;
    public ulong ContentHash;
    /// <summary>{"tkbType", "name", "categoryPath", "disType", "descriptors": [{"type", "partId", "data"}]}; a descriptor that failed to serialize carries "serializationError" instead of "data".</summary>
    public string Json;
}

/// <summary>A hole in a wall (a wall breach): metres along the panel from its A end, absolute heights.</summary>
[DdsStruct]
public partial struct Breach
{
    /// <summary>The panel's index within the building (the terrain export's own order of the building's wall panels).</summary>
    public int Panel;
    public float From, To, Bottom, Top;
    public BreachKind Kind;
    /// <summary>When the breach was made or last WIDENED, simulation seconds (the simulation's own record, never a gateway stamp; DD-030). 0 = it was there when the scenario was loaded (a save): its age is unknown, draw it and never animate it. Appended (T-074).</summary>
    public double MadeAt;
    /// <summary>The blast point that made (or last widened) the breach, in the simulation frame (a hull's ram or a blade: the hull's centre); debris flies away from it. Meaningless (zero) when <see cref="MadeAt"/> is 0. Appended (T-074).</summary>
    public Vec3d Blast;
    /// <summary>What made (or last widened) the breach (the simulation's own record, DD-034): a Detonation scorches its rim and throws debris away from <see cref="Blast"/>, a Ram / Blade / Push pushes the wall in. A merged hole a blast widened is a Detonation. Kept for a breach from a loaded save. Appended (T-075).</summary>
    public BreachCause Cause;
    /// <summary>The explosive charge in kg the breach rule used (the larger one of a merged hole); 0 unless <see cref="Cause"/> is Detonation. Appended (T-075).</summary>
    public float ExplosiveKg;
    /// <summary>The entity id of the vehicle that rammed / cut / pushed the breach (the same id as <c>EntityState.EntityId</c>); 0 = none, a detonation, or a breach from a loaded save. Appended (T-075).</summary>
    public int Actor;
    /// <summary>The middle of the hole in the world, in the simulation frame of <see cref="Blast"/>: for a client with its OWN building geometry. Appended (T-075).</summary>
    public Vec3d Centre;
    /// <summary>The unit normal of the wall the hole is in, horizontal (z = 0), pointing away from the building (a free wall: its left-hand side), in the simulation frame. Appended (T-075).</summary>
    public Vec3f Normal;
}

/// <summary>A hit window: <see cref="Hits"/> 1..2 = cracked with up to two crack points (bytes 0..255 across the pane), 3 = broken.</summary>
[DdsStruct]
public partial struct WindowDamage
{
    /// <summary>The panel's index within the building.</summary>
    public int Panel;
    /// <summary>The opening's index on the panel.</summary>
    public int Opening;
    public byte Hits;
    public byte U0, V0, U1, V1;
    /// <summary>When the window was last hit (a crack or the break), simulation seconds; 0 = it was already damaged when the scenario was loaded (unknown age: draw, never animate). Appended (T-074).</summary>
    public double HitAt;
    /// <summary>The middle of the opening in the world (simulation frame), for a client with its own building geometry. Appended (T-075).</summary>
    public Vec3d Centre;
    /// <summary>The unit normal of the window's wall, horizontal (z = 0), pointing away from the building, in the simulation frame. Appended (T-075).</summary>
    public Vec3f Normal;
}

/// <summary>
/// A producer-specific extension, optional for a client. The damage of one building as the simulation reports it (wall breaches, collapse and hit windows, all damage entities of the building merged), keyed by the building's terrain
/// object label "terrain/building label" (the identity the terrain export keeps). A renderer of the terrain applies it to the same building. The instance exists while the
/// building has damage.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.BuildingDamage)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct BuildingDamage
{
    [DdsKey, MaxLength(256)] public string Building;
    public bool Collapsed;
    [DdsBound(64)] public List<Breach> Breaches;
    [DdsBound(256)] public List<WindowDamage> Windows;
    /// <summary>When the building collapsed, simulation seconds; 0 = not collapsed, or collapsed in a loaded save (then <see cref="Collapsed"/> is still true: draw the rubble, never animate). Appended (T-074).</summary>
    public double CollapsedAt;
    /// <summary>When the fire on this building started, simulation seconds (the simulation's own record, DD-033; if several spots burned: the earliest start); 0 = it never burned. Burning = <c>FireSince &lt;= now &lt; FireSince + FireSeconds</c>, burnt out after. The flames themselves are <see cref="FireSpots"/>. Appended (T-078).</summary>
    public double FireSince;
    /// <summary>How long the fire burns from <see cref="FireSince"/>, seconds (several spots: to the latest end); 0 = it never burned. Appended (T-078).</summary>
    public float FireSeconds;
    /// <summary>What collapsed the building (DD-034); Unknown while it stands or when collapsed in a save from before the cause was recorded. Appended (T-075).</summary>
    public BreachCause CollapseCause;
    /// <summary>The collapse's blast point in the simulation frame; zero while standing or collapsed in a loaded save. Appended (T-075).</summary>
    public Vec3d CollapseBlast;
    /// <summary>The collapsing charge's kg; 0 while standing or unknown. Appended (T-075).</summary>
    public float CollapseKg;
}

/// <summary>
/// A producer-specific extension, optional for a client (DD-032). What carries a NON-person entity: a weapon in a man's hands or on his back, a gun in a helicopter's door station. The
/// entity itself stays published (it fires as itself; <c>Fire.Shooter</c> names it) and its <see cref="EntityState"/> is the carrier's reference point, so without this a client would
/// draw it loose. One instance per carried entity, written when the carrier, the seat or <see cref="Stowed"/> changes and disposed when the entity stops being carried. A person is never
/// here: his seat facts are <see cref="PersonState"/>'s. An entity the simulation does not draw (concealed in a hidden seat) is not published at all.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Carried)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct Carried
{
    [DdsKey] public int EntityId;
    /// <summary>The entity that carries it (its network id, as <see cref="PersonState.SeatVehicleId"/>); the carrier may not be published yet.</summary>
    public int CarrierId;
    /// <summary>The index into the carrier's seat list (the same meaning as <see cref="PersonState.SeatIndex"/>): a man's hands, back or hidden seat, a helicopter's door station.</summary>
    public byte SeatIndex;
    /// <summary>The seat is a stowed one: on the back or the hip, not in the hands and not ready to fire.</summary>
    public bool Stowed;
}

/// <summary>
/// A producer-specific extension, optional for a client (DD-033). A gas or smoke cloud: a vertical cylinder of <see cref="Radius"/> x <see cref="Height"/> standing on <see cref="Centre"/>
/// (its base centre at <see cref="SimTime"/>, in the simulation frame), drifting by <see cref="Drift"/> (m/s, the wind the simulation drifts it on, zero while it sits on its source), so
/// the client moves it itself (position = Centre + Drift x (now - SimTime), a moving value as a start and a rate, DD-020). <see cref="SightTransmittance"/> is the share of light a line
/// keeps crossing it while dense (0 = opaque); it stays that for the first two thirds of its life and thins linearly to 1 over the last third (life = <see cref="BornAt"/> ..
/// <see cref="BornAt"/> + <see cref="Seconds"/>). The cloud has no body and is not an <see cref="Entity"/>. One instance per cloud, written when it appears and when its drift, size, kind or
/// transmittance changes (its radius and height do not grow over time), disposed when it ends.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Cloud)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct Cloud
{
    [DdsKey] public int CloudId;
    public CloudKind Kind;
    public double SimTime;
    public Vec3d Centre;
    public Vec3f Drift;
    public float Radius, Height;
    public float SightTransmittance;
    public double BornAt;
    public float Seconds;
}

/// <summary>One quad of a laid bridge's deck (DD-035): its four corners counter-clockwise along the bridge. X and Y are the simulation frame, Z is the height ABOVE THE GROUND under that corner (a ramp's foot is 0): the client adds its own terrain height there.</summary>
[DdsStruct]
public partial struct DeckPart
{
    public DeckPartKind Kind;
    public Vec3d C0, C1, C2, C3;
}

/// <summary>
/// A producer-specific extension, optional for a client (DD-035). A laid bridge's deck: the span of a bridge the simulation's engineers laid (or a scenario placed), as the simulation's terrain draws it and its units walk
/// on it - <see cref="Parts"/> are the deck slab then a ramp at each end (3 parts, the simulation's one rule), centred on the entity along its heading; <see cref="Length"/> is the span between the deck ends,
/// <see cref="Width"/> the deck width, <see cref="Height"/> the deck above the bank. The corners are GROUND-RELATIVE (see <see cref="DeckPart"/>): the client lays them on its own terrain, as the simulation does. The
/// obstacle stays an <see cref="Entity"/> too (its type, its damage); a client draws it from this topic, not as a box. One instance per STANDING bridge, written when it appears and when its pose or shape changes,
/// disposed when the obstacle goes: recovered, or fallen (a fall is told by the entity's <see cref="EntityState.Damage"/> destroyed before the dispose).
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Deck)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Deck
{
    [DdsKey] public int EntityId;
    public DeckKind Kind;
    public float Length, Width, Height;
    [DdsBound(3)] public List<DeckPart> Parts;
}

/// <summary>
/// A producer-specific extension, optional for a client (DD-035). The size of a STANDING static obstacle (a sandbag wall, a concrete block, a jersey barrier, a barrel, a crate, a parked car, a guard booth: a roadblock) as
/// the simulation has it for THIS instance - a scenario may stretch a wall, so the type's default (<see cref="TkbType"/>) is not enough. The obstacle itself is an <see cref="Entity"/> with its <see cref="EntityState"/>; this adds
/// the box: <see cref="Length"/> along the entity's heading x <see cref="Width"/> across it, the box CENTRED on the entity's position in plan (the simulation's own prism), its base at the entity's Z and <see cref="Height"/> above it.
/// A laid bridge is not an obstacle box: it has <see cref="Deck"/>. A PLACED LADDER (DIS 5.1.0.5.201, DD-045) is not a box either: its <c>Height</c> is its reach and its ends are <c>LadderLinked</c> / <c>LadderFoot</c> / <c>LadderTop</c> - draw a ladder (the DPS client guide). One instance per standing obstacle, written when it stands and when its size changes, disposed when the obstacle goes (a destructible one drops its health when
/// pushed or blasted, <see cref="EntityState.Damage"/>, and the entity is removed at zero: a breached roadblock disappears).
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Obstacle)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct Obstacle
{
    [DdsKey] public int EntityId;
    public float Length, Width, Height;
    /// <summary>DD-045: a PLACED LADDER (Height = its reach, the entity at its foot on the wall line, its heading the way the climber faces) that the simulation found a top for: true = it stands from <see cref="LadderFoot"/> to <see cref="LadderTop"/>
    /// (local frame, the simulation's own search, never re-derived by the client); false = it leans on nothing (a blank wall, a wall too tall, too short): draw it leaning at its reach and ignore the ends. Re-sent when the world changes the answer. Other obstacles: false, zeros.</summary>
    public bool LadderLinked;
    public Vec3d LadderFoot, LadderTop;
}

/// <summary>One crater: a bowl of <see cref="Depth"/> m at <see cref="Centre"/> rising to a rim <see cref="Rim"/> m above the ground at <see cref="Radius"/>, falling back to the ground at 1.4 x <see cref="Radius"/> (the simulation's profile).</summary>
[DdsStruct]
public partial struct Crater
{
    /// <summary>X and Y are the simulation frame; Z is the bare ground (without any crater) under the centre, 0 when the simulation has no terrain.</summary>
    public Vec3d Centre;
    public float Radius, Depth, Rim;
    /// <summary>When the crater was made, simulation seconds; 0 = from a loaded save (unknown age: draw, never animate).</summary>
    public double BornAt;
    public CraterKind Kind;
}

/// <summary>
/// A producer-specific extension, optional for a client (DD-030). The craters of one ground cell of the simulation (64 m squares), at most 16, in the simulation's order: a
/// burst on open ground leaves one. State, written once on the world partition when a cell's craters change; the instance exists while the cell has craters and is disposed when it has
/// none (a reload). A joining client gets the current craters with their <see cref="Crater.BornAt"/> times and compares them with the simulation time to know they are not live.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.GroundDamage)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct GroundDamage
{
    /// <summary>The cell, "&lt;cellX&gt;,&lt;cellY&gt;" (the simulation's own cell numbers: floor(x / 64), floor(y / 64)).</summary>
    [DdsKey, MaxLength(32)] public string Cell;
    [DdsBound(16)] public List<Crater> Craters;
}

/// <summary>
/// What a client needs to draw an entity's own card (DD-025): its unit symbol, health, strength, ammunition and mind state, as the simulation's own rules give them, so
/// the client keeps the layout and the simulation keeps the meaning. One instance per entity that has a card (not for a round, an effect or a rule), written once on the
/// world partition and sent again only when a value changes by more than a small step (0.01 for the float fields); disposed with the entity. A value the simulation does
/// not have is its none-value: Symbol empty (not a unit), HealthMax 0, StrengthAuthorized 0, AmmoShare -1, MindBand None. A fraction is derived by the client from the pair.
/// What the unit is doing is its Behaviour and Task (names, empty when none or not known; appended, T-063).
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.EntityStatus)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct EntityStatus
{
    [DdsKey] public int EntityId;
    /// <summary>The unit's NATO symbol in its side's frame: a 2525C symbol id, then, after a '|', the simulation's extension (a role mark, a mobility mark); empty = the entity is not a unit.</summary>
    [MaxLength(40)] public string Symbol;
    /// <summary>The health pool now and at full; HealthMax 0 = the entity has no health. No fraction is sent.</summary>
    public float HealthCurrent, HealthMax;
    /// <summary>A unit's men present and authorized (the simulation's own strength reading); StrengthAuthorized 0 = not known (no strength bar).</summary>
    public int StrengthPresent, StrengthAuthorized;
    /// <summary>The share 0..1 of its rounds a unit still carries; -1 = not known.</summary>
    public float AmmoShare;
    /// <summary>A man's mind-state bar: its fill 0..1 (stress for a soldier, fear for a civilian) and the breaking point's mark on it (negative = none).</summary>
    public float MindFill, MindBreak;
    /// <summary>The band the bar is drawn in; None = nothing to show (a calm man, a unit, a vehicle).</summary>
    public MindBand MindBand;
    /// <summary>The name of the behaviour the entity is running now (its active behaviour as the simulation's behaviour registry names it); empty = none, or not known. Appended (T-063).</summary>
    [MaxLength(32)] public string Behaviour;
    /// <summary>The name of the task the entity is ordered to do (the task slot of its brain as the scenario would save it; a running reaction reports the task it paused); empty = none, or not known. Appended (T-063).</summary>
    [MaxLength(32)] public string Task;
    /// <summary>The commander unit he belongs to: the Entity.Id of the entity whose Entity.IsUnit is true (the same id space); 0 = none (no commander, or it is gone). Appended (T-068).</summary>
    public int UnitId;
}

#endregion

#region Events (gateway to client)

[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.Fire)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
public partial struct Fire
{
    public double SimTime;
    public int ShooterId, TargetId;
    public long MunitionTypeId;
    public DisType MunitionDis;
    public byte WeaponSlot;
    public Vec3d Origin;
    public Vec3f Velocity;
    /// <summary>The shooter's mount category; a client draws tracer streams for machine guns and autocannons and knows a flamethrower.</summary>
    public WeaponCategory WeaponCategory;
    /// <summary>The planned burst this round belongs to (DD-027); 0 = not a planned burst (a single aimed shot, or a player's round - its length is never known).</summary>
    public uint BurstId;
    /// <summary>The burst's planned rounds (0 when not a planned burst); a burst cut short sends fewer <c>Fire</c> samples.</summary>
    public byte BurstRounds;
    /// <summary>This round's place in its burst, 0-based.</summary>
    public byte BurstIndex;
}

[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.Detonation)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
public partial struct Detonation
{
    public double SimTime;
    public int ShooterId, TargetId;
    public long MunitionTypeId;
    public DisType MunitionDis;
    public Vec3d Position;
    public Vec3f Velocity;
    public byte Result;
}

/// <summary>An effect derived by the simulation's effect rules (muzzle flash, explosion, ground mark, wreck flames / smoke).</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.Effect)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
public partial struct Effect
{
    /// <summary>The simulation time the effect began.</summary>
    public double SimTime;
    public EffectKind Kind;
    public EffectSize SizeClass;
    public EffectSurface Surface;
    /// <summary>The munition's DIS entity type.</summary>
    public DisType MunitionDis;
    /// <summary>The simulation's effect type id, a number from the producer's vocabulary (its type database).</summary>
    public int EffectType;
    public Vec3d Position;
    public Quat Rotation;
    /// <summary>The entity the effect is anchored to (the shooter for a muzzle flash), 0 = world position.</summary>
    public int AnchorId;
    public byte AnchorWeaponSlot;
    public float LifetimeSeconds;
    public float Size;
}

/// <summary>
/// A round marked a surface of the static world (DD-019 3.2): it entered or left a piece it passed through (a fence, a wall) or stopped on one (a wall, the
/// ground). A strike on a unit stays a <see cref="Detonation"/> with a target. The derived puff and mark still arrive as <see cref="Effect"/>.
/// </summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.Impact)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
[DdsManaged]
public partial struct Impact
{
    public double SimTime;
    public Vec3d Position;
    /// <summary>The outward normal of the face it met; all 0 = the simulation did not say.</summary>
    public Vec3f Normal;
    /// <summary>The surface class by the simulation's effect rule (Ground within 0.25 m of the terrain, else Building); Unknown when the simulation draws no effect for this round.</summary>
    public EffectSurface Surface;
    public ImpactKind Kind;
    public long MunitionTypeId;
    /// <summary>The entity that fired the round (0 = unknown).</summary>
    public int ShooterId;
    /// <summary>The impact material (a class such as Concrete or Soil), a name from the producer's vocabulary; empty when the simulation does not say.</summary>
    [MaxLength(32)] public string Material;
    /// <summary>T-100: the entity the round marked (a parked car), 0 = the static world. Project the mark onto THAT entity's own mesh, in its current pose.</summary>
    public int TargetId;
}

/// <summary>A blow was struck (DD-052): who, whom, with what. One sample per blow, a moment (the victim's knockdown, if any, is on <see cref="PersonState.KnockedDownUntil"/>).</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.Strike)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
public partial struct Strike
{
    public double SimTime;
    /// <summary>The one who struck (0 = unknown).</summary>
    public int StrikerId;
    /// <summary>The one struck (0 = unknown).</summary>
    public int TargetId;
    public MeleeWeapon Weapon;
}

#endregion

#region Suggested view (gateway to client)

/// <summary>
/// What the simulation suggests the camera shows now (DD-019 3.1): the film director's shot, the follow camera on a unit, or the operator's own camera. One instance.
/// The client owns its camera: it may follow this, follow only the binding (target, mode, distance) with its own controller, or ignore it. A client blends between
/// samples of the same <see cref="CutSeq"/> and jumps on a new one. <see cref="Source"/> None = the simulation suggests nothing now.
/// Round 7: the camera is dead-reckoned like an entity (the rates below), so the topic is Continuous: sent when the client's prediction would miss by more than
/// a threshold, plus a heartbeat.
/// </summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.View)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct View
{
    public ViewSource Source;
    public ViewMode Mode;
    /// <summary>The entity the camera is bound to (0 = none).</summary>
    public int TargetId;
    /// <summary>The continuum distance in metres: 0 = at the eyes, negative = ahead of the eyes.</summary>
    public float Distance;
    /// <summary>The shoulder side: +1 right, -1 left, 0 = none.</summary>
    public float Side;
    /// <summary>The camera pose the simulation computed (simulation frame), for a client that reproduces the shot exactly.</summary>
    public Vec3d Position;
    public Quat Orientation;
    /// <summary>The vertical field of view in degrees; 0 = not stated.</summary>
    public float FovDeg;
    /// <summary>Grows at every hard cut (a new source, mode, target or shot).</summary>
    public uint CutSeq;
    /// <summary>The take or shot name, for display.</summary>
    [MaxLength(64)] public string Shot;
    public double SimTime;
    /// <summary>The camera's linear velocity in the simulation frame (m/s), for the client's dead reckoning between samples.</summary>
    public Vec3f Velocity;
    /// <summary>The camera's linear acceleration in the simulation frame (m/s^2).</summary>
    public Vec3f Acceleration;
    /// <summary>The camera's angular velocity in its body frame (rad/s).</summary>
    public Vec3f AngularVelocity;
    /// <summary>The rate of change of <see cref="FovDeg"/> (degrees per second).</summary>
    public float FovRate;
    /// <summary>The film director's dip to black over the picture, 0..1 (DD-022 P-8); 0 for every other source.</summary>
    public float Fade;
    /// <summary>The director's subtitle now; empty = none.</summary>
    [MaxLength(512)] public string Subtitle;
    public SubtitlePosition SubtitlePosition;
    /// <summary>The subtitle's opacity, 0..1 (it fades in and out).</summary>
    public float SubtitleAlpha;
}

#endregion

#region Player (gateway to client)

[DdsStruct]
[DdsManaged]
public partial struct Offer
{
    public OfferKind Kind;
    /// <summary>A unit's entity id, or the role's id.</summary>
    public int Id;
    [MaxLength(64)] public string Name;
    public byte Side;
    /// <summary>A unit or role is free to take.</summary>
    public bool Free;
    public int Count, Max;
    /// <summary>The role's kit names, in the order <see cref="JoinRequest.Kit"/> picks by index; empty = none offered (T-049).</summary>
    [DdsBound(8)] public List<NameItem> Kits;
    /// <summary>An <see cref="OfferKind.OfferKindArea"/> offer's outline in world metres (the frame of <c>EntityState.Position</c>); empty for every other kind.</summary>
    [DdsBound(32)] public List<Vec3d> Outline;
}

[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.PlayerSlot)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct PlayerSlot
{
    public SlotState State;
    public int UnitId;
    public byte Side;
    /// <summary>Simulation time the slot returns to choosing after death; 0 = never.</summary>
    public double RespawnAtSim;
    [MaxLength(64)] public string Reason;
    [DdsBound(128)] public List<Offer> Offers;
    /// <summary>DD-039: where the seat's trainee stands in the producer's training flow; None = the seat has no desk and is a game player (the fields below mean nothing then).</summary>
    public TrainingFlowState Training;
    /// <summary>DD-039: the trainee's display name (his key until the producer has a name); empty = nobody checked in at the seat's desk.</summary>
    [MaxLength(64)] public string Trainee;
}

[DdsStruct]
[DdsManaged]
public partial struct AmmoEntry
{
    public byte Slot;
    /// <summary>The weapon's kind label as a HUD shows it (RIFLE, MG, CANNON, HANDS ...), a name from the producer's vocabulary.</summary>
    [MaxLength(32)] public string Weapon;
    /// <summary>The loaded round's name, from the producer's vocabulary; empty = none.</summary>
    [MaxLength(32)] public string AmmoType;
    public int Rounds, Reserve;
    /// <summary>The loaded round's type id (0 = none).</summary>
    public long AmmoTypeId;
    /// <summary>The mount's maximum (0 = none stated).</summary>
    public int Max;
    /// <summary>Rounds in the magazine, -1 = no magazine model.</summary>
    public int Magazine;
    /// <summary>Rounds of the loaded type in the breech, -1 = not stated.</summary>
    public int LoadedRounds;
    /// <summary>Loading or switching.</summary>
    public bool Busy;
    public bool Overheated;
    /// <summary>Barrel heat 0..100.</summary>
    public int HeatPercent;
    /// <summary>
    /// DD-040 D-3: the weapon's rounds in the loadout's order (up to 4), each with its name, type id and rounds left; a weapon with no loadout sends its one loaded round. A client picks one by sending
    /// <see cref="ControlFrame.RoundPick"/> with the entry's index. (DD-040 names this <c>Rounds</c>; that name is the existing round count above, so the list is <c>RoundList</c>.)
    /// </summary>
    [DdsBound(4)] public List<RoundEntry> RoundList;
    /// <summary>DD-040 D-3: the index in <see cref="RoundList"/> of the round loaded now.</summary>
    public byte LoadedIndex;
}

/// <summary>One round of a weapon's loadout (DD-040 D-3).</summary>
[DdsStruct]
[DdsManaged]
public partial struct RoundEntry
{
    /// <summary>The round's name from the producer's vocabulary (as <see cref="AmmoEntry.AmmoType"/>).</summary>
    [MaxLength(32)] public string Name;
    public long AmmoTypeId;
    /// <summary>Rounds of this type left.</summary>
    public int Count;
}

/// <summary>One verb of the producer's offered-verb list for the unit's use target (DD-029), in the producer's order; the first is the primary action.</summary>
[DdsStruct]
[DdsManaged]
public partial struct UseActionEntry
{
    public UseVerb Verb;
    /// <summary>The verb as the producer's HUD words it (for example "Drive BMP-2"); the client may translate by <see cref="Verb"/>.</summary>
    [MaxLength(32)] public string Label;
    /// <summary>False = offered but refused now; <see cref="Reason"/> says why.</summary>
    public bool Available;
    public UseReason Reason;
    /// <summary>Shown on a hold list only, never sent by a tap.</summary>
    public bool HoldOnly;
}

/// <summary>The data a HUD needs about the player's own unit.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.OwnUnit)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct OwnUnit
{
    public int UnitId;
    public float Health, MaxHealth;
    public byte ActiveSlot;
    [DdsBound(16)] public List<AmmoEntry> Ammo;
    /// <summary>Something can be used right now (door, casualty, vehicle, weapon).</summary>
    public bool CanUse;
    public int UseTargetId;
    /// <summary>Superseded by <see cref="Verb"/>: the producer's verb number, 0 = none; kept equal to it (<see cref="CanUse"/> is true when it is not 0).</summary>
    public byte UseVerb;
    [MaxLength(32)] public string UseLabel;
    /// <summary>How the selected weapon's trigger works.</summary>
    public FireMode FireMode;
    /// <summary>The use press the verdict answers; a client shows it when this equals its last press.</summary>
    public byte UseSeq;
    public UseOutcome UseOutcome;
    public UseReason UseReason;
    /// <summary>Half-width of the spread of the selected weapon's shots, radians (0 = none stated).</summary>
    public float SpreadRad;
    public RadarWarningLevel RadarWarning;
    /// <summary>Bearings in degrees, 0 = north, clockwise.</summary>
    public float RadarBearingDeg;
    public bool MissileLaunch;
    public float MissileBearingDeg;
    /// <summary>Seconds to impact when the sample was written (refreshed about once a second).</summary>
    public float MissileTimeToImpactS;
    public MissileSeeker MissileSeeker;
    /// <summary>What the use action does now (replaces <see cref="UseVerb"/>); None = nothing to use.</summary>
    public UseVerb Verb;
    /// <summary>Every verb the producer offers for the use target, in its order (the first is the primary, as <see cref="Verb"/>); the client sends the chosen verb back in its control frame (DD-029).</summary>
    [DdsBound(8)] public List<UseActionEntry> Actions;
    /// <summary>DD-040 D-2: the seat the player holds in the vehicle (None when he is in none). Appended.</summary>
    public Seat Seat;
    /// <summary>DD-040 D-2: how many seats of the vehicle the player may be in, his own included (the seats another station holds and an empty gun seat are not counted); 0 when he is not in a vehicle or it has one seat. A client offers the seat key when this is 2 or more.</summary>
    public byte SeatCount;
}

#endregion

#region HUD (gateway to client)

/// <summary>A man went out of the fight (the simulation's one kill authority); local and remote kills alike. Ids are entity ids, 0 = unknown.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.ManDowned)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
public partial struct ManDowned
{
    public double SimTime;
    public int VictimId, SourceId, OriginalSourceId;
    /// <summary>What the hit made of him: Incapacitated or Dead.</summary>
    public Injury State;
    /// <summary>Superseded by <see cref="Part"/>: 0 = unknown, else the producer's body part id + 1; kept equal to it.</summary>
    public byte BodyPart;
    /// <summary>The victim's side in the contract's force numbering (1 friendly, 2 opposing, 3 neutral).</summary>
    public byte VictimSide;
    /// <summary>The body part the hit landed on; Unknown = not stated.</summary>
    public BodyPart Part;
}

/// <summary>A message to the players with its addressing; the client filters (All, its side, its unit, its station; Instructor only for an instructor view).</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.PlayerMessage)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
[DdsManaged]
public partial struct PlayerMessage
{
    public int MessageId;
    /// <summary>The simulation node that raised it (0 = this node).</summary>
    public int OriginNode;
    public MessageAddress To;
    /// <summary>The side (force numbering of the contract), station or unit id <see cref="To"/> names; 0 for All and Instructor.</summary>
    public int ToValue;
    [MaxLength(256)] public string Text;
    /// <summary>How long a subtitle shows.</summary>
    public float Seconds;
    public byte Priority;
    public double SentAt;
    /// <summary>The entity that sent it (0 = none).</summary>
    public int SourceId;
}

/// <summary>An objective, measure or trigger of the scenario rules (scenario objectives); the instance exists while the rule entity does.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Status)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Status
{
    /// <summary>The rule entity's id.</summary>
    [DdsKey] public int StatusId;
    public ObjectiveRole Role;
    public ObjectiveState State;
    public TriggerState TriggerState;
    public bool Closed;
    /// <summary>The side it belongs to (force numbering of the contract: 1 friendly, 2 opposing, 3 neutral).</summary>
    public byte Owner;
    public int ProgressCur, ProgressNeed;
    public float Value, Target;
    /// <summary>0..1; GO is Score at or above Pass.</summary>
    public float Score, Pass;
    public float Points;
    public double ChangedAt;
    [MaxLength(64)] public string Reason;
    [MaxLength(64)] public string Title;
    /// <summary>What the rule is (a kind name) and the group it belongs to, both names from the producer's vocabulary.</summary>
    [MaxLength(32)] public string Kind;
    [MaxLength(32)] public string Group;
    public byte Phase;
    public bool Required, Scored;
    public float Weight;
    /// <summary>Bit n set = side n sees it (force numbering of the contract); 0 = the display decides.</summary>
    public byte VisibleSides;
    public byte StepCur, StepCount;
    public float HoldFor;
    public float Deadline;
    public double ExpectedAt;
    /// <summary>A capture point; <see cref="Challenger"/> is the side whose clock runs against the owner (0 = none).</summary>
    public bool Capture;
    public byte Challenger;
    public Vec3d AreaCentre;
    public float AreaRadius;
    public bool EndsExercise;
    /// <summary>The entity whose men it watches and the parent rule (0 = none).</summary>
    public int SubjectId, ParentId;
}

/// <summary>One side's result.</summary>
[DdsStruct]
public partial struct SideResult
{
    public SideOutcome Outcome;
    public float Points;
    /// <summary>0..1.</summary>
    public float Score;
}

/// <summary>The exercise's phase and the result per side (exercise result); one instance.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Exercise)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Exercise
{
    public ExercisePhase Phase;
    /// <summary>The simulation time the exercise ended.</summary>
    public double EndedAt;
    [MaxLength(64)] public string Reason;
    public SideResult Friendly, Opposing, Neutral;
}

#endregion

#region Ambient traffic (gateway to client)

/// <summary>
/// An ambient mover (a car or a pedestrian of the simulation's traffic, DD-018 3.6b): who and what it is, written at spawn and disposed at despawn. Its motion is in
/// <see cref="MoverTracks"/>. A mover the simulation turns into an entity of its own is disposed here and appears as an <see cref="Entity"/>.
/// </summary>
[DpsRate(DpsRateClass.Fixed)]
[DdsTopic(DpsProtocol.Mover)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct Mover
{
    /// <summary>The simulation's network id of the mover.</summary>
    [DdsKey] public int MoverId;
    public MoverKind Kind;
    /// <summary>The simulation's TKB type (a car the traffic source gave no type is the generic traffic car's).</summary>
    public long TypeId;
    /// <summary>A car's paint as 0xRRGGBBAA (already resolved); 0 for a pedestrian.</summary>
    public uint ColourRgba;
    /// <summary>The seed of a pedestrian's clothes and face (the simulation's own: the network id); 0 for a car.</summary>
    public uint Seed;
    /// <summary>Metres; 0 = take the type's.</summary>
    public float Length, Width;
    public MoverSource Source;
}

/// <summary>
/// One knot of a mover's track. The time is <see cref="MoverTracks.SimTime"/> + <see cref="Dt"/> (seconds, at most 0). Position in the local frame (float metres: 1 cm up to
/// about 100 km from the origin). <see cref="HeadingCentiDeg"/> is the heading about up in hundredths of a degree (0 = +x, counter-clockwise, -18000 .. 18000),
/// <see cref="PitchCentiDeg"/> the pitch in hundredths of a degree (positive = nose up). <see cref="Speed"/> is m/s along the heading. The curve between knots is the
/// cubic Hermite with the knots' velocities as tangents (DD-018 3.6c).
/// </summary>
[DdsStruct]
public partial struct MoverKnot
{
    public int MoverId;
    public float Dt;
    public float X, Y, Z;
    public short HeadingCentiDeg, PitchCentiDeg;
    public float Speed;
}

/// <summary>The knots added to the movers' tracks since the last batch (about 10 Hz); a late joiner shows a mover from its second knot.</summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.MoverTracks)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 16)]
[DdsManaged]
public partial struct MoverTracks
{
    /// <summary>The simulation time the batch was made.</summary>
    public double SimTime;
    [DdsBound(4096)] public List<MoverKnot> Knots;
}

/// <summary>
/// One signal head of a traffic light, placed in the local frame by the host so a client needs no road network. <see cref="HeadingDeg"/> is the direction of travel of the
/// controlled lane at its stop line (0 = +x, counter-clockwise); the head faces the traffic coming the opposite way.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.TrafficLights)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct TrafficLights
{
    [DdsKey] public int SignalId;
    public Vec3d Position;
    public float HeadingDeg;
    public TrafficLightState State;
}

#endregion

#region Player (client to gateway)

/// <summary>Choose a playable unit by id, a role by name, or observe.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.JoinRequest)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1,
        LivelinessKind = DdsLivelinessKind.Automatic, LivelinessLeaseDurationMs = DpsProtocol.DefaultLeaseMs)]
[DdsManaged]
public partial struct JoinRequest
{
    /// <summary>The client's id of this request; grows with each request.</summary>
    public uint RequestSeq;
    public JoinKind Kind;
    public int UnitId;
    [MaxLength(64)] public string Role;
    public byte Side;
    public byte Kit;
    public int AreaId;
    /// <summary>
    /// The client's identity and the key of every player topic: a random nonzero id it picks at start and puts on every player sample it writes (JoinRequest,
    /// ControlFrame, Leave, GizmoView). One instance per client, so KEEP_LAST 1 holds the newest sample of each client and one client never displaces another's.
    /// One player owns a station at a time.
    /// </summary>
    [DdsKey] public ulong ClientId;
}

/// <summary>One per client frame; the operator's controls for this frame.</summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.ControlFrame)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1,
        LivelinessKind = DdsLivelinessKind.Automatic, LivelinessLeaseDurationMs = DpsProtocol.DefaultLeaseMs)]
[DdsManaged]
public partial struct ControlFrame
{
    /// <summary>Increasing; the newest wins.</summary>
    public uint Seq;
    public float Forward, Lateral, Steer, Yaw, Vertical;
    /// <summary>Superseded by <see cref="GaitMode"/>: 0 = run, 1 = walk. The gateway reads it only when <see cref="GaitMode"/> is unknown (0).</summary>
    public byte Gait;
    public byte Trigger;
    public byte Mount;
    public Vec3d AimPoint;
    /// <summary>Superseded by <see cref="StanceWanted"/>: the wanted stance as Stance + 1 (1 standing, 2 crouched, 3 prone), 0 = no request; the gateway reads it only when <see cref="StanceWanted"/> is None (0).</summary>
    public byte Stance;
    /// <summary>Press counters (wrap): a change is a press.</summary>
    public byte ShotSeq, CancelSeq, AmmoSeq;
    public int ShotTarget;
    public byte UseSeq;
    /// <summary>Superseded by <see cref="Verb"/>: the producer's verb number; the gateway reads it only when <see cref="Verb"/> is None (0).</summary>
    public byte UseVerb;
    public int UseTarget;
    /// <summary>0 none, 1 left, 2 right.</summary>
    public byte Lean;
    public byte Binoculars;
    public Vec3d LookFrom;
    public Vec3f LookDir;
    /// <summary>0 default, 1 sight, 2 lock.</summary>
    public byte FirePref;
    /// <summary>The client's identity and the key (see <see cref="JoinRequest.ClientId"/>); a frame of another client than the player's is dropped.</summary>
    [DdsKey] public ulong ClientId;
    /// <summary>How fast to move: Walk or Run (replaces <see cref="Gait"/>); Unknown (0) = fall back to the old byte.</summary>
    public Gait GaitMode;
    /// <summary>The stance asked for (replaces <see cref="Stance"/>); None (0) = fall back to the old byte.</summary>
    public StanceRequest StanceWanted;
    /// <summary>The use action asked for on <see cref="UseTarget"/> (replaces <see cref="UseVerb"/>); None (0) = fall back to the old byte.</summary>
    public UseVerb Verb;
    /// <summary>
    /// The device the view looks through (DD-037): its EntityId from <see cref="DeviceList"/>, 0 = the naked eye. The seat's man raises it as the simulation's own station does. A device that leaves the list drops the view back to the eye
    /// and is not bound again until this field changes. Supersedes <see cref="Binoculars"/> for a device.
    /// </summary>
    public int ViewedDevice;
    /// <summary>
    /// Presses of the HUD's device elements (DD-037), at most 8 per frame: one entry per element the client has ever pressed, <see cref="DevicePress.PressCount"/> a COUNTER that wraps (like <see cref="UseSeq"/>); the gateway presses the
    /// difference to the last count it applied for that element (a repeated frame presses nothing; the newest frame wins). Counters start at 0 and the gateway forgets them at a world boundary and when the player leaves.
    /// </summary>
    [DdsBound(8)] public List<DevicePress> DevicePresses;
    /// <summary>DD-040 D-1: the seat press counter (wraps): a change moves the player to the vehicle's next seat (the producer's one seat rule). The first frame of a seat only sets the baseline. 0 from an older client changes nothing.</summary>
    public byte SeatSeq;
    /// <summary>DD-040 D-4: the round pick press counter (wraps): a change asks the weapon in <see cref="RoundPick"/>.Slot to load the round at <see cref="RoundPick"/>.Index of its <see cref="AmmoEntry.RoundList"/>.</summary>
    public byte RoundPickSeq;
    public RoundPick RoundPick;
    /// <summary>DD-048: the display smoke press counter (wraps): a change asks the simulation to switch the smoke of <see cref="SmokeTarget"/> to <see cref="SmokeOn"/> / <see cref="SmokeRgba"/> (one request with the newest values). The first frame only sets the baseline. Appended (T-113).</summary>
    public byte SmokeSeq;
    /// <summary>The entity whose smoke to switch (EntityId); 0 = the player's own vehicle. Any joined client may switch any entity. Appended (T-113).</summary>
    public int SmokeTarget;
    /// <summary>Appended (T-113).</summary>
    public bool SmokeOn;
    /// <summary>0xRRGGBBAA; 0 = the aircraft's own colour. Appended (T-113).</summary>
    public uint SmokeRgba;
}

/// <summary>A round pick (DD-040 D-4): the weapon (its <see cref="AmmoEntry.Slot"/>, the frame's <see cref="ControlFrame.Mount"/> numbering) and the round (an index into its <see cref="AmmoEntry.RoundList"/>).</summary>
[DdsStruct]
public partial struct RoundPick
{
    public byte Slot;
    public byte Index;
}

/// <summary>One element of a device's HUD the client pressed (DD-037): a click on its chip, its hotkey, or a wheel notch on the element whose role is the wheel.</summary>
[DdsStruct]
public partial struct DevicePress
{
    /// <summary>The device's EntityId.</summary>
    public int DeviceId;
    public DeviceElementKind Kind;
    /// <summary>The element's index WITHIN its kind (<see cref="DeviceElement.Index"/>, <see cref="HudButton.Element"/>).</summary>
    public byte Element;
    /// <summary>How many times the client pressed it, wrapping at 256.</summary>
    public byte PressCount;
}

[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Leave)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1,
        LivelinessKind = DdsLivelinessKind.Automatic, LivelinessLeaseDurationMs = DpsProtocol.DefaultLeaseMs)]
public partial struct Leave
{
    public uint Seq;
    /// <summary>The client's identity and the key (see <see cref="JoinRequest.ClientId"/>); a Leave of another client than the player's is dropped.</summary>
    [DdsKey] public ulong ClientId;
}

/// <summary>What the client wants of the gateway's gizmo projectors; none sent = no projectors run.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.GizmoView)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1,
        LivelinessKind = DdsLivelinessKind.Automatic, LivelinessLeaseDurationMs = DpsProtocol.DefaultLeaseMs)]
[DdsManaged]
public partial struct GizmoView
{
    [DdsBound(64)] public List<NameItem> Layers;
    [DdsBound(256)] public List<int> SelectedIds;
    [DdsBound(256)] public List<int> PinnedIds;
    [DdsBound(32)] public List<NameItem> PinnedFamilies;
    public float RateHz;
    /// <summary>The client's identity and the key (see <see cref="JoinRequest.ClientId"/>): the view of the player is followed; with no player, the first client that writes one.</summary>
    [DdsKey] public ulong ClientId;
}

#endregion

#region Gizmos (gateway to client)

[DdsStruct]
[DdsManaged]
public partial struct GizmoPrimitive
{
    public GizmoShape Shape;
    [DdsBound(64)] public List<Vec3d> Points;
    /// <summary>Colour as 0xRRGGBBAA.</summary>
    public uint ColourRgba;
    public float Width;
    [MaxLength(64)] public string Text;
    /// <summary>World (the default): <see cref="Points"/> are local metres. EntityCard: the primitive is a part of an entity's card (DD-024) and the card fields below apply; <see cref="Points"/> is empty.</summary>
    public GizmoSpace Space;
    /// <summary>EntityCard only: the EntityId of the entity the card belongs to (0 in World space). A client groups the primitives of a frame by it.</summary>
    public int AnchorId;
    /// <summary>EntityCard only: the row, stacked top-down in ascending order; 0 is card-wide (the frame and the symbol cell).</summary>
    public byte Row;
    /// <summary>EntityCard only. Text: x in pixels from the row's left. Box: the centre as a fraction of the card's width.</summary>
    public float CardX;
    /// <summary>EntityCard only. Text: y in pixels from the row's top (0). Box: the centre's offset below the row's top in pixels.</summary>
    public float CardY;
    /// <summary>EntityCard only. Box: the half-width as a fraction of the card's width.</summary>
    public float CardW;
    /// <summary>EntityCard only. Box: the half-height in pixels. Icon: the symbol's height in pixels (Text is the symbol code).</summary>
    public float CardH;
    /// <summary>EntityCard only: a Box's fill as 0xRRGGBBAA (0 = no fill: <see cref="ColourRgba"/> is then an outline of <see cref="Width"/> pixels).</summary>
    public uint FillRgba;
    /// <summary>
    /// ViewCanvas only (DD-037, <see cref="DeviceHud"/>): the primitive is on the view's 1280 x 720 HUD canvas, fitted UNIFORMLY into the view and centred; <see cref="Points"/>, sizes and widths are canvas pixels, x right, y DOWN from the
    /// top-left. LineStrip: the points, <see cref="Width"/> the line width. Polygon: the corners, filled with <see cref="ColourRgba"/>. Box: the centre (x, y) and the half extents (x, y, angle in degrees); <see cref="FillRgba"/> the fill
    /// (0 = none), <see cref="ColourRgba"/> the outline of <see cref="StrokeWidth"/> (alpha 0 = no outline). Circle: the centre, <see cref="Width"/> the radius, <see cref="FillRgba"/> the fill, <see cref="ColourRgba"/> the ring of
    /// <see cref="StrokeWidth"/> (alpha 0 = no ring). Text: <c>Points[0].X</c> per <see cref="TextAlign"/>, <c>Points[0].Y</c> the BASELINE, <see cref="Width"/> the font size in canvas pixels.
    /// </summary>
    public GizmoTextAlign TextAlign;
    /// <summary>ViewCanvas text only: how the glyphs are set off the picture.</summary>
    public GizmoTextStyle TextStyle;
    /// <summary>ViewCanvas Box and Circle only: the outline / ring width in canvas pixels.</summary>
    public float StrokeWidth;
}

/// <summary>The complete primitives of one layer of one producer for the latest gizmo frame; each sample replaces the previous.</summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.GizmoFrame)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct GizmoFrame
{
    [DdsKey, MaxLength(64)] public string Producer;
    [DdsKey, MaxLength(32)] public string Layer;
    public double SimTime;
    [DdsBound(4096)] public List<GizmoPrimitive> Primitives;
}

#endregion

#region Round 7: clock, steps, client world, rendering

// The simulation clock is an anchor and a formula (DD-022 3b): the client's simulation time in Continuous mode is AnchorSimTime + (stationNow - AnchorWallTicks) / 10^7 x
// TimeScale, in Stepped mode AnchorSimTime held. Wall ticks are 100 ns since 0001-01-01 UTC (the epoch and unit of .NET DateTime.Ticks). A station's tick is monotonic but
// is not the client's own UTC now: the client takes the offset from the ClockProbe / ClockEcho handshake and elapsed time from its own monotonic clock.

/// <summary>
/// The simulation clock's anchor: sent at every anchor (pause, resume, seek, jump, boot), at every step and at a time-scale change; no periodic sample. One instance.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.SimClock)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct SimClock
{
    /// <summary>Continuous or Stepped (paused = Stepped with no steps).</summary>
    public ClockMode Mode;
    /// <summary>The station's wall tick the anchor's time belongs to (100 ns since 0001-01-01 UTC).</summary>
    public long AnchorWallTicks;
    /// <summary>The simulation time at <see cref="AnchorWallTicks"/> (in Stepped mode: the time to hold), seconds.</summary>
    public double AnchorSimTime;
    /// <summary>Simulation seconds per wall second while Continuous.</summary>
    public float TimeScale;
    /// <summary>The step size the station uses, seconds.</summary>
    public float FixedDelta;
    /// <summary>The id of the last step (see <see cref="ClockStep"/>).</summary>
    public long StepSeq;
    /// <summary>Grows at every discontinuity of the timeline (seek, branch, load, stop): the client jumps instead of easing.</summary>
    public long TimelineEpoch;
    /// <summary>Grows with every sample.</summary>
    public uint Seq;
}

/// <summary>The client's clock probe (an NTP-style handshake); answered by <see cref="ClockEcho"/>. The client probes about once a second.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.ClockProbe)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 16)]
[DdsManaged]
public partial struct ClockProbe
{
    /// <summary>The client's identity and the key (see <see cref="JoinRequest.ClientId"/>).</summary>
    [DdsKey] public ulong ClientId;
    /// <summary>The client's own tick when it sent the probe (echoed back unchanged).</summary>
    public long ClientSendTicks;
}

/// <summary>The station's answer to a <see cref="ClockProbe"/>: the client computes the round trip and the offset of the station's wall ticks from its own.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.ClockEcho)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 16)]
[DdsManaged]
public partial struct ClockEcho
{
    /// <summary>The client the answer is for (the key).</summary>
    [DdsKey] public ulong ClientId;
    /// <summary>The probe's <see cref="ClockProbe.ClientSendTicks"/>, unchanged.</summary>
    public long ClientSendTicks;
    /// <summary>The station's wall tick when the probe arrived.</summary>
    public long StationReceiveTicks;
    /// <summary>The station's wall tick when the answer left.</summary>
    public long StationTransmitTicks;
}

/// <summary>
/// One simulation step in a stepped clock, written after the step's state and events are published. A step the client must acknowledge (<see cref="AckRequired"/>)
/// carries the number of world samples the step wrote, so the client can present the step once it holds all of them.
/// </summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.ClockStep)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
[DdsManaged]
public partial struct ClockStep
{
    /// <summary>The step's id; grows with every step.</summary>
    public long StepSeq;
    /// <summary>The step size, seconds.</summary>
    public float FixedDelta;
    /// <summary>The simulation time the step reaches, seconds.</summary>
    public double TargetSimTime;
    public float TimeScale;
    /// <summary>The timeline epoch of the step (see <see cref="SimClock.TimelineEpoch"/>).</summary>
    public long TimelineEpoch;
    /// <summary>True when the station waits for a <see cref="StepAck"/> of this step.</summary>
    public bool AckRequired;
    /// <summary>The number of world samples written in the step's gather (state and events); 0 = not stated; filled only when <see cref="AckRequired"/>.</summary>
    public uint Samples;
    /// <summary>DD-022 3i (D-J1, appended): 0 for a real step; for a JUMP step (a render job on a review: the timeline epoch moved, a seek landed) the gateway's own counter, +1 per jump, never reused while the host lives.</summary>
    public long JumpSeq;
}

/// <summary>A client's acknowledgement that it presented a step.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.StepAck)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 16)]
[DdsManaged]
public partial struct StepAck
{
    /// <summary>The client's identity and the key (see <see cref="JoinRequest.ClientId"/>).</summary>
    [DdsKey] public ulong ClientId;
    /// <summary>The acknowledged <see cref="ClockStep.StepSeq"/>.</summary>
    public long StepSeq;
    /// <summary>A checksum of what the client presented; 0 = none.</summary>
    public int Checksum;
}

/// <summary>
/// A client's readiness for the world the station presents: written by any client the station may wait for while a world loads. The station's load step is resolved when
/// every client with <see cref="WaitForMe"/> reports Ready for the current world epoch; Failed fails the load with its reason; a client whose liveliness is lost is no longer waited for.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.ClientWorld)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1,
        LivelinessKind = DdsLivelinessKind.Automatic, LivelinessLeaseDurationMs = DpsProtocol.DefaultLeaseMs)]
[DdsManaged]
public partial struct ClientWorld
{
    /// <summary>The client's identity and the key (see <see cref="JoinRequest.ClientId"/>).</summary>
    [DdsKey] public ulong ClientId;
    /// <summary>The <see cref="Session.WorldEpoch"/> the client is presenting or loading.</summary>
    public uint WorldEpoch;
    public ClientWorldState State;
    /// <summary>What the client is doing now, for display (e.g. "terrain city-battle").</summary>
    [MaxLength(64)] public string Step;
    /// <summary>Why the load failed, when <see cref="State"/> is Failed.</summary>
    [MaxLength(256)] public string Reason;
    /// <summary>False = a passive viewer the station never waits for.</summary>
    public bool WaitForMe;
}

/// <summary>A client that renders films: what it can do and whether it is ready. One render client per station.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.RenderClient)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1,
        LivelinessKind = DdsLivelinessKind.Automatic, LivelinessLeaseDurationMs = DpsProtocol.DefaultLeaseMs)]
[DdsManaged]
public partial struct RenderClient
{
    /// <summary>The client's identity and the key (see <see cref="JoinRequest.ClientId"/>).</summary>
    [DdsKey] public ulong ClientId;
    [MaxLength(64)] public string Name;
    /// <summary>True when the client can take a job now.</summary>
    public bool Ready;
    /// <summary>The largest frame the client renders, pixels.</summary>
    public int MaxWidth, MaxHeight;
    public byte MaxSupersample;
    /// <summary>Image formats as bits: 1 = PNG.</summary>
    public uint Formats;
    /// <summary>Audio formats as bits: 1 = WAV PCM16, 2 = WAV float32.</summary>
    public uint AudioFormats;
    /// <summary>The highest audio sample rate the client builds, Hz.</summary>
    public int MaxSampleRate;
    /// <summary>The id of the job the client has finished warming up for; empty = none.</summary>
    [MaxLength(32)] public string ReadyJobId;
}

/// <summary>One render job: a state instance per job. The job's frames follow as <see cref="FrameRequest"/>s.</summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.RenderJob)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct RenderJob
{
    /// <summary>The job's id and the key.</summary>
    [DdsKey, MaxLength(32)] public string JobId;
    /// <summary>The render client the job is for.</summary>
    public ulong ClientId;
    public RenderKind Kind;
    /// <summary>What is rendered, for display.</summary>
    [MaxLength(128)] public string What;
    public int Fps;
    public int Width, Height;
    public byte Supersample;
    /// <summary>The job's folder, relative to the render root (the client refuses ".." and absolute paths).</summary>
    [MaxLength(256)] public string Dir;
    /// <summary>True when the client builds a soundtrack for the job.</summary>
    public bool Audio;
    /// <summary>The soundtrack's sample rate, Hz.</summary>
    public int SampleRate;
    /// <summary>The soundtrack's channel count.</summary>
    public byte Channels;
    public RenderState State;
    /// <summary>Why the job failed or was cancelled.</summary>
    [MaxLength(256)] public string Reason;
}

/// <summary>A name of at most 64 characters (a layer name in a sequence).</summary>
[DdsStruct]
[DdsManaged]
public partial struct LayerName
{
    [MaxLength(64)] public string Name;
}

/// <summary>One graphic drawn over a film frame (world-space points are projected through the frame's camera).</summary>
[DdsStruct]
[DdsManaged]
public partial struct FilmGraphic
{
    public FilmGraphicKind Kind;
    /// <summary>World points (simulation frame), resolved for the frame.</summary>
    [DdsBound(64)] public List<Vec3d> Points;
    /// <summary>A radius in metres (a ring or an area's rounding); 0 = not used.</summary>
    public float Radius;
    [MaxLength(64)] public string Text;
    /// <summary>Colour as 0xRRGGBB.</summary>
    public uint ColourRgb;
    /// <summary>Opacity 0..1.</summary>
    public float Alpha;
}

/// <summary>One film frame to render: the simulation time, the exact camera and the overlay. A frame is a step; the client answers with <see cref="FrameDone"/>.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.FrameRequest)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
[DdsManaged]
public partial struct FrameRequest
{
    [MaxLength(32)] public string JobId;
    public int FrameIndex;
    public FrameKind Kind;
    /// <summary>The step this frame is (see <see cref="ClockStep.StepSeq"/>).</summary>
    public long StepSeq;
    /// <summary>The simulation time of the frame, seconds.</summary>
    public double SimTime;
    /// <summary>Simulation seconds per film second.</summary>
    public float FilmRate;
    /// <summary>The camera pose (simulation frame).</summary>
    public Vec3d Position;
    public Quat Orientation;
    public float FovDeg;
    public int Width, Height;
    public byte Supersample;
    /// <summary>The frame's image file, relative to the render root.</summary>
    [MaxLength(256)] public string File;
    [MaxLength(512)] public string Subtitle;
    public SubtitlePosition SubtitlePosition;
    /// <summary>Opacity 0..1.</summary>
    public float SubtitleAlpha;
    [DdsBound(64)] public List<FilmGraphic> Graphics;
    /// <summary>Layers to switch on for this frame.</summary>
    [DdsBound(32)] public List<LayerName> LayersOn;
    /// <summary>Layers to switch off for this frame.</summary>
    [DdsBound(32)] public List<LayerName> LayersOff;
    /// <summary>The dip to black over the picture this frame: 0 = none ... 1 = black (DD-022 P-7, appended).</summary>
    public float Fade;
    /// <summary>DD-022 3i (D-J2, appended): the last jump step released for this frame (<see cref="ClockStep.JumpSeq"/>); 0 = none in the job. The frame is rendered once both its StepSeq and its JumpSeq were presented.</summary>
    public long JumpSeq;
}

/// <summary>The client's answer to a <see cref="FrameRequest"/>: the frame is written, or failed.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.FrameDone)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1024)]
[DdsManaged]
public partial struct FrameDone
{
    public ulong ClientId;
    [MaxLength(32)] public string JobId;
    public int FrameIndex;
    public long StepSeq;
    public FrameStatus Status;
    [MaxLength(256)] public string File;
    /// <summary>The audio samples the frame added to the track (informational: the track is checked by its total).</summary>
    public int AudioSamples;
    [MaxLength(256)] public string Reason;
    /// <summary>How long the client took for the frame, milliseconds (warm-up frames included).</summary>
    public float RenderMs;
}

/// <summary>The end of a job on the client: the soundtrack is closed. Written after the job's state is Done.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.RenderJobResult)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 16)]
[DdsManaged]
public partial struct RenderJobResult
{
    public ulong ClientId;
    [MaxLength(32)] public string JobId;
    /// <summary>Written or Failed.</summary>
    public FrameStatus Status;
    /// <summary>The soundtrack file, relative to the render root; empty = none.</summary>
    [MaxLength(256)] public string TrackFile;
    /// <summary>The track's total sample count.</summary>
    public long TrackSamples;
    [MaxLength(256)] public string Reason;
}

#endregion

#region Voice, ambience and weather (DD-026, DD-028)

/// <summary>A man says something now (DD-026): one sample per NEW utterance. The client picks its recorded line by <see cref="Kind"/>.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.Utterance)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 32)]
[DdsManaged]
public partial struct Utterance
{
    public double SimTime;
    public int SpeakerId;
    /// <summary>What is said, by the producer's name for it (e.g. CallContact, CmdHandsUp, CallReloading); a client keys its lines by it.</summary>
    [MaxLength(24)] public string Kind;
    /// <summary>Whom or what it is about (0 = none), e.g. the contact of a CallContact.</summary>
    public int TargetId;
}

/// <summary>A report sent up or down the chain of command (DD-026), at the moment the simulation considers it sent.</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.Report)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 32)]
public partial struct Report
{
    public double SimTime;
    public int FromId;
    /// <summary>The receiver; 0 = a superior the simulation does not simulate ("HQ").</summary>
    public int ToId;
    public ReportKind Kind;
    /// <summary>The subtype: a Progress report's progress kind, a Request's request kind (the producer's numbers; 0 = none).</summary>
    public byte Sub;
    /// <summary>SPOT / CONTACT: how many, how big, doing what, with what (Equipment: bit flags 1 machine gun, 2 sniper, 4 anti-tank, 8 vehicle, 16 indirect fire, 32 air defence, 64 smoke).</summary>
    public byte Count;
    public ElementSize Size;
    public ElementActivity Activity;
    public byte Equipment;
    /// <summary>SITREP / LACE: strength and ammunition.</summary>
    public StatusColour Strength;
    public StatusColour Ammo;
    /// <summary>LACE: wounded and killed.</summary>
    public byte Wia;
    public byte Kia;
    /// <summary>True = injected by a tool (not by a man in the simulation); a client may stay silent.</summary>
    public bool Synthetic;
}

/// <summary>An order given (DD-026).</summary>
[DpsRate(DpsRateClass.Event)]
[DdsTopic(DpsProtocol.Order)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.Volatile, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 32)]
[DdsManaged]
public partial struct Order
{
    public double SimTime;
    public int FromId;
    public int ToId;
    /// <summary>The ordered behaviour's name (e.g. Attack, Move, Defend).</summary>
    [MaxLength(32)] public string Name;
}

/// <summary>
/// An ambience layer (DD-028): the war around the scenario, a siren, an alarm. A state instance per layer, disposed when the layer ends.
/// <see cref="Kind"/> is a dotted name, never a sample: map it to a recording; for an unknown name drop the last part and try again (alarm.airraid.preliminary, alarm.airraid, alarm).
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Ambience)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Ambience
{
    [DdsKey] public int Id;
    [MaxLength(32)] public string Kind;
    /// <summary>0..1.</summary>
    public float Intensity;
    /// <summary>False = heard everywhere; true = heard within <see cref="Radius"/> of <see cref="Position"/>.</summary>
    public bool HasPosition;
    public Vec3d Position;
    public float Radius;
    /// <summary>The simulation time it ends; 0 = until disposed.</summary>
    public double UntilSim;
}

/// <summary>
/// The weather of one area (DD-028): the global weather (empty <see cref="Outline"/>) or a region's, blended over <see cref="FeatherM"/> at its edge.
/// A client takes the region its camera is in, else the global one.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.Weather)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Weather
{
    [DdsKey] public int Id;
    /// <summary>The region's outline in the simulation frame (empty = the global weather).</summary>
    [DdsBound(32)] public List<Vec3d> Outline;
    public float FeatherM;
    /// <summary>The surface wind: where it blows FROM (degrees, 0 = north, clockwise), its speed and gusts.</summary>
    public float WindFromDeg;
    public float WindSpeedMps;
    public float WindGustMps;
    public PrecipitationKind Precipitation;
    public float PrecipitationMmPerHour;
    public float VisibilityM;
    /// <summary>Ground fog: its top and the visibility inside it (0 = none).</summary>
    public float FogTopM;
    public float FogVisibilityM;
    /// <summary>The lowest cloud layer: cover in octas (0..8) and its base.</summary>
    public byte CloudOctas;
    public float CloudBaseM;
    public float GroundTemperatureC;
    /// <summary>0..1.</summary>
    public float RelativeHumidity;
    /// <summary>The air temperature at the ground NOW, degrees Celsius (DD-038; the producer's <c>ThermalScene.AirC</c>: the authored <see cref="GroundTemperatureC"/> swung by the day's cycle: mean + amplitude x <see cref="DiurnalPhase"/>). Sent when it moved by 0.05 K.</summary>
    public float AirTemperatureC;
    /// <summary>The sun (DD-038, R-160): its height above the horizon and its compass bearing in degrees (0 = north, clockwise) at this area's centre, and the irradiance on a horizontal surface in W/m2 (clear-sky x the cloud cut). Sent when the sun moved by 0.1 degree.</summary>
    public float SunElevationDeg, SunAzimuthDeg, IrradianceWm2;
    /// <summary>The moon: height, compass bearing (degrees) and the lit fraction 0 (new) .. 1 (full). Sent when it moved by 0.1 degree or 0.005.</summary>
    public float MoonElevationDeg, MoonAzimuthDeg, MoonIllumination;
    /// <summary>Total sky cover over every cloud layer in octas (0..8) and the cover of the layers above the ground in octas: what the day's cycle and the sun's cloud cut read (<see cref="CloudOctas"/> is only the lowest layer).</summary>
    public float CloudOctasTotal, CloudOctasAbove;
    /// <summary>Where the day is in the temperature's swing, -1..1 (+1 at the afternoon peak): the cosine of the solar hour from the peak. Sent when it moved by 0.005.</summary>
    public float DiurnalPhase;
    /// <summary>The wind speed the thermal model reads, m/s: the producer's wind 1.7 m above the ground (the surface-wind profile applied to the lowest level), not <see cref="WindSpeedMps"/> (the authored level).</summary>
    public float ThermalWindSpeedMps;
    /// <summary>DD-045: the sea state as authored (the producer's <c>WeatherConditions</c>): the significant wave height in metres (crest to trough, 0 = flat water), the period in seconds (0 = one that suits the height) and the direction the waves come FROM in degrees (0 = north, clockwise, as <see cref="WindFromDeg"/>). The surface is the producer's <c>WaterSurface.WaveAt</c>: see docs/clients/wave-vectors-v1.json.</summary>
    public float WaveHeightM, WavePeriodS, WaveFromDeg;
}

#endregion

#region Devices (DD-037)

/// <summary>One input element of a device TYPE (DD-037): the simulation's descriptor of what the device accepts. It crosses the wire as (<see cref="Kind"/>, <see cref="Index"/> within that kind), never by name.</summary>
[DdsStruct]
[DdsManaged]
public partial struct DeviceElement
{
    [MaxLength(32)] public string Name;
    public DeviceElementKind Kind;
    /// <summary>The element's index among the elements of its kind (the numbering of <see cref="DevicePress.Element"/> and <see cref="HudButton.Element"/>).</summary>
    public byte Index;
    /// <summary>The key that presses it, as the name the descriptor gives (a letter, <c>Enter</c>, ...); empty = none.</summary>
    [MaxLength(16)] public string Hotkey;
    /// <summary>The same key as the number a <see cref="HudButton.Hotkey"/> carries (the producer's key number; 0 = none or unknown): how a client matches a chip's key to a key name.</summary>
    public ushort HotkeyCode;
    /// <summary>The wheel notch that presses this button: the client sends a notch as a press of the element whose role it is.</summary>
    public DeviceWheelRole Wheel;
}

/// <summary>The elements one device TYPE accepts (DD-037), sent once per type in <see cref="DeviceList"/>.</summary>
[DdsStruct]
[DdsManaged]
public partial struct DeviceTypeElements
{
    /// <summary>The device's TKB type (<see cref="DeviceEntry.TypeId"/>).</summary>
    public long TypeId;
    [DdsBound(32)] public List<DeviceElement> Elements;
}

/// <summary>One device the seat's unit operates (DD-037).</summary>
[DdsStruct]
[DdsManaged]
public partial struct DeviceEntry
{
    /// <summary>The device's EntityId: what <see cref="ControlFrame.ViewedDevice"/>, <see cref="DevicePress.DeviceId"/> and <see cref="DeviceView.DeviceId"/> name.</summary>
    public int DeviceId;
    /// <summary>The device's TKB type: the key of its element table in <see cref="DeviceList.Types"/> (and of its <see cref="TkbType"/> sample).</summary>
    public long TypeId;
    /// <summary>What the view source is called ("BINOCULARS", "LASER RANGEFINDER"): the producer's one label rule.</summary>
    [MaxLength(32)] public string Label;
    /// <summary>The short name for a cycle strip ("binoculars", "rangefinder").</summary>
    [MaxLength(24)] public string Short;
    public SourceGlyph Glyph;
    /// <summary>The colour of the source's mark, 0xRRGGBBAA.</summary>
    public uint ColourRgba;
    /// <summary>The sensors the device can show: bit (1 &lt;&lt; (byte)<see cref="ViewSensor"/>) is set for each; 0 = the eye only, no sensor switch.</summary>
    public byte SensorMask;
    /// <summary>The sensor the device shows now (changes with its SENSOR button).</summary>
    public ViewSensor Mode;
}

/// <summary>
/// The devices the seat's unit operates (DD-037), on the seat's partition: the producer's own rule (<c>OperatedDevices</c>, ordered by id). The client lists them, picks one with <see cref="ControlFrame.ViewedDevice"/> and presses its
/// elements; <see cref="Types"/> carries the element table of each listed type. Written when a device joins or leaves, or its mode changes. Empty when the seat operates nothing.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.DeviceList)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct DeviceList
{
    /// <summary>The seat number (1 ..), the key: the number of the partition this sample is written on, so a client that reads several seats at once tells them apart.</summary>
    [DdsKey] public int Seat;
    [DdsBound(8)] public List<DeviceEntry> Devices;
    [DdsBound(8)] public List<DeviceTypeElements> Types;
}

/// <summary>
/// The view through the seat's bound device (DD-037), on the seat's partition; the instance is disposed while the seat looks with the naked eye. The client puts its camera at <see cref="Position"/> / <see cref="Orientation"/> (the
/// device's look moves with the trainee's, so the pose is sent whenever it changes by more than a small threshold and once a second), with the vertical field of view <see cref="FovDeg"/> and the sensor <see cref="Sensor"/>; no
/// shoulder view and no crosshair of its own (the HUD has its reticle).
/// </summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.DeviceView)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct DeviceView
{
    /// <summary>The seat number (1 ..), the key (see <see cref="DeviceList.Seat"/>).</summary>
    [DdsKey] public int Seat;
    public int DeviceId;
    /// <summary>The device's world pose in the simulation frame (the producer's <c>DevicePoses.TryWorld</c>).</summary>
    public Vec3d Position;
    public Quat Orientation;
    /// <summary>The camera's VERTICAL field of view in degrees (the producer's <c>DeviceOptics.FovOf</c>); 0 = the device has no optic of its own: keep the view's own.</summary>
    public float FovDeg;
    /// <summary>The sensor the view shows (the device's current mode; the eye for a device with none).</summary>
    public ViewSensor Sensor;
    /// <summary>The optic's magnification (x), 1 when it has none.</summary>
    public float Magnification;
}

/// <summary>One hit zone of a device's HUD (DD-037): the producer's <c>PanelButton</c>, on the canvas of <see cref="GizmoPrimitive"/> (ViewCanvas). The client hit-tests the TOPMOST (the last in the list) button under its cursor.</summary>
[DdsStruct]
public partial struct HudButton
{
    /// <summary>The device element the chip stands for: its kind and its index within that kind.</summary>
    public DeviceElementKind Kind;
    public byte Element;
    /// <summary>The chip's rectangle on the canvas: top-left and size, canvas pixels.</summary>
    public float X, Y, W, H;
    public PanelButtonState State;
    /// <summary>The chip's hotkey as the producer's key number (0 = none); <see cref="DeviceElement.HotkeyCode"/> names it.</summary>
    public ushort Hotkey;
}

/// <summary>
/// The interactive HUD of the seat's bound device (DD-037), on the seat's partition: ONLY that device's run (never another seat's or device's, never the world's gizmo frame), as ViewCanvas primitives, with the hit zones of its
/// buttons. Written when the run changes (a steady HUD is not re-sent); empty (<see cref="DeviceId"/> 0, no primitives) while the seat looks with the naked eye. The client draws the canvas (1280 x 720) fitted uniformly into its view
/// and centred, hit-tests <see cref="Buttons"/> (hover locally) and answers with <see cref="ControlFrame.DevicePresses"/>. A run longer than 512 primitives is cut and the gateway logs it once.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.DeviceHud)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct DeviceHud
{
    /// <summary>The seat number (1 ..), the key (see <see cref="DeviceList.Seat"/>).</summary>
    [DdsKey] public int Seat;
    public int DeviceId;
    [DdsBound(512)] public List<GizmoPrimitive> Primitives;
    [DdsBound(32)] public List<HudButton> Buttons;
}

/// <summary>One point a laser beam reaches (DD-037), nearest first.</summary>
[DdsStruct]
public partial struct LaserPoint
{
    public Vec3d At;
    /// <summary>Metres from the emitter's origin to the point (the producer's <c>LaserSpotPoint.Range</c>); the beam's legs run origin to point 1 to point 2.</summary>
    public float RangeM;
    /// <summary>The spot's brightness 0..1 for each sensor (the producer's <c>LaserVisibility.Spot</c>): what a view through that sensor draws.</summary>
    public float SpotEye, SpotNight, SpotThermal;
}

/// <summary>
/// A laser that is on (DD-037), on the world partition, one instance per emitter, disposed when it goes off. The producer's own rule decides who sees it: <see cref="BeamEye"/>, <see cref="BeamNight"/>, <see cref="BeamThermal"/> (0..1)
/// are the beam's brightness at its origin for each sensor (<c>LaserVisibility.Beam</c> with the air's haze at the emitter) and the points carry the spot's; the client draws with the intensity of ITS view's sensor (the eye, or the bound
/// device's <see cref="DeviceView.Sensor"/>), so a designator's beam is invisible to the eye and faint in night vision. A client never holds the band table. The beam runs origin to <c>Points[0]</c> to <c>Points[1]</c> ...
/// (each leg fading <c>exp(-d / FadeLengthM)</c> along the distance travelled), or from the origin <see cref="MaxRangeM"/> along <see cref="Direction"/> when there is no point. An eye-safe rangefinder (band 1) is seen by no sensor and is not sent.
/// </summary>
[DpsRate(DpsRateClass.Continuous)]
[DdsTopic(DpsProtocol.Laser)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct Laser
{
    /// <summary>The emitting device's EntityId.</summary>
    [DdsKey] public int EmitterId;
    /// <summary>The beam's origin in the simulation frame.</summary>
    public Vec3d Origin;
    /// <summary>The unit direction of the beam.</summary>
    public Vec3f Direction;
    /// <summary>The producer's laser band: 0 visible (a visible beam is drawn in its own colour, any other white), 1 eye-safe rangefinder, 2 designator 1 064 nm, 3 near-infrared pointer.</summary>
    public byte Band;
    /// <summary>The spot was traced while the simulation is paused: it shows, but nothing acts on it.</summary>
    public bool Preview;
    public float BeamEye, BeamNight, BeamThermal;
    /// <summary>The length the beam fades over, metres (the air's visibility at the emitter); 0 = no fade.</summary>
    public float FadeLengthM;
    /// <summary>How far a beam with no point runs, metres (the producer's longest trace).</summary>
    public float MaxRangeM;
    [DdsBound(4)] public List<LaserPoint> Points;
}

#endregion

#region Thermal (DD-038)

/// <summary>One thermal class of the model's table (DD-038): the producer's per-class numbers. Ids follow the producer's order (asphalt 0 .. snow 12, painted metal 13 = a vehicle hull).</summary>
[DdsStruct]
[DdsManaged]
public partial struct ThermalClass
{
    public byte Id;
    /// <summary>"asphalt", "concrete", "brick", "metal", "glass", "wood", "soil-dry", "soil-wet", "sand", "grass", "dense-vegetation", "water", "snow", "painted-metal".</summary>
    [MaxLength(24)] public string Name;
    /// <summary>How much of the sun's heating the surface keeps (alpha).</summary>
    public float Absorption;
    /// <summary>The thermal inertia in hours: a first-order lag (tau).</summary>
    public float InertiaHours;
    /// <summary>Emissivity (epsilon).</summary>
    public float Emissivity;
    /// <summary>0..1: how hard evaporation holds the surface at the air temperature.</summary>
    public float Pin;
}

/// <summary>A material or a ground surface and the thermal class it is (DD-038): <see cref="ClassId"/> is a <see cref="ThermalClass.Id"/>.</summary>
[DdsStruct]
[DdsManaged]
public partial struct ThermalNameClass
{
    [MaxLength(32)] public string Name;
    public byte ClassId;
}

/// <summary>
/// The thermal model's parameters (DD-038, R-161), once per session: the model is a versioned CONTRACT (<see cref="ModelVersion"/>, e.g. "hrot-thermal/1": the formulas of the client guide's Thermal section) whose every number is data here, so
/// the client runs the producer's temperature model itself and nothing about temperatures streams. A client that does not know the version shows no thermal. Every name below is used by exactly one place of the formulas.
/// </summary>
[DpsRate(DpsRateClass.Fixed)]
[DdsTopic(DpsProtocol.ThermalModel)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct ThermalModel
{
    [MaxLength(32)] public string ModelVersion;

    // ---- the surface classes
    /// <summary>The sun's heating per W/m2 absorbed, K.</summary>
    public float SunGainKPerWm2;
    /// <summary>The clear-night radiative cooling, K.</summary>
    public float NightCoolK;
    /// <summary>The share of the radiative cooling that evaporation does NOT hold back (cooling x (1 - this x pin)).</summary>
    public float NightPinShare;
    /// <summary>The wind's damping of the departure from the air, per m/s.</summary>
    public float WindDamping;
    /// <summary>The factor on the departure in rain or snow.</summary>
    public float RainFactor;
    /// <summary>The air's diurnal amplitude: <c>AirAmplitudeMinK + AirAmplitudeClearExtraK x (1 - cover)</c>, K.</summary>
    public float AirAmplitudeMinK, AirAmplitudeClearExtraK;
    /// <summary>The solar hour the air is warmest.</summary>
    public float AirPeakHour;
    /// <summary>The night factor: <c>clamp(NightBase - sinElevation x NightPerSinElevation, 0, 1)</c> (the twilight clamp).</summary>
    public float NightBase, NightPerSinElevation;
    /// <summary>The cooling's inertia term: <c>CoolBase + CoolLagShare x a</c> with a the class's lag gain.</summary>
    public float CoolBase, CoolLagShare;
    /// <summary>Snow is at most this warm, degrees Celsius.</summary>
    public float SnowMaxC;
    /// <summary>The octas of a fully covered sky.</summary>
    public float MaxOctas;
    /// <summary>The cloud cut of the cover above: <c>1 - CloudCutDepth x (octasAbove / MaxOctas) ^ CloudCutExponent</c>.</summary>
    public float CloudCutDepth, CloudCutExponent;
    /// <summary>The sky's apparent temperature below the air: clear / overcast, K.</summary>
    public float SkyClearDropK, SkyOvercastDropK;

    // ---- units
    /// <summary>A person's clothing at rest, the rise at full source heat, an engine's hot-end rise, the barrel's rise at full heat (K), a fire's temperature and a body's at death (degrees Celsius).</summary>
    public float ClothingC, BodyRiseK, EngineRiseK, BarrelRiseK, FireC, CoreC;
    /// <summary>How fast a dead body's own heat fades, per second.</summary>
    public double CorpseCoolPerSecond;
    /// <summary>What a type that states none uses: the reference speed (m/s) and the warm-up and cool-down rates (per second).</summary>
    public float FallbackReferenceSpeed;
    public double FallbackWarmRate, FallbackCoolRate;
    /// <summary>Below this speed (m/s) a Running or Moving source reads at the type's reference speed.</summary>
    public float MoveOffSpeed;

    // ---- ground heat marks
    /// <summary>The engine time that warms the ground under a hull 1 - 1/e of the way, seconds.</summary>
    public double GroundWarmUpSeconds;
    /// <summary>A mark's cooling rate is <c>MarkRateNumerator / ColdAfter</c>, x (1 + <see cref="MarkWindRateShare"/> x wind m/s), x <see cref="MarkPrecipRateFactor"/> while it rains or snows.</summary>
    public double MarkRateNumerator, MarkWindRateShare, MarkPrecipRateFactor;
    /// <summary>How long after it is left a mark is cold, by power class: a car, a truck, any other (a tank, an aircraft, none).</summary>
    public double ColdAfterCarSeconds, ColdAfterTruckSeconds, ColdAfterDefaultSeconds;
    /// <summary>K above the ground a fully warm mark reads: a vehicle's stand, burned ground, a body's imprint; and the share of a stand's rise its cool part carries (its hot end carries all of it).</summary>
    public float StandMarkK, BurnedMarkK, ImprintMarkK, StandCoolShare;

    // ---- effects, K above the air
    public float CloudRiseK, DecalRiseK, SmokeRiseK, DustRiseK, FlareTrailRiseK, SootRiseK, UnownedBodyRiseK;

    /// <summary>The class table, in <see cref="ThermalClass.Id"/> order.</summary>
    [DdsBound(16)] public List<ThermalClass> Classes;
    /// <summary>The session's materials and the class each is (an unknown material is concrete).</summary>
    [DdsBound(64)] public List<ThermalNameClass> Materials;
    /// <summary>The ground surfaces ("ground", "open", "scrub", "forest", "water", "road") and the class each is.</summary>
    [DdsBound(16)] public List<ThermalNameClass> Surfaces;

    // ---- extensions of model v1 (T-090, appended: a client that does not know a bit ignores that part and keeps drawing the base model)
    /// <summary>The running gear's rise over the hull at full gear heat (K), and a living body's exposed skin at rest (degrees Celsius).</summary>
    public float GearRiseK, ExposedSkinC;
    /// <summary>Which extensions this producer sends the drivers for: bit 1 = running gear (<c>GearC</c>), bit 2 = exposed skin (<c>SkinC</c>); see the client guide's Thermal section.</summary>
    public uint Extensions;
}

/// <summary>
/// The sun's heating over one UTC day at one weather area (DD-038), once per simulation day and area and on a new epoch: the producer's <c>DayForcing</c> at a cloud cut of 1 (clear sky). A client scales
/// <see cref="MeanWm2"/>, <see cref="AmpWm2"/> and <see cref="DniWm2"/> by the cloud cut of the area's <c>Weather.CloudOctasAbove</c> and never samples the sun's daily path itself. Keyed like <see cref="Weather.Id"/>; disposed with it.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.ThermalForcing)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct ThermalForcing
{
    /// <summary>The weather area's id (<see cref="Weather.Id"/>).</summary>
    [DdsKey] public int Id;
    /// <summary>The UTC day this is for: <c>DateTime.Ticks / TicksPerDay</c> (days since 0001-01-01) of the day's UTC midnight.</summary>
    public int DayNumber;
    /// <summary>The point it was made for.</summary>
    public double LatitudeDeg, LongitudeDeg;
    /// <summary>The day's mean horizontal irradiance and the amplitude of its first harmonic, W/m2, at cloud cut 1.</summary>
    public float MeanWm2, AmpWm2;
    /// <summary>The solar hour (0..24) at which the first harmonic peaks.</summary>
    public float PeakSolarHour;
    /// <summary>Solar hour minus UTC hour at the point on this day, hours: solar hour = (UTC time of day in hours + this) mod 24.</summary>
    public float SolarOffsetHours;
    /// <summary>The clear-sky direct-beam irradiance, W/m2, at cloud cut 1 (1361 x 0.75).</summary>
    public float DniWm2;
}

/// <summary>The thermal parameters of one entity TYPE (DD-038), once per session for every type that has a thermal state; the model's own fallbacks apply where a value is 0.</summary>
[DpsRate(DpsRateClass.Fixed)]
[DdsTopic(DpsProtocol.ThermalType)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct ThermalType
{
    /// <summary>The entity type's id (<see cref="Entity.TypeId"/>).</summary>
    [DdsKey] public long TypeId;
    /// <summary>An engine (Off, Idle, Running, Dead; its hull at the painted-metal temperature, its hot end hotter) rather than a body (Standing, Moving).</summary>
    public bool HasPowerPlant;
    /// <summary>The warmed-through heat 0..1 idling or standing, and running at <see cref="ReferenceSpeed"/>.</summary>
    public float IdleHeat, RunningHeat;
    /// <summary>The warm-up and cool-down rates per second (0 = the model's fallback).</summary>
    public float WarmRatePerSecond, CoolRatePerSecond;
    /// <summary>The speed (m/s) at which the load is full (0 = the model's fallback).</summary>
    public float ReferenceSpeed;
    /// <summary>The end of the unit that carries the engine and exhaust.</summary>
    public HeatMarkEnd HotEnd;
    /// <summary>The size of the heat source (what a stand mark of it carries).</summary>
    public HeatPowerClass PowerClass;
}

/// <summary>One barrel's last burst (DD-038): the heat just after its last shot, when, and how fast it cools. The heat at any time is <c>clamp(HeatAtLastShot - CoolPerSecond x (t - LastShotAt), 0, 1)</c>; 0 before the shot or never fired (LastShotAt = -infinity).</summary>
[DdsStruct]
public partial struct HeatMount
{
    public float HeatAtLastShot;
    public double LastShotAt;
    public float CoolPerSecond;
}

/// <summary>
/// What an entity's heat depends on (DD-038), sent ONLY when it changes (never a temperature): the heat source's state and its two times, a dead body's time of death and the burst records of its barrels. The client computes the
/// heat in closed form from these, the type's <see cref="ThermalType"/>, its speed (<c>EntityState</c>) and its fire (<see cref="FireSpots"/>); a parked unit sends nothing for an hour. A burst of shots is one sample, sent when it
/// pauses. Disposed with the entity. Times are simulation seconds; -infinity = never.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.HeatDrivers)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct HeatDrivers
{
    [DdsKey] public int EntityId;
    public HeatSourceKind SourceState;
    /// <summary>When <see cref="SourceState"/> last changed, and when the unit last started or stopped moving.</summary>
    public double Since, MotionSince;
    /// <summary>A dead BODY's time of death; NaN = alive or an engine (an engine's Dead state carries its own <see cref="Since"/>).</summary>
    public double DiedAt;
    /// <summary>The barrel records: the unit's own mounts and the weapons it carries on stations (up to four; an unused slot has heat 0 and LastShotAt -infinity).</summary>
    public HeatMount Mount0, Mount1, Mount2, Mount3;
}

#endregion

#region Marksmanship (DD-039)

/// <summary>
/// The pop-up state of a target (DD-039), for every entity with the producer's <c>TargetMechanism</c>: whether it moves, whether it is UP, when it rose and which exposure it is, why it last went down and whether a strike brings it down. Sent
/// when it changes (a rise, a fall, a new exposure) and once for a client that joins; disposed with the entity or the world. The client animates the rise and the fall from <see cref="UpSince"/> / the change and draws a DOWN pop-up lowered:
/// the producer treats it as hidden, so rounds pass where it stood. Times are simulation seconds.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.TargetState)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
public partial struct TargetState
{
    [DdsKey] public int EntityId;
    public TargetKind Kind;
    public bool Up;
    /// <summary>When the current exposure rose.</summary>
    public double UpSince;
    /// <summary>The exposures begun so far.</summary>
    public uint Exposure;
    public TargetDownReason DownReason;
    public bool FallsWhenHit;
}

/// <summary>One hole in a target's face (DD-039), from the producer's per-shot record.</summary>
[DdsStruct]
[DdsManaged]
public partial struct TargetHole
{
    /// <summary>The hole's order on this target (1 ..) by <see cref="FiredAt"/>; counts every on-face hit of the target, so it keeps its number while the oldest holes drop out of the 64 sent.</summary>
    public int Seq;
    /// <summary>The strike on the face plane, millimetres from the face centre: x the shooter's right, y up (the producer's scoring frame, see the client guide).</summary>
    public float FaceXMm, FaceYMm;
    /// <summary>The network id of the man who controlled the round (0 = none known).</summary>
    public int ShooterId;
    /// <summary>The simulation time the round was fired.</summary>
    public double FiredAt;
    /// <summary>The scoring zone's name; empty = on the face in no zone.</summary>
    [MaxLength(24)] public string Zone;
    /// <summary>What the zone scored (a no-shoot zone scores against the shooter).</summary>
    public int Score;
}

/// <summary>
/// The holes in a target's scoring face (DD-039, R-164): the producer's on-face hit records of that target, the newest 64 in order, kept as STATE so a client that joins or restarts has every hole. Sent when a hole is added or removed and once for a
/// client that joins; disposed when the target has no holes or leaves. The client punches a decal at (<see cref="TargetHole.FaceXMm"/>, <see cref="TargetHole.FaceYMm"/>) on the face plane, attached to the target.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.TargetHoles)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct TargetHoles
{
    [DdsKey] public int TargetId;
    [DdsBound(64)] public List<TargetHole> Holes;
}

/// <summary>One mark on a body (DD-039): the part, the point inside the part's box, the face it entered by and what made it. T-099: the part is named by the struck body's kind (a person's, a vehicle's, a weapon system's, an aircraft's) and the point is also given in metres in the frame the part moves with.</summary>
[DdsStruct]
[DdsManaged]
public partial struct HitMarkEntry
{
    /// <summary>The mark's running sequence (the producer's), so a client keeps what it has already drawn.</summary>
    public int Seq;
    public BodyPart Part;
    /// <summary>The point INSIDE the part's unit box, -0.5 .. 0.5 on each axis, in the part's frame.</summary>
    public float X, Y, Z;
    /// <summary>The face of the part the round entered by (the producer's face number).</summary>
    public byte Face;
    public HitMarkKind Kind;
    /// <summary>T-099: the frame <see cref="BodyX"/> .. is in (Unknown for a man, whose marks follow his parts by <see cref="X"/>).</summary>
    public MarkFrame Frame;
    /// <summary>T-099: the point in METRES in <see cref="Frame"/>: put the hole there on your mesh in that frame (a turret's hole turns with the turret).</summary>
    public float BodyX, BodyY, BodyZ;
    /// <summary>T-100: the round's travel as a unit vector in <see cref="Frame"/> (0,0,0 = unknown, an older sender): start 0.5 m before the point against it, cast along it up to 1 m, put the hole where the ray meets the entity's own mesh; no hit = draw at the point.</summary>
    public float DirX, DirY, DirZ;
}

/// <summary>
/// The marks on a body (DD-039, R-164): the producer's ring of the last 24 marks (<c>HitMarks</c>), as state. <see cref="NextSeq"/> is the sequence the next mark gets. Sent when it changes and once for a client that joins; disposed with the
/// entity. The producer draws marks on persons only; the topic sends what it holds. The client puts blood, a hole or a stuck arrow on its own body part by the normalised point.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.HitMarks)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct HitMarks
{
    [DdsKey] public int EntityId;
    public int NextSeq;
    [DdsBound(24)] public List<HitMarkEntry> Marks;
}

#endregion

#region Doors (DD-041)

/// <summary>
/// The state of one door of the terrain's buildings (DD-041, R-169), keyed by the terrain's door key <c>&lt;terrain&gt;/&lt;building&gt;/&lt;doorId&gt;</c> (the key the client builds the door from). Sent ONLY for a door whose state differs from what the terrain
/// says it starts in, and once more when it returns to that start state; a client that joins gets every changed door. A door never sent is in its terrain's initial state. Never disposed while the world lives. <see cref="DoorStateKind.DoorStateKindOpen"/>
/// = the leaf swung open (the client picks the side and the angle), Locked = drawn as Closed, Destroyed = no leaf (a breach).
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.DoorState)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct DoorState
{
    [DdsKey, MaxLength(96)] public string Key;
    public DoorStateKind State;
    /// <summary>The simulation time the gateway saw the state change.</summary>
    public double SimTime;
}

/// <summary>
/// A SOLID building the simulation collapsed (DD-043, R-173): a garage, a shed, a hut - the buildings with no inside - flattened by a burst or a ram. Keyed by <see cref="Key"/> = <c>&lt;terrain&gt;/&lt;label&gt;</c>, the SAME key <see cref="BuildingDamage.Building"/> uses
/// (the building's terrain label, never its roof cap's): cut it out of its tile and put rubble of <see cref="RubbleHeight"/> metres there, dust from <see cref="CollapseBlast"/>. State: a client that joins gets every collapsed solid; the instance is DISPOSED when the
/// building stands again (a seek back before the collapse) - restore it - and at a new world epoch every instance ends.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.SolidCollapse)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct SolidCollapse
{
    [DdsKey, MaxLength(256)] public string Key;
    /// <summary>The simulation second the building collapsed at.</summary>
    public double CollapsedAt;
    public BreachCause CollapseCause;
    /// <summary>The blast point in world metres; all 0 = none (a ram).</summary>
    public Vec3d CollapseBlast;
    /// <summary>The height in metres of the rubble heap above the building's base (the simulation's own rule: the client does not compute it).</summary>
    public float RubbleHeight;
}

/// <summary>One tree of a ground cell the simulation felled (DD-042): its key, when it fell and the way its crown fell.</summary>
[DdsStruct]
[DdsManaged]
public partial struct FelledTree
{
    /// <summary>The trunk's centre in CENTIMETRES (the simulation's key; the terrain export places the same tree): match your tree instance whose trunk centre is within 0.25 m. A key with no tree near it is ignored.</summary>
    public int X, Y;
    /// <summary>The simulation second it fell at; meaningful only when <see cref="HasFall"/>.</summary>
    public double FelledAt;
    /// <summary>The direction the crown fell, radians, ENU, counter-clockwise from east (away from a burst, along a vehicle's travel); meaningful only when <see cref="HasFall"/>.</summary>
    public float FallYaw;
    /// <summary>False = the tree was already felled in a saved scenario that was loaded: no time and no direction are known - lay it down at once, any way.</summary>
    public bool HasFall;
}

/// <summary>
/// The trees the simulation felled in one 64 m ground cell (DD-042, R-174): a tank over them, a blade, a blast. State, written on the world partition when a cell's list changes; a client that joins gets every cell. The instance is
/// DISPOSED when the cell has none (a seek back before the felling): stand the trees up again. Replace the standing tree by a stump and lay the trunk along <see cref="FelledTree.FallYaw"/> (animated for a fresh <see cref="FelledTree.FelledAt"/>, at once otherwise).
/// Bound 128 per cell: the simulation keeps 16 per record and opens another record for a cell that overflows, so 8 records are carried; beyond that the later ones are cut and the gateway says so once per cell.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.FelledTrees)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct FelledTrees
{
    /// <summary>The cell, "&lt;cellX&gt;,&lt;cellY&gt;" (the simulation's own numbers: floor(x / 64), floor(y / 64)), as <see cref="GroundDamage.Cell"/>.</summary>
    [DdsKey, MaxLength(32)] public string Cell;
    [DdsBound(128)] public List<FelledTree> Trees;
}

#endregion

#region A scenario's own terrain (DD-036)

/// <summary>
/// One PART of the scenario's own terrain (DD-036, T-087, R-170), the world file's feature typed: a wall or fence line, a water / forest / scrub / open area, a bridge's slab or ramp, a house, a tree, a clutter
/// prism, or the removal of a BASE building - keyed by its stable <see cref="Label"/> (<c>&lt;entity guid&gt;/&lt;i&gt;</c>, the key a <see cref="BuildingDamage"/> breach names). X and Y are the simulation frame; Z is
/// absolute, or the height above the ground under that point when <see cref="GroundRelative"/> (a deck, DD-035). <see cref="WaterLevel"/> is the simulation's level (the lowest ground round the water's edge, a little below
/// the bank): draw the flat surface there; water never lowers the ground. Written once per world and again when the part changes; disposed when the part goes (an editor moved or deleted its feature). Sent: the
/// SCENARIO's parts and the parts of the base terrain's own placed features (a trench's boards, a roof, a net - R-175); never the base's houses or ground (the terrain export). A <c>Buried</c> part (T-104) is the volume of one storey that lies under the ground: <c>Points</c> the footprint ring at the floor,
/// <c>BaseZ</c> the floor, <c>Height</c> floor to ceiling - the ground is never dug for it: cut the drawn landscape where it lies inside the volume and draw the building's interior there. A line or ring longer than 256 points arrives as consecutive instances <c>&lt;label&gt;#k</c> (a line overlapping by one vertex): join them by the stem.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.TerrainPart)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct TerrainPart
{
    [DdsKey, MaxLength(96)] public string Label;
    public TerrainPartKind Kind;
    public bool GroundRelative;
    [DdsBound(256)] public List<Vec3d> Points;
    public float Height, Thickness, BaseZ;
    public int Floors;
    [MaxLength(32)] public string Material;
    [MaxLength(64)] public string Template;
    [MaxLength(96)] public string Structure;
    public float Density, Canopy, WaterLevel;
    [MaxLength(96)] public string Target;
}

/// <summary>
/// One tile of the ground the scenario RESHAPED (DD-036 P-5, P-9), as the simulation resolves it: <see cref="Heights"/> are the merged ground's heights (m) on the terrain's own grid, row by row from the south-west sample
/// (<see cref="Columns"/> x <see cref="Rows"/>, at most 64 x 64, <see cref="Cell"/> m apart starting at <see cref="OriginX"/>, <see cref="OriginY"/>); lay them over the base heights. <see cref="Soil"/> is how bare the
/// ground is at each sample, 0 (untouched) .. 255 (dug soil): a trench's or foxhole's footprint and spoil, a lowered area's cut, a crater's bowl and rim - blend the ground colour to soil by it (the simulation's own map does).
/// A crater of <see cref="GroundDamage"/> is ALWAYS dug soil (its bowl and rim), whether or not a patch covers it. Written once per world and again when the shape is edited; disposed when it goes.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.HeightPatch)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct HeightPatch
{
    [DdsKey, MaxLength(96)] public string PatchId;
    public double OriginX, OriginY;
    public float Cell;
    public int Columns, Rows;
    [DdsBound(4096)] public List<float> Heights;
    [DdsBound(4096)] public List<byte> Soil;
}

/// <summary>
/// One wall panel of a <see cref="BuildingPanels"/> building (DD-044): the wall between the plan points (<c>AX</c>, <c>AY</c>) and (<c>BX</c>, <c>BY</c>) in the simulation frame, from <c>Base</c> up to <c>Top</c> (absolute Z), <c>Thickness</c> thick,
/// of storey <c>Storey</c> (0 = lowest). <c>Material</c> is the producer's word (<c>log-earth</c>, <c>brick</c>, <c>timber</c> ...): the client picks the look. Its openings are the run <c>OpeningsFirst</c> .. +<c>OpeningsCount</c> of the sample's flat
/// <c>Openings</c> list, in the order of <see cref="BuildingDamage"/>'s wire: an opening's index within its run is <see cref="WindowDamage"/>'s <c>Opening</c>.
/// </summary>
[DdsStruct]
[DdsManaged]
public partial struct BuildingPanel
{
    public float AX, AY, BX, BY, Base, Top, Thickness;
    public int Storey;
    [MaxLength(32)] public string Material;
    public int OpeningsFirst, OpeningsCount;
    /// <summary>DD-046: in a vehicle's layout, this wall IS the vehicle's hull: the vehicle's own model draws it, a client must NOT (its openings still say where the vehicle's own are). False for a terrain building. Appended (T-110).</summary>
    public bool Merged;
}

/// <summary>
/// One opening of a <see cref="BuildingPanel"/> (DD-044): <c>At</c> metres along the panel from its A end, <c>Width</c> wide, from <c>Sill</c> up to <c>Head</c> (absolute Z); <c>Glazed</c> = a window with glass. <c>DoorKey</c> is the key of the
/// door's <see cref="DoorState"/> sample (empty for a window or a gap).
/// </summary>
[DdsStruct]
[DdsManaged]
public partial struct BuildingOpening
{
    public BuildingOpeningKind Kind;
    public float At, Width, Sill, Head;
    public bool Glazed;
    [MaxLength(96)] public string DoorKey;
    /// <summary>DD-046: -1 none. In a vehicle's layout, a door's index in the layout: <see cref="DoorKey"/> is then empty and the live door is the <see cref="DoorState"/> keyed <c>frame/&lt;vehicle EntityId&gt;/&lt;DoorIndex&gt;</c>. In a terrain building the simulation gives its own door number here: use <see cref="DoorKey"/> and ignore it. Appended (T-110).</summary>
    public int DoorIndex;
}

/// <summary>
/// One floor slab, stair or ramp a <see cref="BuildingPanels"/> building owns (DD-044): <c>Kind</c>; its corner points are the run <c>VerticesFirst</c> .. +<c>VerticesCount</c> of the sample's flat <c>Vertices</c> list (world frame), its triangles the run
/// <c>TrianglesFirst</c> .. +<c>TrianglesCount</c> of <c>Triangles</c> (three indices per triangle, each relative to the walkable's OWN vertex run, counter-clockwise from above).
/// </summary>
[DdsStruct]
public partial struct BuildingWalkable
{
    public BuildingWalkableKind Kind;
    public int VerticesFirst, VerticesCount, TrianglesFirst, TrianglesCount;
    /// <summary>DD-046: in a vehicle's layout, this floor or roof IS the vehicle's hull: the vehicle's own model draws it, a client must NOT (a man still stands on it). False for a terrain building. Appended (T-110).</summary>
    public bool Merged;
}

/// <summary>
/// A building the scenario placed, or the base terrain's placed features add (a house, a tunnel, a side dugout, an underground post, DD-044, T-105, R-177), as a client BUILDS it: its wall panels with their openings, and its floors and stairs, from the
/// simulation's own record. A client that has a sample for a <see cref="Label"/> builds the building from it and does NOT draw that label's <see cref="TerrainPart"/> <c>Building</c> block (the extruded footprint). The base terrain's own houses are never sent here
/// (the terrain export carries them). Keyed by <see cref="Key"/> (<c>&lt;terrain&gt;/&lt;label&gt;</c>, the key <see cref="BuildingDamage"/> and <see cref="WindowDamage"/> name); the panel's index in <see cref="Panels"/> (counting
/// <see cref="FirstPanel"/>) is <see cref="BuildingDamage"/>'s <c>Panel</c>. Written once per world and again when the building changes; disposed when it goes. A building with more panels, openings, walkables, vertices or triangle indices than the bounds arrives as
/// consecutive instances <c>&lt;Key&gt;#k</c>, each a whole run of consecutive panels (with their openings) and whole walkables (with their vertices and triangles): join them by the stem, in order of <see cref="FirstPanel"/>. A building that fits is one instance, key <c>Key</c>, <see cref="FirstPanel"/> 0.
/// </summary>
[DpsRate(DpsRateClass.Discrete)]
[DdsTopic(DpsProtocol.BuildingPanels)]
[DdsQos(Reliability = DdsReliability.Reliable, Durability = DdsDurability.TransientLocal, HistoryKind = DdsHistoryKind.KeepLast, HistoryDepth = 1)]
[DdsManaged]
public partial struct BuildingPanels
{
    [DdsKey, MaxLength(96)] public string Key;
    [MaxLength(96)] public string Label;
    /// <summary>The building template's name; empty for an inline template (a tunnel, a dugout): the panels are what count.</summary>
    [MaxLength(64)] public string Template;
    public float BaseZ;
    public int Storeys;
    /// <summary>The rank (the damage wire's panel number) of the first panel of <see cref="Panels"/>; 0 unless the building is cut into <c>#k</c> instances.</summary>
    public int FirstPanel;
    [DdsBound(256)] public List<BuildingPanel> Panels;
    [DdsBound(512)] public List<BuildingOpening> Openings;
    [DdsBound(64)] public List<BuildingWalkable> Walkables;
    [DdsBound(512)] public List<Vec3d> Vertices;
    [DdsBound(1024)] public List<int> Triangles;
    /// <summary>DD-045: the building's ladders (a template's ladder, a tunnel's shaft), on instance 0 only when the building is cut into <c>#k</c> instances.</summary>
    [DdsBound(16)] public List<BuildingLadder> Ladders;
}

/// <summary>
/// One ladder of a <see cref="BuildingPanels"/> (DD-045), the simulation's own record: it stands on the wall line at <see cref="Foot"/> (x, y; z = the floor it starts on), reaches <see cref="TopZ"/> (the floor or roof it
/// leads to), and the climber faces (<see cref="FacingX"/>, <see cref="FacingY"/>) - a unit direction on the ground plane, toward the wall. The climber's stand points are 0.6 m either side of the foot. A man on it carries a
/// <see cref="PersonState"/> crossing of kind Ladder.
/// </summary>
[DdsStruct]
public partial struct BuildingLadder
{
    public Vec3d Foot;
    public float TopZ;
    public float FacingX, FacingY;
}

#endregion


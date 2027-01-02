namespace SimNetGateway.Protocol.Hrot;

// The gateway <-> pack contract of DD-006 section 0 (R-091): the messages that the HROT DIS gateway pack (an ECS-level
// adapter inside the HROT editor, DD-007) exchanges with the vendored gateway over in-memory channels. Plain immutable
// values, BCL only. Units: local ENU metres (X east, Y north, Z up), HROT body quaternion (x, y, z, w) body-to-ENU with
// x forward, y left, z up, m/s, rad/s (angular velocity in ENU axes), degrees for the geodetic origin, HROT sim seconds.

/// <summary>Marker of every message of the contract.</summary>
public interface IHrotMessage
{
}

/// <summary>Marker of the messages that travel from the pack to the gateway.</summary>
public interface IHrotToGatewayMessage : IHrotMessage
{
}

/// <summary>Marker of the messages that travel from the gateway to the pack.</summary>
public interface IGatewayToHrotMessage : IHrotMessage
{
}

/// <summary>A 3-vector in local ENU axes (metres, m/s, rad/s).</summary>
public readonly record struct HrotVec3(double X, double Y, double Z)
{
    public static HrotVec3 Zero => default;
}

/// <summary>A unit quaternion (x, y, z, w); the default value is NOT a rotation, use <see cref="Identity"/>.</summary>
public readonly record struct HrotQuat(double X, double Y, double Z, double W)
{
    public static HrotQuat Identity => new(0.0, 0.0, 0.0, 1.0);
}

/// <summary>The state of the HROT cluster as the pack reports it (DD-007 section 6).</summary>
public enum ClusterPhase : byte
{
    Idle = 0,
    Edit = 1,
    Preview = 2,
    Live = 3,
    Replay = 4,
    Review = 5,
    Degraded = 6,
}

/// <summary>What the gateway asks the pack to do with HROT's time (only with <c>DisControlsHrot</c>).</summary>
public enum TimeRequestKind : byte
{
    Pause = 0,
    Resume = 1,
}

/// <summary>
/// A dead-reckoning snapshot: the state of a replica as the gateway last received it, valid at <see cref="StateTime"/>.
/// <see cref="DrAlgorithm"/> is the DIS algorithm number (1 static, 2 FPW, 3 RPW, 4 RVW, 5 FVW, 6 FPB, 7 RPB, 8 RVB, 9 FVB).
/// Position and <see cref="Rotation"/> are in the local ENU frame of the origin current when the message was built.
/// <see cref="Velocity"/> and <see cref="Acceleration"/> are ENU components for the world-axis algorithms (1 .. 5) and
/// body axes (DIS FRD, unchanged) for the body-axis ones (6 .. 9). <see cref="AngularVelocity"/> is in ENU axes.
/// </summary>
public readonly record struct HrotDrSnapshot(
    HrotVec3 Position,
    HrotVec3 Velocity,
    HrotVec3 Acceleration,
    HrotQuat Rotation,
    HrotVec3 AngularVelocity,
    int DrAlgorithm,
    double StateTime);

// ---- pack -> gateway ---------------------------------------------------------------------------------------------

/// <summary>
/// HROT's geo reference, protocol version 2 (DD-014): the frame of the local metres. <see cref="Frame"/> <see cref="FrameUtm"/> = UTM grid metres minus
/// (E0, N0, H0), x grid east, y grid north, z up; the origin is the latitude / longitude / altitude of local (0, 0, 0); the zone is the origin's
/// longitude band unless <see cref="UtmZoneOverride"/> is not 0, the hemisphere the latitude's sign unless an override zone is given (then
/// <see cref="UtmSouthOverride"/>). <see cref="FrameNone"/> = a local-only terrain: the local metres have no place on the Earth. <see cref="Generation"/>
/// grows with every different origin.
/// </summary>
public readonly record struct HrotOrigin(
    int ProtocolVersion,
    byte Frame,
    double LatitudeDeg,
    double LongitudeDeg,
    double AltitudeM,
    int UtmZoneOverride,
    bool UtmSouthOverride,
    int Generation) : IHrotToGatewayMessage
{
    /// <summary>The geo reference protocol version the gateway speaks.</summary>
    public const int CurrentProtocolVersion = 2;

    /// <summary>Frame 1: UTM.</summary>
    public const byte FrameUtm = 1;

    /// <summary>Frame 2: none (local-only).</summary>
    public const byte FrameNone = 2;

    /// <summary>A UTM frame at the given origin (zone override 0 = the origin's own zone).</summary>
    public static HrotOrigin Utm(double lat, double lon, double alt, int generation, int zoneOverride = 0, bool southOverride = false) =>
        new(CurrentProtocolVersion, FrameUtm, lat, lon, alt, zoneOverride, southOverride, generation);

    /// <summary>A local-only terrain: no frame.</summary>
    public static HrotOrigin None(int generation) =>
        new(CurrentProtocolVersion, FrameNone, 0.0, 0.0, 0.0, 0, false, generation);
}

/// <summary>The cluster state and the clock: <see cref="Advancing"/> says whether sim time runs.</summary>
public readonly record struct HrotSession(ClusterPhase Phase, bool Advancing, double TimeScale, double SimTime) : IHrotToGatewayMessage;

/// <summary>
/// The terrain resident in the HROT world (T-048): its name and the content hashes of the base terrain and of the overlay merged into it (all empty = none). Sent when any of them
/// changes and again at a world boundary, so a client can pick its terrain bundle.
/// </summary>
public readonly record struct HrotTerrain(string Name, string BaseHash, string OverlayHash) : IHrotToGatewayMessage;

/// <summary>
/// An anchor of the simulation clock (DD-022 3b), a copy of HROT's time-mode switch (the master's anchor): <paramref name="Stepped"/> false = Continuous, true = Deterministic
/// (paused, or stepped). <paramref name="AnchorWallTicks"/> is the station's wall tick (100 ns since 0001-01-01 UTC) the anchor's <paramref name="AnchorSimTime"/> belongs to;
/// the simulation time while Continuous is <c>AnchorSimTime + (wall - AnchorWallTicks) / 10^7 x TimeScale</c>. <paramref name="TimelineEpoch"/> grows at every discontinuity.
/// Also sent when the scale of a running clock changes (HROT announces none then): the host re-anchors at that frame.
/// </summary>
public readonly record struct HrotClockAnchor(bool Stepped, long AnchorWallTicks, double AnchorSimTime, float TimeScale, float FixedDelta, long TimelineEpoch) : IHrotToGatewayMessage;

/// <summary>One simulation step of a stepped clock (HROT's advance-frame order, DD-022 3c): <paramref name="StepSeq"/> is its frame id, <paramref name="TargetSimTime"/> the time it reaches.</summary>
public readonly record struct HrotStep(long StepSeq, float FixedDelta, double TargetSimTime, float TimeScale, long TimelineEpoch) : IHrotToGatewayMessage;

/// <summary>
/// DD-022 3i (T-093): the node's timeline epoch grew in this frame (a seek landed, a snap, a jump), read AFTER the frame's world gather. <paramref name="SimTime"/> is the world's sim time of
/// that gather (<c>SimClock.TotalTime</c>), not an anchor's time (a review's two differ). A render job on the dps side turns it into a jump step.
/// </summary>
public readonly record struct HrotJump(long TimelineEpoch, double SimTime, float TimeScale) : IHrotToGatewayMessage;

/// <summary>
/// A full snapshot of a HROT entity. <see cref="DisType"/> is the DIS entity type packed in 64 bits (kind 8, domain 8,
/// country 16, category 8, subcategory 8, specific 8, extra 8 bits, kind in the top byte), 0 = none. <see cref="Force"/>
/// uses the DIS numbering (0 other, 1 friendly, 2 opposing, 3 neutral). <see cref="CommanderId"/> 0 = none.
/// The last four fields describe a life form (DD-015): <see cref="AimPoint"/> is in local metres, the frame of <see cref="Position"/>, and means something only when
/// <see cref="Weapon"/> is <see cref="HrotWeaponPosture.Aimed"/>.
/// <see cref="Bank"/> is a two-wheeler's lean into a turn in radians about its forward axis (positive = the top toward the right, a left turn negative; 0 for everything else, DD-018 3.5b).
/// <see cref="AimTargetId"/> (DD-020 3.2) is the network id of the entity a man aims at (0 = a point aim or not aiming); <see cref="AimPoint"/> is then the target's chest at the time of sending, a fallback.
/// A change of the aim point alone re-sends the state only for a point aim.
/// </summary>
public readonly record struct HrotEntityState(
    int Id,
    long TkbType,
    long DisType,
    string Marking,
    int Force,
    int CommanderId,
    HrotVec3 Position,
    HrotQuat Rotation,
    HrotVec3 Velocity,
    HrotVec3 AngularVelocity,
    double HealthCurrent,
    double HealthMax,
    double SimTime,
    HrotStance Stance = default,
    HrotWeaponPosture Weapon = default,
    HrotVec3 AimPoint = default,
    HrotInjury Injury = default,
    double Bank = 0.0,
    int AimTargetId = 0) : IHrotToGatewayMessage;

/// <summary>The stance of a life form; <see cref="Unknown"/> for anything that has none (a vehicle).</summary>
public enum HrotStance : byte
{
    Unknown = 0,
    Standing = 1,
    Crouched = 2,
    Prone = 3,
}

/// <summary>What a life form does with the weapon it holds; <see cref="None"/> = no weapon in hand or not a life form.</summary>
public enum HrotWeaponPosture : byte
{
    None = 0,
    AtEase = 1,
    Ready = 2,
    Aimed = 3,
}

/// <summary>The injury state of a life form (Ok for anything else).</summary>
public enum HrotInjury : byte
{
    Ok = 0,
    Wounded = 1,
    Incapacitated = 2,
    Dead = 3,
}

public readonly record struct HrotEntityRemoved(int Id) : IHrotToGatewayMessage;

/// <summary>The pose of one turret (articulated part) of an entity, radians (stage H4).</summary>
public readonly record struct HrotTurretPose(int Id, int PartId, double Azimuth, double Elevation) : IHrotToGatewayMessage;

/// <summary>
/// <see cref="TargetId"/> 0 = none. <see cref="Origin"/> and <see cref="Velocity"/> are ENU. <see cref="WeaponCategory"/> is HROT's weapon category of the shooter's
/// mount ("" = not known), written by the host from the enumeration. <see cref="BurstId"/> is the planned burst the round belongs to (DD-027; 0 = none: a single shot or a player's round),
/// <see cref="BurstRounds"/> its planned rounds and <see cref="BurstIndex"/> this round's place, 0-BASED (HROT stamps it 1-based; the host shifts it).
/// </summary>
public readonly record struct HrotFire(
    int ShooterId,
    int TargetId,
    long MunitionTkb,
    long MunitionDisType,
    HrotVec3 Origin,
    HrotVec3 Velocity,
    int Quantity,
    HrotWeaponCategory WeaponCategory = HrotWeaponCategory.Unknown,
    uint BurstId = 0,
    byte BurstRounds = 0,
    byte BurstIndex = 0) : IHrotToGatewayMessage;

/// <summary><see cref="TargetId"/> 0 = ground. <see cref="Location"/> and <see cref="Velocity"/> are ENU.</summary>
public readonly record struct HrotDetonation(
    int ShooterId,
    int TargetId,
    long MunitionTkb,
    long MunitionDisType,
    HrotVec3 Location,
    HrotVec3 Velocity) : IHrotToGatewayMessage;

// ---- gateway -> pack ---------------------------------------------------------------------------------------------

/// <summary>
/// A DIS entity as a HROT replica (create or update by <see cref="Id"/>, a HROT entity id the gateway allocated):
/// sent only when a new DIS state arrived. <see cref="HealthCurrent"/> and <see cref="HealthMax"/> follow the DIS
/// damage state; <see cref="Deactivated"/> says the entity announced that it is leaving.
/// </summary>
public readonly record struct ReplicaState(
    int Id,
    long TkbType,
    long DisType,
    string Marking,
    int Force,
    HrotDrSnapshot State,
    double HealthCurrent,
    double HealthMax,
    bool Deactivated) : IGatewayToHrotMessage;

public readonly record struct ReplicaRemoved(int Id) : IGatewayToHrotMessage;

/// <summary>A DIS Fire as HROT effects; <see cref="TargetIsHrot"/> says that <see cref="TargetId"/> is an entity simulated by HROT.</summary>
public readonly record struct InjectFire(
    int ShooterId,
    int TargetId,
    long MunitionTkb,
    long MunitionDisType,
    HrotVec3 Origin,
    HrotVec3 Velocity,
    int Quantity,
    bool TargetIsHrot) : IGatewayToHrotMessage;

/// <summary>A DIS Detonation; with <see cref="TargetIsHrot"/> HROT computes the damage itself (DD-007 section 3 item 7).</summary>
public readonly record struct InjectDetonation(
    int ShooterId,
    int TargetId,
    long MunitionTkb,
    long MunitionDisType,
    HrotVec3 Location,
    HrotVec3 Velocity,
    bool TargetIsHrot) : IGatewayToHrotMessage;

/// <summary>Pause or resume HROT's time; sent only when the configuration says that DIS controls HROT.</summary>
public readonly record struct TimeRequest(TimeRequestKind Kind) : IGatewayToHrotMessage;

/// <summary>
/// The groups of an entity's state that are owned as a unit (descriptors, DD-012 section 4a): they can be owned by a source other
/// than the HROT side, see <see cref="HrotDescriptorOwnership"/>.
/// </summary>
[Flags]
public enum HrotDescriptor
{
    /// <summary>No group (all local).</summary>
    None = 0,

    /// <summary>Position, orientation, velocities, acceleration, dead-reckoning algorithm, state time.</summary>
    Spatial = 1,

    /// <summary>Marking and force.</summary>
    Info = 2,

    /// <summary>Damage state and health.</summary>
    Damage = 4,

    /// <summary>Articulated parts (turret poses).</summary>
    Articulation = 8,
}

/// <summary>
/// The whole set of groups of a HROT entity that is currently owned outside HROT (absolute and idempotent; <see cref="HrotDescriptor.None"/>
/// = all local), sent whenever the set changes. HROT stops writing the groups in the set and adopts <see cref="ExternalState"/> for them.
/// </summary>
public readonly record struct HrotDescriptorOwnership(int Id, HrotDescriptor External) : IGatewayToHrotMessage;

/// <summary>
/// The values of the externally owned groups of a HROT entity, sent when a writer other than HROT changes one of them. Only the fields of the
/// groups named in <see cref="Descriptors"/> are meaningful (<see cref="State"/> for Spatial, <see cref="Marking"/> and <see cref="Force"/>
/// for Info, the health pair for Damage); the others are default.
/// </summary>
public readonly record struct ExternalState(
    int Id,
    HrotDescriptor Descriptors,
    HrotDrSnapshot State,
    string Marking,
    int Force,
    double HealthCurrent,
    double HealthMax) : IGatewayToHrotMessage;

/// <summary>
/// DD-032 (T-077): what carries a non-person entity - the network id of the carrier, the seat index in its seat list (<c>IsEmbarkedTag.Seat</c>) and whether that seat is a stowed one (on the
/// back or the hip, not in the hands). <paramref name="CarrierId"/> 0 = the entity is not carried any more (dropped, concealed or gone): the side disposes it.
/// </summary>
public readonly record struct HrotCarried(int Id, int CarrierId, byte Seat, bool Stowed) : IHrotToGatewayMessage;

/// <summary>
/// DD-031 (T-076): what a held weapon LOOKS like, HROT's drawing vocabulary (<c>Hrot.UI.Common.Map3D.HeldLook</c>, finer than the observer's item look), in HROT's order. The producer
/// fills it by member name, never by number.
/// </summary>
public enum HrotHeldLook : byte
{
    Rifle = 0, Pistol, MachineGun, ScopedRifle, Rpg, MissileTube, Manpads, Mortar, Bow, Crossbow,
}

/// <summary>DD-031 (T-076): what a held weapon's colour must tell the truth about (HROT's <c>HeldMarking</c>): none, a toy that fires nothing, a less-lethal launcher.</summary>
public enum HrotHeldMarking : byte
{
    None = 0, Toy, LessLethal,
}

/// <summary>What a person holds in his hand (<see cref="HrotHeldItem.None"/> = his own weapon is not singled out, or not a life form).</summary>
public enum HrotHeldItem : byte
{
    None = 0,
    Weapon = 1,
    Throwable = 2,
    Phone = 3,
    Binoculars = 4,
    Bag = 5,
}

/// <summary>A person's gesture; the values are HROT's gesture kinds (0 = none).</summary>
public enum HrotGesture : byte
{
    None = 0,
    HandsUp = 1,
    FistRaised = 2,
    HoldSign = 3,
    Waving = 4,
    Throwing = 5,
    Warning = 6,
    IdleSmoking = 7,
    IdleShiftWeight = 8,
    IdleStretch = 9,
    IdleLookAbout = 10,
    PanicRun = 11,
    Treating = 12,
    PhoneCall = 13,
    Cuffed = 14,
    Talking = 15,
    Pointing = 16,
    Yelling = 17,
    Sitting = 18,
    SittingTalking = 19,
}

/// <summary>The interaction a person is performing (HROT's interaction channel); <see cref="None"/> = no action.</summary>
public enum HrotAction : byte
{
    None = 0,
    Embark = 1,
    Disembark = 2,
    OpenDoor = 3,
    CloseDoor = 4,
    LockDoor = 5,
    UnlockDoor = 6,
    BreachDoor = 7,
    PickUpCasualty = 8,
    PutDownCasualty = 9,
    PickUpRound = 10,
    Eject = 11,
}

public enum HrotActionState : byte
{
    None = 0,
    Running = 1,
    Success = 2,
    Failure = 3,
}

public enum HrotSeatRole : byte
{
    None = 0,
    Driver = 1,
    Gunner = 2,
    Commander = 3,
    Passenger = 4,
    Station = 5,
}

/// <summary>How a person is held aboard: seated in a vehicle, or carried / dragged / on a stretcher by a person.</summary>
public enum HrotCarryMode : byte
{
    None = 0,
    Seated = 1,
    Carried = 2,
    Dragged = 3,
    Stretcher = 4,
}

/// <summary>How a person is held or what he carries, by HROT's carriage rule (DD-018 3.5c). None = free, or seated (see the seat fields).</summary>
public enum HrotCarryRole : byte
{
    None = 0,
    /// <summary>On a carrier's shoulders.</summary>
    Carried,
    /// <summary>Dragged on his back behind a carrier.</summary>
    Dragged,
    /// <summary>On a stretcher two men carry.</summary>
    OnStretcher,
    /// <summary>Carrying a casualty on his shoulders.</summary>
    Carrying,
    /// <summary>Dragging a casualty.</summary>
    Dragging,
    /// <summary>At a stretcher's front handles.</summary>
    StretcherFront,
    /// <summary>At a stretcher's rear handles.</summary>
    StretcherRear,
    /// <summary>Carrying a two-man weapon at its front.</summary>
    TeamLoadFront,
    /// <summary>Carrying a two-man weapon at its rear.</summary>
    TeamLoadRear,
}

/// <summary>DD-047: how a man comes down, HROT's <c>DescentKind</c> by name and number. Mirrors the contract's <c>DescentKind</c>.</summary>
public enum HrotDescentKind : byte { None = 0, FastRope, StaticLine, FreeFall, Ejection, CargoDrop }

/// <summary>DD-047: the phase of a descent (the animation key), HROT's <c>DescentPhase</c> by name and number. Mirrors the contract's <c>DescentPhase</c>.</summary>
public enum HrotDescentPhase : byte { Exit = 0, Grip, Slide, Brake, FreeFalling, Deploying, Canopy, Flare, Landing, Landed, Falling }

/// <summary>DD-047: the canopy a jumper flies, HROT's <c>CanopyKind</c> by name and number. Mirrors the contract's <c>CanopyKind</c>.</summary>
public enum HrotCanopyKind : byte { NoCanopy = 0, Round, RamAir }

/// <summary>DD-045: what a man is crossing, HROT's <c>TraversalKind</c> by name and order (Walk = no crossing). Mirrors the contract's <c>TraversalKind</c>.</summary>
public enum HrotTraversalKind : byte
{
    Walk = 0,
    Jump,
    Climb,
    Door,
    Fly,
    Ladder,
    Vault,
    Lift,
    /// <summary>DD-045 section 10: over a boat's side into the water (crouched).</summary>
    OverSide,
    /// <summary>DD-053: in through a vehicle's door, from the door point on the ground to the seat.</summary>
    EnterVehicle,
    /// <summary>DD-053: out through the door, from the seat to the door point.</summary>
    ExitVehicle,
}

/// <summary>DD-053: the vehicle's own side of the door a man crosses through (HROT's sign: 1 left, -1 right). Mirrors the contract's <c>VehicleSide</c>.</summary>
public enum HrotVehicleSide : byte
{
    None = 0,
    Left,
    Right,
}

/// <summary>
/// The semantic state of a person's body beyond <see cref="HrotEntityState"/> (DD-017 3.5), sent for life forms when any field changes. Ids are HROT network
/// ids (0 = none). <see cref="LookTarget"/> is a local ENU point, <see cref="HeadYaw"/> radians, + to his left. <see cref="StanceProgress"/> is 0..1 (1 when
/// the stance is settled). <see cref="ActionStartedAt"/> is the simulation time the gateway first saw the action running (0 = no action).
/// <see cref="Burning"/> is HROT's person-on-fire reading, <see cref="Fear"/> and <see cref="Anger"/> are quarters 0..4 and <see cref="CivilianMode"/> HROT's
/// civilian mode ("" or "None" = none), all from the person's demeanour (DD-018 3.4, 3.5).
/// DD-018 3.5c: <see cref="SeatIndex"/> is the seat slot of a man seated in a vehicle (<see cref="NoSeat"/> = none), <see cref="SeatExposed"/> whether he rides in the open,
/// <see cref="SeatPose"/> HROT's seat pose from the TKB seat (Unknown = none). <see cref="CarryRole"/> classifies the man by HROT's carriage rule;
/// <see cref="CarryOther"/> is the network id of his holder (a man held by a person or seated in a vehicle) or of what he carries (the casualty or the load; 0 = none);
/// DD-020 9 Round 6: <see cref="StanceChangedAt"/> is the sim time HROT's muscle began the current blend (StanceStatus.TransitionStartedAt), <see cref="StanceSeconds"/> its duration (TransitionSeconds) and <see cref="StanceFrom"/> the stance it leaves (Unknown = not stated, no blend run); <see cref="StanceProgress"/> is 0 once a
/// transition began and 1 when settled (never streamed in between). <see cref="LookTargetId"/> is the network id of the entity he looks at (0 = a point look or none); a look is reported only while his head is turned off
/// his body, <see cref="HeadYaw"/> and <see cref="LookTarget"/> are the values at the time of sending (a change of either alone sends nothing).
/// <see cref="Partner"/> the other man of a pair carrying one load (0 = none).
/// DD-045: a man ON a crossing (HROT's LinkTraversal: a climb over a trench edge, a ladder): <see cref="LinkKind"/> (Walk = none), <see cref="LinkFrom"/> and <see cref="LinkTo"/> its ends (local ENU),
/// <see cref="LinkStart"/> the sim time it began (now - Elapsed, the definition HROT's own wire uses), <see cref="LinkDuration"/> its length in seconds. Sent at the start, on a change of kind, ends or duration, and at the end (Walk, zeros) - never as it progresses.
/// </summary>
public readonly record struct HrotPersonDetail(
    int Id, HrotStance TargetStance, float StanceProgress, HrotHeldItem HeldItem, byte ActiveMount, HrotVec3 LookTarget, bool HasLookTarget, float HeadYaw,
    HrotGesture Gesture, HrotAction Action, int ActionTarget, HrotActionState ActionState, double ActionStartedAt, int SeatVehicle, HrotSeatRole SeatRole,
    HrotCarryMode Carry, bool Burning = false, byte Fear = 0, byte Anger = 0, HrotCivilianMode CivilianMode = HrotCivilianMode.Unknown, byte SeatIndex = HrotPersonDetail.NoSeat, bool SeatExposed = false,
    HrotSeatPose SeatPose = HrotSeatPose.Unknown, HrotCarryRole CarryRole = HrotCarryRole.None, int CarryOther = 0, int Partner = 0, double StanceChangedAt = 0.0, float StanceSeconds = 0f,
    int LookTargetId = 0, HrotStance StanceFrom = HrotStance.Unknown, HrotHeldLook HeldLook = HrotHeldLook.Rifle, HrotHeldLook SlungLook = HrotHeldLook.Rifle,
    HrotHeldMarking HeldMarking = HrotHeldMarking.None, HrotTraversalKind LinkKind = HrotTraversalKind.Walk, HrotVec3 LinkFrom = default, HrotVec3 LinkTo = default,
    double LinkStart = 0.0, float LinkDuration = 0f, bool Swimming = false, int AboardVehicle = 0, HrotVec3 AboardLocal = default, float AboardYaw = 0f,
    HrotDescentKind DescentKind = HrotDescentKind.None, HrotDescentPhase DescentPhase = HrotDescentPhase.Exit, HrotCanopyKind Canopy = HrotCanopyKind.NoCanopy, double DescentPhaseStart = 0.0, int DescentAnchor = 0, byte DescentAnchorIndex = 0,
    float CanopyOpenSeconds = 0f, double KnockedDownUntil = 0.0, double StunnedUntil = 0.0, double IrritatedUntil = 0.0,
    byte LinkOpeningId = HrotPersonDetail.NoOpening, HrotVehicleSide LinkSide = HrotVehicleSide.None, int LinkVehicleId = 0, int TalkPartnerId = 0) : IHrotToGatewayMessage
{
    /// <summary><see cref="LinkOpeningId"/> of a person who is not crossing through a door (DD-053).</summary>
    public const byte NoOpening = 255;

    /// <summary><see cref="SeatIndex"/> of a person who is not in a vehicle seat.</summary>
    public const byte NoSeat = 255;
}

/// <summary>
/// One visual effect derived by HROT's look rules (muzzle flash, explosion, ground mark, backblast, ...). <paramref name="Kind"/>, <paramref name="SizeClass"/> and
/// <paramref name="Surface"/> are the NAMES of HROT's own enumerations (effect kind, calibre class, effect surface), written by the host from the enumeration, so a
/// side never decodes HROT's numbers (a value HROT appends or reorders cannot be silently mislabelled; a side maps the names it knows and treats any other as unknown).
/// <paramref name="MunitionDis"/> is the munition's packed DIS entity type (0 = none), <paramref name="EffectType"/> the
/// effect's template type. <paramref name="AnchorEntity"/> is the network id of the entity the effect hangs on (the shooter for a muzzle flash; 0 = placed at
/// <paramref name="At"/>), <paramref name="AnchorMount"/> the weapon mount that fired. <paramref name="StartedAt"/> is the simulation time the effect began (HROT's
/// <c>EffectSpec.StartedAt</c>; 0 = not stated). Local ENU metres, seconds.
/// </summary>
public readonly record struct HrotEffect(
    HrotEffectKind Kind, HrotEffectSize SizeClass, HrotEffectSurface Surface, ulong MunitionDis, long EffectType, HrotVec3 At, HrotQuat Rotation, int AnchorEntity, byte AnchorMount, float Lifetime,
    float Size, double StartedAt = 0.0) : IHrotToGatewayMessage;

/// <summary>
/// A person's resolved outfit from HROT's look library, sent once per person and again when it changes. Colours are 0xRRGGBBAA; the kinds are the names of HROT's own outfit
/// enumerations (hair style, legwear, camouflage, top, head, over, extra, beard), written by the host from the enumeration, so the gateway copies no vocabulary. <paramref name="Side"/> is the DIS force (1 friendly, 2 opposing, 3 neutral);
/// <paramref name="Seed"/> is the value the outfit was drawn from (the network id).
/// </summary>
public readonly record struct HrotPersonAppearance(
    int Id, long Seed, byte Side,
    uint Top, uint Sleeve, uint Bottom, uint Shin, uint Skin, uint Hair, uint Tie, uint HeadCloth, uint OverColour, uint ExtraColour,
    string HairStyle, string Legwear, string Camo, string TopKind, string HeadKind, string OverKind, string ExtraKind, string Beard,
    bool Suit, bool Child, bool Soldier, bool Police, bool Riot, bool Woman, bool Dressed, bool FacePaint,
    float EyeSpacing, float MouthHalfWidth, float BrowHalfHeight, uint EyeColour, uint Lips) : IHrotToGatewayMessage;

/// <summary>
/// How a vehicle looks (HROT's vehicle look), sent when it changes. <paramref name="Destruction"/> is HROT's destruction kind (its "none" value while
/// the vehicle is not destroyed), written by the host from the enumeration; <paramref name="Parts"/> lists the
/// parts that are not intact (part id, 1 damaged / 2 destroyed; an absent part is intact); <paramref name="Openings"/> every opening of the vehicle's type (opening id,
/// progress 0 closed .. 1 open, in steps of 1/50); <paramref name="Lights"/> the effective light mask (brake lights included). A part's burning needs the part's
/// centre, which only a renderer knows, so burning is the vehicle's.
/// <paramref name="RotorSpeed"/> is HROT's rotor / engine level 0..1 (sent on a change of 0.05 and on reaching 0 or 1); <paramref name="CrewExposed"/> lists the ids of the
/// openings a crewman's head is out of (null = none). <paramref name="FlailActive"/> is a mine clearer's flail turning (HROT's terrain mine-clearing state, DD-018 3.5c).
/// T-079: <paramref name="Airborne"/> is HROT's own flight state (<c>Hrot.Look.Airborne.Of</c>: a flyer airborne - a dragon, a helicopter - false on the ground or for a ground vehicle).
/// T-083 (DD-035): <paramref name="BridgeLayer"/> is HROT's <c>BridgeLayerLook.Of</c> (NoSpan for every vehicle that is no bridge engineer).
/// DD-020 3.2: <paramref name="RotorTarget"/>, <paramref name="RotorFrom"/>, <paramref name="RotorChangedAt"/> and <paramref name="RotorSpoolSeconds"/> are HROT's spool rule as data (the speed it moves to, the speed at the change, the sim time of the change and seconds per full scale),
/// <paramref name="OpeningMotions"/> the same per opening; a new message is sent when one of them changes, not as the value moves (<paramref name="RotorSpeed"/> and the progress are the values at the time of sending).
/// </summary>
public readonly record struct HrotVehicleLook(
    int Id, HrotKillKind Destruction, bool TurretThrown, bool Burning, bool Smoking, uint Lights, IReadOnlyList<(byte Part, byte State)> Parts,
    IReadOnlyList<(byte Opening, float Progress)> Openings, float RotorSpeed = 0f, IReadOnlyList<byte>? CrewExposed = null, bool FlailActive = false,
    float RotorTarget = 0f, float RotorFrom = 0f, double RotorChangedAt = 0.0, float RotorSpoolSeconds = 0f, IReadOnlyList<HrotOpeningMotion>? OpeningMotions = null,
    bool Airborne = false, HrotBridgeLayer BridgeLayer = HrotBridgeLayer.NoSpan, string Layout = "", bool RopesOut = false, float RopeLength = 0f, IReadOnlyList<HrotVec3>? RopeAnchors = null,
    bool DisplaySmokeOn = false, uint DisplaySmokeRgba = 0u, double DisplaySmokeSince = 0.0,
    HrotDescentKind DescentKind = HrotDescentKind.None, HrotDescentPhase DescentPhase = HrotDescentPhase.Exit, double DescentPhaseStart = 0.0, float CanopyOpenSeconds = 0f,
    bool CargoRigged = false, byte CargoFailedCanopies = 0, float CargoDeRig01 = 0f, bool CargoTouchedDown = false, bool EmergencyBeacon = false, bool Siren = false, float SearchAz = 0f, float SearchEl = 0f) : IHrotToGatewayMessage;

/// <summary>One opening's timed motion (DD-020 3.2): it moves at a constant rate to <paramref name="Target"/> (1 open, 0 closed) from the other end, starting at sim time <paramref name="ChangedAt"/> and taking <paramref name="Seconds"/> for the whole way (0 = instant).</summary>
public readonly record struct HrotOpeningMotion(byte Opening, float Target, double ChangedAt, float Seconds);

// ---- DPS round 2 (DD-018): rounds, munition looks, flames, fire spots, ground marks -----------------------------------

/// <summary>
/// A round with a look (HROT's lightweight round: tracer, shell, rocket, missile, grenade, bomb), beside its <see cref="HrotEntityState"/>. Sent on creation and when
/// <see cref="Lying"/> or <see cref="Stopped"/> changes. <see cref="ShooterId"/> 0 = unknown. <see cref="Muzzle"/> is the launch point (the round's own position when
/// this node does not know it). <see cref="FuzeLeftS"/> is negative without a time fuze. <see cref="LaunchedAt"/> is the sim time the round was fired (first seen for a round
/// with no ballistic record, a replicated copy), <see cref="BurnSeconds"/> the missile motor's burn from the TKB (0 = no data). Removed with the entity (<see cref="HrotEntityRemoved"/>).
/// </summary>
public readonly record struct HrotRound(
    int Id, long MunitionTkb, int ShooterId, HrotVec3 Muzzle, bool Lying, float FuzeLeftS, bool Stopped, double LaunchedAt = 0.0, float BurnSeconds = 0f) : IHrotToGatewayMessage;

/// <summary>
/// How a munition type's round looks (HROT's resolved munition look, the built-in looks included), sent once per munition type per runtime. <paramref name="Shape"/> is
/// HROT's munition shape; colours are 0xRRGGBBAA.
/// </summary>
public readonly record struct HrotMunitionLook(
    long MunitionTkb, HrotMunitionShape Shape, float Length, float Diameter, uint Colour, bool SmokeTrail, bool Tracer, uint TracerColour, bool Sticks, bool Bolt) : IHrotToGatewayMessage;

/// <summary>A lit flame jet of mount <see cref="Mount"/> of entity <see cref="Id"/>; sent when it lights and when it changes while lit. <see cref="TargetId"/> 0 = the aim point only.</summary>
public readonly record struct HrotFlameJet(
    int Id, int Mount, HrotVec3 AimPoint, int TargetId, float RangeM, float HalfAngleRad, float Intensity, double BurstStartedAt, float BurnSeconds) : IHrotToGatewayMessage;

/// <summary>The jet of mount <see cref="Mount"/> of entity <see cref="Id"/> went out.</summary>
public readonly record struct HrotFlameJetRemoved(int Id, int Mount) : IHrotToGatewayMessage;

/// <summary>DD-050: what a stream throws, HROT's <c>FlameJets.StreamKind</c> by name and number. Mirrors the contract's <c>StreamKind</c>.</summary>
public enum HrotStreamKind : byte { Flame = 0, Water }

/// <summary>DD-050: where a stream came down, HROT's <c>StreamLanding</c> by name and number. Mirrors the contract's <c>StreamLanding</c>.</summary>
public enum HrotStreamLanding : byte { None = 0, Ground, Wall, Inside, Aim, Water }

/// <summary>DD-050: a thrower's liquid stream, HROT's <c>LiquidStream</c> field for field (<paramref name="Building"/> as the client's building key, empty = none). Sent when HROT says it changed, <paramref name="Active"/> false included.</summary>
public readonly record struct HrotLiquidStream(int Id, bool Active, HrotStreamKind Kind, byte Mount, HrotStreamLanding LandedOn, HrotVec3 Origin, HrotVec3 Velocity, float FlightSeconds, HrotVec3 Landing,
    string Building, int Room, float FlowLps, float SplashRadiusM, float Intensity, float BurnSeconds, float HalfAngleRad) : IHrotToGatewayMessage;

/// <summary>DD-050: the thrower or its stream component is gone.</summary>
public readonly record struct HrotLiquidStreamRemoved(int Id) : IHrotToGatewayMessage;

/// <summary>One burning spot in local ENU metres (the host applied the holder's transform); <see cref="Since"/> is sim time, <see cref="Seconds"/> how long it burns.</summary>
public readonly record struct HrotFireSpot(HrotVec3 Position, float Radius, float Intensity, double Since, float Seconds);

/// <summary>The spots burning on holder <see cref="Id"/> (a vehicle, a building's damage record, a terrain cell's record); sent when the set changes, an empty set = none burns any more.</summary>
public readonly record struct HrotFireSpots(int Id, IReadOnlyList<HrotFireSpot> Spots) : IHrotToGatewayMessage;

/// <summary>
/// One ground heat mark. <see cref="Kind"/> and <see cref="HotEnd"/> are the NAMES of HROT's enumerations. <see cref="Centre"/>.Z is the ground height when the host
/// has it, else 0.
/// </summary>
public readonly record struct HrotGroundMark(HrotHeatMarkKind Kind, HrotVec3 Centre, float Heading, float Length, float Width, HrotHeatMarkEnd HotEnd, double StandSince, double LeftAt,
    float EngineOnSeconds = 0f, HrotHeatPowerClass PowerClass = HrotHeatPowerClass.Unknown);

/// <summary>The heat marks of terrain cell record <see cref="Id"/>; sent when the set changes, an empty set = the cell holds none any more.</summary>
public readonly record struct HrotGroundMarks(int Id, IReadOnlyList<HrotGroundMark> Marks) : IHrotToGatewayMessage;

// ---- DPS round 2 (DD-018 3.1): kills, player messages, rule statuses, the exercise result ------------------------------

/// <summary>
/// A man went out of the fight (HROT's man-downed event, local or remote). Ids are HROT network ids (0 = unknown). <paramref name="State"/> is HROT's injury
/// state (Incapacitated, Dead). <paramref name="BodyPart"/> is 0 = unknown, else HROT's body part id + 1; <paramref name="BodyPartName"/> is HROT's person part (Unknown = none). <paramref name="VictimSide"/> is the DIS force (1 friendly,
/// 2 opposing, 3 neutral).
/// </summary>
public readonly record struct HrotManDowned(double SimTime, int VictimId, int SourceId, int OriginalSourceId, HrotInjury State, int BodyPart, int VictimSide, HrotBodyPart BodyPartName = HrotBodyPart.Unknown) : IHrotToGatewayMessage;

/// <summary>
/// A message to the players (HROT's player-message event) with its addressing: <paramref name="To"/> is its address kind (All, Side, Station, Unit,
/// Instructor), <paramref name="ToValue"/> the side (DIS force numbering), station or unit network id it names. <paramref name="OriginNode"/> 0 = raised on this node.
/// </summary>
public readonly record struct HrotPlayerMessage(
    int MessageId, int OriginNode, HrotMessageAddress To, int ToValue, string Text, float Seconds, byte Priority, double SentAt, int SourceId) : IHrotToGatewayMessage;

/// <summary>
/// An objective, measure or trigger of the scenario rules (HROT's objective status plus its links), sent when it changes. <paramref name="Id"/> is the rule entity's network
/// id. <paramref name="Role"/>, <paramref name="State"/> and <paramref name="TriggerState"/> are the NAMES of HROT's enumerations. <paramref name="Owner"/> and
/// <paramref name="Challenger"/> are DIS force numbers (0 = none for the challenger), <paramref name="VisibleSides"/> a mask with bit n = DIS force n.
/// </summary>
public readonly record struct HrotStatus(
    int Id, HrotObjectiveRole Role, HrotObjectiveState State, HrotTriggerState TriggerState, bool Closed, byte Owner, int ProgressCur, int ProgressNeed, float Value, float Target, float Score, float Pass,
    float Points, double ChangedAt, string Reason, string Title, string Kind, string Group, byte Phase, bool Required, bool Scored, float Weight, byte VisibleSides,
    byte StepCur, byte StepCount, float HoldFor, float Deadline, double ExpectedAt, bool Capture, byte Challenger, HrotVec3 AreaCentre, float AreaRadius, bool EndsExercise,
    int SubjectId, int ParentId) : IHrotToGatewayMessage;

/// <summary>The rule entity <see cref="Id"/> is gone.</summary>
public readonly record struct HrotStatusRemoved(int Id) : IHrotToGatewayMessage;

/// <summary>One side's result: <paramref name="Outcome"/> is HROT's side outcome.</summary>
public readonly record struct HrotSideResult(HrotSideOutcome Outcome, float Points, float Score);

/// <summary>
/// The exercise's result (HROT's exercise result), sent when it changes. <paramref name="Phase"/> is HROT's exercise phase; the sides are friendly, opposing and
/// neutral (HROT's Friend, Hostile, Neutral).
/// </summary>
public readonly record struct HrotExercise(HrotExercisePhase Phase, double EndedAt, string Reason, HrotSideResult Friendly, HrotSideResult Opposing, HrotSideResult Neutral) : IHrotToGatewayMessage;

// ---- DPS round 2 (DD-018 3.2, 3.5a): type records and animals ---------------------------------------------------------

/// <summary>
/// One TKB type as the running simulation has it, sent once per type per runtime when first referenced. <paramref name="Json"/> is the simulation's own serialization of the
/// template restricted to its presentation descriptors (the shape of its debug API's type record: tkbType, name, categoryPath, disType, descriptors).
/// </summary>
public readonly record struct HrotTypeRecord(long TypeId, string Name, string CategoryPath, string DisType, string Json) : IHrotToGatewayMessage;

/// <summary>
/// An animal's state beside its <see cref="HrotEntityState"/>, sent when it changes. <paramref name="Mode"/> and <paramref name="FlockMode"/> are the NAMES of HROT's
/// enumerations; <paramref name="FlockMode"/> is "" for a single body (<paramref name="FlockCount"/> 0). <paramref name="Airborne"/> is HROT's flying state: a flock whose mode is Flying.
/// </summary>
public readonly record struct HrotAnimal(
    int Id, HrotAnimalMode Mode, byte FearBand, bool Bolting, bool Dangerous, bool Calling, int FlockCount, int FlockInitialCount, uint FlockSeed, HrotFlockMode FlockMode,
    bool Airborne = false) : IHrotToGatewayMessage;

// ---- DPS round 2 (DD-018 3.6a): building damage -------------------------------------------------------------------------

/// <summary>
/// One wall breach. <paramref name="Panel"/> is the panel's index WITHIN its building, <paramref name="Kind"/> HROT's breach kind (Hole, Passage).
/// <paramref name="MadeAt"/> is HROT's own record of when the breach was made or last widened (sim seconds; 0 = loaded from a save), <paramref name="Blast"/> the blast point
/// that made it (HROT's local frame; meaningless when <paramref name="MadeAt"/> is 0) - copied, never stamped by the gateway (DD-030). DD-034: <paramref name="Cause"/> is HROT's
/// <c>BreachCause</c> (Unknown, Detonation, Ram, Blade, Push), <paramref name="ExplosiveKg"/> the charge its breach rule used (0 for contact), <paramref name="Actor"/> the network id of the vehicle
/// that rammed / cut it (0 = none); <paramref name="Centre"/> the hole's middle and <paramref name="Normal"/> the wall's outward normal (z 0), both from HROT's own rules in the same local frame as
/// <paramref name="Blast"/>.
/// </summary>
public readonly record struct HrotBreach(int Panel, float From, float To, float Bottom, float Top, HrotBreachKind Kind, double MadeAt = 0d, HrotVec3 Blast = default,
    HrotBreachCause Cause = HrotBreachCause.Unknown, float ExplosiveKg = 0f, int Actor = 0, HrotVec3 Centre = default, HrotVec3 Normal = default);

/// <summary>One hit window: <paramref name="Panel"/> within the building, hits 1..2 cracked (crack points as bytes 0..255), 3 broken. <paramref name="HitAt"/>: HROT's time of its last hit (sim seconds; 0 = from a save).
/// DD-034: <paramref name="Centre"/> the opening's middle and <paramref name="Normal"/> its wall's outward normal (z 0), in HROT's local frame.</summary>
public readonly record struct HrotWindowDamage(int Panel, int Opening, byte Hits, byte U0, byte V0, byte U1, byte V1, double HitAt = 0d, HrotVec3 Centre = default, HrotVec3 Normal = default);

/// <summary>
/// The damage of one building, all of HROT's damage entities of it merged, sent when it changes. <paramref name="Building"/> is the terrain object label
/// "terrain/building label". Not collapsed and no breaches and no windows = the building has no damage any more (a reload). <paramref name="CollapsedAt"/>: HROT's time the
/// building collapsed (sim seconds; 0 = not collapsed, or collapsed in a loaded save). <paramref name="FireSince"/> / <paramref name="FireSeconds"/> (DD-033): when HROT's fire on this
/// building started and how long it burns (the record's <c>FireState</c> spot; several spots: the earliest start to the latest end); 0 = never burned. DD-034: <paramref name="CollapseCause"/> the NAME of
/// what collapsed it (Unknown while standing or from an old save), <paramref name="CollapseBlast"/> its blast point (local frame; 0 from a save), <paramref name="CollapseKg"/> the charge's kg.
/// </summary>
public readonly record struct HrotBuildingDamage(string Building, bool Collapsed, IReadOnlyList<HrotBreach> Breaches, IReadOnlyList<HrotWindowDamage> Windows, double CollapsedAt = 0d, double FireSince = 0d, float FireSeconds = 0f,
    HrotBreachCause CollapseCause = HrotBreachCause.Unknown, HrotVec3 CollapseBlast = default, float CollapseKg = 0f) : IHrotToGatewayMessage;

/// <summary>One quad of a laid bridge's deck (DD-035): its corners counter-clockwise along the bridge, x and y the local frame and Z the height ABOVE THE GROUND under the corner.</summary>
public readonly record struct HrotDeckPart(HrotDeckPartKind Kind, HrotVec3 C0, HrotVec3 C1, HrotVec3 C2, HrotVec3 C3);

/// <summary>
/// A laid bridge's deck (DD-035) of the obstacle entity <paramref name="Id"/>: HROT's one rule <c>TerrainObstacles.DeckParts</c> of the entity's position, heading and shape (<paramref name="Length"/> the span between the deck ends,
/// <paramref name="Width"/>, <paramref name="Height"/> above the bank). Sent when the bridge stands and when its pose or shape changes.
/// </summary>
public readonly record struct HrotDeck(int Id, HrotDeckKind Kind, float Length, float Width, float Height, IReadOnlyList<HrotDeckPart> Parts) : IHrotToGatewayMessage;

/// <summary>The bridge is gone (DD-035: recovered, or fallen): the side disposes its deck.</summary>
public readonly record struct HrotDeckEnded(int Id) : IHrotToGatewayMessage;

/// <summary>The size of a standing static obstacle (DD-035): HROT's per-instance <c>ObstacleShape</c>, a box centred on the entity in plan, its base at the entity's Z. Sent when it stands and when its size changes.
/// DD-045: for a PLACED LADDER (Height = its reach) <see cref="LadderLinked"/> and the ends are HROT's <c>LadderLinks.TryPlaced</c> result over the world (true: it stands from <see cref="LadderFoot"/> to <see cref="LadderTop"/>; false: it leans on
/// nothing and the ends are TryPlaced's tentative ones, not drawn); any other obstacle: false and zeros. Re-sent when the world changes the result.</summary>
public readonly record struct HrotObstacle(int Id, float Length, float Width, float Height, bool LadderLinked = false, HrotVec3 LadderFoot = default, HrotVec3 LadderTop = default) : IHrotToGatewayMessage;

/// <summary>The obstacle is gone (DD-035): the side disposes its size.</summary>
public readonly record struct HrotObstacleEnded(int Id) : IHrotToGatewayMessage;

/// <summary>One point a laser beam reaches (DD-037): where, the metres travelled to it, and the spot's brightness for each sensor (HROT's <c>LaserVisibility.Spot</c>).</summary>
public readonly record struct HrotLaserPoint(HrotVec3 At, float RangeM, float SpotEye, float SpotNight, float SpotThermal);

/// <summary>
/// A laser that is on (DD-037) on the device <paramref name="Id"/>: its origin and unit direction in the local frame (HROT's <c>DevicePoses.TryWorld</c> with <c>LaserPointing.Direction</c>), the band, whether the spot is a pause preview, the
/// beam's brightness at its origin per sensor (<c>LaserVisibility.Beam</c> with the haze at the emitter), the length it fades over (the visibility; 0 = none), HROT's longest trace and the spot points (nearest first, at most four). Sent
/// when it comes on and when it changes by more than a threshold, and once a second; an eye-safe rangefinder (band 1) is never sent.
/// </summary>
public readonly record struct HrotLaser(int Id, HrotVec3 Origin, HrotVec3 Direction, byte Band, bool Preview, float BeamEye, float BeamNight, float BeamThermal, float FadeLengthM, float MaxRangeM,
    IReadOnlyList<HrotLaserPoint> Points) : IHrotToGatewayMessage;

/// <summary>The laser is off or its device is gone (DD-037): the side disposes it.</summary>
public readonly record struct HrotLaserEnded(int Id) : IHrotToGatewayMessage;

/// <summary>What a cloud is made of (HROT's cloud kind, in its order; DD-033).</summary>
public enum HrotCloudKind : byte
{
    None = 0, TearGas, Smoke,
}

/// <summary>
/// A gas or smoke cloud (DD-033): a vertical cylinder of <paramref name="Radius"/> x <paramref name="Height"/> standing on <paramref name="Centre"/> (its base, local ENU metres) at
/// <paramref name="SimTime"/>, drifting by <paramref name="Drift"/> (m/s, the wind HROT drifts it on; zero while it sits on its source). <paramref name="SightTransmittance"/> is the share of light a
/// line keeps crossing it while dense; it thins to 1 over its last third (born <paramref name="BornAt"/>, lives <paramref name="Seconds"/>). Sent when it appears and when anything but its
/// steady drift changes.
/// </summary>
public readonly record struct HrotCloud(
    int Id, HrotCloudKind Kind, double SimTime, HrotVec3 Centre, HrotVec3 Drift, float Radius, float Height, float SightTransmittance, double BornAt, float Seconds) : IHrotToGatewayMessage;

/// <summary>The cloud ended (DD-033): the side disposes it.</summary>
public readonly record struct HrotCloudEnded(int Id) : IHrotToGatewayMessage;

/// <summary>
/// One crater (DD-030): <paramref name="Centre"/> x, y in HROT's local frame and z the BARE ground height under it (0 when the world has no terrain); <paramref name="Kind"/> the NAME
/// of HROT's crater kind (Small, Large); <paramref name="BornAt"/> sim seconds (0 = from a save).
/// </summary>
public readonly record struct HrotCrater(HrotVec3 Centre, float Radius, float Depth, float Rim, double BornAt, HrotCraterKind Kind);

/// <summary>
/// The craters of one HROT ground cell (64 m), sent when they change (DD-030). <paramref name="Cell"/> is "&lt;cellX&gt;,&lt;cellY&gt;". No craters = the cell has none any more (a reload).
/// </summary>
public readonly record struct HrotGroundDamage(string Cell, IReadOnlyList<HrotCrater> Craters) : IHrotToGatewayMessage;

// ---- DPS round 2 (DD-018 3.6b): ambient traffic -----------------------------------------------------------------------

/// <summary>
/// An ambient mover (a car or pedestrian of the simulation's traffic), sent at its spawn. <paramref name="Kind"/> and <paramref name="Source"/> are names ("Car" or
/// "Pedestrian", "Sumo"). <paramref name="Colour"/> is 0xRRGGBBAA (0 for a pedestrian), <paramref name="Seed"/> the pedestrian's clothes-and-face seed.
/// </summary>
public readonly record struct HrotMover(int Id, HrotMoverKind Kind, long TypeId, uint Colour, uint Seed, float Length, float Width, HrotMoverSource Source) : IHrotToGatewayMessage;

/// <summary>The mover <see cref="Id"/> is gone (despawned, or turned into an entity of its own).</summary>
public readonly record struct HrotMoverRemoved(int Id) : IHrotToGatewayMessage;

/// <summary>One knot: time = batch time + <paramref name="Dt"/>, local metres, heading and pitch in hundredths of a degree, speed in m/s along the heading.</summary>
public readonly record struct HrotMoverKnot(int MoverId, float Dt, float X, float Y, float Z, short HeadingCentiDeg, short PitchCentiDeg, float Speed);

/// <summary>The knots made since the last batch; a batch is at most 4096 knots.</summary>
public readonly record struct HrotMoverTracks(double SimTime, IReadOnlyList<HrotMoverKnot> Knots) : IHrotToGatewayMessage;

/// <summary>One signal head: <paramref name="State"/> is the lamp ("Red", "Yellow", "Green", "Off"); <paramref name="HeadingDeg"/> is the controlled lane's direction of travel at the stop line.</summary>
public readonly record struct HrotTrafficLight(int SignalId, HrotVec3 Position, float HeadingDeg, HrotTrafficLightState State) : IHrotToGatewayMessage;

/// <summary>The signal head <see cref="SignalId"/> is gone.</summary>
public readonly record struct HrotTrafficLightRemoved(int SignalId) : IHrotToGatewayMessage;

// ---- DPS round 3 (DD-019): the suggested view and impacts on the static world --------------------------------------------

/// <summary>
/// What the simulation suggests the camera shows now (DD-019 3.1). <paramref name="Source"/> and <paramref name="Mode"/> are names ("None", "Director", "Follow",
/// "Operator"; "Free", "Orbit", "Eyes", "Shoulder", "Chase", "Fixed"); <paramref name="TargetId"/> 0 = none; <paramref name="Distance"/> metres (0 = eyes, negative =
/// ahead), <paramref name="Side"/> +1 right / -1 left; the pose is in local ENU metres with the camera's quaternion; <paramref name="FovDeg"/> 0 = not stated;
/// <paramref name="Shot"/> is the take name; <paramref name="Cut"/> is the source's own hard-cut counter (grows at every cut the director makes; 0 = the source keeps none). A source that stops suggesting sends one sample with Source "None".
/// The director's picture (DD-022 P-8): <paramref name="Fade"/> the black over it 0..1, <paramref name="Subtitle"/> the text on screen ("" = none), <paramref name="SubtitlePosition"/> HROT's number of where it sits
/// (0 bottom, 1 top, 2 middle; <see cref="NoSubtitlePosition"/> = the source states none), <paramref name="SubtitleAlpha"/> its opacity 0..1; every other source sends 0, "", <see cref="NoSubtitlePosition"/>, 0.
/// </summary>
public readonly record struct HrotView(
    HrotViewSource Source, HrotViewMode Mode, int TargetId, float Distance, float Side, HrotVec3 Position, HrotQuat Orientation, float FovDeg, string Shot, double SimTime, int Cut = 0,
    float Fade = 0f, string Subtitle = "", byte SubtitlePosition = HrotView.NoSubtitlePosition, float SubtitleAlpha = 0f) : IHrotToGatewayMessage
{
    /// <summary>The <see cref="SubtitlePosition"/> of a source that states no subtitle placement.</summary>
    public const byte NoSubtitlePosition = 255;
}

/// <summary>
/// A round marked a surface of the static world (HROT's round-impact event). <paramref name="Kind"/> is HROT's impact kind (Entry, Exit, Stop);
/// <paramref name="Surface"/> is HROT's effect surface by its own impact rule ("" when HROT draws no effect for the round); <paramref name="Normal"/> all 0
/// = unknown; <paramref name="Material"/> is the name of HROT's impact material ("" = Unknown). Ids are HROT network ids (0 = unknown). T-100: <paramref name="TargetId"/> is the network id of the obstacle entity the round marked (a parked car), 0 = the static world.
/// </summary>
public readonly record struct HrotImpact(
    double SimTime, HrotVec3 Position, HrotVec3 Normal, HrotEffectSurface Surface, HrotImpactKind Kind, long MunitionTkb, int ShooterId, string Material, int TargetId = 0) : IHrotToGatewayMessage;

/// <summary>DD-052: what a blow is struck with, HROT's <c>MeleeWeapon</c> by name and number. Mirrors the contract's <c>MeleeWeapon</c>.</summary>
public enum HrotMeleeWeapon : byte { MeleeFist = 0, MeleeBaton, MeleeKnife, MeleeBite }

/// <summary>DD-052: one blow struck (HROT's <c>StrikeNotification</c>, local or remote); an id the gateway does not know is 0.</summary>
public readonly record struct HrotStrike(double SimTime, int StrikerId, int TargetId, HrotMeleeWeapon Weapon) : IHrotToGatewayMessage;

// ---- DPS: the status a client draws its entity cards from (DD-025) ----------------------------------------------------------------

/// <summary>The band of a man's mind-state bar (<see cref="HrotEntityStatus.MindBand"/>).</summary>
public enum HrotMindBand : byte { None = 0, Calm, Nervous, Broken, Fear }

/// <summary>
/// What a client draws an entity's card from (DD-025), computed by HROT's own rules and sent when a value changes: <paramref name="Symbol"/> the unit's symbol in wire form
/// ("" = not a unit), <paramref name="HealthCurrent"/> and <paramref name="HealthMax"/> HROT's health pair (<c>HealthMax</c> 0 = no health; no fraction), the men
/// <paramref name="StrengthPresent"/> of <paramref name="StrengthAuthorized"/> of a unit (<c>StrengthAuthorized</c> 0 = not known), <paramref name="AmmoShare"/> 0..1 (-1 = not known),
/// the mind-state bar's <paramref name="MindFill"/> 0..1, its breaking point <paramref name="MindBreak"/> (negative = none) and <paramref name="MindBand"/>, the name of the behaviour it runs now <paramref name="Behaviour"/> and of the task it is ordered to do <paramref name="Task"/> ("" = none or not known), the commander unit he belongs to <paramref name="UnitId"/> (its network id; 0 = none, dead or unnumbered). Sent for the entities HROT would give a card.
/// </summary>
public readonly record struct HrotEntityStatus(
    int Id, string Symbol, float HealthCurrent, float HealthMax, int StrengthPresent, int StrengthAuthorized, float AmmoShare, float MindFill, float MindBreak, HrotMindBand MindBand, string Behaviour = "", string Task = "", int UnitId = 0) : IHrotToGatewayMessage;

/// <summary>The entity <see cref="Id"/> no longer has a card (it is not on the map any more); its status is withdrawn. An entity that leaves altogether is <see cref="HrotEntityRemoved"/>.</summary>
public readonly record struct HrotEntityStatusRemoved(int Id) : IHrotToGatewayMessage;

// ---- DPS: what HROT's men shout, report and order (DD-026) ------------------------------------------------------------------------

/// <summary>
/// A man began saying something new (DD-026; HROT's <c>Utterance</c> component: a change of kind, target or end time): <paramref name="SpeakerId"/> the speaker's network id,
/// <paramref name="Kind"/> the NAME of HROT's <c>UtteranceKind</c> (CallContact, CmdHandsUp ...), <paramref name="TargetId"/> whom it is about (0 = everyone around / none), <paramref name="SimTime"/> the simulation
/// time it was noticed.
/// </summary>
public readonly record struct HrotUtterance(int SpeakerId, string Kind, int TargetId, double SimTime) : IHrotToGatewayMessage;

/// <summary>
/// A report entered a unit's command history (DD-026; HROT's <c>CommandReport</c>), once per report. <paramref name="FromId"/> / <paramref name="ToId"/> are the ids HROT stored (<paramref name="ToId"/> 0 = a superior it does not simulate);
/// the other fields are HROT's own numbers as they are: <paramref name="Kind"/> (0 none, 1 contact, 2 spot, 3 sitrep, 4 lace, 5 progress, 6 request), <paramref name="Sub"/> the progress / request kind,
/// <paramref name="Count"/>, <paramref name="Size"/> (0 unknown, 1 individual, 2 team, 3 squad, 4 platoon), <paramref name="Activity"/> (0 unknown, 1 firing, 2 moving, 3 static, 4 withdrawing, 5 surrendering),
/// <paramref name="Equipment"/> (bit flags), <paramref name="Strength"/> and <paramref name="Ammo"/> (0 unknown, 1 green, 2 amber, 3 red, 4 black), <paramref name="Wia"/>, <paramref name="Kia"/>;
/// <paramref name="Synthetic"/> = injected over the debug HTTP; <paramref name="SimTime"/> the time HROT took it in.
/// </summary>
public readonly record struct HrotReport(
    int FromId, int ToId, byte Kind, byte Sub, byte Count, byte Size, byte Activity, byte Equipment, byte Strength, byte Ammo, byte Wia, byte Kia, bool Synthetic, double SimTime) : IHrotToGatewayMessage;

/// <summary>An order entered a unit's command history (DD-026), once per order (a re-sent order is not news): <paramref name="Name"/> the ordered behaviour's registry NAME, <paramref name="ToId"/> the member ordered.</summary>
public readonly record struct HrotOrder(int FromId, int ToId, string Name, double SimTime) : IHrotToGatewayMessage;

// ---- DPS: ambience and weather (DD-028) -------------------------------------------------------------------------------------------

/// <summary>
/// One ambience layer exists or changed (DD-028; HROT's <c>Ambience</c> component), sent on change. <paramref name="Id"/> the layer entity's network id (its slot index when it has none),
/// <paramref name="Kind"/> the dotted kind NAME, <paramref name="Intensity"/> 0..1, <paramref name="HasPosition"/> false = heard everywhere (then <paramref name="Position"/> and <paramref name="Radius"/> are zero),
/// <paramref name="UntilSim"/> the simulation time it ends (0 = until removed). <paramref name="Position"/> is ENU.
/// </summary>
public readonly record struct HrotAmbience(int Id, string Kind, float Intensity, bool HasPosition, HrotVec3 Position, float Radius, double UntilSim) : IHrotToGatewayMessage;

/// <summary>The ambience layer <paramref name="Id"/> is over (its entity is gone or being torn down).</summary>
public readonly record struct HrotAmbienceRemoved(int Id) : IHrotToGatewayMessage;

/// <summary>
/// The weather of one area exists or changed (DD-028; HROT's <c>WeatherConditions</c>), sent on change. <paramref name="Id"/> the weather entity's network id (slot index when none);
/// <paramref name="Outline"/> the region's outline in the simulation frame (ENU; null or empty = the global weather); the rest is HROT's values as they are (surface wind = HROT's lowest wind level,
/// cloud = its lowest layer, <paramref name="Precipitation"/> the number of HROT's <c>PrecipitationKind</c>, 0 none .. 5 hail). DD-038 appends what the thermal model and every view read of the derived weather: the swung air temperature
/// (<c>ThermalScene.AirC</c>), the sun, the moon, the total and above cloud cover, the diurnal phase and the wind 1.7 m above the ground.
/// DD-045 appends the sea state as authored: <paramref name="WaveHeightM"/> (significant height, 0 = flat), <paramref name="WavePeriodS"/> (0 = one that suits the height) and <paramref name="WaveFromDeg"/> (compass degrees the waves come FROM, 0 = north, clockwise).
/// </summary>
public readonly record struct HrotWeather(
    int Id, HrotVec3[]? Outline, float FeatherM, float WindFromDeg, float WindSpeedMps, float WindGustMps, byte Precipitation, float PrecipitationMmPerHour, float VisibilityM,
    float FogTopM, float FogVisibilityM, byte CloudOctas, float CloudBaseM, float GroundTemperatureC, float RelativeHumidity,
    float AirTemperatureC = 0f, float SunElevationDeg = 0f, float SunAzimuthDeg = 0f, float IrradianceWm2 = 0f, float MoonElevationDeg = 0f, float MoonAzimuthDeg = 0f, float MoonIllumination = 0f,
    float CloudOctasTotal = 0f, float CloudOctasAbove = 0f, float DiurnalPhase = 0f, float ThermalWindSpeedMps = 0f,
    float WaveHeightM = 0f, float WavePeriodS = 0f, float WaveFromDeg = 0f) : IHrotToGatewayMessage;

/// <summary>The weather <paramref name="Id"/> is gone (its entity is gone or being torn down).</summary>
public readonly record struct HrotWeatherRemoved(int Id) : IHrotToGatewayMessage;

// ---- the thermal view (DD-038, T-089) ---------------------------------------------------------------------------------------------

/// <summary>The scenario's UTC clock (DD-038): UTC ticks at simulation time 0 (HROT's <c>ScenarioClock.StartUtcTicks</c>); 0 = none (no World Environment yet). Sent when it changes and at a world boundary; it becomes <c>Session.ScenarioStartUtcTicks</c>.</summary>
public readonly record struct HrotScenarioClock(long StartUtcTicks) : IHrotToGatewayMessage;

/// <summary>One thermal class of the model's table (HROT's <c>ThermalScene</c> arrays by <c>ThermalClassId</c>).</summary>
public readonly record struct HrotThermalClass(byte Id, string Name, float Absorption, float InertiaHours, float Emissivity, float Pin);

/// <summary>A material or ground surface and the thermal class it is.</summary>
public readonly record struct HrotThermalNameClass(string Name, byte ClassId);

/// <summary>Every constant of the thermal model, named as the DPS <c>ThermalModel</c> names them (the values are HROT's own constants; the few that are literals in HROT's formulas are the gateway's copy, pinned by the conformance vectors).</summary>
public readonly record struct HrotThermalConstants
{
    public float SunGainKPerWm2 { get; init; }
    public float NightCoolK { get; init; }
    public float NightPinShare { get; init; }
    public float WindDamping { get; init; }
    public float RainFactor { get; init; }
    public float AirAmplitudeMinK { get; init; }
    public float AirAmplitudeClearExtraK { get; init; }
    public float AirPeakHour { get; init; }
    public float NightBase { get; init; }
    public float NightPerSinElevation { get; init; }
    public float CoolBase { get; init; }
    public float CoolLagShare { get; init; }
    public float SnowMaxC { get; init; }
    public float MaxOctas { get; init; }
    public float CloudCutDepth { get; init; }
    public float CloudCutExponent { get; init; }
    public float SkyClearDropK { get; init; }
    public float SkyOvercastDropK { get; init; }
    public float ClothingC { get; init; }
    public float BodyRiseK { get; init; }
    public float EngineRiseK { get; init; }
    public float BarrelRiseK { get; init; }
    public float FireC { get; init; }
    public float CoreC { get; init; }
    public double CorpseCoolPerSecond { get; init; }
    public float FallbackReferenceSpeed { get; init; }
    public double FallbackWarmRate { get; init; }
    public double FallbackCoolRate { get; init; }
    public float MoveOffSpeed { get; init; }
    public double GroundWarmUpSeconds { get; init; }
    public double MarkRateNumerator { get; init; }
    public double MarkWindRateShare { get; init; }
    public double MarkPrecipRateFactor { get; init; }
    public double ColdAfterCarSeconds { get; init; }
    public double ColdAfterTruckSeconds { get; init; }
    public double ColdAfterDefaultSeconds { get; init; }
    public float StandMarkK { get; init; }
    public float BurnedMarkK { get; init; }
    public float ImprintMarkK { get; init; }
    public float StandCoolShare { get; init; }
    public float CloudRiseK { get; init; }
    public float DecalRiseK { get; init; }
    public float SmokeRiseK { get; init; }
    public float DustRiseK { get; init; }
    public float FlareTrailRiseK { get; init; }
    public float SootRiseK { get; init; }
    public float UnownedBodyRiseK { get; init; }
    /// <summary>T-090: the running gear's rise over the hull at full gear heat (K) and a living body's exposed skin at rest (degrees Celsius); appended.</summary>
    public float GearRiseK { get; init; }
    public float ExposedSkinC { get; init; }
    /// <summary>T-090: the model extensions this gateway sends the drivers for (bit 1 = running gear, bit 2 = exposed skin); appended.</summary>
    public uint Extensions { get; init; }
}

/// <summary>The thermal model once per session (DD-038): the version, every constant, the class table and the maps from the session's materials and ground surfaces to classes. Sent at the start and at a world boundary.</summary>
public readonly record struct HrotThermalModel(string ModelVersion, HrotThermalConstants Constants, IReadOnlyList<HrotThermalClass> Classes, IReadOnlyList<HrotThermalNameClass> Materials,
    IReadOnlyList<HrotThermalNameClass> Surfaces) : IHrotToGatewayMessage;

/// <summary>The sun's heating over one UTC day at the weather area <paramref name="Id"/> at cloud cut 1 (HROT's <c>DayForcing</c>); sent once per simulation day and area and after a world boundary.</summary>
public readonly record struct HrotThermalForcing(int Id, int DayNumber, double LatitudeDeg, double LongitudeDeg, float MeanWm2, float AmpWm2, float PeakSolarHour, float SolarOffsetHours, float DniWm2) : IHrotToGatewayMessage;

/// <summary>The weather area's forcing is gone (the area is).</summary>
public readonly record struct HrotThermalForcingEnded(int Id) : IHrotToGatewayMessage;

/// <summary>The thermal parameters of one entity type (HROT's <c>ThermalState</c> type data), once per session.</summary>
public readonly record struct HrotThermalType(long TypeId, bool HasPowerPlant, float IdleHeat, float RunningHeat, float WarmRatePerSecond, float CoolRatePerSecond, float ReferenceSpeed, HrotHeatMarkEnd HotEnd,
    HrotHeatPowerClass PowerClass) : IHrotToGatewayMessage;

/// <summary>One barrel's last burst: the heat just after the last shot, its time (-infinity = never) and the cooling per second.</summary>
public readonly record struct HrotHeatMount(float HeatAtLastShot, double LastShotAt, float CoolPerSecond)
{
    /// <summary>A barrel that never fired.</summary>
    public static HrotHeatMount None => new(0f, double.NegativeInfinity, 0f);
}

/// <summary>
/// What an entity's heat depends on (DD-038), sent only when it changes: HROT's <c>HeatSource</c> (state and its two times), a dead body's time of death (NaN = none) and up to four barrel records (own mounts first, then carried station weapons).
/// </summary>
public readonly record struct HrotHeatDrivers(int Id, HrotHeatSource State, double Since, double MotionSince, double DiedAt, HrotHeatMount Mount0, HrotHeatMount Mount1, HrotHeatMount Mount2, HrotHeatMount Mount3) : IHrotToGatewayMessage;

/// <summary>The entity has no heat drivers any more (it is gone, or lost its thermal state).</summary>
public readonly record struct HrotHeatDriversEnded(int Id) : IHrotToGatewayMessage;

/// <summary>The pop-up state of a target (DD-039): from HROT's <c>TargetMechanism</c>. Sent when it changes and once when the target is first seen; <see cref="UpSince"/> is the simulation second the current exposure rose.</summary>
public readonly record struct HrotTargetState(int Id, HrotTargetKind Kind, bool Up, double UpSince, uint Exposure, HrotTargetDownReason DownReason, bool FallsWhenHit) : IHrotToGatewayMessage;

/// <summary>The target has no pop-up mechanism any more or is gone (DD-039): the side disposes its state.</summary>
public readonly record struct HrotTargetStateEnded(int Id) : IHrotToGatewayMessage;

/// <summary>One hole in a target's face (DD-039): its order on the target, the strike in millimetres on the face plane, the man who fired, when, the zone's name and its score.</summary>
public readonly record struct HrotTargetHole(int Seq, float FaceXMm, float FaceYMm, int ShooterId, double FiredAt, string Zone, int Score);

/// <summary>The holes in a target's face (DD-039): HROT's on-face hit records of that target, the newest 64, oldest first. Sent when the set changes and once when the target is first seen.</summary>
public readonly record struct HrotTargetHoles(int Id, IReadOnlyList<HrotTargetHole> Holes) : IHrotToGatewayMessage;

/// <summary>The target has no holes any more (the records are gone) or left the world (DD-039): the side disposes its holes.</summary>
public readonly record struct HrotTargetHolesEnded(int Id) : IHrotToGatewayMessage;

/// <summary>One mark on a body (DD-039): HROT's ring entry with the point already un-quantised (-0.5 .. 0.5). T-099: <paramref name="Part"/> is named by the struck body's plan (a person's, a vehicle's, a weapon system's, an aircraft's) and <paramref name="Frame"/> / <paramref name="BodyX"/>.. is the point in METRES in the frame the part moves with (HROT's <c>HitMarkPlace</c>); a person has Frame Unknown and 0. T-100: <paramref name="DirX"/>.. is the round's travel as a unit vector in that same frame (0,0,0 = unknown).</summary>
public readonly record struct HrotHitMark(int Seq, HrotBodyPart Part, float X, float Y, float Z, byte Face, HrotHitMarkKind Kind, HrotMarkFrame Frame = HrotMarkFrame.Unknown, float BodyX = 0f, float BodyY = 0f, float BodyZ = 0f, float DirX = 0f, float DirY = 0f, float DirZ = 0f);

/// <summary>The marks on a body (DD-039): HROT's <c>HitMarks</c> ring, oldest first. Sent when its <c>NextSeq</c> changes and once when the entity is first seen.</summary>
public readonly record struct HrotHitMarks(int Id, int NextSeq, IReadOnlyList<HrotHitMark> Marks) : IHrotToGatewayMessage;

/// <summary>The entity has no marks any more or is gone (DD-039): the side disposes them.</summary>
public readonly record struct HrotHitMarksEnded(int Id) : IHrotToGatewayMessage;

/// <summary>
/// A terrain door's state (DD-041, T-096): <paramref name="Key"/> is the terrain's door key <c>&lt;terrain&gt;/&lt;building&gt;/&lt;doorId&gt;</c>; sent only when the live state differs from what was last sent (the terrain's initial state at the start of a world),
/// so a door still in its initial state is never sent. <paramref name="SimTime"/> is the simulation time the change was seen.
/// </summary>
/// <summary>One felled tree of a cell (DD-042): HROT's key (the trunk centre in centimetres), when it fell and the way its crown fell (radians, ENU, counter-clockwise from east); <paramref name="HasFall"/> false = felled in a loaded save (no time, no direction).</summary>
public readonly record struct HrotFelledTree(int X, int Y, double FelledAt, float FallYaw, bool HasFall);

/// <summary>The trees HROT felled in one 64 m ground cell (DD-042, T-098), the cell's whole list; <paramref name="Cell"/> is "&lt;cellX&gt;,&lt;cellY&gt;" like <see cref="HrotGroundDamage"/>.</summary>
public readonly record struct HrotFelledTrees(string Cell, IReadOnlyList<HrotFelledTree> Trees) : IHrotToGatewayMessage;

/// <summary>The cell holds no felled trees any more (a seek back, DD-042): the side disposes its instance and the client stands the trees up.</summary>
public readonly record struct HrotFelledTreesEnded(string Cell) : IHrotToGatewayMessage;

/// <summary>
/// A SOLID building (a garage, a shed) HROT collapsed into rubble (DD-043, T-101). <paramref name="Key"/> is the client's key <c>&lt;terrain&gt;/&lt;body label&gt;</c> (HROT's <c>SolidBuildings.LabelKeyOf</c>, the form of <c>BuildingDamages.KeyOf</c>;
/// never the roof cap's label), <paramref name="CollapsedAt"/> the simulation second HROT recorded, <paramref name="Cause"/> what did it, <paramref name="Blast"/> the blast point (all 0 = none), <paramref name="RubbleHeight"/> the height in metres of the heap
/// HROT leaves above the solid's base (its own rubble rule; the client does not compute it).
/// </summary>
public readonly record struct HrotSolidCollapse(string Key, double CollapsedAt, HrotBreachCause Cause, HrotVec3 Blast, float RubbleHeight) : IHrotToGatewayMessage;

/// <summary>The solid <paramref name="Key"/> is no longer collapsed (a seek back before it, DD-043): the client restores the building.</summary>
public readonly record struct HrotSolidCollapseEnded(string Key) : IHrotToGatewayMessage;

public readonly record struct HrotDoorState(string Key, HrotDoorStateKind State, double SimTime) : IHrotToGatewayMessage;

/// <summary>
/// One part of a scenario's own terrain (DD-036, T-087): HROT's <c>ScenarioTerrain.PartsOf</c>, field for field. <paramref name="Points"/> are a line's vertices, a ring, a slab's corners (Z = above the ground when
/// <paramref name="GroundRelative"/>) or a tree's point, in the simulation frame. Sent when it first appears and when it changes; <see cref="HrotTerrainPartRemoved"/> when it goes.
/// </summary>
public readonly record struct HrotTerrainPart(string Label, HrotTerrainPartKind Kind, IReadOnlyList<HrotVec3> Points, bool GroundRelative, float Height, float Thickness, float BaseZ, int Floors, string Material,
    string Template, string Structure, float Density, float Canopy, float WaterLevel, string Target) : IHrotToGatewayMessage;

/// <summary>A scenario part is gone (the editor deleted or moved its feature, DD-036): the side disposes it.</summary>
public readonly record struct HrotTerrainPartRemoved(string Label) : IHrotToGatewayMessage;

/// <summary>One tile of the scenario's reshaped ground (DD-036, T-087): HROT's <c>ScenarioTerrain.HeightPatches</c> - the merged grid's heights and the dug soil (0 .. 255) per sample, row by row.</summary>
public readonly record struct HrotHeightPatch(string PatchId, double OriginX, double OriginY, float Cell, int Columns, int Rows, IReadOnlyList<float> Heights, IReadOnlyList<byte> Soil) : IHrotToGatewayMessage;

/// <summary>A height patch is gone (its shape was edited away, DD-036): the side disposes it.</summary>
public readonly record struct HrotHeightPatchRemoved(string PatchId) : IHrotToGatewayMessage;

/// <summary>One wall panel of a building (DD-044, T-105): HROT's <c>PanelRecord</c>. Its rank is its index in <see cref="HrotBuildingPanels.Panels"/> (the damage wire's panel number); its openings are the run
/// <see cref="OpeningsFirst"/> .. +<see cref="OpeningsCount"/> of <see cref="HrotBuildingPanels.Openings"/>.</summary>
public readonly record struct HrotBuildingPanel(float AX, float AY, float BX, float BY, float Base, float Top, float Thickness, int Storey, string Material, int OpeningsFirst, int OpeningsCount, bool Merged = false);

/// <summary>One opening of a panel (DD-044, T-105): HROT's <c>OpeningRecord</c>; its index within its panel's run is the wire's <c>WindowDamage.Opening</c>. <paramref name="DoorKey"/> is the <c>DoorState</c> key (empty: none).</summary>
public readonly record struct HrotBuildingOpening(HrotOpeningKind Kind, float At, float Width, float Sill, float Head, bool Glazed, string DoorKey, int DoorIndex = -1);

/// <summary>One walkable of a building (DD-044, T-105): HROT's <c>WalkableRecord</c> - its vertices are the run <see cref="VerticesFirst"/> .. +<see cref="VerticesCount"/> of <see cref="HrotBuildingPanels.Vertices"/> (world frame), its
/// triangle indices the run <see cref="TrianglesFirst"/> .. +<see cref="TrianglesCount"/> of <see cref="HrotBuildingPanels.Triangles"/>, each index relative to the walkable's own vertex run.</summary>
public readonly record struct HrotBuildingWalkable(HrotWalkableKind Kind, int VerticesFirst, int VerticesCount, int TrianglesFirst, int TrianglesCount, bool Merged = false);

/// <summary>
/// One building the scenario (or the base terrain's placed features) adds, as a client builds it (DD-044, T-105): HROT's <c>BuildingRecord</c> from <c>ScenarioTerrain.BuildingsOf</c>, as flat runs. <paramref name="Key"/> is the
/// damage wire's building key; <paramref name="Label"/> the <c>TerrainPart</c> label of the same building (a client that builds from this does not draw that part's block). Sent when it first appears and when it changes;
/// <see cref="HrotBuildingPanelsRemoved"/> when it goes.
/// </summary>
public readonly record struct HrotBuildingPanels(string Key, string Label, string Template, float BaseZ, int Storeys, IReadOnlyList<HrotBuildingPanel> Panels, IReadOnlyList<HrotBuildingOpening> Openings,
    IReadOnlyList<HrotBuildingWalkable> Walkables, IReadOnlyList<HrotVec3> Vertices, IReadOnlyList<int> Triangles, IReadOnlyList<HrotBuildingLadder>? Ladders = null) : IHrotToGatewayMessage;

/// <summary>One ladder of a building (DD-045), HROT's <c>LadderRecord</c> field for field: <paramref name="Foot"/> on the wall line, its z the floor the ladder starts on; <paramref name="TopZ"/> the height it reaches; (<paramref name="FacingX"/>, <paramref name="FacingY"/>) the unit direction the climber faces (toward the wall, ground plane).</summary>
public readonly record struct HrotBuildingLadder(HrotVec3 Foot, float TopZ, float FacingX, float FacingY);

/// <summary>A scenario building is gone (the editor deleted or moved it, DD-044): the side disposes it.</summary>
public readonly record struct HrotBuildingPanelsRemoved(string Key) : IHrotToGatewayMessage;

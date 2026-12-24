using SimNetGateway.Protocol.Hrot;

namespace SimNetGateway.Gateway.HrotDis;

/// <summary>
/// The seam through which a plugin plays a unit of the simulation as this node's player station (DD-017 3.6): it joins (a placed unit, a role, or only
/// observes), sends one control frame per client frame and leaves; the host drives the product's own player mode behind it. Main thread only (the plugin's
/// pump). A plugin that does not play ignores it.
/// </summary>
public interface IPlayerStation
{
    /// <summary>Where the slot is now; <see cref="PlayerSlotSnapshot.Version"/> grows with every change.</summary>
    PlayerSlotSnapshot Slot { get; }

    /// <summary>What can be chosen now.</summary>
    IReadOnlyList<PlayerOffer> Offers { get; }

    /// <summary>The player's own unit (all zero while no unit is held).</summary>
    PlayerUnitStatus Unit { get; }

    /// <summary>
    /// Is a player message to (<paramref name="kind"/>, <paramref name="value"/>) for this seat (T-054, DD-023 D-15)? <paramref name="kind"/> is the NAME of the address (All, Side, Station, Unit, Instructor), a side is
    /// in DIS force numbering. The host answers with the product's own addressing rule for this seat's unit, side and station; a host with no rule delivers everything (the default).
    /// </summary>
    bool Addressed(string kind, int value) => true;

    /// <summary>Asks to join; false = not accepted now (the slot says where it is).</summary>
    bool Join(PlayerJoin request);

    /// <summary>One control frame for the held unit; ignored unless the slot is <see cref="PlayerSlotState.Playing"/>.</summary>
    void Control(in PlayerControl frame);

    /// <summary>Lets the held unit go (its own behavior resumes) and returns to choosing; does nothing when no unit is held.</summary>
    void Leave();

    /// <summary>
    /// The simulated devices of this seat (DD-037): the devices its unit operates, the view through the bound one and its interactive HUD. Each part has a version that grows when it changes, so a plugin writes it on change only; the lists
    /// are REUSED by the next frame of the host. Null = a host with no devices (the default).
    /// </summary>
    SeatDevices? Devices => null;
}

public enum PlayerSlotState : byte
{
    Waiting = 0,
    Observing,
    Choosing,
    Requesting,
    Spawning,
    TakingControl,
    Playing,
    Dead,
}

public enum PlayerJoinKind : byte
{
    Observe = 0,
    Unit,
    Role,
}

/// <summary>
/// A join request: a placed unit by id, a role by name (or by the id of its offer), or observe. Appended with the deploy flow (T-053): <see cref="Side"/> is the DIS force the
/// player wants (0 = not stated), <see cref="Kit"/> the role's kit by index (0 = the role's own), <see cref="AreaId"/> the spawn area chosen (an area offer's id; 0 = any of the side).
/// </summary>
public readonly record struct PlayerJoin(PlayerJoinKind Kind, int UnitId, string? Role, byte Side = 0, byte Kit = 0, int AreaId = 0);

/// <summary>
/// The slot as of <see cref="Version"/>; <see cref="RespawnAt"/> is the simulation time it returns to choosing after death (0 = never); <see cref="Reason"/> is the host's
/// text for the last refused join (HROT's own refusal text; empty or null = none), shown to the client as <c>PlayerSlot.Reason</c>; <see cref="Side"/> is the DIS force of the side the seat plays
/// while it holds a unit (0 = not stated: the slot derives it from the offer of the unit). <see cref="Training"/> (DD-039) is where the seat's trainee stands in HROT's training flow
/// (None = the seat has no desk) and <see cref="Trainee"/> his display name (null = nobody checked in).
/// </summary>
public readonly record struct PlayerSlotSnapshot(PlayerSlotState State, int UnitId, double RespawnAt, int Version, string? Reason = null, byte Side = 0, HrotTrainingFlowState Training = HrotTrainingFlowState.None, string? Trainee = null);

/// <summary>What a <see cref="PlayerOffer"/> offers (T-053): a placed unit, a role (a man is spawned for the player) or a spawn area.</summary>
public enum PlayerOfferKind : byte
{
    Unit = 0,
    Role,
    Area,
}

/// <summary>
/// One playable unit (<see cref="Role"/> is its slot name) and the side (DIS force numbering) it belongs to. Appended with the deploy flow (T-053): <see cref="Kind"/>; for a role
/// <see cref="Count"/> men alive of at most <see cref="Max"/> (0 = unlimited) and its <see cref="Kits"/> (names by kit index, "" = unset; null = none); <see cref="Free"/> = no
/// station holds it; for an area <see cref="Outline"/> is its outline in world metres (null = none). Equality compares the lists by value.
/// </summary>
public readonly record struct PlayerOffer(int UnitId, string? Role, int Force, PlayerOfferKind Kind = PlayerOfferKind.Unit, int Count = 0, int Max = 0, bool Free = true,
    IReadOnlyList<string>? Kits = null, IReadOnlyList<HrotVec3>? Outline = null) : IEquatable<PlayerOffer>
{
    public bool Equals(PlayerOffer other) =>
        UnitId == other.UnitId && Role == other.Role && Force == other.Force && Kind == other.Kind && Count == other.Count && Max == other.Max && Free == other.Free
        && SameList(Kits, other.Kits) && SameList(Outline, other.Outline);

    public override int GetHashCode() => HashCode.Combine(UnitId, Role, Force, Kind, Count, Max, Free);

    private static bool SameList<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b)
    {
        int na = a?.Count ?? 0, nb = b?.Count ?? 0;
        if (na != nb)
        {
            return false;
        }

        for (int i = 0; i < na; i++)
        {
            if (!EqualityComparer<T>.Default.Equals(a![i], b![i]))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// One weapon mount of the player's unit as the HUD shows it. <see cref="Weapon"/> is the mount's kind as HROT's HUD names it (RIFLE, MG, CANNON, HANDS ...) and
/// <see cref="AmmoName"/> the loaded round's name (empty = none); <see cref="Magazine"/> -1 = no magazine model, <see cref="LoadedRounds"/> -1 = not stated,
/// <see cref="Max"/> 0 = none stated.
/// </summary>
public readonly record struct PlayerWeapon(
    byte Mount, string Weapon, string AmmoName, long AmmoTypeId, int Rounds, int Max, int Magazine, int LoadedRounds, bool Busy, bool Overheated, int HeatPercent,
    byte RoundCount = 0, byte LoadedIndex = 0, PlayerRound Round0 = default, PlayerRound Round1 = default, PlayerRound Round2 = default, PlayerRound Round3 = default)
{
    /// <summary>The weapon's rounds in the loadout's order (DD-040 D-3): up to 4, held as value fields so a steady frame compares and copies them with no allocation; <see cref="RoundCount"/> says how many are set.</summary>
    public PlayerRound RoundAt(int index) => index switch { 0 => Round0, 1 => Round1, 2 => Round2, 3 => Round3, _ => default };
}

/// <summary>One round of a weapon's loadout (DD-040 D-3), in the loadout's order: its name (HROT's <c>HudWords.RoundName</c>, the rule <see cref="PlayerWeapon.AmmoName"/> uses), type id and rounds left.</summary>
public readonly record struct PlayerRound(string Name, long AmmoTypeId, int Count);

/// <summary>
/// One entry of HROT's offered-verb list for the unit's use target (<c>OperatorUseActions.For</c>), in HROT's order (the first is the primary). <see cref="Verb"/> and
/// <see cref="Reason"/> are HROT's <c>UseVerbKind</c> / <c>UseReason</c> as the pivot's enums (mapped by member name, T-080); <see cref="Reason"/> says why an unavailable verb is refused (Unknown when
/// HROT states no reason). <see cref="HoldOnly"/> = shown on a hold list only, never sent by a tap.
/// </summary>
public readonly record struct PlayerUseAction(HrotUseVerb Verb, string Label, bool Available, HrotUseReason Reason, bool HoldOnly);

/// <summary>
/// The data a HUD needs about the player's own unit: health, ammunition per weapon mount, what the use key does now and the verdict of the last press, the fire mode and
/// spread of the selected weapon, and the aircraft warnings. HROT's enumerations are the pivot's enums (T-080, mapped by member name): <see cref="FireMode"/> (Sight, Lock),
/// <see cref="UseOutcome"/>, <see cref="UseReason"/>, <see cref="RadarWarning"/> (the warning receiver level) and <see cref="MissileSeeker"/>. Bearings are degrees, 0 = north,
/// clockwise; <see cref="MissileTimeToImpactS"/> is the time left at the moment of reading.
/// <see cref="UseVerbKind"/> is HROT's use verb (None = none), the same verb as the number <see cref="UseVerb"/> (DD-020 3.3).
/// <see cref="Actions"/> is the whole offered-verb list for the use target in HROT's order (null / empty = none; DD-029 D-3).
/// <see cref="Seat"/> (0 none, 1 driver or pilot, 2 gunner - the DPS <c>Seat</c> numbers) and <see cref="SeatCount"/> are HROT's seat rule (<c>SeatSwitch</c>) read for the unit (DD-040 D-2).
/// </summary>
public readonly record struct PlayerUnitStatus(
    double Health, double HealthMax, IReadOnlyList<PlayerWeapon> Ammo, byte UseVerb, int UseTarget, byte ActiveMount = 0, HrotFireMode FireMode = HrotFireMode.Sight, string UseLabel = "",
    byte UseSeq = 0, HrotUseOutcome UseOutcome = HrotUseOutcome.None, HrotUseReason UseReason = HrotUseReason.Unknown, float SpreadRad = 0f, HrotRadarWarningLevel RadarWarning = HrotRadarWarningLevel.None, float RadarBearingDeg = 0f, bool MissileLaunch = false,
    float MissileBearingDeg = 0f, float MissileTimeToImpactS = 0f, HrotMissileSeeker MissileSeeker = HrotMissileSeeker.Unknown, HrotUseVerb UseVerbKind = HrotUseVerb.None, IReadOnlyList<PlayerUseAction>? Actions = null,
    byte Seat = 0, byte SeatCount = 0)
{
    public static PlayerUnitStatus None { get; } = new(0.0, 0.0, Array.Empty<PlayerWeapon>(), 0, 0);
}

/// <summary>
/// One control frame; the fields of the product's operator control frame. <see cref="Seq"/> grows (the newest wins); the press counters
/// (<see cref="ShotSeq"/>, <see cref="CancelSeq"/>, <see cref="AmmoSeq"/>, <see cref="UseSeq"/>) are passed through unchanged. DD-040: <see cref="SeatSeq"/> is the seat press counter (a change moves the seat to the vehicle's next seat; the station
/// acts on it, it is not forwarded), <see cref="RoundPickSeq"/> / <see cref="RoundPickSlot"/> / <see cref="RoundPickIndex"/> the round pick (forwarded into HROT's operator frame). <see cref="Lean"/> is 0 none,
/// 1 left, 2 right; <see cref="Stance"/> is the wanted stance + 1 (0 = no request).
/// DD-048: <see cref="SmokeSeq"/> is the display smoke press counter - a change asks the node that moves <see cref="SmokeTarget"/> (network id; 0 = the seat's vehicle) to switch it <see cref="SmokeOn"/> in <see cref="SmokeRgba"/> (0xRRGGBBAA; 0 = the aircraft's own colour).
/// <see cref="Verb"/> is the use verb the client asked for as the pivot's enum (None = use the number <see cref="UseVerb"/>); the host maps it to HROT's verb by member name and answers NotOffered for one HROT has no such verb for (DD-020 3.3, T-081).
/// </summary>
public readonly record struct PlayerControl(
    uint Seq, float Forward, float Lateral, float Steer, float Yaw, float Vertical, byte Gait, bool Trigger, byte Mount, HrotVec3 AimPoint, byte Stance,
    byte ShotSeq, byte CancelSeq, byte AmmoSeq, int ShotTarget, byte UseSeq, byte UseVerb, int UseTarget, float Lean, bool Binoculars, HrotVec3 LookFrom,
    HrotVec3 LookDir, byte FirePref, HrotUseVerb Verb = HrotUseVerb.None, int ViewedDevice = 0, IReadOnlyList<DevicePress>? DevicePresses = null,
    byte SeatSeq = 0, byte RoundPickSeq = 0, byte RoundPickSlot = 0, byte RoundPickIndex = 0,
    byte SmokeSeq = 0, int SmokeTarget = 0, bool SmokeOn = false, uint SmokeRgba = 0);

/// <summary>
/// One element of a device's HUD the client pressed (DD-037): <see cref="PressCount"/> is a wrapping COUNTER per (device, kind, element); the station presses the difference to the count it last applied. <see cref="DeviceId"/> is the
/// device's network id, <see cref="Element"/> the index within <see cref="Kind"/>.
/// </summary>
public readonly record struct DevicePress(int DeviceId, HrotDeviceElementKind Kind, byte Element, byte PressCount);

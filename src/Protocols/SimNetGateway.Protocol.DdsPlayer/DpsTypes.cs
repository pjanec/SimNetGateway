using CycloneDDS.Schema;

namespace SimNetGateway.Protocol.DdsPlayer;

// Enumerations of the DPS contract (DD-017 3.3-3.10). Every value 0 is the "unknown / none" value, so a field the simulation
// does not provide yet is sent as 0. Values are only ever appended.
// IDL enumerators share one scope per module, so every enumerator carries its enum's name as a prefix (StanceCrouched).

public enum Domain : byte { DomainOther = 0, DomainPerson, DomainGround, DomainAir, DomainSurface, DomainSubsurface, DomainMunition, DomainAnimal }

public enum SessionMode : byte { SessionModeLive = 0, SessionModePaused, SessionModeReplay }

public enum Stance : byte { StanceStanding = 0, StanceCrouched, StanceProne }

public enum WeaponPosture : byte { WeaponPostureAtEase = 0, WeaponPostureReady, WeaponPostureAimed }

public enum HeldItem : byte { HeldItemNone = 0, HeldItemWeapon, HeldItemThrowable, HeldItemPhone, HeldItemBinoculars, HeldItemBag }

/// <summary>What a held weapon looks like, the producer's own drawing vocabulary (finer than an observer's "rifle"): a machine gun, an RPG and a missile tube are named, not filed under Rifle.</summary>
public enum HeldLook : byte
{
    HeldLookRifle = 0, HeldLookPistol, HeldLookMachineGun, HeldLookScopedRifle, HeldLookRpg, HeldLookMissileTube, HeldLookManpads, HeldLookMortar, HeldLookBow, HeldLookCrossbow,
}

/// <summary>What a held weapon's colour must tell the truth about: a toy fires nothing (drawn orange), a less-lethal launcher fires only non-lethal rounds (a yellow band).</summary>
public enum HeldMarking : byte { HeldMarkingNone = 0, HeldMarkingToy, HeldMarkingLessLethal }

/// <summary>What a cloud is made of: tear gas irritates every person inside and thins sight, smoke blocks sight and is harmless.</summary>
public enum CloudKind : byte { CloudKindNone = 0, CloudKindTearGas, CloudKindSmoke }

/// <summary>Which laid bridge a <see cref="Deck"/> is (DD-035): the assault span a bridge layer launches, or the floating span (pontoon bays); Unknown = a deck of a type this contract does not name.</summary>
public enum DeckKind : byte { DeckKindUnknown = 0, DeckKindAssault, DeckKindFloating }

/// <summary>One quad of a laid bridge's deck (DD-035): the slab you drive on, or a ramp down to the ground at one end.</summary>
public enum DeckPartKind : byte { DeckPartKindDeck = 0, DeckPartKindRamp }

/// <summary>What a bridge-laying vehicle does with its span (DD-035): none (every other vehicle, and an engineer whose span is laid), carrying it, laying it out, recovering it.</summary>
public enum BridgeLayer : byte { BridgeLayerNoSpan = 0, BridgeLayerCarried, BridgeLayerLaying, BridgeLayerRecovering }

public enum Gesture : byte
{
    GestureNone = 0, GestureHandsUp, GestureFistRaised, GestureHoldSign, GestureWaving, GestureThrowing, GestureWarning,
    GestureIdleSmoking, GestureIdleShiftWeight, GestureIdleStretch, GestureIdleLookAbout,
    /// <summary>DD-051: a civilian running clear in panic, hands over the head.</summary>
    GesturePanicRun,
    /// <summary>DD-051: a medic kneeling over a casualty.</summary>
    GestureTreating,
    /// <summary>DD-051: a witness phoning it in.</summary>
    GesturePhoneCall,
    /// <summary>DD-052: in custody, hands cuffed behind the back.</summary>
    GestureCuffed,
    /// <summary>DD-051 section 12: his turn in a calm talk.</summary>
    GestureTalking,
    /// <summary>DD-051 section 12: arguing, pointing angrily at the other.</summary>
    GesturePointing,
    /// <summary>DD-051 section 12: arguing, yelling at the other.</summary>
    GestureYelling,
    /// <summary>DD-051 section 12: sitting on a bench.</summary>
    GestureSitting,
    /// <summary>DD-051 section 12: sitting, his turn in a talk.</summary>
    GestureSittingTalking,
}

public enum Injury : byte { InjuryOk = 0, InjuryWounded, InjuryIncapacitated, InjuryDead }

public enum ActionKind : byte
{
    ActionKindNone = 0, ActionKindEmbark, ActionKindDisembark, ActionKindOpenDoor, ActionKindCloseDoor, ActionKindLockDoor,
    ActionKindUnlockDoor, ActionKindBreachDoor, ActionKindPickUpCasualty, ActionKindPutDownCasualty, ActionKindPickUpRound,
    ActionKindEject,
}

public enum ActionState : byte { ActionStateNone = 0, ActionStateRunning, ActionStateSuccess, ActionStateFailure }

public enum SeatRole : byte { SeatRoleNone = 0, SeatRoleDriver, SeatRoleGunner, SeatRoleCommander, SeatRolePassenger, SeatRoleStation }

public enum CarryMode : byte { CarryModeNone = 0, CarryModeCarried, CarryModeDragged, CarryModeStretcher }

/// <summary>How a man sits in a vehicle seat; Unknown = not named or no seat.</summary>
public enum SeatPose : byte { SeatPoseUnknown = 0, SeatPoseSit, SeatPoseSitLegsOut, SeatPoseStand, SeatPoseKneel, SeatPoseRide }

/// <summary>How a man is held, or what he carries (the producer's carriage rule); None = free or seated.</summary>
public enum CarryRole : byte
{
    CarryRoleNone = 0, CarryRoleCarried, CarryRoleDragged, CarryRoleOnStretcher, CarryRoleCarrying, CarryRoleDragging,
    CarryRoleStretcherFront, CarryRoleStretcherRear, CarryRoleTeamLoadFront, CarryRoleTeamLoadRear,
}

public enum SlotState : byte { SlotStateWaiting = 0, SlotStateObserving, SlotStateChoosing, SlotStateRequesting, SlotStateSpawning, SlotStateTakingControl, SlotStatePlaying, SlotStateDead }

/// <summary>What a <see cref="JoinRequest"/> asks for. Role is answered in a later delivery step (DD-017 3.2b).</summary>
public enum JoinKind : byte { JoinKindObserve = 0, JoinKindUnit, JoinKindRole }

/// <summary>What an <see cref="Offer"/> is: a placed unit, a role, or (T-049) an area a player may spawn in.</summary>
public enum OfferKind : byte { OfferKindUnit = 0, OfferKindRole, OfferKindArea }

public enum GizmoShape : byte { GizmoShapeLineStrip = 0, GizmoShapeArrow, GizmoShapeCircle, GizmoShapePolygon, GizmoShapeBox, GizmoShapeText, GizmoShapeIcon }

/// <summary>Where a gizmo primitive is drawn: in the world (its points are local metres) or on an entity's card (a small screen-space canvas above the entity, DD-024).</summary>
public enum GizmoSpace : byte { GizmoSpaceWorld = 0, GizmoSpaceEntityCard, GizmoSpaceViewCanvas }

/// <summary>ViewCanvas text only (DD-037): which point of the glyphs <c>Points[0]</c> is. Left = the text starts at the point, Centre = it is centred on it, Right = it ends at it.</summary>
public enum GizmoTextAlign : byte { GizmoTextAlignLeft = 0, GizmoTextAlignCentre, GizmoTextAlignRight }

/// <summary>ViewCanvas text only (DD-037): how the glyphs are set off the picture. Plain = bare glyphs; Halo = a dark halo round them; HaloBold = Halo with the glyphs thickened.</summary>
public enum GizmoTextStyle : byte { GizmoTextStylePlain = 0, GizmoTextStyleHalo, GizmoTextStyleHaloBold }

/// <summary>The condition of a vehicle part (intact, damaged or destroyed).</summary>
public enum PartCondition : byte { PartConditionIntact = 0, PartConditionDamaged, PartConditionDestroyed }

/// <summary>How a vehicle was destroyed (the producer's destruction kinds): None = not destroyed; Unknown = destroyed in a way this contract does not name; Crushed = driven over, draw it flat (appended).</summary>
public enum KillKind : byte { KillKindNone = 0, KillKindKnockedOut, KillKindBurntOut, KillKindCatastrophic, KillKindUnknown, KillKindCrushed }

/// <summary>The effect's category; None = a kind this contract does not name (the effect's TKB <c>EffectType</c> still identifies it).</summary>
public enum EffectKind : byte { EffectKindNone = 0, EffectKindMuzzleFlash, EffectKindExplosion, EffectKindGroundMark, EffectKindWreckFlame, EffectKindWreckSmoke }

public enum EffectSize : byte { EffectSizeUnknown = 0, EffectSizeSmall, EffectSizeMedium, EffectSizeLarge }

public enum EffectSurface : byte { EffectSurfaceUnknown = 0, EffectSurfaceGround, EffectSurfaceWater, EffectSurfaceBuilding, EffectSurfaceVehicle, EffectSurfacePerson, EffectSurfaceAir }

public enum Sex : byte { SexUnknown = 0, SexMale, SexFemale }

public enum AgeClass : byte { AgeClassUnknown = 0, AgeClassChild, AgeClassAdult, AgeClassElder }

/// <summary>A civilian's mode; Unknown = none or a mode this contract does not name.</summary>
public enum CivilianMode : byte
{
    CivilianModeUnknown = 0, CivilianModeRoutine, CivilianModeAlarmed, CivilianModePanic, CivilianModeShelter, CivilianModeInside, CivilianModeCower,
    CivilianModeCasualty, CivilianModeProtest, CivilianModeRiot, CivilianModeDispersing, CivilianModeArmedHostile, CivilianModeGather, CivilianModeSurrender,
    CivilianModeWatch, CivilianModeBrawl,
}

/// <summary>A weapon mount's category; Unknown = none or a category this contract does not name.</summary>
public enum WeaponCategory : byte
{
    WeaponCategoryUnknown = 0, WeaponCategorySmallArms, WeaponCategoryMachineGun, WeaponCategoryAutocannon, WeaponCategoryTankGun, WeaponCategoryAtgm,
    WeaponCategoryMortar, WeaponCategoryGrenade, WeaponCategoryBomb, WeaponCategoryRocket, WeaponCategoryHowitzer, WeaponCategorySam,
    WeaponCategoryCountermeasure, WeaponCategoryAirToAir, WeaponCategoryBow, WeaponCategorySmokeDischarger, WeaponCategoryFlamethrower, WeaponCategoryWaterCannon,
}

/// <summary>The form of a round; Unknown = a shape this contract does not name.</summary>
public enum MunitionShape : byte
{
    MunitionShapeUnknown = 0, MunitionShapeGrenade, MunitionShapeBomb, MunitionShapeShell, MunitionShapeRocket, MunitionShapeMissile, MunitionShapeBullet,
    MunitionShapeAxe, MunitionShapeSpear, MunitionShapeStar, MunitionShapeArrow, MunitionShapeBag,
}

/// <summary>What left a ground heat mark; Unknown = no mark or a kind this contract does not name.</summary>
public enum HeatMarkKind : byte { HeatMarkKindUnknown = 0, HeatMarkKindVehicleStand, HeatMarkKindBurnedArea, HeatMarkKindBodyImprint }

/// <summary>The hottest end of a heat mark; Unknown = none or not named.</summary>
public enum HeatMarkEnd : byte { HeatMarkEndUnknown = 0, HeatMarkEndFront, HeatMarkEndRear }

/// <summary>What an entity's heat source is doing (DD-038; the producer's <c>HeatSourceState</c>): an engine is Off, Idle, Running or Dead, a body Standing or Moving; None = never decided (the entity is cold).</summary>
public enum HeatSourceKind : byte { HeatSourceKindNone = 0, HeatSourceKindOff, HeatSourceKindIdle, HeatSourceKindRunning, HeatSourceKindDead, HeatSourceKindStanding, HeatSourceKindMoving }

/// <summary>The size of a heat source (DD-038; the producer's <c>ThermalPowerClass</c>): how long a ground mark it leaves stays warm; Unknown = none stated.</summary>
public enum HeatPowerClass : byte { HeatPowerClassUnknown = 0, HeatPowerClassCar, HeatPowerClassTruck, HeatPowerClassTank, HeatPowerClassAircraft }

/// <summary>How the selected weapon's trigger works: Sight = each round goes where the crosshair points, Lock = a press holds the point.</summary>
public enum FireMode : byte { FireModeSight = 0, FireModeLock }

/// <summary>Which seat of a vehicle the player holds (DD-040 D-2): the driver (or pilot) seat is the vehicle itself, Gunner a man in an operating seat; None = not in a vehicle.</summary>
public enum Seat : byte { SeatNone = 0, SeatDriver, SeatGunner }

/// <summary>The brain's answer to the last use press; None = no answer yet.</summary>
public enum UseOutcome : byte { UseOutcomeNone = 0, UseOutcomeRunning, UseOutcomeDone, UseOutcomeRefused }

/// <summary>Why a use press was refused; Unknown = a reason this contract does not name.</summary>
public enum UseReason : byte
{
    UseReasonUnknown = 0, UseReasonOk, UseReasonOutOfReach, UseReasonLocked, UseReasonDoorRefuses, UseReasonNotDown, UseReasonSeatTaken, UseReasonUnfit,
    UseReasonCarrying, UseReasonNothingToDo, UseReasonFailed, UseReasonOtherSide, UseReasonHoldsOn,
}

/// <summary>What the aircraft's radar warning receiver says.</summary>
public enum RadarWarningLevel : byte { RadarWarningLevelNone = 0, RadarWarningLevelSearched, RadarWarningLevelTracked }

/// <summary>A missile's seeker; Unknown = a kind this contract does not name.</summary>
public enum MissileSeeker : byte
{
    MissileSeekerUnknown = 0, MissileSeekerUnguided, MissileSeekerCommand, MissileSeekerFireAndForget, MissileSeekerInfraRed, MissileSeekerRadar,
}

/// <summary>Who a player message is for; Unknown = an address this contract does not name.</summary>
public enum MessageAddress : byte { MessageAddressUnknown = 0, MessageAddressAll, MessageAddressSide, MessageAddressStation, MessageAddressUnit, MessageAddressInstructor }

/// <summary>What a rule entity is.</summary>
public enum ObjectiveRole : byte { ObjectiveRoleUnknown = 0, ObjectiveRoleObjective, ObjectiveRoleMeasure, ObjectiveRoleTrigger }

/// <summary>The lifecycle of an objective.</summary>
public enum ObjectiveState : byte
{
    ObjectiveStateUnknown = 0, ObjectiveStatePending, ObjectiveStateActive, ObjectiveStateAchieved, ObjectiveStateFailed, ObjectiveStateInactive, ObjectiveStateSkipped,
}

/// <summary>Where a trigger is in its state machine.</summary>
public enum TriggerState : byte
{
    TriggerStateUnknown = 0, TriggerStateDisarmed, TriggerStateArmed, TriggerStateHolding, TriggerStateWaiting, TriggerStateActing, TriggerStateFired, TriggerStateCooldown,
    TriggerStateDone,
}

/// <summary>Where the exercise is.</summary>
public enum ExercisePhase : byte { ExercisePhaseUnknown = 0, ExercisePhaseRunning, ExercisePhaseClosing, ExercisePhaseEnded }

/// <summary>How a side came out; None = not decided or a value this contract does not name.</summary>
public enum SideOutcome : byte { SideOutcomeNone = 0, SideOutcomeWin, SideOutcomeLose, SideOutcomeDraw }

/// <summary>What an animal is doing; Unknown = a mode this contract does not name.</summary>
public enum AnimalMode : byte
{
    AnimalModeUnknown = 0, AnimalModeCalm, AnimalModeAlert, AnimalModeFlee, AnimalModeRecover, AnimalModeRest, AnimalModeGuard, AnimalModeCrouch,
}

/// <summary>A flock's mode; Unknown = not a flock or a mode this contract does not name.</summary>
public enum FlockMode : byte { FlockModeUnknown = 0, FlockModeFlying, FlockModeLanded, FlockModePerched }

/// <summary>What kind of hole a wall breach is: a Hole is a gap to see or shoot through, a Passage is one to walk through; Unknown = a kind this contract does not name.</summary>
public enum BreachKind : byte { BreachKindUnknown = 0, BreachKindHole, BreachKindPassage }

/// <summary>What made a breach (or collapsed a building), in the simulation's order (DD-034); Unknown = not recorded (an old save) or a cause this contract does not name.</summary>
public enum BreachCause : byte { BreachCauseUnknown = 0, BreachCauseDetonation, BreachCauseRam, BreachCauseBlade, BreachCausePush }

/// <summary>A crater's size class (the simulation's: its radius against its large-crater limit); Unknown = a class this contract does not name.</summary>
public enum CraterKind : byte { CraterKindUnknown = 0, CraterKindSmall = 1, CraterKindLarge = 2 }

/// <summary>What an ambient mover is.</summary>
public enum MoverKind : byte { MoverKindUnknown = 0, MoverKindCar, MoverKindPedestrian }

/// <summary>Where an ambient mover comes from (any simulator's traffic or crowd can feed the contract).</summary>
public enum MoverSource : byte { MoverSourceUnknown = 0, MoverSourceSumo }

/// <summary>A signal head's lamp (0 = off or unknown).</summary>
public enum TrafficLightState : byte { TrafficLightStateOff = 0, TrafficLightStateRed, TrafficLightStateYellow, TrafficLightStateGreen }

/// <summary>What a suggested camera view comes from: the film director's shot, the follow camera on a unit, or the operator's own camera. None = no suggestion.</summary>
public enum ViewSource : byte { ViewSourceNone = 0, ViewSourceDirector, ViewSourceFollow, ViewSourceOperator }

/// <summary>How the suggested camera sits: Free (no binding), Orbit (around a target), Eyes, Shoulder, Chase, Fixed (a scripted camera key); Unknown = a mode this contract does not name.</summary>
public enum ViewMode : byte { ViewModeUnknown = 0, ViewModeFree, ViewModeOrbit, ViewModeEyes, ViewModeShoulder, ViewModeChase, ViewModeFixed }

/// <summary>The band of a man's mind-state bar (<see cref="EntityStatus.MindBand"/>): Calm, Nervous and Broken for a soldier (by his stress against his breaking point), Fear for a civilian; None = nothing to show.</summary>
public enum MindBand : byte { MindBandNone = 0, MindBandCalm, MindBandNervous, MindBandBroken, MindBandFear }

/// <summary>What a round did to a surface of the static world (the producer's impact kind): it Entered a piece it passes through, Left it, or Stopped on it.</summary>
public enum ImpactKind : byte { ImpactKindUnknown = 0, ImpactKindEntered, ImpactKindLeft, ImpactKindStopped }

// ---- DD-020 3.3: producer-neutral enumerations (replace raw numbers; the old fields stay, equal and superseded) ----------------------------------------------

/// <summary>What the use action of a player's unit does (the use key): None = no action available, or one this contract does not name.</summary>
public enum UseVerb : byte
{
    UseVerbNone = 0, UseVerbOpenDoor, UseVerbCloseDoor, UseVerbLockDoor, UseVerbUnlockDoor, UseVerbBreachDoor, UseVerbDrag, UseVerbCarry, UseVerbPutDown,
    UseVerbDrive, UseVerbPilot, UseVerbBoard, UseVerbMan, UseVerbGetOut, UseVerbTake, UseVerbPickUpRound, UseVerbDrop, UseVerbTakeBag, UseVerbPullOut,
}

/// <summary>The part of a body a hit landed on (a man's, and from T-099 a vehicle's, weapon system's or aircraft's); Unknown = not stated or a part this contract does not name.</summary>
public enum BodyPart : byte
{
    BodyPartUnknown = 0, BodyPartHead, BodyPartTorso, BodyPartUpperArmL, BodyPartForearmL, BodyPartUpperArmR, BodyPartForearmR,
    BodyPartThighL, BodyPartShinL, BodyPartThighR, BodyPartShinR,
    // T-099 (DD-039 section 10): a vehicle's, weapon system's and aircraft's parts, appended; the struck body's kind says which table a part is from
    BodyPartVehicleHull, BodyPartVehicleTurret, BodyPartVehicleGun, BodyPartVehicleRunningGearL, BodyPartVehicleRunningGearR, BodyPartVehicleEngine,
    BodyPartWeaponMount, BodyPartWeaponTraverse, BodyPartWeaponWeapon,
    BodyPartAircraftFuselage, BodyPartAircraftCockpit, BodyPartAircraftWing, BodyPartAircraftEngine, BodyPartAircraftTail, BodyPartAircraftTurret, BodyPartAircraftGun, BodyPartAircraftStores,
}

/// <summary>The frame a hit mark's metre point (<c>BodyX/Y/Z</c>) is in (T-099): Unknown = no metre point (a person's marks, or a part the plan does not have); Body = the body's own frame (x forward, y left, z up, origin at its position);
/// Turret = the turret's frame at zero traverse (the body's axes, origin on the turret's pivot); Gun = the gun's frame at zero traverse and elevation (the body's axes, origin on its trunnion).</summary>
public enum MarkFrame : byte { MarkFrameUnknown = 0, MarkFrameBody, MarkFrameTurret, MarkFrameGun }

/// <summary>How fast a walking unit moves on the forward axis: Walk = at most the unit's walking speed, Run = up to its top speed; Unknown = not stated.</summary>
public enum Gait : byte { GaitUnknown = 0, GaitWalk, GaitRun }

/// <summary>The stance a player asks for; None = no request (the unit keeps its stance).</summary>
public enum StanceRequest : byte { StanceRequestNone = 0, StanceRequestStanding, StanceRequestCrouched, StanceRequestProne }

/// <summary>What kind of movable part an <see cref="Articulation"/> is; Unknown = a kind this contract does not name.</summary>
public enum ArticulationKind : byte { ArticulationKindUnknown = 0, ArticulationKindTurret }

// ---- DD-022 3h: round 7 (clock, steps, client world, rendering) ---------------------------------------------------------------------------------------------

/// <summary>How the simulation clock runs: Continuous (a formula over wall time) or Stepped (held, moved only by steps; paused = Stepped with no steps).</summary>
public enum ClockMode : byte { ClockModeUnknown = 0, ClockModeContinuous, ClockModeStepped }

/// <summary>A client's state with respect to the world the station presents.</summary>
public enum ClientWorldState : byte { ClientWorldStateUnknown = 0, ClientWorldStateLoading, ClientWorldStateReady, ClientWorldStateFailed }

/// <summary>What a render job produces: a Movie (every frame of a reel) or Stills (single frames).</summary>
public enum RenderKind : byte { RenderKindUnknown = 0, RenderKindMovie, RenderKindStills }

/// <summary>The state of a render job.</summary>
public enum RenderState : byte { RenderStateUnknown = 0, RenderStateStarting, RenderStateRunning, RenderStateDone, RenderStateFailed, RenderStateCancelled }

/// <summary>
/// What a film frame is: a Scene to render, Silence (a title card; silence in the soundtrack), or a Repeat (slow motion past one frame per step: the previous scene frame's picture again,
/// the station's side copies the file and the client only advances its soundtrack by one frame; DD-022 P-7, appended).
/// </summary>
public enum FrameKind : byte { FrameKindUnknown = 0, FrameKindScene, FrameKindSilence, FrameKindRepeat }

/// <summary>The outcome of a frame or of a job's result.</summary>
public enum FrameStatus : byte { FrameStatusUnknown = 0, FrameStatusWritten, FrameStatusFailed }

/// <summary>Where a frame's subtitle sits.</summary>
public enum SubtitlePosition : byte { SubtitlePositionUnknown = 0, SubtitlePositionBottom, SubtitlePositionTop, SubtitlePositionCentre }

/// <summary>What a <see cref="FilmGraphic"/> draws: a Ring, an Arrow, a Route, an Area or a Label.</summary>
public enum FilmGraphicKind : byte { FilmGraphicKindUnknown = 0, FilmGraphicKindRing, FilmGraphicKindArrow, FilmGraphicKindRoute, FilmGraphicKindArea, FilmGraphicKindLabel }

/// <summary>A report's kind (DD-026): the six doctrinal reports.</summary>
public enum ReportKind : byte { ReportKindNone = 0, ReportKindContact, ReportKindSpot, ReportKindSitrep, ReportKindLace, ReportKindProgress, ReportKindRequest }

/// <summary>The size of a reported element.</summary>
public enum ElementSize : byte { ElementSizeUnknown = 0, ElementSizeIndividual, ElementSizeTeam, ElementSizeSquad, ElementSizePlatoon }

/// <summary>What a reported element is doing.</summary>
public enum ElementActivity : byte { ElementActivityUnknown = 0, ElementActivityFiring, ElementActivityMoving, ElementActivityStatic, ElementActivityWithdrawing, ElementActivitySurrendering }

/// <summary>A status colour (strength, ammunition): green, amber, red, black.</summary>
public enum StatusColour : byte { StatusColourUnknown = 0, StatusColourGreen, StatusColourAmber, StatusColourRed, StatusColourBlack }

/// <summary>A weather's precipitation.</summary>
public enum PrecipitationKind : byte { PrecipitationKindNone = 0, PrecipitationKindDrizzle, PrecipitationKindRain, PrecipitationKindSnow, PrecipitationKindSleet, PrecipitationKindHail }

/// <summary>The sensor a view shows through (DD-037): the plain eye (day), image-intensifier night vision, thermal. The producer's own <c>ViewSensor</c>, which the one laser visibility rule is keyed by.</summary>
public enum ViewSensor : byte { ViewSensorEye = 0, ViewSensorNightVision, ViewSensorThermal }

/// <summary>What a device's input element is (DD-037): a momentary button, a latching switch, an axis. the producer's <c>DeviceElementKind</c>.</summary>
public enum DeviceElementKind : byte { DeviceElementKindButton = 0, DeviceElementKindSwitch, DeviceElementKindAxis }

/// <summary>The mouse-wheel notch that presses a button element (DD-037): None, Up or Down.</summary>
public enum DeviceWheelRole : byte { DeviceWheelRoleNone = 0, DeviceWheelRoleUp, DeviceWheelRoleDown }

/// <summary>The icon of a view source (DD-037; the producer's <c>SourceGlyph</c>): the client maps it to its own glyph.</summary>
public enum SourceGlyph : byte { SourceGlyphEye = 0, SourceGlyphBinoculars, SourceGlyphCrosshairs, SourceGlyphVideo, SourceGlyphRocket }

/// <summary>How a HUD button is drawn and whether it takes a click (DD-037): Lit = its element is active, Disabled = the device would do nothing with it now (a click is still the device's to refuse).</summary>
public enum PanelButtonState : byte { PanelButtonStateNormal = 0, PanelButtonStateLit, PanelButtonStateDisabled }

/// <summary>Whether a target moves (DD-039): Static is never hidden by its mechanism; PopUp rises and falls on a schedule or when struck. The producer's <c>TargetMechanism.Kind</c>.</summary>
public enum TargetKind : byte { TargetKindStatic = 0, TargetKindPopUp }

/// <summary>Why a pop-up target last went down (DD-039): None (it has not), Hit (a round struck it) or Timeout (its exposure ran out). The producer's <c>TargetMechanism.DownReason</c>.</summary>
public enum TargetDownReason : byte { TargetDownReasonNone = 0, TargetDownReasonHit, TargetDownReasonTimeout }

/// <summary>What left a mark on a body (DD-039). The producer's <c>HitMarkKind</c>.</summary>
public enum HitMarkKind : byte { HitMarkKindUnknown = 0, HitMarkKindBullet, HitMarkKindFragment, HitMarkKindBurn, HitMarkKindPenetration, HitMarkKindArrow, HitMarkKindBolt }

/// <summary>
/// Where a seat's trainee stands in the producer's training flow (DD-039), its own <c>TrainingFlowState</c>: None = the seat has no desk (it is a game player); Idle = waiting for a check-in at the desk; WaitingLive = checked in, waiting for the
/// instructor's scenario; Spawning / Running / OnSite = he is deployed and plays; Debriefing, Saving, Unloading = the run is over.
/// </summary>
public enum TrainingFlowState : byte
{
    TrainingFlowStateNone = 0, TrainingFlowStateIdle, TrainingFlowStateChoosing, TrainingFlowStateBriefing, TrainingFlowStateLoading, TrainingFlowStateWaitingLive, TrainingFlowStateSpawning, TrainingFlowStateRunning,
    TrainingFlowStateDebriefing, TrainingFlowStateSaving, TrainingFlowStateUnloading, TrainingFlowStateOnSite,
}

/// <summary>A door's state (DD-041). The producer's <c>TerrainDoorState</c>: Closed, Open, Locked (a closed door that will not open: draw it as Closed), Destroyed (breached: no leaf).</summary>
public enum DoorStateKind : byte { DoorStateKindClosed = 0, DoorStateKindOpen, DoorStateKindLocked, DoorStateKindDestroyed }

/// <summary>What a scenario terrain part is (DD-036, T-087): the world file's feature kinds, expanded. Appendable.</summary>
public enum TerrainPartKind : byte
{
    TerrainPartKindUnknown = 0, TerrainPartKindWall, TerrainPartKindFence, TerrainPartKindWater, TerrainPartKindForest, TerrainPartKindScrub, TerrainPartKindOpen,
    TerrainPartKindSlab, TerrainPartKindRamp, TerrainPartKindBuilding, TerrainPartKindTree, TerrainPartKindRemovedBuilding,
    TerrainPartKindBuried,
}

/// <summary>What an opening of a <see cref="BuildingPanel"/> is (DD-044): a door (<see cref="BuildingOpening.DoorKey"/> names its <see cref="DoorState"/>), a window, or a gap (a breach-free hole with no leaf). Appendable.</summary>
public enum BuildingOpeningKind : byte { BuildingOpeningKindUnknown = 0, BuildingOpeningKindDoor, BuildingOpeningKindWindow, BuildingOpeningKindGap }

/// <summary>What a <see cref="BuildingWalkable"/> is (DD-044): a storey's floor slab, or a stair / ramp. Appendable.</summary>
public enum BuildingWalkableKind : byte { BuildingWalkableKindUnknown = 0, BuildingWalkableKindSlab, BuildingWalkableKindRamp }

/// <summary>What a man is crossing (DD-045): the producer's <c>TraversalKind</c>. Walk = no crossing. Climb = over a trench's lip, Ladder = up or down a ladder, EnterVehicle / ExitVehicle = through a vehicle's door (DD-053); the others are appendable and not sent for a man today. Appendable.</summary>
public enum TraversalKind : byte
{
    TraversalKindWalk = 0, TraversalKindJump, TraversalKindClimb, TraversalKindDoor, TraversalKindFly, TraversalKindLadder, TraversalKindVault, TraversalKindLift, TraversalKindOverSide,
    /// <summary>DD-053: in through a vehicle's door, from the door point on the ground to the seat.</summary>
    TraversalKindEnterVehicle,
    /// <summary>DD-053: out through the door, from the seat to the door point.</summary>
    TraversalKindExitVehicle,
}

/// <summary>The vehicle's own side of the door a man gets in or out by (DD-053).</summary>
public enum VehicleSide : byte { VehicleSideNone = 0, VehicleSideLeft, VehicleSideRight }

/// <summary>What a blow is struck with (DD-052), the producer's kinds. Appendable.</summary>
public enum MeleeWeapon : byte { MeleeWeaponFist = 0, MeleeWeaponBaton, MeleeWeaponKnife, MeleeWeaponBite }

/// <summary>What a liquid stream throws (DD-050), the producer's kinds. Appendable.</summary>
public enum StreamKind : byte { StreamKindFlame = 0, StreamKindWater }

/// <summary>Where a liquid stream came down (DD-050), the producer's kinds. Appendable.</summary>
public enum StreamLanding : byte { StreamLandingNone = 0, StreamLandingGround, StreamLandingWall, StreamLandingInside, StreamLandingAim, StreamLandingWater }

/// <summary>How a man comes down (DD-047): the producer's <c>DescentKind</c>; None = he is not coming down. Appendable.</summary>
public enum DescentKind : byte { DescentKindNone = 0, DescentKindFastRope, DescentKindStaticLine, DescentKindFreeFall, DescentKindEjection, DescentKindCargoDrop }

/// <summary>The phase of a descent (DD-047), the producer's <c>DescentPhase</c>: the animation key (see the client guide's pose table). Appendable.</summary>
public enum DescentPhase : byte
{
    DescentPhaseExit = 0, DescentPhaseGrip, DescentPhaseSlide, DescentPhaseBrake, DescentPhaseFreeFalling, DescentPhaseDeploying, DescentPhaseCanopy, DescentPhaseFlare, DescentPhaseLanding, DescentPhaseLanded, DescentPhaseFalling,
}

/// <summary>The canopy a jumper flies (DD-047), the producer's <c>CanopyKind</c>. Appendable.</summary>
public enum CanopyKind : byte { CanopyKindNoCanopy = 0, CanopyKindRound, CanopyKindRamAir }

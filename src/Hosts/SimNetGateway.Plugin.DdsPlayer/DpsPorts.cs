using SimNetGateway.Engine;
using SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.Plugin.DdsPlayer;

/// <summary>
/// The outbound ports of the dps side: one per published topic, named "dps.&lt;Topic&gt;". The side declares them (phase 1), its module writes to them, and the
/// plugin binds each to the writer of the runtime's <see cref="DpsTransport"/>.
/// </summary>
internal sealed class DpsPorts
{
    private DpsPorts(GatewayBuilder b)
    {
        Session = b.RequireOutbound<DpsItem<Session>>("dps.Session");
        Entity = b.RequireOutbound<DpsItem<Entity>>("dps.Entity");
        EntityState = b.RequireOutbound<DpsItem<EntityState>>("dps.EntityState");
        EntityStatus = b.RequireOutbound<DpsItem<EntityStatus>>("dps.EntityStatus");
        Articulation = b.RequireOutbound<DpsItem<Articulation>>("dps.Articulation");
        PersonState = b.RequireOutbound<DpsItem<PersonState>>("dps.PersonState");
        PersonAim = b.RequireOutbound<DpsItem<PersonAim>>("dps.PersonAim");
        Appearance = b.RequireOutbound<DpsItem<Appearance>>("dps.Appearance");
        Fire = b.RequireOutbound<DpsItem<Fire>>("dps.Fire");
        Detonation = b.RequireOutbound<DpsItem<Detonation>>("dps.Detonation");
        Effect = b.RequireOutbound<DpsItem<Effect>>("dps.Effect");
        Impact = b.RequireOutbound<DpsItem<Impact>>("dps.Impact");
        Strike = b.RequireOutbound<DpsItem<Strike>>("dps.Strike");
        VehicleLook = b.RequireOutbound<DpsItem<VehicleLook>>("dps.VehicleLook");
        Round = b.RequireOutbound<DpsItem<Round>>("dps.Round");
        MunitionLook = b.RequireOutbound<DpsItem<MunitionLook>>("dps.MunitionLook");
        FlameJet = b.RequireOutbound<DpsItem<FlameJet>>("dps.FlameJet");
        FireSpots = b.RequireOutbound<DpsItem<FireSpots>>("dps.FireSpots");
        LiquidStream = b.RequireOutbound<DpsItem<LiquidStream>>("dps.LiquidStream");
        GroundMarks = b.RequireOutbound<DpsItem<GroundMarks>>("dps.GroundMarks");
        Animal = b.RequireOutbound<DpsItem<Animal>>("dps.Animal");
        BuildingDamage = b.RequireOutbound<DpsItem<BuildingDamage>>("dps.BuildingDamage");
        GroundDamage = b.RequireOutbound<DpsItem<GroundDamage>>("dps.GroundDamage");
        Carried = b.RequireOutbound<DpsItem<Carried>>("dps.Carried");
        Cloud = b.RequireOutbound<DpsItem<Cloud>>("dps.Cloud");
        Deck = b.RequireOutbound<DpsItem<Deck>>("dps.Deck");
        Obstacle = b.RequireOutbound<DpsItem<Obstacle>>("dps.Obstacle");
        Laser = b.RequireOutbound<DpsItem<Laser>>("dps.Laser");
        ThermalModel = b.RequireOutbound<DpsItem<ThermalModel>>("dps.ThermalModel");
        ThermalType = b.RequireOutbound<DpsItem<ThermalType>>("dps.ThermalType");
        ThermalForcing = b.RequireOutbound<DpsItem<ThermalForcing>>("dps.ThermalForcing");
        HeatDrivers = b.RequireOutbound<DpsItem<HeatDrivers>>("dps.HeatDrivers");
        TargetState = b.RequireOutbound<DpsItem<TargetState>>("dps.TargetState");
        TargetHoles = b.RequireOutbound<DpsItem<TargetHoles>>("dps.TargetHoles");
        HitMarks = b.RequireOutbound<DpsItem<HitMarks>>("dps.HitMarks");
        DoorState = b.RequireOutbound<DpsItem<DoorState>>("dps.DoorState");
        SolidCollapse = b.RequireOutbound<DpsItem<SolidCollapse>>("dps.SolidCollapse");
        FelledTrees = b.RequireOutbound<DpsItem<FelledTrees>>("dps.FelledTrees");
        TerrainPart = b.RequireOutbound<DpsItem<TerrainPart>>("dps.TerrainPart");
        HeightPatch = b.RequireOutbound<DpsItem<HeightPatch>>("dps.HeightPatch");
        BuildingPanels = b.RequireOutbound<DpsItem<BuildingPanels>>("dps.BuildingPanels");
        Mover = b.RequireOutbound<DpsItem<Mover>>("dps.Mover");
        MoverTracks = b.RequireOutbound<DpsItem<MoverTracks>>("dps.MoverTracks");
        TrafficLights = b.RequireOutbound<DpsItem<TrafficLights>>("dps.TrafficLights");
        TkbType = b.RequireOutbound<DpsItem<TkbType>>("dps.TkbType");
        ManDowned = b.RequireOutbound<DpsItem<ManDowned>>("dps.ManDowned");
        PlayerMessage = b.RequireOutbound<DpsItem<PlayerMessage>>("dps.PlayerMessage");
        Status = b.RequireOutbound<DpsItem<Status>>("dps.Status");
        Utterance = b.RequireOutbound<DpsItem<Utterance>>("dps.Utterance");
        Report = b.RequireOutbound<DpsItem<Report>>("dps.Report");
        Order = b.RequireOutbound<DpsItem<Order>>("dps.Order");
        Ambience = b.RequireOutbound<DpsItem<Ambience>>("dps.Ambience");
        Weather = b.RequireOutbound<DpsItem<Weather>>("dps.Weather");
        Exercise = b.RequireOutbound<DpsItem<Exercise>>("dps.Exercise");
        View = b.RequireOutbound<DpsItem<View>>("dps.View");
        SimClock = b.RequireOutbound<DpsItem<SimClock>>("dps.SimClock");
        ClockStep = b.RequireOutbound<DpsItem<ClockStep>>("dps.ClockStep");
        ClockJump = b.RequireOutbound<DpsItem<ClockStep>>("dps.ClockJump");
    }

    public IOutboundChannel<DpsItem<Session>> Session { get; }

    public IOutboundChannel<DpsItem<Entity>> Entity { get; }

    public IOutboundChannel<DpsItem<EntityState>> EntityState { get; }

    public IOutboundChannel<DpsItem<EntityStatus>> EntityStatus { get; }

    public IOutboundChannel<DpsItem<Articulation>> Articulation { get; }

    public IOutboundChannel<DpsItem<PersonState>> PersonState { get; }

    public IOutboundChannel<DpsItem<PersonAim>> PersonAim { get; }

    public IOutboundChannel<DpsItem<Appearance>> Appearance { get; }

    public IOutboundChannel<DpsItem<Fire>> Fire { get; }

    public IOutboundChannel<DpsItem<Detonation>> Detonation { get; }

    public IOutboundChannel<DpsItem<Effect>> Effect { get; }

    public IOutboundChannel<DpsItem<Impact>> Impact { get; }
    public IOutboundChannel<DpsItem<Strike>> Strike { get; }

    public IOutboundChannel<DpsItem<VehicleLook>> VehicleLook { get; }

    public IOutboundChannel<DpsItem<Round>> Round { get; }

    public IOutboundChannel<DpsItem<MunitionLook>> MunitionLook { get; }

    public IOutboundChannel<DpsItem<FlameJet>> FlameJet { get; }

    public IOutboundChannel<DpsItem<FireSpots>> FireSpots { get; }
    public IOutboundChannel<DpsItem<LiquidStream>> LiquidStream { get; }

    public IOutboundChannel<DpsItem<GroundMarks>> GroundMarks { get; }

    public IOutboundChannel<DpsItem<Animal>> Animal { get; }

    public IOutboundChannel<DpsItem<BuildingDamage>> BuildingDamage { get; }

    public IOutboundChannel<DpsItem<GroundDamage>> GroundDamage { get; }

    public IOutboundChannel<DpsItem<Carried>> Carried { get; }

    public IOutboundChannel<DpsItem<Cloud>> Cloud { get; }
    public IOutboundChannel<DpsItem<Deck>> Deck { get; }
    public IOutboundChannel<DpsItem<Obstacle>> Obstacle { get; }
    public IOutboundChannel<DpsItem<Laser>> Laser { get; }
    public IOutboundChannel<DpsItem<ThermalModel>> ThermalModel { get; }
    public IOutboundChannel<DpsItem<ThermalType>> ThermalType { get; }
    public IOutboundChannel<DpsItem<ThermalForcing>> ThermalForcing { get; }
    public IOutboundChannel<DpsItem<HeatDrivers>> HeatDrivers { get; }
    public IOutboundChannel<DpsItem<TargetState>> TargetState { get; }
    public IOutboundChannel<DpsItem<TargetHoles>> TargetHoles { get; }
    public IOutboundChannel<DpsItem<HitMarks>> HitMarks { get; }
    public IOutboundChannel<DpsItem<DoorState>> DoorState { get; }
    public IOutboundChannel<DpsItem<SolidCollapse>> SolidCollapse { get; }
    public IOutboundChannel<DpsItem<FelledTrees>> FelledTrees { get; }
    public IOutboundChannel<DpsItem<TerrainPart>> TerrainPart { get; }
    public IOutboundChannel<DpsItem<HeightPatch>> HeightPatch { get; }
    public IOutboundChannel<DpsItem<BuildingPanels>> BuildingPanels { get; }

    public IOutboundChannel<DpsItem<Mover>> Mover { get; }

    public IOutboundChannel<DpsItem<MoverTracks>> MoverTracks { get; }

    public IOutboundChannel<DpsItem<TrafficLights>> TrafficLights { get; }

    public IOutboundChannel<DpsItem<TkbType>> TkbType { get; }

    public IOutboundChannel<DpsItem<ManDowned>> ManDowned { get; }

    public IOutboundChannel<DpsItem<PlayerMessage>> PlayerMessage { get; }

    public IOutboundChannel<DpsItem<Status>> Status { get; }

    public IOutboundChannel<DpsItem<Utterance>> Utterance { get; }

    public IOutboundChannel<DpsItem<Report>> Report { get; }

    public IOutboundChannel<DpsItem<Order>> Order { get; }

    public IOutboundChannel<DpsItem<Ambience>> Ambience { get; }

    public IOutboundChannel<DpsItem<Weather>> Weather { get; }

    public IOutboundChannel<DpsItem<Exercise>> Exercise { get; }

    public IOutboundChannel<DpsItem<View>> View { get; }

    public IOutboundChannel<DpsItem<SimClock>> SimClock { get; }

    public IOutboundChannel<DpsItem<ClockStep>> ClockStep { get; }

    /// <summary>DD-022 3i: a timeline-epoch jump of the clock; becomes a jump <c>ClockStep</c> in a render job, nothing outside one.</summary>
    public IOutboundChannel<DpsItem<ClockStep>> ClockJump { get; }

    /// <summary>Declares (idempotently) every port on the builder.</summary>
    public static DpsPorts Require(GatewayBuilder builder) => new(builder);

    /// <summary>Binds every port to the writers of the transport.</summary>
    public static void Bind(GatewayBuilder b, DpsTransport t)
    {
        b.BindOutbound<DpsItem<Session>>("dps.Session", t.Session);
        b.BindOutbound<DpsItem<Entity>>("dps.Entity", t.EntityTopic);
        b.BindOutbound<DpsItem<EntityState>>("dps.EntityState", t.EntityState);
        b.BindOutbound<DpsItem<EntityStatus>>("dps.EntityStatus", t.EntityStatus);
        b.BindOutbound<DpsItem<Articulation>>("dps.Articulation", t.Articulation);
        b.BindOutbound<DpsItem<PersonState>>("dps.PersonState", t.PersonState);
        b.BindOutbound<DpsItem<PersonAim>>("dps.PersonAim", t.PersonAim);
        b.BindOutbound<DpsItem<Appearance>>("dps.Appearance", t.Appearance);
        b.BindOutbound<DpsItem<Fire>>("dps.Fire", t.Fire);
        b.BindOutbound<DpsItem<Detonation>>("dps.Detonation", t.Detonation);
        b.BindOutbound<DpsItem<Effect>>("dps.Effect", t.Effect);
        b.BindOutbound<DpsItem<Impact>>("dps.Impact", t.Impact);
        b.BindOutbound<DpsItem<Strike>>("dps.Strike", t.Strike);
        b.BindOutbound<DpsItem<VehicleLook>>("dps.VehicleLook", t.VehicleLook);
        b.BindOutbound<DpsItem<Round>>("dps.Round", t.Round);
        b.BindOutbound<DpsItem<MunitionLook>>("dps.MunitionLook", t.MunitionLook);
        b.BindOutbound<DpsItem<FlameJet>>("dps.FlameJet", t.FlameJet);
        b.BindOutbound<DpsItem<FireSpots>>("dps.FireSpots", t.FireSpots);
        b.BindOutbound<DpsItem<LiquidStream>>("dps.LiquidStream", t.LiquidStream);
        b.BindOutbound<DpsItem<GroundMarks>>("dps.GroundMarks", t.GroundMarks);
        b.BindOutbound<DpsItem<Animal>>("dps.Animal", t.Animal);
        b.BindOutbound<DpsItem<BuildingDamage>>("dps.BuildingDamage", t.BuildingDamage);
        b.BindOutbound<DpsItem<GroundDamage>>("dps.GroundDamage", t.GroundDamage);
        b.BindOutbound<DpsItem<Carried>>("dps.Carried", t.Carried);
        b.BindOutbound<DpsItem<Cloud>>("dps.Cloud", t.Cloud);
        b.BindOutbound<DpsItem<Deck>>("dps.Deck", t.Deck);
        b.BindOutbound<DpsItem<Obstacle>>("dps.Obstacle", t.Obstacle);
        b.BindOutbound<DpsItem<Laser>>("dps.Laser", t.Laser);
        b.BindOutbound<DpsItem<ThermalModel>>("dps.ThermalModel", t.ThermalModel);
        b.BindOutbound<DpsItem<ThermalType>>("dps.ThermalType", t.ThermalType);
        b.BindOutbound<DpsItem<ThermalForcing>>("dps.ThermalForcing", t.ThermalForcing);
        b.BindOutbound<DpsItem<HeatDrivers>>("dps.HeatDrivers", t.HeatDrivers);
        b.BindOutbound<DpsItem<TargetState>>("dps.TargetState", t.TargetState);
        b.BindOutbound<DpsItem<TargetHoles>>("dps.TargetHoles", t.TargetHoles);
        b.BindOutbound<DpsItem<HitMarks>>("dps.HitMarks", t.HitMarks);
        b.BindOutbound<DpsItem<DoorState>>("dps.DoorState", t.DoorState);
        b.BindOutbound<DpsItem<SolidCollapse>>("dps.SolidCollapse", t.SolidCollapse);
        b.BindOutbound<DpsItem<FelledTrees>>("dps.FelledTrees", t.FelledTrees);
        b.BindOutbound<DpsItem<TerrainPart>>("dps.TerrainPart", t.TerrainPart);
        b.BindOutbound<DpsItem<HeightPatch>>("dps.HeightPatch", t.HeightPatch);
        b.BindOutbound<DpsItem<BuildingPanels>>("dps.BuildingPanels", t.BuildingPanels);
        b.BindOutbound<DpsItem<Mover>>("dps.Mover", t.Mover);
        b.BindOutbound<DpsItem<MoverTracks>>("dps.MoverTracks", t.MoverTracks);
        b.BindOutbound<DpsItem<TrafficLights>>("dps.TrafficLights", t.TrafficLights);
        b.BindOutbound<DpsItem<TkbType>>("dps.TkbType", t.TkbType);
        b.BindOutbound<DpsItem<ManDowned>>("dps.ManDowned", t.ManDowned);
        b.BindOutbound<DpsItem<PlayerMessage>>("dps.PlayerMessage", t.PlayerMessage);
        b.BindOutbound<DpsItem<Status>>("dps.Status", t.Status);
        b.BindOutbound<DpsItem<Utterance>>("dps.Utterance", t.Utterance);
        b.BindOutbound<DpsItem<Report>>("dps.Report", t.Report);
        b.BindOutbound<DpsItem<Order>>("dps.Order", t.Order);
        b.BindOutbound<DpsItem<Ambience>>("dps.Ambience", t.Ambience);
        b.BindOutbound<DpsItem<Weather>>("dps.Weather", t.Weather);
        b.BindOutbound<DpsItem<Exercise>>("dps.Exercise", t.Exercise);
        b.BindOutbound<DpsItem<View>>("dps.View", t.View);
        b.BindOutbound<DpsItem<SimClock>>("dps.SimClock", t.SimClock);
        b.BindOutbound<DpsItem<ClockStep>>("dps.ClockStep", t.ClockStepPort);
        b.BindOutbound<DpsItem<ClockStep>>("dps.ClockJump", t.ClockJumpPort);
    }
}

using D = SimNetGateway.Protocol.DdsPlayer;

namespace SimNetGateway.HrotHost.Tests;

/// <summary>
/// DD-038 (T-089, P-6): the REFERENCE PORT of the thermal model "hrot-thermal/1" - the formulas a client implements, over the DPS topic structs ONLY (<c>ThermalModel</c>, <c>Weather</c>, <c>ThermalForcing</c>, <c>ThermalType</c>,
/// <c>HeatDrivers</c>, <c>FireSpots</c>, <c>GroundMark</c>, <c>Session.ScenarioStartUtcTicks</c> and the entity's speed). No HROT type is used here: when this class reproduces HROT's own numbers from the wire data, the wire carries enough, and a
/// client that implements the same formulas gets the same picture. It lives ONLY in the tests (R-157: one HROT rule per derived fact; the production code calls HROT's functions and never holds a formula). The client guide's "Thermal"
/// section states these formulas; a change of one is a new model version. Floats and <c>MathF</c> where HROT uses them.
/// </summary>
internal static class ThermalReferencePort
{
    public const int ClassCount = 14, PaintedMetal = 13, Snow = 12;

    /// <summary>The scene of one weather area at one time: per class the surface temperature of a horizontal surface, the sun's gain per unit of facing, the emissivity and the apparent temperature.</summary>
    internal sealed record Scene(float[] FlatC, float[] SunGainC, float[] Emissivity, float[] ApparentC, float SkyC, float AirC)
    {
        /// <summary>A vehicle hull's apparent temperature (painted metal).</summary>
        public float HullC => ApparentC[PaintedMetal];
    }

    /// <summary>The UTC of a simulation time: the session's scenario start plus the time.</summary>
    public static DateTime Utc(long scenarioStartUtcTicks, double simTime) => new(scenarioStartUtcTicks + (long)Math.Round(simTime * TimeSpan.TicksPerSecond), DateTimeKind.Utc);

    /// <summary>The cloud cut of the cover above: 1 - depth x (octas / max) ^ exponent.</summary>
    public static float CloudCut(D.ThermalModel m, float octasAbove) => 1f - m.CloudCutDepth * MathF.Pow(Math.Clamp(octasAbove / m.MaxOctas, 0f, 1f), m.CloudCutExponent);

    public static Scene Classes(D.ThermalModel m, D.Weather w, D.ThermalForcing f, long scenarioStartUtcTicks, double simTime)
    {
        var utc = Utc(scenarioStartUtcTicks, simTime);
        float octas = Math.Clamp(w.CloudOctasTotal, 0f, m.MaxOctas);
        float cover = octas / m.MaxOctas;
        float cut = CloudCut(m, w.CloudOctasAbove);
        float amp = m.AirAmplitudeMinK + m.AirAmplitudeClearExtraK * (1f - cover);
        float mean = w.AirTemperatureC - amp * w.DiurnalPhase;                          // the authored mean, recovered from the swung air
        double hd = (utc.TimeOfDay.TotalHours + f.SolarOffsetHours) % 24.0;
        if (hd < 0)
        {
            hd += 24.0;
        }

        float h = (float)hd;                                                              // the local solar hour
        float airNow = w.AirTemperatureC;
        const float omega = 2f * MathF.PI / 24f;
        float sinEl = MathF.Sin((float)(w.SunElevationDeg * Math.PI / 180.0));
        float night = Math.Clamp(m.NightBase - sinEl * m.NightPerSinElevation, 0f, 1f);
        float windK = 1f / (1f + m.WindDamping * w.ThermalWindSpeedMps);
        float rainK = w.Precipitation != D.PrecipitationKind.PrecipitationKindNone ? m.RainFactor : 1f;
        float meanW = f.MeanWm2 * cut, ampW = f.AmpWm2 * cut, dniW = f.DniWm2 * cut;     // the forcing is at cloud cut 1: scaled by the cut
        float dni = sinEl > 0f ? dniW * (cut > 0f ? 1f : 0f) : 0f;
        float sky = airNow - m.SkyClearDropK * (1f - cover) - m.SkyOvercastDropK * cover;

        var flat = new float[ClassCount];
        var gain = new float[ClassCount];
        var eps = new float[ClassCount];
        var apparent = new float[ClassCount];
        foreach (var c in m.Classes)
        {
            int i = c.Id;
            float wt = omega * c.InertiaHours;
            float a = 1f / MathF.Sqrt(1f + wt * wt), phi = MathF.Atan(wt);
            float airLag = mean + a * amp * MathF.Cos(omega * (h - m.AirPeakHour) - phi);
            float sun = meanW + a * ampW * MathF.Cos(omega * (h - f.PeakSolarHour) - phi);
            sun = MathF.Max(sun, meanW * (1f - a));
            float warm = airLag + c.Absorption * m.SunGainKPerWm2 * sun - airNow;
            float cool = m.NightCoolK * (1f - cover) * c.Emissivity * (m.CoolBase + m.CoolLagShare * a) * night;
            float departure = (warm * (1f - c.Pin) - cool * (1f - m.NightPinShare * c.Pin)) * windK * rainK;
            float t = airNow + departure;
            if (i == Snow)
            {
                t = MathF.Min(t, m.SnowMaxC);
            }

            flat[i] = t;
            gain[i] = c.Absorption * m.SunGainKPerWm2 * dni * a * windK * rainK * (1f - c.Pin);
            eps[i] = c.Emissivity;
            apparent[i] = c.Emissivity * t + (1f - c.Emissivity) * sky;
        }

        return new Scene(flat, gain, eps, apparent, sky, airNow);
    }

    // ---- units ----------------------------------------------------------------------------------------------------------------

    /// <summary>1 - e^(-t rate): 0 at t &lt;= 0 (or never).</summary>
    private static float Warm(double t, double rate) => t <= 0.0 || double.IsNaN(t) ? 0f : (float)(1.0 - Math.Exp(-t * rate));

    /// <summary>e^(-t rate): 1 at t &lt;= 0, 0 for never.</summary>
    private static float Cool(double t, double rate) => double.IsNaN(t) ? 0f : t <= 0.0 ? 1f : (float)Math.Exp(-t * rate);

    private static bool IsEngine(D.HeatSourceKind s) => s is D.HeatSourceKind.HeatSourceKindOff or D.HeatSourceKind.HeatSourceKindIdle or D.HeatSourceKind.HeatSourceKindRunning or D.HeatSourceKind.HeatSourceKindDead;

    /// <summary>The speed the load reads: the entity's own speed, but a source that says it moves and is slower than the move-off speed reads at the reference speed.</summary>
    public static float LoadSpeed(D.ThermalModel m, D.ThermalType t, D.HeatDrivers d, float speed)
    {
        if (speed < m.MoveOffSpeed && d.SourceState is D.HeatSourceKind.HeatSourceKindRunning or D.HeatSourceKind.HeatSourceKindMoving)
        {
            return t.ReferenceSpeed > 0f ? t.ReferenceSpeed : m.FallbackReferenceSpeed;
        }

        return speed;
    }

    /// <summary>The heat of the source, 0..1.</summary>
    public static float SourceHeat(D.ThermalModel m, D.ThermalType t, D.HeatDrivers d, float speed, double now)
    {
        float idle = t.IdleHeat, running = t.RunningHeat;
        float reference = t.ReferenceSpeed > 0f ? t.ReferenceSpeed : m.FallbackReferenceSpeed;
        float load = Math.Clamp(speed / reference, 0f, 1f);
        double warmRate = t.WarmRatePerSecond > 0f ? t.WarmRatePerSecond : m.FallbackWarmRate;
        double coolRate = t.CoolRatePerSecond > 0f ? t.CoolRatePerSecond : m.FallbackCoolRate;
        double since = now - d.Since, motion = now - d.MotionSince;
        float heat;
        switch (d.SourceState)
        {
            case D.HeatSourceKind.HeatSourceKindOff:
            case D.HeatSourceKind.HeatSourceKindDead:
                heat = idle * Cool(since, coolRate);
                break;
            case D.HeatSourceKind.HeatSourceKindIdle:
                heat = MathF.Max(idle * Warm(since, warmRate), running * Cool(motion, coolRate));
                break;
            case D.HeatSourceKind.HeatSourceKindRunning:
                heat = (idle + (running - idle) * load) * Warm(since, warmRate);
                break;
            case D.HeatSourceKind.HeatSourceKindStanding:
                heat = MathF.Max(idle, running * Cool(motion, coolRate));
                break;
            case D.HeatSourceKind.HeatSourceKindMoving:
                heat = idle + (running - idle) * load * Warm(motion, warmRate);
                break;
            default:
                heat = 0f;
                break;
        }

        if (!IsEngine(d.SourceState) && !double.IsNaN(d.DiedAt))
        {
            heat *= Cool(now - d.DiedAt, m.CorpseCoolPerSecond);
        }

        return Math.Clamp(heat, 0f, 1f);
    }

    /// <summary>Model extension bits (<c>ThermalModel.Extensions</c>, T-090): 1 = running gear, 2 = exposed skin.</summary>
    public const uint ExtensionRunningGear = 1u, ExtensionExposedSkin = 2u;

    /// <summary>An engine's running gear, 0..1 (extension bit 1): driving warms it by the load since it started moving, stopped it cools from a full drive since it stopped; never moved = cold; a body = 0. The same load, rates and fallbacks as the source heat.</summary>
    public static float GearHeat(D.ThermalModel m, D.ThermalType t, D.HeatDrivers d, float speed, double now)
    {
        if (!IsEngine(d.SourceState))
        {
            return 0f;
        }

        float reference = t.ReferenceSpeed > 0f ? t.ReferenceSpeed : m.FallbackReferenceSpeed;
        float load = Math.Clamp(speed / reference, 0f, 1f);
        double warmRate = t.WarmRatePerSecond > 0f ? t.WarmRatePerSecond : m.FallbackWarmRate;
        double coolRate = t.CoolRatePerSecond > 0f ? t.CoolRatePerSecond : m.FallbackCoolRate;
        double motion = now - d.MotionSince;
        float gear = d.SourceState == D.HeatSourceKind.HeatSourceKindRunning ? load * Warm(motion, warmRate) : Cool(motion, coolRate);
        return Math.Clamp(gear, 0f, 1f);
    }

    /// <summary>One barrel's heat 0..1: linear cooling from the heat after the last shot.</summary>
    public static float BarrelAt(D.HeatMount b, double now)
    {
        double dt = now - b.LastShotAt;
        if (b.HeatAtLastShot <= 0f || double.IsNaN(dt) || dt < 0.0 || double.IsPositiveInfinity(dt))
        {
            return 0f;
        }

        return Math.Clamp(b.HeatAtLastShot - (float)(b.CoolPerSecond * dt), 0f, 1f);
    }

    /// <summary>The hottest barrel of the unit, 0..1.</summary>
    public static float Barrel(D.HeatDrivers d, double now) => MathF.Max(MathF.Max(BarrelAt(d.Mount0, now), BarrelAt(d.Mount1, now)), MathF.Max(BarrelAt(d.Mount2, now), BarrelAt(d.Mount3, now)));

    /// <summary>The strongest burning spot, 0..1 (a spot burns from its start for its length).</summary>
    public static float Fire(D.FireSpots? spots, double now)
    {
        float best = 0f;
        foreach (var s in spots?.Spots ?? [])
        {
            if (s.Seconds > 0f && now >= s.Since && now < s.Since + s.Seconds && s.Intensity > best)
            {
                best = s.Intensity;
            }
        }

        return best;
    }

    /// <summary>The temperatures of a unit's body, hot end, barrel, running gear and exposed skin (degrees Celsius).</summary>
    public static (float Body, float HotEnd, float Barrel, float Gear, float Skin) Unit(D.ThermalModel m, D.ThermalType t, D.HeatDrivers d, float speed, double now, D.FireSpots? fire, Scene scene)
    {
        float surfaceC = t.HasPowerPlant ? scene.HullC : scene.AirC;
        float heat = SourceHeat(m, t, d, LoadSpeed(m, t, d, speed), now);
        float body, hot, gear, skin;
        if (t.HasPowerPlant)
        {
            body = surfaceC;
            hot = surfaceC + heat * m.EngineRiseK;
            gear = surfaceC + GearHeat(m, t, d, LoadSpeed(m, t, d, speed), now) * m.GearRiseK;
            skin = body;
        }
        else if (!double.IsNaN(d.DiedAt))
        {
            float k = (float)Math.Exp(-(now - d.DiedAt) * m.CorpseCoolPerSecond);
            body = surfaceC + (m.CoreC - surfaceC) * k;
            hot = gear = skin = body;
        }
        else
        {
            body = m.ClothingC + heat * m.BodyRiseK;
            hot = gear = body;
            skin = m.ExposedSkinC + heat * m.BodyRiseK;
        }

        float barrel = body + Math.Clamp(Barrel(d, now), 0f, 1f) * m.BarrelRiseK;
        float fire01 = Fire(fire, now);
        if (fire01 > 0f)
        {
            float f = m.FireC * MathF.Min(fire01, 1f);
            body = MathF.Max(body, f);
            hot = MathF.Max(hot, f);
            barrel = MathF.Max(barrel, f);
            gear = MathF.Max(gear, f);
            skin = MathF.Max(skin, f);
        }

        return (body, hot, barrel, gear, skin);
    }

    // ---- ground marks ---------------------------------------------------------------------------------------------------------

    private static double ColdAfter(D.ThermalModel m, D.HeatPowerClass c) => c switch
    {
        D.HeatPowerClass.HeatPowerClassCar => m.ColdAfterCarSeconds,
        D.HeatPowerClass.HeatPowerClassTruck => m.ColdAfterTruckSeconds,
        _ => m.ColdAfterDefaultSeconds,
    };

    /// <summary>How warm a ground mark is, 0..1; <paramref name="w"/> is the GLOBAL weather (the surface wind and the rain).</summary>
    public static float MarkWarmth(D.ThermalModel m, D.GroundMark mark, double now, D.Weather w)
    {
        if (mark.Kind == D.HeatMarkKind.HeatMarkKindUnknown || mark.EngineOnSeconds <= 0f)
        {
            return 0f;
        }

        double since = now - mark.LeftAt;
        if (since < 0.0 || since >= ColdAfter(m, mark.PowerClass))
        {
            return 0f;
        }

        double warmed = 1.0 - Math.Exp(-mark.EngineOnSeconds / m.GroundWarmUpSeconds);
        double rate = m.MarkRateNumerator / ColdAfter(m, mark.PowerClass);
        rate *= 1.0 + m.MarkWindRateShare * Math.Max(0f, w.WindSpeedMps);
        if (w.Precipitation != D.PrecipitationKind.PrecipitationKindNone && w.PrecipitationMmPerHour > 0f)
        {
            rate *= m.MarkPrecipRateFactor;
        }

        return (float)(warmed * Math.Exp(-rate * since));
    }

    /// <summary>The K a mark reads above the ground now: its kind's full rise x its warmth.</summary>
    public static float MarkRiseK(D.ThermalModel m, D.GroundMark mark, double now, D.Weather w)
    {
        float full = mark.Kind switch
        {
            D.HeatMarkKind.HeatMarkKindVehicleStand => m.StandMarkK,
            D.HeatMarkKind.HeatMarkKindBurnedArea => m.BurnedMarkK,
            D.HeatMarkKind.HeatMarkKindBodyImprint => m.ImprintMarkK,
            _ => 0f,
        };
        return full * MarkWarmth(m, mark, now, w);
    }
}

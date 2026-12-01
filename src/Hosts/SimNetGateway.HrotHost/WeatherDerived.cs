using System.Numerics;
using Fdp.Core;
using Fdp.Modules.Geographic;
using Fdp.Toolkit.Perception.Signatures;
using Fdp.Toolkit.Weather;

namespace SimNetGateway.HrotHost;

/// <summary>
/// DD-038 (T-089, R-160, V-1): what every view and the thermal model read of the DERIVED weather, for ONE weather area (its own <c>WeatherConditions</c>, at the area's centre, at the scenario's UTC now): the sun
/// (<c>SolarPosition.Of</c>), the moon (<c>LunarPosition.Of</c>), the total cover and the cover above (<c>WeatherField.TotalOctas</c> / <c>OctasAbove</c> over every layer), the wind 1.7 m above the ground (<c>WeatherField.WindOf</c>,
/// the sample height of <c>ThermalBackground</c>), the irradiance (1361 x sin(elevation) x 0.75 x <c>ThermalScene.CloudCut</c>) and the air temperature swung by the day (<c>ThermalScene.AirC</c> of the sample: the authored mean + the
/// diurnal amplitude x the diurnal phase). HROT computes these inline in <c>WeatherField.At</c>, which blends every contributing area; an area's own values are the same formulas over its own conditions, and a test pins them to
/// <c>WeatherField.At</c> where one area contributes alone (R-157: the two inline lines - the irradiance and the swing - are the gateway's copy of <c>At</c>'s, held by that test). Pure, 0 B.
/// </summary>
internal readonly record struct WeatherDerived(float AirTemperatureC, float SunElevationDeg, float SunAzimuthDeg, float IrradianceWm2, float MoonElevationDeg, float MoonAzimuthDeg, float MoonIllumination,
    float CloudOctasTotal, float CloudOctasAbove, float DiurnalPhase, float ThermalWindSpeedMps)
{
    /// <summary>The scenario's UTC now and the geodetic point of <paramref name="at"/> (0, 0 without a frame, as <c>WeatherField.At</c>).</summary>
    public static (DateTime Utc, double Lat, double Lon) Where(EntityRepository world, Vector3 at)
    {
        double lat = 0, lon = 0;
        if (world.HasSingletonManaged<IGeographicTransform>() && world.GetSingletonManaged<IGeographicTransform>() is { HasFrame: true } geo)
        {
            (lat, lon, _) = geo.ToGeodetic(at);
        }

        return (ScenarioTime.Utc(world), lat, lon);
    }

    public static unsafe WeatherDerived Of(in WeatherConditions w, DateTime utc, double lat, double lon)
    {
        float height = ThermalModelData.Literals.SolarHeightAboveGroundM;
        var sun = SolarPosition.Of(utc, lat, lon);
        var moon = LunarPosition.Of(utc, lat, lon);
        float octas = WeatherField.TotalOctas(w);
        float above = WeatherField.OctasAbove(w, height);
        float cut = ThermalScene.CloudCut(above);
        float sinEl = (float)Math.Sin(sun.ElevationDeg * Math.PI / 180.0);
        float irradiance = sinEl > 0f ? WeatherField.SolarConstant * sinEl * WeatherField.ClearSkyTransmittance * cut : 0f;
        float amplitude = ThermalModelData.Literals.AirAmplitudeMinK + ThermalModelData.Literals.AirAmplitudeClearExtraK * (1f - Math.Clamp(octas / ThermalModelData.Literals.MaxOctas, 0f, 1f));
        float phase = (float)Math.Cos(2 * Math.PI * (sun.SolarHour - ThermalModelData.Literals.AirPeakHour) / 24.0);
        float ground = w.GroundTemperatureC + amplitude * phase;
        var wind = WeatherField.WindOf(w, height, 0f, out _);
        return new WeatherDerived(Finite(ground), Finite((float)sun.ElevationDeg), Finite((float)sun.AzimuthDeg), Finite(irradiance), Finite((float)moon.ElevationDeg), Finite((float)moon.AzimuthDeg),
            Finite(moon.Illumination), Finite(octas), Finite(above), Finite(phase), Finite(wind.Length()));
    }

    private static float Finite(float v) => float.IsFinite(v) ? v : 0f;

    private static float Finite(double v) => double.IsFinite(v) ? (float)v : 0f;
}

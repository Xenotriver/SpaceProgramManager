using Sim.Mission;
using Sim.World;

namespace Sim.Site;

/// <summary>Site links in body-fixed degrees east and hours since campaign start.</summary>
public static class CommunicationVisibility
{
    private const int Samples = 96;
    private const double MinimumDeg = 5;
    private const double Rad = Math.PI / 180;
    private static readonly double MinimumSine = Math.Sin(MinimumDeg * Rad);

    /// <summary>Best direct, station or operational relay link at one instant.</summary>
    public static double AtHour(string bodyKey, double latitudeDeg, double longitudeDeg,
        double gameHour, SiteScorerConfig config, ReadOnlySpan<double> skylineDeg = default)
    {
        Validate(latitudeDeg, longitudeDeg, gameHour);
        var station = Station(config, latitudeDeg, longitudeDeg);
        if (KnownBodies.TryNormalize(bodyKey) is not { } body) return station;
        bodyKey = body;
        var period = OrbitGeometry.SpinHours(bodyKey);
        var phase = Math.Tau * (gameHour % period) / period;
        if (Direct(bodyKey, latitudeDeg, longitudeDeg, phase, skylineDeg)) return 1;
        return Math.Max(station, OrbitGeometry.RelayCoverage(config.Satellites, bodyKey,
            gameHour, latitudeDeg, longitudeDeg));
    }

    /// <summary>Mean best link over one spin. A skyline starts at north and runs clockwise.</summary>
    public static double MeanQuality(string bodyKey, double latitudeDeg, double longitudeDeg,
        double startHour, SiteScorerConfig config, ReadOnlySpan<double> skylineDeg = default)
    {
        Validate(latitudeDeg, longitudeDeg, startHour);
        var station = Station(config, latitudeDeg, longitudeDeg);
        if (station == 1 || KnownBodies.TryNormalize(bodyKey) is not { } body) return station;
        bodyKey = body;
        var period = OrbitGeometry.SpinHours(bodyKey);
        var hasRelay = config.Satellites.Any(s => s.Slot.BodyKey == bodyKey
            && s.DeploymentGameHour < startHour + period
            && s.DeploymentGameHour + s.ServiceLifeHours > startHour);
        if (!hasRelay && bodyKey == KnownBodies.Earth) return station;

        // A distant equatorial Earth crosses the Martian elevation mask at
        // cos(hour angle) = sin(mask) / cos(latitude). Keep the exact duty
        // cycle even when relay passes are sampled at discrete times.
        var direct = bodyKey == KnownBodies.Mars
            ? Math.Acos(Math.Min(1, MinimumSine / Math.Cos(latitudeDeg * Rad))) / Math.PI
            : 0;
        if (!hasRelay && bodyKey == KnownBodies.Mars) return direct + (1 - direct) * station;

        int blocked = 0;
        double fallback = 0;
        for (int i = 0; i < Samples; i++)
        {
            var fraction = (i + 0.5) / Samples;
            // Use the next occurrence of each fixed phase so adding a relay
            // cannot shift the direct visibility samples at the lunar limb.
            var hour = startHour - startHour % period + period * fraction;
            if (hour < startHour) hour += period;
            var phase = Math.Tau * fraction;
            if (Direct(bodyKey, latitudeDeg, longitudeDeg, phase, skylineDeg)) continue;
            blocked++;
            fallback += hasRelay
                ? Math.Max(station, OrbitGeometry.RelayCoverage(config.Satellites, bodyKey,
                    hour, latitudeDeg, longitudeDeg))
                : station;
        }
        if (blocked == 0) return 1;
        if (bodyKey == KnownBodies.Moon) direct = 1 - (double)blocked / Samples;
        return direct + (1 - direct) * (fallback / blocked);
    }

    private static bool Direct(string body, double lat, double lon, double phase,
        ReadOnlySpan<double> skyline)
    {
        if (body == KnownBodies.Earth) return false;
        if (body == KnownBodies.Mars)
            return Math.Cos(lat * Rad) * Math.Cos(lon * Rad + phase) > MinimumSine;

        // Simplified lunar libration around the mean sub-Earth point.
        var (sinPhase, cosPhase) = Math.SinCos(phase);
        var (s, c) = Math.SinCos(6 * cosPhase * Rad);
        var (sinDelta, cosDelta) = Math.SinCos((7 * sinPhase - lon) * Rad);
        var (sinLat, cosLat) = Math.SinCos(lat * Rad);
        var up = sinLat * s + cosLat * c * cosDelta;
        if (up <= MinimumSine || skyline.IsEmpty) return up > MinimumSine;
        var bearing = Math.Atan2(c * sinDelta, cosLat * s - sinLat * c * cosDelta);
        if (bearing < 0) bearing += Math.Tau;
        var sector = (int)(bearing * skyline.Length / Math.Tau) % skyline.Length;
        return up > Math.Sin(skyline[sector] * Rad);
    }

    private static double Station(SiteScorerConfig config, double lat, double lon)
        => Math.Clamp(config.NetworkCoverage?.Invoke(lat, lon) ?? 0, 0, 1);

    private static void Validate(double lat, double lon, double hour)
    {
        if (!double.IsFinite(lat) || Math.Abs(lat) > 90) throw new ArgumentOutOfRangeException(nameof(lat));
        if (!double.IsFinite(lon)) throw new ArgumentOutOfRangeException(nameof(lon));
        if (!double.IsFinite(hour) || hour < 0) throw new ArgumentOutOfRangeException(nameof(hour));
    }
}

using Sim.World;

namespace Sim.Mission;

public sealed record OrbitalSlot(string BodyKey, double AltitudeKm, double InclinationDeg,
    double AscendingNodeDeg, double PhaseDeg, double Eccentricity = 0);

public sealed record ConstellationDesign(string BodyKey, double AltitudeKm,
    double InclinationDeg, double AscendingNodeDeg, int SatelliteCount,
    double PhaseSeparationDeg)
{
    public IReadOnlyList<OrbitalSlot> Slots()
    {
        OrbitGeometry.ValidateBodyAndOrbit(BodyKey, AltitudeKm, InclinationDeg);
        if (SatelliteCount is < 1 or > 128 || !double.IsFinite(AscendingNodeDeg)
            || !double.IsFinite(PhaseSeparationDeg) || PhaseSeparationDeg is <= 0 or > 360)
            throw new ArgumentOutOfRangeException(nameof(SatelliteCount));
        if (!OrbitGeometry.HasUniquePhases(SatelliteCount, PhaseSeparationDeg))
            throw new ArgumentException("Satellite phases overlap.", nameof(PhaseSeparationDeg));
        return Enumerable.Range(0, SatelliteCount)
            .Select(index => new OrbitalSlot(BodyKey, AltitudeKm, InclinationDeg,
                OrbitGeometry.WrapDegrees(AscendingNodeDeg),
                OrbitGeometry.WrapDegrees(index * PhaseSeparationDeg)))
            .ToArray();
    }
}

public sealed record SatelliteAsset(Guid Id, string Name, OrbitalSlot Slot,
    double DeploymentGameHour, double ServiceLifeHours, double Reliability,
    ulong? TargetAreaRegion = null)
{
    public bool IsOperational(double gameHour)
        => gameHour >= DeploymentGameHour
           && gameHour < DeploymentGameHour + ServiceLifeHours
           && Reliability > 0;

    public double EffectiveReliability(double gameHour)
    {
        if (!IsOperational(gameHour)) return 0;
        var age = (gameHour - DeploymentGameHour) / ServiceLifeHours;
        return Math.Clamp(Reliability * (1 - 0.5 * age), 0, 1);
    }
}

/// <summary>
/// Circular-orbit geometry for persistent satellites and target-area previews.
/// Keplerian phase and body spin are deterministic; perturbations and pointing
/// limits are deliberately outside this model.
/// </summary>
public static class OrbitGeometry
{
    private static readonly IReadOnlyDictionary<string, (double Mu, double RadiusKm, double SpinHours)> Bodies =
        new Dictionary<string, (double, double, double)>(StringComparer.Ordinal)
        {
            [KnownBodies.Earth] = (398600.4418, 6371, 23.9344696),
            [KnownBodies.Moon] = (4902.8001, 1737.4, 655.728),
            [KnownBodies.Mars] = (42828.37, 3389.5, 24.622962),
        };

    public static double SpinHours(string bodyKey) => Bodies[bodyKey].SpinHours;

    public static double PeriodHours(string bodyKey, double altitudeKm)
    {
        ValidateBodyAndOrbit(bodyKey, altitudeKm, 0);
        var body = Bodies[bodyKey];
        return 2 * Math.PI * Math.Sqrt(Math.Pow(body.RadiusKm + altitudeKm, 3) / body.Mu) / 3600;
    }

    public static double SynchronousAltitudeKm(string bodyKey)
    {
        if (!Bodies.TryGetValue(bodyKey, out var body))
            throw new ArgumentOutOfRangeException(nameof(bodyKey));
        var omega = 2 * Math.PI / (body.SpinHours * 3600);
        return Math.Cbrt(body.Mu / (omega * omega)) - body.RadiusKm;
    }

    public static (double LatitudeDeg, double LongitudeDeg) SubSatellitePoint(
        OrbitalSlot slot, double elapsedHours)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ValidateBodyAndOrbit(slot.BodyKey, slot.AltitudeKm, slot.InclinationDeg);
        if (!double.IsFinite(elapsedHours) || elapsedHours < 0
            || !double.IsFinite(slot.AscendingNodeDeg) || !double.IsFinite(slot.PhaseDeg))
            throw new ArgumentOutOfRangeException(nameof(elapsedHours));
        var eccentric = EccentricAnomaly(slot, elapsedHours);
        var anomaly = Math.Atan2(Math.Sqrt(1 - slot.Eccentricity * slot.Eccentricity) * Math.Sin(eccentric),
            Math.Cos(eccentric) - slot.Eccentricity);
        var phase = slot.PhaseDeg * Math.PI / 180 + anomaly;
        var inclination = slot.InclinationDeg * Math.PI / 180;
        var node = slot.AscendingNodeDeg * Math.PI / 180;
        var x = Math.Cos(node) * Math.Cos(phase) - Math.Sin(node) * Math.Sin(phase) * Math.Cos(inclination);
        var y = Math.Sin(node) * Math.Cos(phase) + Math.Cos(node) * Math.Sin(phase) * Math.Cos(inclination);
        var z = Math.Sin(phase) * Math.Sin(inclination);
        var spin = 360 * elapsedHours / Bodies[slot.BodyKey].SpinHours;
        return (Math.Asin(Math.Clamp(z, -1, 1)) * 180 / Math.PI,
            WrapLongitude(Math.Atan2(y, x) * 180 / Math.PI - spin));
    }

    public static bool SeesSurface(OrbitalSlot slot, double elapsedHours,
        double targetLatitudeDeg, double targetLongitudeDeg, double minimumElevationDeg = 0)
    {
        var (lat, lon) = SubSatellitePoint(slot, elapsedHours);
        if (!double.IsFinite(targetLatitudeDeg) || targetLatitudeDeg is < -90 or > 90
            || !double.IsFinite(targetLongitudeDeg) || !double.IsFinite(minimumElevationDeg)
            || minimumElevationDeg is < 0 or >= 90)
            throw new ArgumentOutOfRangeException(nameof(targetLatitudeDeg));
        var body = Bodies[slot.BodyKey];
        var centralAngle = Math.Acos(Math.Clamp(
            Math.Sin(lat * Math.PI / 180) * Math.Sin(targetLatitudeDeg * Math.PI / 180)
            + Math.Cos(lat * Math.PI / 180) * Math.Cos(targetLatitudeDeg * Math.PI / 180)
            * Math.Cos((lon - targetLongitudeDeg) * Math.PI / 180), -1, 1));
        var radiusRatio = body.RadiusKm / ((body.RadiusKm + slot.AltitudeKm)
            * (1 - slot.Eccentricity * Math.Cos(EccentricAnomaly(slot, elapsedHours))));
        var elevation = minimumElevationDeg * Math.PI / 180;
        var horizon = Math.Acos(Math.Clamp(radiusRatio * Math.Cos(elevation), -1, 1)) - elevation;
        return centralAngle <= horizon + 1e-10;
    }

    public static double SurfaceLineQuality(double latitude, double longitude,
        double stationLatitude, double stationLongitude, double heightKm, double bodyRadiusKm)
    {
        var separation = Math.Acos(Math.Clamp(
            Math.Sin(latitude * Math.PI / 180) * Math.Sin(stationLatitude * Math.PI / 180)
            + Math.Cos(latitude * Math.PI / 180) * Math.Cos(stationLatitude * Math.PI / 180)
            * Math.Cos((longitude - stationLongitude) * Math.PI / 180), -1, 1));
        var horizon = Math.Acos(bodyRadiusKm / (bodyRadiusKm + heightKm));
        return Math.Clamp(1 - separation / horizon, 0, 1);
    }

    public static double RelayCoverage(IEnumerable<SatelliteAsset> satellites, string bodyKey,
        double gameHour, double latitude, double longitude)
    {
        var best = 0.0;
        foreach (var satellite in satellites)
            if (satellite.Slot.BodyKey == bodyKey && satellite.IsOperational(gameHour)
                && SeesSurface(satellite.Slot, gameHour - satellite.DeploymentGameHour, latitude, longitude, 5))
                best = Math.Max(best, satellite.EffectiveReliability(gameHour));
        return best;
    }

    private static double EccentricAnomaly(OrbitalSlot slot, double elapsedHours)
    {
        var mean = 2 * Math.PI * (elapsedHours / PeriodHours(slot.BodyKey, slot.AltitudeKm) % 1);
        if (slot.Eccentricity == 0) return mean;
        var low = 0.0;
        var high = 2 * Math.PI;
        for (var iteration = 0; iteration < 45; iteration++)
        {
            var midpoint = (low + high) / 2;
            if (midpoint - slot.Eccentricity * Math.Sin(midpoint) > mean) high = midpoint;
            else low = midpoint;
        }
        return (low + high) / 2;
    }

    internal static bool ValidEccentricity(OrbitalSlot slot)
        => Bodies.TryGetValue(slot.BodyKey, out var body)
            && double.IsFinite(slot.Eccentricity) && slot.Eccentricity is >= 0 and < 1
            && (body.RadiusKm + slot.AltitudeKm) * (1 - slot.Eccentricity) > body.RadiusKm;

    internal static void ValidateBodyAndOrbit(string bodyKey, double altitudeKm, double inclinationDeg)
    {
        if (!Bodies.ContainsKey(bodyKey) || !double.IsFinite(altitudeKm) || altitudeKm <= 0
            || !double.IsFinite(inclinationDeg) || inclinationDeg is < 0 or > 180)
            throw new ArgumentOutOfRangeException(nameof(altitudeKm));
    }

    internal static double WrapDegrees(double degrees)
        => ((degrees % 360) + 360) % 360;

    public static bool HasUniquePhases(int count, double separationDeg)
    {
        if (count is < 1 or > 128 || !double.IsFinite(separationDeg)
            || separationDeg is <= 0 or > 360)
            return false;
        var phases = new List<double>(count);
        for (var index = 0; index < count; index++)
        {
            var phase = WrapDegrees(index * separationDeg);
            if (phases.Any(existing => Math.Abs(existing - phase) < 1e-6
                || Math.Abs(existing - phase) > 360 - 1e-6))
                return false;
            phases.Add(phase);
        }
        return true;
    }

    internal static double WrapLongitude(double longitude)
        => ((longitude + 180) % 360 + 360) % 360 - 180;
}

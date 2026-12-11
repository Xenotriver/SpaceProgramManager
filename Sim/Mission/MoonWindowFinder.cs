namespace Sim.Mission;

public sealed record LunarWindow(DateTimeOffset LaunchUtc, DateTimeOffset BurnUtc,
    DateTimeOffset ArrivalUtc, double FlightHours, double InjectionErrorDeg,
    double PlaneErrorDeg, double RiskScore)
{
    public double? RequestedFlightHours { get; init; }
}

/// <summary>
/// Uses JPL DE440 Moon geometry to rank Earth parking-orbit departure windows.
/// The transfer arc is a Hohmann estimate; a later guided translunar integrator
/// must validate final miss distance and capture. This solver exposes both
/// launch and transfer-burn times instead of hiding them in a single date.
/// </summary>
public static class MoonWindowFinder
{
    private const double EarthMuKm3S2 = 398600.4418;
    private const double EarthRadiusKm = 6371;

    public static LunarWindow Evaluate(OrbitTarget parking, double launchLatitudeDeg,
        double launchLongitudeDeg, DateTimeOffset launchUtc, double coastHours,
        MoonEphemeris? ephemeris = null, double? plannedFlightHours = null)
    {
        ephemeris ??= MoonEphemeris.Default;
        if (parking.BodyKey != "earth" || !double.IsFinite(parking.PeriapsisKm)
            || parking.PeriapsisKm < 0 || !double.IsFinite(parking.ApoapsisKm)
            || parking.ApoapsisKm < parking.PeriapsisKm
            || !double.IsFinite(parking.InclinationDeg) || parking.InclinationDeg is < 0 or > 180
            || !double.IsFinite(launchLatitudeDeg) || launchLatitudeDeg is < -90 or > 90
            || !double.IsFinite(launchLongitudeDeg)
            || !double.IsFinite(coastHours) || coastHours < 0
            || launchUtc.Offset != TimeSpan.Zero
            || plannedFlightHours is { } hours && (!double.IsFinite(hours) || hours is < 24 or > 240))
            throw new ArgumentException("Invalid Earth launch geometry.");
        var parkingRadius = EarthRadiusKm + parking.PeriapsisKm;
        var parkingApoapsis = EarthRadiusKm + parking.ApoapsisKm;
        var parkingSemiMajor = (parkingRadius + parkingApoapsis) / 2;
        var parkingPeriodHours = 2 * Math.PI
            * Math.Sqrt(Math.Pow(parkingSemiMajor, 3) / EarthMuKm3S2) / 3600;
        if (coastHours > parkingPeriodHours)
            throw new ArgumentOutOfRangeException(nameof(coastHours),
                "Transfer burn must occur within one parking orbit.");

        var burnUtc = launchUtc.AddHours(coastHours);
        var moonDistanceKm = ephemeris.At(burnUtc).PositionKm.Length;
        var transferSemiMajor = (parkingRadius + moonDistanceKm) / 2;
        var flightHours = plannedFlightHours
            ?? Math.PI * Math.Sqrt(Math.Pow(transferSemiMajor, 3) / EarthMuKm3S2) / 3600;
        var arrivalUtc = burnUtc.AddHours(flightHours);
        var moonAtArrival = ephemeris.At(arrivalUtc);
        var moonDirection = moonAtArrival.PositionKm.Normalized;

        var (burnRadial, burnTangent) = ParkingFrame(parking,
            launchLatitudeDeg, launchLongitudeDeg, launchUtc, coastHours);
        var normal = Vector3d.Cross(burnRadial, burnTangent).Normalized;
        var injectionError = Math.Acos(Math.Clamp(Vector3d.Dot(-burnRadial, moonDirection), -1, 1))
                             * 180 / Math.PI;
        var planeError = Math.Asin(Math.Clamp(Math.Abs(Vector3d.Dot(normal, moonDirection)), 0, 1))
                         * 180 / Math.PI;
        // A 1° injection miss costs more than a 1° out-of-plane approach.
        var risk = injectionError + 0.6 * planeError;
        return new LunarWindow(launchUtc, burnUtc, arrivalUtc, flightHours,
            injectionError, planeError, risk) { RequestedFlightHours = plannedFlightHours };
    }

    internal static (Vector3d Radial, Vector3d Tangent) ParkingFrame(
        OrbitTarget parking, double launchLatitudeDeg, double launchLongitudeDeg,
        DateTimeOffset launchUtc, double coastHours)
    {
        var latitude = launchLatitudeDeg * Math.PI / 180;
        var inertialLongitude = (launchLongitudeDeg + GreenwichSiderealDegrees(launchUtc))
                                * Math.PI / 180;
        var radial = new Vector3d(Math.Cos(latitude) * Math.Cos(inertialLongitude),
            Math.Cos(latitude) * Math.Sin(inertialLongitude), Math.Sin(latitude));
        var east = new Vector3d(-Math.Sin(inertialLongitude), Math.Cos(inertialLongitude), 0);
        var north = Vector3d.Cross(radial, east).Normalized;
        var eastShare = Math.Clamp(Math.Cos(parking.InclinationDeg * Math.PI / 180)
            / Math.Max(0.01, Math.Cos(latitude)), -1, 1);
        var heading = (east * eastShare
            + north * Math.Sqrt(Math.Max(0, 1 - eastShare * eastShare))).Normalized;
        var parkingRadius = EarthRadiusKm + parking.PeriapsisKm;
        var parkingApoapsis = EarthRadiusKm + parking.ApoapsisKm;
        var semiMajor = (parkingRadius + parkingApoapsis) / 2;
        var period = 2 * Math.PI * Math.Sqrt(Math.Pow(semiMajor, 3) / EarthMuKm3S2) / 3600;
        var angle = 2 * Math.PI * coastHours / period;
        return (radial * Math.Cos(angle) + heading * Math.Sin(angle),
            -radial * Math.Sin(angle) + heading * Math.Cos(angle));
    }

    public static LunarWindow Recommend(OrbitTarget parking, double launchLatitudeDeg,
        double launchLongitudeDeg, DateTimeOffset searchFromUtc, int searchDays = 30,
        MoonEphemeris? ephemeris = null, double? plannedFlightHours = null)
    {
        ephemeris ??= MoonEphemeris.Default;
        if (searchDays is < 1 or > 90 || searchFromUtc.Offset != TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(searchDays));
        LunarWindow? best = null;
        for (var hour = 0; hour < searchDays * 24; hour++)
        {
            var launch = searchFromUtc.AddHours(hour);
            // A transfer can start after launch, at one of twelve evenly
            // spaced opportunities in the first parking orbit.
            var parkingRadius = EarthRadiusKm + parking.PeriapsisKm;
            var parkingApoapsis = EarthRadiusKm + parking.ApoapsisKm;
            var semiMajor = (parkingRadius + parkingApoapsis) / 2;
            var periodHours = 2 * Math.PI * Math.Sqrt(Math.Pow(semiMajor, 3) / EarthMuKm3S2) / 3600;
            // Leave time for the guided ascent before the first transfer burn.
            for (var index = 3; index < 12; index++)
            {
                LunarWindow candidate;
                try
                {
                    candidate = Evaluate(parking, launchLatitudeDeg, launchLongitudeDeg,
                        launch, periodHours * index / 12, ephemeris, plannedFlightHours);
                }
                catch (ArgumentOutOfRangeException)
                {
                    // Reject searches that leave the embedded ephemeris range.
                    throw new InvalidOperationException("No transfer window can be planned beyond DE440 coverage.");
                }
                if (best is null || candidate.RiskScore < best.RiskScore)
                    best = candidate;
            }
        }
        return best!;
    }

    internal static double GreenwichSiderealDegrees(DateTimeOffset utc)
    {
        var julianDay = 2440587.5 + (utc - DateTimeOffset.UnixEpoch).TotalDays;
        var centuries = (julianDay - 2451545.0) / 36525;
        var degrees = 280.46061837 + 360.98564736629 * (julianDay - 2451545.0)
                      + 0.000387933 * centuries * centuries
                      - centuries * centuries * centuries / 38710000;
        return OrbitGeometry.WrapDegrees(degrees);
    }
}

namespace Sim.Mission;

public enum RecoveryOutcome { Recovered, NoDeorbitFuel, EntryEnvelopeExceeded }
public sealed record EarthRecoveryResult(RecoveryOutcome Outcome, double DeorbitDeltaVMps,
    double PropellantUsedKg, double EntrySpeedMps, double Hours, double? LatitudeDeg, double? LongitudeDeg);

public static class EarthRecovery
{
    public static EarthRecoveryResult Execute(GuidedFlightResult flight, PayloadPart capsule, DateTimeOffset launchUtc)
    {
        const double mu = 398600.4418;
        const double radiusKm = 6371;
        const double interfaceRadius = radiusKm + 100;
        var r = flight.FinalPositionM / 1000;
        var v = flight.FinalVelocityMps / 1000;
        var radius = r.Length;
        if (radius <= interfaceRadius || capsule.CaptureMotor is not { } motor)
            return new(RecoveryOutcome.EntryEnvelopeExceeded, 0, 0, 0, 0, null, null);
        var radial = r.Normalized;
        var tangent = (v - radial * Vector3d.Dot(v, radial)).Normalized;
        var periapsis = radiusKm - 50;
        var semiMajor = (radius + periapsis) / 2;
        var eccentricity = (radius - periapsis) / (radius + periapsis);
        var deorbitSpeed = Math.Sqrt(mu * (2 / radius - 1 / semiMajor));
        var impulse = (v - tangent * deorbitSpeed).Length * 1000;
        if (!double.IsFinite(impulse))
            return new(RecoveryOutcome.EntryEnvelopeExceeded, 0, 0, 0, 0, null, null);
        if (impulse > motor.CapacityMps(capsule.MassKg))
            return new(RecoveryOutcome.NoDeorbitFuel, impulse, 0, 0, 0, null, null);
        var exhaust = motor.SpecificImpulseS * MissionPlanner.StandardGravity;
        var burned = capsule.MassKg * (1 - Math.Exp(-impulse / exhaust));
        var entrySpeed = Math.Sqrt(mu * (2 / interfaceRadius - 1 / semiMajor));
        var horizontal = radius * deorbitSpeed / interfaceRadius;
        var angle = Math.Acos(Math.Clamp(horizontal / entrySpeed, 0, 1)) * 180 / Math.PI;
        var eccentric = 2 * Math.PI - Math.Acos(Math.Clamp(
            (1 - interfaceRadius / semiMajor) / eccentricity, -1, 1));
        var seconds = (eccentric - eccentricity * Math.Sin(eccentric) - Math.PI)
            / Math.Sqrt(mu / Math.Pow(semiMajor, 3));
        if (entrySpeed > 8.5 || angle > 12)
            return new(RecoveryOutcome.EntryEnvelopeExceeded, impulse, burned, entrySpeed * 1000,
                seconds / 3600, null, null);
        var anomaly = Math.Atan2(Math.Sqrt(1 - eccentricity * eccentricity) * Math.Sin(eccentric),
            Math.Cos(eccentric) - eccentricity);
        var arc = anomaly + Math.PI;
        var entry = radial * Math.Cos(arc) + tangent * Math.Sin(arc);
        var time = launchUtc.AddSeconds(flight.DurationSeconds + seconds);
        var longitude = Math.Atan2(entry.Y, entry.X) * 180 / Math.PI - MoonWindowFinder.GreenwichSiderealDegrees(time);
        return new(RecoveryOutcome.Recovered, impulse, burned, entrySpeed * 1000,
            (seconds + 900) / 3600, Math.Asin(Math.Clamp(entry.Z, -1, 1)) * 180 / Math.PI,
            OrbitGeometry.WrapLongitude(longitude));
    }
}

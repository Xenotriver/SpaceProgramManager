namespace Sim.Mission;

public sealed record LunarCaptureMotor(double PropellantKg, double SpecificImpulseS)
{
    public double CapacityMps(double wetMassKg)
        => SpecificImpulseS * MissionPlanner.StandardGravity
            * Math.Log(wetMassKg / (wetMassKg - PropellantKg));
}

public sealed record LunarInsertionResult(double PeriapsisKm, double ApoapsisKm,
    double InclinationDeg, double AscendingNodeDeg, double PhaseDeg,
    double ConsumedPropellantKg, double RemainingPropellantKg);

/// <summary>Impulsive insertion at the closest sampled point of the lunar approach.</summary>
public static class LunarInsertion
{
    internal const double Mu = 4902.8001; // km^3 / s^2
    internal const double RadiusKm = 1737.4;
    private static readonly Vector3d North = new(0, 0, 1);

    internal static Vector3d CircularVelocity(TranslunarSample sample)
    {
        var radial = sample.MoonRelativePositionKm.Normalized;
        var incoming = sample.MoonRelativeVelocityKmPerSecond;
        var transverse = incoming - radial * Vector3d.Dot(incoming, radial);
        var tangent = transverse.Length > 1e-9 ? transverse.Normalized
            : Vector3d.Cross(radial, Math.Abs(radial.Z) < 0.9 ? North : new Vector3d(1, 0, 0)).Normalized;
        return tangent * Math.Sqrt(Mu / sample.MoonRelativePositionKm.Length);
    }

    public static LunarInsertionResult? Execute(TranslunarSample sample, PayloadPart payload)
    {
        var position = sample.MoonRelativePositionKm;
        var radius = position.Length;
        if (!(radius > RadiusKm) || payload.CaptureMotor is not { } motor)
            return null;

        var incoming = sample.MoonRelativeVelocityKmPerSecond;
        var target = CircularVelocity(sample);
        var impulse = target - incoming;
        var exhaust = motor.SpecificImpulseS * MissionPlanner.StandardGravity;
        var fuel = payload.MassKg * (1 - Math.Exp(-impulse.Length * 1000 / exhaust));
        if (!double.IsFinite(fuel) || fuel > motor.PropellantKg)
            return null;

        var velocity = incoming + impulse;
        var angular = Vector3d.Cross(position, velocity);
        var normal = angular.Normalized;
        var eccentricity = (Vector3d.Cross(velocity, angular) / Mu - position / radius).Length;
        var parameter = angular.Length * angular.Length / Mu;
        var periapsis = parameter / (1 + eccentricity) - RadiusKm;
        var apoapsis = parameter / (1 - eccentricity) - RadiusKm;
        if (!(periapsis > 0) || eccentricity >= 1)
            return null;
        var node = Vector3d.Cross(North, normal);
        var phaseOrigin = node.Length > 1e-10 ? node.Normalized : new Vector3d(1, 0, 0);
        var phase = Math.Atan2(Vector3d.Dot(position, Vector3d.Cross(normal, phaseOrigin)),
            Vector3d.Dot(position, phaseOrigin));
        return new LunarInsertionResult(periapsis, apoapsis,
            Math.Acos(Math.Clamp(normal.Z, -1, 1)) * 180 / Math.PI,
            OrbitGeometry.WrapDegrees(Math.Atan2(phaseOrigin.Y, phaseOrigin.X) * 180 / Math.PI),
            OrbitGeometry.WrapDegrees(phase * 180 / Math.PI),
            fuel, motor.PropellantKg - fuel);
    }
}

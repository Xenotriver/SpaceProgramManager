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

public sealed record LunarOrbitAim(double? ApoapsisKm, double? InclinationDeg)
{
    public bool IsValid => (ApoapsisKm is null or >= 10 and <= 60_000)
        && (InclinationDeg is null or >= 0 and <= 180);
}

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

    public static Vector3d? TargetVelocity(TranslunarSample sample, LunarOrbitAim? aim)
    {
        var circular = CircularVelocity(sample);
        if (aim is null) return circular;
        var radius = sample.MoonRelativePositionKm.Length;
        var apoapsis = aim.ApoapsisKm is { } altitude ? RadiusKm + altitude : radius;
        if (!aim.IsValid || apoapsis + 1e-8 < radius) return null;
        var radial = sample.MoonRelativePositionKm / radius;
        var tangent = circular.Normalized;
        if (aim.InclinationDeg is { } inclination)
        {
            var east = Vector3d.Cross(North, radial);
            var share = Math.Cos(inclination * Math.PI / 180);
            if (Math.Abs(share) > east.Length + 1e-9) return null;
            if (east.Length > 1e-10)
            {
                share = Math.Clamp(share / east.Length, -1, 1);
                east = east.Normalized;
                var northbound = Vector3d.Cross(radial, east);
                var northShare = Math.Sqrt(1 - share * share);
                if (Vector3d.Dot(tangent, northbound) < 0) northShare = -northShare;
                tangent = east * share + northbound * northShare;
            }
        }
        return tangent * Math.Sqrt(Mu * (2 / radius - 2 / (radius + apoapsis)));
    }

    public static LunarInsertionResult? Execute(TranslunarSample sample, PayloadPart payload,
        LunarOrbitAim? aim = null)
    {
        var position = sample.MoonRelativePositionKm;
        var radius = position.Length;
        if (!(radius > RadiusKm) || payload.CaptureMotor is not { } motor)
            return null;

        var incoming = sample.MoonRelativeVelocityKmPerSecond;
        if (TargetVelocity(sample, aim) is not { } target) return null;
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

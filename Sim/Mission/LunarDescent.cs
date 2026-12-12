using H3;
using Sim.Hex;

namespace Sim.Mission;

public sealed record LunarLandingSite(ulong Hex, double ElevationM);
public enum LunarDescentOutcome { Landed, Unreachable, InsufficientFuel, InsufficientThrust }
public sealed record LunarDescentSample(double Seconds, double HeightM, double SpeedMps, double PropellantKg);
public sealed record LunarDescentResult(LunarDescentOutcome Outcome, double CoastHours,
    double DurationSeconds, double RequiredDeltaVMps, double RemainingPropellantKg,
    IReadOnlyList<LunarDescentSample> Samples);

/// <summary>Guided descent from circular orbit over a mean sphere at the selected terrain elevation.</summary>
public static class LunarDescent
{
    private const double Spin = 2 * Math.PI / (655.728 * 3600);
    private static readonly DateTimeOffset OrientationEpoch = DateTimeOffset.UnixEpoch;
    private static readonly Vector3d North = new(0, 0, 1);

    public static LunarDescentResult Execute(TranslunarSample arrival, LunarInsertionResult insertion,
        PayloadPart payload, LunarLandingSite site, DateTimeOffset insertionUtc)
    {
        var radius = arrival.MoonRelativePositionKm.Length;
        var surfaceRadius = LunarInsertion.RadiusKm + site.ElevationM / 1000;
        var reserve = insertion.RemainingPropellantKg;
        var motor = payload.CaptureMotor;
        if (radius <= surfaceRadius || !new H3Index(site.Hex).IsValidCell
            || motor is null || payload.DescentThrustN <= 0)
            return new(LunarDescentOutcome.Unreachable, 0, 0, 0, reserve, []);

        var radial = arrival.MoonRelativePositionKm.Normalized;
        var tangent = LunarInsertion.CircularVelocity(arrival).Normalized;
        var coastBeforeDescent = 0.0;
        var loweringDeltaV = 0.0;
        var lowOrbit = surfaceRadius + 100;
        if (radius > lowOrbit)
        {
            var semiMajor = (radius + lowOrbit) / 2;
            var highSpeed = Math.Sqrt(LunarInsertion.Mu / radius);
            var lowSpeed = Math.Sqrt(LunarInsertion.Mu / lowOrbit);
            var ellipseHighSpeed = Math.Sqrt(LunarInsertion.Mu * (2 / radius - 1 / semiMajor));
            var ellipseLowSpeed = Math.Sqrt(LunarInsertion.Mu * (2 / lowOrbit - 1 / semiMajor));
            loweringDeltaV = (highSpeed - ellipseHighSpeed + ellipseLowSpeed - lowSpeed) * 1000;
            var dryMass = payload.MassKg - motor.PropellantKg;
            var exhaust = motor.SpecificImpulseS * MissionPlanner.StandardGravity;
            reserve = (dryMass + reserve) * Math.Exp(-loweringDeltaV / exhaust) - dryMass;
            if (reserve < 0)
                return new(LunarDescentOutcome.InsufficientFuel, 0, 0, loweringDeltaV,
                    insertion.RemainingPropellantKg, []);
            coastBeforeDescent = Math.PI * Math.Sqrt(Math.Pow(semiMajor, 3) / LunarInsertion.Mu);
            radial = -radial;
            tangent = -tangent;
            radius = lowOrbit;
        }
        var normal = Vector3d.Cross(radial, tangent).Normalized;
        var meanMotion = Math.Sqrt(LunarInsertion.Mu / (radius * radius * radius));
        var (lat, lon) = HexGrid.ToLatLon(new H3Index(site.Hex));
        lat *= Math.PI / 180;
        lon *= Math.PI / 180;
        var insertionSeconds = (insertionUtc - OrientationEpoch).TotalSeconds + coastBeforeDescent;
        LunarDescentResult? best = null;
        foreach (var duration in new[] { 300.0, 450, 600, 900, 1200 })
        {
            double coast = 0;
            Vector3d surface = default;
            for (var iteration = 0; iteration < 8; iteration++)
            {
                var longitude = lon + Spin * (insertionSeconds + coast + duration);
                surface = new Vector3d(Math.Cos(lat) * Math.Cos(longitude),
                    Math.Cos(lat) * Math.Sin(longitude), Math.Sin(lat)) * surfaceRadius;
                var angle = Math.Atan2(Vector3d.Dot(surface, tangent), Vector3d.Dot(surface, radial));
                var burnAngle = angle - meanMotion * duration / 2;
                coast = ((burnAngle % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI)) / meanMotion;
            }
            if (Math.Abs(Vector3d.Dot(surface.Normalized, normal)) > Math.Sin(15 * Math.PI / 180))
                continue;

            var phase = meanMotion * coast;
            var start = (radial * Math.Cos(phase) + tangent * Math.Sin(phase)) * radius;
            var startVelocity = (-radial * Math.Sin(phase) + tangent * Math.Cos(phase)) * (meanMotion * radius);
            var surfaceVelocity = Vector3d.Cross(North, surface) * Spin;
            var trial = FollowDescent(start, startVelocity, surface, surfaceVelocity,
                coast, duration, payload, motor, reserve);
            trial = trial with
            {
                CoastHours = trial.CoastHours + coastBeforeDescent / 3600,
                RequiredDeltaVMps = trial.RequiredDeltaVMps + loweringDeltaV,
                RemainingPropellantKg = trial.Outcome == LunarDescentOutcome.Landed
                    ? trial.RemainingPropellantKg : insertion.RemainingPropellantKg,
            };
            if (trial.Outcome == LunarDescentOutcome.Landed) return trial;
            if (best is null || trial.Outcome != LunarDescentOutcome.Unreachable
                && (best.Outcome == LunarDescentOutcome.Unreachable || trial.RequiredDeltaVMps < best.RequiredDeltaVMps))
                best = trial;
        }
        return best ?? new(LunarDescentOutcome.Unreachable, 0, 0, 0,
            insertion.RemainingPropellantKg, []);
    }

    private static LunarDescentResult FollowDescent(Vector3d start, Vector3d startVelocity,
        Vector3d surface, Vector3d surfaceVelocity, double coast, double duration,
        PayloadPart payload, LunarCaptureMotor motor, double reserve)
    {
        const int steps = 240;
        var dryMass = payload.MassKg - motor.PropellantKg;
        var exhaust = motor.SpecificImpulseS * MissionPlanner.StandardGravity;
        var deltaV = 0.0;
        var samples = new List<LunarDescentSample>();
        var outcome = LunarDescentOutcome.Landed;
        var c = (surface - start) * 3 - (startVelocity * 2 + surfaceVelocity) * duration;
        var d = (start - surface) * 2 + (startVelocity + surfaceVelocity) * duration;
        for (var step = 0; step <= steps; step++)
        {
            var u = step / (double)steps;
            var position = start + startVelocity * (duration * u) + c * (u * u) + d * (u * u * u);
            var velocity = startVelocity + (c * (2 * u) + d * (3 * u * u)) / duration;
            var acceleration = (c * 2 + d * (6 * u)) / (duration * duration);
            var r = position.Length;
            var height = (r - surface.Length) * 1000;
            if (height < -0.01)
                return new(LunarDescentOutcome.Unreachable, coast / 3600, duration, deltaV, reserve, []);
            var thrustAcceleration = (acceleration + position * (LunarInsertion.Mu / (r * r * r))).Length * 1000;
            var mass = (dryMass + reserve) * Math.Exp(-deltaV / exhaust);
            if (outcome == LunarDescentOutcome.Landed && thrustAcceleration * mass > payload.DescentThrustN)
                outcome = LunarDescentOutcome.InsufficientThrust;
            if (outcome == LunarDescentOutcome.Landed && mass < dryMass)
                outcome = LunarDescentOutcome.InsufficientFuel;
            if (step % 4 == 0 && outcome == LunarDescentOutcome.Landed)
                samples.Add(new LunarDescentSample(duration * u, Math.Max(0, height),
                    (velocity - Vector3d.Cross(North, position) * Spin).Length * 1000, mass - dryMass));
            deltaV += thrustAcceleration * duration / steps * (step is 0 or steps ? 0.5 : 1);
        }
        var remaining = (dryMass + reserve) * Math.Exp(-deltaV / exhaust) - dryMass;
        if (outcome == LunarDescentOutcome.Landed && remaining < 0)
            outcome = LunarDescentOutcome.InsufficientFuel;
        return new(outcome, coast / 3600, duration, deltaV,
            outcome == LunarDescentOutcome.Landed ? remaining : reserve,
            outcome == LunarDescentOutcome.Landed ? samples : []);
    }
}

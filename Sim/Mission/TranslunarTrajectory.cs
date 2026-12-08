namespace Sim.Mission;

public sealed record TranslunarSample(double HoursAfterBurn, double EarthDistanceKm,
    double MoonDistanceKm, double MoonRelativeSpeedMps,
    Vector3d MoonRelativePositionKm, Vector3d MoonRelativeVelocityKmPerSecond);

public sealed record TranslunarResult(bool CloseApproach, double InjectionDeltaVMps,
    double ApproachMissKm, double MoonRelativeSpeedMps, double CaptureDeltaVMps,
    double FlightHours, double TargetApproachAltitudeKm,
    IReadOnlyList<TranslunarSample> Samples)
{
    public double CaptureInclinationDeg { get; init; }
    public double CaptureAscendingNodeDeg { get; init; }
    public double MinimumMoonDistanceKm => Samples.Count == 0 ? double.PositiveInfinity
        : Samples.Min(sample => sample.MoonDistanceKm);
    public bool LunarImpact => MinimumMoonDistanceKm <= 1737.4;
    public double CaptureOrbitAltitudeKm => MinimumMoonDistanceKm - 1737.4;
}

/// <summary>
/// Numerical Earth-Moon transfer shooting against DE440 geometry. The vehicle
/// is a point mass after a transfer impulse; Earth and Moon gravity are
/// integrated in 3D. A circularization impulse is budgeted at the closest
/// sampled approach, but powered lunar orbit insertion and descent are
/// separate phases.
/// </summary>
public static class TranslunarTrajectory
{
    private const double EarthMu = 398600.4418; // km^3 / s^2
    private const double MoonMu = 4902.8001;
    private const double EarthRadiusKm = 6371;
    private const double MoonRadiusKm = 1737.4;
    private const double MoonSphereOfInfluenceKm = 66_100;
    private const double StepSeconds = 60;

    private readonly record struct State(Vector3d Position, Vector3d Velocity);
    private readonly record struct Derivative(Vector3d Position, Vector3d Velocity);

    public static TranslunarResult Solve(LunarWindow window, OrbitTarget parking,
        double launchLatitudeDeg, double launchLongitudeDeg,
        double approachAltitudeKm = 10_000, MoonEphemeris? ephemeris = null,
        GuidedFlightResult? ascent = null)
    {
        ArgumentNullException.ThrowIfNull(window);
        ephemeris ??= MoonEphemeris.Default;
        if (parking.BodyKey != "earth" || parking.PeriapsisKm < 100
            || parking.ApoapsisKm < parking.PeriapsisKm
            || !double.IsFinite(approachAltitudeKm) || approachAltitudeKm is < 10 or > 60_000
            || !double.IsFinite(window.FlightHours) || window.FlightHours is < 24 or > 240)
            throw new ArgumentException("Invalid translunar target or parking orbit.");
        var coast = (window.BurnUtc - window.LaunchUtc).TotalHours;
        var (radial, tangent) = MoonWindowFinder.ParkingFrame(parking,
            launchLatitudeDeg, launchLongitudeDeg, window.LaunchUtc, coast);
        var radius = EarthRadiusKm + parking.PeriapsisKm;
        var apoapsis = EarthRadiusKm + parking.ApoapsisKm;
        var parkingSemiMajor = (radius + apoapsis) / 2;
        var parkingSpeed = Math.Sqrt(EarthMu * (2 / radius - 1 / parkingSemiMajor));
        var position = radial * radius;
        var parkingVelocity = tangent * parkingSpeed;
        if (ascent is not null)
        {
            var coastSeconds = (window.BurnUtc - window.LaunchUtc).TotalSeconds
                - ascent.DurationSeconds;
            if (!ascent.OrbitAchieved || coastSeconds < 0
                || ascent.FinalPositionM.Length < EarthRadiusKm * 1000
                || !double.IsFinite(ascent.FinalVelocityMps.Length))
                throw new ArgumentException("The achieved Earth orbit cannot coast to the transfer burn.", nameof(ascent));
            var coastState = Coast(new State(ascent.FinalPositionM / 1000,
                ascent.FinalVelocityMps / 1000), coastSeconds);
            position = coastState.Position;
            parkingVelocity = coastState.Velocity;
            radius = position.Length;
        }
        var arrivalMoon = ephemeris.At(window.ArrivalUtc);
        var arrivalDirection = arrivalMoon.PositionKm.Normalized;
        var approachRadial = -arrivalDirection;
        var target = arrivalMoon.PositionKm + approachRadial * (MoonRadiusKm + approachAltitudeKm);
        var transferSemiMajor = (radius + arrivalMoon.PositionKm.Length) / 2;
        var transferSpeed = Math.Sqrt(EarthMu * (2 / radius - 1 / transferSemiMajor));
        var velocity = parkingVelocity.Normalized * transferSpeed;

        var totalSeconds = (window.ArrivalUtc - window.BurnUtc).TotalSeconds;
        var steps = (int)Math.Ceiling(totalSeconds / StepSeconds);
        var step = totalSeconds / steps;
        var moon = new Vector3d[steps + 1];
        var moonMid = new Vector3d[steps];
        for (var index = 0; index <= steps; index++)
        {
            moon[index] = ephemeris.At(window.BurnUtc.AddSeconds(index * step)).PositionKm;
            if (index < steps)
                moonMid[index] = ephemeris.At(window.BurnUtc.AddSeconds((index + 0.5) * step)).PositionKm;
        }

        // Finite-difference shooting adjusts all three velocity components.
        // A bounded correction keeps a poor initial window from producing an
        // unphysical one-step solution.
        foreach (var gravityScale in new[] { 0.0, 0.25, 0.5, 0.75, 1.0 })
        {
            for (var iteration = 0; iteration < 12; iteration++)
            {
                var baseEnd = Integrate(position, velocity, moon, moonMid, step,
                    gravityScale).Position;
                var residual = target - baseEnd;
                if (residual.Length < 20) break;
                const double perturb = 0.0001; // 0.1 m/s
                var dx = (Integrate(position, velocity + new Vector3d(perturb, 0, 0),
                    moon, moonMid, step, gravityScale).Position - baseEnd) / perturb;
                var dy = (Integrate(position, velocity + new Vector3d(0, perturb, 0),
                    moon, moonMid, step, gravityScale).Position - baseEnd) / perturb;
                var dz = (Integrate(position, velocity + new Vector3d(0, 0, perturb),
                    moon, moonMid, step, gravityScale).Position - baseEnd) / perturb;
                var correction = SolveLinear(dx, dy, dz, residual);
                if (!double.IsFinite(correction.Length)) break;
                var maximumCorrection = residual.Length < 10_000 ? 0.05 : 0.3;
                if (correction.Length > maximumCorrection)
                    correction *= maximumCorrection / correction.Length;
                var bestVelocity = velocity;
                var bestMiss = residual.Length;
                for (var fraction = 1.0; fraction >= 1.0 / 1024; fraction *= 0.5)
                {
                    var candidate = velocity + correction * fraction;
                    var candidateMiss = (target - Integrate(position, candidate,
                        moon, moonMid, step, gravityScale).Position).Length;
                    if (candidateMiss >= bestMiss) continue;
                    bestMiss = candidateMiss;
                    bestVelocity = candidate;
                }
                if (bestVelocity == velocity) break;
                velocity = bestVelocity;
            }
        }

        // The arrival-point residual is not the perilune altitude. Correct the
        // initial impulse against the closest approach actually integrated,
        // while refusing candidate paths that intersect either body.
        velocity = RefinePerilune(position, velocity, moon, moonMid, step,
            MoonRadiusKm + approachAltitudeKm);
        var samples = new List<TranslunarSample>();
        Integrate(position, velocity, moon, moonMid, step, 1, samples);
        var closest = samples.MinBy(sample => sample.MoonDistanceKm)!;
        var miss = Math.Abs(closest.MoonDistanceKm - (MoonRadiusKm + approachAltitudeKm));
        var approachRadius = closest.MoonDistanceKm;
        var moonRadial = closest.MoonRelativePositionKm.Normalized;
        var transverse = closest.MoonRelativeVelocityKmPerSecond
            - moonRadial * Vector3d.Dot(closest.MoonRelativeVelocityKmPerSecond, moonRadial);
        var circularSpeed = Math.Sqrt(MoonMu / approachRadius);
        var circularDirection = transverse.Length > 1e-9 ? transverse.Normalized
            : Vector3d.Cross(moonRadial, Math.Abs(moonRadial.Z) < 0.9
                ? new Vector3d(0, 0, 1) : new Vector3d(1, 0, 0)).Normalized;
        var captureImpulse = (closest.MoonRelativeVelocityKmPerSecond
            - circularDirection * circularSpeed).Length * 1000;
        var orbitalNormal = Vector3d.Cross(moonRadial, circularDirection).Normalized;
        var ascendingNode = Vector3d.Cross(new Vector3d(0, 0, 1), orbitalNormal);
        return new TranslunarResult(closest.MoonDistanceKm < MoonSphereOfInfluenceKm
                                    && samples.All(sample => sample.EarthDistanceKm > EarthRadiusKm
                                        && sample.MoonDistanceKm > MoonRadiusKm),
            (velocity - parkingVelocity).Length * 1000, miss,
            closest.MoonRelativeSpeedMps, captureImpulse,
            totalSeconds / 3600, approachAltitudeKm, samples)
        {
            CaptureInclinationDeg = Math.Acos(Math.Clamp(orbitalNormal.Z, -1, 1)) * 180 / Math.PI,
            CaptureAscendingNodeDeg = ascendingNode.Length < 1e-10 ? 0
                : OrbitGeometry.WrapDegrees(Math.Atan2(ascendingNode.Y, ascendingNode.X) * 180 / Math.PI),
        };
    }

    private static State Coast(State initial, double durationSeconds)
    {
        var state = initial;
        var steps = (int)Math.Ceiling(durationSeconds / StepSeconds);
        if (steps == 0) return state;
        var step = durationSeconds / steps;
        for (var index = 0; index < steps; index++)
        {
            var k1 = Rate(state, default, 0);
            var k2 = Rate(Add(state, k1, step / 2), default, 0);
            var k3 = Rate(Add(state, k2, step / 2), default, 0);
            var k4 = Rate(Add(state, k3, step), default, 0);
            state = new State(
                state.Position + (k1.Position + k2.Position * 2 + k3.Position * 2 + k4.Position) * (step / 6),
                state.Velocity + (k1.Velocity + k2.Velocity * 2 + k3.Velocity * 2 + k4.Velocity) * (step / 6));
        }
        return state;
    }

    private static State Integrate(Vector3d position, Vector3d velocity,
        IReadOnlyList<Vector3d> moon, IReadOnlyList<Vector3d> moonMid,
        double step, double gravityScale, List<TranslunarSample>? samples = null)
    {
        var state = new State(position, velocity);
        for (var index = 0; index < moonMid.Count; index++)
        {
            var k1 = Rate(state, moon[index], gravityScale);
            var k2 = Rate(Add(state, k1, step / 2), moonMid[index], gravityScale);
            var k3 = Rate(Add(state, k2, step / 2), moonMid[index], gravityScale);
            var k4 = Rate(Add(state, k3, step), moon[index + 1], gravityScale);
            state = new State(
                state.Position + (k1.Position + k2.Position * 2 + k3.Position * 2 + k4.Position) * (step / 6),
                state.Velocity + (k1.Velocity + k2.Velocity * 2 + k3.Velocity * 2 + k4.Velocity) * (step / 6));
            var relativePosition = state.Position - moon[index + 1];
            if (samples is not null && (index % 10 == 0 || index == moonMid.Count - 1
                                        || state.Position.Length < EarthRadiusKm
                                        || relativePosition.Length < 50_000))
            {
                var relativeVelocity = state.Velocity
                    - (moon[index + 1] - moon[index]) / step;
                samples.Add(new TranslunarSample((index + 1) * step / 3600,
                    state.Position.Length, relativePosition.Length,
                    relativeVelocity.Length * 1000, relativePosition, relativeVelocity));
            }
        }
        return state;
    }

    private static Vector3d RefinePerilune(Vector3d position, Vector3d velocity,
        IReadOnlyList<Vector3d> moon, IReadOnlyList<Vector3d> moonMid,
        double step, double targetRadiusKm)
    {
        double Closest(Vector3d candidate, out bool earthImpact)
        {
            var path = new List<TranslunarSample>();
            Integrate(position, candidate, moon, moonMid, step, 1, path);
            earthImpact = path.Any(sample => sample.EarthDistanceKm <= EarthRadiusKm);
            return path.Min(sample => sample.MoonDistanceKm);
        }

        var distance = Closest(velocity, out var initialEarthImpact);
        if (initialEarthImpact) return velocity;
        const double perturb = 0.0001; // 0.1 m/s
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var error = targetRadiusKm - distance;
            if (Math.Abs(error) <= 5) break;
            var gradient = new Vector3d(
                (Closest(velocity + new Vector3d(perturb, 0, 0), out _) - distance) / perturb,
                (Closest(velocity + new Vector3d(0, perturb, 0), out _) - distance) / perturb,
                (Closest(velocity + new Vector3d(0, 0, perturb), out _) - distance) / perturb);
            var gradientSquared = Vector3d.Dot(gradient, gradient);
            if (!double.IsFinite(gradientSquared) || gradientSquared < 1e-12) break;
            var correction = gradient * (error / gradientSquared);
            if (correction.Length > 0.1)
                correction *= 0.1 / correction.Length;
            var improved = false;
            for (var fraction = 1.0; fraction >= 1.0 / 64; fraction *= 0.5)
            {
                var candidate = velocity + correction * fraction;
                var candidateDistance = Closest(candidate, out var earthImpact);
                if (earthImpact || candidateDistance <= MoonRadiusKm
                    || Math.Abs(targetRadiusKm - candidateDistance) >= Math.Abs(error))
                    continue;
                velocity = candidate;
                distance = candidateDistance;
                improved = true;
                break;
            }
            if (!improved) break;
        }
        return velocity;
    }

    private static State Add(State state, Derivative derivative, double scale)
        => new(state.Position + derivative.Position * scale,
            state.Velocity + derivative.Velocity * scale);

    private static Derivative Rate(State state, Vector3d moon, double gravityScale)
    {
        var earthDistance = Math.Max(1, state.Position.Length);
        var acceleration = state.Position * (-EarthMu / (earthDistance * earthDistance * earthDistance));
        if (gravityScale > 0)
        {
            var moonOffset = moon - state.Position;
            var moonDistance = Math.Max(1, moonOffset.Length);
            var moonLength = moon.Length;
            acceleration += moonOffset * (gravityScale * MoonMu / (moonDistance * moonDistance * moonDistance))
                - moon * (gravityScale * MoonMu / (moonLength * moonLength * moonLength));
        }
        return new Derivative(state.Velocity, acceleration);
    }

    private static Vector3d SolveLinear(Vector3d a, Vector3d b, Vector3d c, Vector3d result)
    {
        var determinant = Vector3d.Dot(a, Vector3d.Cross(b, c));
        if (Math.Abs(determinant) < 1e-12)
            return new Vector3d(double.NaN, double.NaN, double.NaN);
        return new Vector3d(
            Vector3d.Dot(result, Vector3d.Cross(b, c)) / determinant,
            Vector3d.Dot(a, Vector3d.Cross(result, c)) / determinant,
            Vector3d.Dot(a, Vector3d.Cross(b, result)) / determinant);
    }
}

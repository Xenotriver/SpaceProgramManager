using Sim.World;
using System.Text.Json.Serialization;

namespace Sim.Mission;

public readonly record struct Vector3d(double X, double Y, double Z)
{
    [JsonIgnore] public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    [JsonIgnore] public Vector3d Normalized => this / Length;
    public static Vector3d operator +(Vector3d a, Vector3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vector3d operator -(Vector3d a) => new(-a.X, -a.Y, -a.Z);
    public static Vector3d operator *(Vector3d a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vector3d operator /(Vector3d a, double s) => new(a.X / s, a.Y / s, a.Z / s);
    public static double Dot(Vector3d a, Vector3d b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static Vector3d Cross(Vector3d a, Vector3d b)
        => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}

public sealed record GuidedFlightSample(double TimeSeconds, double AltitudeKm,
    double SpeedMps, double RemainingPropellantKg, int ActiveStage);

public sealed record StageSeparation(int StageIndex, double TimeSeconds,
    double AltitudeKm);

public sealed record GuidedFlightResult(bool LiftedOff, bool OrbitAchieved,
    double DurationSeconds, double MaximumAltitudeKm, double FinalPeriapsisKm,
    double? FinalApoapsisKm, IReadOnlyList<StageSeparation> Separations,
    IReadOnlyList<GuidedFlightSample> Samples, int FinalStageIndex = 0,
    double FinalRemainingPropellantKg = 0, double FinalMassKg = 0)
{
    // ECI metres and metres per second. Zero vectors identify legacy records.
    public Vector3d FinalPositionM { get; init; }
    public Vector3d FinalVelocityMps { get; init; }
}

/// <summary>
/// Deterministic three-dimensional point-mass ascent with staged thrust,
/// gravity, rotating atmosphere and a fixed automatic pitch program. It is an
/// actual trajectory integration, but not a high-fidelity guidance or launch-
/// window solver. No manual steering is exposed.
/// </summary>
public static class GuidedFlight
{
    private sealed record Body(double Mu, double RadiusM, double SpinRadiansPerSecond,
        double SurfaceDensity, double ScaleHeightM, double AtmosphereThrustFraction);

    private static readonly IReadOnlyDictionary<string, Body> Bodies = new Dictionary<string, Body>(StringComparer.Ordinal)
    {
        [KnownBodies.Earth] = new(3.986004418e14, 6_371_000, 2 * Math.PI / 86164.0905, 1.225, 8500, 0.85),
        [KnownBodies.Moon] = new(4.9048695e12, 1_737_400, 2 * Math.PI / (655.728 * 3600), 0, 1, 1),
        [KnownBodies.Mars] = new(4.282837e13, 3_389_500, 2 * Math.PI / (24.622962 * 3600), 0.02, 11000, 0.98),
    };

    public static GuidedFlightResult Simulate(VehicleManifest vehicle, OrbitTarget target,
        double launchLatitudeDeg, double launchLongitudeDeg, double diameterM,
        double stepSeconds = 1, double maximumSeconds = 14_400,
        DateTimeOffset? launchUtc = null)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(target);
        if (!Bodies.TryGetValue(target.BodyKey, out var body)
            || vehicle.Stages is null || vehicle.Stages.Count is < 1 or > 8
            || !double.IsFinite(vehicle.PayloadKg) || vehicle.PayloadKg < 0
            || vehicle.Stages.Any(stage => !double.IsFinite(stage.DryMassKg) || stage.DryMassKg <= 0
                || !double.IsFinite(stage.PropellantKg) || stage.PropellantKg <= 0
                || !double.IsFinite(stage.VacuumSpecificImpulseS) || stage.VacuumSpecificImpulseS <= 0
                || !double.IsFinite(stage.VacuumThrustN) || stage.VacuumThrustN <= 0)
            || !double.IsFinite(launchLatitudeDeg) || launchLatitudeDeg is < -90 or > 90
            || !double.IsFinite(launchLongitudeDeg)
            || !double.IsFinite(diameterM) || diameterM is < 0.1 or > 20
            || !double.IsFinite(stepSeconds) || stepSeconds is < 0.05 or > 5
            || !double.IsFinite(maximumSeconds) || maximumSeconds is < 1 or > 86_400
            || !double.IsFinite(target.PeriapsisKm) || target.PeriapsisKm < 0
            || !double.IsFinite(target.ApoapsisKm) || target.ApoapsisKm < target.PeriapsisKm
            || !double.IsFinite(target.InclinationDeg) || target.InclinationDeg is < 0 or > 180)
            throw new ArgumentException("Invalid vehicle, target or launch geometry.");

        var latitude = launchLatitudeDeg * Math.PI / 180;
        var longitude = (launchLongitudeDeg
            + (launchUtc is { } utc ? MoonWindowFinder.GreenwichSiderealDegrees(utc) : 0))
            * Math.PI / 180;
        var up0 = new Vector3d(Math.Cos(latitude) * Math.Cos(longitude),
            Math.Cos(latitude) * Math.Sin(longitude), Math.Sin(latitude));
        var position = up0 * body.RadiusM;
        var spinVector = new Vector3d(0, 0, body.SpinRadiansPerSecond);
        var velocity = Vector3d.Cross(spinVector, position);
        var area = Math.PI * diameterM * diameterM / 4;
        var stages = vehicle.Stages;
        var stageIndex = 0;
        var remainingPropellant = stages[0].PropellantKg;
        var parallelCorePropellant = stages[0].ParallelWithNext
            ? stages[1].PropellantKg : 0;
        var mass = vehicle.PayloadKg + stages.Sum(stage => stage.DryMassKg + stage.PropellantKg);
        var separations = new List<StageSeparation>();
        var samples = new List<GuidedFlightSample>();
        var lifted = false;
        var orbitAchieved = false;
        var highest = 0.0;
        var lastSample = double.NegativeInfinity;
        var time = 0.0;

        for (; time <= maximumSeconds; time += stepSeconds)
        {
            var radius = position.Length;
            var altitude = radius - body.RadiusM;
            var up = position / radius;
            var localEast = Vector3d.Cross(new Vector3d(0, 0, 1), up);
            if (localEast.Length < 1e-10)
                localEast = new Vector3d(0, 1, 0);
            localEast = localEast.Normalized;
            var localNorth = Vector3d.Cross(up, localEast).Normalized;
            var eastComponent = Math.Cos(target.InclinationDeg * Math.PI / 180)
                                / Math.Max(0.01, Math.Cos(latitude));
            eastComponent = Math.Clamp(eastComponent, -1, 1);
            var horizontal = (localEast * eastComponent
                + localNorth * Math.Sqrt(Math.Max(0, 1 - eastComponent * eastComponent))).Normalized;
            var relativeVelocity = velocity - Vector3d.Cross(spinVector, position);
            var density = body.SurfaceDensity * Math.Exp(-Math.Max(0, altitude) / body.ScaleHeightM);
            var drag = relativeVelocity.Length < 1e-9 ? new Vector3d(0, 0, 0)
                : relativeVelocity * (-0.5 * density * 0.5 * area * relativeVelocity.Length / mass);
            var gravity = position * (-body.Mu / (radius * radius * radius));

            var thrustAcceleration = new Vector3d(0, 0, 0);
            if (stageIndex < stages.Count)
            {
                var stage = stages[stageIndex];
                var atmosphere = density / Math.Max(body.SurfaceDensity, 1e-9);
                var thrust = stage.VacuumThrustN * (1 - (1 - body.AtmosphereThrustFraction) * atmosphere);
                var flow = stage.VacuumThrustN / (stage.VacuumSpecificImpulseS * MissionPlanner.StandardGravity);
                var turn = Math.Clamp((altitude - 1_000) / 110_000, 0, 1);
                var radialFraction = 1 - 0.9 * turn;
                var direction = (up * radialFraction + horizontal * Math.Sqrt(1 - radialFraction * radialFraction)).Normalized;
                var throttle = 1.0;
                if (target.BodyKey != KnownBodies.Earth)
                {
                    // Closed-loop ascent for low gravity. Building tangential speed
                    // only after climbing avoids powering straight through escape.
                    var targetHeight = Math.Max(55_000, target.PeriapsisKm * 1000);
                    var radialSpeed = Vector3d.Dot(velocity, up);
                    var desiredRadial = Math.Clamp((targetHeight - altitude) / 45, -250, 550);
                    var tangentSpeed = Vector3d.Dot(velocity, horizontal);
                    var orbitalSpeed = Math.Sqrt(body.Mu / radius);
                    var desiredTangent = orbitalSpeed * Math.Clamp(altitude / targetHeight, 0, 1);
                    var accelerationDemand = up * ((desiredRadial - radialSpeed) / 20
                            - tangentSpeed * tangentSpeed / radius)
                        + horizontal * ((desiredTangent - tangentSpeed) / 20) - gravity - drag;
                    var availableThrust = thrust + (stage.ParallelWithNext ? stages[1].VacuumThrustN : 0);
                    throttle = Math.Clamp(accelerationDemand.Length * mass / availableThrust, 0, 1);
                    if (accelerationDemand.Length > 1e-9) direction = accelerationDemand.Normalized;
                }
                thrust *= throttle;
                flow *= throttle;
                var burned = Math.Min(remainingPropellant, flow * stepSeconds);
                var coreBurned = 0.0;
                if (stage.ParallelWithNext && stageIndex == 0)
                {
                    var core = stages[1];
                    var coreThrust = throttle * core.VacuumThrustN
                        * (1 - (1 - body.AtmosphereThrustFraction) * atmosphere);
                    var coreFlow = throttle * core.VacuumThrustN
                        / (core.VacuumSpecificImpulseS * MissionPlanner.StandardGravity);
                    coreBurned = Math.Min(parallelCorePropellant, coreFlow * stepSeconds);
                    thrust += coreThrust;
                    parallelCorePropellant -= coreBurned;
                }
                thrustAcceleration = direction * (thrust / Math.Max(1, mass - (burned + coreBurned) * 0.5));
                mass -= burned + coreBurned;
                remainingPropellant -= burned;
                if (remainingPropellant <= 1e-6)
                {
                    if (stageIndex < stages.Count - 1)
                    {
                        mass -= stage.DryMassKg;
                        separations.Add(new StageSeparation(stageIndex, time + stepSeconds,
                            Math.Max(0, altitude) / 1000));
                    }
                    stageIndex++;
                    if (stageIndex < stages.Count)
                        remainingPropellant = stage.ParallelWithNext
                            ? parallelCorePropellant : stages[stageIndex].PropellantKg;
                }
            }

            var acceleration = gravity + drag + thrustAcceleration;
            velocity += acceleration * stepSeconds;
            position += velocity * stepSeconds;
            var nextAltitude = position.Length - body.RadiusM;
            highest = Math.Max(highest, nextAltitude);
            lifted |= nextAltitude > 1;
            if (time - lastSample >= 10 || time + stepSeconds >= maximumSeconds)
            {
                samples.Add(new GuidedFlightSample(time + stepSeconds,
                    Math.Max(0, nextAltitude) / 1000, velocity.Length,
                    remainingPropellant, stageIndex));
                lastSample = time;
            }
            var (periapsis, apoapsis) = OrbitApsides(position, velocity, body);
            if (periapsis >= Math.Max(50, target.PeriapsisKm * 0.9)
                && apoapsis is not null
                && nextAltitude >= target.PeriapsisKm * 900)
            {
                orbitAchieved = true;
                break;
            }
            if (nextAltitude < 0 && (lifted || time > 10))
                break;
            if (stageIndex >= stages.Count && time > 600 && nextAltitude < highest - 200_000)
                break;
        }
        var (finalPeriapsis, finalApoapsis) = OrbitApsides(position, velocity, body);
        return new GuidedFlightResult(lifted, orbitAchieved,
            Math.Min(time + stepSeconds, maximumSeconds), highest / 1000,
            finalPeriapsis, finalApoapsis, separations, samples,
            stageIndex, remainingPropellant, mass)
        {
            FinalPositionM = position,
            FinalVelocityMps = velocity,
        };
    }

    private static (double PeriapsisKm, double? ApoapsisKm) OrbitApsides(
        Vector3d position, Vector3d velocity, Body body)
    {
        var radius = position.Length;
        var angular = Vector3d.Cross(position, velocity).Length;
        var specificEnergy = velocity.Length * velocity.Length / 2 - body.Mu / radius;
        var eccentricity = Math.Sqrt(Math.Max(0,
            1 + 2 * specificEnergy * angular * angular / (body.Mu * body.Mu)));
        var periapsis = angular * angular / (body.Mu * (1 + eccentricity));
        double? apoapsis = specificEnergy < 0
            ? (angular * angular / (body.Mu * Math.Max(1e-12, 1 - eccentricity)) - body.RadiusM) / 1000
            : null;
        return ((periapsis - body.RadiusM) / 1000, apoapsis);
    }
}

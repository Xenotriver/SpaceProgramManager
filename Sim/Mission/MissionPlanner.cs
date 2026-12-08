using Sim.World;

namespace Sim.Mission;

public sealed record OrbitTarget(string BodyKey, double PeriapsisKm, double ApoapsisKm,
    double InclinationDeg);

public sealed record VehicleStage(double DryMassKg, double PropellantKg,
    double VacuumSpecificImpulseS, double VacuumThrustN,
    bool ParallelWithNext = false);

public sealed record VehicleManifest(double PayloadKg, IReadOnlyList<VehicleStage> Stages);

public sealed record MissionBudget(double LaunchToParkingMps, double PlaneChangeMps,
    double TransferMps, double CaptureMps, double LandingMps,
    double VehicleIdealMps, double VehicleLiftOffTwr, IReadOnlyList<string> Blockers)
{
    public double RequiredMps => LaunchToParkingMps + PlaneChangeMps + TransferMps
                                 + CaptureMps + LandingMps;
    public bool Feasible => Blockers.Count == 0;
}

/// <summary>
/// Deterministic patched-conic preflight estimates. These budgets are useful for
/// rejecting clearly impossible vehicles; actual windows and flights require an
/// ephemeris and guided trajectory integration.
/// </summary>
public static class MissionPlanner
{
    public const double StandardGravity = 9.80665;
    private const double EarthMoonDistanceM = 384_400_000;
    private static readonly IReadOnlyDictionary<string, (double Mu, double Radius, double Rotation, double Loss)> Bodies =
        new Dictionary<string, (double, double, double, double)>(StringComparer.Ordinal)
        {
            [KnownBodies.Earth] = (3.986004418e14, 6_371_000, 465.1, 1500),
            [KnownBodies.Moon] = (4.9048695e12, 1_737_400, 4.63, 250),
            [KnownBodies.Mars] = (4.282837e13, 3_389_500, 240.0, 900),
        };

    public static MissionBudget Evaluate(VehicleManifest vehicle, OrbitTarget parking,
        double launchLatitudeDeg, OrbitTarget? lunarDestination = null, bool lunarLanding = false,
        double marginFraction = 0.1)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(parking);
        if (!Bodies.TryGetValue(parking.BodyKey, out var body))
            throw new ArgumentOutOfRangeException(nameof(parking));
        ValidateOrbit(parking, body.Radius);
        if (!double.IsFinite(launchLatitudeDeg) || launchLatitudeDeg is < -90 or > 90
            || !double.IsFinite(marginFraction) || marginFraction is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(launchLatitudeDeg));
        if (lunarDestination is not null)
        {
            if (parking.BodyKey != KnownBodies.Earth || lunarDestination.BodyKey != KnownBodies.Moon)
                throw new ArgumentException("Only Earth-to-Moon transfers are supported.");
            ValidateOrbit(lunarDestination, Bodies[KnownBodies.Moon].Radius);
        }
        else if (lunarLanding)
            throw new ArgumentException("A lunar landing needs a lunar destination.");

        if (!double.IsFinite(vehicle.PayloadKg) || vehicle.PayloadKg < 0
            || vehicle.Stages is null || vehicle.Stages.Count == 0
            || vehicle.Stages.Any(stage => !double.IsFinite(stage.DryMassKg) || stage.DryMassKg <= 0
                || !double.IsFinite(stage.PropellantKg) || stage.PropellantKg <= 0
                || !double.IsFinite(stage.VacuumSpecificImpulseS) || stage.VacuumSpecificImpulseS <= 0
                || !double.IsFinite(stage.VacuumThrustN) || stage.VacuumThrustN <= 0))
            throw new ArgumentException("The vehicle needs a payload and valid powered stages.", nameof(vehicle));
        if (vehicle.Stages.Any(stage => stage.ParallelWithNext)
            && (vehicle.Stages.Count < 2 || !vehicle.Stages[0].ParallelWithNext
                || vehicle.Stages.Skip(1).Any(stage => stage.ParallelWithNext)))
            throw new ArgumentException("Only the first booster stage may burn beside the core.", nameof(vehicle));

        var latitude = Math.Abs(launchLatitudeDeg) * Math.PI / 180;
        var inclination = parking.InclinationDeg * Math.PI / 180;
        var parkingRadius = body.Radius + parking.PeriapsisKm * 1000;
        var parkingApoapsis = body.Radius + parking.ApoapsisKm * 1000;
        var parkingSemiMajor = (parkingRadius + parkingApoapsis) / 2;
        var parkingSpeed = Math.Sqrt(body.Mu * (2 / parkingRadius - 1 / parkingSemiMajor));
        var surfaceRotation = body.Rotation * Math.Cos(latitude);
        var launch = Math.Max(0, parkingSpeed - surfaceRotation) + body.Loss;
        var minInclination = Math.Abs(launchLatitudeDeg);
        var planeChange = parking.InclinationDeg >= minInclination ? 0
            : 2 * parkingSpeed * Math.Sin((minInclination - parking.InclinationDeg) * Math.PI / 360);
        double transfer = 0, capture = 0, landing = 0;
        if (lunarDestination is not null)
        {
            var transferSemiMajor = (parkingRadius + EarthMoonDistanceM) / 2;
            var perigeeTransferSpeed = Math.Sqrt(body.Mu * (2 / parkingRadius - 1 / transferSemiMajor));
            transfer = Math.Max(0, perigeeTransferSpeed - parkingSpeed);
            var apogeeTransferSpeed = Math.Sqrt(body.Mu * (2 / EarthMoonDistanceM - 1 / transferSemiMajor));
            var moonSpeed = Math.Sqrt(body.Mu / EarthMoonDistanceM);
            var vInfinity = Math.Abs(moonSpeed - apogeeTransferSpeed);
            var moon = Bodies[KnownBodies.Moon];
            var lunarRadius = moon.Radius + lunarDestination.PeriapsisKm * 1000;
            var arrivalSpeed = Math.Sqrt(vInfinity * vInfinity + 2 * moon.Mu / lunarRadius);
            var lunarApoapsis = moon.Radius + lunarDestination.ApoapsisKm * 1000;
            var lunarSemiMajor = (lunarRadius + lunarApoapsis) / 2;
            var lunarOrbitSpeed = Math.Sqrt(moon.Mu * (2 / lunarRadius - 1 / lunarSemiMajor));
            capture = Math.Max(0, arrivalSpeed - lunarOrbitSpeed);
            if (lunarLanding)
                landing = lunarOrbitSpeed + 150; // finite descent and hover reserve
        }

        double carried = vehicle.PayloadKg, ideal = 0;
        for (var index = vehicle.Stages.Count - 1; index >= 0; index--)
        {
            var stage = vehicle.Stages[index];
            var dry = carried + stage.DryMassKg;
            ideal += stage.VacuumSpecificImpulseS * StandardGravity
                * Math.Log((dry + stage.PropellantKg) / dry);
            carried = dry + stage.PropellantKg;
        }
        if (vehicle.Stages[0].ParallelWithNext)
        {
            // Replace the serial booster/core contribution with their actual
            // simultaneous burn followed by the remaining core propellant.
            var booster = vehicle.Stages[0];
            var core = vehicle.Stages[1];
            var boosterFlow = booster.VacuumThrustN / (booster.VacuumSpecificImpulseS * StandardGravity);
            var coreFlow = core.VacuumThrustN / (core.VacuumSpecificImpulseS * StandardGravity);
            var concurrentSeconds = booster.PropellantKg / boosterFlow;
            var coreBurn = Math.Min(core.PropellantKg, coreFlow * concurrentSeconds);
            var initialMass = carried;
            var afterParallel = initialMass - booster.PropellantKg - coreBurn;
            var effectiveExhaustVelocity = (booster.VacuumThrustN + core.VacuumThrustN)
                / (boosterFlow + coreFlow);
            var serialCoreMass = vehicle.PayloadKg
                + vehicle.Stages.Skip(2).Sum(stage => stage.DryMassKg + stage.PropellantKg)
                + core.DryMassKg;
            var serialBooster = booster.VacuumSpecificImpulseS * StandardGravity
                * Math.Log(initialMass / (initialMass - booster.PropellantKg));
            var serialCore = core.VacuumSpecificImpulseS * StandardGravity
                * Math.Log((serialCoreMass + core.PropellantKg) / serialCoreMass);
            ideal -= serialBooster + serialCore;
            ideal += effectiveExhaustVelocity * Math.Log(initialMass / afterParallel);
            var coreRemaining = core.PropellantKg - coreBurn;
            var afterSeparation = afterParallel - booster.DryMassKg;
            ideal += core.VacuumSpecificImpulseS * StandardGravity
                * Math.Log(afterSeparation / (afterSeparation - coreRemaining));
        }
        var first = vehicle.Stages[0];
        var liftOffThrust = first.VacuumThrustN
            + (first.ParallelWithNext ? vehicle.Stages[1].VacuumThrustN : 0);
        var twr = liftOffThrust / (carried * body.Mu / (body.Radius * body.Radius));
        var blockers = new List<string>();
        if (twr <= 1)
            blockers.Add("Lift-off thrust-to-weight ratio does not exceed 1.");
        if (ideal < (launch + planeChange + transfer + capture + landing) * (1 + marginFraction))
            blockers.Add("Available ideal delta-v is below the mission budget and reserve.");
        return new MissionBudget(launch, planeChange, transfer, capture, landing, ideal, twr, blockers);
    }

    private static void ValidateOrbit(OrbitTarget orbit, double radius)
    {
        if (!double.IsFinite(orbit.PeriapsisKm) || orbit.PeriapsisKm < 0
            || !double.IsFinite(orbit.ApoapsisKm) || orbit.ApoapsisKm < orbit.PeriapsisKm
            || !double.IsFinite(orbit.InclinationDeg) || orbit.InclinationDeg is < 0 or > 180
            || radius + orbit.ApoapsisKm * 1000 <= 0)
            throw new ArgumentException("Invalid orbit target.", nameof(orbit));
    }
}

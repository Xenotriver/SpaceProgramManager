using Sim.World;

namespace Sim.Hardware;

/// <summary>Deterministic one-stage vertical test flight; simplified drag, no guidance or orbital mechanics.</summary>
public static class VerticalFlight
{
    private const double StandardGravity = 9.80665;
    private const double StepSeconds = 0.25;
    private const double MaxSeconds = 7200;

    public static double SurfaceGravity(string bodyKey) => bodyKey switch
    {
        KnownBodies.Earth => 9.80665,
        KnownBodies.Moon => 1.62,
        KnownBodies.Mars => 3.71,
        _ => throw new ArgumentOutOfRangeException(nameof(bodyKey)),
    };

    private static double RadiusMeters(string bodyKey) => bodyKey switch
    {
        KnownBodies.Earth => 6_371_000,
        KnownBodies.Moon => 1_737_400,
        KnownBodies.Mars => 3_389_500,
        _ => throw new ArgumentOutOfRangeException(nameof(bodyKey)),
    };

    public static FlightResult Simulate(EnginePreset preset, string bodyKey, double structureMassKg,
        double propellantMassKg, double diameterM)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (!double.IsFinite(structureMassKg) || structureMassKg < 1
            || !double.IsFinite(propellantMassKg) || propellantMassKg < 1 || propellantMassKg > 100_000)
            throw new ArgumentOutOfRangeException(nameof(propellantMassKg), "Vehicle masses must be finite and positive.");
        if (!double.IsFinite(diameterM) || diameterM is < 0.1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(diameterM), "Rocket diameter must be 0.1–10 m.");

        var performance = EngineEvaluator.Evaluate(preset.Design with { TestAltitudeKm = 0 });
        if (!performance.CanRunTest || !double.IsFinite(performance.MassFlowKgS) || performance.MassFlowKgS <= 0)
            throw new ArgumentException("Engine cannot sustain a burn.", nameof(preset));

        // A solid motor contains its own grain; external fuel cannot be added.
        if (preset.Design.Architecture == EngineArchitecture.SolidMotor
            && Math.Abs(propellantMassKg - performance.PropellantMassKg) > 0.01)
            throw new ArgumentException("Solid propellant mass comes from the motor design.", nameof(propellantMassKg));

        var dryMass = structureMassKg + performance.DryMassKg;
        var gravity = SurfaceGravity(bodyKey);
        var radius = RadiusMeters(bodyKey);
        var seaFraction = bodyKey switch
        {
            KnownBodies.Earth => 1.0,
            KnownBodies.Mars => 0.006,
            _ => 0.0,
        };
        var scaleHeight = bodyKey == KnownBodies.Mars ? 11_000.0 : 8_500.0;
        var seaDensity = bodyKey switch
        {
            KnownBodies.Earth => 1.225,
            KnownBodies.Mars => 0.02,
            _ => 0.0,
        };
        const double dragCoefficient = 0.5;
        var frontalArea = Math.PI * diameterM * diameterM / 4;
        var thrustAtSurface = performance.VacuumThrustN
                             + (performance.ThrustN - performance.VacuumThrustN) * seaFraction;
        var twr = thrustAtSurface / ((dryMass + propellantMassKg) * gravity);
        var idealDeltaV = performance.VacuumSpecificImpulseS * StandardGravity
                          * Math.Log((dryMass + propellantMassKg) / dryMass);

        var height = 0.0;
        var velocity = 0.0;
        var maxHeight = 0.0;
        var remaining = propellantMassKg;
        var time = 0.0;
        var lifted = false;
        var burnTime = 0.0;
        var flow = preset.Design.Architecture == EngineArchitecture.SolidMotor
            ? propellantMassKg / performance.BurnTimeS
            : performance.MassFlowKgS;
        for (; time < MaxSeconds; time += StepSeconds)
        {
            var burning = remaining > 1e-9;
            var duration = burning ? Math.Min(StepSeconds, remaining / flow) : StepSeconds;
            var consumed = burning ? Math.Min(remaining, flow * duration) : 0;
            var meanMass = dryMass + remaining - consumed * 0.5;
            var fraction = seaFraction * Math.Exp(-height / scaleHeight);
            var thrust = burning
                ? performance.VacuumThrustN + (performance.ThrustN - performance.VacuumThrustN) * fraction
                : 0;
            // This first flight slice uses mean solid thrust. The detailed SRM
            // curve remains in the test stand, not in this ballistic integrator.
            var density = seaDensity * Math.Exp(-height / scaleHeight);
            var drag = 0.5 * density * dragCoefficient * frontalArea * velocity * Math.Abs(velocity);
            var acceleration = (thrust - drag) / meanMass - gravity * Math.Pow(radius / (radius + height), 2);
            if (!lifted && acceleration <= 0)
            {
                if (!burning)
                    break;
                remaining -= consumed;
                burnTime += duration;
                continue;
            }

            lifted = true;
            velocity += acceleration * duration;
            height = Math.Max(0, height + velocity * duration);
            maxHeight = Math.Max(maxHeight, height);
            remaining -= consumed;
            if (burning)
                burnTime += duration;
            if (height <= 0 && velocity < 0)
                break;
        }

        return new FlightResult(lifted, maxHeight / 1000, Math.Min(time + StepSeconds, MaxSeconds),
            burnTime, twr, idealDeltaV);
    }
}

public sealed record FlightResult(bool LiftedOff, double ApogeeKm, double FlightSeconds,
    double BurnSeconds, double InitialTwr, double IdealDeltaVMps);

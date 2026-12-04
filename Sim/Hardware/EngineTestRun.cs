using System.Globalization;
using Sim.Time;

namespace Sim.Hardware;

public enum EngineTestOutcome
{
    Nominal,
    Anomaly,
    Rud,
}

public sealed record EngineTestSample(
    double TimeS,
    double ChamberPressureBar,
    double ThrustN,
    double SpecificImpulseS,
    bool Disturbed);

/// <summary>
/// Deterministic outcome of one transient hardware test run. It reuses the
/// engine evaluator's burn curve and rolls reliability with the engine-free
/// PRNG; no campaign state or save data is involved.
/// </summary>
public sealed record EngineTestRunResult(
    EngineDesign Design,
    EnginePerformance Performance,
    ulong Attempt,
    ulong Seed,
    EngineTestOutcome Outcome,
    double EventTimeS,
    double DurationS,
    IReadOnlyList<EngineTestSample> Samples);

public static class EngineTestRunner
{
    private const double StandardGravity = 9.80665;
    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    /// <summary>Creates a run whose seed comes from the normalized design and attempt.</summary>
    public static EngineTestRunResult Create(EngineDesign design, ulong attempt = 0) =>
        CreateWithSeed(design, attempt, SeedFromDesign(design, attempt));

    /// <summary>Creates a run from an explicit seed, used by tests and fixed CLI markers.</summary>
    public static EngineTestRunResult CreateWithSeed(EngineDesign design, ulong attempt, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(design);

        var normalized = design.Normalized();
        var performance = EngineEvaluator.Evaluate(normalized);
        var random = new DeterministicRandom(DeterministicRandom.SeedFrom(seed));
        var failureOdds = 1.0 - performance.Reliability;
        var rudOdds = failureOdds * (0.25 + 0.75 * performance.Instability);
        var anomalyOdds = failureOdds * 0.30;
        var roll = random.NextDouble();
        var outcome = roll < rudOdds
            ? EngineTestOutcome.Rud
            : roll < rudOdds + anomalyOdds
                ? EngineTestOutcome.Anomaly
                : EngineTestOutcome.Nominal;

        var eventTimeS = outcome == EngineTestOutcome.Nominal
            ? -1
            : performance.BurnTimeS * (0.20 + 0.60 * random.NextDouble());

        var sampleCount = Math.Clamp((int)Math.Ceiling(performance.BurnTimeS * 4), 24, 80);
        var samples = new List<EngineTestSample>(sampleCount);
        for (var i = 0; i < sampleCount; i++)
        {
            var timeS = performance.BurnTimeS * (i + 1) / sampleCount;
            var disturbed = outcome != EngineTestOutcome.Nominal && timeS >= eventTimeS;
            var factor = disturbed
                ? outcome == EngineTestOutcome.Rud ? 0.0 : 0.85
                : 1.0;
            var pressure = Interpolate(performance.BurnCurve, timeS, sample => sample.ChamberPressureBar) * factor;
            var thrust = Interpolate(performance.BurnCurve, timeS, sample => sample.ThrustN) * factor;
            var massFlow = Interpolate(performance.BurnCurve, timeS, sample => sample.MassFlowKgS) * factor;
            var isp = massFlow > 0 ? thrust / (massFlow * StandardGravity) : 0;
            samples.Add(new EngineTestSample(timeS, pressure, thrust, isp, disturbed));
        }

        return new EngineTestRunResult(
            normalized,
            performance,
            attempt,
            seed,
            outcome,
            eventTimeS,
            performance.BurnTimeS,
            samples);
    }

    private static double Interpolate(
        IReadOnlyList<BurnSample> curve,
        double timeS,
        Func<BurnSample, double> value)
    {
        if (curve.Count == 0)
            return 0;
        if (timeS <= curve[0].TimeS)
            return value(curve[0]);

        for (var i = 1; i < curve.Count; i++)
        {
            if (timeS > curve[i].TimeS && i < curve.Count - 1)
                continue;

            var previous = curve[i - 1];
            var next = curve[i];
            var span = next.TimeS - previous.TimeS;
            var fraction = span > 0 ? Math.Clamp((timeS - previous.TimeS) / span, 0, 1) : 1;
            return Math.Clamp(
                value(previous) + (value(next) - value(previous)) * fraction,
                0,
                double.MaxValue);
        }

        return value(curve[^1]);
    }

    private static string CurveText(IReadOnlyList<EngineCurvePoint>? points) =>
        string.Join(";", points!.Select(point => $"{point.TimeFraction:R}x{point.ThrustMultiplier:R}"));

    private static ulong SeedFromDesign(EngineDesign design, ulong attempt)
    {
        var normalized = design.Normalized();
        var curveText = normalized.ThrustCurve is null
            ? string.Empty
            : $"|{CurveText(normalized.ThrustCurve)}";
        var clusterText = normalized.ChamberCount == 1
            ? string.Empty
            : $"|chambers={normalized.ChamberCount.ToString(CultureInfo.InvariantCulture)}";
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"{normalized.Architecture}|{normalized.PropellantId}|{normalized.ChamberMode}|" +
            $"{normalized.ChamberDiameterMm:R}|{normalized.ChamberLengthMm:R}|{normalized.TargetLStarM:R}|" +
            $"{normalized.ChamberPressureBar:R}|{normalized.ThroatDiameterMm:R}|{normalized.Nozzle}|" +
            $"{normalized.NozzleLengthMm:R}|{normalized.ExitDiameterMm:R}|{normalized.TestAltitudeKm:R}|" +
            $"{normalized.InjectorPressureDropBar:R}|{normalized.PumpMarginPercent:R}|" +
            $"{normalized.GrainOuterDiameterMm:R}|{normalized.GrainLengthMm:R}|{normalized.GrainWebMm:R}|" +
            $"{normalized.Grain}|{normalized.TestPropellantMassKg:R}|{normalized.DevelopmentPace:R}|" +
            $"{normalized.Quality}{curveText}{clusterText}|{attempt}");

        var hash = FnvOffset;
        foreach (var character in text)
        {
            hash ^= character;
            hash *= FnvPrime;
        }

        return DeterministicRandom.SeedFrom(hash);
    }
}

namespace Sim.Hardware;

/// <summary>One editable thrust multiplier at a fraction of the burn.</summary>
public sealed record EngineCurvePoint(double TimeFraction, double ThrustMultiplier);

/// <summary>
/// Transient thrust-vs-time curve override. Points are normalized fractions of
/// burn time and multipliers of the evaluator's nominal thrust; mass flow and
/// burn duration remain design-derived. No save data is involved.
/// </summary>
public static class EngineCurve
{
    public const double MaxMultiplier = 2.0;

    public static readonly IReadOnlyList<EngineCurvePoint> Flat =
    [
        new(0, 1),
        new(1, 1),
    ];

    public static readonly string[] PresetNames = ["flat", "boost", "taper", "spike"];

    public static IReadOnlyList<EngineCurvePoint>? Normalize(IReadOnlyList<EngineCurvePoint>? points)
    {
        if (points is null)
            return null;

        var sorted = points
            .Select(point => new EngineCurvePoint(
                Clamp(point.TimeFraction, 0, 1),
                Clamp(point.ThrustMultiplier, 0, MaxMultiplier)))
            .OrderBy(point => point.TimeFraction)
            .ThenBy(point => point.ThrustMultiplier)
            .ToList();
        if (sorted.Count == 0)
            return null;

        var merged = new List<EngineCurvePoint>(sorted.Count + 2);
        foreach (var point in sorted)
        {
            if (merged.Count > 0 && Math.Abs(merged[^1].TimeFraction - point.TimeFraction) < 1e-6)
                merged[^1] = point;
            else
                merged.Add(point);
        }

        if (merged.Count < 2)
            return null;
        if (merged[0].TimeFraction > 0)
            merged.Insert(0, new EngineCurvePoint(0, merged[0].ThrustMultiplier));
        if (merged[^1].TimeFraction < 1)
            merged.Add(new EngineCurvePoint(1, merged[^1].ThrustMultiplier));

        return merged.All(point => Math.Abs(point.ThrustMultiplier - 1) < 1e-6)
            ? null
            : merged;
    }

    public static double FactorAt(IReadOnlyList<EngineCurvePoint>? points, double fraction) =>
        FactorAtNormalized(Normalize(points), fraction);

    public static (double Mean, double Swing, double Severity) Metrics(IReadOnlyList<EngineCurvePoint>? points)
    {
        var normalized = Normalize(points);
        if (normalized is null)
            return (1, 0, 0);

        var mean = 0.0;
        for (var i = 1; i < normalized.Count; i++)
        {
            var previous = normalized[i - 1];
            var next = normalized[i];
            mean += (previous.ThrustMultiplier + next.ThrustMultiplier) * 0.5
                    * (next.TimeFraction - previous.TimeFraction);
        }

        var min = normalized.Min(point => point.ThrustMultiplier);
        var max = normalized.Max(point => point.ThrustMultiplier);
        var swing = max - min;
        var maxSlope = 0.0;
        for (var i = 1; i < normalized.Count; i++)
        {
            var previous = normalized[i - 1];
            var next = normalized[i];
            var span = Math.Max(1e-3, next.TimeFraction - previous.TimeFraction);
            maxSlope = Math.Max(maxSlope, Math.Abs(next.ThrustMultiplier - previous.ThrustMultiplier) / span);
        }

        var severity = Clamp(swing / 1.5 + maxSlope / 4.0, 0.08, 1);
        return (Clamp(mean, 0, MaxMultiplier), swing, severity);
    }

    /// <summary>Replaces the evaluator's steady curve with the edited profile.</summary>
    public static EnginePerformance Apply(EngineDesign design, EnginePerformance performance)
    {
        ArgumentNullException.ThrowIfNull(design);
        ArgumentNullException.ThrowIfNull(performance);

        var points = Normalize(design.ThrustCurve);
        if (points is null || !performance.CanRunTest)
            return performance;

        var (mean, swing, severity) = Metrics(points);
        var duration = performance.BurnTimeS;
        const int sampleCount = 64;
        var fractions = new SortedSet<double>(points.Select(point => point.TimeFraction));
        if (design.Architecture == EngineArchitecture.SolidMotor)
            fractions.UnionWith(performance.BurnCurve.Select(sample => sample.TimeS / duration));

        for (var i = 0; i < sampleCount; i++)
            fractions.Add(i / (double)(sampleCount - 1));

        var curve = new List<BurnSample>(fractions.Count);
        foreach (var fraction in fractions)
        {
            var timeS = duration * fraction;
            var factor = FactorAtNormalized(points, fraction);
            curve.Add(new BurnSample(
                timeS,
                Interpolate(performance.BurnCurve, timeS, sample => sample.ChamberPressureBar) * factor,
                Interpolate(performance.BurnCurve, timeS, sample => sample.ThrustN) * factor,
                Interpolate(performance.BurnCurve, timeS, sample => sample.Kn),
                Interpolate(performance.BurnCurve, timeS, sample => sample.MassFlowKgS)));
        }

        var totalImpulse = 0.0;
        var pressureIntegral = 0.0;
        for (var i = 1; i < curve.Count; i++)
        {
            var span = curve[i].TimeS - curve[i - 1].TimeS;
            totalImpulse += (curve[i - 1].ThrustN + curve[i].ThrustN) * 0.5 * span;
            pressureIntegral += (curve[i - 1].ChamberPressureBar + curve[i].ChamberPressureBar) * 0.5 * span;
        }

        var averageThrust = totalImpulse / duration;
        var flag = new StabilityFlag(
            "EDITED_THRUST_CURVE",
            "Edited thrust curve",
            $"Mean multiplier {mean:P0}, swing {swing:P0}; mass flow is unchanged.",
            severity,
            0.02 + 0.10 * severity,
            0.04 + 0.22 * severity);

        return performance with
        {
            ChamberPressureBar = design.Architecture == EngineArchitecture.SolidMotor
                ? curve.Max(sample => sample.ChamberPressureBar)
                : pressureIntegral / duration,
            ThrustN = averageThrust,
            VacuumThrustN = performance.VacuumThrustN * mean,
            SpecificImpulseS = performance.PropellantMassKg > 0
                ? totalImpulse / (performance.PropellantMassKg * EngineEvaluator.StandardGravity)
                : 0,
            VacuumSpecificImpulseS = performance.VacuumSpecificImpulseS * mean,
            ExitPressureBar = performance.ExitPressureBar * mean,
            TotalImpulseNs = totalImpulse,
            Reliability = Clamp(performance.Reliability - flag.ReliabilityPenalty, 0.05, 0.995),
            Instability = Clamp(performance.Instability + flag.VisualInstability, 0, 1),
            RudRisk = performance.Reliability - flag.ReliabilityPenalty < 0.65
                      || performance.Instability + flag.VisualInstability > 0.80,
            Flags = performance.Flags.Append(flag).ToArray(),
            BurnCurve = curve,
        };
    }

    public static IReadOnlyList<EngineCurvePoint>? Preset(string? name) => name?.ToLowerInvariant() switch
    {
        "flat" => null,
        "boost" =>
        [
            new(0, 0.85),
            new(0.25, 1.35),
            new(0.65, 1.15),
            new(1, 0.75),
        ],
        "taper" =>
        [
            new(0, 1.35),
            new(0.40, 1.10),
            new(0.80, 0.70),
            new(1, 0.45),
        ],
        "spike" =>
        [
            new(0, 0.40),
            new(0.35, 0.80),
            new(0.50, 2.00),
            new(0.65, 0.50),
            new(1, 0.20),
        ],
        _ => null,
    };

    private static double FactorAtNormalized(IReadOnlyList<EngineCurvePoint>? points, double fraction)
    {
        if (points is null)
            return 1;

        var t = Clamp(fraction, 0, 1);
        for (var i = 1; i < points.Count; i++)
        {
            var previous = points[i - 1];
            var next = points[i];
            if (t > next.TimeFraction && i < points.Count - 1)
                continue;

            var span = next.TimeFraction - previous.TimeFraction;
            var ratio = span > 0 ? Clamp((t - previous.TimeFraction) / span, 0, 1) : 1;
            return Clamp(
                previous.ThrustMultiplier + (next.ThrustMultiplier - previous.ThrustMultiplier) * ratio,
                0,
                MaxMultiplier);
        }

        return points.Count == 0 ? 1 : Clamp(points[^1].ThrustMultiplier, 0, MaxMultiplier);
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
            var ratio = span > 0 ? Clamp((timeS - previous.TimeS) / span, 0, 1) : 1;
            return value(previous) + (value(next) - value(previous)) * ratio;
        }

        return value(curve[^1]);
    }

    private static double Clamp(double value, double min, double max) =>
        Math.Min(max, Math.Max(min, double.IsFinite(value) ? value : min));
}

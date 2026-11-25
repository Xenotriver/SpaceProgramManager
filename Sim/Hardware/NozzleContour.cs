namespace Sim.Hardware;

public sealed record NozzleSample(double AxialMm, double RadiusMm);

/// <summary>
/// Sampled nozzle radius profile plus the derived divergence efficiency used by
/// the thrust model. The same contour drives the Godot cutaway and exhaust path.
/// </summary>
public sealed record NozzleContour(
    NozzleType Type,
    IReadOnlyList<NozzleSample> Samples,
    double DivergenceEfficiency,
    double MaxHalfAngleDeg,
    double ExpansionRatio)
{
    public NozzleSample Throat => Samples[0];
    public NozzleSample Exit => Samples[^1];
}

public static class NozzleMath
{
    public static double AreaRatioAtMach(double mach, double gamma)
    {
        var term = (2.0 / (gamma + 1.0)) * (1.0 + (gamma - 1.0) * 0.5 * mach * mach);
        return Math.Pow(term, (gamma + 1.0) / (2.0 * (gamma - 1.0))) / mach;
    }

    public static double SupersonicMachForAreaRatio(double areaRatio, double gamma)
    {
        var target = Math.Max(1.001, areaRatio);
        var low = 1.000001;
        var high = 2.0;
        while (AreaRatioAtMach(high, gamma) < target && high < 100)
        {
            high *= 1.5;
        }

        for (var i = 0; i < 80; i++)
        {
            var mid = (low + high) * 0.5;
            if (AreaRatioAtMach(mid, gamma) < target)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        return (low + high) * 0.5;
    }

    public static double StaticPressureRatio(double mach, double gamma) =>
        Math.Pow(1.0 + (gamma - 1.0) * 0.5 * mach * mach, -gamma / (gamma - 1.0));

    public static double MomentumCoefficient(double exitPressureRatio, double gamma)
    {
        var expansion = 1.0 - Math.Pow(exitPressureRatio, (gamma - 1.0) / gamma);
        var ideal = (2.0 * gamma * gamma / (gamma - 1.0))
                    * Math.Pow(2.0 / (gamma + 1.0), (gamma + 1.0) / (gamma - 1.0))
                    * expansion;
        return Math.Sqrt(Math.Max(0.0, ideal));
    }

    public static NozzleContour Build(
        EngineDesign design,
        double throatDiameterMm,
        double exitDiameterMm,
        double nozzleLengthMm,
        EngineQuality quality)
    {
        var samples = quality == EngineQuality.Accurate ? 48 : 20;
        var radiusThroat = throatDiameterMm * 0.5;
        var radiusExit = Math.Max(radiusThroat + 0.01, exitDiameterMm * 0.5);
        var points = new List<NozzleSample>(samples + 1);

        for (var i = 0; i <= samples; i++)
        {
            var t = (double)i / samples;
            var radius = design.Nozzle == NozzleType.Bell
                ? radiusThroat + (radiusExit - radiusThroat) * (1.0 - Math.Pow(1.0 - t, 1.75))
                : radiusThroat + (radiusExit - radiusThroat) * t;
            points.Add(new NozzleSample(nozzleLengthMm * t, radius));
        }

        double weightedEfficiency = 0;
        double areaSum = 0;
        var maxAngle = 0.0;
        for (var i = 1; i < points.Count; i++)
        {
            var previous = points[i - 1];
            var current = points[i];
            var dx = current.AxialMm - previous.AxialMm;
            var dr = current.RadiusMm - previous.RadiusMm;
            var angle = Math.Atan2(dr, dx);
            maxAngle = Math.Max(maxAngle, angle);
            var areaWeight = current.RadiusMm * current.RadiusMm - previous.RadiusMm * previous.RadiusMm;
            weightedEfficiency += areaWeight * (1.0 + Math.Cos(angle)) * 0.5;
            areaSum += areaWeight;
        }

        var efficiency = areaSum <= 0 ? 1.0 : weightedEfficiency / areaSum;
        return new NozzleContour(
            design.Nozzle,
            points,
            Math.Min(1.0, Math.Max(0.55, efficiency)),
            maxAngle * 180.0 / Math.PI,
            (radiusExit / radiusThroat) * (radiusExit / radiusThroat));
    }
}

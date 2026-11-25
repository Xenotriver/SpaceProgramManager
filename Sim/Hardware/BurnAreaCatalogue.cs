namespace Sim.Hardware;

public sealed record BurnAreaPoint(double RegressionFraction, double AreaMultiplier);

/// <summary>
/// Normalized grain burn-area curve. The points are tuned engineering curves,
/// not exact port geometry; they preserve the qualitative shape of each grain.
/// </summary>
public sealed record BurnAreaCurve(
    GrainGeometry Geometry,
    IReadOnlyList<BurnAreaPoint> Points,
    double InitialAreaFactor)
{
    public double At(double regressionFraction)
    {
        var u = Math.Min(1.0, Math.Max(0.0, regressionFraction));
        for (var i = 1; i < Points.Count; i++)
        {
            var right = Points[i];
            if (u > right.RegressionFraction && i < Points.Count - 1)
            {
                continue;
            }

            var left = Points[i - 1];
            var span = right.RegressionFraction - left.RegressionFraction;
            var t = span <= 0 ? 1 : (u - left.RegressionFraction) / span;
            var smooth = t * t * (3 - 2 * t);
            return left.AreaMultiplier + (right.AreaMultiplier - left.AreaMultiplier) * smooth;
        }

        return Points[^1].AreaMultiplier;
    }
}

public static class BurnAreaCatalogue
{
    public static IReadOnlyList<GrainGeometry> All { get; } = Enum.GetValues<GrainGeometry>();

    public static BurnAreaCurve For(GrainGeometry geometry) => geometry switch
    {
        GrainGeometry.EndBurner => new BurnAreaCurve(
            geometry,
            new[]
            {
                new BurnAreaPoint(0.00, 1.00),
                new BurnAreaPoint(0.70, 1.00),
                new BurnAreaPoint(0.92, 0.94),
                new BurnAreaPoint(1.00, 0.08),
            },
            InitialAreaFactor: -1),
        GrainGeometry.Tubular => new BurnAreaCurve(
            geometry,
            new[]
            {
                new BurnAreaPoint(0.00, 1.00),
                new BurnAreaPoint(0.55, 1.35),
                new BurnAreaPoint(0.85, 1.68),
                new BurnAreaPoint(1.00, 0.12),
            },
            InitialAreaFactor: 2),
        GrainGeometry.Cruciform => new BurnAreaCurve(
            geometry,
            new[]
            {
                new BurnAreaPoint(0.00, 1.00),
                new BurnAreaPoint(0.30, 1.26),
                new BurnAreaPoint(0.65, 1.44),
                new BurnAreaPoint(0.90, 0.78),
                new BurnAreaPoint(1.00, 0.10),
            },
            InitialAreaFactor: 2.5),
        GrainGeometry.MultiPerforated7 => new BurnAreaCurve(
            geometry,
            new[]
            {
                new BurnAreaPoint(0.00, 1.00),
                new BurnAreaPoint(0.50, 1.08),
                new BurnAreaPoint(0.82, 1.20),
                new BurnAreaPoint(1.00, 0.12),
            },
            InitialAreaFactor: 14),
        GrainGeometry.InternalBurningStar => new BurnAreaCurve(
            geometry,
            new[]
            {
                new BurnAreaPoint(0.00, 1.00),
                new BurnAreaPoint(0.35, 1.12),
                new BurnAreaPoint(0.70, 0.95),
                new BurnAreaPoint(0.90, 0.55),
                new BurnAreaPoint(1.00, 0.10),
            },
            InitialAreaFactor: 2.7),
        GrainGeometry.WagonWheel => new BurnAreaCurve(
            geometry,
            new[]
            {
                new BurnAreaPoint(0.00, 1.00),
                new BurnAreaPoint(0.30, 1.18),
                new BurnAreaPoint(0.65, 1.36),
                new BurnAreaPoint(0.90, 0.80),
                new BurnAreaPoint(1.00, 0.10),
            },
            InitialAreaFactor: 2.2),
        GrainGeometry.DogBone => new BurnAreaCurve(
            geometry,
            new[]
            {
                new BurnAreaPoint(0.00, 1.00),
                new BurnAreaPoint(0.30, 0.95),
                new BurnAreaPoint(0.65, 0.75),
                new BurnAreaPoint(0.90, 0.55),
                new BurnAreaPoint(1.00, 0.10),
            },
            InitialAreaFactor: 2.4),
        _ => throw new ArgumentOutOfRangeException(nameof(geometry), geometry, "Unknown grain geometry."),
    };

    public static string Label(GrainGeometry geometry) => geometry switch
    {
        GrainGeometry.EndBurner => "End burner",
        GrainGeometry.Tubular => "Tubular",
        GrainGeometry.Cruciform => "Cruciform",
        GrainGeometry.MultiPerforated7 => "Multi-perforated (7 hole)",
        GrainGeometry.InternalBurningStar => "Internal burning star",
        GrainGeometry.WagonWheel => "Wagon-wheel",
        GrainGeometry.DogBone => "Dog-bone",
        _ => geometry.ToString(),
    };
}

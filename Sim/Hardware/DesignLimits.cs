namespace Sim.Hardware;

/// <summary>Input envelope shared by the designer, presets and evaluator.</summary>
public readonly record struct DesignRange(double Min, double Max, bool Logarithmic = false)
{
    public double Clamp(double value) => double.IsFinite(value) ? Math.Clamp(value, Min, Max) : Min;

    public double FromFraction(double fraction)
    {
        if (!double.IsFinite(fraction) || fraction <= 0) return Min;
        if (fraction >= 1) return Max;
        return Logarithmic ? Min * Math.Pow(Max / Min, fraction) : Min + (Max - Min) * fraction;
    }

    public double Fraction(double value) => Logarithmic
        ? Math.Log(Clamp(value) / Min) / Math.Log(Max / Min)
        : (Clamp(value) - Min) / (Max - Min);
}

public static class DesignLimits
{
    public const int MaxChambers = 4;
    public static readonly DesignRange ChamberDiameterMm = new(40, 1200);
    public static readonly DesignRange ChamberLengthMm = new(60, 3000);
    public static readonly DesignRange TargetLStarM = new(0.1, 20);
    public static readonly DesignRange ChamberPressureBar = new(1, 120);
    public static readonly DesignRange ThroatDiameterMm = new(5, 600);
    public static readonly DesignRange NozzleLengthMm = new(20, 4000);
    public static readonly DesignRange ExitDiameterMm = new(ThroatDiameterMm.Min + 1, 3000);
    public static readonly DesignRange TestAltitudeKm = new(0, 100);
    public static readonly DesignRange InjectorPressureDropBar = new(0.1, 40);
    public static readonly DesignRange PumpMarginPercent = new(0, 100);
    public static readonly DesignRange GrainOuterDiameterMm = new(50, 2000);
    public static readonly DesignRange GrainLengthMm = new(100, 6000);
    public static readonly DesignRange GrainWebMm = new(5, 900);
    public static readonly DesignRange TestPropellantMassKg = new(1, 100000, Logarithmic: true);
    public static readonly DesignRange DevelopmentPace = new(0, 1);

    public static DesignRange ExitFor(double throat) =>
        ExitDiameterMm with { Min = ThroatDiameterMm.Clamp(throat) + 1 };
}

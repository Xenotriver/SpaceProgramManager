using Sim.Hardware;

namespace Sim.Tests;

public class EngineCurveTests
{
    [Fact]
    public void Normalize_SortsClampsDeduplicatesAndFillsEndpoints()
    {
        var normalized = EngineCurve.Normalize(
        [
            new EngineCurvePoint(0.8, 1.5),
            new EngineCurvePoint(0.2, 0.5),
            new EngineCurvePoint(0.2, 1.2),
            new EngineCurvePoint(-1, 9),
            new EngineCurvePoint(2, -3),
        ])!;

        Assert.Equal(4, normalized.Count);
        Assert.Equal(0, normalized[0].TimeFraction);
        Assert.Equal(2, normalized[0].ThrustMultiplier);
        Assert.Equal(0.2, normalized[1].TimeFraction);
        Assert.Equal(1.2, normalized[1].ThrustMultiplier);
        Assert.Equal(1, normalized[^1].TimeFraction);
        Assert.Equal(0, normalized[^1].ThrustMultiplier);
    }

    [Fact]
    public void Normalize_ReturnsNullForFlatOrTooShortCurves()
    {
        Assert.Null(EngineCurve.Normalize(EngineCurve.Flat));
        Assert.Null(EngineCurve.Normalize([new EngineCurvePoint(0.5, 1)]));
        Assert.Null(EngineCurve.Normalize(null));
    }

    [Fact]
    public void FactorAt_InterpolatesAndClamps()
    {
        var points = new[]
        {
            new EngineCurvePoint(0, 0.5),
            new EngineCurvePoint(0.5, 1.5),
            new EngineCurvePoint(1, 1),
        };

        Assert.Equal(0.5, EngineCurve.FactorAt(points, -1), 6);
        Assert.Equal(1, EngineCurve.FactorAt(points, 0.25), 6);
        Assert.Equal(1.5, EngineCurve.FactorAt(points, 0.5), 6);
        Assert.Equal(1.25, EngineCurve.FactorAt(points, 0.75), 6);
        Assert.Equal(1, EngineCurve.FactorAt(points, 2), 6);
    }

    [Fact]
    public void Evaluate_AppliesCurveToThrustPressureAndImpulseWithoutChangingFlow()
    {
        var baseline = EngineEvaluator.Evaluate(EngineDesign.PressureFedDefault);
        var edited = EngineEvaluator.Evaluate(EngineDesign.PressureFedDefault with
        {
            ThrustCurve = [new EngineCurvePoint(0, 1), new EngineCurvePoint(1, 1.5)],
        });

        Assert.Equal(baseline.ThrustN * 1.25, edited.ThrustN, 2);
        Assert.Equal(baseline.VacuumThrustN * 1.25, edited.VacuumThrustN, 2);
        Assert.Equal(baseline.TotalImpulseNs * 1.25, edited.TotalImpulseNs, 2);
        Assert.Equal(baseline.BurnTimeS, edited.BurnTimeS, 6);
        Assert.Equal(baseline.MassFlowKgS, edited.MassFlowKgS, 6);
        Assert.Equal(64, edited.BurnCurve.Count);
        var midpointFactor = 1 + 0.5 * (32.0 / 63);
        Assert.Equal(baseline.ThrustN, edited.BurnCurve[0].ThrustN, 2);
        Assert.Equal(baseline.ThrustN * midpointFactor, edited.BurnCurve[32].ThrustN, 2);
        Assert.Equal(baseline.ThrustN * 1.5, edited.BurnCurve[^1].ThrustN, 2);
        Assert.Equal(baseline.ChamberPressureBar * midpointFactor, edited.BurnCurve[32].ChamberPressureBar, 2);
    }

    [Fact]
    public void Evaluate_EditedSolidSummaryAgreesWithTheSampledCurve()
    {
        var edited = EngineEvaluator.Evaluate(EngineDesign.SolidDefault with
        {
            ThrustCurve = EngineCurve.Preset("taper"),
        });
        var impulse = edited.BurnCurve.Zip(edited.BurnCurve.Skip(1), (left, right) =>
            (left.ThrustN + right.ThrustN) * 0.5 * (right.TimeS - left.TimeS)).Sum();

        Assert.Equal(impulse, edited.TotalImpulseNs, 8);
        Assert.Equal(impulse / edited.BurnTimeS, edited.ThrustN, 8);
        Assert.Equal(impulse / (edited.PropellantMassKg * 9.80665), edited.SpecificImpulseS, 8);
        Assert.Equal(edited.BurnCurve.Max(sample => sample.ChamberPressureBar), edited.ChamberPressureBar, 8);
    }

    [Fact]
    public void Evaluate_PreservesAnEditedSpikeBetweenUniformSamples()
    {
        var baseline = EngineEvaluator.Evaluate(EngineDesign.PressureFedDefault);
        var design = EngineDesign.PressureFedDefault with
        {
            ThrustCurve =
            [
                new(0, 1), new(0.500, 1), new(0.501, 2), new(0.502, 1), new(1, 1),
            ],
        };
        var edited = EngineEvaluator.Evaluate(design);
        var run = EngineTestRunner.CreateWithSeed(design, 1, 2);
        var spike = Assert.Single(run.Samples, sample => sample.TimeS == 0.501 * edited.BurnTimeS);

        Assert.Equal(baseline.ThrustN * 2, edited.BurnCurve.Max(sample => sample.ThrustN), 6);
        Assert.Equal(baseline.TotalImpulseNs * 1.001, edited.TotalImpulseNs, 6);
        Assert.Equal(baseline.ThrustN * 2, spike.ThrustN, 6);
    }

    [Fact]
    public void Evaluate_AddsStabilityFlagAndRaisesRiskForSpikeCurve()
    {
        var baseline = EngineEvaluator.Evaluate(EngineDesign.PressureFedDefault);
        var edited = EngineEvaluator.Evaluate(EngineDesign.PressureFedDefault with
        {
            ThrustCurve = EngineCurve.Preset("spike"),
        });

        Assert.Contains(edited.Flags, flag => flag.Code == "EDITED_THRUST_CURVE");
        Assert.True(edited.Reliability < baseline.Reliability);
        Assert.True(edited.Instability > baseline.Instability);
        Assert.True(EngineCurve.Metrics(EngineCurve.Preset("spike")).Severity > 0.5);
    }

    [Fact]
    public void Presets_AreDeterministicAndDistinct()
    {
        Assert.Null(EngineCurve.Preset("flat"));
        Assert.Equal(EngineCurve.Preset("boost"), EngineCurve.Preset("boost"));
        Assert.NotEqual(EngineCurve.Preset("boost"), EngineCurve.Preset("taper"));
        var spike = EngineCurve.Preset("spike")!;
        Assert.Equal(0, spike[0].TimeFraction);
        Assert.Equal(2, spike.Max(point => point.ThrustMultiplier));
    }

    [Fact]
    public void DesignNormalization_ClampsCurvePoints()
    {
        var design = EngineDesign.PressureFedDefault with
        {
            ThrustCurve =
            [
                new EngineCurvePoint(-1, 9),
                new EngineCurvePoint(2, -3),
                new EngineCurvePoint(0.5, 1.4),
            ],
        };

        var curve = design.Normalized().ThrustCurve!;
        Assert.All(curve, point =>
        {
            Assert.InRange(point.TimeFraction, 0, 1);
            Assert.InRange(point.ThrustMultiplier, 0, EngineCurve.MaxMultiplier);
        });
    }

    [Fact]
    public void TestRunner_DefaultCurveKeepsTheStableCliSeed()
    {
        Assert.Equal(12963391760766257999UL, EngineTestRunner.Create(EngineDesign.PressureFedDefault).Seed);
    }

    [Fact]
    public void TestRunner_IncludesCurveInSeedAndSamples()
    {
        var plain = EngineTestRunner.Create(EngineDesign.PressureFedDefault, 3);
        var edited = EngineTestRunner.Create(EngineDesign.PressureFedDefault with
        {
            ThrustCurve = EngineCurve.Preset("taper"),
        }, 3);

        Assert.NotEqual(plain.Seed, edited.Seed);
        var fraction = plain.Samples[0].TimeS / plain.DurationS;
        var factor = EngineCurve.FactorAt(EngineCurve.Preset("taper"), fraction);
        Assert.Equal(plain.Samples[0].ThrustN * factor, edited.Samples[0].ThrustN, 2);
    }
}

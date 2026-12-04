using Sim.Hardware;

namespace Sim.Tests;

public class EngineTestRunTests
{
    [Theory]
    [InlineData(0.83, 0)]
    [InlineData(0.135, 1)]
    public void TestOdds_PartitionTheFailureBudget(double reliability, double instability)
    {
        var performance = EngineEvaluator.Evaluate(EngineDesign.PressureFedDefault) with
        {
            Reliability = reliability,
            Instability = instability,
        };
        var odds = EngineTestRunner.Odds(performance)!.Value;

        Assert.Equal(reliability, odds.Nominal, 12);
        Assert.InRange(odds.Anomaly, 0.0, 1.0 - reliability);
        Assert.InRange(odds.Rud, 0.0, 1.0 - reliability);
        Assert.Equal(1.0, odds.Nominal + odds.Anomaly + odds.Rud, 12);
    }

    [Fact]
    public void TestOdds_BenchmarkWarningsAddAnomaliesWithoutChangingRudOdds()
    {
        var normal = EngineEvaluator.Evaluate(EngineDesign.PressureFedDefault);
        var flag = new StabilityFlag("BENCHMARK", "Benchmark", "", 0.5, 0.08, 0.22)
        {
            AnomalyRange = new AnomalyPenaltyRange(0.07, 0.09),
        };
        var warned = normal with
        {
            Reliability = normal.Reliability - flag.ReliabilityPenalty,
            Instability = normal.Instability + flag.VisualInstability,
            Flags = normal.Flags.Append(flag).ToArray(),
        };
        var baselineOdds = EngineTestRunner.Odds(normal)!.Value;
        var warnedOdds = EngineTestRunner.Odds(warned)!.Value;

        Assert.Equal(baselineOdds.Rud, warnedOdds.Rud, 12);
        Assert.Equal(baselineOdds.Anomaly + flag.ReliabilityPenalty, warnedOdds.Anomaly, 12);
        Assert.Equal(1, warnedOdds.Nominal + warnedOdds.Anomaly + warnedOdds.Rud, 12);
    }

    [Fact]
    public void TestRunner_DoesNotRollOrEmitSamplesOutsideTheFlowModel()
    {
        var run = EngineTestRunner.Create(new EngineDesign { ChamberPressureBar = 1 });

        Assert.Equal(EngineTestOutcome.Unavailable, run.Outcome);
        Assert.Null(EngineTestRunner.Odds(run.Performance));
        Assert.Equal(0, run.DurationS);
        Assert.Equal(-1, run.EventTimeS);
        Assert.Empty(run.Samples);
    }

    [Fact]
    public void EngineTestRunner_SameDesignAndAttemptProducesIdenticalRun()
    {
        var design = EngineDesign.PressureFedDefault;
        var first = EngineTestRunner.Create(design, 7);
        var second = EngineTestRunner.Create(design, 7);

        Assert.Equal(first.Seed, second.Seed);
        Assert.Equal(first.Outcome, second.Outcome);
        Assert.Equal(first.EventTimeS, second.EventTimeS);
        Assert.Equal(first.Samples.Count, second.Samples.Count);
        for (var i = 0; i < first.Samples.Count; i++)
            Assert.Equal(first.Samples[i], second.Samples[i]);
    }

    [Fact]
    public void EngineTestRunner_DifferentAttemptsChangeTheRollSequence()
    {
        var outcomes = Enumerable.Range(0, 32)
            .Select(attempt => EngineTestRunner.Create(EngineDesign.PressureFedDefault, (ulong)attempt).Outcome)
            .Distinct()
            .ToList();

        Assert.True(outcomes.Count > 1, "attempts should explore different deterministic outcomes");
        Assert.NotEqual(
            EngineTestRunner.Create(EngineDesign.PressureFedDefault, 1).Seed,
            EngineTestRunner.Create(EngineDesign.PressureFedDefault, 2).Seed);
    }

    [Fact]
    public void DefaultDesignSeedProducesNominalRunWithoutDisturbance()
    {
        var run = EngineTestRunner.Create(EngineDesign.PressureFedDefault);

        Assert.Equal(EngineTestOutcome.Nominal, run.Outcome);
        Assert.True(run.EventTimeS < 0);
        Assert.All(run.Samples, sample =>
        {
            Assert.False(sample.Disturbed);
            Assert.True(sample.ThrustN > 0);
            Assert.True(sample.ChamberPressureBar > 0);
        });
    }

    [Fact]
    public void HighRiskSeedProducesRudAndTruncatesThrust()
    {
        var run = EngineTestRunner.CreateWithSeed(HighRiskDesign(), 1, 1);

        Assert.Equal(EngineTestOutcome.Rud, run.Outcome);
        Assert.InRange(run.EventTimeS, 0, run.DurationS);
        Assert.Contains(run.Samples, sample => sample.TimeS < run.EventTimeS && !sample.Disturbed);
        var after = run.Samples.Where(sample => sample.TimeS >= run.EventTimeS).ToList();
        Assert.NotEmpty(after);
        Assert.All(after, sample =>
        {
            Assert.True(sample.Disturbed);
            Assert.Equal(0, sample.ThrustN);
            Assert.Equal(0, sample.ChamberPressureBar);
        });
    }

    [Fact]
    public void AnomalySeedKeepsThrustButMarksDisturbedSamples()
    {
        var run = EngineTestRunner.CreateWithSeed(HighRiskDesign(), 1, 5);

        Assert.Equal(EngineTestOutcome.Anomaly, run.Outcome);
        var after = run.Samples.Where(sample => sample.TimeS >= run.EventTimeS).ToList();
        Assert.NotEmpty(after);
        Assert.All(after, sample =>
        {
            Assert.True(sample.Disturbed);
            Assert.True(sample.ThrustN > 0);
            Assert.True(sample.ThrustN < run.Performance.ThrustN);
        });
    }

    [Fact]
    public void TestSamplesAreTimeOrderedAndBounded()
    {
        var run = EngineTestRunner.CreateWithSeed(EngineDesign.SolidDefault, 1, 5);

        var previous = -1.0;
        foreach (var sample in run.Samples)
        {
            Assert.True(sample.TimeS > previous);
            Assert.True(sample.ChamberPressureBar >= 0);
            Assert.True(sample.ThrustN >= 0);
            Assert.True(sample.SpecificImpulseS >= 0);
            previous = sample.TimeS;
        }
        Assert.Equal(run.DurationS, run.Samples[^1].TimeS, 6);
    }

    private static EngineDesign HighRiskDesign() => new()
    {
        ChamberPressureBar = 78,
        InjectorPressureDropBar = 0.1,
        ExitDiameterMm = 600,
        NozzleLengthMm = 2000,
        DevelopmentPace = 1,
    };
}

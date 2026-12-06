using Sim.Hardware;

namespace Sim.Tests;

public class EngineBenchmarkTests
{
    [Fact]
    public void DocumentedVariants_KeepSeaLevelThrustAndFlightDurationNearReferences()
    {
        Assert.Equal(EngineBenchmarks.All.Count, EngineBenchmarks.All.Select(item => item.PresetId).Distinct().Count());
        foreach (var benchmark in EngineBenchmarks.All)
        {
            var preset = Assert.IsType<EnginePreset>(EnginePresetCatalogue.Find(benchmark.PresetId));
            var result = EngineEvaluator.Evaluate(preset.Design);
            Assert.InRange(benchmark.ThrustErrorFraction(result), 0, 0.1);
            if (benchmark.BurnErrorFraction(result) is { } error)
                Assert.InRange(error, 0, 0.1);
            Assert.StartsWith("https://", benchmark.SourceUrl);
        }
    }

    [Fact]
    public void UnsupportedSolidAndUnverifiedVariants_AreNotAdvertisedAsCalibrated()
    {
        Assert.Null(EngineBenchmarks.Find("tiny_tim_booster"));
        Assert.Null(EngineBenchmarks.Find("glushko_rd100"));
        Assert.Null(EngineBenchmarks.Find("ks50_liliput"));
    }
}

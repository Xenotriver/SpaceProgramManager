namespace Sim.Hardware;

/// <summary>Published vehicle-era targets, kept separate from design input and gameplay prices.</summary>
public sealed record EngineBenchmark(
    string PresetId, double SeaLevelThrustKn, double? FlightBurnSeconds, string SourceUrl)
{
    public double ThrustErrorFraction(EnginePerformance performance) =>
        Math.Abs(performance.ThrustN / 1000 - SeaLevelThrustKn) / SeaLevelThrustKn;

    public double? BurnErrorFraction(EnginePerformance performance) =>
        FlightBurnSeconds is { } seconds
            ? Math.Abs(performance.BurnTimeS - seconds) / seconds
            : null;
}

public static class EngineBenchmarks
{
    // Targets are vehicle/variant specific. XLR11 is the four-chamber 6000C4,
    // not the later uprated RM-13. Tiny Tim's 24-nozzle impulse is not supported
    // by the single-nozzle solid model and is deliberately NOT marked calibrated.
    public static IReadOnlyList<EngineBenchmark> All { get; } = Array.AsReadOnly(new[]
    {
        new EngineBenchmark("xlr11_rmi6000c4", 26.7, null,
            "https://en.wikipedia.org/wiki/Reaction_Motors_XLR11"),
        new EngineBenchmark("aerojet_wac_corporal", 6.7, 47,
            "https://en.wikipedia.org/wiki/WAC_Corporal"),
        new EngineBenchmark("v2_a4_model39", 245, 65,
            "https://en.wikipedia.org/wiki/V-2_rocket"),
        new EngineBenchmark("xlr10_rm2_viking", 92.5, 103,
            "https://en.wikipedia.org/wiki/Viking_(rocket)"),
    });

    public static EngineBenchmark? Find(string? presetId) =>
        All.FirstOrDefault(benchmark => benchmark.PresetId == presetId);
}

using Sim.Mission;
using Xunit;

namespace Sim.Tests;

public class TranslunarTrajectoryTests
{
    [Fact]
    public void De440TransferShootingProducesFiniteApproachAndCaptureBudget()
    {
        var parking = new OrbitTarget("earth", 200, 200, 28.5);
        var start = new DateTimeOffset(1969, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var window = MoonWindowFinder.Recommend(parking, 28.5, -80.6, start);
        var result = TranslunarTrajectory.Solve(window, parking, 28.5, -80.6);
        Assert.True(result.CloseApproach,
            $"miss={result.ApproachMissKm:F1} km injection={result.InjectionDeltaVMps:F0} m/s");
        Assert.InRange(result.ApproachMissKm, 0, 20_000);
        Assert.InRange(result.InjectionDeltaVMps, 2_000, 6_000);
        Assert.True(result.CaptureDeltaVMps > 0);
        Assert.InRange(result.CaptureInclinationDeg, 0, 180);
        Assert.InRange(result.CaptureAscendingNodeDeg, 0, 360);
        Assert.True(result.CaptureOrbitAltitudeKm > 0);
        Assert.Equal(10_000, result.TargetApproachAltitudeKm);
        Assert.Equal(Math.Abs(result.CaptureOrbitAltitudeKm - 10_000),
            result.ApproachMissKm, 6);
        Assert.All(result.Samples.Where(sample => sample.MoonDistanceKm < 50_000),
            sample => Assert.True(double.IsFinite(sample.MoonRelativeSpeedMps)));
        Assert.NotEmpty(result.Samples);
    }

    [Fact]
    public void FoundingScenarioWindowReportsClosestEncounterSeparatelyFromPointMiss()
    {
        var parking = new OrbitTarget("earth", 200, 200, 28.5);
        var start = new DateTimeOffset(1946, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var window = MoonWindowFinder.Recommend(parking, 28.5, -80.6, start);
        var result = TranslunarTrajectory.Solve(window, parking, 28.5, -80.6);
        Assert.Equal(result.MinimumMoonDistanceKm < 20_000 && !result.LunarImpact
            && result.Samples.All(sample => sample.EarthDistanceKm > 6371),
            result.CloseApproach);
        Assert.True(double.IsFinite(result.MinimumMoonDistanceKm));
        Assert.InRange(result.MoonRelativeSpeedMps, 500, 10_000);
    }

    [Fact]
    public void LowAltitudeRequestReportsFiniteActualClosestApproach()
    {
        var parking = new OrbitTarget("earth", 200, 200, 28.5);
        var start = new DateTimeOffset(1969, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var window = MoonWindowFinder.Recommend(parking, 28.5, -80.6, start);
        var result = TranslunarTrajectory.Solve(window, parking, 28.5, -80.6, 100);
        Assert.True(result.CloseApproach,
            $"closest={result.CaptureOrbitAltitudeKm:F0} km miss={result.ApproachMissKm:F0} km impact={result.LunarImpact}");
        Assert.Equal(100, result.TargetApproachAltitudeKm);
        Assert.InRange(result.CaptureOrbitAltitudeKm, 75, 125);
    }
}

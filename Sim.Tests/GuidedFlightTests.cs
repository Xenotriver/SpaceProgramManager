using Sim.Mission;
using Xunit;

namespace Sim.Tests;

public class GuidedFlightTests
{
    [Fact]
    public void GuidedFlightIsDeterministicAndSeparatesStages()
    {
        var vehicle = new VehicleManifest(1_000,
        [new VehicleStage(20_000, 250_000, 300, 8_000_000),
            new VehicleStage(4_000, 50_000, 340, 800_000)]);
        var target = new OrbitTarget("earth", 200, 200, 28.5);
        var first = GuidedFlight.Simulate(vehicle, target, 28.5, -80.6, 3.5);
        var second = GuidedFlight.Simulate(vehicle, target, 28.5, -80.6, 3.5);
        Assert.Equal(first.MaximumAltitudeKm, second.MaximumAltitudeKm);
        Assert.Equal(first.FinalPeriapsisKm, second.FinalPeriapsisKm);
        Assert.Equal(first.Samples, second.Samples);
        Assert.True(first.LiftedOff);
        Assert.True(first.MaximumAltitudeKm > 50);
        Assert.True(first.OrbitAchieved,
            $"apogee={first.FinalApoapsisKm:F0} km, perigee={first.FinalPeriapsisKm:F0} km, highest={first.MaximumAltitudeKm:F0} km");
        Assert.Single(first.Separations);
        Assert.NotEmpty(first.Samples);
    }

    [Fact]
    public void WeakRocketDoesNotClaimOrbit()
    {
        var vehicle = new VehicleManifest(100,
            [new VehicleStage(1_000, 1_000, 220, 5_000)]);
        var result = GuidedFlight.Simulate(vehicle,
            new OrbitTarget("earth", 200, 200, 28.5), 28.5, 0, 1);
        Assert.False(result.OrbitAchieved);
        Assert.False(result.LiftedOff);
    }
}

using Sim.Mission;
using Xunit;

namespace Sim.Tests;

public class MissionPlannerTests
{
    private static readonly OrbitTarget EarthParking = new("earth", 200, 200, 28.5);
    private static readonly VehicleManifest SmallLauncher = new(100,
        [new VehicleStage(3_000, 10_000, 300, 300_000)]);
    private static readonly VehicleManifest LargeLauncher = new(1_000,
        [new VehicleStage(20_000, 400_000, 300, 10_000_000),
            new VehicleStage(4_000, 80_000, 340, 1_000_000)]);

    [Fact]
    public void ParkingOrbitRejectsInsufficientRocket()
    {
        var budget = MissionPlanner.Evaluate(SmallLauncher, EarthParking, 28.5);
        Assert.False(budget.Feasible);
        Assert.Contains(budget.Blockers, message => message.Contains("delta-v"));
        Assert.InRange(budget.LaunchToParkingMps, 8_000, 10_000);
    }

    [Fact]
    public void EarthMoonLandingNeedsMoreThanOrbitalTransfer()
    {
        var lunar = new OrbitTarget("moon", 100, 100, 90);
        var orbit = MissionPlanner.Evaluate(LargeLauncher, EarthParking, 28.5, lunar);
        var landing = MissionPlanner.Evaluate(LargeLauncher, EarthParking, 28.5, lunar, true);
        Assert.InRange(orbit.TransferMps, 2_500, 4_000);
        Assert.True(orbit.CaptureMps > 0);
        Assert.True(landing.LandingMps > 0);
        Assert.True(landing.RequiredMps > orbit.RequiredMps);
    }

    [Fact]
    public void InclinationBelowLaunchLatitudeNeedsPlaneChange()
    {
        var direct = MissionPlanner.Evaluate(LargeLauncher, EarthParking, 28.5);
        var changed = MissionPlanner.Evaluate(LargeLauncher,
            EarthParking with { InclinationDeg = 0 }, 28.5);
        Assert.Equal(0, direct.PlaneChangeMps);
        Assert.True(changed.PlaneChangeMps > 0);
    }
}

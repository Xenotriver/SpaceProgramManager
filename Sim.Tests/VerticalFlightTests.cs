using Sim.Hardware;
using Sim.World;

namespace Sim.Tests;

public class VerticalFlightTests
{
    [Fact]
    public void SameVehicleAndBody_ProduceDeterministicCompletedFlight()
    {
        var preset = EnginePresetCatalogue.Find("aerojet_wac_corporal")!;
        var first = VerticalFlight.Simulate(preset, KnownBodies.Earth, 100, 165, 0.3);
        Assert.Equal(first, VerticalFlight.Simulate(preset, KnownBodies.Earth, 100, 165, 0.3));
        Assert.True(first.LiftedOff);
        Assert.True(first.ApogeeKm > 1);
        Assert.True(first.FlightSeconds > first.BurnSeconds);
        Assert.InRange(first.BurnSeconds, 46, 47);
        Assert.True(first.InitialTwr > 1);
    }

    [Fact]
    public void BodyGravityAndAtmosphericDrag_ChangeApogeeWithoutChangingEngineStock()
    {
        var preset = EnginePresetCatalogue.Find("xlr11_rmi6000c4")!;
        var earth = VerticalFlight.Simulate(preset, KnownBodies.Earth, 100, 220, 0.5);
        var wide = VerticalFlight.Simulate(preset, KnownBodies.Earth, 100, 220, 3.0);
        var moon = VerticalFlight.Simulate(preset, KnownBodies.Moon, 100, 220, 0.5);
        Assert.True(earth.ApogeeKm > wide.ApogeeKm);
        Assert.True(moon.ApogeeKm > earth.ApogeeKm);
        Assert.True(moon.InitialTwr > earth.InitialTwr);
        Assert.False(VerticalFlight.Simulate(preset, KnownBodies.Earth, 100_000, 220, 0.5).LiftedOff);
    }

    [Fact]
    public void SolidGrainAndAllMasses_MustBePhysicallyRepresentable()
    {
        var solid = EnginePresetCatalogue.Find("tiny_tim_booster")!;
        var grain = EngineEvaluator.Evaluate(solid.Design).PropellantMassKg;
        Assert.True(VerticalFlight.Simulate(solid, KnownBodies.Earth, 40, grain, 0.3).BurnSeconds > 0);
        Assert.Throws<ArgumentException>(() =>
            VerticalFlight.Simulate(solid, KnownBodies.Earth, 40, grain + 10, 0.3));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VerticalFlight.Simulate(solid, KnownBodies.Earth, double.NaN, grain, 0.3));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            VerticalFlight.Simulate(solid, KnownBodies.Earth, 40, grain, double.PositiveInfinity));
    }
}

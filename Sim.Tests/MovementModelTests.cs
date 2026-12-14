using Sim.Biomes;
using Sim.Movement;
using Xunit;

namespace Sim.Tests;

public class MovementModelTests
{
    private static readonly Biome Ocean = new()
    {
        Id = "earth.ocean", DisplayName = "Ocean", ElevationRank = 0, WaterKind = WaterKind.Ocean
    };
    private static readonly Biome Shore = new() { Id = "earth.shore", DisplayName = "Shore", ElevationRank = 0 };
    private static readonly Biome Plains = new() { Id = "earth.plains", DisplayName = "Plains", ElevationRank = 1 };
    private static readonly Biome Hills = new() { Id = "earth.hills", DisplayName = "Hills", ElevationRank = 2 };
    private static readonly Biome Mountains = new() { Id = "earth.mountains", DisplayName = "Mountains", ElevationRank = 3 };

    [Fact]
    public void MissingElevation_IgnoresRankInBothDirections()
    {
        Assert.Equal(1, MovementModel.SpeedMultiplier(Plains, Hills));
        Assert.Equal(1, MovementModel.SpeedMultiplier(Hills, Plains));
        Assert.Equal(1, MovementModel.SpeedMultiplierFromGrade(Plains, Hills, double.NaN, 500, 1));
        Assert.Equal(1, MovementModel.SpeedMultiplierFromGrade(Hills, Plains, 100, double.PositiveInfinity, 1));
        Assert.Equal(0.7, MovementModel.SpeedMultiplierFromGrade(Hills, Plains, double.NaN, 100, 1, CraterKind.SingleCell));
    }

    [Theory]
    [InlineData(0.25, 0.25, 1.15)]
    [InlineData(1, 0.8, 1.15)]
    [InlineData(2, 0.9, 1.075)]
    [InlineData(5, 0.96, 1.03)]
    public void SameRiseOverDifferentDistancesChangesSpeed(double km, double up, double down)
    {
        Assert.Equal(up, MovementModel.SpeedMultiplierFromGrade(Hills, Plains, -20, 30, km), 12);
        Assert.Equal(down, MovementModel.SpeedMultiplierFromGrade(Plains, Hills, 30, -20, km), 12);
        Assert.True(down <= MovementModel.MaxSpeedMultiplier(TerrainMode.Land));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-1)]
    public void InvalidDistanceIsRejected(double km)
        => Assert.Throws<ArgumentOutOfRangeException>(() =>
            MovementModel.SpeedMultiplierFromGrade(Plains, Hills, 0, 100, km));

    [Fact]
    public void SameRank_IsUnmodified()
    {
        Assert.Equal(1.0, MovementModel.SpeedMultiplier(Plains, Plains));
    }

    [Fact]
    public void SingleCellCrater_AppliesThirtyPercentPenalty_AndDoesNotStack()
    {
        // Moving uphill into a single-cell crater: only the crater penalty applies.
        var result = MovementModel.SpeedMultiplier(Plains, Hills, CraterKind.SingleCell);

        Assert.Equal(MovementModel.SingleCellCraterSpeedMultiplier, result);
    }

    [Fact]
    public void MultiCellCrater_AppliesTwentyPercentPenalty()
    {
        var result = MovementModel.SpeedMultiplier(Hills, Plains, CraterKind.MultiCell);

        Assert.Equal(MovementModel.MultiCellCraterSpeedMultiplier, result);
    }

    [Fact]
    public void TravelTime_DownhillLegIsFasterThanUphillReturn()
    {
        const double distanceKm = 2.1;
        const double baseSpeedKmh = 8.0;

        var downhill = MovementModel.SpeedMultiplierFromGrade(Mountains, Shore, 150, 0, distanceKm);
        var uphill = MovementModel.SpeedMultiplierFromGrade(Shore, Mountains, 0, 150, distanceKm);

        var downhillTime = MovementModel.TravelTimeHours(distanceKm, baseSpeedKmh, downhill);
        var uphillTime = MovementModel.TravelTimeHours(distanceKm, baseSpeedKmh, uphill);

        Assert.True(downhillTime < uphillTime);
    }

    [Fact]
    public void LandMode_CannotEnterWater()
    {
        Assert.False(MovementModel.CanEnter(Ocean, TerrainMode.Land));
        Assert.Equal(0.0, MovementModel.SpeedMultiplier(Shore, Ocean));
        Assert.Equal(
            double.PositiveInfinity,
            MovementModel.TravelTimeHours(2.0, 8.0, MovementModel.SpeedMultiplier(Shore, Ocean)));
    }

    [Fact]
    public void AmphibiousMode_PaysWaterPenalty()
    {
        Assert.True(MovementModel.CanEnter(Ocean, TerrainMode.Amphibious));
        Assert.Equal(
            MovementModel.AmphibiousWaterSpeedMultiplier,
            MovementModel.SpeedMultiplier(Shore, Ocean, CraterKind.None, TerrainMode.Amphibious));
    }

    [Fact]
    public void WaterborneMode_TraversesWaterButNotLand()
    {
        Assert.True(MovementModel.CanEnter(Ocean, TerrainMode.Waterborne));
        Assert.False(MovementModel.CanEnter(Plains, TerrainMode.Waterborne));
        Assert.Equal(
            MovementModel.WaterborneWaterSpeedMultiplier,
            MovementModel.SpeedMultiplier(Ocean, Ocean, CraterKind.None, TerrainMode.Waterborne));
        Assert.Equal(0.0, MovementModel.SpeedMultiplier(Ocean, Plains, CraterKind.None, TerrainMode.Waterborne));
        Assert.Equal(0, MovementModel.SpeedMultiplierFromGrade(Plains, Ocean, 0, -100, 1, mode: TerrainMode.Waterborne));
        Assert.Equal(1.1, MovementModel.SpeedMultiplierFromGrade(Ocean, Ocean, -5000, 0, 1,
            CraterKind.MultiCell, TerrainMode.Waterborne));
        Assert.Equal(0.65, MovementModel.SpeedMultiplierFromGrade(Ocean, Shore, -5000, 0, 1,
            mode: TerrainMode.Amphibious));
    }

    [Fact]
    public void ActualGrade_UsesHeightEvenWhenBiomeRankIsUnchanged()
    {
        var uphill = MovementModel.SpeedMultiplierFromGrade(Plains, Plains, 100, 150, 1);
        var downhill = MovementModel.SpeedMultiplierFromGrade(Plains, Plains, 150, 100, 1);
        Assert.Equal(0.8, uphill, 10);
        Assert.Equal(1.15, downhill, 10);
        Assert.True(downhill > uphill);
        Assert.Equal(1.0, MovementModel.SpeedMultiplierFromGrade(Plains, Plains, 100, 100, 1));
    }

    [Fact]
    public void ActualGrade_IsBoundedAndCraterStillDoesNotStack()
    {
        Assert.Equal(MovementModel.MinimumUphillSpeedMultiplier,
            MovementModel.SpeedMultiplierFromGrade(Plains, Mountains, 0, 900, 1));
        Assert.Equal(MovementModel.SingleCellCraterSpeedMultiplier,
            MovementModel.SpeedMultiplierFromGrade(Plains, Mountains, 0, 900, 1, CraterKind.SingleCell));
        Assert.Equal(0.0,
            MovementModel.SpeedMultiplierFromGrade(Plains, Ocean, 0, -20, 1));
    }
}

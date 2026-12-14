using Sim.Biomes;
using Sim.Movement;

namespace Sim.Tests;

public class RoutePlannerTests
{
    private static readonly Biome Mare = new()
    {
        Id = "test.mare",
        DisplayName = "Mare",
        ElevationRank = 0,
        Buildable = true,
    };

    private static readonly Biome Midlands = new()
    {
        Id = "test.midlands",
        DisplayName = "Midlands",
        ElevationRank = 2,
        Buildable = true,
    };

    private static readonly Biome Highlands = new()
    {
        Id = "test.highlands",
        DisplayName = "Highlands",
        ElevationRank = 3,
        Buildable = true,
    };

    [Fact]
    public void MissingSamples_DoNotInventASlopeFromBiomeRanks()
    {
        var neighbours = new[] { new[] { 1 }, new[] { 0 } };
        var biomes = new[] { Mare, Midlands };

        var up = RoutePlanner.Plan(0, 1, neighbours, id => biomes[id], _ => CraterKind.None, (_, _) => 2.0, 10.0);
        var down = RoutePlanner.Plan(1, 0, neighbours, id => biomes[id], _ => CraterKind.None, (_, _) => 2.0, 10.0);

        Assert.NotNull(up);
        Assert.NotNull(down);
        Assert.Equal(1, up.Legs[0].SpeedMultiplier);
        Assert.Equal(1, down.Legs[0].SpeedMultiplier);
        Assert.Equal(up.TotalHours, down.TotalHours);
    }

    [Fact]
    public void ElevationCallback_OverridesBiomeRankAndReconstructsTheSameCost()
    {
        var neighbours = new[] { new[] { 1 }, new[] { 0 } };
        var biomes = new[] { Mare, Mare };
        var heights = new[] { 0.0, 50.0 };
        var up = RoutePlanner.Plan(0, 1, neighbours, id => biomes[id],
            _ => CraterKind.None, (_, _) => 1.0, 8.0, elevationM: id => heights[id]);
        var down = RoutePlanner.Plan(1, 0, neighbours, id => biomes[id],
            _ => CraterKind.None, (_, _) => 1.0, 8.0, elevationM: id => heights[id]);
        Assert.NotNull(up);
        Assert.NotNull(down);
        Assert.Equal(0.8, up.Legs[0].SpeedMultiplier, 10);
        Assert.Equal(1.15, down.Legs[0].SpeedMultiplier, 10);
        Assert.True(up.TotalHours > down.TotalHours);
        Assert.Equal(up.Legs[0].Hours, up.TotalHours);
    }

    [Fact]
    public void CraterOnDestination_AppliesPenaltyAndDoesNotStackWithTerrain()
    {
        var neighbours = new[] { new[] { 1 }, new[] { 0 } };
        var biomes = new[] { Mare, Highlands };

        var plan = RoutePlanner.Plan(
            0, 1, neighbours, id => biomes[id],
            id => id == 1 ? CraterKind.SingleCell : CraterKind.None,
            (_, _) => 1.0, 10.0, elevationM: id => 200 * id);

        Assert.NotNull(plan);
        Assert.Equal(MovementModel.SingleCellCraterSpeedMultiplier, plan!.Legs[0].SpeedMultiplier);
    }

    [Fact]
    public void RaisedRidgeChangesTheFastestRouteWithinOneBiome()
    {
        int[][] neighbours = [[1, 3], [0, 2], [1, 3], [0, 2]];
        double[] x = [0, 1, 2, 1], y = [0, 0, 0, 0.75];
        double Distance(int a, int b) => Math.Sqrt(Math.Pow(x[a] - x[b], 2) + Math.Pow(y[a] - y[b], 2));
        RoutePlan Plan(double rise) => RoutePlanner.Plan(0, 2, neighbours, _ => Mare,
            _ => CraterKind.None, Distance, 10, elevationM: id => id == 1 ? rise : 0)!;
        Assert.Equal(1, Plan(0).Legs[0].To);
        var detour = Plan(200);
        Assert.Equal(3, detour.Legs[0].To);
        Assert.Equal(2.5, detour.TotalDistanceKm);
        Assert.Equal(0.25, detour.TotalHours);
        Assert.Equal(detour.Legs.ToArray(), Plan(200).Legs.ToArray());
    }

    [Fact]
    public void UnreachableGoal_ReturnsNull()
    {
        var neighbours = new[] { Array.Empty<int>(), Array.Empty<int>() };
        var biomes = new[] { Mare, Midlands };

        var plan = RoutePlanner.Plan(0, 1, neighbours, id => biomes[id], _ => CraterKind.None, (_, _) => 1.0, 10.0);

        Assert.Null(plan);
    }

    [Fact]
    public void SameStartAndGoal_IsAnEmptyRoute()
    {
        var neighbours = new[] { Array.Empty<int>() };
        var biomes = new[] { Mare };

        var plan = RoutePlanner.Plan(0, 0, neighbours, id => biomes[id], _ => CraterKind.None, (_, _) => 1.0, 10.0);

        Assert.NotNull(plan);
        Assert.Equal(0, plan!.LegCount);
        Assert.Equal(0.0, plan.TotalHours);
    }

    [Fact]
    public void TotalHours_MatchesSumOfLegs()
    {
        var neighbours = new[] { new[] { 1 }, new[] { 0, 2 }, new[] { 1 } };
        var biomes = new[] { Mare, Midlands, Mare };

        var plan = RoutePlanner.Plan(0, 2, neighbours, id => biomes[id], _ => CraterKind.None, (_, _) => 3.0, 12.0);

        Assert.NotNull(plan);
        var expected = plan!.Legs.Sum(leg => leg.Hours);
        Assert.Equal(expected, plan.TotalHours, 12);
        Assert.Equal(6.0, plan.TotalDistanceKm, 12);
    }
}

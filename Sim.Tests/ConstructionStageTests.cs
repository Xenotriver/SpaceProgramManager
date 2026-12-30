using Sim.Buildings;

namespace Sim.Tests;

public class ConstructionStageTests
{
    [Theory]
    [InlineData(BuildingStatus.Planned, 0, 1)]
    [InlineData(BuildingStatus.UnderConstruction, .24999, 1)]
    [InlineData(BuildingStatus.UnderConstruction, .25, 2)]
    [InlineData(BuildingStatus.UnderConstruction, .49999, 2)]
    [InlineData(BuildingStatus.UnderConstruction, .50, 3)]
    [InlineData(BuildingStatus.UnderConstruction, .74999, 3)]
    [InlineData(BuildingStatus.UnderConstruction, .75, 4)]
    [InlineData(BuildingStatus.UnderConstruction, .99999, 4)]
    [InlineData(BuildingStatus.UnderConstruction, 1, 5)]
    [InlineData(BuildingStatus.Operational, 0, 5)]
    [InlineData(BuildingStatus.Idle, 1, 5)]
    [InlineData(BuildingStatus.Damaged, .2, 5)]
    public void OnlyConstructionUsesQuarterProgressThresholds(BuildingStatus status, double progress, int stage)
        => Assert.Equal(stage, ConstructionStage.For(status, progress));
}

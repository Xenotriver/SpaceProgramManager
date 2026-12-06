using Sim.Time;

namespace Sim.Tests;

public class ScenarioCalendarTests
{
    [Fact]
    public void FoundingScenario_StartsAtFirstOfJanuary1946_AndOthersAreDisabled()
    {
        Assert.Equal(3, StartingScenarios.All.Count);
        Assert.True(StartingScenarios.Founding.Available);
        Assert.All(StartingScenarios.All.Skip(1), scenario => Assert.False(scenario.Available));
        Assert.Equal(new DateTimeOffset(1946, 1, 1, 0, 0, 0, TimeSpan.Zero),
            StartingScenarios.Founding.EpochUtc);
    }

    [Fact]
    public void DatesAndGameHours_RoundTripAcrossFebruary()
    {
        var epoch = StartingScenarios.Founding.EpochUtc!.Value;
        var window = new DateTimeOffset(1946, 2, 18, 12, 0, 0, TimeSpan.Zero);
        var hour = ScenarioCalendar.GameHourOf(epoch, window);
        Assert.Equal(window, ScenarioCalendar.AtGameHour(epoch, hour));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3600, 1)]
    [InlineData(3601, 2)]
    public void MissionTime_AdvancesByWholeHours(double seconds, double expectedHours)
        => Assert.Equal(expectedHours, ScenarioCalendar.RoundedMissionHours(seconds));
}

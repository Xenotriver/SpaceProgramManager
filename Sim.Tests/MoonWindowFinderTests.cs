using Sim.Mission;
using Xunit;

namespace Sim.Tests;

public class MoonWindowFinderTests
{
    [Fact]
    public void RecommendationImprovesGeometryOverImmediateBurn()
    {
        var parking = new OrbitTarget("earth", 200, 200, 28.5);
        var start = new DateTimeOffset(1969, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var immediate = MoonWindowFinder.Evaluate(parking, 28.5, -80.6, start, 0);
        var recommended = MoonWindowFinder.Recommend(parking, 28.5, -80.6, start, 30);
        Assert.True(recommended.RiskScore <= immediate.RiskScore);
        Assert.InRange(recommended.FlightHours, 72, 180);
        Assert.True(recommended.ArrivalUtc > recommended.BurnUtc);
        Assert.True(recommended.BurnUtc >= recommended.LaunchUtc);
    }

    [Fact]
    public void TransferRefusesDatesOutsideEmbeddedEphemeris()
    {
        var parking = new OrbitTarget("earth", 200, 200, 28.5);
        Assert.Throws<ArgumentOutOfRangeException>(() => MoonWindowFinder.Evaluate(
            parking, 28.5, 0,
            new DateTimeOffset(2201, 1, 2, 0, 0, 0, TimeSpan.Zero), 0));
    }
}

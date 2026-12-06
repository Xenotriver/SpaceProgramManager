using Sim.Mission;
using Xunit;

namespace Sim.Tests;

public class MoonEphemerisTests
{
    [Fact]
    public void EmbeddedDe440CoversTheScenarioAndRejectsOutOfRangeTransfers()
    {
        var series = MoonEphemeris.Default;
        Assert.Equal(1946, series.FirstDayUtc.Year);
        Assert.Equal(new DateTimeOffset(2201, 1, 1, 0, 0, 0, TimeSpan.Zero), series.LastDayUtc);
        Assert.InRange(series.At(series.LastDayUtc.AddSeconds(-1)).PositionKm.Length, 350_000, 410_000);
        var apollo = series.At(new DateTimeOffset(1969, 7, 20, 20, 17, 0, TimeSpan.Zero));
        Assert.InRange(apollo.PositionKm.Length, 350_000, 410_000);
        Assert.InRange(apollo.VelocityKmPerSecond.Length, 0.8, 1.2);
        Assert.Throws<ArgumentOutOfRangeException>(() => series.At(series.FirstDayUtc.AddSeconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => series.At(series.LastDayUtc));
    }

    [Fact]
    public void HermiteInterpolationIsContinuousAcrossDailyBoundary()
    {
        var series = MoonEphemeris.Default;
        var midnight = new DateTimeOffset(2000, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var before = series.At(midnight.AddSeconds(-1));
        var after = series.At(midnight.AddSeconds(1));
        Assert.InRange((after.PositionKm - before.PositionKm).Length, 0, 3);
        Assert.InRange((after.VelocityKmPerSecond - before.VelocityKmPerSecond).Length, 0, 0.001);
    }
}

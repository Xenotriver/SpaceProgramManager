using Sim.Mission;
using Sim.Site;
using Sim.World;
using Xunit;

namespace Sim.Tests;

public class CommunicationVisibilityTests
{
    [Fact]
    public void MarsRotatesIntoContactWithoutFavouringAnyLongitude()
    {
        const string body = KnownBodies.Mars;
        var config = SiteScorerConfig.ForBody(body, 3389.5);
        var half = OrbitGeometry.SpinHours(body) / 2;
        Assert.Equal(1, CommunicationVisibility.AtHour(body, 0, 0, 0, config));
        Assert.Equal(0, CommunicationVisibility.AtHour(body, 0, 0, half, config));
        Assert.Equal(1, CommunicationVisibility.AtHour(body, 0, 180, half, config));
        var expected = 170.0 / 360;
        foreach (var lon in new[] { -180, -72.5, 0, 123, 180 })
            Assert.Equal(expected, CommunicationVisibility.MeanQuality(body, 0, lon, 12.34, config), 12);
        Assert.Equal(0, CommunicationVisibility.MeanQuality(body, 89, 0, 0, config));
    }

    [Fact]
    public void LunarLimbChangesWithLibrationAndOnlyTheFacingRidgeBlocksEarth()
    {
        const string body = KnownBodies.Moon;
        var config = SiteScorerConfig.ForBody(body, 1737.4);
        var quarter = OrbitGeometry.SpinHours(body) / 4;
        Assert.Equal(1, CommunicationVisibility.MeanQuality(body, 0, 0, 0, config));
        Assert.Equal(0, CommunicationVisibility.MeanQuality(body, 0, 180, 0, config));
        Assert.Equal(1, CommunicationVisibility.AtHour(body, 0, 89, quarter, config));
        Assert.Equal(0, CommunicationVisibility.AtHour(body, 0, 89, 3 * quarter, config));
        var limb = CommunicationVisibility.MeanQuality(body, 0, 89, 0, config);
        Assert.InRange(limb, 0.1, 0.4);
        Assert.Equal(limb, CommunicationVisibility.MeanQuality(body, 0, 89, 123, config));
        double[] ridge = [0, 40, 0, 0];
        Assert.Equal(1, CommunicationVisibility.AtHour(body, 0, 75, quarter, config, ridge));
        ridge[3] = 40;
        Assert.Equal(0, CommunicationVisibility.AtHour(body, 0, 75, quarter, config, ridge));
    }

    [Fact]
    public void EarthHasNoImplicitStationAndRotatesUnderAnOrbitingRelay()
    {
        const string body = KnownBodies.Earth;
        var config = SiteScorerConfig.ForBody(body, 6371);
        Assert.Equal(0, CommunicationVisibility.AtHour(body, 0, 0, 0, config));
        config = config with
        {
            NetworkCoverage = (lat, lon) => OrbitGeometry.SurfaceLineQuality(lat, lon, 0, 90, 0.1, 6371),
            Satellites = [Relay(body, 0)]
        };
        Assert.Equal(1, CommunicationVisibility.MeanQuality(body, 0, 90, 0, config));
        Assert.Equal(1, CommunicationVisibility.AtHour(body, 0, 0, 0, config));
        Assert.Equal(0, CommunicationVisibility.AtHour(body, 0, 180, 0, config));
        Assert.Equal(0, CommunicationVisibility.AtHour(body, 0, 0, OrbitGeometry.PeriodHours(body, 500) / 2, config));
        var mean = CommunicationVisibility.MeanQuality(body, 0, 0, 0, config);
        Assert.InRange(mean, 0.01, 0.5);
        Assert.Equal(mean, CommunicationVisibility.MeanQuality(body, 0, 0, 0, config));
        Assert.Equal(0, CommunicationVisibility.MeanQuality(body, 0, 0, 2000, config));
    }

    [Fact]
    public void FarSideUsesOnlyRelaysOrbitingTheMoon()
    {
        const string body = KnownBodies.Moon;
        var config = SiteScorerConfig.ForBody(body, 1737.4) with { Satellites = [Relay(KnownBodies.Earth, 180)] };
        Assert.Equal(0, CommunicationVisibility.MeanQuality(body, 0, 180, 0, config));
        config = config with { Satellites = [Relay(body, 180)] };
        Assert.Equal(1, CommunicationVisibility.AtHour(body, 0, 180, 0, config));
        Assert.InRange(CommunicationVisibility.MeanQuality(body, 0, 180, 0, config), 0.01, 0.5);
    }

    private static SatelliteAsset Relay(string body, double phase)
        => new(Guid.Empty, "Relay", new OrbitalSlot(body, 500, 0, 0, phase), 0, 2000, 1);
}

using Sim.Biomes;

namespace Sim.Tests;

public class ReliefMathTests
{
    [Theory]
    [InlineData(-6000)]
    [InlineData(-206)]
    [InlineData(7)]
    public void CapeCanaveral_ShoreRiseIgnoresOceanSamples(short ocean)
    {
        var surface = new ReliefMath.SurfaceRange();
        surface.Include(5, WaterKind.None);
        surface.Include(ocean, WaterKind.Ocean);
        surface.Include(-9, WaterKind.None);
        Assert.Equal(0, surface.Min);
        Assert.Equal(5, surface.Max);
        Assert.Equal(0f, surface.HeightAboveBase(ocean, true));
        Assert.Equal(0f, surface.HeightAboveBase(-9, false));
        Assert.Equal(5f, surface.HeightAboveBase(5, false));
        Assert.Equal(2500, ReliefMath.EffectiveSpan(surface.Max - surface.Min, "earth"));
    }

    [Fact]
    public void SharedWaterEdgeStaysLevelRegardlessOfFaceOrder()
    {
        var corner = new ReliefMath.Corner();
        corner.Include(7, false);
        corner.Include(3, false);
        Assert.Equal(5f, corner.Height);
        corner.Include(0, true);
        Assert.Equal(0f, corner.Height);
        corner.Include(40, false);
        Assert.Equal(0f, corner.Height);
    }

    [Fact]
    public void InlandWaterDoesNotCutThroughUplands()
    {
        var surface = new ReliefMath.SurfaceRange();
        surface.Include(-5, WaterKind.Lake);
        surface.Include(-300, WaterKind.River);
        Assert.Equal(0, surface.Min);
        Assert.Equal(0, surface.Max);
        surface.Include(1400, WaterKind.None);
        surface.Include(1500, WaterKind.None);
        Assert.Equal(1400, surface.Min);
        Assert.Equal(100f, surface.HeightAboveBase(1500, false));
        Assert.Equal(0f, surface.HeightAboveBase(-5, true));
    }

    [Fact]
    public void DryNegativeTerrainRetainsItsRelief()
    {
        var surface = new ReliefMath.SurfaceRange();
        surface.Include(-4500, WaterKind.None);
        surface.Include(-4000, WaterKind.None);
        Assert.Equal(-4500, surface.Min);
        Assert.Equal(-4000, surface.Max);
        Assert.Equal(500f, surface.HeightAboveBase(-4000, false));
    }
}

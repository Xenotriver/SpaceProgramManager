using Sim.Campaign;
using Sim.Mission;
using Xunit;

namespace Sim.Tests;

public class OrbitalAssetsTests
{
    [Fact]
    public void GeosynchronousAltitudeMatchesEarthSpinAndStaysOverTarget()
    {
        var height = OrbitGeometry.SynchronousAltitudeKm("earth");
        Assert.InRange(height, 35_700, 35_900);
        var slot = new OrbitalSlot("earth", height, 0, 0, 0);
        var start = OrbitGeometry.SubSatellitePoint(slot, 0);
        var later = OrbitGeometry.SubSatellitePoint(slot, 100);
        Assert.InRange(Math.Abs(later.LongitudeDeg - start.LongitudeDeg), 0, 0.001);
        Assert.True(OrbitGeometry.SeesSurface(slot, 0, 0, 0));
        Assert.False(OrbitGeometry.SeesSurface(slot, 0, 0, 180));
    }

    [Fact]
    public void ConstellationSlotsRespectAngularSeparation()
    {
        var slots = new ConstellationDesign("earth", 500, 60, 10, 6, 60).Slots();
        Assert.Equal(6, slots.Count);
        Assert.Equal(new double[] { 0, 60, 120, 180, 240, 300 },
            slots.Select(slot => slot.PhaseDeg));
        Assert.All(slots, slot => Assert.Equal(60, slot.InclinationDeg));
        Assert.False(OrbitGeometry.HasUniquePhases(8, 60));
        Assert.Throws<ArgumentException>(() =>
            new ConstellationDesign("earth", 500, 60, 10, 8, 60).Slots());
    }

    [Fact]
    public void SatelliteLifeDegradesAndPersistsInAgency()
    {
        var fingerprints = new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "bake"),
        };
        var agency = AgencyCampaign.Create(fingerprints);
        var satellite = new SatelliteAsset(Guid.NewGuid(), "Relay",
            new OrbitalSlot("earth", 500, 30, 0, 0), 0, 100, 0.8);
        agency.DeploySatellite(satellite);
        Assert.Equal(0.8, satellite.EffectiveReliability(0));
        Assert.InRange(satellite.EffectiveReliability(50), 0.59, 0.61);
        Assert.False(satellite.IsOperational(100));

        var directory = Path.Combine(Path.GetTempPath(), "spm-orbits-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgencyCampaignStore(directory);
            store.Save(agency);
            Assert.Equal(satellite, Assert.Single(store.Load(fingerprints).Satellites));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}

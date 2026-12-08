using Sim.Campaign;
using Sim.Mission;
using Xunit;

namespace Sim.Tests;

public class TestLauncherTests
{
    private static readonly Dictionary<string, BakeFingerprint> Fingerprints = new()
    {
        ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
        ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        ["mars"] = new("mars", 6, 3, 41162, "mars-bake"),
    };

    [Fact]
    public void TestLauncherArrivesCompleteWithoutConsumingProducedPartsAndReloads()
    {
        var agency = AgencyCampaign.Create(Fingerprints);
        var earth = agency.Body("earth");
        var engines = earth.EngineInventory.ToDictionary();
        var tanks = earth.TankInventory.ToDictionary();
        var payloads = earth.PayloadInventory.ToDictionary();

        Assert.True(agency.TryGrantTestLauncher("earth", "lunar-orbiter",
            out var launcher, out var reason), reason);
        Assert.NotNull(launcher);
        Assert.Equal("lunar_orbiter", launcher.PayloadPartId);
        Assert.False(launcher.Launched);
        Assert.Equal(engines, earth.EngineInventory);
        Assert.Equal(tanks, earth.TankInventory);
        Assert.Equal(payloads, earth.PayloadInventory);
        Assert.True(VehicleAssembly.Manifest(launcher).Stages.Count >= 2);

        var directory = Path.Combine(Path.GetTempPath(),
            "spm-test-launcher-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgencyCampaignStore(directory);
            store.Save(agency);
            var restored = store.Load(Fingerprints);
            var saved = Assert.Single(restored.Body("earth").Launchers);
            Assert.Equal(launcher.Id, saved.Id);
            Assert.Equal(launcher.PayloadPartId, saved.PayloadPartId);
            Assert.Equal(launcher.Stages, saved.Stages);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TestLauncherCatalogueRespectsBody()
    {
        var agency = AgencyCampaign.Create(Fingerprints);
        Assert.False(agency.TryGrantTestLauncher("moon", "lunar-orbiter",
            out _, out _));
        Assert.Single(TestLauncherCatalogue.ForBody("mars"));
        Assert.True(agency.TryGrantTestLauncher("mars", "quick-orbit",
            out var local, out var reason), reason);
        Assert.Equal("mars", local!.BodyKey);

    }

    [Theory]
    [InlineData("earth", 28.5, -80.6)]
    [InlineData("moon", 0, 0)]
    [InlineData("mars", 0, 0)]
    public void QuickOrbitalPresetReachesParkingOrbit(string bodyKey,
        double latitude, double longitude)
    {
        var preset = TestLauncherCatalogue.Find("quick-orbit")!;
        var manifest = VehicleAssembly.Manifest(new LauncherAsset(Guid.NewGuid(),
            preset.Name, bodyKey, preset.Stages, preset.PayloadPartId));
        var ascent = GuidedFlight.Simulate(manifest,
            new OrbitTarget(bodyKey, 200, 200, Math.Abs(latitude)),
            latitude, longitude, 3.5);
        Assert.True(ascent.OrbitAchieved,
            $"{bodyKey}: periapsis={ascent.FinalPeriapsisKm:0} km "
            + $"height={ascent.MaximumAltitudeKm:0} km");
    }
}

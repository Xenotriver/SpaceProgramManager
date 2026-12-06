using Sim.Campaign;
using Sim.Mission;
using System.Text.Json;
using Xunit;

namespace Sim.Tests;

public class VehicleAssemblyTests
{
    [Fact]
    public void LocalFactoryQueuePaysOnceAndAdvancesInFifoOrder()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
            ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        });
        var startingCredits = agency.Credits;
        Assert.False(agency.TryQueuePart("moon", ProducedPartKind.Tank,
            "small_tank", 1, true, out _));
        Assert.False(agency.TryQueuePart("earth", ProducedPartKind.Tank,
            "small_tank", 1, false, out _));
        Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Tank,
            "small_tank", 2, true, out var reason), reason);
        Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Payload,
            "relay_satellite", 1, true, out reason), reason);
        Assert.Equal(startingCredits - 410_000, agency.Credits);
        Assert.Equal(226, agency.Body("earth").Stockpile["metals"]);
        Assert.Equal(35, agency.Body("earth").Stockpile["electronics"]);

        agency.AdvanceProduction(48, key => key == "moon");
        Assert.Empty(agency.Body("earth").TankInventory);
        agency.AdvanceProduction(72, key => key == "earth");
        Assert.Equal(2, agency.Body("earth").TankInventory["small_tank"]);
        Assert.Empty(agency.Body("earth").PayloadInventory);
        Assert.Single(agency.Body("earth").PartOrders);
        agency.AdvanceProduction(24, _ => true);
        Assert.Equal(1, agency.Body("earth").PayloadInventory["relay_satellite"]);
        Assert.Empty(agency.Body("earth").PartOrders);
        Assert.Equal(startingCredits - 410_000, agency.Credits);
    }

    [Fact]
    public void AssembleThenIntegrateConsumesOnlyLocalFinishedParts()
    {
        var fingerprints = new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
            ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        };
        var agency = AgencyCampaign.Create(fingerprints);
        var earth = agency.Body("earth");
        earth.EngineInventory["v2_a4_model39"] = 1;
        earth.TankInventory["medium_tank"] = 1;
        earth.PayloadInventory["relay_satellite"] = 1;
        var stages = new[] { new VehicleStageAssembly("v2_a4_model39", 1,
            "medium_tank", 1, 200) };

        Assert.False(agency.TryAssembleLauncher("moon", "Luna 1", stages, out _, out _));
        Assert.True(agency.TryAssembleLauncher("earth", "Test 1", stages,
            out var launcher, out var reason), reason);
        Assert.NotNull(launcher);
        Assert.Equal(0, earth.EngineInventory["v2_a4_model39"]);
        Assert.Equal(0, earth.TankInventory["medium_tank"]);
        Assert.Equal(1, earth.PayloadInventory["relay_satellite"]);
        Assert.Equal(0, VehicleAssembly.Manifest(launcher).PayloadKg);

        Assert.True(agency.TryIntegratePayload("earth", launcher.Id,
            "relay_satellite", out reason), reason);
        Assert.Equal(0, earth.PayloadInventory["relay_satellite"]);
        var ready = Assert.Single(earth.Launchers);
        Assert.Equal(250, VehicleAssembly.Manifest(ready).PayloadKg);
        Assert.False(agency.TryIntegratePayload("earth", launcher.Id,
            "relay_satellite", out _));
    }

    [Fact]
    public void FailedAssemblyDoesNotConsumeInventory()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
        });
        agency.Body("earth").EngineInventory["v2_a4_model39"] = 1;
        var stages = new[] { new VehicleStageAssembly("v2_a4_model39", 1,
            "medium_tank", 1, 200) };
        Assert.False(agency.TryAssembleLauncher("earth", "Test", stages, out _, out _));
        Assert.Equal(1, agency.Body("earth").EngineInventory["v2_a4_model39"]);
        Assert.Empty(agency.Body("earth").Launchers);
    }

    [Fact]
    public void SatelliteClusterConsumesCountedPayloadsAndPersistsSeparation()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
        });
        var body = agency.Body("earth");
        body.EngineInventory["v2_a4_model39"] = 1;
        body.TankInventory["medium_tank"] = 1;
        body.PayloadInventory["relay_satellite"] = 4;
        var stages = new[] { new VehicleStageAssembly("v2_a4_model39", 1,
            "medium_tank", 1, 200) };
        Assert.True(agency.TryAssembleLauncher("earth", "Cluster", stages,
            out var launcher, out var reason), reason);
        Assert.NotNull(launcher);
        Assert.False(agency.TryIntegratePayload("earth", launcher.Id,
            "relay_satellite", out _, 8, 60));
        Assert.False(agency.TryIntegratePayload("earth", launcher.Id,
            "relay_satellite", out _, 4, 180));
        Assert.Equal(4, body.PayloadInventory["relay_satellite"]);
        Assert.True(agency.TryIntegratePayload("earth", launcher.Id,
            "relay_satellite", out reason, 4, 60), reason);
        Assert.Equal(0, body.PayloadInventory["relay_satellite"]);
        Assert.Equal(1000, VehicleAssembly.Manifest(Assert.Single(body.Launchers)).PayloadKg);

        var directory = Path.Combine(Path.GetTempPath(), "spm-cluster-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgencyCampaignStore(directory);
            store.Save(agency);
            var restored = Assert.Single(store.Load(agency.Fingerprints).Body("earth").Launchers);
            Assert.Equal(4, restored.PayloadCount);
            Assert.Equal(60, restored.PhaseSeparationDeg);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void EarlierV7LauncherWithoutClusterFieldsKeepsSinglePayloadDefault()
    {
        const string json = """
            {"Id":"00000000-0000-0000-0000-000000000001","Name":"Old",
             "BodyKey":"earth","Stages":[],"PayloadPartId":"relay_satellite","Launched":false}
            """;
        var launcher = JsonSerializer.Deserialize<LauncherAsset>(json);
        Assert.NotNull(launcher);
        Assert.Equal(1, launcher.PayloadCount);
        Assert.Equal(60, launcher.PhaseSeparationDeg);
    }

    [Fact]
    public void OverrideOnlyBypassesPredictionAndStillConsumesRealFlight()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
        });
        var body = agency.Body("earth");
        var launcher = new LauncherAsset(Guid.NewGuid(), "Probe 1", "earth",
            [new VehicleStageAssembly("v2_a4_model39", 1, "medium_tank", 1, 200)],
            "survey_probe");
        body.Launchers.Add(launcher);
        var target = new OrbitTarget("earth", 200, 200, 28.5);
        Assert.False(agency.TryLaunchOrbital("earth", launcher.Id, target, 28.5, 0, 1.8,
            false, true, out _, out _));
        Assert.False(agency.TryLaunchOrbital("earth", launcher.Id, target, 28.5, 0, 1.8,
            true, false, out _, out _));
        Assert.False(agency.TryLaunchOrbital("earth", launcher.Id, target, 28.5, 0, 1.8,
            true, true, out _, out _, targetAreaRegion: 42));
        Assert.False(body.Launchers[0].Launched);
        Assert.True(agency.TryLaunchOrbital("earth", launcher.Id, target, 28.5, 0, 1.8,
            true, true, out var flight, out var reason), reason);
        Assert.NotNull(flight);
        Assert.False(flight.Result.OrbitAchieved);
        Assert.True(body.Launchers[0].Launched);
        Assert.False(agency.TryLaunchOrbital("earth", launcher.Id, target, 28.5, 0, 1.8,
            true, true, out _, out _));
        Assert.Single(agency.Flights);

        var directory = Path.Combine(Path.GetTempPath(), "spm-flight-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgencyCampaignStore(directory);
            store.Save(agency);
            var restored = store.Load(agency.Fingerprints);
            Assert.True(Assert.Single(restored.Body("earth").Launchers).Launched);
            Assert.Equal(flight.Result.MaximumAltitudeKm,
                Assert.Single(restored.Flights).Result.MaximumAltitudeKm);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}

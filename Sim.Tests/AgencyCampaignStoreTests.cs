using Sim.Campaign;
using Sim.Mission;
using System.Text.Json.Nodes;

namespace Sim.Tests;

public class AgencyCampaignStoreTests
{
    [Fact]
    public void Agency_UsesOneCalendarAndLocalInventoriesAcrossBodies()
    {
        var state = AgencyCampaign.Create(Fingerprints());
        Assert.Equal(1946, state.CurrentDateUtc.Year);
        Assert.Contains("metals", state.Body("earth").Stockpile.Keys);
        Assert.Empty(state.Body("moon").Stockpile);
        state.GameTimeHours = 24 * 48;
        Assert.Equal(new DateTimeOffset(1946, 2, 18, 0, 0, 0, TimeSpan.Zero), state.CurrentDateUtc);
    }

    [Fact]
    public void Store_RefusesOldSchemaAndChangedBakeWithoutOverwriting()
    {
        var directory = Path.Combine(Path.GetTempPath(), "spm-agency-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(directory);
            var store = new AgencyCampaignStore(directory);
            File.WriteAllText(store.MetaPath, "{\"format\":\"spm-campaign\",\"version\":6}");
            var old = File.ReadAllText(store.MetaPath);
            Assert.Throws<InvalidDataException>(() => store.Save(AgencyCampaign.Create(Fingerprints())));
            Assert.Equal(old, File.ReadAllText(store.MetaPath));

            File.Delete(store.MetaPath);
            var state = AgencyCampaign.Create(Fingerprints());
            store.Save(state);
            Assert.Equal(state.EpochUtc, store.Load(Fingerprints()).EpochUtc);
            var changed = Fingerprints();
            changed["earth"] = changed["earth"] with { GeneratedUtc = "different" };
            Assert.Throws<InvalidDataException>(() => store.Load(changed));
            Assert.Throws<InvalidDataException>(() => store.Save(AgencyCampaign.Create(changed)));
            Assert.Equal(state.EpochUtc, store.Load(Fingerprints()).EpochUtc);
            var otherAgency = AgencyCampaign.Create(Fingerprints());
            Assert.Throws<InvalidDataException>(() => store.Save(otherAgency));
            Assert.Equal(state.GenerationId, store.Load(Fingerprints()).GenerationId);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void V7AgencyMigratesToV8WithoutLosingItsFingerprintOrInventory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "spm-agency-migration-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgencyCampaignStore(directory);
            var agency = AgencyCampaign.Create(Fingerprints());
            agency.Body("earth").EngineInventory["v2_a4_model39"] = 2;
            var oldLauncher = new LauncherAsset(Guid.NewGuid(), "Legacy", "earth",
                [new VehicleStageAssembly("v2_a4_model39", 1, "medium_tank", 1, 200)],
                "survey_probe", Launched: true);
            agency.Body("earth").Launchers.Add(oldLauncher);
            agency.Flights.Add(new MissionFlightRecord(Guid.NewGuid(), oldLauncher.Id,
                "earth", new OrbitTarget("earth", 200, 200, 28.5), 0,
                new GuidedFlightResult(true, false, 100, 50, -100, 50, [], [])));
            store.Save(agency);
            var legacy = JsonNode.Parse(File.ReadAllText(store.MetaPath))!.AsObject();
            legacy["version"] = 7;
            var legacyState = legacy["state"]!.AsObject();
            legacyState.Remove("lunarFlights");
            var oldResult = legacyState["flights"]![0]!["result"]!.AsObject();
            oldResult.Remove("finalStageIndex");
            oldResult.Remove("finalRemainingPropellantKg");
            oldResult.Remove("finalMassKg");
            File.WriteAllText(store.MetaPath, legacy.ToJsonString());

            var restored = store.Load(Fingerprints());
            Assert.Empty(restored.LunarFlights);
            Assert.Equal(2, restored.Body("earth").EngineInventory["v2_a4_model39"]);
            Assert.Equal(0, Assert.Single(restored.Flights).Result.FinalMassKg);
            store.Save(restored);
            Assert.Equal(8, JsonNode.Parse(File.ReadAllText(store.MetaPath))!["version"]!.GetValue<int>());
            Assert.Throws<InvalidDataException>(() => store.Load(new Dictionary<string, BakeFingerprint>
            {
                ["earth"] = Fingerprints()["earth"] with { GeneratedUtc = "different" },
                ["moon"] = Fingerprints()["moon"],
                ["mars"] = Fingerprints()["mars"],
            }));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void BodyBridgeSharesEconomyAndKeepsPhysicalInventoryLocal()
    {
        var agency = AgencyCampaign.Create(Fingerprints());
        var earth = new CampaignMeta();
        agency.ApplyToBodyMeta("earth", earth);
        earth.Credits -= 1_000;
        earth.GameTimeHours = 24;
        earth.Stockpile["metals"] -= 10;
        earth.UnlockedTechs.Add("basic_metallurgy");
        agency.CaptureFromBodyMeta("earth", earth);

        var moon = new CampaignMeta();
        agency.ApplyToBodyMeta("moon", moon);
        Assert.Equal(earth.Credits, moon.Credits);
        Assert.Equal(24, moon.GameTimeHours);
        Assert.Contains("basic_metallurgy", moon.UnlockedTechs);
        Assert.Empty(moon.Stockpile);
        moon.Credits -= 2_000;
        agency.CaptureFromBodyMeta("moon", moon);

        agency.ApplyToBodyMeta("earth", earth);
        Assert.Equal(CampaignDefaults.StartingCredits - 3_000, earth.Credits);
        Assert.Equal(240, earth.Stockpile["metals"]);
        Assert.Empty(agency.Body("moon").Stockpile);
    }

    private static Dictionary<string, BakeFingerprint> Fingerprints() => new(StringComparer.Ordinal)
    {
        ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
        ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        ["mars"] = new("mars", 6, 3, 41162, "mars-bake"),
    };
}

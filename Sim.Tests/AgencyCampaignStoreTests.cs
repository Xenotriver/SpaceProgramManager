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

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void LegacySlotsAreArchivedAndNeverOverwritten(int version)
    {
        var directory = Path.Combine(Path.GetTempPath(), "spm-archive-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgencyCampaignStore(directory);
            var agency = AgencyCampaign.Create(Fingerprints());
            store.Save(agency);
            var legacy = JsonNode.Parse(File.ReadAllText(store.MetaPath))!.AsObject();
            legacy["version"] = version;
            var bytes = System.Text.Encoding.UTF8.GetBytes(legacy.ToJsonString());
            File.WriteAllBytes(store.MetaPath, bytes);
            Assert.Throws<InvalidDataException>(() => store.Load(Fingerprints()));
            Assert.Throws<InvalidDataException>(() => store.Save(agency));
            Assert.Equal(bytes, File.ReadAllBytes(store.MetaPath));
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

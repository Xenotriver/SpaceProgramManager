using Sim.Campaign;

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
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static Dictionary<string, BakeFingerprint> Fingerprints() => new(StringComparer.Ordinal)
    {
        ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
        ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        ["mars"] = new("mars", 6, 3, 41162, "mars-bake"),
    };
}

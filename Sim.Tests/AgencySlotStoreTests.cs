using Sim.Campaign;
using Xunit;

namespace Sim.Tests;

public class AgencySlotStoreTests
{
    [Fact]
    public void NewAgencySlotIsPlayableAndLegacySlotIsArchived()
    {
        var root = Path.Combine(Path.GetTempPath(), "spm-agency-slots-" + Guid.NewGuid().ToString("N"));
        var fingerprints = new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
            ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        };
        try
        {
            var slots = new AgencySlotStore(root);
            var id = slots.Create("Founding", fingerprints);
            Assert.Equal(SlotState.Ok, slots.TryGet(id, fingerprints)!.State);

            var oldPath = Path.Combine(root, "old-moon");
            new CampaignStore(oldPath).SaveMeta(new CampaignMeta(), fingerprints["moon"]);
            var oldContent = File.ReadAllText(Path.Combine(oldPath, "campaign.json"));
            var listed = slots.List(fingerprints);
            Assert.Equal(2, listed.Count);
            Assert.Equal(SlotState.Incompatible,
                Assert.Single(listed, item => item.Id == "old-moon").State);
            Assert.Equal(oldContent, File.ReadAllText(Path.Combine(oldPath, "campaign.json")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}

using Godot;
using H3;
using Sim.Campaign;
using Sim.Hex;
using Sim.World;

/// <summary>Earth settlement hexes and their indices in the current map.</summary>
internal sealed class CityMarkers
{
    private readonly Dictionary<ulong, int> _sites = [];
    public IReadOnlyDictionary<ulong, int> Sites => _sites;

    public void Load(BodyWorld world, CampaignState? campaign,
        IEnumerable<IReadOnlyDictionary<ulong, int>> regions)
    {
        _sites.Clear();
        if (world.BodyKey != "earth" || campaign == null || DisplayServer.GetName() == "headless") return;
        var visible = new Dictionary<ulong, int>();
        var candidates = new HashSet<ulong>();
        foreach (var cells in regions)
        {
            if (cells.Count == 0) continue;
            foreach (var pair in cells) visible.Add(pair.Key, pair.Value);
            var parent = HexGrid.Region(new H3Index(cells.First().Key), world.RegionResolution);
            candidates.Add((ulong)parent);
            foreach (var n in HexGrid.Neighbors(parent)) candidates.Add((ulong)n);
        }
        foreach (var city in SettlementDirectory.ForResolution(world.FineResolution).Cities)
        {
            if (!candidates.Contains((ulong)HexGrid.Region(new H3Index(city.Hex), world.RegionResolution))) continue;
            if (!visible.ContainsKey(city.Hex) && !HexGrid.Neighbors(new H3Index(city.Hex))
                .Any(n => visible.ContainsKey((ulong)n))) continue;
            if (campaign.SettlementSite(city) is { } hex && visible.TryGetValue(hex, out var index))
                _sites[hex] = index;
        }
    }
}

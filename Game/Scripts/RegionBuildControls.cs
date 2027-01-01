using Godot;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;

/// <summary>Shared controls for the flat and isometric presentations of one region.</summary>
internal sealed class RegionBuildControls
{
    private readonly BuildPicker _picker;
    private bool _canPlace;
    private readonly Node2D _map;
    private readonly Action<bool, string> _feedback;
    private CampaignState? _campaign;
    private RegionTile? _tile;
    private int _hovered = -1;
    public bool Active => _picker.Open;
    public Color Outline(Color normal) => !Active ? normal : _canPlace ? Colors.LightGreen : Colors.Salmon;

    public RegionBuildControls(Node2D map, Action<bool, string> feedback)
    {
        _map = map;
        _feedback = feedback;
        _picker = new BuildPicker(map, regional: true, UpdateBuildPreview);
    }

    private void UpdateBuildPreview()
    {
        _map.QueueRedraw();
        _canPlace = false;
        if (!Active || _campaign == null || _tile == null || _picker.Selected is not { } def) return;
        if (_hovered < 0)
        {
            _picker.Hint.Text = "Click to build · Del removes hovered building";
            return;
        }
        var result = _campaign.RegionPlacement(def, _tile, _hovered, preview: true);
        _canPlace = result.Success;
        _picker.Hint.Text = result.Success ? "Click to place" : result.Error;
    }

    private void FinishBuild(bool success, string message)
    {
        UpdateBuildPreview();
        _feedback(success, message);
    }

    private void RemoveHovered()
    {
        if (_tile == null || _campaign == null || _hovered < 0) return;
        var site = _campaign.Buildings(_tile.Entry.Index).Where(b => (ulong)b.ParentHex == (ulong)_tile.Cells[_hovered]).ToArray();
        if (site.Length != 1 || site[0].LocalCenter != LocalGrid.Center || site[0].Span != null)
        {
            FinishBuild(false, "Use Site View to remove individual installations");
            return;
        }
        bool ok = _campaign.TryRemove(_tile, _hovered, LocalGrid.Center, out _);
        FinishBuild(ok, ok ? $"Removed {site[0].DefId}" : "Removal blocked by active orders or offices");
    }

    public void Load(CampaignState? campaign, RegionTile tile)
    {
        _campaign = campaign;
        _tile = tile;
        _hovered = -1;
        _picker.Load(campaign, campaign?.Registry.All.Values.Where(d => !EarthBuildings.IsBridge(d.Id)
                && (campaign.Rivers != null || !EarthBuildings.RequiresRivers(d.Id)))
            .OrderBy(d => d.Category).ThenBy(d => d.DisplayName, StringComparer.Ordinal).ToArray() ?? []);
    }

    public void Hover(int ordinal)
    {
        _hovered = ordinal;
        UpdateBuildPreview();
    }

    public void Place()
    {
        if (!Active || _campaign == null || _tile == null || _hovered < 0) return;
        if (_picker.Selected is not { } def) return;
        var result = _campaign.RegionPlacement(def, _tile, _hovered);
        FinishBuild(result.Success, result.Success ? $"Placed {def.DisplayName}" : result.Error);
    }

    public bool HandleKey(Key code)
    {
        if (_picker.Selected == null) return false;
        if (code == Key.B) _picker.Open = !Active;
        else if (Active && code == Key.Delete) RemoveHovered();
        else if (Active && code is Key.Comma or Key.Period)
            _picker.Cycle(code == Key.Comma ? -1 : 1);
        else return false;
        return true;
    }
}

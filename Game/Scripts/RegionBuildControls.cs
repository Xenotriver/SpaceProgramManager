using Godot;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;

/// <summary>Shared controls for the flat and isometric presentations of one region.</summary>
internal sealed class RegionBuildControls
{
    private readonly Button _build = new() { Text = "Build (B)", ToggleMode = true, FocusMode = Control.FocusModeEnum.None };
    private readonly OptionButton _picker = new() { FocusMode = Control.FocusModeEnum.None };
    private readonly Label _price = new();
    private BuildingDef[] _choices = [];
    private bool _canPlace;
    private readonly Node2D _map;
    private readonly Action<bool, string> _feedback;
    private CampaignState? _campaign;
    private RegionTile? _tile;
    private int _hovered = -1;
    public bool Active => _build.ButtonPressed;
    public Color Outline(Color normal) => !Active ? normal : _canPlace ? Colors.LightGreen : Colors.Salmon;

    public RegionBuildControls(Node2D map, Action<bool, string> feedback)
    {
        _map = map;
        _feedback = feedback;
        var panel = new PanelContainer { Position = new Vector2(335, 18) };
        map.AddChild(panel);
        var column = new VBoxContainer();
        panel.AddChild(column);
        var row = new HBoxContainer();
        column.AddChild(row);
        row.AddChild(_build);
        row.AddChild(_picker);
        column.AddChild(_price);
        _picker.ItemSelected += _ => UpdateBuildPreview();
        _build.Toggled += active =>
        {
            _build.Text = active ? "Done (B)" : "Build (B)";
            _picker.Visible = _price.Visible = active;
            panel.ResetSize();
            UpdateBuildPreview();
        };
        _picker.Visible = _price.Visible = false;
    }

    private void UpdateBuildPreview()
    {
        _map.QueueRedraw();
        if (!_build.ButtonPressed || _campaign == null || _tile == null || _picker.Selected < 0) return;
        var def = _choices[_picker.Selected];
        var price = string.Join(" · ", def.Cost.Select(p => $"{p.Value:#,0.##} {p.Key}"));
        _price.Text = def.BuildTimeHours == 0 && def.Cost.Values.All(value => value == 0)
            ? "  Free build · instant · saving disabled  "
            : $"  {price} · {def.BuildTimeHours} h  ";
        if (_hovered < 0)
        {
            _price.Text += "\n  Click to build · Del removes hovered building";
            return;
        }
        var result = _campaign.RegionPlacement(def, _tile, _hovered, preview: true);
        _canPlace = result.Success;
        _price.Text += "\n  " + (result.Success ? "Click to place" : result.Error);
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
        _build.ButtonPressed = false;
        _choices = _campaign?.Registry.All.Values.Where(d => !EarthBuildings.IsBridge(d.Id)
                && (_campaign.Rivers != null || !EarthBuildings.RequiresRivers(d.Id)))
            .OrderBy(d => d.Category).ThenBy(d => d.DisplayName, StringComparer.Ordinal).ToArray() ?? [];
        _picker.Clear();
        foreach (var def in _choices) _picker.AddItem(def.DisplayName);
        _build.Disabled = _choices.Length == 0;
    }

    public void Hover(int ordinal)
    {
        _hovered = ordinal;
        UpdateBuildPreview();
    }

    public void Place()
    {
        if (!Active || _campaign == null || _tile == null || _hovered < 0) return;
        var def = _choices[_picker.Selected];
        var result = _campaign.RegionPlacement(def, _tile, _hovered);
        FinishBuild(result.Success, result.Success ? $"Placed {def.DisplayName}" : result.Error);
    }

    public bool HandleKey(Key code)
    {
        if (_build.Disabled) return false;
        if (code == Key.B) _build.ButtonPressed = !Active;
        else if (Active && code == Key.Delete) RemoveHovered();
        else if (Active && code is Key.Comma or Key.Period)
        {
            _picker.Select((_picker.Selected + (code == Key.Comma ? -1 : 1) + _choices.Length) % _choices.Length);
            UpdateBuildPreview();
        }
        else return false;
        return true;
    }
}

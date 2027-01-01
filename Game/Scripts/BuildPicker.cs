using Godot;
using Sim.Buildings;
using Sim.Campaign;

/// <summary>One catalogue for regional placement and individual site cells.</summary>
internal sealed class BuildPicker
{
    private readonly Button _toggle = new() { ToggleMode = true, FocusMode = Control.FocusModeEnum.None };
    private readonly PanelContainer _panel = new() { Position = new(335, 18) };
    private readonly VBoxContainer _body = new() { Visible = false, CustomMinimumSize = new(548, 0) };
    private readonly GridContainer _tabs = new() { Columns = 3 };
    private readonly OptionButton _list = new() { FocusMode = Control.FocusModeEnum.None, FitToLongestItem = false };
    private readonly OptionButton _size = new() { FocusMode = Control.FocusModeEnum.None };
    private readonly Label _detail = Wrapped();
    private readonly Label _cost = Wrapped();
    private readonly Action _changed;
    private readonly Dictionary<string, Button> _buttons = [];
    private CampaignState? _campaign;
    private BuildingDef[] _all = [], _visible = [];
    public Label Hint { get; } = Wrapped();
    public BuildingDef? Selected { get; private set; }
    public bool Open { get => _toggle.ButtonPressed; set => _toggle.ButtonPressed = value; }
    public int Count => _all.Length;

    private static Label Wrapped()
    {
        var label = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        label.AddThemeFontSizeOverride("font_size", 14);
        return label;
    }

    private static readonly string[] TabOrder =
    [
        "Power", "Life & housing", "Science & radio",
        "Extraction", "Water & fuel", "Factories",
        "Storage", "Transport", "Launch sites"
    ];

    private static string Group(BuildingDef d) => d.Id switch
    {
        "landing_pad" or "offshore_pad" => "Launch sites",
        _ when d.Id.StartsWith("launch_", StringComparison.Ordinal) => "Launch sites",
        "regolith_miner" or "ice_extractor" or "river_water_intake" or BuildingCatalogue.Co2Collector => "Extraction",
        "water_plant" or "electrolyzer" or "synthesis" => "Water & fuel",
        "comms_relay" => "Science & radio",
        _ => d.Category switch
        {
            BuildingCategory.Power => "Power",
            BuildingCategory.Habitat or BuildingCategory.LifeSupport => "Life & housing",
            BuildingCategory.Storage => "Storage",
            BuildingCategory.Production => "Factories",
            BuildingCategory.Science => "Science & radio",
            BuildingCategory.Logistics => "Transport",
            _ => d.Category.ToString()
        }
    };

    public BuildPicker(Node2D parent, bool regional, Action changed)
    {
        _changed = changed;
        parent.AddChild(_panel);
        var style = new StyleBoxFlat
        {
            BgColor = new Color("101e2bf7"), BorderColor = new Color("365566"),
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 8, ContentMarginBottom = 8
        };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(6);
        _panel.AddThemeStyleboxOverride("panel", style);
        var stack = new VBoxContainer();
        _panel.AddChild(stack);
        _toggle.Alignment = HorizontalAlignment.Left;
        _toggle.Text = regional ? "Build (B)" : "Build";
        stack.AddChild(_toggle);
        stack.AddChild(_body);
        _body.AddChild(_tabs);
        var row = new HBoxContainer();
        _body.AddChild(row);
        _list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(_list);
        row.AddChild(_size);
        _size.TooltipText = "Visual layout only. Cost, capacity and footprint stay the same.";
        foreach (var size in new[] { ModelSize.Small, ModelSize.Medium, ModelSize.Large })
            _size.AddItem($"Layout · {size}", (int)size);
        _body.AddChild(_detail);
        _body.AddChild(_cost);
        _body.AddChild(Hint);
        _cost.Modulate = new Color("8fe2cd");
        Hint.Modulate = new Color("ffd692");
        if (!regional) Hint.Text = "Click a cell to place · , / . cycle buildings · Del removes";
        _list.ItemSelected += i => Select(_visible[(int)i].Id);
        _size.ItemSelected += _ => Select(Selected!.Id, (ModelSize)_size.GetSelectedId());
        _toggle.Toggled += open =>
        {
            _body.Visible = open;
            _toggle.Text = regional ? open ? "Done (B)" : "Build (B)" : open ? "Close building catalogue" : "Build";
            if (open && Selected != null) Describe(Selected);
            _panel.ResetSize();
            _changed();
        };
    }

    public void Load(CampaignState? campaign, BuildingDef[] choices, string? initial = null)
    {
        Open = false;
        _campaign = campaign;
        _all = choices;
        _visible = [];
        Selected = null;
        _list.Clear();
        foreach (var button in _buttons.Values) button.Free();
        _buttons.Clear();
        var group = new ButtonGroup();
        foreach (var category in choices.GroupBy(Group).OrderBy(g => Array.IndexOf(TabOrder, g.Key)))
        {
            var first = category.First();
            var tab = new Button
            {
                Text = category.Key, ToggleMode = true, ButtonGroup = group,
                FocusMode = Control.FocusModeEnum.None, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                TooltipText = string.Join("\n", category.Select(b => b.DisplayName))
            };
            tab.AddThemeFontSizeOverride("font_size", 14);
            tab.AddThemeColorOverride("font_pressed_color", new Color("81f4d0"));
            tab.Pressed += () =>
            {
                if (Selected == null || Group(Selected) != category.Key) Select(first.Id);
            };
            _tabs.AddChild(tab);
            _buttons.Add(category.Key, tab);
        }
        _toggle.Disabled = choices.Length == 0;
        if (choices.Length > 0 && !Select(initial ?? choices[0].Id)) Select(choices[0].Id);
    }

    private void Describe(BuildingDef def)
    {
        _detail.Text = def.Description;
        var price = string.Join(" · ", def.Cost.Select(p => $"{p.Value:#,0.##} {p.Key}"));
        _cost.Text = def.BuildTimeHours == 0 && def.Cost.Values.All(value => value == 0)
            ? "Free build · instant · saving disabled" : $"{price} · {def.BuildTimeHours} h";
        if (_campaign?.IsTechUnlocked(def.RequiredTech) == false)
            _cost.Text += $"\nResearch required · {def.RequiredTech.Replace('_', ' ')}";
        _panel.ResetSize();
    }

    public bool Select(string id, ModelSize size = ModelSize.Medium)
    {
        var def = Array.Find(_all, d => d.Id == id);
        if (def == null || !Enum.IsDefined(size) || size != ModelSize.Medium && !BuildingAssets.HasSizes(id)) return false;
        var category = Group(def);
        if (_visible.Length == 0 || Group(_visible[0]) != category)
        {
            _buttons[category].ButtonPressed = true;
            _visible = _all.Where(d => Group(d) == category).ToArray();
            _list.Clear();
            foreach (var item in _visible) _list.AddItem(item.DisplayName);
        }
        _list.Select(Array.IndexOf(_visible, def));
        _size.Visible = BuildingAssets.HasSizes(id);
        _size.Select(_size.GetItemIndex((int)size));
        Selected = size == ModelSize.Medium ? def : def with { ModelSize = size };
        Describe(Selected);
        _changed();
        return true;
    }

    // Exercised by the same headless check that imports the bundled GLBs.
    internal static void CheckCatalogue()
    {
        var host = new Node2D();
        try { CheckCatalogue(host); }
        finally { host.Free(); }
    }

    private static void CheckCatalogue(Node2D host)
    {
        var picker = new BuildPicker(host, regional: false, () => { });
        foreach (var body in new[] { "moon", "mars", "earth" })
        {
            var definitions = BuildingCatalogue.For(body).ToArray();
            picker.Load(null, definitions);
            picker.Open = true;
            var reached = new HashSet<string>();
            foreach (var (group, tab) in picker._buttons)
            {
                tab.EmitSignal(BaseButton.SignalName.Pressed);
                for (int i = 0; i < picker._list.ItemCount; i++)
                {
                    picker._list.EmitSignal(OptionButton.SignalName.ItemSelected, i);
                    var selected = picker.Selected!;
                    if (Group(selected) != group || !reached.Add(selected.Id))
                        throw new InvalidDataException($"Incorrect build tab for {selected.Id}");
                    if (!BuildingAssets.HasSizes(selected.Id)) continue;
                    for (int index = 0; index < picker._size.ItemCount; index++)
                    {
                        picker._size.Select(index);
                        picker._size.EmitSignal(OptionButton.SignalName.ItemSelected, index);
                        if (picker.Selected!.ModelSize != (ModelSize)picker._size.GetItemId(index))
                            throw new InvalidDataException($"Layout unavailable for {selected.Id}");
                    }
                }
            }
            if (!reached.SetEquals(definitions.Select(d => d.Id)))
                throw new InvalidDataException($"Incomplete build catalogue on {body}");
        }
    }

    public void Cycle(int direction)
    {
        if (_all.Length == 0) return;
        var current = Array.FindIndex(_all, d => d.Id == Selected?.Id);
        Select(_all[(current + direction + _all.Length) % _all.Length].Id);
    }
}

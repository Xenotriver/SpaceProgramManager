using Godot;
using H3;
using Sim.Campaign;
using Sim.Hex;
using Sim.World;

/// <summary>Render the city model once per map and reuse its transparent texture on the 2D terrain.</summary>
internal sealed class CityMarkers
{
    private readonly HashSet<int> _sites = [];
    private SubViewport? _viewport;

    public void Load(Node2D map, BodyWorld world, CampaignState? campaign,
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
                _sites.Add(index);
        }
        if (_sites.Count == 0 || _viewport != null) return;
        var scene = GD.Load<PackedScene>("res://Models/City.glb");
        if (scene == null) return;
        _viewport = new SubViewport
        {
            Size = new Vector2I(384, 384), OwnWorld3D = true, TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once, Msaa3D = Viewport.Msaa.Msaa4X
        };
        map.AddChild(_viewport);
        _viewport.AddChild(scene.Instantiate());
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 34 };
        _viewport.AddChild(camera);
        camera.LookAtFromPosition(new Vector3(30, 45, 50), new Vector3(0, 5, 0), Vector3.Up);
        _viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, -30, 0), LightEnergy = 2 });
        _viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-30, 130, 0), LightEnergy = 1 });
    }

    public void Draw(Node2D map, float radius, Func<int, Vector2> position)
    {
        if (_viewport == null || _sites.Count == 0) return;
        var texture = _viewport.GetTexture();
        var size = Vector2.One * Mathf.Max(12f, radius * 2.15f);
        foreach (var index in _sites)
            map.DrawTextureRect(texture, new Rect2(position(index) - size * new Vector2(.5f, .62f), size), false);
    }
}

using Godot;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;

/// <summary>Transparent orthographic pass aligned to the map's projected hex centres.</summary>
internal sealed class MapModels(Node2D map)
{
    private static readonly string[] Ports = ["N", "NE", "SE", "S", "SW", "NW"];
    private readonly Dictionary<string, List<Node3D>> _pool = [];
    private readonly Dictionary<string, int> _used = [];
    private readonly Dictionary<ulong, Node3D> _modules = [];
    private SubViewport? _viewport;
    private Camera3D _camera = null!;

    private void Initialize()
    {
        _viewport = new SubViewport
        {
            OwnWorld3D = true, TransparentBg = true, HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled, Msaa3D = Viewport.Msaa.Msaa2X
        };
        map.AddChild(_viewport);
        _camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal, Far = 30000,
            Environment = new Godot.Environment
            {
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(.8f, .9f, 1), AmbientLightEnergy = .55f
            }
        };
        _viewport.AddChild(_camera);
        _viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-55, -35, 0), LightEnergy = .95f });
    }

    private Node3D? Rent(string id)
    {
        if (!_pool.TryGetValue(id, out var nodes))
        {
            _pool[id] = nodes = [];
            string file = id == "habitat_module_large" ? "living-quarters" : id;
            string path = ProjectSettings.GlobalizePath($"res://../Solar System Colonies/assets/colony/{file}.glb");
            if (!File.Exists(path)) return null;
            using var document = new GltfDocument();
            using var state = new GltfState();
            if (document.AppendFromFile(path, state) != Error.Ok || document.GenerateScene(state) is not Node3D model)
                return null;
            nodes.Add(model);
            _viewport!.AddChild(model);
        }
        if (nodes.Count == 0) return null;
        int index = _used.GetValueOrDefault(id);
        if (index == nodes.Count)
        {
            var copy = (Node3D)nodes[0].Duplicate();
            nodes.Add(copy);
            _viewport!.AddChild(copy);
        }
        _used[id] = index + 1;
        nodes[index].Visible = true;
        return nodes[index];
    }

    public bool Shown(ulong hex) => _modules.ContainsKey(hex);

    public void Draw(CampaignState campaign, IEnumerable<(BuildingInstance Building, Vector2 Center)> sites,
        float radius, int? isoDegrees = null)
    {
        _modules.Clear();
        var size = map.GetViewportRect().Size;
        float pitch = isoDegrees == null ? 70 : 35.26439f;
        float yaw = Mathf.DegToRad(isoDegrees == null ? 0 : isoDegrees.Value + 45);
        float unit = radius * Mathf.Sqrt(3) / 32 * (isoDegrees == null ? 1 : Mathf.Sqrt(1.5f));
        var visible = map.GetViewportRect().Grow(radius * 3);
        _used.Clear();
        foreach (var (b, center) in sites)
        {
            if (!visible.HasPoint(center) || b.Span != null) continue;
            if (_viewport == null) Initialize();
            var model = Rent(b.DefId);
            if (model == null) continue;
            var offset = center - size * .5f;
            model.Transform = new Transform3D(new Basis(Vector3.Up, yaw).Scaled(Vector3.One * unit),
                new Vector3(offset.X, 0, offset.Y / Mathf.Sin(Mathf.DegToRad(pitch))));
            _modules[(ulong)b.ParentHex] = model;
        }
        if (_modules.Count == 0) return;

        foreach (var c in campaign.Connections)
        {
            if (!_modules.TryGetValue(c.A, out var a) || !_modules.TryGetValue(c.B, out var b)) continue;
            a.Basis = new Basis(Vector3.Up, yaw + (float)c.Start.Yaw).Scaled(Vector3.One * unit);
            b.Basis = new Basis(Vector3.Up, yaw + (float)c.End.Yaw).Scaled(Vector3.One * unit);
            var start = a.GetNodeOrNull<Node3D>("Marker_" + Ports[c.Start.Index]);
            var end = b.GetNodeOrNull<Node3D>("Marker_" + Ports[c.End.Index]);
            if (start == null || end == null) continue;
            var p = start.GlobalPosition;
            var q = end.GlobalPosition;
            // Each kit connector is four metres long along +X. Meet halfway even on distorted H3 cells.
            if (p.DistanceSquaredTo(q) < .001f) continue;
            var x = (q - p) / 8;
            var z = x.Cross(Vector3.Up).Normalized() * unit;
            if (Rent("connector") is { } first && Rent("connector") is { } second)
            {
                first.Transform = new(new Basis(x, Vector3.Up * unit, z), p);
                second.Transform = new(new Basis(-x, Vector3.Up * unit, -z), q);
            }
        }
        foreach (var (id, nodes) in _pool)
            for (int i = _used.GetValueOrDefault(id); i < nodes.Count; i++) nodes[i].Visible = false;

        _viewport!.Size = (Vector2I)size;
        _camera.Size = size.Y;
        _camera.RotationDegrees = new(-pitch, 0, 0);
        _camera.Position = _camera.Basis.Z * 15000;
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        map.DrawTexture(_viewport.GetTexture(), Vector2.Zero);
    }

    public static BuildingInstance Representative(IEnumerable<BuildingInstance> group)
        => group.FirstOrDefault(b => b.LocalCenter == LocalGrid.Center && b.Span == null) ?? group.First();
}

using Godot;

// Standalone inspector for the bundled buildings and the optional external kit.
public partial class ModelLab : Node3D
{
    private const int ReadyStage = BuildingAssets.Ready;
    private readonly string _kit = ProjectSettings.GlobalizePath("res://../Solar System Colonies");
    private OptionButton _library = null!;
    private bool Buildings => _library.Selected == 0;
    private string Root => Path.Combine(_kit, _library.Selected == 2 ? "components" : "assets");
    private readonly List<string> _paths = new();
    private OptionButton _models = null!;
    private OptionButton _stage = null!;
    private OptionButton _lod = null!;
    private string _help = "";
    private Camera3D _camera = null!;
    private Node3D _preview = null!;
    private Aabb _bounds;
    private Aabb[] _boxes = [];
    private Vector3 _target;
    private float _yaw, _pitch, _distance;

    public override void _Ready()
    {
        if (OS.GetCmdlineUserArgs().Contains("--check-buildings"))
        {
            try
            {
                CheckBuildings();
                GetTree().Quit();
            }
            catch (Exception ex)
            {
                GD.PushError(ex.ToString());
                GetTree().Quit(1);
            }
            return;
        }
        PerformanceOverlay.Attach(this);
        GetViewport().Msaa3D = Viewport.Msaa.Msaa4X;
        _camera = GetNode<Camera3D>("Camera");
        var bar = GetNode("Overlay/Bar");
        foreach (var button in bar.GetChildren().OfType<BaseButton>())
            button.FocusMode = Control.FocusModeEnum.None;
        _help = GetNode<Label>("Overlay/Help").Text;
        _library = bar.GetNode<OptionButton>("Library");
        _library.AddItem("Buildings");
        _library.AddItem("Models");
        _library.AddItem("Parts");
        _library.ItemSelected += _ => Reload();
        _models = bar.GetNode<OptionButton>("Models");
        _models.ItemSelected += index => Display((int)index);
        _stage = bar.GetNode<OptionButton>("Stage");
        for (int i = 1; i < ReadyStage; i++)
            _stage.AddItem($"Stage {i}");
        _stage.AddItem("Ready");
        _stage.Select(ReadyStage - 1);
        _stage.ItemSelected += _ => RefreshVariant();
        _lod = bar.GetNode<OptionButton>("LOD");
        for (int i = 0; i < ColonyModel.TierCount; i++)
            _lod.AddItem($"LOD{i}");
        _lod.ItemSelected += _ => RefreshVariant();
        bar.GetNode<Button>("Previous").Pressed += () => Step(-1);
        bar.GetNode<Button>("Next").Pressed += () => Step(1);
        bar.GetNode<Button>("Frame").Pressed += Frame;
        bar.GetNode<Button>("Reload").Pressed += Reload;
        bar.GetNode<CheckButton>("Grid").Toggled += visible => GetNode<Node3D>("Grid").Visible = visible;
        Reload();
    }

    // Load the bundled bytes directly so an artist's loose GLBs cannot hide a missing export.
    private static void CheckBuildings()
    {
        BuildPicker.CheckCatalogue();
        var catalog = ColonyModelCatalog.Shared;
        var families = new Dictionary<string, string>();
        foreach (var def in Sim.Buildings.EarthBuildings.All.Concat(Sim.Buildings.BuildingCatalogue.For("mars"))
                     .Concat(Sim.Buildings.MoonBuildings.All)
                     .DistinctBy(d => d.Id))
        {
            string[] ids = Sim.Buildings.EarthBuildings.IsBridge(def.Id)
                ? [def.Id + "_end", def.Id + "_mid"]
                : BuildingAssets.HasSizes(def.Id)
                    ? Enum.GetValues<Sim.Buildings.ModelSize>().Select(size => BuildingAssets.ModelId(def.Id, size)).ToArray()
                    : [def.Id];
            foreach (var id in ids)
            {
                if (BuildingAssets.HasSizes(def.Id)) families.Add(id, def.Id);
                if (catalog.Resolve(id) is not { } model || !BuildingAssets.Contains(model.Id)
                    || BuildingAssets.HasSizes(def.Id) && model.Id != id)
                    throw new InvalidDataException($"Missing model for {id}.");
            }
        }

        var familyPorts = new Dictionary<string, Dictionary<string, Transform3D>>();
        int checkedCount = 0;
        foreach (var name in BuildingAssets.Names)
        {
            Dictionary<string, Transform3D>? sockets = null;
            for (int stage = ReadyStage; stage >= 1; stage--)
            {
                int previous = int.MaxValue;
                for (int tier = 0; tier < ColonyModel.TierCount; tier++)
                {
                    var label = BuildingAssets.Variant(name, stage, tier);
                    var root = LoadBundled(name, stage, tier);
                    try
                    {
                        var ports = root.GetChildren().OfType<Node3D>()
                            .Where(n => n is not MeshInstance3D)
                            .ToDictionary(n => n.Name.ToString(), n => n.Transform);
                        if (families.TryGetValue(name, out var family))
                        {
                            if (ports.Count != 6) throw new InvalidDataException($"Incomplete sockets in {label}.");
                            familyPorts.TryAdd(family, ports);
                            sockets ??= familyPorts[family];
                        }
                        sockets ??= ports;
                        if (sockets.Count != ports.Count || sockets.Any(p =>
                            !ports.TryGetValue(p.Key, out var port) || !p.Value.IsEqualApprox(port)))
                            throw new InvalidDataException($"Attachment mismatch in {label}.");
                        int triangles = Meshes(root).Sum(m => m.Mesh.GetFaces().Length / 3);
                        if (triangles <= 0 || triangles >= previous)
                            throw new InvalidDataException($"Invalid LOD in {label} ({previous} -> {triangles}).");
                        previous = triangles;
                        checkedCount++;
                    }
                    finally
                    {
                        root.Free();
                    }
                }
            }
        }
        GD.Print($"Building assets: {BuildingAssets.Names.Count} models, {checkedCount} variants passed.");
    }

    private void Reload()
    {
        string? selected = _models.Selected < 0 ? null : _paths[_models.Selected];
        _models.Clear();
        _paths.Clear();
        _stage.Visible = _lod.Visible = Buildings;
        GetNode<Label>("Overlay/Help").Text = Buildings
            ? _help + "     •     1–4 stages     •     5 ready     •     ↑ / ↓  LOD"
            : _help;
        if (Buildings)
            _paths.AddRange(BuildingAssets.Names);
        else if (Directory.Exists(Root))
        {
            _paths.AddRange(Directory.EnumerateFiles(Root, "*.glb", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal));
        }
        // Assembly entries have no extension, so they cannot collide with scanned GLBs.
        foreach (string bridge in new[] { "bridge_high", "bridge_low" })
            if (_paths.Contains($"colony/{bridge}_mid.glb") && _paths.Contains($"colony/{bridge}_end.glb"))
                _paths.Insert(0, bridge);
        if (_paths.Contains("colony/junction-3.glb"))
            _paths.Insert(0, "colony");
        foreach (string path in _paths)
            _models.AddItem(path switch
            {
                "colony" => "Colony assembly",
                "bridge_low" => "Low bridge assembly",
                "bridge_high" => "High bridge assembly",
                _ => path
            });
        Display(selected == null ? 0 : Math.Max(0, _paths.IndexOf(selected)));
    }

    private void Step(int delta)
    {
        if (_paths.Count > 0)
            Display((_models.Selected + delta + _paths.Count) % _paths.Count);
    }

    private void RefreshVariant()
    {
        if (_models.Selected >= 0)
            Display(_models.Selected, keepCamera: _boxes.Length > 0);
    }

    private static Node3D LoadBundled(string path, int stage, int tier)
    {
        using var document = new GltfDocument();
        using var state = new GltfState();
        var bytes = BuildingAssets.Read(path, stage, tier)
            ?? throw new InvalidDataException($"Missing {path} (stage {stage}, LOD{tier}).");
        var error = document.AppendFromBuffer(bytes, "", state);
        if (error != Error.Ok || document.GenerateScene(state) is not Node3D model)
            throw new InvalidDataException($"Cannot load {path} (stage {stage}, LOD{tier}, {error}).");
        return model;
    }

    private Node3D LoadModel(string path, int stage = ReadyStage, int tier = 0)
    {
        if (Buildings) return LoadBundled(path, stage, tier);
        using var document = new GltfDocument();
        using var state = new GltfState();
        var error = document.AppendFromFile(Path.Combine(Root, path), state);
        if (error != Error.Ok || document.GenerateScene(state) is not Node3D model)
            throw new InvalidDataException($"Cannot load {path} ({error})");
        return model;
    }

    private static Node3D Mount(Node3D model, string name) =>
        model.GetNodeOrNull<Node3D>(name) ?? throw new InvalidDataException($"Missing mount {name} on {model.Name}");

    private void Assemble()
    {
        var hub = LoadModel("colony/junction-3.glb");
        _preview.AddChild(hub);
        // Each dock is halfway between tile centres. Ports face back towards the hub.
        foreach (var (dock, port, name) in new[] {
            ("N", "S", "hydroponics"), ("SE", "NW", "industrial"), ("SW", "NE", "living-quarters") })
        {
            var building = LoadModel($"colony/{name}.glb");
            _preview.AddChild(building);
            var edge = Mount(hub, "Dock_" + dock).GlobalPosition;
            building.Position = new Vector3(edge.X, 0, edge.Z) * 2;
            Mount(building, "Marker_" + port).AddChild(LoadModel("colony/connector.glb"));
            Mount(building, "Marker_" + dock).AddChild(LoadModel("colony/airlock.glb"));
        }
    }

    private void AssembleBridge(string bridge)
    {
        var middle = LoadModel($"colony/{bridge}_mid.glb");
        _preview.AddChild(middle);
        foreach (int side in new[] { 1, -1 })
        {
            var end = LoadModel($"colony/{bridge}_end.glb");
            _preview.AddChild(end);
            if (side < 0) end.RotateY(Mathf.Pi);
            var joint = Mount(middle, side > 0 ? "Deck_S" : "Deck_N");
            end.Position = joint.GlobalPosition - Mount(end, "Deck_N").GlobalPosition;
        }
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node3D root) =>
        root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>();

    private static Aabb MeshBox(MeshInstance3D mesh) => mesh.GlobalTransform * mesh.GetAabb();

    private void Display(int index, bool keepCamera = false)
    {
        if (!keepCamera) _boxes = [];
        _preview?.Free();
        _preview = new Node3D();
        AddChild(_preview);
        var info = GetNode<Label>("Overlay/Info");
        try
        {
            if (_paths.Count == 0)
                throw new InvalidDataException(Buildings ? "No bundled buildings found." : $"No GLB files found in {Root}");
            _models.Select(index);
            if (Buildings)
                _preview.AddChild(LoadModel(_paths[index], _stage.Selected + 1, _lod.Selected));
            else if (_paths[index] == "colony") Assemble();
            else if (_paths[index] is "bridge_low" or "bridge_high") AssembleBridge(_paths[index]);
            else _preview.AddChild(LoadModel(_paths[index]));

            var meshes = Meshes(_preview);
            var boxes = meshes.Select(MeshBox).ToArray();
            if (boxes.Length == 0)
                throw new InvalidDataException("No meshes to display.");
            if (!keepCamera)
            {
                // Frame the completed structure even when browsing foundations.
                _boxes = boxes;
                if (Buildings && (_stage.Selected + 1 != ReadyStage || _lod.Selected != 0))
                {
                    var ready = LoadModel(_paths[index]);
                    AddChild(ready);
                    _boxes = [.. boxes, .. Meshes(ready).Select(MeshBox)];
                    ready.Free();
                }
                _bounds = _boxes.Aggregate((a, b) => a.Merge(b));
                GetNode<Node3D>("Grid").Position = Vector3.Up * (_bounds.Position.Y - 0.01f);
                Frame();
            }
            var size = boxes.Aggregate((a, b) => a.Merge(b)).Size;
            info.Text = $"{index + 1} / {_paths.Count}     •     X {size.X:F2}   Y {size.Y:F2}   Z {size.Z:F2} m";
            if (Buildings)
            {
                int triangles = meshes.Sum(mesh => mesh.Mesh.GetFaces().Length / 3);
                info.Text += $"     •     {_stage.Text}     •     {_lod.Text}     •     {triangles:N0} triangles";
            }
            GD.Print($"ModelLab: {_models.Text}   {info.Text}");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            _preview.Visible = false;
            info.Text = ex.Message;
        }
    }

    private void Frame()
    {
        if (_boxes.Length == 0) return;
        _target = _bounds.GetCenter();
        _yaw = _paths[_models.Selected] is "bridge_low" or "bridge_high" ? 1.25f : 0.45f;
        _pitch = 0.55f;
        var viewport = GetViewport().GetVisibleRect().Size;
        float tanY = Mathf.Tan(Mathf.DegToRad(_camera.Fov / 2));
        float tanX = tanY * viewport.X / viewport.Y;
        var inverse = Basis.FromEuler(new Vector3(-_pitch, _yaw, 0)).Transposed();
        // Fit each mesh corner in perspective, leaving room for the toolbar.
        _distance = 1;
        foreach (var box in _boxes)
        for (int i = 0; i < 8; i++)
        {
            var p = inverse * (box.GetEndpoint(i) - _target);
            float required = Math.Max(Math.Abs(p.X) / (0.9f * tanX), Math.Abs(p.Y) / (0.72f * tanY));
            _distance = Math.Max(_distance, p.Z + required);
        }
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        _camera.Rotation = new Vector3(-_pitch, _yaw, 0);
        _camera.Position = _target + _camera.Basis.Z * _distance;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        switch (input)
        {
            case InputEventKey { Pressed: true, Echo: false } key:
                switch (key.Keycode)
                {
                    case Key.Left: Step(-1); break;
                    case Key.Right: Step(1); break;
                    case Key.F: Frame(); break;
                    case Key.R: Reload(); break;
                    case Key.Key1 or Key.Key2 or Key.Key3 or Key.Key4 or Key.Key5 when Buildings:
                        _stage.Select((int)key.Keycode - (int)Key.Key1);
                        RefreshVariant();
                        break;
                    case Key.Up or Key.Down when Buildings:
                        int step = key.Keycode == Key.Up ? -1 : 1;
                        _lod.Select(Math.Clamp(_lod.Selected + step, 0, _lod.ItemCount - 1));
                        RefreshVariant();
                        break;
                }
                return;
            case InputEventMouseMotion motion when motion.ButtonMask.HasFlag(MouseButtonMask.Left):
                _yaw -= motion.Relative.X * 0.008f;
                _pitch = Mathf.Clamp(_pitch + motion.Relative.Y * 0.008f, -1.55f, 1.55f);
                break;
            case InputEventMouseMotion motion when motion.ButtonMask.HasFlag(MouseButtonMask.Right):
                _target += (_camera.Basis.Y * motion.Relative.Y - _camera.Basis.X * motion.Relative.X)
                    * _distance * 0.0008f;
                break;
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel:
                _distance = Mathf.Clamp(_distance * (wheel.ButtonIndex == MouseButton.WheelUp ? 0.88f : 1 / 0.88f), 0.1f, 800);
                break;
            default: return;
        }
        UpdateCamera();
    }
}

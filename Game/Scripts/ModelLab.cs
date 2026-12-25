using Godot;

// Standalone development scene. Read the neighbouring asset repository at runtime.
public partial class ModelLab : Node3D
{
    private readonly string _root = ProjectSettings.GlobalizePath("res://../Solar System Colonies/assets");
    private readonly List<string> _paths = new();
    private OptionButton _models = null!;
    private Camera3D _camera = null!;
    private Node3D _preview = null!;
    private Aabb _bounds;
    private Aabb[] _boxes = [];
    private Vector3 _target;
    private float _yaw, _pitch, _distance;

    public override void _Ready()
    {
        GetViewport().Msaa3D = Viewport.Msaa.Msaa4X;
        _camera = GetNode<Camera3D>("Camera");
        var bar = GetNode("Overlay/Bar");
        foreach (var button in bar.GetChildren().OfType<BaseButton>())
            button.FocusMode = Control.FocusModeEnum.None;
        _models = bar.GetNode<OptionButton>("Models");
        _models.ItemSelected += index => Display((int)index);
        bar.GetNode<Button>("Previous").Pressed += () => Step(-1);
        bar.GetNode<Button>("Next").Pressed += () => Step(1);
        bar.GetNode<Button>("Frame").Pressed += Frame;
        bar.GetNode<Button>("Reload").Pressed += Reload;
        bar.GetNode<CheckButton>("Grid").Toggled += visible => GetNode<Node3D>("Grid").Visible = visible;
        Reload();
    }

    private void Reload()
    {
        string? selected = _models.Selected < 0 ? null : _paths[_models.Selected];
        _models.Clear();
        _paths.Clear();
        if (Directory.Exists(_root))
        {
            _paths.AddRange(Directory.EnumerateFiles(_root, "*.glb", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(_root, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal));
        }
        if (_paths.Contains("colony/junction-3.glb"))
            _paths.Insert(0, "");
        foreach (string path in _paths)
            _models.AddItem(path == "" ? "Colony assembly" : path);
        Display(selected == null ? 0 : Math.Max(0, _paths.IndexOf(selected)));
    }

    private void Step(int delta)
    {
        if (_paths.Count > 0)
            Display((_models.Selected + delta + _paths.Count) % _paths.Count);
    }

    private Node3D LoadModel(string path)
    {
        using var document = new GltfDocument();
        using var state = new GltfState();
        var error = document.AppendFromFile(Path.Combine(_root, path), state);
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

    private void Display(int index)
    {
        _boxes = [];
        _preview?.Free();
        _preview = new Node3D();
        AddChild(_preview);
        var info = GetNode<Label>("Overlay/Info");
        try
        {
            if (_paths.Count == 0)
                throw new InvalidDataException($"No GLB files found in {_root}");
            _models.Select(index);
            if (_paths[index] == "") Assemble();
            else _preview.AddChild(LoadModel(_paths[index]));

            var meshes = _preview.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>();
            _boxes = meshes.Select(mesh => mesh.GlobalTransform * mesh.GetAabb()).ToArray();
            if (_boxes.Length == 0)
                throw new InvalidDataException("No meshes to display.");
            _bounds = _boxes.Aggregate((a, b) => a.Merge(b));
            GetNode<Node3D>("Grid").Position = Vector3.Up * (_bounds.Position.Y - 0.01f);
            var size = _bounds.Size;
            info.Text = $"{index + 1} / {_paths.Count}     •     X {size.X:F2}   Y {size.Y:F2}   Z {size.Z:F2} m";
            GD.Print($"ModelLab: {_models.Text}   {info.Text}");
            Frame();
        }
        catch (InvalidDataException ex)
        {
            _preview.Visible = false;
            info.Text = ex.Message;
        }
    }

    private void Frame()
    {
        if (_boxes.Length == 0) return;
        _target = _bounds.GetCenter();
        _yaw = 0.45f;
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

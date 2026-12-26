using Godot;
using Monitor = Godot.Performance.Monitor;

/// <summary>Session-only frame history, independent of the CLI benchmark and FPS logger.</summary>
public partial class PerformanceOverlay : Node2D
{
    private const int Capacity = 120;
    private const int Width = 284;
    private readonly double[] _frames = new double[Capacity];
    private readonly double[] _sorted = new double[Capacity];
    private int _next, _count;
    private ulong _previous, _lastRefresh;

    public static void Attach(Node scene)
    {
        var layer = new CanvasLayer { Layer = 100 };
        scene.AddChild(layer);
        layer.AddChild(new PerformanceOverlay { Name = "PerformanceOverlay", Visible = false });
    }

    public override void _Ready() => SetProcess(false);

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey { Keycode: Key.P, ShiftPressed: true, CtrlPressed: false,
            AltPressed: false, MetaPressed: false, Pressed: true } key) return;
        GetViewport().SetInputAsHandled();
        if (key.Echo) return;

        Visible = !Visible;
        SetProcess(Visible);
        _next = _count = 0;
        _previous = _lastRefresh = 0;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        // Use elapsed time so a long stall isn't clipped by the engine's delta limit.
        ulong now = Time.GetTicksUsec();
        if (_previous != 0 && now > _previous)
        {
            _frames[_next] = (now - _previous) / 1000.0;
            _next = (_next + 1) % Capacity;
            _count = Math.Min(Capacity, _count + 1);
            if (now - _lastRefresh >= 250_000)
            {
                _lastRefresh = now;
                QueueRedraw();
            }
        }
        _previous = now;
    }

    public override void _Draw()
    {
        if (_count == 0) return;
        Array.Copy(_frames, _sorted, _count);
        Array.Sort(_sorted, 0, _count);
        double total = 0;
        for (int i = 0; i < _count; i++) total += _sorted[i];
        double mean = total / _count;
        double p95 = _sorted[(int)Math.Ceiling(.95 * _count) - 1];
        var origin = new Vector2(Math.Max(0, GetViewportRect().Size.X - Width - 18), 18);
        var accent = new Color("6ee7d6");
        var muted = new Color("b1c3d6");
        var font = ThemeDB.FallbackFont;
        void Text(int x, int y, string value, Color color, int size = 14) =>
            DrawString(font, origin + new Vector2(x, y), value, HorizontalAlignment.Left, -1, size, color);

        DrawRect(new Rect2(origin, new Vector2(Width, 222)), new Color("091421f2"));
        DrawRect(new Rect2(origin, new Vector2(3, 222)), accent);
        Text(16, 25, "PERFORMANCE", accent);
        Text(203, 25, "Shift + P", muted, 13);
        Text(16, 55, $"{1000 / mean:N0} FPS", Colors.White, 22);
        Text(149, 54, $"{mean:F2} ms avg", Colors.White);
        Text(16, 78, $"p95  {p95:F2} ms", muted);
        Text(149, 78, $"max  {_sorted[_count - 1]:F2} ms", muted);

        var graph = origin + new Vector2(16, 89);
        DrawRect(new Rect2(graph, new Vector2(252, 46)), new Color("14283b"));
        const double target = 1000.0 / 60;
        for (int i = 0; i < _count; i++)
        {
            double ms = _frames[(_next + Capacity - _count + i) % Capacity];
            float height = (float)Math.Clamp(ms / (2 * target) * 46, 1, 46);
            var pos = graph + new Vector2((Capacity - _count + i) * 2.1f, 46 - height);
            DrawRect(new Rect2(pos, new Vector2(2, height)), ms > target ? new Color("ffc16a") : accent);
        }
        DrawLine(graph + new Vector2(0, 23), graph + new Vector2(252, 23), new Color("ffffff99"));
        Text(16, 155, $"Draw calls   {Performance.GetMonitor(Monitor.RenderTotalDrawCallsInFrame):N0}", muted);
        Text(16, 175, $"Primitives   {Performance.GetMonitor(Monitor.RenderTotalPrimitivesInFrame):N0}", muted);
        Text(16, 195, $".NET heap   {GC.GetTotalMemory(false) / 1048576.0:N1} MiB", muted);
        double vram = Performance.GetMonitor(Monitor.RenderVideoMemUsed);
        Text(16, 215, vram > 0 ? $"VRAM   {vram / 1048576:N1} MiB" : "VRAM   unavailable", muted);
    }
}

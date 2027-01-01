using Godot;
using Sim.Campaign;

public partial class Main
{
    private void BuildSurveyMap(VBoxContainer page, Action close, Func<Container, string, Func<bool>, Button> action)
    {
        var tile = _regionView.Tile;
        var readings = _campaign.SurveyMap(tile);
        int selected = _siteParentOrdinal;
        var row = new HBoxContainer();
        page.AddChild(row);
        var layer = new OptionButton();
        foreach (var name in new[] { "Survey coverage", "Ore", "Ice", "Regolith", "Ore grade", "Mining effort" })
            layer.AddItem(name);
        row.AddChild(layer);
        var legend = new Label();
        row.AddChild(legend);
        var split = new HBoxContainer();
        page.AddChild(split);
        var map = new Control { CustomMinimumSize = new(350, 260), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        split.AddChild(map);
        var side = new VBoxContainer { CustomMinimumSize = new(315, 0) };
        split.AddChild(side);
        var report = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        side.AddChild(report);
        var visit = new Button { Text = "Open selected site" };
        side.AddChild(visit);
        visit.Pressed += () => { close(); ShowSite(selected); };
        var survey = action(side, "Survey", () => _campaign.Survey(readings[selected].Hex));
        var levels = new[] { "Orbital", "Surface", "Laboratory" };
        static string Value(SurveyRange range, string unit) => range.Low == range.High
            ? $"{range.Low:N2} {unit}" : $"{range.Low:N0}–{range.High:N0} {unit}";
        void Select(int index)
        {
            selected = index;
            var r = readings[index];
            var biome = tile.Biome(index, _world.Biomes);
            report.Text = $"{levels[r.Level]} · Modeled v{r.ModelVersion} · site {index}\n" +
                $"{biome.DisplayName} · {tile.ElevationM(index):N0} m · crater {tile.Crater(index)}\n" +
                $"Ore   {Value(r.OreKg, "kg")}\nIce   {Value(r.IceKg, "kg")}\nRegolith   {Value(r.RegolithKg, "kg")}\n" +
                $"Grade   {Value(r.GradePercent, "%")}\nEffort   {Value(r.EffortPercent, "% of baseline")}";
            visit.Disabled = selected == _siteParentOrdinal;
            survey.Visible = r.Level < 2;
            survey.Text = r.Level == 0 ? "Survey with local rover or lab" : "Analyze with local lab";
            map.QueueRedraw();
        }
        // Reuse the region view's projected H3 boundaries, including pentagons.
        var bounds = new Rect2(_regionView.CellOutline(0)[0], Vector2.Zero);
        for (int i = 0; i < readings.Length; i++)
            foreach (var point in _regionView.CellOutline(i)) bounds = bounds.Expand(point);
        var polygons = new Vector2[readings.Length][];
        var colors = new Color[readings.Length];
        void Recolor()
        {
            var low = new Color("263f60");
            var mid = new Color("289d99");
            var high = new Color("ffd783");
            legend.Text = layer.Selected == 0 ? "Blue  orbital     Teal  surface     Gold  laboratory"
                : "Blue → gold    Low → high estimate within this region";
            var values = readings.Select(r => layer.Selected switch
            {
                1 => r.OreKg.Low, 2 => r.IceKg.Low, 3 => r.RegolithKg.Low,
                4 => r.GradePercent.Low, 5 => r.EffortPercent.Low, _ => r.Level
            }).ToArray();
            double min = layer.Selected == 0 ? 0 : values.Min();
            double max = layer.Selected == 0 ? 2 : values.Max();
            for (int i = 0; i < readings.Length; i++)
            {
                float t = max == min ? 0 : (float)((values[i] - min) / (max - min));
                colors[i] = t < .5f ? low.Lerp(mid, 2 * t) : mid.Lerp(high, 2 * t - 1);
            }
            map.QueueRedraw();
        }
        map.Draw += () =>
        {
            map.DrawRect(new Rect2(Vector2.Zero, map.Size), new Color("101e2b"));
            float scale = Math.Min((map.Size.X - 14) / bounds.Size.X, (map.Size.Y - 14) / bounds.Size.Y);
            Vector2 Screen(Vector2 point) => map.Size / 2 + (point - bounds.GetCenter()) * new Vector2(scale, -scale);
            for (int i = 0; i < readings.Length; i++)
            {
                var outline = _regionView.CellOutline(i);
                var polygon = polygons[i] = outline.Select(Screen).ToArray();
                map.DrawColoredPolygon(polygon, colors[i]);
                map.DrawPolyline([.. polygon, polygon[0]], new Color("142539"), 1);
            }
            var active = polygons[selected];
            map.DrawPolyline([.. active, active[0]], Colors.White, 2, true);
        };
        int Pick(Vector2 at) => Array.FindIndex(polygons, p => p != null && Geometry2D.IsPointInPolygon(at, p));
        map.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
            {
                int index = Pick(click.Position);
                if (index >= 0) Select(index);
            }
        };
        layer.ItemSelected += _ => Recolor();
        Select(selected);
        Recolor();
        if (HasArgument("--smoke-geology") && _frameBudgetEnabled)
        {
            map.Draw += () =>
            {
                var polygon = polygons[selected];
                if (Pick(polygon.Aggregate(Vector2.Zero, (a, b) => a + b) / polygon.Length) == selected)
                    GD.Print($"geology: {readings.Length} cells · {levels[readings[selected].Level]}");
            };
        }
    }
}

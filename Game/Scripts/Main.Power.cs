using Godot;
using Sim.Campaign;
using Sim.Hex;

public partial class Main
{
    private void BuildPower(VBoxContainer energy, ulong here, Action<ulong> focus,
        Func<Container, string, Func<bool>, Button> action,
        Func<Container, string, double, double, double, SpinBox> number, bool smoke)
    {
        var agency = _agency!;
        var key = _world.BodyKey;
        var body = agency.Body(key);
        var network = _campaign.InspectPower();
        var sites = network.Sites.Keys.OrderByDescending(h => h == body.Depot.Hex).ThenBy(h => h).ToArray();
        var label = sites.Select((h, i) => (h, Number: i + 1)).ToDictionary(x => x.h, x => x.Number);
        var selected = network.Sites.ContainsKey(here) ? here : body.Depot.Hex;
        int selectedLine = -1;
        static string Name(PowerInstallation b) => $"{b.Name} {b.Id.ToString("N")[..6]}";
        static string Status(PowerRoute r)
        {
            var line = r.Link;
            if (line.Work != LineWork.None) return $"{line.Work} · {line.RemainingHours:N2} h left";
            if (line.Fault != LineFault.None) return $"Failed · {line.Fault}";
            var kind = r.Automatic ? "Module" : "Line";
            return $"{kind} · {(r.Overloaded ? "Overloaded" : r.Online ? "Online" : "Disconnected")}";
        }
        static string Terms(LineWork work)
        {
            var bill = LineBill.For(work);
            return $"{bill.Hours} h · {bill.Credits:N0} cr · {bill.Metals} metals" +
                (bill.Electronics == 0 ? "" : $" · {bill.Electronics} electronics");
        }
        static void Note(Container page, string text) => page.AddChild(new Label
            { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        Note(energy, $"{key.ToUpperInvariant()}   /   Current dispatch · {network.GenerationKw:N2} kW generated · " +
            $"{network.ServedKw:N2} / {network.DemandKw:N2} kW served · {network.LossKw:N2} kW line losses");
        var selectors = new HBoxContainer();
        energy.AddChild(selectors);
        var sitePicker = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var linePicker = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var zoom = new CheckButton { Text = "Local" };
        selectors.AddChild(sitePicker);
        selectors.AddChild(linePicker);
        selectors.AddChild(zoom);
        foreach (var h in sites)
        {
            var s = network.Sites[h];
            var status = s.DemandKw > s.ServedKw ? " · deficit" : s.Isolated ? " · isolated" : "";
            sitePicker.AddItem($"{label[h]} · {h}{status}");
        }
        linePicker.AddItem("Select a line");
        foreach (var r in network.Routes)
            linePicker.AddItem($"{label[r.Link.A]} ↔ {label[r.Link.B]} · {Status(r)}");
        var map = new Control { CustomMinimumSize = new(0, 202), ClipContents = true };
        energy.AddChild(map);
        var details = new VBoxContainer();
        var controls = new VBoxContainer();
        energy.AddChild(details);
        energy.AddChild(controls);
        void SelectSite(ulong hex)
        {
            selected = hex;
            selectedLine = -1;
            focus(hex);
            sitePicker.Select(label[hex] - 1);
            linePicker.Select(0);
            map.QueueRedraw();
            foreach (var parent in new[] { details, controls })
                foreach (var child in parent.GetChildren())
                {
                    parent.RemoveChild(child);
                    child.QueueFree();
                }
            var site = network.Sites[hex];
            var circuit = site.Isolated ? $"Isolated circuit {label[site.Circuit]}" : "Depot circuit";
            Note(controls, $"Site {label[hex]} · {circuit} · {site.GenerationKw:N2} kW generated · " +
                $"{site.ServedKw:N2} / {site.DemandKw:N2} kW served");
            if (site.Battery is { } cell)
                Note(controls, $"Charge {cell.EnergyKwh:N2} / {cell.CapacityKwh:N2} kWh · {cell.MaxKw:N2} kW" +
                    (cell.RestrictedFrom is { } p ? $" · SOM restricts P{p}–P4" : ""));
            var forecast = new Button { Text = "Forecast power for this circuit" };
            var result = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
            controls.AddChild(forecast);
            controls.AddChild(result);
            void Forecast()
            {
                if (_campaign.ForecastPower(hex) is not { } f) return;
                var horizon = f.SolarReturns ? "Solar generation resumes" : "One local day ends";
                var lines = new List<string>
                {
                    $"{horizon} in {f.EndHour - f.StartHour:N2} h · {agency.EpochUtc.AddHours(f.EndHour):dd MMM yyyy HH:mm}",
                    $"Demand {f.RequestedKwh:N2} kWh · unserved {f.UnservedKwh:N2} kWh · stored {f.InitialKwh:N2} → {f.FinalKwh:N2} kWh"
                };
                foreach (var p in f.Priorities.Where(p => p.DemandKw > 0))
                {
                    var risk = p.FirstShortageHour is { } time
                        ? $"first shortage in {time - f.StartHour:N2} h · {agency.EpochUtc.AddHours(time):dd MMM HH:mm}"
                        : "supplied throughout";
                    lines.Add($"P{p.Priority} · {p.DemandKw:N2} kW · {risk}");
                }
                lines.Add("Assumes current loads and committed line work. Excludes new events.");
                result.Text = string.Join("\n", lines);
            }
            forecast.Pressed += Forecast;
            if (smoke) Forecast();
            foreach (var b in site.Installations.OrderBy(b => b.Priority))
            {
                var state = !b.Enabled ? b.Status : b.RatedKw < 0 ? $"{b.OutputKw:N2} kW output" :
                    b.Supplied ? "supplied" : b.HeldForReserve ? "SOM reserve" : "shortage";
                Note(controls, $"{Name(b)} · {state} · {Math.Abs(b.RatedKw):N2} kW rated");
                if (b.RatedKw <= 0) continue;
                var manual = body.Grid.Priorities.ContainsKey(b.Id);
                action(controls, $"{b.Name} · {(manual ? "" : "Auto ")}P{b.Priority} · cycle priority",
                    () => { body.Grid.Priorities[b.Id] = (b.Priority + 1) % 5; return true; });
                if (manual) action(controls, "Restore automatic priority", () => body.Grid.Priorities.Remove(b.Id));
            }
            var region = _world.Geography.Resolve(new H3.H3Index(hex)).Region;
            foreach (var panel in _campaign.Buildings(region).Where(b => (ulong)b.ParentHex == hex))
            {
                if (_campaign.SolarAt(panel) is not { } sun) continue;
                var light = sun.Night ? "Night" : sun.Shaded ? "Terrain shadow" : "Direct sun";
                Note(controls, $"{panel.DefId} · {panel.Operation} · {light} · {sun.OutputKw:N2} kW\n" +
                    $"Sun {sun.Elevation:N1}° · bearing {sun.Azimuth:N1}° · horizon {sun.Horizon:N1}°\n" +
                    $"Clear sky {sun.ClearSkyKw:N2} kW · terrain −{sun.TerrainLossKw:N2} · weather −{sun.WeatherLossKw:N2} · damage −{sun.DamageLossKw:N2} kW");
            }
            if (body.At(hex) != null)
            {
                if (site.Battery != null)
                    action(controls, "Expand storage by 1,000 kWh · 50,000 credits", () => agency.InstallBattery(key, hex));
                else action(controls, "Install 1,000 kWh battery · 50,000 credits", () => agency.InstallBattery(key, hex));
                foreach (var n in HexGrid.Neighbors(new H3.H3Index(hex)).Select(h => (ulong)h))
                    if (body.At(n) != null && !network.Routes.Any(r =>
                        (r.Link.A == hex && r.Link.B == n || r.Link.B == hex && r.Link.A == n) && (!r.Automatic || r.Online)))
                        action(controls, $"Connect to {n} · {Terms(LineWork.Build)}", () => agency.ConnectPower(key, hex, n));
            }
            if (_campaign.Jurisdiction().TryGetValue(region, out var district) &&
                _campaign.BudgetFor(district.OfficeId) is { } budget)
            {
                var power = budget.Power ?? new PowerReserve();
                var enabled = new CheckBox { Text = $"Allow SOM reserve control · {(district.Active ? "active district" : "district suspended")}",
                    ButtonPressed = budget.Power != null };
                controls.AddChild(enabled);
                var reserve = number(controls, "Minimum reserve (%)", power.ReservePercent, 99, 1);
                var resume = number(controls, "Resume all priorities above reserve (%)", power.ResumePercent, 100, 2);
                var protect = number(controls, "Protect P0 through priority", power.ProtectedThrough, 3, 0);
                Note(controls, "P4 stops first. Only protected loads can use the emergency reserve. Set resume above minimum.");
                action(controls, "Apply to SOM district", () => _campaign.SetPowerReserve(district.OfficeId,
                    enabled.ButtonPressed ? new PowerReserve((int)reserve.Value, (int)resume.Value, (int)protect.Value) : null).Success);
            }
        }

        void SelectLine(int index)
        {
            var route = network.Routes[index];
            var link = route.Link;
            SelectSite(link.A);
            selectedLine = index;
            linePicker.Select(index + 1);
            var affected = route.Blocked.Count == 0 ? "None" : string.Join(", ", route.Blocked.Select(Name));
            Note(details, $"{label[link.A]} ↔ {label[link.B]} · {Status(route)} · {route.FlowKw:N2} / {link.MaxKw:N2} kW · " +
                $"loss {route.LossKw:N2} kW ({link.Loss:P1})\n" +
                $"Blocked by capacity · {affected}\nSupplied · {(route.Served.Count == 0 ? "None" : string.Join(", ", route.Served.Select(Name)))}");
            if (route.Automatic) return;
            Note(details, $"L{link.Level} · service in {link.ServiceHours:N1} h · materials at {link.A}");
            action(details, link.Offline ? "Close switch" : "Open switch", () => { link.Offline = !link.Offline; return true; });
            foreach (var work in new[] { LineWork.Service, LineWork.Repair, LineWork.Upgrade })
                if (link.CanStart(work))
                    action(details, $"{work} · {Terms(work)}", () => agency.StartLineWork(key, link, work));
        }

        var points = new Dictionary<ulong, Vector2>();
        map.Draw += () => DrawPowerMap(map, network, label, selected, selectedLine, zoom.ButtonPressed, points);
        zoom.Toggled += _ => map.QueueRedraw();
        sitePicker.ItemSelected += i => SelectSite(sites[(int)i]);
        linePicker.ItemSelected += i =>
        {
            if (i == 0) SelectSite(selected);
            else SelectLine((int)i - 1);
        };
        void Pick(Vector2 at)
        {
            if (points.Count == 0) return;
            var nearest = points.MinBy(pair => pair.Value.DistanceTo(at));
            if (nearest.Value.DistanceTo(at) <= 13)
            {
                SelectSite(nearest.Key);
                return;
            }
            float distance = 10;
            int pick = -1;
            for (int i = 0; i < network.Routes.Count; i++)
            {
                var line = network.Routes[i].Link;
                var d = Geometry2D.GetClosestPointToSegment(at, points[line.A], points[line.B]).DistanceTo(at);
                if (d < distance) (distance, pick) = (d, i);
            }
            if (pick >= 0) SelectLine(pick);
        }
        map.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click) Pick(click.Position);
        };
        SelectSite(selected);
        if (smoke)
        {
            var route = network.Routes.Single();
            if (!route.Overloaded || route.Blocked.Count == 0) throw new InvalidOperationException("Missing power bottleneck.");
            map.Draw += () =>
            {
                if (selectedLine >= 0) return;
                var midpoint = points[route.Link.A].Lerp(points[route.Link.B], .5f);
                Callable.From(() =>
                {
                    Pick(midpoint);
                    if (selectedLine == 0 && details.GetChild<Label>(0).Text.Contains(Name(route.Blocked[0])))
                        GD.Print("power: selected overloaded line");
                }).CallDeferred();
            };
        }

        foreach (var d in body.Grid.Decisions.AsEnumerable().Reverse().Take(5))
            Note(energy, $"{agency.EpochUtc.AddHours(d.Hour):dd MMM HH:mm} · SOM · {d.Hex} · {d.Reason} · {d.ChargeKwh:N1} kWh · " +
                (d.FromPriority is { } p ? $"restrict P{p}–P4" : "restrictions lifted"));
        var history = body.Grid.History;
        if (history.Count > 0)
        {
            var chart = new Control { CustomMinimumSize = new(0, 152) };
            energy.AddChild(chart);
            chart.Draw += () => DrawPowerHistory(chart, history);
            var browse = new HBoxContainer();
            energy.AddChild(browse);
            browse.AddChild(new Label { Text = $"Power history · {key.ToUpperInvariant()} · intervals back" });
            var offset = new SpinBox { MaxValue = history.Count - 1, Step = 1 };
            browse.AddChild(offset);
            var sample = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
            energy.AddChild(sample);
            void ShowSample(double back)
            {
                var h = history[^(1 + (int)back)];
                sample.Text = $"{agency.EpochUtc.AddHours(h.Start):dd MMM HH:mm} – {agency.EpochUtc.AddHours(h.End):dd MMM HH:mm} · " +
                    $"mean output {h.GenerationKw:N2} kW · demand {h.DemandKw:N2} kW · served {h.ServedKw:N2} kW\n" +
                    $"Energy (kWh) · generated {h.GeneratedKwh:N2} · delivered {h.ServedKwh:N2} / {h.RequestedKwh:N2} · stored {h.StoredKwh:N2}\n" +
                    $"Line input {h.TransferredKwh:N2} kWh · line losses {h.LineLossKwh:N2} kWh · battery losses {h.BatteryLossKwh:N2} kWh";
            }
            offset.ValueChanged += ShowSample;
            ShowSample(0);
        }
    }

    private static void DrawPowerMap(Control map, PowerNetwork network, Dictionary<ulong, int> labels,
        ulong focus, int selected, bool local, Dictionary<ulong, Vector2> points)
    {
        map.DrawRect(new Rect2(Vector2.Zero, map.Size), new Color("101e2b"));
        var font = ThemeDB.FallbackFont;
        var (lat, lon) = HexGrid.ToLatLon(new H3.H3Index(focus));
        points.Clear();
        foreach (var hex in labels.Keys)
        {
            var (y, x) = HexGrid.ToLatLon(new H3.H3Index(hex));
            points[hex] = new((float)(Math.IEEERemainder(x - lon, 360) * Math.Cos(lat * Math.PI / 180)), (float)(lat - y));
        }
        var near = HexGrid.Neighbors(new H3.H3Index(focus)).Select(h => (ulong)h).ToHashSet();
        var bounds = new Rect2(Vector2.Zero, Vector2.Zero);
        foreach (var (hex, point) in points)
            if (!local || near.Contains(hex)) bounds = bounds.Expand(point);
        float scale = Math.Min((map.Size.X - 100) / Math.Max(.0001f, bounds.Size.X),
            (map.Size.Y - 94) / Math.Max(.0001f, bounds.Size.Y));
        foreach (var hex in labels.Keys)
            points[hex] = (points[hex] - bounds.GetCenter()) * scale + map.Size / 2 - new Vector2(0, 7);

        var red = new Color("ff796c");
        var amber = new Color("ffbe62");
        var green = new Color("57dac1");
        for (int i = 0; i < network.Routes.Count; i++)
        {
            var route = network.Routes[i];
            var a = points[route.Link.A];
            var b = points[route.Link.B];
            var color = route.Overloaded ? red : !route.Online ? new Color("81909f")
                : route.FlowKw > 0 ? green : new Color("547796");
            if (i == selected) map.DrawLine(a, b, Colors.White, 6, true);
            if (route.Online) map.DrawLine(a, b, color, 3, true);
            else map.DrawDashedLine(a, b, color, 2, 6);
            void Arrow(Vector2 from, Vector2 to)
            {
                var tip = from.Lerp(to, .62f);
                var dir = from.DirectionTo(to);
                foreach (var sign in new[] { -1, 1 }) map.DrawLine(tip, tip - dir.Rotated(sign * .55f) * 9, color, 3, true);
            }
            if (route.ForwardKw > 0) Arrow(a, b);
            if (route.ReverseKw > 0) Arrow(b, a);
        }
        foreach (var (hex, site) in network.Sites.OrderBy(p => p.Key == focus))
        {
            var at = points[hex];
            if (hex == focus) map.DrawCircle(at, 14, Colors.White);
            map.DrawCircle(at, 12, site.Isolated ? amber : new Color("89baf2"));
            map.DrawCircle(at, 10, new Color("102333"));
            map.DrawString(font, at + new Vector2(-14, 4), labels[hex].ToString(), HorizontalAlignment.Center, 28, 12, Colors.White);
            var symbols = (site.Installations.Any(b => b.RatedKw < 0) ? "G " : "") +
                (site.Installations.Any(b => b.RatedKw > 0) ? "L " : "") + (site.Battery != null ? "B" : "");
            map.DrawString(font, at + new Vector2(-30, -17), symbols, HorizontalAlignment.Center, 60, 12,
                site.DemandKw > site.ServedKw ? red : Colors.White);
        }
        map.DrawString(font, new(10, map.Size.Y - 7),
            "G  source     L  load     B  battery      Amber  isolated     Red  deficit / overload     Dashed  offline", fontSize: 13);
    }

    private static void DrawPowerHistory(Control chart, List<PowerSample> history)
    {
        var font = ThemeDB.FallbackFont;
        chart.DrawRect(new Rect2(Vector2.Zero, chart.Size), new Color("101e2b"));
        var start = history[0].Start;
        var hours = history[^1].End - start;
        var peak = history.Max(h => Math.Max(h.GenerationKw, h.DemandKw));
        var stored = history.Max(h => h.StoredKwh);
        void Plot(Func<PowerSample, double> read, double maximum, float bottom, Color color)
        {
            var points = new Vector2[history.Count + 1];
            float Y(PowerSample h) => bottom - 43 * (float)(read(h) / Math.Max(.001, maximum));
            points[0] = new(12, Y(history[0]));
            for (int i = 0; i < history.Count; i++)
                points[i + 1] = new(12 + (chart.Size.X - 24) * (float)((history[i].End - start) / hours), Y(history[i]));
            chart.DrawPolyline(points, color, 1.8f, true);
        }
        var green = new Color("57dac1");
        var amber = new Color("ffbe62");
        var blue = new Color("89baf2");
        chart.DrawString(font, new(12, 17), $"Last {hours:N1} h   /   0–{peak:N1} kW", fontSize: 13);
        chart.DrawString(font, new(240, 17), "Output", fontSize: 13, modulate: green);
        chart.DrawString(font, new(330, 17), "Demand", fontSize: 13, modulate: amber);
        chart.DrawString(font, new(420, 17), "Served", fontSize: 13);
        chart.DrawString(font, new(12, 92), $"Stored energy   /   0–{stored:N1} kWh", fontSize: 13, modulate: blue);
        Plot(h => h.GenerationKw, peak, 68, green);
        Plot(h => h.DemandKw, peak, 68, amber);
        Plot(h => h.ServedKw, peak, 68, Colors.White);
        Plot(h => h.StoredKwh, stored, 144, blue);
    }

    // The smoke uses a fresh unsaved slot with one completed warehouse.
    private static void PreparePowerSmoke(AgencyBodyState body)
    {
        var home = body.Depot.Hex;
        var remote = (ulong)HexGrid.Neighbors(new H3.H3Index(home)).First();
        body.Outposts[remote] = new Inventory { Hex = remote };
        body.Grid.Batteries.Remove(home);
        body.Grid.Batteries[remote] = new Battery { CapacityKwh = 100, EnergyKwh = 50, MaxKw = 10 };
        if (!body.Grid.Connect(remote, home, .1)) throw new InvalidOperationException("Missing smoke line.");
    }
}

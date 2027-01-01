using Godot;
using Sim.Campaign;
using Sim.Hex;

public partial class Main
{
    private void BuildTraffic(VBoxContainer page, Action close,
        Func<Container, string, Func<bool>, Button> action, Func<string> item, SpinBox quantity, ulong here,
        bool smoke)
    {
        var body = _agency!.Body(_world.BodyKey);
        var filters = new HBoxContainer();
        page.AddChild(filters);
        OptionButton Picker(string title, IEnumerable<string> values)
        {
            var picker = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            filters.AddChild(picker);
            picker.AddItem(title);
            foreach (var value in values) picker.AddItem(value);
            return picker;
        }
        var snapshot = _campaign.SurfaceTraffic();
        var districts = _campaign.Jurisdiction().Values.Select(o => o.HeadquartersId).Distinct().Order().ToArray();
        var resource = Picker("All cargo", Sim.Campaign.Resources.Catalogue.Keys.Append("equipment").Order());
        var district = Picker("All districts", districts.Select(d => $"SOM {d.ToString("N")[..8]}"));
        var status = Picker("All states", Enum.GetNames<TrafficStatus>());
        var split = new HBoxContainer();
        page.AddChild(split);
        var list = new ItemList { CustomMinimumSize = new(315, 180), AllowReselect = true };
        var map = new Control { CustomMinimumSize = new(350, 180), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        split.AddChild(list);
        split.AddChild(map);
        var detail = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        page.AddChild(detail);
        var controls = new HBoxContainer();
        page.AddChild(controls);
        var locate = new Button { Text = "Open site" };
        controls.AddChild(locate);
        TrafficEntry[] rows = [];
        TrafficEntry? selection = null;
        ulong[] track = [];
        var priority = action(controls, "Cycle priority", () => selection is { } row &&
            (row.Shipment is { } id ? _campaign.SetSurfacePriority(id, (row.Priority + 1) % 5)
                : row.Policy != null && _campaign.ChangeSupplyTarget(row.Policy, (row.Priority + 1) % 5)));
        var cancel = action(controls, "Cancel pickup", () => selection is { } row &&
            (row.Shipment is { } id ? _campaign.CancelSurface(id)
                : row.Policy != null && _campaign.ChangeSupplyTarget(row.Policy, null)));
        var destinations = body.Outposts.Keys.Append(body.Depot.Hex).Append(here)
            .Where(h => h != 0).Distinct().OrderByDescending(h => h == here).ThenBy(h => h).ToArray();
        var send = new HBoxContainer();
        page.AddChild(send);
        var to = new OptionButton();
        send.AddChild(to);
        foreach (var destination in destinations) to.AddItem($"To {destination}");
        action(send, "Dispatch selected vehicle · use quantity below", () =>
        {
            var hex = destinations[to.Selected];
            return selection?.Vehicle is { } vehicle && _campaign.Ship(vehicle,
                _world.Geography.Resolve(new H3.H3Index(hex)).Region, hex, item(), quantity.Value).Success;
        });
        locate.Pressed += () =>
        {
            if (selection == null) return;
            var target = _world.Geography.Resolve(new H3.H3Index(selection.Focus));
            close();
            ShowRegion(target.Region);
            ShowSite(target.Ordinal);
        };
        var fleet = _campaign.Rovers.ToDictionary(r => r.Id);
        string Name(TrafficEntry row) => row.Vehicle != null ? fleet[row.Vehicle].Name
            : row.Policy != null ? "SOM" : "Port";
        void Select(int index)
        {
            selection = index < 0 ? null : rows[index];
            track = selection?.Vehicle is { } carrier && _campaign.RouteForRover(carrier) is { LegCount: > 0 } plan
                ? plan.Legs.Select(l => l.ToHex).Prepend(plan.StartHex).ToArray() : [];
            map.QueueRedraw();
            controls.Visible = selection != null;
            send.Visible = selection?.Status == TrafficStatus.Idle;
            if (selection is not { } row)
            {
                detail.Text = "No matching orders or vehicles. Use Dispatch for new routes and SOM targets.";
                return;
            }
            list.Select(index);
            var eta = row.Hours is { } hours ? $"{hours:N2} h" : "pending";
            var vehicle = row.Vehicle is { } v ? $"{Name(row)} · {v[..Math.Min(8, v.Length)]} · health {fleet[v].Health:N0}%" : Name(row);
            var route = string.Join(" → ", row.Stops);
            detail.Text = $"{vehicle}   /   {row.Cargo}   /   {row.Status}\n{route}\n" +
                $"{row.Next} · {row.Focus}   /   next step ETA {eta}";
            locate.Text = row.Status == TrafficStatus.Delayed ? "Open blockage" : "Open site";
            priority.Visible = row.Shipment != null || row.Policy != null && row.CanCancel;
            priority.Text = $"P{row.Priority} · cycle priority";
            cancel.Visible = row.CanCancel;
            cancel.Text = row.Policy != null ? "Remove SOM target" : "Cancel pickup";
        }
        void Refresh()
        {
            var cargo = resource.Selected > 0 ? resource.GetItemText(resource.Selected) : null;
            Guid? owner = district.Selected > 0 ? districts[district.Selected - 1] : null;
            TrafficStatus? state = status.Selected > 0 ? (TrafficStatus)(status.Selected - 1) : null;
            rows = snapshot.Where(r => r.Matches(cargo, owner, state)).ToArray();
            list.Clear();
            foreach (var r in rows)
            {
                var tag = r.Shipment is { } id ? id.ToString("N")[..8] : Name(r);
                var index = list.AddItem($"{r.Status} · {tag} · {r.Cargo}");
                list.SetItemTooltip(index, $"{Name(r)} · {r.Next} · {r.Focus}");
            }
            Select(rows.Length == 0 ? -1 : 0);
        }
        map.Draw += () => DrawFlows(map, rows, selection, track);
        list.ItemSelected += index => Select((int)index);
        foreach (var filter in new[] { resource, district, status }) filter.ItemSelected += _ => Refresh();
        Refresh();
        if (!smoke) return;
        status.Select((int)TrafficStatus.Delayed + 1);
        Refresh();
        if (selection is not { Shipment: { } delayed, Status: TrafficStatus.Delayed } blocked)
            throw new InvalidOperationException("Missing delayed delivery.");
        body.At(blocked.Focus)!.Accessible = true;
        _simulation.Advance(1);
        snapshot = _campaign.SurfaceTraffic();
        Refresh();
        if (rows.Length != 0 || body.Surface.Any(s => s.Id == delayed) || body.At(blocked.Focus)!.Available("metals") != 5)
            throw new InvalidOperationException("Delivery failed to resume.");
        status.Select(0);
        Refresh();
        GD.Print("logistics: delayed delivery resumed");
    }

    private static void DrawFlows(Control map, TrafficEntry[] rows, TrafficEntry? selected, ulong[] track)
    {
        map.DrawRect(new Rect2(Vector2.Zero, map.Size), new Color("101e2b"));
        if (selected == null) return;
        var font = ThemeDB.FallbackFont;
        var (lat, lon) = HexGrid.ToLatLon(new H3.H3Index(selected.Focus));
        var points = rows.SelectMany(r => r.Stops).Concat(track).Distinct().ToDictionary(h => h, h =>
        {
            var (y, x) = HexGrid.ToLatLon(new H3.H3Index(h));
            return new Vector2((float)(Math.IEEERemainder(x - lon, 360) * Math.Cos(lat * Math.PI / 180)), (float)(lat - y));
        });
        var bounds = points.Values.Aggregate(new Rect2(Vector2.Zero, Vector2.Zero), (rect, point) => rect.Expand(point));
        var scale = Math.Min((map.Size.X - 52) / Math.Max(.0001f, bounds.Size.X),
            (map.Size.Y - 62) / Math.Max(.0001f, bounds.Size.Y));
        Vector2 At(ulong h) => (points[h] - bounds.GetCenter()) * scale + map.Size / 2;
        foreach (var row in rows.OrderBy(r => r == selected))
        {
            bool active = row == selected;
            var color = active ? new Color("5adac6") : new Color("526d83");
            for (int i = 1; i < row.Stops.Length; i++)
            {
                if (active && track.Length > 1 && i == row.Leg + 1
                    && track[0] == row.Stops[i - 1] && track[^1] == row.Stops[i]) continue;
                var a = At(row.Stops[i - 1]);
                var b = At(row.Stops[i]);
                var line = active && i == row.Leg + 1 ? new Color("ffbf64") : color;
                map.DrawLine(a, b, line, active ? 2.5f : 1, true);
                var arrow = a.Lerp(b, .6f);
                var direction = a.DirectionTo(b);
                foreach (var sign in new[] { -1, 1 })
                    map.DrawLine(arrow, arrow - direction.Rotated(sign * .55f) * 7, line, 2, true);
            }
            if (active && track.Length > 1)
            {
                var amber = new Color("ffbf64");
                var path = track.Select(At).ToArray();
                map.DrawPolyline(path, amber, 2.5f, true);
                int mid = path.Length / 2;
                var tip = path[mid - 1].Lerp(path[mid], .6f);
                var dir = path[mid - 1].DirectionTo(path[mid]);
                foreach (var sign in new[] { -1, 1 })
                    map.DrawLine(tip, tip - dir.Rotated(sign * .55f) * 7, amber, 2, true);
            }
            for (int i = 0; i < row.Stops.Length; i++)
            {
                var at = At(row.Stops[i]);
                bool port = i > 0 && i < row.Stops.Length - 1;
                if (port) map.DrawRect(new Rect2(at - Vector2.One * 5, Vector2.One * 10), color);
                else map.DrawCircle(at, active ? 5 : 3, color);
                if (active) map.DrawString(font, at + new Vector2(-24, -9), port ? $"Port {i}" : $"{i + 1}",
                    HorizontalAlignment.Center, 48, 12, Colors.White);
            }
        }
        map.DrawString(font, new(10, map.Size.Y - 8), "N ↑    Amber  current leg     ■  transfer", fontSize: 12);
    }

    private bool PrepareTrafficSmoke()
    {
        if (_mode != Mode.Site || _agency == null || !HasArgument("--fresh") || !HasArgument("--nosave")
            || !_frameBudgetEnabled || !_campaign.FoundDepot(_regionView.Tile, _siteParentOrdinal)) return false;
        var body = _agency.Body(_world.BodyKey);
        var rover = new RoverState { DefId = RoverCatalogue.Mk1Id, LocationHex = body.Depot.Hex,
            LocationRegion = _regionView.Tile.Entry.Index };
        _campaign.Meta.Rovers.Add(rover);
        foreach (var cell in HexGrid.Neighbors(new H3.H3Index(body.Depot.Hex)))
        {
            var hex = (ulong)cell;
            if (!_campaign.Ship(rover.Id, _world.Geography.Resolve(cell).Region, hex, "metals", 5).Success) continue;
            body.At(hex)!.Accessible = false;
            _simulation.Advance(rover.ArrivalGameHour!.Value - _agency.GameTimeHours + 1);
            return true;
        }
        return false;
    }
}

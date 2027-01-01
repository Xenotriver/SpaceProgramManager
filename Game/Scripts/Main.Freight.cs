using Godot;
using Sim.Campaign;

public partial class Main
{
    private static string CargoList(Shipment s) => string.Join(", ", s.Manifest.Select(p =>
        $"{p.Key} {Sim.Campaign.Resources.Catalogue[p.Key].Format(p.Value)}"));

    private string? CargoRisk(Shipment s)
    {
        if (s.Stage == ShipmentStage.Delivered || _agency is not { } a) return null;
        if (!_states.TryGetValue(s.Destination, out var state)) return null;
        var body = a.Body(s.Destination);
        foreach (var d in body.Demands.Where(d => d.Hex == s.Hex && s.Manifest.ContainsKey(d.Resource)))
        {
            var f = state.Forecast(d);
            var threshold = Math.Max(d.SafetyStock, d.Minimum) + d.Construction;
            var until = Math.Max(0, s.Arrival - a.GameTimeHours);
            if (f.Free - f.PerHour * until < threshold || s.Arrival > d.DeadlineHour)
                return $"{d.Resource} shortage risk · {f.Free:N1} free · {f.PerHour:N2}/h";
        }
        return null;
    }

    private ShellOverlay.CargoRoute[] CargoRoutes()
    {
        if (_agency is not { } a) return [];
        return a.Shipments.Concat(a.Delivered.AsEnumerable().Reverse()).Where(s => s.Terminal == null).Select(s =>
        {
            var status = s.Flight?.Phase.ToString() ?? $"Contract · {s.Stage}";
            var risk = s.Flight?.Delay ?? CargoRisk(s);
            var eta = s.Flight?.Phase == CargoPhase.Orbit ? "Holding" : $"ETA {a.EpochUtc.AddHours(s.Arrival):dd MMM yyyy HH:mm}";
            return new ShellOverlay.CargoRoute(s.Id, s.Source, s.Destination,
                $"{status}    {risk}", $"{a.EpochUtc.AddHours(s.Departure):dd MMM yyyy HH:mm}    {eta}    {s.Cost:N0} cr    {CargoList(s)}",
                risk != null || s.Stage == ShipmentStage.AwaitingStorage, s.Stage == ShipmentStage.Delivered);
        }).ToArray();
    }

    private void OpenCargo(Guid id)
    {
        if (_agency is not { } a || (a.Shipments.Find(s => s.Id == id) ?? a.Delivered.Find(s => s.Id == id)) is not { } s)
            return;
        var body = a.Body(s.Destination);
        var flight = s.Flight;
        var popup = new Window
        {
            Title = $"Flight Control   /   Cargo {id.ToString("N")[..8]}",
            Size = new Vector2I(740, 530), Exclusive = true, Transient = true
        };
        AddChild(popup);
        var scroll = new ScrollContainer();
        popup.AddChild(scroll);
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        scroll.OffsetLeft = scroll.OffsetTop = 16;
        scroll.OffsetRight = scroll.OffsetBottom = -16;
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(list);
        void Note(string line) => list.AddChild(new Label { Text = line, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        void Close()
        {
            popup.Hide();
            popup.QueueFree();
            _shell.RefreshFreight(id);
        }
        popup.CloseRequested += Close;
        popup.WindowInput += e =>
        {
            if (e is InputEventKey { Keycode: Key.Escape, Pressed: true }) Close();
        };
        void Action(string label, Func<bool> execute)
        {
            var button = new Button { Text = label };
            list.AddChild(button);
            button.Pressed += () =>
            {
                if (!execute()) { button.Text = "Unavailable. Check current conditions."; return; }
                var saved = _campaignService.Store == null || _campaignService.SaveSimulation();
                Close();
                _shell.PushToast(saved ? "Flight updated" : "Flight updated. Save failed.");
            };
        }
        Note($"{s.Source.ToUpperInvariant()}   {s.Origin}   →   {s.Destination.ToUpperInvariant()}   {s.Hex}");
        Note($"Window {a.EpochUtc.AddHours(s.Departure):dd MMM yyyy HH:mm} UTC   ·   " +
             (flight?.Phase == CargoPhase.Orbit ? "In orbit · awaiting instructions" : $"Arrival {a.EpochUtc.AddHours(s.Arrival):dd MMM yyyy HH:mm} UTC"));
        Note($"{s.Cost:N0} credits   ·   {s.DeltaV:F1} km/s   ·   {CargoList(s)}");
        if (flight != null)
        {
            var launcher = a.Body(s.Source).Launchers.Single(l => l.Id == flight.LauncherId);
            Note($"{launcher.Name}   ·   {launcher.Stages.Count} stages   ·   {flight.Phase}   ·   {flight.WorkHours:N2} h ground work   ·   {flight.MissedWindows} missed windows");
            Note($"Original target {flight.OriginalTarget}   ·   {flight.ReserveMps:N0} m/s reserve");
            if (flight.Delay != null) Note(flight.Delay);
            if (body.Losses.TryGetValue(id, out var lost))
                Note("Emergency losses   ·   " + string.Join(", ", lost.Select(p => $"{p.Key} {p.Value:N2}")));
        }
        else Note($"Contract   ·   {s.Stage}");
        if (CargoRisk(s) is { } warning) Note(warning);
        if (s.CanCancel) Action("Cancel and refund", () => a.CancelShipment(id));
        if (flight != null && s.Stage == ShipmentStage.Scheduled)
        {
            if (flight.Automatic) Action("Take manual control", () => a.AssumeFlightControl(id));
            Action("Move to next window", () => a.RebookFlight(id));
        }
        if (flight?.Phase == CargoPhase.Flying && a.GameTimeHours >= s.Arrival - 1)
            Action("Abort approach and hold in orbit", () => a.AbortApproach(id));
        if (flight?.Phase == CargoPhase.Orbit)
        {
            foreach (var site in body.Outposts.Keys.Prepend(body.Depot.Hex).Where(h => h != 0))
            {
                var q = a.QuoteDiversion(id, site);
                if (q.Blocked != null) Note($"{site}   ·   {q.Blocked}");
                else Action($"{(site == s.Hex ? "Retry landing" : "Confirm diversion")}   {site}   ·   {q.Cost:N0} cr   ·   {q.DeltaVMps:N1} m/s   ·   {q.Hours:N1} h",
                    () => a.DivertFlight(id, site));
            }
            Action("Emergency landing here · accept irreversible cargo losses", () => a.EmergencyLanding(id));
        }
        Note("LOGISTICS   /   RECEIVING SITE");
        if (body.At(s.Hex) is { } depot)
            Note($"{(depot.Accessible ? "Online" : "Offline")}   ·   {depot.Occupied:N1} L used   ·   {depot.Reserved:N1} L reserved   ·   {depot.MaxLitres * depot.CapacityFraction:N1} L usable");
        foreach (var d in body.Demands.Where(d => d.Hex == s.Hex && s.Manifest.ContainsKey(d.Resource)))
        {
            var f = _states[s.Destination].Forecast(d);
            Note($"SOM   ·   {d.Resource}   ·   target {d.Target:N1}   ·   incoming {f.Incoming:N1}   ·   needed {f.Needed:N1}");
        }
        foreach (var p in a.FreightProfiles.Where(p => p.Destination == s.Destination && p.Hex == s.Hex
                     && p.Source == s.Source && s.Manifest.ContainsKey(p.Resource)))
        {
            Note($"SOM   ·   {p.Resource}   ·   {p.MinimumFill:P0} of {p.Quantity}   ·   {p.MaximumCost:N0} cr   ·   {p.Review}");
            if (_states[s.Destination].CanEditSupply(s.Hex))
                Action($"Revoke SOM authorization for {p.Resource}", () => a.FreightProfiles.Remove(p));
        }
        var control = new Button { Text = "Flight Control" };
        list.AddChild(control);
        control.Pressed += () => { Close(); _shell.OpenMissionControl(); };
        if (_mode == Mode.Site && _world.BodyKey == s.Destination && (ulong)_regionView.Tile.Cells[_siteParentOrdinal] == s.Hex)
        {
            var logistics = new Button { Text = "Open Logistics and SOM policies" };
            list.AddChild(logistics);
            logistics.Pressed += () => { Close(); _shell.Close(); OpenSupply(freightFocus: true); };
        }
        if (DisplayServer.GetName() == "headless") popup.Show();
        else popup.PopupCentered();
    }

    private bool CheckFreightMap()
    {
        if (!_frameBudgetEnabled || !HasArgument("--nosave") || !HasArgument("--fresh") || _agency is not { } a
            || !a.Bodies.ContainsKey("moon") || !a.Bodies.ContainsKey("earth")) return false;
        foreach (var key in new[] { "earth", "moon" })
        {
            var store = a.Body(key).Depot;
            store.Hex = (ulong)Sim.Hex.HexGrid.FromLatLon(0, 0, a.Fingerprints[key].FineResolution);
            store.Stock["ore"] = 20;
        }
        if (!a.ScheduleCargo("earth", "moon", a.Body("moon").Depot.Hex, new() { ["ore"] = 10 })
            || !a.ScheduleCargo("moon", "earth", a.Body("earth").Depot.Hex, new() { ["ore"] = 10 })) return false;
        var s = a.Shipments[0];
        var before = (a.GameTimeHours, a.Credits, s.Stage, s.Departure, s.Arrival);
        _shell.ToggleSystemMap();
        _shell.ToggleSystemMap();
        _shell.ToggleSystemMap();
        _shell.RefreshFreight(s.Id);
        OpenCargo(s.Id);
        return CargoRoutes().Length == 2 && before == (a.GameTimeHours, a.Credits, s.Stage, s.Departure, s.Arrival);
    }
}

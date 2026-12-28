using Godot;
using Sim.Campaign;

public partial class Main
{
    private void OpenSupply()
    {
        if (_agency is not { } agency || _mode != Mode.Site)
        {
            _shell.PushToast("Open a site to manage supply with F4.");
            return;
        }
        var tile = _regionView.Tile;
        var hex = (ulong)tile.Cells[_siteParentOrdinal];
        var region = tile.Entry.Index;
        var key = _world.BodyKey;
        var body = agency.Body(key);
        var store = body.At(hex);
        var speed = _clock.Speed;
        ApplyTimeSpeed(0);
        SyncAgencyFromActiveBody(_campaign.Meta);
        var window = new Window
        {
            Title = $"Supply  /  {key.ToUpperInvariant()}  /  {hex}",
            Size = new Vector2I(820, 570), Exclusive = true, Transient = true
        };
        AddChild(window);
        var frame = new MarginContainer();
        window.AddChild(frame);
        frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        foreach (var edge in new[] { "top", "bottom", "left", "right" })
            frame.AddThemeConstantOverride("margin_" + edge, 18);
        var layout = new VBoxContainer();
        frame.AddChild(layout);
        var summary = new Label { Text = $"AGENCY   {agency.Credits:N0} credits      /      {agency.CurrentDateUtc:dd MMM yyyy, HH:mm} UTC" };
        layout.AddChild(summary);
        var tabs = new TabContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        layout.AddChild(tabs);
        VBoxContainer Page(string name)
        {
            var scroll = new ScrollContainer { Name = name };
            tabs.AddChild(scroll);
            var page = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            scroll.AddChild(page);
            return page;
        }
        void Note(Container page, string text) => page.AddChild(new Label
            { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        var row = new HBoxContainer();
        layout.AddChild(row);
        var resource = new OptionButton();
        foreach (var id in Sim.Campaign.Resources.Catalogue.Keys.Order()) resource.AddItem(id);
        resource.Select(Enumerable.Range(0, resource.ItemCount).First(i => resource.GetItemText(i) == "metals"));
        var amount = new SpinBox { MinValue = 1, MaxValue = 50000, Value = 50 };
        row.AddChild(new Label { Text = "Resource" });
        row.AddChild(resource);
        row.AddChild(new Label { Text = "Quantity" });
        row.AddChild(amount);
        string Item() => resource.GetItemText(resource.Selected);
        // Upgraded docks and compressed gases can exceed the old input ceiling.
        void UpdateAmountLimit()
        {
            if (key != "earth") return;
            var largest = Enum.GetValues<Terminal>().Max(t => agency.QuotePurchase(hex, t, Item(), 1).BatchLimit);
            amount.MaxValue = Math.Max(50000, largest);
        }
        resource.ItemSelected += _ => UpdateAmountLimit();
        UpdateAmountLimit();
        var saving = _campaignService.Store != null;
        var message = new Label { Text = saving
            ? "Changes are saved on success. Close this window to resume."
            : "Saving is disabled for this run. Close this window to resume." };
        layout.AddChild(message);
        void Close()
        {
            window.Hide();
            window.QueueFree();
            ApplyTimeSpeed(speed);
        }
        window.CloseRequested += Close;
        window.WindowInput += e =>
        {
            if (e is InputEventKey { Keycode: Key.Escape, Pressed: true }) Close();
        };
        Button ActionButton(Container page, string title, Func<bool> execute)
        {
            var button = new Button { Text = title };
            page.AddChild(button);
            button.Pressed += () =>
            {
                if (!execute())
                {
                    message.Text = "Blocked. Check local stock, storage, route, power and credits.";
                    return;
                }
                _campaign.Meta.Credits = agency.Credits;
                var saved = !saving || _campaignService.SaveSimulation();
                Close();
                _shell.PushToast(saved ? "Supply updated" : "Supply changed. Save failed.");
            };
            return button;
        }

        SpinBox Number(Container page, string caption, double value, double maximum, double minimum = 0)
        {
            var fields = new HBoxContainer();
            page.AddChild(fields);
            fields.AddChild(new Label { Text = caption, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            var box = new SpinBox { MinValue = minimum, MaxValue = maximum, Value = value, CustomMinimumSize = new Vector2(150, 0) };
            fields.AddChild(box);
            return box;
        }

        var inventory = Page("Inventory");
        if (store != null)
        {
            Note(inventory, $"Site storage    {store.Occupied:N1} L occupied  /  {store.Reserved:N1} L reserved  /  {store.MaxLitres:N0} L total");
            foreach (var (id, value) in store.Stock.OrderBy(p => p.Key))
            {
                var def = Sim.Campaign.Resources.Catalogue[id];
                Note(inventory, $"{id}    {def.Format(value)}    ·    available {def.Format(store.Available(id))}    ·    district {def.Format(_campaign.DistrictQuantity(region, id))}    ·    planet {def.Format(body.Total(id))}");
            }
        }
        else if (_campaign.CanFoundDepot(tile, _siteParentOrdinal))
        {
            Note(inventory, "Check Terminals before founding. Outside rail coverage your first depot gets one paid rail delivery.");
            ActionButton(inventory, "Found the agency depot here", () => _campaign.FoundDepot(tile, _siteParentOrdinal));
        }
        else Note(inventory, "No local depot. Deliver surface cargo or send a module from another body.");

        foreach (var (id, warehouse) in body.Warehouses.Where(p => p.Value.Hex == hex))
        {
            Note(inventory, $"{warehouse.Storage}    {warehouse.Occupied:N1} L / {warehouse.MaxLitres * warehouse.CapacityFraction:N1} L    {(warehouse.Accessible ? "Online" : "Inaccessible")}");
            foreach (var (name, value) in warehouse.Stock) Note(inventory, $"{name}    {value:N2}");
            ActionButton(inventory, "Put away selected quantity", () => body.Transfer(id, Item(), amount.Value, true));
            ActionButton(inventory, "Return to depot", () => body.Transfer(id, Item(), amount.Value, false));
        }
        var technician = body.Technicians.GetValueOrDefault(hex);
        if (technician != null)
            Note(inventory, $"Technician {technician.Id.ToString("N")[..8]} · {technician.HoursWorked:N2} h worked");
        if (store != null && body.Recovery.Any(j => j.Hex == hex && j.RemainingHours > 0)
            && !body.SuspendedCrews.Contains(hex))
            ActionButton(inventory, "Stand down recovery technician", () => body.AssignRecovery(hex, null));
        foreach (var job in body.Recovery.Where(j => j.Hex == hex))
        {
            var contents = string.Join(", ", job.Materials.Where(p => p.Value > 0)
                .Select(p => $"{Sim.Campaign.Resources.Catalogue[p.Key].Format(p.Value)} {p.Key}"));
            var status = job.RemainingHours == 0 ? "Awaiting local storage"
                : technician?.Assignment == job.Lot ? "Assigned" : "Waiting for technician";
            Note(inventory, $"{job.Kind} · {status} · {job.RemainingHours:N2} h left · {contents}");
            if (job.RemainingHours > 0 && technician?.Assignment != job.Lot)
                ActionButton(inventory, "Assign technician here", () => body.AssignRecovery(hex, job.Lot));
        }
        if (key == "earth")
        {
            var terminals = Page("Terminals");
            Note(terminals, "Civilian service covers the city and adjacent land. Search by city with / on the globe.");
            Note(terminals, "One order must fit a single store. Agency upgrades include 720 h of service. Renewal costs 5,000 cr.");
            foreach (var terminal in Enum.GetValues<Terminal>())
            {
                terminals.AddChild(new HSeparator());
                var facility = agency.Terminals.Find(t => t.Hex == hex && t.Kind == terminal);
                var level = facility?.Level ?? 0;
                var capacity = agency.Throughput(hex, terminal);
                var (hours, kg, litres, rate) = capacity;
                var offer = agency.QuotePurchase(hex, terminal, Item(), amount.Value);
                var provider = offer.Access switch
                {
                    TerminalAccess.Agency => $"Agency L{level}   ·   service until {agency.EpochUtc.AddHours(facility!.ServicedUntil):dd MMM yyyy HH:mm}",
                    TerminalAccess.Civilian => $"Civilian   ·   {offer.City!.Name}, {offer.City.Country}",
                    TerminalAccess.Founding => "One-time founding delivery   ·   build a terminal for repeat orders",
                    _ => "Unavailable"
                };
                var heading = new Label { Text = $"{terminal.ToString().ToUpperInvariant()}     {provider}" };
                heading.AddThemeColorOverride("font_color", new Color("9cd7f7"));
                terminals.AddChild(heading);
                if (offer.Access != TerminalAccess.Unavailable)
                {
                    Note(terminals, $"Every {hours:N1} h   ·   {kg:N0} kg / {litres:N0} L   ·   {offer.Fee:N0} cr access + 10 cr/unit + {rate:0.##} cr/kg");
                    var load = new Label();
                    terminals.AddChild(load);
                    var handling = new Label();
                    terminals.AddChild(handling);
                    var order = ActionButton(terminals, "", () => agency.Purchase(hex, terminal, Item(), amount.Value));
                    void RefreshQuote()
                    {
                        var quote = agency.QuotePurchase(hex, terminal, Item(), amount.Value);
                        var def = Sim.Campaign.Resources.Catalogue[Item()];
                        load.Text = $"Load   {amount.Value * def.Kg:N2} kg / {amount.Value * def.Litres:N2} L" +
                            $"   ·   Fits per order   {quote.BatchLimit:N0} {def.Unit} before budget";
                        const double step = Sim.Time.SimulationClock.FixedStepHours;
                        var minutes = 60 * step * Math.Ceiling(amount.Value / capacity.UnitsPerHour(def) / step);
                        handling.Text = $"Unload   {capacity.KgPerHour:N0} kg/h   ·   {capacity.LitresPerHour:N0} L/h" +
                            (quote.Allowed ? $"   ·   {minutes:N0} min for this load if clear" : "");
                        order.Disabled = !quote.Allowed;
                        order.Text = quote.Blocked ??
                            $"Order by {terminal}   ·   {quote.Price:N2} cr   ·   due {agency.EpochUtc.AddHours(quote.Arrival):dd MMM yyyy HH:mm}";
                    }
                    resource.ItemSelected += _ => RefreshQuote();
                    amount.ValueChanged += _ => RefreshQuote();
                    RefreshQuote();
                }
                else Note(terminals, offer.Blocked!);
                if (store == null || !agency.TerminalAllowed(hex, terminal)) continue;
                if (agency.TerminalUpgrade(hex, terminal) is { } upgrade)
                    ActionButton(terminals, $"Build {terminal} level {upgrade.Level} · {upgrade.Credits:N0} cr + {upgrade.Metals} kg metals",
                        () => agency.UpgradeTerminal(hex, terminal)).Disabled = !upgrade.Affordable;
                if (facility != null && facility.ServicedUntil <= agency.GameTimeHours)
                    ActionButton(terminals, $"Service {terminal} · 5,000 credits", () => agency.ServiceTerminal(hex, terminal));
            }

            var market = agency.Shipments.Where(s => s.Terminal != null).ToList();
            var queue = Page($"Queue ({market.Count})");
            Note(queue, market.Count == 0 ? "No incoming Earth orders. Book a delivery in Terminals."
                : "Earth deliveries   ·   one dock per site and service   ·   refunds available until buffer admission");
            foreach (var lane in market.GroupBy(s => (s.Hex, Kind: s.Terminal!.Value))
                         .OrderByDescending(group => group.Key.Hex == hex))
            {
                var (site, kind) = lane.Key;
                var location = site == hex ? "This site" : $"H3 {site}";
                queue.AddChild(new HSeparator());
                var title = new Label { Text = $"{kind.ToString().ToUpperInvariant()}     {location}    ·    {lane.Count()} in queue" };
                title.AddThemeColorOverride("font_color", new Color("9cd7f7"));
                queue.AddChild(title);
                var position = 0;
                foreach (var shipment in lane)
                {
                    var h = shipment.Handling!;
                    var (item, total) = shipment.Manifest.Single();
                    var def = Sim.Campaign.Resources.Catalogue[item];
                    var state = shipment.Stage switch
                    {
                        ShipmentStage.AwaitingStorage => body.At(site)?.Accessible == false
                            ? "Storage offline" : "Free storage space to continue",
                        ShipmentStage.AwaitingService => "Service required in Terminals",
                        ShipmentStage.WaitingForBuffer => "Waiting for dock",
                        ShipmentStage.Unloading => "Unloading",
                        _ => "Scheduled"
                    };
                    var status = h.Paused ? "Paused" : state;
                    Note(queue, $"{++position}.   {item}   ·   {def.Format(total)}   ·   {h.Access}   ·   {status}");
                    Note(queue, $"Due {agency.EpochUtc.AddHours(shipment.Arrival):dd MMM yyyy HH:mm}   ·   paid {shipment.Cost:N2} cr");
                    if (h.Buffer is { } buffer)
                    {
                        var remaining = buffer.Stock[item];
                        var progress = new ProgressBar { MaxValue = total, Step = 0, Value = total - remaining };
                        progress.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = new Color("246480") });
                        queue.AddChild(progress);
                        Note(queue, $"Received {def.Format(total - remaining)}   ·   in buffer {def.Format(remaining)}   ·   {Inventory.Mass(buffer.Stock):N1} kg / {buffer.Occupied:N1} L");
                    }
                    var controls = new HBoxContainer();
                    queue.AddChild(controls);
                    ActionButton(controls, h.Paused ? "Resume" : "Pause",
                        () => agency.SetShipmentPaused(shipment.Id, !h.Paused));
                    if (shipment.CanCancel)
                        ActionButton(controls, "Cancel and refund", () => agency.CancelShipment(shipment.Id));
                }
            }
            foreach (var shipment in agency.Delivered.Where(s => s.Terminal != null && s.Hex == hex)
                         .Reverse().Take(8))
            {
                var (item, total) = shipment.Manifest.Single();
                Note(queue, $"Received here   ·   {shipment.Terminal}   ·   {item}   ·   {Sim.Campaign.Resources.Catalogue[item].Format(total)}");
            }
        }
        foreach (var unit in body.StoredAt(hex))
            Note(inventory, $"{unit.Kind}   {unit.DesignId}   ·   {unit.Id.ToString("N")[..8]}   ·   {unit.History.Last().Action}");
        var logistics = Page("Logistics");
        foreach (var rover in _campaign.Rovers.Where(r => r.LocationHex != hex && r.Status is RoverStatus.Idle or RoverStatus.Docked))
        {
            if (body.Surface.Any(s => s.RoverId == rover.Id)) continue;
            ActionButton(logistics, $"Deliver here with {rover.Name}", () =>
                _campaign.Ship(rover.Id, region, hex, Item(), amount.Value).Success);
            if (rover.LocationHex is not { } origin) continue;
            foreach (var unit in body.StoredAt(origin))
                ActionButton(logistics, $"{rover.Name} from {origin}   ·   {unit.DesignId}   ·   {unit.Id.ToString("N")[..8]}",
                    () => _campaign.ShipEquipment(rover.Id, region, hex, unit.Id).Success);
        }
        if (store != null)
        {
            Note(logistics, "Set the target using Quantity below. SOM applies the policy when the district is staffed and funded.");
            var threshold = Number(logistics, "Reorder below (% of target)", 50, 100, 1);
            var reserve = Number(logistics, "Protect from export (% of target)", 25, 100);
            var priority = Number(logistics, "Priority (0 is highest)", 2, 4);
            var buying = new CheckBox { Text = "Allow automatic rail purchases", Visible = key == "earth" };
            logistics.AddChild(buying);
            ActionButton(logistics, "Set SOM target", () =>
            {
                body.Demands.RemoveAll(d => d.Hex == hex && d.Resource == Item());
                body.Demands.Add(new(hex, Item(), amount.Value * threshold.Value / 100, amount.Value, amount.Value,
                    amount.Value * reserve.Value / 100, (int)priority.Value, key == "earth" && buying.ButtonPressed));
                return true;
            });
            foreach (var d in body.Demands.Where(d => d.Hex == hex))
            {
                Note(logistics, $"P{d.Priority} · {d.Resource} · reorder below {d.Minimum:N1} · reserve {d.SafetyStock:N1} · purchases {(d.AllowPurchases ? "on" : "off")}");
                ActionButton(logistics, $"Remove target   {d.Resource}  {d.Target}", () => body.Demands.Remove(d));
            }
        }
        foreach (var s in body.Surface)
            Note(logistics, $"Surface delivery   {s.Origin} → {s.Hex}   {body.Equipment.Find(u => u.Id == s.EquipmentId)?.DesignId}");

        var freight = Page("Freight");
        Note(freight, "Destination is this site. A first landing consumes one module. Subsequent shipments use local free capacity.");
        var ceiling = Number(freight, "SOM maximum credits per flight", 2000000, 100000000, 1);
        var days = Number(freight, "SOM minimum days between departures", 30, 3650, 1);
        var keep = Number(freight, "SOM safety stock at origin", 0, 50000);
        foreach (var source in agency.Bodies.Keys.Where(k => k != key && agency.Body(k).Depot.Hex != 0))
        {
            if (Sim.Mission.CargoWindow.Find(source, key, agency.CurrentDateUtc) is not { } w) continue;
            Note(freight, $"{source} → {key}    {w.Departure:dd MMM yyyy} – {w.Arrival:dd MMM yyyy}    {w.DeltaV:F1} km/s");
            ActionButton(freight, $"Book from {source}", () =>
            {
                var items = new Dictionary<string, double> { [Item()] = amount.Value };
                if (store == null) items.TryAdd("module", 1);
                return agency.ScheduleCargo(source, key, hex, items);
            });
            if (store != null)
                ActionButton(freight, $"Authorize SOM from {source} for selected cargo", () =>
                {
                    if (agency.FreightProfiles.Any(p => p.Source == source && p.Destination == key && p.Hex == hex && p.Resource == Item())) return false;
                    agency.FreightProfiles.Add(new(source, key, hex, Item(), amount.Value, ceiling.Value, days.Value * 24, keep.Value));
                    return true;
                });
        }
        foreach (var p in agency.FreightProfiles.Where(p => p.Hex == hex && p.Destination == key))
            ActionButton(freight, $"Revoke {p.Source} · {p.Quantity} {p.Resource} · {p.MaximumCost:N0} credits every {p.MinimumInterval / 24} days", () => agency.FreightProfiles.Remove(p));
        foreach (var s in agency.Shipments.Where(s => s.Terminal == null))
        {
            Note(freight, $"{s.Source} → {s.Destination}   {s.Stage}   ETA {agency.EpochUtc.AddHours(s.Arrival):dd MMM yyyy HH:mm}   {s.Cost:N0} credits");
            if (s.CanCancel)
                ActionButton(freight, "Cancel and refund", () => agency.CancelShipment(s.Id));
        }

        foreach (var s in agency.Delivered.Where(s => s.Terminal == null).Reverse().Take(8))
            Note(freight, $"Delivered   {s.Source} → {s.Destination}   {string.Join(", ", s.Manifest.Select(p => $"{p.Value:N1} {p.Key}"))}");
        var energy = Page("Power");
        var industry = Page("Industry");
        var deposit = _campaign.Prospect(hex);
        Note(industry, deposit.Survey switch
        {
            0 => $"Orbital estimate · modeled ore grade {deposit.OreGrade}% · {(deposit.IceKg > 0 ? "possible ice" : "no ice signature")}",
            1 => $"Surface estimate · ore ≈ {Math.Round(deposit.OreKg / 1000):N0} t · ice ≈ {Math.Round(deposit.IceKg / 1000):N0} t",
            _ => $"Modeled reserves · ore {deposit.OreKg:N0} kg · ice {deposit.IceKg:N0} kg · regolith {deposit.RegolithKg:N0} kg"
        });
        if (deposit.Survey < 2)
            ActionButton(industry, deposit.Survey == 0 ? "Survey with a local rover or lab" : "Analyze with a local lab",
                () => _campaign.Survey(hex));
        if (store != null)
        {
            if (body.Grid.Batteries.TryGetValue(hex, out var battery))
            {
                Note(energy, $"Battery  {battery.EnergyKwh:N1} / {battery.CapacityKwh:N0} kWh  ·  {battery.MaxKw} kW");
                ActionButton(energy, "Expand storage by 1,000 kWh · 50,000 credits", () => agency.InstallBattery(key, hex));
            }
            else ActionButton(energy, "Install 1,000 kWh battery · 50,000 credits", () => agency.InstallBattery(key, hex));
            foreach (var neighbor in Sim.Hex.HexGrid.Neighbors(tile.Cells[_siteParentOrdinal]).Select(n => (ulong)n))
                if (body.At(neighbor) != null && !_campaign.Connections.Any(c => c.Active &&
                    (c.A == hex && c.B == neighbor || c.B == hex && c.A == neighbor)) && !body.Grid.Links.Any(l =>
                    l.A == hex && l.B == neighbor || l.A == neighbor && l.B == hex))
                    ActionButton(energy, $"Connect {neighbor} · 10,000 credits", () => agency.ConnectPower(key, hex, neighbor));
            foreach (var link in body.Grid.Links.Where(l => l.A == hex || l.B == hex))
                ActionButton(energy, $"{link.A} ↔ {link.B}   {link.FlowKw:F1} / {link.MaxKw} kW  ·  {(link.Offline ? "Reconnect" : "Disconnect")}",
                    () => { link.Offline = !link.Offline; return true; });

        }
        var connectors = _campaign.Connections.Where(c => c.A == hex || c.B == hex).ToArray();
        foreach (var c in connectors)
            Note(energy, $"Module → {(c.A == hex ? c.B : c.A)} · {(c.Active ? $"production connected · auto power {c.FlowKw:F1} kW" : "inactive")}");
        var stores = _campaign.ProductionStores(hex).ToArray();
        Note(industry, $"Production access · {stores.Length} storage locations");
        if (stores.Length > 0 || connectors.Length > 0 || store != null)
        {
            Note(industry, "Build a miner or ice extractor for automatic collection. Select a batch at a smelter below.");
            foreach (var building in _campaign.Buildings(region).Where(b => (ulong)b.ParentHex == hex))
            {
                Note(energy, $"{building.DefId}   {building.Status}   {building.StatusReason}");
                int priority = body.Grid.Priorities.GetValueOrDefault(building.Id, 3);
                ActionButton(energy, $"Power priority · {(body.Grid.Priorities.ContainsKey(building.Id) ? $"P{priority}" : "Auto")} · cycle",
                    () => { body.Grid.Priorities[building.Id] = (priority + 1) % 5; return true; });
                if (building.DefId != "smelter") continue;
                if (body.Orders.TryGetValue(building.Id, out var job) && job.Stage is not (ProductionStage.Completed or ProductionStage.Cancelled))
                    ActionButton(industry, $"{Recipe.Catalogue[job.RecipeIndex].Name} · {job.Stage} · Cancel", () => job.Cancel(stores, body));
                else foreach (var recipe in Recipe.Catalogue)
                    ActionButton(industry, $"Produce   {recipe.Name}   ·   {recipe.Hours} h", () =>
                    {
                        var batch = new ProductionOrder(building.Id, Array.IndexOf(Recipe.Catalogue, recipe));
                        body.Orders[building.Id] = batch;
                        batch.Prepare(hex, _campaign.ProductionStores(hex).ToArray());
                        return true;
                    });
            }
        }
        var ledger = Page("Materials");
        var scope = new OptionButton();
        ledger.AddChild(scope);
        scope.AddItem("This hex");
        scope.AddItem("This district");
        scope.AddItem($"Whole body · {key}");
        var installations = _campaign.Buildings(region).Where(b => (ulong)b.ParentHex == hex).ToArray();
        foreach (var b in installations) scope.AddItem($"{b.DefId} · {b.Id.ToString("N")[..8]}");
        var report = new VBoxContainer();
        ledger.AddChild(report);
        var district = _campaign.DistrictFilter(region);
        var shortages = agency.Shortages(key, _campaign.ProductionStores).ToArray();
        void RefreshReport(int offset = 0)
        {
            foreach (var child in report.GetChildren())
            {
                report.RemoveChild(child);
                child.QueueFree();
            }
            var item = Item();
            var def = Sim.Campaign.Resources.Catalogue[item];
            var log = body.Ledger!;
            Guid? installation = scope.Selected >= 3 ? installations[scope.Selected - 3].Id : null;
            bool Includes(MaterialLocation p) => (p.Body == null || p.Body == key) && (scope.Selected switch
            {
                0 => p.Hex == hex,
                1 => district(p.Hex),
                2 => true,
                _ => p.Installation == installation
            });
            var positions = agency.Positions(key, item).Where(p => Includes(p.Location)).ToArray();
            string Total(params MaterialPlace[] places) =>
                def.Format(positions.Where(p => places.Contains(p.Location.Place)).Sum(p => p.Physical));
            var physical = positions.Sum(p => p.Physical);
            Note(report, $"{item}   ·   Physical {def.Format(physical)}   ·   Free {def.Format(positions.Sum(p => p.Free))}   ·   Reserved {def.Format(positions.Sum(p => p.Reserved))}");
            Note(report, $"In transit {Total(MaterialPlace.Vehicle, MaterialPlace.Freight)}   ·   In production {Total(MaterialPlace.Batch)}   ·   Terminal {Total(MaterialPlace.Terminal)}   ·   Recovery {Total(MaterialPlace.Recovery)}");
            if (scope.Selected == 2)
            {
                var b = log.Balances.GetValueOrDefault(item) ?? new MaterialBalance();
                Note(report, $"Opening {def.Format(b.Opening)} + receipts {def.Format(b.Received)} − use/export {def.Format(b.Used)} − losses {def.Format(b.Lost)} = {def.Format(b.Expected)}");
                if (Math.Abs(b.Expected - physical) > 1e-6) Note(report, $"Unexplained difference {physical - b.Expected:N6} {def.Unit}");
            }
            if (scope.Selected == 1 && !district(hex)) Note(report, "No district administers this site.");
            foreach (var alert in shortages.Where(a => Includes(new(MaterialPlace.Store, a.Hex, a.Installation))))
            {
                var unit = Sim.Campaign.Resources.Catalogue[alert.Resource];
                var button = new Button { Text = $"Short {unit.Format(alert.Missing)} {alert.Resource} · {alert.Operation} · {alert.Hex}   ›" };
                report.AddChild(button);
                var detail = new VBoxContainer { Visible = false };
                report.AddChild(detail);
                button.Pressed += () => detail.Visible = !detail.Visible;
                if (alert.Details.Count == 0) Note(detail, $"No reservation or incoming supply. Deliver {alert.Resource} to {alert.Hex}.");
                foreach (var d in alert.Details)
                    Note(detail, $"{d.Reason} · {unit.Format(d.Amount)} at {d.Hex} · order {d.Order}");
            }
            var entries = log.History.Reverse().Where(e => e.Resource == item &&
                (Includes(e.From) || Includes(e.To) || installation != null && e.Order == installation)).ToArray();
            const int pageSize = 20;
            var navigation = new HBoxContainer();
            report.AddChild(navigation);
            navigation.AddChild(new Label { Text = $"History · {entries.Length} {(entries.Length == 1 ? "entry" : "entries")}",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            void Navigate(string title, int start)
            {
                var button = new Button { Text = title };
                navigation.AddChild(button);
                button.Pressed += () => RefreshReport(start);
            }
            if (offset > 0) Navigate("Newer", offset - pageSize);
            if (offset + pageSize < entries.Length) Navigate("Older", offset + pageSize);
            string Place(MaterialLocation p)
            {
                if (p.Place == MaterialPlace.Store && p.Hex == 0) return "Founding supplies";
                var site = p.Hex == 0 ? "" : $" {p.Hex}";
                var owner = p.Body == null ? "" : $"{p.Body} ";
                return $"{owner}{p.Place}{site}" + (p.Installation is { } id ? $" / {id.ToString("N")[..8]}" : "");
            }
            if (entries.Length == 0) Note(report, "No movements for this resource in the selected scope.");
            foreach (var e in entries.Skip(offset).Take(pageSize))
            {
                var reference = e.Order is { } id ? $" · {id}" : "";
                Note(report, $"{agency.EpochUtc.AddHours(e.Hour):dd MMM yyyy HH:mm} · {e.Reason} · {def.Format(e.Amount)}{reference}\n{Place(e.From)} → {Place(e.To)}");
            }
        }
        scope.ItemSelected += _ => RefreshReport();
        resource.ItemSelected += _ => RefreshReport();
        RefreshReport();
        if (shortages.Any(a => a.Hex == hex))
        {
            var inspect = new Button { Text = "Inspect local shortages ›" };
            inventory.AddChild(inspect);
            inventory.MoveChild(inspect, 0);
            inspect.Pressed += () => { scope.Select(0); RefreshReport(); tabs.CurrentTab = ledger.GetParent().GetIndex(); };
        }
        if (DisplayServer.GetName() == "headless") window.Show();
        else window.PopupCentered();
        GD.Print($"supply: {key} {hex}");
    }
}

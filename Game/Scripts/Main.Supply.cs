using Godot;
using Sim.Campaign;

public partial class Main
{
    private void OpenSupply(bool smokeTraffic = false, ulong? powerFocus = null, bool freightFocus = false)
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
        int powerTab = -1;
        ulong powerSite = powerFocus ?? hex;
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
                bool refreshPower = tabs.CurrentTab == powerTab;
                Close();
                if (refreshPower) Callable.From(() => OpenSupply(powerFocus: powerSite)).CallDeferred();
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
        foreach (var job in body.Recovery.Where(j => j.Hex == hex))
        {
            var work = job.RemainingHours ?? Math.Max(0, job.ReadyHour - agency.GameTimeHours);
            var crew = job.SpecialistId is { } person ? $"district specialist {person.ToString("N")[..8]}" : "depot crew";
            var status = job.Paused ? "Paused" : work == 0 ? "Awaiting local storage"
                : !_campaign.HasRecoveryCrew(job) ? "Crew unavailable" : $"{work:N2} crew hours left";
            Note(inventory, $"Recovery · {job.Kind} · {Inventory.Mass(job.Materials):N1} kg · {crew} · {status}");
            var controls = new HBoxContainer();
            inventory.AddChild(controls);
            ActionButton(controls, "Assign depot crew", () => _campaign.AssignRecovery(job, false));
            ActionButton(controls, "Assign district specialist", () => _campaign.AssignRecovery(job, true));
            if (!job.Paused) ActionButton(controls, "Pause", () => _campaign.AssignRecovery(job, false, pause: true));
        }
        if (key == "earth")
        {
            var terminals = Page("Terminals");
            Note(terminals, "Civilian service covers the city and adjacent land. Search by city with / on the globe.");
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
                    var handling = new Label();
                    terminals.AddChild(handling);
                    var order = ActionButton(terminals, "", () => agency.Purchase(hex, terminal, Item(), amount.Value));
                    void RefreshQuote()
                    {
                        var quote = agency.QuotePurchase(hex, terminal, Item(), amount.Value);
                        var def = Sim.Campaign.Resources.Catalogue[Item()];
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
                    Note(queue, $"{++position}.   {shipment.Id.ToString("N")[..8]}   ·   {item}   ·   {def.Format(total)}   ·   {h.Access}   ·   {status}");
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
        var traffic = Page("Logistics");
        BuildTraffic(traffic, Close, ActionButton, Item, amount, hex, smokeTraffic);
        if (smokeTraffic) tabs.CurrentTab = tabs.GetTabCount() - 1;
        var logistics = Page("Dispatch");
        var ports = _campaign.TransferPorts().Select(p => p.Hex).Distinct().ToArray();
        OptionButton PortPicker(string caption)
        {
            var picker = new OptionButton { Visible = ports.Length >= 2 };
            picker.AddItem($"{caption}   ·   direct");
            foreach (var port in ports) picker.AddItem($"{caption}   ·   {port}");
            logistics.AddChild(picker);
            return picker;
        }
        var firstPort = PortPicker("Load barge at");
        var secondPort = PortPicker("Unload barge at");
        ulong SelectedPort(OptionButton picker) => picker.Selected > 0 ? ports[picker.Selected - 1] : 0;
        if (ports.Length >= 2)
            Note(logistics, "Choose both river ports for a relay. Leave both on direct for one vehicle.");
        foreach (var rover in _campaign.Rovers.Where(r => r.LocationHex != hex && r.Status is RoverStatus.Idle or RoverStatus.Docked))
        {
            if (rover.Health <= 0 || rover.Cargo.Count != 0 || body.Surface.Any(s => s.UsesCarrier(rover.Id))) continue;
            if (rover.LocationHex is not { } origin) continue;
            ActionButton(logistics, $"Deliver here with {rover.Name} from {origin}", () =>
                _campaign.ShipVia(rover.Id, region, hex, Item(), amount.Value,
                    SelectedPort(firstPort), SelectedPort(secondPort)).Success);
            foreach (var unit in body.StoredAt(origin))
                ActionButton(logistics, $"{rover.Name} from {origin}   ·   {unit.DesignId}   ·   {unit.Id.ToString("N")[..8]}",
                    () => _campaign.ShipEquipment(rover.Id, region, hex, unit.Id,
                        SelectedPort(firstPort), SelectedPort(secondPort)).Success);
        }
        if (store != null)
        {
            Note(logistics, "Set the target using Quantity below. SOM applies the policy when the district is staffed and funded.");
            var threshold = Number(logistics, "Reorder below (% of target)", 50, 100, 1);
            var reserve = Number(logistics, "Protect from export (% of target)", 25, 100);
            var construction = Number(logistics, "Planned construction (extra units)", 0, 50000);
            var maximum = Number(logistics, "Maximum stock (0 = target + construction)", 0, 100000);
            var origins = body.Inventories().Select(s => s.Hex).Where(h => h != 0 && h != hex).Distinct().Order().ToArray();
            var originPicker = new OptionButton();
            originPicker.AddItem("Surface source   ·   any");
            foreach (var h in origins) originPicker.AddItem($"Surface source   ·   {h}");
            logistics.AddChild(originPicker);
            var priority = Number(logistics, "Priority (0 is highest)", 2, 4);
            var deadline = Number(logistics, "Delivery due in hours (0 = flexible)", 0, 100000);
            var routing = new OptionButton();
            routing.AddItem("SOM   ·   Lowest supply cost per unit");
            routing.AddItem("SOM   ·   Shortest delivery time");
            logistics.AddChild(routing);
            var buying = new CheckBox { Text = "Allow automatic rail purchases", Visible = key == "earth" };
            logistics.AddChild(buying);
            var transport = new CheckBox { Text = "Allow surface dispatch", ButtonPressed = true };
            var flights = new CheckBox { Text = "Allow flights within approved profiles", ButtonPressed = true };
            logistics.AddChild(transport);
            logistics.AddChild(flights);
            Demand Policy() => new(hex, Item(), amount.Value * threshold.Value / 100, amount.Value,
                maximum.Value == 0 ? amount.Value + construction.Value : maximum.Value,
                amount.Value * reserve.Value / 100, (int)priority.Value, key == "earth" && buying.ButtonPressed)
                {
                    AllowTransport = transport.ButtonPressed, AllowFlights = flights.ButtonPressed,
                    DeadlineHour = deadline.Value > 0 ? agency.GameTimeHours + deadline.Value : null,
                    Routing = (SurfacePriority)routing.Selected, Construction = construction.Value,
                    SourceHex = originPicker.Selected > 0 ? origins[originPicker.Selected - 1] : null
                };
            string Outlook(Demand d)
            {
                var f = _campaign.Forecast(d);
                var time = f.HoursLeft is { } h ? $"empty in {h:N1} h" : "no sustained use recorded";
                return $"{f.Free:N1} free · {f.Incoming:N1} incoming · {f.PerHour:N2}/h · {time} · " +
                    $"lead {f.LeadHours:N1} h · order {f.Needed:N1}" +
                    (d.FundingShortfall > 0 ? $" · Funding requested: {d.FundingShortfall:N0} cr more" : "");
            }
            var editable = _campaign.CanEditSupply(hex);
            if (!editable) Note(logistics, "Isolated office · reconnect or appoint a delegate to change policy.");
            var preview = new Button { Text = "Compare surface supply with current stock" };
            logistics.AddChild(preview);
            var estimate = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
            logistics.AddChild(estimate);
            preview.Pressed += () =>
            {
                if (Policy().Maximum < amount.Value)
                {
                    estimate.Text = "Maximum stock must cover the target.";
                    return;
                }
                var quote = _campaign.QuoteSurface(Policy());
                estimate.Text = quote == null ? "Target covered or no feasible surface delivery."
                    : $"{_campaign.Rovers.First(r => r.Id == quote.RoverId).Name} from {quote.Origin}   ·   " +
                      $"{Sim.Campaign.Resources.Catalogue[Item()].Format(quote.Amount)}   ·   {quote.Ports.Length + 1} legs   ·   " +
                      $"≈ {quote.Hours:N1} h   ·   fleet cost {quote.Cost:N1}   ·   {quote.EmptyKm:N1} km empty";
                estimate.Text += "\n" + Outlook(Policy());
            };
            ActionButton(logistics, "Set SOM target", () =>
            {
                if (!editable || Policy().Maximum < amount.Value) return false;
                body.Demands.RemoveAll(d => d.Hex == hex && d.Resource == Item());
                body.Demands.Add(Policy());
                return true;
            });
            foreach (var d in body.Demands.Where(d => d.Hex == hex))
            {
                Note(logistics, $"P{d.Priority} · {d.Resource} · {d.Routing} · reorder below {d.Minimum:N1} · reserve {d.SafetyStock:N1} · purchases {(d.AllowPurchases ? "on" : "off")} · transport {(d.AllowTransport ? "on" : "off")} · flights {(d.AllowFlights ? "on" : "off")}");
                Note(logistics, $"Source {d.SourceHex?.ToString() ?? "any"} · construction {d.Construction:N1} · cap {d.Maximum:N1} · {Outlook(d)}");
                if (d.DeadlineHour is { } due) Note(logistics, $"Due in {due - agency.GameTimeHours:N1} h");
                ActionButton(logistics, $"Remove target   {d.Resource}  {d.Target}", () => editable && body.Demands.Remove(d));
            }
        }
        foreach (var s in body.Surface)
        {
            var carrier = _campaign.Rovers.FirstOrDefault(r => r.Id == s.RoverId);
            var cargo = body.Equipment.Find(u => u.Id == s.EquipmentId)?.DesignId
                ?? string.Join(", ", body.At(s.Hex)!.Holds[s.Id].Outputs.Select(p =>
                    $"{p.Key} {Sim.Campaign.Resources.Catalogue[p.Key].Format(p.Value)}"));
            if (s.Rescue is { } rescue)
            {
                var stage = rescue.RepairUntil is { } end ? $"repair in {end - agency.GameTimeHours:N1} h"
                    : rescue.ReplacementId is { } spare ? $"relief vehicle {spare[..8]} assigned"
                    : "awaiting rescue";
                Note(logistics, $"{s.Id.ToString("N")[..8]} · {carrier?.Name} {(rescue.Destroyed ? "destroyed" : "disabled")}" +
                    $" at {rescue.Hex} part {rescue.Part} · {cargo} → {s.Hex} · {stage}");
                if (!s.Collecting && s.EquipmentId == null && body.Local(rescue.Hex).Any())
                    ActionButton(logistics, "End shipment and recover cargo here", () => _campaign.RecoverLocally(s.Id));
                if (rescue.ReplacementId != null || rescue.RepairUntil != null)
                    ActionButton(logistics, "Abort rescue and keep cargo booked", () => _campaign.AbortRescue(s.Id));
                else
                {
                    if (!rescue.Destroyed)
                        ActionButton(logistics, "Repair · 2 h · 1 depot spare part", () => _campaign.RepairCarrier(s.Id));
                    foreach (var spareRover in _campaign.Rovers.Where(r => r.Health > 0 && r.Cargo.Count == 0
                        && r.Status is RoverStatus.Idle or RoverStatus.Docked && !body.Surface.Any(o => o.UsesCarrier(r.Id))))
                        ActionButton(logistics, $"Send {spareRover.Name} from {spareRover.LocationHex}",
                            () => _campaign.SendReplacement(s.Id, spareRover.Id));
                }
                continue;
            }
            var status = carrier == null ? $"Waiting at port {s.Pickup()}"
                : s.Collecting ? $"{carrier.Name} collecting at {s.Pickup()}"
                : s.UnloadHour != null ? $"{carrier.Name} unloading at {s.Dropoff()}"
                : carrier.ArrivalGameHour is { } eta ? $"{carrier.Name} arrives in {Math.Max(0, eta - agency.GameTimeHours):N1} h"
                : $"{carrier.Name} waiting for route";
            Note(logistics, $"{s.Id.ToString("N")[..8]}   ·   {cargo}   ·   leg {s.Leg + 1}/{s.Ports.Length + 1}   " +
                $"{s.Pickup()} → {s.Dropoff()}   ·   {status}");
        }

        foreach (var (id, lost) in body.Losses.TakeLast(8))
            Note(logistics, $"Losses · order or facility {id.ToString("N")[..8]} · " +
                string.Join(", ", lost.Select(p => $"{p.Key} {Sim.Campaign.Resources.Catalogue[p.Key].Format(p.Value)}")));

        void NetworkButton(Container page, Guid? id = null)
        {
            var button = new Button { Text = id == null ? "Space freight on the system map" : "Inspect flight and recovery options" };
            page.AddChild(button);
            button.Pressed += () =>
            {
                Close();
                _shell.ToggleSystemMap();
                _shell.RefreshFreight(id);
                if (id is { } selected) OpenCargo(selected);
            };
        }
        NetworkButton(traffic);
        var freight = Page("Freight");
        if (freightFocus) tabs.CurrentTab = tabs.GetTabCount() - 1;
        NetworkButton(freight);
        Note(freight, "Destination is this site. A first landing consumes one module. Subsequent shipments use local free capacity.");
        var ceiling = Number(freight, "SOM maximum credits per flight", 2000000, 100000000, 1);
        var days = Number(freight, "SOM minimum days between departures", 30, 3650, 1);
        var keep = Number(freight, "SOM safety stock at origin", 0, 50000);
        var fill = Number(freight, "SOM minimum load (% of selected quantity)", 100, 100, 1);
        Note(freight, "Authorize one route and resource here. Set its target and permissions under Dispatch. Agency flights need a launch hangar, pads at both sites and an empty launcher.");
        bool Authorize(string source, ulong? site)
        {
            if (!_campaign.CanEditSupply(hex) || agency.FreightProfiles.Any(p => p.Source == source &&
                p.Destination == key && p.Hex == hex && p.Resource == Item() && p.LaunchSite == site)) return false;
            agency.FreightProfiles.Add(new(source, key, hex, Item(), amount.Value, ceiling.Value, days.Value * 24, keep.Value)
                { LaunchSite = site, MinimumFill = fill.Value / 100 });
            return true;
        }
        foreach (var source in agency.Bodies.Keys.Where(k => k != key && agency.Body(k).Depot.Hex != 0))
        {
            if (Sim.Mission.CargoWindow.Find(source, key, agency.CurrentDateUtc) is not { } w) continue;
            Note(freight, $"{source} → {key}    {w.Departure:dd MMM yyyy} – {w.Arrival:dd MMM yyyy}    {w.DeltaV:F1} km/s");
            ActionButton(freight, $"Book contract from {source}", () =>
            {
                var items = new Dictionary<string, double> { [Item()] = amount.Value };
                if (store == null) items.TryAdd("module", 1);
                return agency.ScheduleCargo(source, key, hex, items);
            });
            if (store == null) continue;
            ActionButton(freight, $"Authorize SOM contract from {source}", () => Authorize(source, null));
            var origin = agency.Body(source);
            foreach (var site in origin.Outposts.Keys.Prepend(origin.Depot.Hex))
            {
                ActionButton(freight, $"Authorize SOM fleet from {source} · {site}", () => Authorize(source, site));
                foreach (var vehicle in origin.Launchers.Where(l => !l.Launched && l.PayloadPartId == null
                             && origin.VehicleAt(l.Id, site)))
                {
                    var quote = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
                    freight.AddChild(quote);
                    Dictionary<string, double> Items() => new() { [Item()] = amount.Value };
                    var book = ActionButton(freight, $"Book {vehicle.Name} from {site}",
                        () => agency.BookFlight(source, key, hex, vehicle.Id, Items()));
                    void Preview()
                    {
                        var q = agency.QuoteFlight(source, key, hex, vehicle.Id, Items());
                        book.Disabled = !q.Allowed;
                        quote.Text = $"{vehicle.Name} · {q.WetKg:N0} kg wet · {q.PropellantKg:N0} kg stage fuel · {q.IdealMps:N0} m/s · {q.Hours:N2} work h · {q.Cost:N0} cr\n" +
                            $"2 metals + {AgencyCampaign.DescentFuel(Items()):N0} chemicals · {q.Window?.Departure:dd MMM yyyy} → {q.Window?.Arrival:dd MMM yyyy}   " +
                            string.Join(" ", q.Blockers);
                    }
                    resource.ItemSelected += _ => Preview();
                    amount.ValueChanged += _ => Preview();
                    Preview();
                }
            }
        }
        foreach (var p in agency.FreightProfiles.Where(p => p.Hex == hex && p.Destination == key))
        {
            Note(freight, $"{p.Source} · {p.LaunchSite?.ToString() ?? "contract"} · {p.MinimumFill:P0} of {p.Quantity} {p.Resource} · keep {p.SafetyStock} · {p.MaximumCost:N0} cr every {p.MinimumInterval / 24} days · {p.Review}");
            ActionButton(freight, "Revoke SOM authorization", () => _campaign.CanEditSupply(hex) && agency.FreightProfiles.Remove(p));
        }
        foreach (var s in agency.Shipments.Where(s => s.Terminal == null))
        {
            Note(freight, $"{s.Source} → {s.Destination}   {s.Flight?.Phase.ToString() ?? s.Stage.ToString()}   {s.Flight?.Delay}   {s.Cost:N0} credits");
            NetworkButton(freight, s.Id);
            if (s.CanCancel)
                ActionButton(freight, "Cancel and refund", () => agency.CancelShipment(s.Id));
        }

        foreach (var s in agency.Delivered.Where(s => s.Terminal == null).Reverse().Take(8))
            Note(freight, $"{s.Flight?.Phase.ToString() ?? "Delivered"}   {s.Source} → {s.Destination}   {string.Join(", ", s.Manifest.Select(p => $"{p.Value:N1} {p.Key}"))}");
        var energy = Page("Power");
        powerTab = tabs.GetTabCount() - 1;
        var smokePower = HasArgument("--smoke-power") && HasArgument("--fresh") && HasArgument("--nosave") && _frameBudgetEnabled;
        if (smokePower) PreparePowerSmoke(body);
        // Avoid projecting every circuit when opening an unrelated supply page.
        tabs.TabChanged += index =>
        {
            if (index != powerTab || energy.GetChildCount() != 0) return;
            if (body.Depot.Hex != 0)
                BuildPower(energy, powerSite, site => powerSite = site, ActionButton, Number, smokePower);
            else Note(energy, "Found a depot to activate the power grid.");
        };
        if (powerFocus != null || smokePower) tabs.CurrentTab = powerTab;
        var industry = Page("Industry");
        var surveyTab = tabs.GetTabCount() - 1;
        var surveyPage = new VBoxContainer();
        industry.AddChild(surveyPage);
        if (key == "mars" && _registry.TryGet(Sim.Buildings.BuildingCatalogue.Co2Collector, out var collector) && collector != null)
        {
            Note(industry, $"Atmospheric CO₂ · renewable · {collector.ThroughputPerHour["co2_scrubbed"]:N0} L/h at {collector.PowerKw} kW\n" +
                $"Gas storage required · service {collector.MaintenancePerHour["chemicals"]:N2} kg chemicals and " +
                $"{collector.MaintenancePerHour["credits"]} cr per operating hour · ship co2_scrubbed or use it for methane.");
            foreach (var unit in _campaign.Buildings(region).Where(b => (ulong)b.ParentHex == hex && b.DefId == collector.Id))
                Note(industry, $"{collector.DisplayName} · {unit.Operation} · {unit.StatusReason}");
        }
        var stores = _campaign.ProductionStores(hex).ToArray();
        var plants = _campaign.Buildings(region).Where(b => (ulong)b.ParentHex == hex && Recipe.IsPlant(b.DefId))
            .OrderBy(b => b.Id).ToArray();
        bool Busy(Guid id) => body.Orders.GetValueOrDefault(id) is
            { Stage: not (ProductionStage.Completed or ProductionStage.Cancelled) };
        Note(industry, $"Production · {stores.Length} stores · {plants.Count(p => Busy(p.Id))}/{plants.Length} plants assigned");
        var report = new VBoxContainer();
        industry.AddChild(report);
        void Operation(Container parent, Guid id)
        {
            var job = body.Orders[id];
            var unit = plants.First(p => p.Id == id);
            var recipe = Recipe.Catalogue[job.RecipeIndex];
            Note(parent, $"{_registry[unit.DefId].DisplayName} · {id.ToString("N")[..8]} · {recipe.Name} · " +
                $"{job.Stage} · {job.Hours:N2}/{recipe.Hours} h · {unit.StatusReason}");
            var rank = Number(parent, "Batch priority within power tier (0 first)", job.Priority, 4);
            ActionButton(parent, "Apply priority", () => _campaign.SetBatchPriority(id, (int)rank.Value));
            if (job.Stage != ProductionStage.AwaitingPutaway)
                ActionButton(parent, "Cancel and return inputs", () => job.Cancel(stores, body));
        }
        void ShowProduct(string id, double quantity)
        {
            foreach (var child in report.GetChildren()) { report.RemoveChild(child); child.QueueFree(); }
            var flow = _campaign.IndustryReceipts(hex, id);
            var cost = _campaign.LocalUnitCost(hex, id);
            Note(report, $"{id} · {agency.GameTimeHours - flow.Since:N1} h of records · {flow.Local:N2} local · " +
                $"{flow.Imported:N2} inbound · {flow.Used:N2} used");
            Note(report, $"Local coverage {flow.LocalCoverage?.ToString("P0") ?? "—"} · " +
                $"import share of receipts {flow.ImportShare?.ToString("P0") ?? "—"} · inbound transport {flow.Transport:N2} cr");
            Note(report, $"Standard cost {cost.Total:N3} cr/{Sim.Campaign.Resources.Catalogue[id].Unit} · " +
                $"materials {cost.Materials:N3} · energy {cost.Energy:N3} · labour {cost.Labour:N3} · " +
                $"upkeep {cost.Upkeep:N3} · transport {cost.Transport:N3}");
            if (key == "earth" && agency.QuotePurchase(hex, Terminal.Rail, id, quantity) is { Allowed: true } q)
                Note(report, $"Rail quote {q.Price / quantity:N3} cr/unit · arrival in {q.Arrival - agency.GameTimeHours:N1} h");
            if (!Recipe.Catalogue.Any(r => r.Outputs.ContainsKey(id))) return;
            var plan = _campaign.PlanIndustry(hex, id, quantity);
            Note(report, $"Make {quantity:N2} {id} · " + (plan.Blocked ?? $"≈ {plan.Hours:N1} h · {plan.EnergyKwh:N1} kWh"));
            foreach (var step in plan.Steps)
            {
                if (step.Running) Operation(report, step.Plant);
                else Note(report, $"→ {step.Batches:N0} × {step.Recipe.Name} · {step.Recipe.Facility.DisplayName} · {step.Hours:N1} h");
            }
        }
        resource.ItemSelected += _ => { if (tabs.CurrentTab == surveyTab) ShowProduct(Item(), amount.Value); };
        amount.ValueChanged += _ => { if (tabs.CurrentTab == surveyTab) ShowProduct(Item(), amount.Value); };
        foreach (var d in body.Demands.Where(d => d.Hex == hex))
        {
            var needed = _campaign.Forecast(d).Needed;
            if (needed <= 0) continue;
            var inspect = new Button { Text = $"Inspect shortage · {needed:N1} {d.Resource} · P{d.Priority}" };
            industry.AddChild(inspect);
            inspect.Pressed += () => ShowProduct(d.Resource, needed);
        }
        foreach (var (id, time) in _campaign.DepletionTimes(hex))
            Note(industry, $"{id} · estimated depletion in {time.Low:N1}–{time.High:N1} h at recent output");
        Note(industry, "Batch queue and recipes · use Resource and Quantity below to inspect a product.");
        foreach (var b in plants.Where(p => Busy(p.Id))) Operation(industry, b.Id);
        string Lines(Dictionary<string, double> items) => string.Join(" + ", items.Select(p => $"{p.Value} {p.Key}"));
        foreach (var recipe in Recipe.Catalogue)
        {
            var candidates = plants.Where(b => b.DefId == recipe.Plant).ToArray();
            var idle = candidates.FirstOrDefault(b => !Busy(b.Id) && _campaign.BatchBlock(b, recipe) == null);
            Note(industry, $"{recipe.Name} · {recipe.Facility.DisplayName} · {recipe.Hours} h · {recipe.EnergyKwh} kWh\n" +
                $"{Lines(recipe.Inputs)} → {Lines(recipe.Outputs)} · {recipe.WasteKg:N4} kg loss");
            if (idle != null)
                ActionButton(industry, $"Start {recipe.Name}", () => _campaign.QueueBatch(region, idle.Id, recipe));
            else Note(industry, !_campaign.IsTechUnlocked(recipe.Research) ? $"Research {recipe.Research}" :
                candidates.Length == 0 ? $"Build {recipe.Facility.DisplayName}" : "All plants busy or offline");
        }
        tabs.TabChanged += index =>
        {
            if (index != surveyTab) return;
            if (surveyPage.GetChildCount() == 0) BuildSurveyMap(surveyPage, Close, ActionButton);
            ShowProduct(Item(), amount.Value);
        };
        if (HasArgument("--smoke-geology")) tabs.CurrentTab = surveyTab;
        var ledger = Page("Ledger");
        var scope = new OptionButton();
        ledger.AddChild(scope);
        scope.AddItem("This hex");
        scope.AddItem("SOM district");
        scope.AddItem($"Whole body · {key}");
        var installations = _campaign.Buildings(region).Where(b => (ulong)b.ParentHex == hex).ToArray();
        foreach (var b in installations) scope.AddItem($"{b.DefId} · {b.Id.ToString("N")[..8]}");
        var details = new VBoxContainer();
        ledger.AddChild(details);
        void RefreshLedger()
        {
            if (tabs.GetCurrentTabControl() != ledger.GetParent()) return;
            foreach (var child in details.GetChildren())
            {
                details.RemoveChild(child);
                child.QueueFree();
            }
            var item = Item();
            var def = Sim.Campaign.Resources.Catalogue[item];
            var selection = (MaterialScope)Math.Min(scope.Selected, 3);
            var view = _campaign.Materials(item, hex, selection,
                scope.Selected >= 3 ? installations[scope.Selected - 3].Id : null);
            Note(details, $"{item} · stored {def.Format(view.Physical)} · free {def.Format(view.Free)} · held {def.Format(view.Reserved)}");
            Note(details, $"Incoming space held for {def.Format(view.IncomingCapacity)} · in transit / dock {def.Format(view.InTransit)} · production {def.Format(view.InProduction)} · recovery {def.Format(view.InRecovery)}");
            if (selection == MaterialScope.Body && body.Ledger.Balances.TryGetValue(item, out var balance))
                Note(details, $"Opening {def.Format(balance.Opening)} + receipts {def.Format(balance.Received)} − issues {def.Format(balance.Issued)} − losses {def.Format(balance.Lost)} = {def.Format(balance.Expected)}");
            if (selection == MaterialScope.Body)
            {
                var losses = body.Losses.Values.Sum(batch => batch.GetValueOrDefault(item));
                if (losses > 0) Note(details, $"Recorded losses including transport and storage · {def.Format(losses)}");
            }
            if (selection == MaterialScope.District && !_campaign.Jurisdiction().ContainsKey(region))
                Note(details, "No SOM district claims this region.");
            foreach (var shortage in view.Shortages)
            {
                var shipment = agency.Shipments.Find(s => s.Id == shortage.Reservation);
                var held = shortage.Reservation is { } id ? $" · order {id.ToString("N")[..8]}" : "";
                Note(details, $"Short {def.Format(shortage.Missing)} at {shortage.Hex}{held}");
                if (shipment != null)
                    Note(details, $"{shipment.Source} → {shipment.Destination} {shipment.Hex} · {shipment.Stage} · ETA {shipment.Arrival:N2} h");
                var locate = new Button { Text = $"Open delivery site · H3 {shortage.DeliveryHex}" };
                details.AddChild(locate);
                locate.Pressed += () =>
                {
                    var location = _world.Geography.Resolve(new H3.H3Index(shortage.DeliveryHex));
                    Close();
                    ShowRegion(location.Region);
                    ShowSite(location.Ordinal);
                };
            }
            details.AddChild(new HSeparator());
            Note(details, $"Recent movements · {view.History.Count} matching entries · time in game hours");
            static string Endpoint(ulong h, Guid? id) =>
                (h == 0 ? "" : h.ToString()) + (id is { } value ? $" #{value.ToString("N")[..8]}" : "");
            // Use one text node for the bounded history even during sustained extraction.
            var lines = view.History.Select(m =>
            {
                var local = Endpoint(m.Hex, m.Warehouse);
                if (local.Length == 0) local = "Founding stock";
                var other = Endpoint(m.OtherHex, m.Installation);
                if (other.Length == 0) other = m.Reason.ToString();
                if (other == local) other = m.Reason.ToString();
                var route = m.Delta < 0 ? $"{local} → {other}" : $"{other} → {local}";
                var order = m.Order is { } id ? $" · {id.ToString("N")[..8]}" : "";
                return $"{m.Hour:N2} · {m.Reason} · {def.Format(Math.Abs(m.Delta))} · {route}{order}";
            });
            Note(details, string.Join("\n", lines));
        }
        tabs.TabChanged += _ => RefreshLedger();
        scope.ItemSelected += _ => RefreshLedger();
        resource.ItemSelected += _ => RefreshLedger();
        if (HasArgument("--supply-ledger"))
        {
            tabs.CurrentTab = tabs.GetTabCount() - 1;
            scope.Select((int)MaterialScope.Body);
            RefreshLedger();
            GD.Print($"supply ledger: {key} {Item()}");
        }
        if (DisplayServer.GetName() == "headless") window.Show();
        else window.PopupCentered();
        GD.Print($"supply: {key} {hex}");
    }
}

using H3;
using Sim.Hex;
using Sim.Hardware;
using Sim.Mission;

namespace Sim.Campaign;

public enum Terminal { Rail, Port, Air }
public enum ShipmentStage { Scheduled, InTransit, AwaitingStorage, Delivered, WaitingForBuffer, Unloading, AwaitingService }
public sealed record Shipment(Guid Id, string Source, ulong Origin, string Destination, ulong Hex,
    Dictionary<string, double> Manifest, double Departure, double Arrival, double Cost,
    double DeltaV = 0, Terminal? Terminal = null)
{
    public ulong Hex { get; set; } = Hex;
    public double Departure { get; set; } = Departure;
    public double Arrival { get; set; } = Arrival;
    public double Cost { get; set; } = Cost;
    public bool AutomaticContract { get; set; }
    public CargoFlight? Flight { get; init; }
    public ShipmentStage Stage { get; set; }
    public TerminalHandling? Handling { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanCancel => Flight?.Issued != true &&
        Stage is ShipmentStage.Scheduled or ShipmentStage.WaitingForBuffer;
}

public sealed record Demand(ulong Hex, string Resource, double Minimum, double Target, double Maximum,
    double SafetyStock, int Priority, bool AllowPurchases = false)
{
    public bool AllowTransport { get; init; } = true;
    public bool AllowFlights { get; init; } = true;
    public double? DeadlineHour { get; init; }
    public SurfacePriority Routing { get; init; }
    public ulong? SourceHex { get; init; }
    public double Construction { get; set; }
    public double RestoreTo { get; set; }
    public double FundingShortfall { get; set; }
    public double? RequestedHour { get; set; }
}
public sealed record FreightProfile(string Source, string Destination, ulong Hex, string Resource,
    double Quantity, double MaximumCost, double MinimumInterval, double SafetyStock)
{
    public ulong? LaunchSite { get; init; }
    public double MinimumFill { get; init; } = 1;
    public string? Review { get; set; }
    public double? LastFlight { get; set; }
}

public sealed partial class AgencyCampaign
{
    public List<Shipment> Shipments { get; init; } = [];
    public List<FreightProfile> FreightProfiles { get; init; } = [];
    public List<Shipment> Delivered { get; init; } = [];
    public long NextShipment { get; set; }

    internal Guid NextId() => new((int)NextShipment, (short)(NextShipment >> 32),
        (short)(NextShipment >> 48), 0, 0, 0, 0, 0, 0, 0, 1);

    public bool Purchase(ulong hex, Terminal terminal, string resource, double quantity, double limit = double.MaxValue)
    {
        var quote = QuotePurchase(hex, terminal, resource, quantity, limit);
        if (!quote.Allowed || Body("earth").At(hex) is not { } target) return false;
        var items = new Dictionary<string, double> { [resource] = quantity };
        var id = NextId();
        if (!target.Reserve(id, [], items)) return false;
        NextShipment++;
        Credits -= quote.Price;
        Shipments.Add(new(id, "market", 0, "earth", hex, items, GameTimeHours, quote.Arrival, quote.Price, Terminal: terminal)
        {
            Handling = new(quote.Access, ActiveLevel(hex, terminal)) { LastHour = GameTimeHours }
        });
        return true;
    }

    internal static double CargoPrice(double mass, double deltaV) => 100000 + (500 + mass) * deltaV * 100;

    public bool ScheduleCargo(string from, string to, ulong hex, Dictionary<string, double> items,
        double limit = double.MaxValue, double deltaVBudget = 16)
    {
        if (!double.IsFinite(limit) || !Bodies.TryGetValue(from, out var origin) || !Bodies.TryGetValue(to, out var destination)
            || !ValidHex(to, hex) || origin.Depot.Hex == 0 || items.Count == 0
            || items.Any(p => !Resources.Catalogue.TryGetValue(p.Key, out var d) || !d.Valid(p.Value) || p.Value <= 0)
            || !double.IsFinite(deltaVBudget) || CargoWindow.Find(from, to, CurrentDateUtc) is not { } window
            || window.DeltaV > deltaVBudget || Inventory.Volume(items) > 4000) return false;
        var mass = Inventory.Mass(items);
        var price = CargoPrice(mass, window.DeltaV);
        if (mass > 2000 || price > Credits || price > limit) return false;
        var store = destination.At(hex);
        if (store == null && (items.GetValueOrDefault("module") < 1
            || Shipments.Any(s => s.Destination == to && s.Hex == hex))) return false;
        var id = NextId();
        if (!origin.Depot.Reserve(id, items, [])) return false;
        if (store != null && !store.Reserve(id, [], items))
        {
            origin.Depot.Release(id);
            return false;
        }
        NextShipment++;
        Credits -= price;
        Shipments.Add(new(id, from, origin.Depot.Hex, to, hex, new(items),
            (window.Departure - EpochUtc).TotalHours, (window.Arrival - EpochUtc).TotalHours, price, window.DeltaV));
        return true;
    }

    public bool CancelShipment(Guid id)
    {
        var order = Shipments.Find(s => s.Id == id);
        if (order is not { CanCancel: true }) return false;
        if (order.Terminal == null)
        {
            var source = Body(order.Source);
            source.At(order.Origin)!.Release(id);
            if (order.Flight is { } flight)
                source.Move(source.Equipment.Single(u => u.Id == flight.LauncherId),
                    EquipmentStatus.Stored, "Cargo cancelled", id);
        }
        Body(order.Destination).At(order.Hex)?.Release(id);
        Credits += order.Cost;
        return Shipments.Remove(order);
    }

    public void AdvanceSupply()
    {
        if (Shipments.Count == 0) return;
        Dictionary<(ulong, Terminal), double>? available = null;
        foreach (var s in Shipments.ToArray())
        {
            if (s.Terminal is { } terminal)
            {
                if (GameTimeHours < s.Arrival) continue;
                available ??= [];
                var lane = (s.Hex, terminal);
                var freeAt = available.GetValueOrDefault(lane);
                if (freeAt > GameTimeHours)
                {
                    s.Stage = ShipmentStage.WaitingForBuffer;
                    s.Handling!.LastHour = GameTimeHours;
                    continue;
                }
                available[lane] = UnloadMarket(s, terminal, freeAt);
                if (available[lane] <= GameTimeHours)
                {
                    if (s.Hex == Body("earth").Depot.Hex) FoundingDeliveryUsed = true;
                    s.Handling = null;
                    CompleteShipment(s);
                }
                continue;
            }
            if (s.Flight is { } flight)
            {
                AdvanceFlight(s, flight);
                continue;
            }
            if (GameTimeHours < s.Departure) continue;
            if (s.Stage == ShipmentStage.Scheduled)
            {
                if (s.AutomaticContract && !FreightProfiles.Any(p => p.Source == s.Source && p.LaunchSite == null
                    && p.Destination == s.Destination && p.Hex == s.Hex && s.Manifest.TryGetValue(p.Resource, out var qty)
                    && qty >= p.Quantity * p.MinimumFill && qty <= p.Quantity && s.Cost <= p.MaximumCost
                    && Body(s.Destination).Demands.Any(d => d.Hex == s.Hex && d.Resource == p.Resource && d.AllowFlights)))
                {
                    CancelShipment(s.Id);
                    continue;
                }
                var source = Body(s.Source).Depot;
                if (!source.Issue(s.Id, out _, s.Hex)) continue;
                source.Release(s.Id);
                s.Stage = ShipmentStage.InTransit;
            }
            if (GameTimeHours < s.Arrival) continue;
            var body = Body(s.Destination);
            var target = body.At(s.Hex);
            s.Stage = ShipmentStage.AwaitingStorage;
            if (target == null)
            {
                if (s.Manifest.GetValueOrDefault("module") < 1) continue;
                target = body.Depot.Hex == 0 ? body.Depot : new Inventory();
                var cargo = new Dictionary<string, double>(s.Manifest);
                cargo["module"]--;
                target.Ledger = body.Ledger;
                target.Hex = s.Hex;
                if (!target.TryChange(cargo, MaterialReason.Freight, s.Id, s.Origin))
                {
                    target.Hex = 0;
                    continue;
                }
                body.Deploy(target, s.Hex);
            }
            else
            {
                if (!target.Holds.ContainsKey(s.Id) && (s.Manifest.GetValueOrDefault("module") < 1
                    || !target.Reserve(s.Id, [], s.Manifest))) continue;
                if (!target.Receive(s.Id, MaterialReason.Freight, s.Origin)) continue;
            }
            CompleteShipment(s);
        }
    }

    private void CompleteShipment(Shipment s)
    {
        Shipments.Remove(s);
        s.Stage = ShipmentStage.Delivered;
        Delivered.Add(s);
        if (Delivered.Count > 100) Delivered.RemoveAt(0);
    }
}

public sealed partial class CampaignState
{
    public RoverActionResult Ship(string roverId, ulong region, ulong hex, string resource, double amount)
        => ShipVia(roverId, region, hex, resource, amount, 0, 0);

    public RoverActionResult ShipVia(string roverId, ulong region, ulong hex, string resource, double amount,
        ulong firstPort, ulong secondPort)
    {
        if (amount <= 0 || !Resources.Catalogue.TryGetValue(resource, out var def) || !def.Valid(amount))
            return new(RoverActionStatus.NotAvailable, "Check resource and quantity.");
        return DispatchCargo(roverId, region, hex, new() { [resource] = amount }, amount * def.Kg,
            amount * def.Litres, firstPort, secondPort);
    }

    public RoverActionResult ShipEquipment(string roverId, ulong region, ulong hex, Guid equipmentId,
        ulong firstPort = 0, ulong secondPort = 0)
    {
        if (Meta.Economy is not { } body || body.Equipment.Find(u => u.Id == equipmentId)
            is not { Status: EquipmentStatus.Stored } unit)
            return new(RoverActionStatus.NotAvailable, "Equipment unavailable.");
        double mass;
        if (unit.Kind == EquipmentKind.Launcher && body.Launchers.Find(l => l.Id == unit.Id) is { Launched: false } launcher)
        {
            var manifest = VehicleAssembly.Manifest(launcher);
            mass = manifest.PayloadKg + manifest.Stages.Sum(s => s.DryMassKg + s.PropellantKg);
        }
        else if (unit.Kind == EquipmentKind.Tank) mass = MissionParts.Tank(unit.DesignId)!.DryMassKg;
        else if (unit.Kind == EquipmentKind.Payload) mass = MissionParts.Payload(unit.DesignId)!.MassKg;
        else if (ResolveEngine(unit.DesignId) is { } preset)
        {
            mass = EngineEvaluator.Evaluate(preset.Design).DryMassKg;
            if (unit.Kind == EquipmentKind.TestRocket)
            {
                if (Meta.Rockets.Find(r => r.Id == unit.Id) is not { Flight: null } rocket)
                    return new(RoverActionStatus.NotAvailable, "Rocket unavailable.");
                mass += rocket.StructureMassKg + rocket.PropellantMassKg;
            }
        }
        else return new(RoverActionStatus.NotAvailable, "Unknown design.");
        // Packed equipment uses a nominal litre per kg until catalogue dimensions are available.
        return DispatchCargo(roverId, region, hex, [], mass, mass, firstPort, secondPort, unit);
    }

    internal void PlanSupply(AgencyCampaign agency)
    {
        if (Meta.Economy is not { Demands.Count: > 0 } body) return;
        var offices = Jurisdiction();
        var ready = new List<Demand>();
        foreach (var d in body.Demands.OrderBy(d => d.Priority).ThenBy(d => d.Hex).ThenBy(d => d.Resource, StringComparer.Ordinal))
        {
            var previousShortfall = d.FundingShortfall;
            d.FundingShortfall = 0;
            if (!offices.TryGetValue(SurfaceRegion(d.Hex), out var office) || !office.Active
                || BudgetFor(office.OfficeId) == null) continue;
            var forecast = Forecast(d);
            if (forecast.Free + forecast.Incoming >= d.RestoreTo) d.RestoreTo = 0;
            if (forecast.Needed <= 0)
            {
                d.RequestedHour = null;
                continue;
            }
            d.RequestedHour ??= agency.GameTimeHours;
            if (Workload(office.OfficeId)?.ResponseHours is { } delay
                && agency.GameTimeHours - d.RequestedHour.Value >= delay)
            {
                ready.Add(d);
                d.FundingShortfall = previousShortfall;
            }
        }
        foreach (var d in ready)
        {
            var requested = d.FundingShortfall > 0;
            d.FundingShortfall = 0;
            var needed = Forecast(d).Needed;
            if (needed <= 0) continue;
            var region = SurfaceRegion(d.Hex);
            var office = offices[region];
            var budget = BudgetFor(office.OfficeId)!;
            var before = agency.Credits;
            var funds = Math.Min(before, budget.Remaining);
            if (SourceDemand(agency, body, d, needed, ready, funds, out var shortfall))
                shortfall = double.PositiveInfinity;
            if (before == agency.Credits && double.IsFinite(shortfall))
            {
                d.FundingShortfall = shortfall;
                if (!requested) MaintenanceNotice?.Invoke($"SOM supply · {d.Resource} at {d.Hex} needs {shortfall:N0} cr more");
            }
            if (before > agency.Credits)
            {
                var live = BudgetFor(office.HeadquartersId)!;
                UpdateBudget(office.HeadquartersId, live with { Spent = live.Spent + (before - agency.Credits) }, "Supply");
            }
        }
    }
}

public sealed partial class CampaignState
{
    public double DistrictQuantity(ulong region, string id)
    {
        if (Meta.Economy is not { } body) return 0;
        var districts = Jurisdiction();
        if (!districts.TryGetValue(region, out var owner)) return 0;
        return body.Inventories().Where(i => i.Hex != 0 && districts.TryGetValue(
            (ulong)HexGrid.Region(new H3Index(i.Hex), _world.RegionResolution), out var member)
            && member.HeadquartersId == owner.HeadquartersId).Sum(i => i.Stock.GetValueOrDefault(id));
    }

    private bool DepotLand(Sim.World.RegionTile tile, int ordinal, Sim.Site.LocalCell cell)
    {
        var biome = tile.Biome(ordinal, _world.Biomes);
        return Rivers == null ? !biome.IsWater : Rivers.At(tile.Cells[ordinal], biome, cell).Land >= 0;
    }

    public bool CanFoundDepot(Sim.World.RegionTile tile, int ordinal) => _world.BodyKey == "earth"
        && Meta.Economy is { Depot.Hex: 0 } && (uint)ordinal < (uint)tile.HexCount
        && Sim.Site.LocalGrid.Cells.Any(cell => DepotLand(tile, ordinal, cell));

    public bool FoundDepot(Sim.World.RegionTile tile, int ordinal)
    {
        if (Meta.Economy is not { } body || !CanFoundDepot(tile, ordinal)) return false;
        body.Deploy(body.Depot, (ulong)tile.Cells[ordinal]);
        return true;
    }
}

public sealed partial class AgencyCampaign
{
    public bool InstallBattery(string key, ulong hex)
    {
        var body = Body(key);
        if (hex == 0 || body.At(hex) == null || Credits < 50000) return false;
        var existing = body.Grid.Batteries.GetValueOrDefault(hex);
        body.Grid.Batteries[hex] = new Battery
        {
            CapacityKwh = 1000 + (existing?.CapacityKwh ?? 0),
            MaxKw = 100 + (existing?.MaxKw ?? 0),
            RestrictedFrom = existing?.RestrictedFrom, EnergyKwh = existing?.EnergyKwh ?? 0
        };
        Credits -= 50000;
        return true;
    }
}

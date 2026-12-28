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
    public ShipmentStage Stage { get; set; }
    public TerminalHandling? Handling { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanCancel => Stage is ShipmentStage.Scheduled or ShipmentStage.WaitingForBuffer;
}

public sealed record Demand(ulong Hex, string Resource, double Minimum, double Target, double Maximum,
    double SafetyStock, int Priority, bool AllowPurchases = false)
{
    public double? RequestedHour { get; set; }
}
public sealed record FreightProfile(string Source, string Destination, ulong Hex, string Resource,
    double Quantity, double MaximumCost, double MinimumInterval, double SafetyStock)
{
    public double? LastFlight { get; set; }
}

public sealed partial class AgencyCampaign
{
    public List<Shipment> Shipments { get; init; } = [];
    public List<FreightProfile> FreightProfiles { get; init; } = [];
    public List<Shipment> Delivered { get; init; } = [];
    public long NextShipment { get; set; }

    private Guid NextId() => new((int)NextShipment, (short)(NextShipment >> 32),
        (short)(NextShipment >> 48), 0, 0, 0, 0, 0, 0, 0, 1);

    public bool Purchase(ulong hex, Terminal terminal, string resource, double quantity, double limit = double.MaxValue)
    {
        var quote = QuotePurchase(hex, terminal, resource, quantity, limit);
        if (!quote.Allowed) return false;
        var items = new Dictionary<string, double> { [resource] = quantity };
        var id = NextId();
        if (!Body("earth").Local(hex).Any(s => s.Reserve(id, [], items))) return false;
        NextShipment++;
        Credits -= quote.Price;
        Shipments.Add(new(id, "market", 0, "earth", hex, items, GameTimeHours, quote.Arrival, quote.Price, Terminal: terminal)
        {
            Handling = new(quote.Access, ActiveLevel(hex, terminal)) { LastHour = GameTimeHours }
        });
        return true;
    }

    public bool ScheduleCargo(string from, string to, ulong hex, Dictionary<string, double> items,
        double limit = double.MaxValue, double deltaVBudget = 16)
    {
        if (!double.IsFinite(limit) || !Bodies.TryGetValue(from, out var origin) || !Bodies.TryGetValue(to, out var destination)
            || !ValidHex(to, hex) || origin.Depot.Hex == 0 || items.Count == 0
            || items.Any(p => !Resources.Catalogue.TryGetValue(p.Key, out var d) || !d.Valid(p.Value) || p.Value <= 0)
            || !double.IsFinite(deltaVBudget) || CargoWindow.Find(from, to, CurrentDateUtc) is not { } window
            || window.DeltaV > deltaVBudget || Inventory.Volume(items) > 4000) return false;
        var mass = Inventory.Mass(items);
        var price = 100000 + (500 + mass) * window.DeltaV * 100;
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
        if (order.Terminal == null) Body(order.Source).Depot.Release(id);
        foreach (var store in Body(order.Destination).Local(order.Hex)) store.Release(id);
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
            if (GameTimeHours < s.Departure) continue;
            if (s.Stage == ShipmentStage.Scheduled)
            {
                var source = Body(s.Source).Depot;
                if (!source.Issue(s.Id, out _, new(MaterialPlace.External, s.Hex, Body: s.Destination))) continue;
                foreach (var (item, amount) in s.Manifest)
                    Body(s.Destination).Ledger?.Move(item, amount, "Freight departure",
                        new(MaterialPlace.External, s.Origin, Body: s.Source), new(MaterialPlace.Freight, s.Hex), s.Id);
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
                if (!body.Track(target).TryChange(cargo, "Freight arrival", s.Id,
                    new(MaterialPlace.Freight, s.Hex), s.Hex)) continue;
                body.Ledger?.Move("module", 1, "Depot deployment", new(MaterialPlace.Freight, s.Hex),
                    new(MaterialPlace.Consumed, s.Hex), s.Id);
                body.Deploy(target, s.Hex);
            }
            else
            {
                if (!target.Holds.ContainsKey(s.Id) && (s.Manifest.GetValueOrDefault("module") < 1
                    || !target.Reserve(s.Id, [], s.Manifest))) continue;
                if (!target.Receive(s.Id, new(MaterialPlace.Freight, s.Hex))) continue;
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

public sealed record SurfaceShipment(Guid Id, string RoverId, ulong Origin, ulong Hex, ulong Region)
{
    public Guid? EquipmentId { get; init; }
    public double? UnloadHour { get; set; }
    public double RetryHour { get; set; }
}
public sealed partial class CampaignState
{
    public RoverActionResult Ship(string roverId, ulong region, ulong hex, string resource, double amount)
    {
        if (amount <= 0 || !Resources.Catalogue.TryGetValue(resource, out var def) || !def.Valid(amount))
            return new(RoverActionStatus.NotAvailable, "Check resource and quantity.");
        return DispatchCargo(roverId, region, hex, new() { [resource] = amount }, amount * def.Kg, amount * def.Litres);
    }

    public RoverActionResult ShipEquipment(string roverId, ulong region, ulong hex, Guid equipmentId)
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
        return DispatchCargo(roverId, region, hex, [], mass, mass, unit);
    }

    private RoverActionResult DispatchCargo(string roverId, ulong region, ulong hex,
        Dictionary<string, double> items, double kg, double litres, EquipmentUnit? unit = null)
    {
        var rover = Meta.Rovers.Find(r => r.Id == roverId);
        if (Meta.Economy is not { } body || rover?.LocationHex is not { } start || start == hex
            || rover.Cargo.Count != 0 || body.Surface.Any(s => s.RoverId == roverId)
            || body.At(start) is not { } source
            || unit != null && (body.Site(unit.Hex) != start || !body.CanHandle(start)
                || body.At(hex) != null && !body.CanHandle(hex)))
            return new(RoverActionStatus.NotAvailable, "Check location and cargo.");
        var barge = rover.DefId == RoverCatalogue.Barge.Id;
        if (!double.IsFinite(kg) || kg <= 0 || kg > (barge ? 10000 : 500) || litres > (barge ? 20000 : 800))
            return new(RoverActionStatus.NoCapacity, "Vehicle load limit exceeded.");
        var target = body.At(hex) ?? new Inventory { Hex = hex, MaxLitres = 10000 };
        if (!Guid.TryParse(rover.Id, out var id) || !new H3Index(hex).IsValidCell
            || new H3Index(hex).Resolution != _world.FineResolution
            || (ulong)HexGrid.Region(new H3Index(hex), _world.RegionResolution) != region)
            return new(RoverActionStatus.WrongLocation, "Invalid destination or vehicle.");
        if (items.Any(p => source.Available(p.Key) < p.Value) || !target.Reserve(id, [], items))
            return new(RoverActionStatus.NoCapacity, "Source short or destination full.");
        var result = DispatchRover(roverId, region, hex);
        if (!result.Success)
        {
            target.Release(id);
            return result;
        }
        if (body.At(hex) == null) body.Outposts.Add(hex, body.Track(target));
        foreach (var (resource, amount) in items)
        {
            source.Stock[resource] -= amount;
            body.Ledger?.Move(resource, amount, "Loaded", source.Location, new(MaterialPlace.Vehicle, hex), id);
            rover.Cargo.Add(resource, amount);
        }
        if (unit != null) body.Move(unit, EquipmentStatus.InTransit, "Loaded", id);
        // Handling occupies the vehicle while the cargo is already aboard.
        rover.DepartureGameHour += .25;
        rover.ArrivalGameHour += .25;
        body.Surface.Add(new(id, roverId, start, hex, region) { EquipmentId = unit?.Id });
        return result;
    }

    private void UnloadCargo()
    {
        if (Meta.Economy is not { Surface.Count: > 0 } body) return;
        foreach (var order in body.Surface.ToArray())
        {
            var rover = Meta.Rovers.Find(r => r.Id == order.RoverId);
            if (rover == null || rover.Status == RoverStatus.Enroute) continue;
            if (rover.LocationHex != order.Hex)
            {
                if (order.RetryHour <= Meta.GameTimeHours)
                {
                    order.RetryHour = Meta.GameTimeHours + 1;
                    DispatchRover(order.RoverId, order.Region, order.Hex);
                }
                continue;
            }
            order.UnloadHour ??= Meta.GameTimeHours + .25;
            var unit = order.EquipmentId is { } id ? body.Equipment.Find(u => u.Id == id) : null;
            if (order.EquipmentId != null && (unit?.Status != EquipmentStatus.InTransit || !body.CanHandle(order.Hex))) continue;
            if (order.UnloadHour > Meta.GameTimeHours || body.At(order.Hex) is not { } store || !store.Holds.TryGetValue(order.Id, out var hold)
                || !rover.Cargo.OrderBy(p => p.Key).SequenceEqual(hold.Outputs.OrderBy(p => p.Key))
                || !store.Receive(order.Id, new(MaterialPlace.Vehicle, order.Hex))) continue;
            if (unit != null) body.Move(unit, EquipmentStatus.Stored, "Unloaded", order.Id, order.Hex);
            rover.Cargo.Clear();
            body.Surface.Remove(order);
        }
    }

    internal void PlanSupply(AgencyCampaign agency)
    {
        if (Meta.Economy is not { Demands.Count: > 0 } body) return;
        var offices = Jurisdiction();
        foreach (var d in body.Demands.OrderBy(d => d.Priority).ThenBy(d => d.Hex).ThenBy(d => d.Resource, StringComparer.Ordinal))
        {
            if (body.At(d.Hex) is not { } target) continue;
            var region = (ulong)HexGrid.Region((H3Index)d.Hex, _world.RegionResolution);
            if (!offices.TryGetValue(region, out var office) || !office.Active
                || BudgetFor(office.OfficeId) is not { } budget) continue;
            var projected = target.Available(d.Resource) + target.Holds.Values.Sum(h => h.Outputs.GetValueOrDefault(d.Resource));
            if (projected >= d.Minimum || !target.Accessible)
            {
                d.RequestedHour = null;
                continue;
            }
            d.RequestedHour ??= agency.GameTimeHours;
            if (Workload(office.OfficeId)?.ResponseHours is not { } delay
                || agency.GameTimeHours - d.RequestedHour.Value < delay) continue;
            var needed = Math.Min(d.Target, d.Maximum) - projected;
            var sent = false;
            foreach (var rover in Meta.Rovers.Where(r => r.Status is RoverStatus.Idle or RoverStatus.Docked)
                .OrderBy(r => r.Id, StringComparer.Ordinal))
            {
                if (rover.LocationHex is not { } start || body.At(start) is not { } source || start == d.Hex) continue;
                var floor = body.Demands.Find(p => p.Hex == start && p.Resource == d.Resource)?.SafetyStock ?? 0;
                var amount = Math.Min(needed, source.Available(d.Resource) - floor);
                var def = Resources.Catalogue[d.Resource];
                var barge = rover.DefId == RoverCatalogue.Barge.Id;
                amount = Math.Min(amount, Math.Min((barge ? 10000 : 500) / def.Kg, (barge ? 20000 : 800) / def.Litres));
                if (def.Unit == "units") amount = Math.Floor(amount);
                if (amount > 0 && Ship(rover.Id, region, d.Hex, d.Resource, amount).Success)
                {
                    sent = true;
                    break;
                }
            }
            if (sent || Reposition(body, d) || PlanProduction(body, target, region, d.Resource)) continue;
            var before = agency.Credits;
            foreach (var p in agency.FreightProfiles.Where(p => p.Destination == _world.BodyKey
                && p.Hex == d.Hex && p.Resource == d.Resource && p.Quantity <= needed))
            {
                if (p.LastFlight + p.MinimumInterval > agency.GameTimeHours ||
                    agency.Body(p.Source).Depot.Available(p.Resource) < p.Quantity + p.SafetyStock) continue;
                if (!agency.ScheduleCargo(p.Source, p.Destination, p.Hex, new() { [p.Resource] = p.Quantity },
                        Math.Min(p.MaximumCost, budget.Remaining))) continue;
                p.LastFlight = agency.Shipments[^1].Departure;
                break;
            }
            if (before == agency.Credits && _world.BodyKey == "earth" && d.AllowPurchases)
                agency.Purchase(d.Hex, Terminal.Rail, d.Resource, needed, budget.Remaining);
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
            EnergyKwh = existing?.EnergyKwh ?? 0
        };
        Credits -= 50000;
        return true;
    }

    public bool ConnectPower(string key, ulong a, ulong b)
    {
        var body = Body(key);
        if (a == 0 || b == 0 || body.At(a) == null || body.At(b) == null || Credits < 10000 ||
            !body.Grid.Connect(a, b)) return false;
        Credits -= 10000;
        return true;
    }
}

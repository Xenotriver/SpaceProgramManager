using Sim.Buildings;
using Sim.Hardware;

namespace Sim.Campaign;

public sealed record Recipe(string Name, string Plant, double Hours, Dictionary<string, double> Inputs,
    Dictionary<string, double> Outputs)
{
    public BuildingDef Facility { get; } = MoonBuildings.All.Single(b => b.Id == Plant);
    public static bool IsPlant(string id) => Plants.Contains(id);
    public string Research => Facility.RequiredTech;
    public double EnergyKwh => Hours * Facility.PowerKw;
    public double WasteKg => Inventory.Mass(Inputs) - Inventory.Mass(Outputs);

    // Indices, amounts and units also describe the buffers of existing v10 orders.
    public static readonly Recipe[] Catalogue =
    [
        new("Smelt ore", "smelter", 2, new() { ["ore"] = 10 }, new() { ["metals"] = 8, ["minerals"] = 2 }),
        new("Sort regolith", "sorter", 1, new() { ["regolith"] = 10 }, new() { ["glass"] = 2, ["minerals"] = 8 }),
        new("Components", "workshop", 1, new() { ["metals"] = 2 }, new() { ["components"] = 1 }),
        new("Spare parts", "workshop", 1, new() { ["components"] = 1 }, new() { ["spare_parts"] = 2 }),
        new("Melt ice", "water_plant", 1, new() { ["ice"] = 10 }, new() { ["water"] = 10 }),
        new("Electrolysis", "electrolyzer", 2, new() { ["water"] = 1 }, new() { ["oxygen"] = 620, ["hydrogen"] = 1240 }),
        new("Methane", "synthesis", 2, new() { ["co2_scrubbed"] = 1000, ["hydrogen"] = 4000 },
            new() { ["methane"] = 1000, ["water"] = 1.61 })
    ];
    private static readonly HashSet<string> Plants = Catalogue.Select(r => r.Plant).ToHashSet();
}

public enum ProductionStage { Planned, AwaitingMaterials, AwaitingStorage, InProgress, AwaitingPutaway, Completed, Cancelled }
public sealed record ProductionOrder(Guid Id, int RecipeIndex)
{
    public int Priority { get; set; } = 2;
    public ProductionStage Stage { get; set; }
    public double Hours { get; set; }
    public Dictionary<string, double> Buffer { get; set; } = [];

    public void Advance(Inventory store, double hours, AgencyBodyState? body = null)
        => Advance(body?.Local(store.Hex).ToArray() ?? [store], hours, body);

    internal void Advance(Inventory[] stores, double hours, AgencyBodyState? body, ulong site = 0)
    {
        if (Stage is ProductionStage.Completed or ProductionStage.Cancelled || !double.IsFinite(hours) || hours <= 0) return;
        var recipe = Recipe.Catalogue[RecipeIndex];
        if (Stage is not (ProductionStage.InProgress or ProductionStage.AwaitingPutaway))
        {
            // Reserve capacity first. No inputs move until every source line is covered.
            if (recipe.Inputs.Any(p => stores.Sum(s => s.Available(p.Key)) < p.Value))
            {
                Stage = ProductionStage.AwaitingMaterials;
                return;
            }
            if (!stores.Any(s => s.Reserve(Id, [], recipe.Outputs)))
            {
                Stage = ProductionStage.AwaitingStorage;
                return;
            }
            foreach (var (id, amount) in recipe.Inputs)
                AgencyBodyState.Spend(stores, id, amount, MaterialReason.Processing, Id, site);
            Buffer = new(recipe.Inputs);
            Stage = ProductionStage.InProgress;
        }
        if (Stage == ProductionStage.InProgress)
        {
            Hours += hours;
            if (Hours < recipe.Hours) return;
            Buffer = new(recipe.Outputs);
            Stage = ProductionStage.AwaitingPutaway;
        }
        var reserved = (body?.Inventories() ?? stores).FirstOrDefault(s => s.Holds.ContainsKey(Id));
        if (reserved != null && !stores.Contains(reserved)) return;
        if (reserved?.Receive(Id, MaterialReason.Processing, site) != true)
        {
            if (!stores.Any(s => s != reserved && s.TryChange(Buffer, MaterialReason.Processing, Id, site))) return;
            reserved?.Release(Id);
        }
        Buffer.Clear();
        Stage = ProductionStage.Completed;
    }

    public bool Cancel(Inventory store, AgencyBodyState? body = null)
        => Cancel(body?.Local(store.Hex).ToArray() ?? [store], body);

    public bool Cancel(Inventory[] stores, AgencyBodyState? body)
    {
        if (Stage is ProductionStage.Completed or ProductionStage.Cancelled or ProductionStage.AwaitingPutaway) return false;
        if (Stage == ProductionStage.InProgress)
        {
            var reserved = (body?.Inventories() ?? stores).FirstOrDefault(s => s.Holds.ContainsKey(Id));
            if (reserved != null && !stores.Contains(reserved)) return false;
            Reservation? hold = null;
            reserved?.Holds.Remove(Id, out hold);
            if (!stores.Any(s => s.TryChange(Buffer, MaterialReason.Cancellation, Id)))
            {
                if (reserved != null && hold != null) reserved.Holds.Add(Id, hold);
                return false;
            }
        }
        Buffer.Clear();
        Stage = ProductionStage.Cancelled;
        return true;
    }
}

public sealed partial class CampaignState
{
    public string? BatchBlock(BuildingInstance plant, Recipe recipe)
    {
        if (plant.DefId != recipe.Plant) return $"Requires {recipe.Facility.DisplayName}";
        if (!IsTechUnlocked(recipe.Research)) return $"Research {recipe.Research}";
        if (plant.Paused || plant.Capacity <= 0 || plant.Progress < 1) return $"{recipe.Facility.DisplayName} offline";
        return null;
    }

    public bool QueueBatch(ulong region, Guid installation, Recipe recipe)
    {
        var index = Array.IndexOf(Recipe.Catalogue, recipe);
        if (index < 0 || Meta.Economy is not { } body ||
            Buildings(region).FirstOrDefault(b => b.Id == installation) is not { } plant ||
            BatchBlock(plant, recipe) != null ||
            body.Orders.GetValueOrDefault(installation) is { Stage: not (ProductionStage.Cancelled or ProductionStage.Completed) })
            return false;
        body.Orders[installation] = new(installation, index);
        return true;
    }

    // Check the same local stores at dispatch and at commit. A higher-priority
    // consumer or another collector can use the space in between.
    private string? CollectAtmosphere(BuildingInstance building, BuildingDef def, double hours, bool preview)
    {
        if (_world.BodyKey != "mars") return "Martian atmosphere required";
        if (Meta.Economy is not { Depot.Hex: not 0 }) return "No gas storage";
        var hex = (ulong)building.ParentHex;
        var output = new Dictionary<string, double>
        {
            ["co2_scrubbed"] = def.ThroughputPerHour["co2_scrubbed"] * hours * building.Capacity
        };
        var tank = ProductionStores(hex).FirstOrDefault(s => s.CanReserveCapacity(output));
        if (tank == null) return "No compatible gas capacity";
        var service = def.MaintenancePerHour.ToDictionary(p => p.Key, p => p.Value * hours);
        if (!TryPay(service, out var error, hex, preview: preview, reason: MaterialReason.Maintenance, order: building.Id))
            return $"Collector service · {error}";
        if (!preview && !tank.TryChange(output, MaterialReason.Atmosphere, building.Id, hex))
            throw new InvalidOperationException("Gas capacity changed during collector settlement.");
        return null;
    }

    private readonly List<Candidate> _gridLoads = [];
    private readonly Dictionary<ulong, double> _generation = [];

    public static int DefaultPowerPriority(BuildingInstance building, BuildingDef def) => def.Id switch
    {
        "comms_relay" or "cryogenic_tank_farm" => 1,
        _ when building.Office != null => 2,
        _ => def.Category switch
        {
            BuildingCategory.LifeSupport or BuildingCategory.Habitat => 0,
            BuildingCategory.Logistics => 2,
            BuildingCategory.Production => 3,
            _ => 4
        }
    };

    private void RunGrid(AgencyBodyState body, double hours, ref int idled)
    {
        var grid = body.Grid;
        ConfigureReserves(grid);
        grid.Begin(hours, _generation, Connections, Math.Max(0, Meta.GameTimeHours - hours));
        var powered = new List<Candidate>();
        int Priority(Candidate c) => grid.Priorities.GetValueOrDefault(c.Building.Id, DefaultPowerPriority(c.Building, c.Def));
        foreach (var c in _gridLoads.OrderBy(Priority)
            .ThenBy(c => body.Orders.GetValueOrDefault(c.Building.Id)?.Priority ?? 2).ThenBy(c => c.Building.Id))
        {
            var hex = (ulong)c.Building.ParentHex;
            bool supplied = grid.Supply(hex, c.Def.PowerKw, Priority(c));
            if (body.Warehouses.TryGetValue(c.Building.Id, out var warehouse)) warehouse.Accessible = supplied;
            if (!supplied)
            {
                c.Building.Status = BuildingStatus.Idle;
                c.Building.StatusReason = grid.ReserveLimited ? "SOM power reserve" : "Local power deficit";
                idled++;
                continue;
            }
            powered.Add(c);
        }
        // Settle all powered storage before any production consumes inputs.
        foreach (var c in powered)
        {
            var hex = (ulong)c.Building.ParentHex;
            var work = hours * c.Building.Capacity;
            if (c.Def.Id == BuildingCatalogue.Co2Collector)
            {
                var blocked = CollectAtmosphere(c.Building, c.Def, hours, preview: false);
                if (blocked == null) continue;
                c.Building.StatusReason = blocked;
            }
            else if (c.Def.Id is "regolith_miner" or "ice_extractor")
            {
                if (!body.Deposits.TryGetValue(hex, out var deposit))
                    body.Deposits[hex] = deposit = Prospect(hex);
                if (ProductionStores(hex).Any(store => deposit.Extract(store, c.Def.Id == "ice_extractor", work, c.Building.Id, hex))) continue;
                c.Building.StatusReason = "Deposit depleted or storage full";
            }
            else if (Recipe.IsPlant(c.Def.Id) && body.Orders.TryGetValue(c.Building.Id, out var order))
            {
                order.Advance(ProductionStores(hex).ToArray(), work, body, hex);
                continue;
            }
            else if (c.Def.ThroughputPerHour.Count == 0 || !c.Def.ThroughputPerHour.Any(p => p.Key != "power") ||
                ProductionStores(hex).Any(store => store.TryChange(c.Def.ThroughputPerHour.Where(p => p.Key != "power").Select(p =>
                    KeyValuePair.Create(p.Key, p.Value * work)), MaterialReason.Processing, c.Building.Id, hex)))
            {
                Meta.SciencePoints += c.Def.SciencePerHour * work;
                if (c.Def.Id == EngineFactoryState.BuildingId) AdvanceFactory(c.Building.Id, work, hex);
                continue;
            }
            else c.Building.StatusReason = "Local input shortage or storage full";
            c.Building.Status = BuildingStatus.Idle;
            idled++;
        }
        grid.Finish(Meta.GameTimeHours);
        AdvanceLines(grid, hours);
    }
}

using Sim.Buildings;
using Sim.Hardware;
using Sim.Hex;

namespace Sim.Campaign;

public sealed record Recipe(string Name, double Hours, Dictionary<string, double> Inputs,
    Dictionary<string, double> Outputs)
{
    public static readonly Recipe[] Catalogue =
    [
        new("Smelt ore", 2, new() { ["ore"] = 10 }, new() { ["metals"] = 8, ["minerals"] = 2 }),
        new("Sort regolith", 1, new() { ["regolith"] = 10 }, new() { ["glass"] = 2, ["minerals"] = 8 }),
        new("Components", 1, new() { ["metals"] = 2 }, new() { ["components"] = 1 }),
        new("Spare parts", 1, new() { ["components"] = 1 }, new() { ["spare_parts"] = 2 }),
        new("Melt ice", 1, new() { ["ice"] = 10 }, new() { ["water"] = 10 }),
        new("Electrolysis", 2, new() { ["water"] = 1 }, new() { ["oxygen"] = 620, ["hydrogen"] = 1240 }),
        new("Methane", 2, new() { ["co2_scrubbed"] = 1000, ["hydrogen"] = 4000 },
            new() { ["methane"] = 1000, ["water"] = 1.61 })
    ];
}

public enum ProductionStage { Planned, AwaitingMaterials, AwaitingStorage, InProgress, AwaitingPutaway, Completed, Cancelled }
public sealed record ProductionOrder(Guid Id, int RecipeIndex)
{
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

public sealed class Deposit
{
    public double OreKg { get; set; }
    public double IceKg { get; set; }
    public double RegolithKg { get; set; }
    public int Survey { get; set; }
    public int OreGrade { get; init; } = 20;

    public static Deposit Model(string body, ulong hex, int grade = 20)
    {
        var latitude = Math.Abs(HexGrid.ToLatLon(new H3.H3Index(hex)).Latitude);
        var seed = unchecked((hex >> 24) * 11400714819323198485UL);
        return new()
        {
            OreGrade = grade,
            OreKg = (1000 + seed % 50000) * (grade / 20.0),
            RegolithKg = 100000 + (seed >> 17) % 500000,
            IceKg = latitude < (body == "moon" ? 80 : 45) ? 0 : 5000 + (seed >> 32) % 100000
        };
    }

    public bool Extract(Inventory store, bool ice, double hours, Guid? installation = null, ulong hex = 0)
    {
        if (!(hours > 0) || !double.IsFinite(hours)) return false;
        var rock = ice ? 0 : Math.Min(RegolithKg, (100 - OreGrade) * .1 * hours);
        var ore = ice ? 0 : Math.Min(OreKg, OreGrade * .1 * hours);
        var water = ice ? Math.Min(IceKg, 5 * hours) : 0;
        if (rock + ore + water <= 0 || !store.TryChange(new Dictionary<string, double>
            { ["regolith"] = rock, ["ore"] = ore, ["ice"] = water }, MaterialReason.Extraction, installation, hex)) return false;
        RegolithKg -= rock;
        OreKg -= ore;
        IceKg -= water;
        return true;
    }
}

public sealed partial class CampaignState
{
    public Deposit Prospect(ulong hex)
    {
        if (Meta.Economy?.Deposits.TryGetValue(hex, out var saved) == true) return saved;
        var region = (ulong)HexGrid.Region(new H3.H3Index(hex), _world.RegionResolution);
        var grade = _world.TryGetRegionEntry(region, out var entry) ? entry.OreGradeV1 : 20;
        return Deposit.Model(_world.BodyKey, hex, grade);
    }

    public bool Survey(ulong hex)
    {
        if (Meta.Economy is not { } body || hex == 0) return false;
        var deposit = Prospect(hex);
        var region = (ulong)HexGrid.Region(new H3.H3Index(hex), _world.RegionResolution);
        bool lab = Buildings(region).Any(b => (ulong)b.ParentHex == hex && b.DefId == "science_lab"
            && b.Status == BuildingStatus.Operational && !b.Paused);
        if (deposit.Survey >= 2 || !lab && (deposit.Survey == 1 ||
            !Meta.Rovers.Any(r => r.LocationHex == hex && r.Health > 0 && r.Status != RoverStatus.Enroute)))
            return false;
        deposit.Survey++;
        body.Deposits[hex] = deposit;
        return true;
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
        foreach (var c in _gridLoads.OrderBy(Priority).ThenBy(c => c.Building.Id))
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
            if (c.Def.Id is "regolith_miner" or "ice_extractor")
            {
                if (!body.Deposits.TryGetValue(hex, out var deposit))
                    body.Deposits[hex] = deposit = Prospect(hex);
                if (ProductionStores(hex).Any(store => deposit.Extract(store, c.Def.Id == "ice_extractor", work, c.Building.Id, hex))) continue;
                c.Building.StatusReason = "Deposit depleted or storage full";
            }
            else if (c.Def.Id == "smelter")
            {
                if (body.Orders.TryGetValue(c.Building.Id, out var order))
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

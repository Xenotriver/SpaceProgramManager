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

public enum ProductionStage { Planned, AwaitingMaterials, AwaitingStorage, InProgress, AwaitingPutaway, Completed, Cancelled, Ready, Interrupted }
public sealed record ProductionOrder(Guid Id, int RecipeIndex)
{
    public ProductionStage Stage { get; set; }
    public double Hours { get; set; }
    public Dictionary<string, double> Buffer { get; set; } = [];

    public ulong Hex { get; set; }

    // Reserve all inputs and one output location before issuing any stock.
    public bool Prepare(Inventory store, AgencyBodyState? body = null)
        => Prepare(store.Hex, body?.Local(store.Hex).ToArray() ?? [store]);

    public bool Prepare(ulong hex, Inventory[] stores)
    {
        if (Stage is not (ProductionStage.Planned or ProductionStage.AwaitingStorage or ProductionStage.AwaitingMaterials)
            || Hex != 0 && Hex != hex || Id == Guid.Empty) return false;
        Hex = hex;
        if (stores.Any(s => s.Holds.ContainsKey(Id))) return false;
        var recipe = Recipe.Catalogue[RecipeIndex];
        var plan = new Dictionary<Inventory, Dictionary<string, double>>();
        foreach (var (key, required) in recipe.Inputs)
        {
            double remaining = required;
            foreach (var source in stores)
            {
                double take = Math.Min(remaining, source.Available(key));
                if (take <= 0) continue;
                if (!plan.TryGetValue(source, out var lines)) plan[source] = lines = [];
                lines[key] = take;
                remaining -= take;
                if (remaining <= 0) break;
            }
            if (remaining > 0)
            {
                Stage = ProductionStage.AwaitingMaterials;
                return false;
            }
        }
        var target = stores.FirstOrDefault(s => s.Reserve(Id, plan.GetValueOrDefault(s) ?? [], recipe.Outputs));
        if (target == null)
        {
            Stage = ProductionStage.AwaitingStorage;
            return false;
        }
        foreach (var (source, inputs) in plan)
            if (source != target && !source.Reserve(Id, inputs, []))
            {
                foreach (var s in stores) s.Release(Id);
                Stage = ProductionStage.AwaitingMaterials;
                return false;
            }
        Stage = ProductionStage.Ready;
        return true;
    }

    public void Advance(Inventory store, double hours, AgencyBodyState? body = null)
        => Advance(store.Hex, body?.Local(store.Hex).ToArray() ?? [store], hours, body);

    internal void Advance(ulong hex, Inventory[] stores, double hours, AgencyBodyState? body)
    {
        if (Stage is ProductionStage.Completed or ProductionStage.Cancelled || !double.IsFinite(hours) || hours <= 0) return;
        var recipe = Recipe.Catalogue[RecipeIndex];
        if (Hex != 0 && Hex != hex) return;
        Hex = hex;
        if (Stage == ProductionStage.Interrupted) Stage = ProductionStage.InProgress;
        if (Stage is not (ProductionStage.InProgress or ProductionStage.AwaitingPutaway))
        {
            if (Stage != ProductionStage.Ready && !Prepare(hex, stores)) return;
            var held = (body?.Inventories() ?? stores).Where(s => s.Holds.ContainsKey(Id)).ToArray();
            if (held.Any(s => !stores.Contains(s))) return;
            if (held.Any(s => !s.Accessible) || !held.Any(s => s.Holds[Id].Outputs.Count > 0 && s.CanReceive)
                || recipe.Inputs.Any(p => Math.Abs(held.Sum(s => s.Holds[Id].Inputs.GetValueOrDefault(p.Key)) - p.Value) > 1e-9))
            {
                foreach (var s in held) s.Release(Id);
                Stage = ProductionStage.Planned;
                return;
            }
            foreach (var source in held)
            {
                if (source.Holds[Id].Inputs.Count == 0) continue;
                if (!source.Issue(Id, out _, new(MaterialPlace.Batch, hex, Id)))
                    throw new InvalidOperationException("Reserved input missing.");
                if (source.Holds[Id].Outputs.Count == 0) source.Release(Id);
            }
            Buffer = new(recipe.Inputs);
            Stage = ProductionStage.InProgress;
        }
        if (Stage == ProductionStage.InProgress)
        {
            Hours += hours;
            if (Hours < recipe.Hours) return;
            var batch = new MaterialLocation(MaterialPlace.Batch, hex, Id);
            foreach (var (item, amount) in Buffer)
                body?.Ledger?.Move(item, amount, recipe.Name, batch, new(MaterialPlace.Consumed, hex), Id);
            foreach (var (item, amount) in recipe.Outputs)
                body?.Ledger?.Move(item, amount, recipe.Name, new(MaterialPlace.External, hex), batch, Id);
            Buffer = new(recipe.Outputs);
            Stage = ProductionStage.AwaitingPutaway;
        }
        var reserved = (body?.Inventories() ?? stores).FirstOrDefault(s => s.Holds.ContainsKey(Id));
        if (reserved != null && !stores.Contains(reserved)) return;
        var output = new MaterialLocation(MaterialPlace.Batch, hex, Id);
        if (reserved?.Receive(Id, output) != true)
        {
            if (!stores.Any(s => s != reserved && s.TryChange(Buffer, "Putaway", Id, output))) return;
            reserved?.Release(Id);
        }
        Buffer.Clear();
        Stage = ProductionStage.Completed;
    }

    public bool Cancel(Inventory store, AgencyBodyState? body = null)
        => (Hex == 0 || Hex == store.Hex) && Cancel(body?.Local(store.Hex).ToArray() ?? [store], body);

    public bool Cancel(Inventory[] stores, AgencyBodyState? body)
    {
        if (Stage is ProductionStage.Completed or ProductionStage.Cancelled or ProductionStage.AwaitingPutaway) return false;
        if (Stage == ProductionStage.Ready)
            foreach (var source in body?.Inventories() ?? stores) source.Release(Id);
        if (Stage is ProductionStage.InProgress or ProductionStage.Interrupted)
        {
            var reserved = (body?.Inventories() ?? stores).FirstOrDefault(s => s.Holds.ContainsKey(Id));
            if (reserved != null && !stores.Contains(reserved)) return false;
            Reservation? hold = null;
            reserved?.Holds.Remove(Id, out hold);
            if (!stores.Any(s => s.TryChange(Buffer, "Batch cancelled", Id, new(MaterialPlace.Batch, Hex, Id))))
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
            { ["regolith"] = rock, ["ore"] = ore, ["ice"] = water }, "Extraction", installation,
            new(MaterialPlace.External, hex, installation))) return false;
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

    private static int PowerPriority(Candidate c) => c.Def.Id switch
    {
        "comms_relay" or "cryogenic_tank_farm" => 1,
        _ when c.Building.Office != null => 2,
        _ => c.Def.Category switch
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
        grid.Begin(hours, _generation, Connections);
        foreach (var c in _gridLoads.OrderBy(c => grid.Priorities.GetValueOrDefault(c.Building.Id,
            PowerPriority(c))).ThenBy(c => c.Building.Id))
        {
            var hex = (ulong)c.Building.ParentHex;

            if (!grid.Supply(hex, c.Def.PowerKw))
            {
                c.Building.Status = BuildingStatus.Idle;
                c.Building.StatusReason = "Local power deficit";
                idled++;
                continue;
            }
            var work = hours * c.Building.Capacity;
            if (c.Def.Id is "regolith_miner" or "ice_extractor")
            {
                if (!body.Deposits.TryGetValue(hex, out var deposit))
                    body.Deposits[hex] = deposit = Prospect(hex);
                if (ProductionStores(hex).Any(store => deposit.Extract(store, c.Def.Id == "ice_extractor",
                    work, c.Building.Id, hex))) continue;
                c.Building.StatusReason = "Deposit depleted or storage full";
            }
            else if (c.Def.Id == "smelter")
            {
                if (body.Orders.TryGetValue(c.Building.Id, out var order))
                    order.Advance(hex, ProductionStores(hex).ToArray(), work, body);
                continue;
            }
            else if (c.Def.ThroughputPerHour.Count == 0 || !c.Def.ThroughputPerHour.Any(p => p.Key != "power") ||
                ProductionStores(hex).Any(store => store.TryChange(c.Def.ThroughputPerHour.Where(p => p.Key != "power").Select(p =>
                    KeyValuePair.Create(p.Key, p.Value * work)), c.Def.Id, c.Building.Id, new(MaterialPlace.External, hex, c.Building.Id))))
            {
                Meta.SciencePoints += c.Def.SciencePerHour * work;
                if (c.Def.Id == EngineFactoryState.BuildingId) AdvanceFactory(c.Building.Id, work, hex);
                continue;
            }
            else c.Building.StatusReason = "Local input shortage or storage full";
            c.Building.Status = BuildingStatus.Idle;
            idled++;
        }
        grid.Finish();
    }
}

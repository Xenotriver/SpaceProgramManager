using Sim.Buildings;

namespace Sim.Campaign;

public sealed record TerminalFacility(ulong Hex, Terminal Kind, int Level, double ServicedUntil);

public sealed partial class AgencyCampaign
{
    public List<TerminalFacility> Terminals { get; init; } = [];

    public (int Level, int Credits, int Metals, bool Affordable)? TerminalUpgrade(ulong hex, Terminal kind)
    {
        if (!Bodies.TryGetValue("earth", out var earth) || !TerminalAllowed(hex, kind)
            || earth.At(hex) is not { } depot) return null;
        var level = 1 + (Terminals.Find(t => t.Hex == hex && t.Kind == kind)?.Level ?? 0);
        if (level > 3) return null;
        var credits = 250000 * level;
        var metals = 20 * level;
        return (level, credits, metals, Credits >= credits && depot.Available("metals") >= metals);
    }

    public bool UpgradeTerminal(ulong hex, Terminal kind)
    {
        if (TerminalUpgrade(hex, kind) is not { Affordable: true } upgrade) return false;
        int i = Terminals.FindIndex(t => t.Hex == hex && t.Kind == kind);
        Credits -= upgrade.Credits;
        Body("earth").At(hex)!.Debit("metals", upgrade.Metals, MaterialReason.Terminal);
        var site = new TerminalFacility(hex, kind, upgrade.Level, GameTimeHours + 720);
        if (i < 0) Terminals.Add(site);
        else Terminals[i] = site;
        return true;
    }

    public bool ServiceTerminal(ulong hex, Terminal kind)
    {
        int i = Terminals.FindIndex(t => t.Hex == hex && t.Kind == kind);
        if (i < 0 || Credits < 5000 || Terminals[i].ServicedUntil > GameTimeHours
            || !TerminalAllowed(hex, kind)) return false;
        Credits -= 5000;
        Terminals[i] = Terminals[i] with { ServicedUntil = GameTimeHours + 720 };
        return true;
    }

    private int ActiveLevel(ulong hex, Terminal kind) =>
        Terminals.Find(t => t.Hex == hex && t.Kind == kind && t.ServicedUntil > GameTimeHours)?.Level ?? 0;

    public TerminalCapacity Throughput(ulong hex, Terminal kind) => Limits(kind, ActiveLevel(hex, kind));
}

public sealed partial class CampaignState
{
    private bool PlanProduction(AgencyBodyState body, Inventory target, ulong region, string id)
    {
        var units = Buildings(region).Where(b => (ulong)b.ParentHex == target.Hex && b.DefId == "smelter"
            && !b.Paused && b.Status == BuildingStatus.Operational).OrderBy(b => b.Id);
        var index = NextRecipe(id, new());
        if (index < 0) return false;
        foreach (var unit in units)
        {
            if (body.Orders.TryGetValue(unit.Id, out var current)
                && current.Stage is not (ProductionStage.Completed or ProductionStage.Cancelled))
            {
                if (current.RecipeIndex == index) return true;
                continue;
            }
            body.Orders[unit.Id] = new(unit.Id, index);
            return true;
        }
        return false;

        int NextRecipe(string product, HashSet<string> visited)
        {
            if (!visited.Add(product)) return -1;
            var recipe = Array.FindIndex(Recipe.Catalogue, r => r.Outputs.ContainsKey(product));
            if (recipe < 0) return -1;
            foreach (var (input, amount) in Recipe.Catalogue[recipe].Inputs)
                if (target.Available(input) < amount) return NextRecipe(input, visited);
            return recipe;
        }
    }

    private IReadOnlyDictionary<string, double> LocalRepairCost(BuildingInstance building, FailureDefinition cause,
        BuildingFailure failure)
    {
        var bill = FailureCatalogue.RepairCost(cause, failure);
        if (Meta.Economy is not { } body) return bill;
        double parts = Math.Ceiling(bill.Where(p => p.Key != "credits").Sum(p => p.Value));
        if (parts <= 0 || body.Local((ulong)building.ParentHex).Sum(s => s.Available("spare_parts")) < parts)
            return bill;
        return new Dictionary<string, double> { ["credits"] = bill["credits"], ["spare_parts"] = parts };
    }
}

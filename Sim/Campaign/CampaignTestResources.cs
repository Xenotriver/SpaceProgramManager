using Sim.Buildings;
using Sim.World;

namespace Sim.Campaign;

/// <summary>Explicit sandbox override; never used by normal production or contract rules.</summary>
public sealed partial class CampaignState
{
    public const double MaxTestResourceAmount = 1_000_000_000_000;

    public IReadOnlyList<string> TestResourceIds()
    {
        var ids = new HashSet<string>(Meta.Stockpile.Keys, StringComparer.Ordinal);
        ids.UnionWith(CampaignDefaults.StartingStockpile.Keys);
        foreach (var body in new[] { KnownBodies.Moon, KnownBodies.Mars, KnownBodies.Earth })
            foreach (var def in BuildingCatalogue.For(body))
                AddBuildingResources(def, ids);
        foreach (var def in _registry.All.Values)
            AddBuildingResources(def, ids);
        foreach (var rover in RoverCatalogue.All)
            ids.UnionWith(rover.Cost.Keys);
        foreach (var cause in FailureCatalogue.All)
            ids.UnionWith(cause.RepairCost.Keys);
        foreach (var evt in EventCatalogue.All)
            foreach (var choice in evt.Choices)
                ids.UnionWith(choice.Effect.Stockpile.Keys);
        foreach (var contract in ContractCatalogue.All)
            ids.UnionWith(contract.Targets.Keys.Where(id => !id.StartsWith("engine:", StringComparison.Ordinal)));

        ids.Remove("credits");
        if (!Meta.Stockpile.ContainsKey("power"))
            ids.Remove("power");
        if (!Meta.Stockpile.ContainsKey("cargo"))
            ids.Remove("cargo");
        ids.Remove("science");
        return ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();
    }

    private static void AddBuildingResources(BuildingDef def, HashSet<string> ids)
    {
        ids.UnionWith(def.Cost.Keys);
        ids.UnionWith(def.ThroughputPerHour.Keys);
        ids.UnionWith(def.MaintenancePerHour.Keys);
    }

    public bool TrySetTestResource(string id, double amount, out string message)
    {
        if (!double.IsFinite(amount) || amount is < 0 or > MaxTestResourceAmount)
        {
            message = $"Amount must be between 0 and {MaxTestResourceAmount:N0}.";
            return false;
        }
        if (id == "credits")
            Meta.Credits = amount;
        else if (id == "science")
            Meta.SciencePoints = amount;
        else if (id is not null && TestResourceIds().Contains(id, StringComparer.Ordinal))
        {
            if (Meta.Economy is { } body)
            {
                if (!body.Depot.TryChange(new Dictionary<string, double> { [id] = amount - body.Stockpile.GetValueOrDefault(id) }))
                {
                    message = "Test amount conflicts with depot capacity, reservations or units.";
                    return false;
                }
            }
            else Meta.Stockpile[id] = amount;
        }
        else
        {
            message = $"Unknown stockpile resource: {id}";
            return false;
        }

        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        message = $"Test override: {id} set to {amount:N2}.";
        return true;
    }
}

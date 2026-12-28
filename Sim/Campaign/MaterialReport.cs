using H3;
using Sim.Hex;

namespace Sim.Campaign;

public sealed record MaterialBlocker(Guid Order, ulong Hex, double Amount, string Reason);
public sealed record MaterialShortage(ulong Hex, string Resource, double Missing, string Operation,
    IReadOnlyList<MaterialBlocker> Details, Guid? Installation = null);

public sealed partial class CampaignState
{
    public Func<ulong, bool> DistrictFilter(ulong region)
    {
        var owners = Jurisdiction();
        if (!owners.TryGetValue(region, out var owner)) return _ => false;
        return hex => hex != 0 && owners.TryGetValue(
            (ulong)HexGrid.Region(new H3Index(hex), _world.RegionResolution), out var member)
            && member.HeadquartersId == owner.HeadquartersId;
    }
}

public sealed partial class AgencyCampaign
{
    // Compute from current orders so a repeated failure updates the same site/resource
    // and a satisfied or cancelled request leaves no stale warning in the save.
    public IEnumerable<MaterialShortage> Shortages(string key, Func<ulong, IEnumerable<Inventory>> productionStores)
    {
        var body = Body(key);
        var alerts = new Dictionary<(ulong, string), MaterialShortage>();
        void Check(ulong hex, string id, double required, string operation, Inventory[] stores, Guid? installation)
        {
            var gap = required - stores.Sum(s => s.Available(id));
            if (gap <= 1e-9 || alerts.TryGetValue((hex, id), out var previous) && previous.Missing >= gap) return;
            var details = new List<MaterialBlocker>();
            foreach (var store in stores)
            foreach (var (order, hold) in store.Holds)
            {
                if (hold.Inputs.GetValueOrDefault(id) is > 0 and var held)
                    details.Add(new(order, store.Hex, held, "Reserved"));
                if (hold.Outputs.GetValueOrDefault(id) is > 0 and var pending)
                {
                    var reason = Shipments.Find(s => s.Id == order)?.Stage.ToString()
                        ?? (body.Surface.Any(s => s.Id == order) ? "Surface delivery" : "Production output");
                    details.Add(new(order, store.Hex, pending, reason));
                }
            }
            if (stores.Any(s => !s.Accessible && s.Stock.GetValueOrDefault(id) > 0))
                operation += " · storage offline";
            alerts[(hex, id)] = new(hex, id, gap, operation, details, installation);
        }

        foreach (var order in body.Orders.Values.Where(o => o.Stage == ProductionStage.AwaitingMaterials))
        {
            var recipe = Recipe.Catalogue[order.RecipeIndex];
            var stores = productionStores(order.Hex).ToArray();
            foreach (var (item, amount) in recipe.Inputs)
                Check(order.Hex, item, amount, recipe.Name, stores, order.Id);
        }
        foreach (var demand in body.Demands)
            if (body.At(demand.Hex) is { } depot)
                Check(demand.Hex, demand.Resource, demand.Minimum, "SOM minimum", [depot], null);
        return alerts.Values.OrderBy(a => a.Hex).ThenBy(a => a.Resource, StringComparer.Ordinal);
    }
}

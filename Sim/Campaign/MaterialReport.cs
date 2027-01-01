using H3;
using Sim.Hex;

namespace Sim.Campaign;

public enum MaterialScope { Site, District, Body, Installation }

public sealed record MaterialShortage(ulong Hex, double Missing, Guid? Reservation, ulong DeliveryHex);

public sealed class MaterialReport
{
    public double Physical { get; internal set; }
    public double Free { get; internal set; }
    public double Reserved { get; internal set; }
    public double IncomingCapacity { get; internal set; }
    public double InTransit { get; internal set; }
    public double InProduction { get; internal set; }
    public double InRecovery { get; internal set; }
    public List<MaterialShortage> Shortages { get; } = [];
    public List<MaterialMovement> History { get; } = [];
}

public sealed partial class CampaignState
{
    // Query only on demand. A shortage is a live view of its order, never a new event per tick.
    public MaterialReport Materials(string resource, ulong hex, MaterialScope scope, Guid? installation = null)
    {
        var result = new MaterialReport();
        if (Meta.Economy is not { } body || Meta.Agency is not { } agency) return result;
        ulong Region(ulong h) => (ulong)HexGrid.Region(new H3Index(h), _world.RegionResolution);
        var district = scope == MaterialScope.District ? Jurisdiction() : null;
        bool Includes(ulong h) => scope switch
        {
            MaterialScope.Body => true,
            MaterialScope.District => h != 0 && district!.TryGetValue(Region(hex), out var owner)
                && district.TryGetValue(Region(h), out var member) && member.HeadquartersId == owner.HeadquartersId,
            _ => h == hex
        };
        bool all = scope != MaterialScope.Installation;
        if (!all && installation == null) return result;
        var stores = scope is MaterialScope.Body or MaterialScope.District ? body.Inventories() : body.Local(hex);
        foreach (var store in stores)
        {
            if (!Includes(store.Hex) || !all && store.Warehouse != installation) continue;
            result.Physical += store.Stock.GetValueOrDefault(resource);
            result.Free += store.Available(resource);
            foreach (var hold in store.Holds.Values)
            {
                result.Reserved += hold.Inputs.GetValueOrDefault(resource);
                result.IncomingCapacity += hold.Outputs.GetValueOrDefault(resource);
            }
        }
        foreach (var job in body.Recovery)
            if (Includes(job.Hex) && (all || job.Installation == installation))
                result.InRecovery += job.Materials.GetValueOrDefault(resource);

        var shipments = agency.Shipments;
        if (all)
        {
            foreach (var order in body.Surface)
                if (Includes(order.Hex))
                    result.InTransit += Meta.Rovers.Find(r => r.Id == order.RoverId)?.Cargo.GetValueOrDefault(resource) ?? 0;
            foreach (var s in shipments)
            {
                if (s.Destination != _world.BodyKey || !Includes(s.Hex)) continue;
                if (s.Handling?.Buffer is { } buffer) result.InTransit += buffer.Stock.GetValueOrDefault(resource);
                else if (s.Terminal == null && (s.Stage != ShipmentStage.Scheduled || s.Flight?.Issued == true))
                    result.InTransit += s.Manifest.GetValueOrDefault(resource);
            }
        }

        var shortages = new Dictionary<ulong, MaterialShortage>();
        void Check(ulong site, double required, IReadOnlyList<Inventory> sources)
        {
            var missing = required - sources.Sum(s => s.Available(resource));
            if (missing <= 0 || shortages.TryGetValue(site, out var current) && current.Missing >= missing) return;
            var hold = sources.SelectMany(s => s.Holds)
                .FirstOrDefault(p => p.Value.Inputs.GetValueOrDefault(resource) > 0);
            var incoming = shipments.Find(s => s.Destination == _world.BodyKey && s.Hex == site
                && s.Manifest.ContainsKey(resource))?.Id ?? body.Surface.Find(s => s.Hex == site
                    && body.At(site)?.Holds.GetValueOrDefault(s.Id)?.Outputs.ContainsKey(resource) == true)?.Id;
            shortages[site] = new(site, missing, hold.Key == Guid.Empty ? incoming : hold.Key, site);
        }

        if (all)
            foreach (var d in body.Demands)
                if (d.Resource == resource && Includes(d.Hex) && body.At(d.Hex) is { } target)
                    Check(d.Hex, d.Minimum, [target]);
        if (body.Orders.Count > 0)
        {
            IEnumerable<ulong> regions = scope is MaterialScope.Site or MaterialScope.Installation ? [Region(hex)] : _developed;
            foreach (var region in regions)
            foreach (var b in Buildings(region))
            {
                var site = (ulong)b.ParentHex;
                if (!body.Orders.TryGetValue(b.Id, out var job) || !Includes(site) || !all && b.Id != installation) continue;
                result.InProduction += job.Buffer.GetValueOrDefault(resource);
                if (job.Stage is ProductionStage.AwaitingMaterials or ProductionStage.Planned
                    && Recipe.Catalogue[job.RecipeIndex].Inputs.TryGetValue(resource, out var needed))
                    Check(site, needed, ProductionStores(site).ToArray());
            }
        }
        result.Shortages.AddRange(shortages.Values.OrderBy(s => s.Hex));
        foreach (var m in body.Ledger.History.Reverse())
            if (m.Resource == resource && (all
                ? Includes(m.Hex) || m.Reason != MaterialReason.Freight && m.OtherHex != 0 && Includes(m.OtherHex)
                : m.Order == installation || m.Installation == installation || m.Warehouse == installation))
                result.History.Add(m);
        return result;
    }
}

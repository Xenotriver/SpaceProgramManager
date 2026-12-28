using Sim.Buildings;

namespace Sim.Campaign;

public sealed partial class AgencyBodyState
{
    public Dictionary<Guid, Inventory> Warehouses { get; init; } = [];
    public Dictionary<Guid, Dictionary<string, double>> Losses { get; init; } = [];
    private readonly Dictionary<ulong, List<Guid>> _local = [];

    public IEnumerable<Inventory> Local(ulong hex)
    {
        if (At(hex) is { } depot) yield return depot;
        if (Warehouses.Count == 0) yield break;
        if (_local.Count == 0)
            foreach (var (id, store) in Warehouses.OrderBy(p => p.Key))
            {
                if (!_local.TryGetValue(store.Hex, out var ids)) _local[store.Hex] = ids = [];
                ids.Add(id);
            }
        if (_local.TryGetValue(hex, out var local))
            foreach (var id in local) yield return Track(Warehouses[id], id);
    }

    public double LocalAvailable(ulong hex, string id) => Local(hex).Sum(s => s.Available(id));
    public double LocalQuantity(ulong hex, string id) => Local(hex).Sum(s => s.Stock.GetValueOrDefault(id));

    internal void UpdateStorage(BuildingInstance building)
    {
        if (building.DefId is not ("storage_warehouse" or "cryogenic_tank_farm")) return;
        if (!Warehouses.TryGetValue(building.Id, out var store))
        {
            bool cold = building.DefId == "cryogenic_tank_farm";
            Warehouses[building.Id] = store = new Inventory
            {
                Hex = (ulong)building.ParentHex,
                Storage = cold ? StorageKind.Cryogenic : StorageKind.General | StorageKind.Bulk | StorageKind.Equipment,
                MaxLitres = cold ? 600 : 2500
            };
            _local.Clear();
        }
        store.Accessible = !building.Paused && building.Capacity > 0;
        Track(store, building.Id).CapacityFraction = building.Capacity;
    }

    internal void DamageStorage(BuildingInstance building, double severity)
    {
        UpdateStorage(building);
        if (!Warehouses.TryGetValue(building.Id, out var store)) return;
        bool exposed = building.Failure is { } failure && FailureCatalogue.TryGet(failure.Cause, out var cause)
            && cause?.Kind == DamageKind.Environmental;
        if (!Losses.TryGetValue(building.Id, out var lost)) Losses[building.Id] = lost = [];
        foreach (var (id, quantity) in store.Stock)
        {
            var def = Resources.Catalogue[id];
            double amount = Math.Min(quantity, quantity * severity * (1 - def.Recovery) * (exposed ? 1.25 : 1));
            if (def.Unit == "units") amount = Math.Floor(amount);
            if (amount > store.AvailableIgnoringAccess(id))
                foreach (var key in store.Holds.Where(p => p.Value.Inputs.ContainsKey(id)).Select(p => p.Key).ToArray())
                {
                    store.Release(key);
                    InvalidateReady(key);
                }
            store.Stock[id] -= amount;
            Ledger?.Move(id, amount, "Damage", store.Location, new(MaterialPlace.Lost, store.Hex), building.Id);
            lost[id] = lost.GetValueOrDefault(id) + amount;
        }
    }

    public bool Transfer(Guid installation, string resource, double amount, bool putAway)
    {
        if (!Warehouses.TryGetValue(installation, out var store) || At(store.Hex) is not { } depot
            || !Resources.Catalogue.TryGetValue(resource, out var def) || !def.Valid(amount) || amount <= 0) return false;
        Track(store, installation);
        var source = putAway ? depot : store;
        var target = putAway ? store : depot;
        if (source.Available(resource) < amount ||
            !target.TryChange([new(resource, amount)], "Transfer", installation, source.Location)) return false;
        source.Stock[resource] -= amount;
        return true;
    }

    private void InvalidateReady(Guid id)
    {
        if (Orders.GetValueOrDefault(id) is not { Stage: ProductionStage.Ready } order) return;
        foreach (var store in Inventories()) store.Release(id);
        order.Stage = ProductionStage.Planned;
    }

    internal void DismantleStorage(Guid id, double hour)
    {
        if (!Warehouses.Remove(id, out var store)) return;
        _local.Clear();
        foreach (var (resource, amount) in store.Stock)
            Ledger?.Move(resource, amount, "Dismantled", store.Location, new(MaterialPlace.Recovery, store.Hex, id), id);
        foreach (var order in store.Holds.Keys) InvalidateReady(order);
        if (store.Stock.Values.Any(n => n > 0)) QueueRecovery(new(id, store.Hex, hour + 1, store.Stock, RecoveryKind.StoredGoods)
            { RemainingHours = 1 });
    }

    internal void Spend(ulong hex, string id, double quantity)
        => Spend(Local(hex), id, quantity);

    internal static void Spend(IEnumerable<Inventory> stores, string id, double quantity,
        string reason = "Consumption", Guid? order = null, MaterialLocation? destination = null)
    {
        foreach (var store in stores)
        {
            var amount = Math.Min(quantity, store.Available(id));
            if (amount <= 0) continue;
            store.Stock[id] -= amount;
            store.Log?.Move(id, amount, reason, store.Location, destination ?? new(MaterialPlace.Consumed, store.Hex), order);
            quantity -= amount;
            if (quantity <= 0) break;
        }
    }
}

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
            foreach (var id in local) yield return Warehouses[id];
    }

    internal void UpdateStorage(BuildingInstance building)
    {
        if (building.DefId is not ("storage_warehouse" or "cryogenic_tank_farm")) return;
        if (!Warehouses.TryGetValue(building.Id, out var store))
        {
            bool cold = building.DefId == "cryogenic_tank_farm";
            Warehouses[building.Id] = store = new Inventory
            {
                Hex = (ulong)building.ParentHex, Ledger = Ledger, Warehouse = building.Id,
                Storage = cold ? StorageKind.Cryogenic : StorageKind.General | StorageKind.Bulk | StorageKind.Equipment,
                MaxLitres = cold ? 600 : 2500
            };
            _local.Clear();
        }
        store.Accessible = !building.Paused && building.Capacity > 0;
        store.CapacityFraction = building.Capacity;
    }

    internal void DamageStorage(BuildingInstance building, double severity)
    {
        UpdateStorage(building);
        if (!Warehouses.TryGetValue(building.Id, out var store)) return;
        if (!Losses.TryGetValue(building.Id, out var lost)) Losses[building.Id] = lost = [];
        foreach (var (id, quantity) in store.Stock)
        {
            var def = Resources.Catalogue[id];
            double amount = quantity * severity * (1 - def.Recovery);
            if (def.Unit == "units") amount = Math.Floor(amount);
            store.Debit(id, amount, MaterialReason.Loss, building.Id);
            lost[id] = lost.GetValueOrDefault(id) + amount;
        }
    }

    public bool Transfer(Guid installation, string resource, double amount, bool putAway)
    {
        if (!Warehouses.TryGetValue(installation, out var store) || At(store.Hex) is not { } depot
            || !Resources.Catalogue.TryGetValue(resource, out var def) || !def.Valid(amount) || amount <= 0) return false;
        var source = putAway ? depot : store;
        var target = putAway ? store : depot;
        if (source.Available(resource) < amount ||
            !target.TryChange(new Dictionary<string, double> { [resource] = amount },
                MaterialReason.Transfer, installation, store.Hex, source.Warehouse)) return false;
        source.Debit(resource, amount, MaterialReason.Transfer, installation, store.Hex, target.Warehouse);
        return true;
    }

    internal void DismantleStorage(Guid id, double hour)
    {
        if (!Warehouses.Remove(id, out var store)) return;
        _local.Clear();
        foreach (var (resource, amount) in store.Stock)
            Ledger.Record(store, resource, -amount, MaterialReason.Dismantle, id);
        if (store.Stock.Values.Any(v => v > 0))
            Recovery.Add(new(id, store.Hex, hour + 1, store.Stock)
                { Kind = RecoveryKind.Contents, RemainingHours = 1 });
    }

    internal void Spend(ulong hex, string id, double quantity, MaterialReason reason, Guid? order = null)
        => Spend(Local(hex), id, quantity, reason, order);

    internal static void Spend(IEnumerable<Inventory> stores, string id, double quantity,
        MaterialReason reason, Guid? order = null, ulong destination = 0)
    {
        foreach (var store in stores)
        {
            var amount = Math.Min(quantity, store.Available(id));
            if (amount <= 0) continue;
            store.Debit(id, amount, reason, order, destination);
            quantity -= amount;
            if (quantity <= 0) break;
        }
    }
}

using Sim.Buildings;

namespace Sim.Campaign;

public enum RecoveryKind { Dismantle, Salvage, Modernization, StoredGoods, Legacy }

// Destruction and planned removal compete for the same structural lot.
public sealed record RecoveryLot(Guid Installation, RecoveryKind Kind);
public sealed record RecoveryTechnician(Guid Id)
{
    public RecoveryLot? Assignment { get; set; }
    public double HoursWorked { get; set; }
}

public sealed record RecoveryJob(Guid Installation, ulong Hex, double ReadyHour, Dictionary<string, double> Materials,
    RecoveryKind Kind = RecoveryKind.Legacy, string? RequiredEquipment = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public RecoveryLot Lot => new(Installation, Kind == RecoveryKind.Salvage ? RecoveryKind.Dismantle : Kind);

    public double RemainingHours { get; set; }
}

public sealed partial class AgencyBodyState
{
    public List<RecoveryJob> Recovery { get; init; } = [];

    public HashSet<RecoveryLot> CollectedLots { get; init; } = [];
    public Dictionary<ulong, RecoveryTechnician> Technicians { get; init; } = [];

    // Each deployed depot includes one technician. The roster is created at first dispatch.
    public HashSet<ulong> SuspendedCrews { get; init; } = [];

    private void QueueRecovery(RecoveryJob job)
    {
        if (CollectedLots.Contains(job.Lot) || Recovery.Any(r => r.Lot == job.Lot)) return;
        Recovery.Add(job);
        if (job.Kind != RecoveryKind.StoredGoods)
            foreach (var (item, amount) in job.Materials)
                Ledger?.Move(item, amount, job.Kind.ToString(), new(MaterialPlace.External, job.Hex),
                    new(MaterialPlace.Recovery, job.Hex, job.Installation), job.Installation);
        if (!SuspendedCrews.Contains(job.Hex) && At(job.Hex) != null)
            Technician(job.Hex).Assignment ??= job.Lot;
    }

    private RecoveryTechnician Technician(ulong hex)
    {
        if (!Technicians.TryGetValue(hex, out var worker))
            Technicians.Add(hex, worker = new(Guid.NewGuid()));
        return worker;
    }

    public bool AssignRecovery(ulong hex, RecoveryLot? lot)
    {
        if (At(hex) == null) return false;
        if (lot == null)
        {
            Technician(hex).Assignment = null;
            return SuspendedCrews.Add(hex);
        }
        if (!Recovery.Any(j => j.Hex == hex && j.Lot == lot && j.RemainingHours > 0)) return false;
        SuspendedCrews.Remove(hex);
        Technician(hex).Assignment = lot;
        return true;
    }

    // Early v10 queued warehouse contents before the structure without a kind field.
    internal void RestoreLegacyRecovery()
    {
        for (int i = 0; i < Recovery.Count; i++)
        {
            var job = Recovery[i];
            if (job.Kind != RecoveryKind.Legacy) continue;
            bool contents = i + 1 < Recovery.Count && Recovery[i + 1].Installation == job.Installation;
            Recovery[i] = job with { Kind = contents ? RecoveryKind.StoredGoods : RecoveryKind.Dismantle };
        }
    }

    internal void BeginSalvage(BuildingInstance building, BuildingDef def, double hour,
        IReadOnlyDictionary<string, double>? replacement = null)
    {
        var condition = building.Status == BuildingStatus.Destroyed ? .15 : building.HasDamage
            ? 1 - (building.Failure?.Severity ?? .5) : 1;
        if (building.HasDamage && building.Failure is { } failure && FailureCatalogue.TryGet(failure.Cause, out var cause)
            && cause?.Kind == DamageKind.Environmental) condition *= .75;
        var kind = replacement != null ? RecoveryKind.Modernization :
            building.Status == BuildingStatus.Destroyed ? RecoveryKind.Salvage : RecoveryKind.Dismantle;
        var materials = new Dictionary<string, double>();
        foreach (var (id, amount) in def.Cost)
        {
            if (!Resources.Catalogue.TryGetValue(id, out var resource)) continue;
            var removed = replacement == null ? amount : Math.Min(amount, replacement.GetValueOrDefault(id));
            var recovered = removed * condition * resource.Recovery;
            if (resource.Unit == "units") recovered = Math.Floor(recovered);
            if (recovered > 0) materials.Add(id, recovered);
        }
        if (materials.Count > 0)
        {
            double work = Math.Max(1, def.BuildTimeHours / 4);
            QueueRecovery(new(building.Id, (ulong)building.ParentHex, hour + work, materials, kind)
                { RemainingHours = work });
        }
    }

    internal void RemoveProduction(BuildingInstance building, double hour)
    {
        if (!Orders.Remove(building.Id, out var order)) return;
        var hex = (ulong)building.ParentHex;
        foreach (var store in Inventories()) store.Release(order.Id);
        foreach (var (item, amount) in order.Buffer)
            Ledger?.Move(item, amount, "Interrupted batch", new(MaterialPlace.Batch, hex, building.Id),
                new(MaterialPlace.Recovery, hex, building.Id), building.Id);
        if (order.Buffer.Count != 0)
            QueueRecovery(new(building.Id, hex, hour + 1, order.Buffer, RecoveryKind.StoredGoods)
                { RemainingHours = 1 });
    }

    internal void Recover(double hour, double hours)
    {
        if (Recovery.Count == 0) return;
        var worked = new HashSet<ulong>();
        for (int i = 0; i < Recovery.Count; i++)
        {
            var job = Recovery[i];
            if (CollectedLots.Contains(job.Lot) || At(job.Hex) is not { Accessible: true }) continue;
            if (job.RemainingHours > 0)
            {
                if (SuspendedCrews.Contains(job.Hex) || worked.Contains(job.Hex)
                    || job.RequiredEquipment is { } tool && Local(job.Hex).Sum(s => s.Available(tool)) < 1) continue;
                var worker = Technician(job.Hex);
                worker.Assignment ??= job.Lot;
                if (worker.Assignment != job.Lot) continue;
                worked.Add(job.Hex);
                var work = Math.Min(hours, job.RemainingHours);
                worker.HoursWorked += work;
                job.RemainingHours -= work;
                if (job.RemainingHours > 0) continue;
                worker.Assignment = null;
            }
            if (hour < job.ReadyHour) continue;
            // A finished lot can outlive its crew. Only a successful local receipt reduces it.
            foreach (var store in Local(job.Hex))
            {
                foreach (var (id, amount) in job.Materials.ToArray())
                {
                    if (amount <= 0) continue;
                    var item = Resources.Catalogue[id];
                    var take = Math.Min(amount, (store.FreeLitres ?? double.PositiveInfinity) / item.Litres);
                    if (store.MaxKg is double max)
                        take = Math.Min(take, (max - Inventory.Mass(store.Stock)
                            - store.Holds.Values.Sum(h => Inventory.Mass(h.Outputs))) / item.Kg);
                    if (item.Unit == "units") take = Math.Floor(take);
                    if (take > 0 && store.TryChange([new(id, take)], "Recovered", job.Installation,
                        new(MaterialPlace.Recovery, job.Hex, job.Installation))) job.Materials[id] -= take;
                }
            }
            if (job.Materials.Values.Any(n => n > 0)) continue;
            CollectedLots.Add(job.Lot);
            Recovery.RemoveAt(i--);
        }
    }
}

public sealed partial class CampaignState
{
    private bool HasPendingProduction(BuildingInstance building) =>
        Meta.Economy is { } body && body.Warehouses.TryGetValue(building.Id, out var warehouse)
            && warehouse.Holds.Keys.Any(id => !body.Orders.ContainsKey(id))
        || building.Status != BuildingStatus.Destroyed && Meta.Economy?.Orders.GetValueOrDefault(building.Id) is
            { Stage: not (ProductionStage.Cancelled or ProductionStage.Completed) };
}

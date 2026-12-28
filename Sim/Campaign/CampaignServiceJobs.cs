using Sim.Buildings;

namespace Sim.Campaign;

public enum ServiceKind { Repair, Rebuild, Preventive, Upgrade, Restock }
public sealed record PendingService(ServiceKind Kind, double Progress, string? Blocked);
public sealed record InstallationService(bool Upgraded = false, double ProtectedUntil = 0,
    PendingService? Pending = null)
{
    internal InstallationService Validated()
    {
        if (!double.IsFinite(ProtectedUntil) || ProtectedUntil < 0
            || Pending is { } p && (!Enum.IsDefined(p.Kind) || !double.IsFinite(p.Progress)
                || p.Progress is < 0 or > 1))
            throw new InvalidDataException("Invalid installation service state.");
        return this;
    }
}

public sealed partial class CampaignState
{
    private static readonly Dictionary<string, double> ServiceReserves = new()
        { ["electronics"] = 6, ["metals"] = 12, ["chemicals"] = 4 };

    public IReadOnlyList<PendingService> DistrictJobs(Guid officeId)
    {
        var hq = Headquarters(officeId).Host;
        if (hq == null) return Array.Empty<PendingService>();
        return Offices().Where(o => (o.Host.Office!.HeadquartersId ?? o.Host.Id) == hq.Id)
            .SelectMany(o => o.Host.ClaimedRegions).SelectMany(Buildings)
            .Select(b => b.Service.Pending).OfType<PendingService>().ToArray();
    }

    private void CompleteDistrictRepair(Guid installation, double start, double now)
    {
        foreach (var (_, host) in Offices())
        {
            if (host.Budget is not { } budget) continue;
            for (int i = budget.Expenses.Count - 1; i >= 0; i--)
            {
                var expense = budget.Expenses[i];
                if (expense.GameHour < start) break;
                if (expense.InstallationId != installation || expense.GameHour != start) continue;
                var history = budget.Expenses.ToArray();
                history[i] = expense with { CompletedGameHour = now };
                host.Budget = budget with { Expenses = Array.AsReadOnly(history) };
                return;
            }
        }
    }

    private void WithdrawServiceRequest(ulong region, BuildingInstance building, double cost)
    {
        if (building.Service.Pending?.Blocked != "district budget"
            || ResponsibleOffice(region, building.Id) is not { } owner) return;
        var hq = Headquarters(owner.HeadquartersId).Host;
        if (hq?.Budget is not { Request: { } request } budget) return;
        var remaining = request.EstimatedCost - cost;
        hq.Budget = budget with
        {
            Request = request.Repairs <= 1 || remaining <= budget.Remaining ? null
                : new FundingRequest(request.Repairs - 1, remaining, remaining - budget.Remaining)
        };
    }

    private ServiceKind? NextService(BuildingInstance building, DistrictBudget policy)
    {
        if (building.HasDamage)
        {
            if (building.Failure is not { RepairStartGameHour: null } failure
                || !FailureCatalogue.TryGet(failure.Cause, out var cause) || cause == null) return null;
            if (building.Status == BuildingStatus.Destroyed)
                return policy.Rebuilds ? ServiceKind.Rebuild : null;
            return (cause.Kind == DamageKind.Technical ? policy.TechnicalRepairs : policy.EnvironmentalRepairs)
                ? ServiceKind.Repair : null;
        }
        if (building.Status is not (BuildingStatus.Operational or BuildingStatus.Idle)) return null;
        if (Meta.Economy == null && policy.Restock && building.Office is { HeadquartersId: null }
            && ServiceReserves.Any(pair => Meta.Stockpile.GetValueOrDefault(pair.Key) < pair.Value))
            return ServiceKind.Restock;
        if (policy.Preventive && building.Service.ProtectedUntil <= Meta.GameTimeHours)
            return ServiceKind.Preventive;
        if (policy.Upgrades && !building.Service.Upgraded) return ServiceKind.Upgrade;
        return null;
    }

    private IReadOnlyDictionary<string, double> ServiceCost(BuildingInstance building, ServiceKind kind) => kind switch
    {
        ServiceKind.Preventive => new Dictionary<string, double> { ["credits"] = 2000, ["chemicals"] = 1 },
        ServiceKind.Upgrade => new Dictionary<string, double> { ["credits"] = 10000, ["electronics"] = 2, ["metals"] = 2 },
        ServiceKind.Restock => new Dictionary<string, double>
        {
            ["credits"] = 1000 * ServiceReserves.Sum(pair =>
                Math.Max(0, pair.Value - Meta.Stockpile.GetValueOrDefault(pair.Key)))
        },
        _ when building.Failure is { } failure && FailureCatalogue.TryGet(failure.Cause, out var cause)
            && cause != null => LocalRepairCost(building, cause, failure),
        _ => throw new InvalidOperationException("Missing repair definition.")
    };

    public (bool Success, string Message) TryService(ulong region, Guid installation, ServiceKind kind)
    {
        var building = Buildings(region).FirstOrDefault(b => b.Id == installation);
        var policy = new DistrictBudget
        {
            Preventive = kind == ServiceKind.Preventive, Upgrades = kind == ServiceKind.Upgrade,
            Restock = kind == ServiceKind.Restock, Rebuilds = kind == ServiceKind.Rebuild,
            TechnicalRepairs = kind == ServiceKind.Repair, EnvironmentalRepairs = kind == ServiceKind.Repair
        };
        if (building == null || NextService(building, policy) != kind)
            return (false, "This installation does not need that operation.");
        return PerformService(region, building, kind, null);
    }

    private (bool Success, string Message) PerformService(ulong region, BuildingInstance building,
        ServiceKind kind, Action<double>? charge)
    {
        if (kind is ServiceKind.Repair or ServiceKind.Rebuild)
        {
            var result = StartRepair(region, building.Id, charge);
            return (result.Success, result.Message);
        }
        if (kind == ServiceKind.Upgrade && !IsTechUnlocked("smelting"))
            return (false, "Requires smelting research.");
        var cost = ServiceCost(building, kind);
        if (!TryPay(cost, out var error, (ulong)building.ParentHex, reason: kind.ToString(), installation: building.Id)) return (false, error);
        if (charge == null && building.Service.Pending?.Kind == kind)
            WithdrawServiceRequest(region, building, cost["credits"]);
        charge?.Invoke(cost["credits"]);
        if (kind == ServiceKind.Upgrade && Meta.Economy is { } body
            && _registry.TryGet(building.DefId, out var definition) && definition != null)
            body.BeginSalvage(building, building.Span?.Scale(definition) ?? definition, Meta.GameTimeHours, cost);
        if (kind == ServiceKind.Restock)
            foreach (var (resource, target) in ServiceReserves)
                Meta.Stockpile[resource] = Math.Max(target, Meta.Stockpile.GetValueOrDefault(resource));
        var state = building.Service;
        building.Service = state with
        {
            Pending = charge != null || state.Pending?.Kind == kind ? null : state.Pending,
            Upgraded = state.Upgraded || kind == ServiceKind.Upgrade,
            ProtectedUntil = kind == ServiceKind.Preventive ? Meta.GameTimeHours + 168 : state.ProtectedUntil
        };
        Touch(region);
        return (true, $"{kind} complete · {cost["credits"]:N0} cr");
    }
}

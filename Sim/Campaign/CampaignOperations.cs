using System.Text.Json.Serialization;
using Sim.Buildings;
using Sim.Time;

namespace Sim.Campaign;

public sealed record AdministrationSettings
{
    public double CoordinationCost { get; init; } = 1;
    public double BaseResponseHours { get; init; } = 1;
    public double OverloadSlope { get; init; } = 20;
    public IReadOnlyDictionary<BuildingCategory, double> Weights { get; init; } =
        new Dictionary<BuildingCategory, double>
        {
            [BuildingCategory.Storage] = 0.5,
            [BuildingCategory.Habitat] = 1,
            [BuildingCategory.Power] = 1.5,
            [BuildingCategory.Logistics] = 2,
            [BuildingCategory.LifeSupport] = 2,
            [BuildingCategory.Production] = 3,
            [BuildingCategory.Science] = 3
        };
}

public sealed record OfficeWorkload(double Infrastructure, double Coordination, double Capacity,
    double? ResponseHours)
{
    public double Load => Infrastructure + Coordination;
}

public sealed record RepairExpense(double GameHour, Guid OfficeId, Guid InstallationId, string Cause, double Credits,
    double? CompletedGameHour = null);
public sealed record FundingRequest(int Repairs, double EstimatedCost, double Shortfall);

public sealed record DistrictBudget
{
    public int Month { get; init; }
    public double MonthlyLimit { get; init; }
    public double Supplement { get; init; }
    public double Spent { get; init; }
    public bool TechnicalRepairs { get; init; }
    public bool EnvironmentalRepairs { get; init; }
    public bool Preventive { get; init; }
    public bool Upgrades { get; init; }
    public bool Rebuilds { get; init; }
    public bool Restock { get; init; }
    public PowerReserve? Power { get; init; }
    public FundingRequest? Request { get; init; }
    public bool Declined { get; init; }
    public IReadOnlyList<RepairExpense> Expenses { get; init; } = Array.Empty<RepairExpense>();
    [JsonIgnore] public double Remaining => Math.Max(0, MonthlyLimit + Supplement - Spent);

    internal DistrictBudget Validated(Guid? parent)
    {
        static bool Invalid(double amount) => !double.IsFinite(amount) || amount < 0;
        if (Power is { Valid: false } || parent != null || Month is < 101 or > 999912 || Month % 100 is < 1 or > 12
            || Invalid(MonthlyLimit) || Invalid(Supplement) || Invalid(MonthlyLimit + Supplement)
            || Invalid(Spent) || Expenses == null || Expenses.Any(e => e == null || Invalid(e.Credits)
                || Invalid(e.GameHour) || e.CompletedGameHour is double end && (Invalid(end) || end < e.GameHour)
                || e.OfficeId == Guid.Empty || e.InstallationId == Guid.Empty
                || string.IsNullOrWhiteSpace(e.Cause))
            || Request is { } r && (r.Repairs <= 0 || Invalid(r.EstimatedCost)
                || Invalid(r.Shortfall) || r.Shortfall > r.EstimatedCost || Declined))
            throw new InvalidDataException("Invalid SOM spending policy or repair history.");
        return this with { Expenses = Array.AsReadOnly(Expenses.ToArray()) };
    }

    internal DistrictBudget ForMonth(int month) => Month == month ? this : this with
    {
        Month = month, Supplement = 0, Spent = 0, Request = null, Declined = false
    };
}

public sealed partial class CampaignState
{
    private readonly AdministrationSettings _administration = new();
    public AdministrationSettings Administration
    {
        get => _administration;
        init
        {
            static bool Invalid(double weight) => !double.IsFinite(weight) || weight < 0;
            if (Invalid(value.CoordinationCost) || Invalid(value.OverloadSlope)
                || Invalid(value.BaseResponseHours) || value.BaseResponseHours == 0
                || value.Weights.Values.Any(Invalid))
                throw new ArgumentOutOfRangeException(nameof(value), "Invalid administrative balance settings.");
            _administration = value;
        }
    }
    internal DateTimeOffset ScenarioEpoch { get; set; } = StartingScenarios.Founding.EpochUtc!.Value;

    private int CampaignMonth
    {
        get
        {
            var date = ScenarioCalendar.AtGameHour(ScenarioEpoch, Meta.GameTimeHours);
            return date.Year * 100 + date.Month;
        }
    }

    public OfficeWorkload? Workload(Guid officeId)
    {
        var host = Offices().FirstOrDefault(o => o.Host.Id == officeId).Host;
        return host == null ? null : Workload(host, Network());
    }

    private OfficeWorkload Workload(BuildingInstance host, AdministrationNetwork network)
    {
        double infrastructure = 0;
        foreach (var region in host.ClaimedRegions)
            foreach (var building in Buildings(region))
                if (_registry.TryGet(building.DefId, out var def) && def != null)
                    infrastructure += Administration.Weights.GetValueOrDefault(def.Category, 1);
        var coordination = host.Office!.HeadquartersId == null
            ? Offices().Count(o => o.Host.Office!.HeadquartersId == host.Id) * Administration.CoordinationCost : 0;
        var capacity = network.Capacity(host);
        var excess = capacity > 0 ? Math.Max(0, (infrastructure + coordination) / capacity - 1) : 0;
        return new OfficeWorkload(infrastructure, coordination, capacity, capacity <= 0 ? null
            : Administration.BaseResponseHours * (1 + Administration.OverloadSlope * excess));
    }

    private (ulong Region, BuildingInstance Host) Headquarters(Guid officeId)
    {
        var office = Offices().FirstOrDefault(o => o.Host.Id == officeId);
        return office.Host?.Office?.HeadquartersId is Guid parent
            ? Offices().FirstOrDefault(o => o.Host.Id == parent) : office;
    }

    public DistrictBudget? BudgetFor(Guid officeId)
    {
        var hq = Headquarters(officeId).Host;
        if (hq == null) return null;
        var live = (hq.Budget ?? new DistrictBudget()).ForMonth(CampaignMonth);
        if (officeId == hq.Id) return live;
        var (region, host) = Offices().Single(o => o.Host.Id == officeId);
        var network = Network();
        return host.Office!.Isolation is { } policy && !network.Covers(hq.Id, region)
            && !network.Delegated.Contains(officeId) ? policy.Apply(live) : live;
    }

    public (bool Success, string Message) SetDistrictPolicy(Guid officeId, double monthlyLimit,
        bool technicalRepairs, bool environmentalRepairs)
    {
        var budget = BudgetFor(officeId);
        if (budget == null || monthlyLimit < 0 || !double.IsFinite(monthlyLimit + budget.Supplement))
            return (false, "Choose an office and a valid monthly limit.");
        return UpdateBudget(officeId, budget with
        {
            MonthlyLimit = monthlyLimit, TechnicalRepairs = technicalRepairs,
            EnvironmentalRepairs = environmentalRepairs, Declined = false, Request = null
        }, $"SOM monthly limit {monthlyLimit:N0} cr");
    }

    public (bool Success, string Message) SetServicePolicy(Guid officeId, bool preventive,
        bool upgrades, bool rebuilds, bool restock)
    {
        var budget = BudgetFor(officeId);
        if (budget == null) return (false, "Choose an administrative office.");
        return UpdateBudget(officeId, budget with
        {
            Preventive = preventive, Upgrades = upgrades, Rebuilds = rebuilds,
            Restock = restock, Declined = false, Request = null
        }, "District service permissions updated.");
    }

    public (bool Success, string Message) GrantSupplement(Guid officeId, double amount)
    {
        var budget = BudgetFor(officeId);
        if (budget == null || amount <= 0 || !double.IsFinite(budget.MonthlyLimit + budget.Supplement + amount))
            return (false, "Choose an office and a positive supplement.");
        return UpdateBudget(officeId, budget with
        {
            Supplement = budget.Supplement + amount, Declined = false, Request = null
        }, $"Added {amount:N0} cr to this month's limit.");
    }

    public (bool Success, string Message) DeclineRequest(Guid officeId)
    {
        var budget = BudgetFor(officeId);
        if (budget?.Request == null) return (false, "No pending repair request.");
        return UpdateBudget(officeId, budget with { Request = null, Declined = true },
            "Further funding requests muted until next month or policy change.");
    }

    private (bool Success, string Message) UpdateBudget(Guid officeId, DistrictBudget budget, string message)
    {
        var (region, host) = Headquarters(officeId);
        // Freeze the old instructions before replacing them, even between ticks.
        var network = Network(assignUnclaimed: true);
        if (officeId != host.Id && !network.Direct.ContainsKey(officeId) && !network.Delegated.Contains(officeId))
            return (false, "Restore SOM contact before changing policy.");
        host.Budget = budget;
        Touch(region);
        return (true, message);
    }

    private void ProcessDistrictService(AdministrationNetwork network, double hours)
    {
        var headquarters = Offices().Where(o => o.Host.Office!.HeadquartersId == null && o.Host.Budget != null)
            .ToDictionary(o => o.Host.Id, o => o.Host);
        if (headquarters.Count == 0) return;
        var month = CampaignMonth;
        foreach (var hq in headquarters.Values) hq.Budget = hq.Budget!.ForMonth(month);
        var blocked = new Dictionary<Guid, (int Count, double Cost)>();
        var workloads = new Dictionary<Guid, OfficeWorkload>();

        // Both simulation tiers settle in the same region and installation order.
        // Check the live balance again for every bill, including siblings sharing a SOM.
        foreach (var region in _developed)
        {
            if (!network.Owners.TryGetValue(region, out var owner) || !network.Working(owner.Id)
                || !headquarters.TryGetValue(owner.Office!.HeadquartersId ?? owner.Id, out var hq)) continue;
            foreach (var building in Buildings(region).OrderBy(b => b.Id))
            {
                var policy = owner.Office!.Isolation;
                var authorized = policy?.Apply(hq.Budget!) ?? hq.Budget!;
                var job = NextService(building, authorized);
                if (job == null)
                {
                    if (building.Service.Pending != null)
                        building.Service = building.Service with { Pending = null };
                    continue;
                }
                if (!workloads.TryGetValue(owner.Id, out var work))
                    workloads[owner.Id] = work = Workload(owner, network);
                var previous = building.Service.Pending;
                var repair = job is ServiceKind.Repair or ServiceKind.Rebuild;
                var elapsed = repair ? Math.Clamp(Meta.GameTimeHours - building.Failure!.StartedGameHour, 0, hours) : hours;
                var progress = repair ? building.Failure!.ResponseProgress
                    : previous?.Kind == job ? previous.Progress : 0;
                progress = Math.Min(1, progress + elapsed / work.ResponseHours!.Value);
                if (repair) building.Failure!.ResponseProgress = progress;
                string? reason = null;
                if (progress >= 1 - 1e-9)
                {
                    var budget = hq.Budget!;
                    var cost = ServiceCost(building, job.Value)["credits"];
                    if (policy != null && cost > authorized.Remaining)
                        reason = "isolated spending limit";
                    else if (cost > budget.Remaining)
                    {
                        var waiting = blocked.GetValueOrDefault(hq.Id);
                        blocked[hq.Id] = (waiting.Count + 1, waiting.Cost + cost);
                        reason = "district budget";
                    }
                    else
                    {
                        void Charge(double paid)
                        {
                            var cause = job == ServiceKind.Repair ? building.Failure!.Cause : job.ToString()!;
                            var expense = new RepairExpense(Meta.GameTimeHours, owner.Id, building.Id, cause, paid,
                                repair ? null : Meta.GameTimeHours);
                            hq.Budget = budget with
                            {
                                Spent = budget.Spent + paid,
                                Expenses = Array.AsReadOnly(budget.Expenses.Append(expense).ToArray())
                            };
                        }
                        var result = PerformService(region, building, job.Value, Charge);
                        if (result.Success) continue;
                        reason = result.Message;
                        if (previous?.Blocked != reason)
                            MaintenanceNotice?.Invoke($"{job} blocked · {DisplayName(building)} · {reason}");
                    }
                }
                building.Service = building.Service with { Pending = new(job.Value, progress, reason) };
            }
        }
        ServiceLines(network, headquarters, blocked, workloads, hours);
        foreach (var hq in headquarters.Values)
        {
            var budget = hq.Budget!;
            var (count, cost) = blocked.GetValueOrDefault(hq.Id);
            var request = count == 0 || budget.Declined ? null
                : new FundingRequest(count, cost, cost - budget.Remaining);
            if (request == budget.Request) continue;
            hq.Budget = budget with { Request = request };
            if (request != null && budget.Request == null)
                MaintenanceNotice?.Invoke($"SOM {hq.Id.ToString("N")[..8]} · {count} operations need {cost:N0} cr"
                    + $" · {request.Shortfall:N0} cr above monthly limit");
        }
    }
}

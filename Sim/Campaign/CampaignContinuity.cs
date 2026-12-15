using Sim.Buildings;

namespace Sim.Campaign;

public enum AdministrationStatus { Operational, Degraded, Suspended, Dissolved }

// A disconnected office retains authority, never a separate balance or expense ledger.
public sealed record LocalPolicy(int Month, double MonthlyLimit, double Supplement,
    bool TechnicalRepairs, bool EnvironmentalRepairs, bool Preventive, bool Upgrades, bool Rebuilds, bool Restock)
{
    internal static LocalPolicy Capture(DistrictBudget budget) => new(budget.Month, budget.MonthlyLimit,
        budget.Supplement, budget.TechnicalRepairs, budget.EnvironmentalRepairs, budget.Preventive,
        budget.Upgrades, budget.Rebuilds, budget.Restock);

    internal DistrictBudget Apply(DistrictBudget live) => live with
    {
        MonthlyLimit = Math.Min(MonthlyLimit, live.MonthlyLimit),
        Supplement = Month == live.Month ? Math.Min(Supplement, live.Supplement) : 0,
        TechnicalRepairs = TechnicalRepairs, EnvironmentalRepairs = EnvironmentalRepairs,
        Preventive = Preventive, Upgrades = Upgrades, Rebuilds = Rebuilds, Restock = Restock,
        Request = null
    };

    internal bool IsValid => Month is >= 101 and <= 999912 && Month % 100 is >= 1 and <= 12
        && MonthlyLimit >= 0 && Supplement >= 0 && double.IsFinite(MonthlyLimit + Supplement);
}

public sealed partial class CampaignState
{
    // Resolve local operations only after permanent coverage has reached its fixed point.
    // Neither autonomy nor a mandate adds edges to the coverage graph.
    private void ResolveContinuity(AdministrationNetwork network,
        (ulong Region, BuildingInstance Host)[] offices, bool commit)
    {
        var roots = offices.Where(o => o.Host.Office!.HeadquartersId == null)
            .ToDictionary(o => o.Host.Id, o => o.Host);
        foreach (var (region, host) in offices)
        {
            var office = host.Office!;
            if (office.HeadquartersId is not Guid parent || !roots.TryGetValue(parent, out var hq)) continue;
            var disconnected = !network.Covers(parent, region);
            var ready = CanOperate(host) && office.Staff is { Unpaid: false };
            var delegated = disconnected && ready && office.DelegateId != null
                && network.Districts.ContainsKey(parent);
            if (disconnected && ready)
            {
                if (delegated) network.Delegated.Add(host.Id);
                else network.Autonomous.Add(host.Id);
            }
            if (!commit) continue;
            var policy = disconnected && !delegated
                ? office.Isolation ?? LocalPolicy.Capture((hq.Budget ?? new DistrictBudget()).ForMonth(CampaignMonth))
                : null;
            var mandate = delegated ? office.DelegateId : null;
            if (policy != office.Isolation || mandate != office.DelegateId)
                host.Office = office with { Isolation = policy, DelegateId = mandate };
        }
    }

    public AdministrationStatus OfficeStatus(ulong region, Guid id)
    {
        if (!Buildings(region).Any(b => b.Id == id && b.Office != null)) return AdministrationStatus.Dissolved;
        var network = Network();
        if (network.Direct.ContainsKey(id)) return AdministrationStatus.Operational;
        return network.Working(id) ? AdministrationStatus.Degraded : AdministrationStatus.Suspended;
    }

    public (bool Success, string Message) SetTemporaryDelegate(Guid headquartersId, Guid officeId, bool enabled)
    {
        var (region, host) = Offices().FirstOrDefault(o => o.Host.Id == officeId);
        if (host?.Office is not { } office || office.HeadquartersId != headquartersId)
            return (false, "Select an existing local office belonging to this SOM.");
        var network = Network();
        if (enabled && (!network.Autonomous.Contains(officeId) || !network.Districts.ContainsKey(headquartersId)))
            return (false, "Requires an isolated working office and an active SOM.");
        if (!enabled && office.DelegateId == null) return (false, "No temporary delegate.");
        host.Office = office with { DelegateId = enabled ? office.SpecialistId : null };
        Touch(region);
        return (true, enabled ? "Local administrator appointed as SOM delegate." : "Temporary delegation ended.");
    }
}

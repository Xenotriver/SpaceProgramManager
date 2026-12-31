using System.Text.Json.Serialization;

namespace Sim.Campaign;

// A null policy leaves dispatch entirely manual. Lower priority loads stop
// first. Every tier waits for the same, higher restart threshold.
public sealed record PowerReserve(int ReservePercent = 20, int ResumePercent = 40, int ProtectedThrough = 1)
{
    internal bool Valid => ReservePercent is > 0 and < 100 && ResumePercent > ReservePercent
        && ResumePercent <= 100 && ProtectedThrough is >= 0 and < 4;

    internal double Floor(Battery cell, int priority) => priority <= ProtectedThrough ? 0 :
        cell.CapacityKwh * (ReservePercent + (ResumePercent - ReservePercent) *
            (priority - ProtectedThrough - 1.0) / (4 - ProtectedThrough)) / 100;

    internal double Restart(Battery cell) => cell.CapacityKwh * ResumePercent / 100;

    internal int? Cutoff(Battery cell)
    {
        if (cell.CapacityKwh == 0 || cell.EnergyKwh >= Restart(cell)) return null;
        for (int p = ProtectedThrough + 1; p <= 4; p++)
            if (cell.EnergyKwh <= Floor(cell, p) || cell.RestrictedFrom <= p) return p;
        return null;
    }
}

public enum ReserveReason { LowCharge, Recharged, PolicyChanged }
public sealed record ReserveDecision(double Hour, ulong Hex, double ChargeKwh, int? FromPriority, ReserveReason Reason);

public sealed partial class CampaignState
{
    public (bool Success, string Message) SetPowerReserve(Guid officeId, PowerReserve? reserve)
    {
        if (BudgetFor(officeId) is not { } budget || reserve is { Valid: false })
            return (false, "Choose an office and a restart threshold above the reserve.");
        return UpdateBudget(officeId, budget with { Power = reserve }, "SOM power permissions updated.");
    }

    private void ConfigureReserves(PowerGrid grid)
    {
        grid.Reserves.Clear();
        if (grid.Batteries.Count == 0 || _officeCount == 0) return;
        var roots = Offices().Where(o => o.Host.Office!.HeadquartersId == null)
            .ToDictionary(o => o.Host.Id, o => o.Host.Budget?.Power);
        var network = Network();
        foreach (var hex in grid.Batteries.Keys)
        {
            if (!network.Owners.TryGetValue(SurfaceRegion(hex), out var owner) || !network.Working(owner.Id)) continue;
            var office = owner.Office!;
            var policy = office.Isolation is { } isolated && network.Autonomous.Contains(owner.Id)
                ? isolated.Power : roots.GetValueOrDefault(office.HeadquartersId ?? owner.Id);
            if (policy != null) grid.Reserves.Add(hex, policy);
        }
    }
}

public sealed partial class PowerGrid
{
    public const int DecisionLimit = 100;
    public List<ReserveDecision> Decisions { get; init; } = [];
    private readonly HashSet<ulong> _limitedSources = [];
    private readonly Dictionary<ulong, int> _rejectedTiers = [];
    internal Dictionary<ulong, PowerReserve> Reserves { get; } = [];
    [JsonIgnore] public bool ReserveLimited { get; private set; }

    private double GenerationFor(ulong hex, int priority)
    {
        var available = _available.GetValueOrDefault(hex);
        if (available <= 0 || !Reserves.TryGetValue(hex, out var policy)) return available;
        var cell = Batteries[hex];
        if (!(policy.Cutoff(cell) <= priority)) return available;
        ReserveLimited = true;
        // Reserve only what this battery can accept. Surplus can travel.
        var recharge = (policy.Restart(cell) - cell.EnergyKwh) / (cell.Efficiency * _hours);
        return Math.Max(0, available - Math.Min(cell.MaxKw, recharge));
    }

    private double DischargeFor(ulong hex, Battery cell, int priority)
    {
        double Output(double energy) => Math.Min(cell.MaxKw - _discharged.GetValueOrDefault(hex),
            energy * cell.Efficiency / _hours);
        var available = Output(cell.EnergyKwh);
        if (!Reserves.TryGetValue(hex, out var policy) || priority <= policy.ProtectedThrough) return available;
        var permitted = policy.Cutoff(cell) <= priority ? 0 : Output(Math.Max(0, cell.EnergyKwh - policy.Floor(cell, priority)));
        if (permitted < available)
        {
            ReserveLimited = true;
            _limitedSources.Add(hex);
        }
        return permitted;
    }

    private void SettleReserve(ulong hex, Battery cell, double? endHour)
    {
        var policy = Reserves.GetValueOrDefault(hex);
        var next = policy?.Cutoff(cell);
        // A whole load may have been rejected just above its floor. Keep the
        // tier off through a small recharge instead of cycling every tick.
        if (policy != null && cell.EnergyKwh < policy.Restart(cell) && _rejectedTiers.TryGetValue(hex, out int tier))
            next = Math.Min(next ?? tier, tier);
        if (next == cell.RestrictedFrom) return;
        var reason = policy == null || cell.RestrictedFrom <= policy.ProtectedThrough ? ReserveReason.PolicyChanged
            : next == null ? ReserveReason.Recharged : ReserveReason.LowCharge;
        cell.RestrictedFrom = next;
        if (endHour is not { } hour) return;
        if (Decisions.Count == DecisionLimit) Decisions.RemoveAt(0);
        Decisions.Add(new(hour, hex, cell.EnergyKwh, next, reason));
    }
}

using Sim.Buildings;
using Sim.Hardware;

namespace Sim.Campaign;

public enum SimulationTier { Observed, Background, OnDemand }

public sealed record ScheduledPause(double GameHour, string BodyKey, ulong Region, Guid BuildingId, bool Paused);

public sealed partial class AgencyCampaign
{
    public List<ScheduledPause> ScheduledPauses { get; init; } = new();
}

/// <summary>One fixed-step timeline for every developed region, independent of the renderer.</summary>
public sealed class AgencySimulation
{
    private readonly AgencyCampaign _agency;
    private readonly SortedDictionary<string, CampaignState> _states = new(StringComparer.Ordinal);
    public bool Busy { get; private set; }
    public event Action<string, string>? Notified;

    public AgencySimulation(AgencyCampaign agency, IReadOnlyDictionary<string, CampaignState> states)
    {
        _agency = agency;
        var staff = new HashSet<Guid>();
        foreach (var key in agency.Bodies.Keys)
        {
            var state = states[key];
            state.ScenarioEpoch = agency.EpochUtc;
            state.ValidateAdministration();
            if (state.Specialists.Any(person => !staff.Add(person.Id)))
                throw new InvalidDataException("Specialist assigned on multiple bodies.");
            _states.Add(key, state);
            if (key == "earth") agency.EarthTerrain = state.TerminalSite;
            state.MaintenanceNotice += message => Notified?.Invoke(key, message);
            Refresh(key);
            state.ValidateSurfaceCargo();
        }
        foreach (var pending in agency.PendingEvents)
            pending.BodyKey ??= agency.ActiveBodyKey;
        agency.FreightSite = (key, hex) => _states[key].FreightComplex(hex);
        agency.FlightClock = hours => Advance(hours);
    }

    public SimulationTier Tier(string body, ulong region)
    {
        var state = _states[body];
        if (body == _agency.ActiveBodyKey && region == state.Meta.ActiveRegionIndex)
            return SimulationTier.Observed;
        return state.BuildingCount(region) > 0 ? SimulationTier.Background : SimulationTier.OnDemand;
    }

    private void Refresh(string key)
    {
        var state = _states[key];
        _agency.ApplyToBodyMeta(key, state.Meta);
        state.Random.State = _agency.RngState;
    }

    private void Capture(string key) =>
        _agency.CaptureFromBodyMeta(key, _states[key].Meta, updateClockAndView: false);

    public TickReport Advance(double hours)
    {
        if (!double.IsFinite(hours) || hours <= 0) return TickReport.None;
        if (Busy) throw new InvalidOperationException("Nested campaign step.");
        Busy = true;
        try
        {
            Capture(_agency.ActiveBodyKey);
            var steps = 0;
            var completed = 0;
            var idled = 0;
            var arrived = 0;
            var developed = new List<string>(_states.Count);
            var partCapacity = new Dictionary<(string, ulong), double>();
            for (var remaining = hours; remaining > 1e-9; steps++)
            {
                var step = Math.Min(remaining, CampaignState.MaxTickHours);
                developed.Clear();
                partCapacity.Clear();
                foreach (var (key, state) in _states)
                {
                    Refresh(key);
                    var report = state.Step(step, settleAgency: false);
                    completed += report.Completed;
                    idled += report.Idled;
                    arrived += report.Arrived;
                    if (report.Arrived > 0) Notified?.Invoke(key, $"Rovers arrived: {report.Arrived}");
                    if (report.Completed > 0) Notified?.Invoke(key, $"Construction completed: {report.Completed}");
                    Capture(key);
                    var body = _agency.Body(key);
                    body.PartFactoryOperational = false;
                    if (state.DevelopedRegions.Count > 0) developed.Add(key);
                    foreach (var region in state.DevelopedRegions)
                    {
                        foreach (var b in state.Buildings(region))
                            if (b.DefId == EngineFactoryState.BuildingId && b.Status == BuildingStatus.Operational && !b.Paused)
                            {
                                var site = (key, (ulong)b.ParentHex);
                                partCapacity[site] = Math.Max(partCapacity.GetValueOrDefault(site), b.Capacity);
                                body.PartFactoryOperational |= b.Capacity > 0;
                            }
                    }
                }

                _agency.AdvanceProductionAtCapacity(step, (key, hex) => partCapacity.GetValueOrDefault((key, hex)));
                _agency.AdvanceSupply();
                if (Math.Floor(_agency.GameTimeHours) > Math.Floor(_agency.GameTimeHours - step))
                    foreach (var state in _states.Values) state.PlanSupply(_agency);
                foreach (var key in _states.Keys)
                    if (_agency.Body(key).Manager is not null) RunManager(key);

                // One agency decision per cooldown. Select its location independently of the view.
                var origin = developed.Count == 0 ? _states.Keys.First()
                    : developed[(int)(_agency.RngState % (ulong)developed.Count)];
                Refresh(origin);
                var owner = _states[origin];
                owner.SettleExpiredContracts();
                if (owner.TryRaiseRandomEvent(owner.DevelopedRegions).Status == EventActionStatus.Raised)
                {
                    var pending = owner.Meta.PendingEvents[^1];
                    pending.BodyKey = origin;
                    Notified?.Invoke(origin, $"{pending.DefId} needs a decision");
                }
                Capture(origin);
                DispatchDueOperations();
                remaining -= step;
            }

            foreach (var key in _states.Keys) Refresh(key);
            return new TickReport(hours, steps, completed, idled, arrived);
        }
        finally { Busy = false; }
    }

    private void DispatchDueOperations()
    {
        if (_agency.ScheduledPauses.Count == 0) return;
        foreach (var op in _agency.ScheduledPauses.Where(op => op.GameHour <= _agency.GameTimeHours)
                     .OrderBy(op => op.GameHour).ToArray())
        {
            _agency.ScheduledPauses.Remove(op);
            var state = _states[op.BodyKey];
            var building = state.Buildings(op.Region).FirstOrDefault(b => b.Id == op.BuildingId);
            var ok = building is not null && state.TrySetPaused(op.Region, building, op.Paused, out _);
            Notified?.Invoke(op.BodyKey, ok ? $"{building!.DefId} {(op.Paused ? "paused" : "resumed")}"
                : "Scheduled operation skipped: installation unavailable");
        }
    }

    public EventActionResult ResolveEvent(string id, string choice)
    {
        var active = _agency.ActiveBodyKey;
        Capture(active);
        var key = _agency.PendingEvents.FirstOrDefault(e => e.Id == id)?.BodyKey ?? active;
        Busy = true;
        try
        {
            Refresh(key);
            var result = _states[key].TryResolveEvent(id, choice);
            Capture(key);
            foreach (var body in _states.Keys) Refresh(body);
            return result;
        }
        finally { Busy = false; }
    }

    public void RunManager(string key)
    {
        var state = _states[key];
        if (_agency.Body(key).Manager is not { } manager
            || state.Buildings(manager.Region).FirstOrDefault(building => building.Id == manager.FactoryId
                && building.Status == BuildingStatus.Operational && !building.Paused) is not { } plant
            || state.Factory(manager.FactoryId) is not { } factory
            || factory.ToolingPresetId != manager.PresetId)
            return;
        Refresh(key);
        var hex = (ulong)plant.ParentHex;
        var body = _agency.Body(key);
        if (body.Counts(EquipmentKind.Engine, hex).GetValueOrDefault(manager.PresetId) > 0
            && !_agency.EngineQualifications.Any(test => test.BodyKey == key
                && test.PresetId == manager.PresetId && test.Outcome == EngineTestOutcome.Nominal))
        {
            var last = _agency.EngineQualifications.LastOrDefault(test =>
                test.BodyKey == key && test.PresetId == manager.PresetId);
            if ((last is null || state.Meta.GameTimeHours >= last.GameHour + 24)
                && _agency.TryQualifyEngine(key, manager.PresetId, out var reason, hex))
            {
                Refresh(key);
                Notified?.Invoke(key, reason);
            }
        }
        if (body.Counts(EquipmentKind.Engine, hex).GetValueOrDefault(manager.PresetId)
            + factory.Queue.Count(order => order.PresetId == manager.PresetId) < 2)
            state.TryQueueEngine(manager.Region, manager.FactoryId, manager.PresetId, out _);
        Capture(key);
    }
}

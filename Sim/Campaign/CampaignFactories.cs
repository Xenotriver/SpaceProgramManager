using Sim.Buildings;
using Sim.Hardware;

namespace Sim.Campaign;

public sealed record EngineReservation(int Credits, int Metals);

// While reserved, RemainingHours is an estimate for older readers. Absence of
// a reservation denotes committed work, including all pre-M7.C11 orders.
public sealed record EngineProductionOrder(string PresetId, double RemainingHours,
    EngineReservation? Reservation = null);

public sealed class EngineFactoryState
{
    public const string BuildingId = "engine_factory";
    public const int QueueCapacity = 8;
    public const int LearningUnits = 10;
    public string? ToolingPresetId { get; internal set; }
    public int CompletedWithTooling { get; internal set; }

    internal List<EngineProductionOrder> Orders { get; } = new();
    public IReadOnlyList<EngineProductionOrder> Queue { get; }

    public EngineFactoryState() => Queue = Orders.AsReadOnly();
}

public sealed partial class CampaignState
{
    public IReadOnlyList<EnginePreset> ProductionDesigns =>
        EnginePresetCatalogue.All.Concat(Meta.Designs).ToArray();

    public EnginePreset? ResolveEngine(string? id) => Meta.ResolveEngine(id);

    internal static EnginePreset? CustomPreset(EngineDesign design, int revision)
    {
        if (!Enum.IsDefined(design.Architecture) || !Enum.IsDefined(design.Nozzle)
            || !Enum.IsDefined(design.Grain) || !Enum.IsDefined(design.ChamberMode)
            || !Enum.IsDefined(design.Quality) || design.ThrustCurve?.Any(p => p == null) == true)
            return null;
        var normalized = design.Normalized();
        if (normalized with { ThrustCurve = design.ThrustCurve } != design
            || !(normalized.ThrustCurve ?? []).SequenceEqual(design.ThrustCurve ?? [])) return null;
        var snapshot = normalized with
        {
            ThrustCurve = normalized.ThrustCurve == null ? null : Array.AsReadOnly(normalized.ThrustCurve.ToArray())
        };
        var performance = EngineEvaluator.Evaluate(snapshot with { TestAltitudeKm = 0 });
        if (!performance.CanRunTest || !double.IsFinite(performance.DryMassKg)
            || performance.DryMassKg is <= 0 or > 100000) return null;
        var units = (int)Math.Ceiling(performance.DryMassKg / 10);
        return new EnginePreset($"custom-v{revision}", $"Custom v{revision}", snapshot,
            50000 + 5000 * units, 4 + units, 6 + units);
    }

    public EnginePreset? ReleaseDesign(EngineDesign design)
    {
        var preset = CustomPreset(design, Meta.Designs.Count + 1);
        if (preset == null) return null;
        var existing = Meta.Designs.FirstOrDefault(p =>
            p.Design with { ThrustCurve = design.ThrustCurve } == design
            && (p.Design.ThrustCurve ?? []).SequenceEqual(design.ThrustCurve ?? []));
        if (existing != null) return existing;
        Meta.Designs.Add(preset);
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        return preset;
    }

    public EngineFactoryState? Factory(Guid installationId) => Meta.EngineFactories.GetValueOrDefault(installationId);

    public IReadOnlyDictionary<string, long> EngineInventory => Meta.EngineInventory;

    public static (int Credits, int Metals) ToolingCost(EnginePreset preset) =>
        ((int)Math.Ceiling(preset.Credits * 0.25), (int)Math.Ceiling(preset.Metals * 0.5));

    public static double ProductionHours(EnginePreset preset, int completed) =>
        preset.Hours * (1.0 - 0.025 * Math.Min(Math.Max(completed, 0), EngineFactoryState.LearningUnits));

    public bool TryInstallEngineTooling(ulong regionIndex, Guid installationId, string presetId, out string message)
    {
        var building = Buildings(regionIndex).FirstOrDefault(candidate => candidate.Id == installationId
            && candidate.DefId == EngineFactoryState.BuildingId);
        if (building is null || building.Status is not (BuildingStatus.Operational or BuildingStatus.Idle))
        {
            message = "A completed engine factory in this region is required.";
            return false;
        }

        var preset = Meta.ResolveEngine(presetId);
        if (preset is null)
        {
            message = $"Unknown engine preset: {presetId}";
            return false;
        }
        if (preset.RequiredTech is { } toolingTech && !IsTechUnlocked(toolingTech))
        {
            message = $"Requires tech: {toolingTech}.";
            return false;
        }

        var state = Factory(installationId);
        if (state?.ToolingPresetId == preset.Id)
        {
            message = "This tooling is already installed.";
            return false;
        }
        if (state?.Queue.Count > 0)
        {
            message = "Finish or cancel all orders before changing tooling.";
            return false;
        }

        var cost = ToolingCost(preset);
        if (!TryPay(new Dictionary<string, double> { ["credits"] = cost.Credits, ["metals"] = cost.Metals }, out message, (ulong)building.ParentHex,
            Meta.Economy == null ? null : ProductionStores((ulong)building.ParentHex).ToArray(), reason: "Tooling", installation: building.Id))
            return false;

        state ??= new EngineFactoryState();
        Meta.EngineFactories[installationId] = state;
        state.ToolingPresetId = preset.Id;
        state.CompletedWithTooling /= 2;
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        message = $"Installed {preset.Name} tooling.";
        return true;
    }

    public bool TryQueueEngine(ulong regionIndex, Guid installationId, string presetId, out string message)
    {
        var factory = Buildings(regionIndex).FirstOrDefault(building => building.Id == installationId
            && building.DefId == EngineFactoryState.BuildingId);
        if (factory is null || factory.Status is not (BuildingStatus.Operational or BuildingStatus.Idle))
        {
            message = "A completed engine factory in this region is required.";
            return false;
        }

        if (Meta.Economy is { } body && !body.CanHandle((ulong)factory.ParentHex))
        {
            message = "Open a receiving store at the factory site first.";
            return false;
        }
        var preset = Meta.ResolveEngine(presetId);
        if (preset is null)
        {
            message = $"Unknown engine preset: {presetId}";
            return false;
        }
        if (preset.RequiredTech is { } productionTech && !IsTechUnlocked(productionTech))
        {
            message = $"Requires tech: {productionTech}.";
            return false;
        }

        var state = Factory(installationId);
        if (state?.Queue.Count >= EngineFactoryState.QueueCapacity)
        {
            message = "The factory queue is full.";
            return false;
        }
        if (state?.ToolingPresetId != preset.Id)
        {
            message = "Install tooling for this engine before queueing.";
            return false;
        }

        if (!TryPay(new Dictionary<string, double> { ["credits"] = preset.Credits, ["metals"] = preset.Metals }, out message, (ulong)factory.ParentHex,
            Meta.Economy == null ? null : ProductionStores((ulong)factory.ParentHex).ToArray(), reason: "Engine production", installation: factory.Id))
            return false;

        state.Orders.Add(new EngineProductionOrder(preset.Id, ProductionHours(preset, state.CompletedWithTooling),
            new EngineReservation(preset.Credits, preset.Metals)));
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        message = $"Queued {preset.Name}.";
        return true;
    }

    public bool TryCancelEngineQueue(ulong regionIndex, Guid installationId)
    {
        if (!Buildings(regionIndex).Any(building => building.Id == installationId
                && building.DefId == EngineFactoryState.BuildingId))
            return false;

        if (Factory(installationId) is not { Queue.Count: > 0 } state)
            return false;

        var hex = (ulong)Buildings(regionIndex).First(b => b.Id == installationId).ParentHex;
        var metals = state.Orders.Sum(o => o.Reservation?.Metals ?? 0);
        if (Meta.Economy is { } body)
        {
            if (metals > 0 && !ProductionStores(hex).Any(s => s.TryChange([new("metals", metals)],
                "Engine refund", installationId, new(MaterialPlace.External, hex, installationId))))
                return false;
        }
        else if (metals > 0) Meta.Stockpile["metals"] = Meta.Stockpile.GetValueOrDefault("metals") + metals;
        Meta.Credits += state.Orders.Sum(o => o.Reservation?.Credits ?? 0);
        state.Orders.Clear();
        if (state.ToolingPresetId is null)
            Meta.EngineFactories.Remove(installationId);
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        return true;
    }

    private bool HasFactoryWork(BuildingInstance building) => HasEngineOrders(building)
        || Meta.Economy is { } body && body.PartOrders.Any(o => body.Site(o.Hex) == (ulong)building.ParentHex);

    private bool HasEngineOrders(BuildingInstance building) =>
        building.DefId == EngineFactoryState.BuildingId
        && Meta.EngineFactories.TryGetValue(building.Id, out var factory) && factory.Orders.Count > 0;

    private void AdvanceFactory(Guid installationId, double hours, ulong hex = 0)
    {
        if (!Meta.EngineFactories.TryGetValue(installationId, out var factory))
            return;

        while (hours > 0 && factory.Orders.Count > 0)
        {
            var order = factory.Orders[0];
            var count = Meta.EngineInventory.GetValueOrDefault(order.PresetId);
            if (count == long.MaxValue || Meta.Economy?.CanHandle(hex) == false) return;

            if (order.Reservation != null)
            {
                var preset = Meta.ResolveEngine(order.PresetId)!;
                order = new EngineProductionOrder(preset.Id, ProductionHours(preset, factory.CompletedWithTooling));
            }
            if (order.RemainingHours - hours > 1e-9)
            {
                factory.Orders[0] = order with { RemainingHours = order.RemainingHours - hours };
                return;
            }

            if (Meta.Economy is { } body) body.Register(EquipmentKind.Engine, order.PresetId, hex);
            else Meta.EngineInventory[order.PresetId] = count + 1;
            factory.Orders.RemoveAt(0);
            if (factory.ToolingPresetId == order.PresetId && factory.CompletedWithTooling < EngineFactoryState.LearningUnits)
                factory.CompletedWithTooling++;
            hours -= order.RemainingHours;
            if (hours < 1e-9) break; // Rounding residue must not consume the next reservation.
        }

        if (factory.Orders.Count == 0 && factory.ToolingPresetId is null)
            Meta.EngineFactories.Remove(installationId);
    }
}

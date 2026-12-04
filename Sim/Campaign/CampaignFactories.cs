using Sim.Buildings;
using Sim.Hardware;

namespace Sim.Campaign;

public sealed record EngineProductionOrder(string PresetId, double RemainingHours);

public sealed class EngineFactoryState
{
    public const string BuildingId = "engine_factory";
    public const int QueueCapacity = 8;

    internal List<EngineProductionOrder> Orders { get; } = new();
    public IReadOnlyList<EngineProductionOrder> Queue { get; }

    public EngineFactoryState() => Queue = Orders.AsReadOnly();
}

public sealed partial class CampaignState
{
    public EngineFactoryState? Factory(Guid installationId) => Meta.EngineFactories.GetValueOrDefault(installationId);

    public IReadOnlyDictionary<string, long> EngineInventory => Meta.EngineInventory;

    public bool TryQueueEngine(ulong regionIndex, Guid installationId, string presetId, out string message)
    {
        var factory = Buildings(regionIndex).FirstOrDefault(building => building.Id == installationId
            && building.DefId == EngineFactoryState.BuildingId);
        if (factory is null || factory.Status is not (BuildingStatus.Operational or BuildingStatus.Idle))
        {
            message = "A completed engine factory in this region is required.";
            return false;
        }

        var preset = EnginePresetCatalogue.Find(presetId);
        if (preset is null)
        {
            message = $"Unknown engine preset: {presetId}";
            return false;
        }

        var state = Factory(installationId);
        if (state?.Queue.Count >= EngineFactoryState.QueueCapacity)
        {
            message = "The factory queue is full.";
            return false;
        }

        if (!TryPay(new Dictionary<string, double> { ["credits"] = preset.Credits, ["metals"] = preset.Metals }, out message))
            return false;

        if (state is null)
        {
            state = new EngineFactoryState();
            Meta.EngineFactories.Add(installationId, state);
        }

        state.Orders.Add(new EngineProductionOrder(preset.Id, preset.Hours));
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        message = $"Queued {preset.Name}.";
        return true;
    }

    public bool TryCancelEngineQueue(ulong regionIndex, Guid installationId)
    {
        if (!Buildings(regionIndex).Any(building => building.Id == installationId
                && building.DefId == EngineFactoryState.BuildingId))
            return false;

        if (!Meta.EngineFactories.Remove(installationId))
            return false;

        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        return true;
    }

    private bool HasEngineOrders(BuildingInstance building) =>
        building.DefId == EngineFactoryState.BuildingId && Meta.EngineFactories.ContainsKey(building.Id);

    private void AdvanceFactory(Guid installationId, double hours)
    {
        if (!Meta.EngineFactories.TryGetValue(installationId, out var factory))
            return;

        while (hours > 0 && factory.Orders.Count > 0)
        {
            var order = factory.Orders[0];
            if (order.RemainingHours - hours > 1e-9)
            {
                factory.Orders[0] = order with { RemainingHours = order.RemainingHours - hours };
                return;
            }

            var count = Meta.EngineInventory.GetValueOrDefault(order.PresetId);
            if (count == long.MaxValue)
                return;

            Meta.EngineInventory[order.PresetId] = count + 1;
            factory.Orders.RemoveAt(0);
            hours -= order.RemainingHours;
        }

        if (factory.Orders.Count == 0)
            Meta.EngineFactories.Remove(installationId);
    }
}

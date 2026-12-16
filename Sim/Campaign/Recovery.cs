using Sim.Buildings;

namespace Sim.Campaign;

public sealed record RecoveryJob(Guid Installation, ulong Hex, double ReadyHour, Dictionary<string, double> Materials);

public sealed partial class AgencyBodyState
{
    public List<RecoveryJob> Recovery { get; init; } = [];

    internal void BeginSalvage(BuildingInstance building, BuildingDef def, double hour)
    {

        var condition = building.Status == BuildingStatus.Destroyed ? .15 : building.HasDamage
            ? 1 - (building.Failure?.Severity ?? .5) : 1;
        var materials = new Dictionary<string, double>();
        foreach (var (id, amount) in def.Cost)
        {
            if (!Resources.Catalogue.TryGetValue(id, out var resource)) continue;
            var recovered = amount * condition * resource.Recovery;
            if (resource.Unit == "units") recovered = Math.Floor(recovered);
            if (recovered > 0) materials.Add(id, recovered);
        }
        if (materials.Count > 0)
            Recovery.Add(new(building.Id, (ulong)building.ParentHex, hour + Math.Max(1, def.BuildTimeHours / 4), materials));
    }

    internal void Recover(double hour)
    {
        for (var i = Recovery.Count - 1; i >= 0; i--)
        {
            var job = Recovery[i];
            if (hour >= job.ReadyHour && At(job.Hex)?.TryChange(job.Materials) == true)
                Recovery.RemoveAt(i);
        }
    }
}

public sealed partial class CampaignState
{
    private bool HasPendingProduction(BuildingInstance building) =>
        Meta.Economy?.Orders.GetValueOrDefault(building.Id) is
            { Stage: not (ProductionStage.Cancelled or ProductionStage.Completed) };
}

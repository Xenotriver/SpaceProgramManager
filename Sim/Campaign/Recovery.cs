using H3;
using Sim.Buildings;
using Sim.Hex;

namespace Sim.Campaign;

public enum RecoveryKind { Legacy, Contents, Structure, Replacement, SurfaceCargo }

public sealed record RecoveryJob(Guid Installation, ulong Hex, double ReadyHour, Dictionary<string, double> Materials)
{
    public RecoveryKind Kind { get; init; }
    // Old v10 jobs only have an absolute deadline. Convert it once on the first step.
    [System.Text.Json.Serialization.JsonInclude]
    public double? RemainingHours { get; internal set; }
    [System.Text.Json.Serialization.JsonInclude]
    public Guid? SpecialistId { get; internal set; }
    [System.Text.Json.Serialization.JsonInclude]
    public bool Paused { get; internal set; }
}

public sealed partial class AgencyBodyState
{
    public List<RecoveryJob> Recovery { get; init; } = [];

    internal void BeginSalvage(BuildingInstance building, BuildingDef def, double hour,
        IReadOnlyDictionary<string, double>? replacement = null)
    {
        var condition = building.Status == BuildingStatus.Destroyed ? .15 : building.HasDamage
            ? 1 - (building.Failure?.Severity ?? .5) : 1;
        if (building.HasDamage && building.Failure is { } failure
            && FailureCatalogue.TryGet(failure.Cause, out var cause) && cause?.Kind == DamageKind.Environmental)
            condition *= .75;

        var materials = new Dictionary<string, double>();
        foreach (var (id, amount) in def.Cost)
        {
            if (!Resources.Catalogue.TryGetValue(id, out var resource)) continue;
            // Only parts present in the original installation can be displaced.
            var removed = replacement == null ? amount : Math.Min(amount, replacement.GetValueOrDefault(id));
            var recovered = removed * condition * resource.Recovery;
            if (resource.Unit == "units") recovered = Math.Floor(recovered);
            if (recovered > 0) materials.Add(id, recovered);
        }
        if (materials.Count == 0) return;
        var work = replacement != null ? 1 : Math.Max(1, def.BuildTimeHours / 4);
        Recovery.Add(new(building.Id, (ulong)building.ParentHex, hour + work, materials)
        {
            Kind = replacement == null ? RecoveryKind.Structure : RecoveryKind.Replacement,
            RemainingHours = work
        });
    }

    internal bool ValidRecovery()
    {
        var batches = new HashSet<(Guid, RecoveryKind)>();
        foreach (var job in Recovery)
            if (job.Installation == Guid.Empty || !Enum.IsDefined(job.Kind) || job.SpecialistId == Guid.Empty
                || job.RemainingHours is { } work && (!double.IsFinite(work) || work < 0)
                || job.Kind != RecoveryKind.Legacy &&
                    (job.RemainingHours == null || !batches.Add((job.Installation, job.Kind)))) return false;
        // A legacy warehouse could queue two untyped jobs (contents and structure).
        return Recovery.Where(j => j.Kind == RecoveryKind.Legacy).GroupBy(j => j.Installation)
            .All(g => g.Count() <= 2 && g.Select(j => j.Hex).Distinct().Count() == 1);
    }
}

public sealed partial class CampaignState
{
    private bool HasPendingProduction(BuildingInstance building) =>
        Meta.Economy?.Orders.GetValueOrDefault(building.Id) is
            { Stage: not (ProductionStage.Cancelled or ProductionStage.Completed) }
        || Meta.Economy?.Warehouses.GetValueOrDefault(building.Id)?.Holds.Count > 0;

    private Specialist? RecoverySpecialist(RecoveryJob job, AdministrationNetwork network)
    {
        var region = (ulong)HexGrid.Region(new H3Index(job.Hex), _world.RegionResolution);
        return network.Owners.TryGetValue(region, out var host) && network.Working(host.Id)
            && host.Office?.Staff is { Unpaid: false } person ? person : null;
    }

    public bool HasRecoveryCrew(RecoveryJob job) => job.SpecialistId is { } id
        ? RecoverySpecialist(job, Network())?.Id == id : Meta.Economy?.Depot.Accessible == true;

    public bool AssignRecovery(RecoveryJob job, bool district, bool pause = false)
    {
        if (Meta.Economy?.Recovery.Any(candidate => ReferenceEquals(candidate, job)) != true) return false;
        if (!pause)
        {
            var person = district ? RecoverySpecialist(job, Network()) : null;
            if (district && person == null) return false;
            job.SpecialistId = person?.Id;
        }
        job.Paused = pause;
        return true;
    }

    // One mobile depot crew per body. A staffed district can take a concurrent job.
    // A completed batch waiting for storage no longer occupies a crew.
    private void Recover(double hours)
    {
        if (Meta.Economy is not { Recovery.Count: > 0 } body) return;
        AdministrationNetwork? network = null;
        HashSet<Guid>? busy = null;
        bool depotBusy = false;
        for (int i = 0; i < body.Recovery.Count; i++)
        {
            var job = body.Recovery[i];
            job.RemainingHours ??= Math.Max(0, job.ReadyHour - (Meta.GameTimeHours - hours));
            if (job.Paused) continue;
            if (job.RemainingHours > 0)
            {
                if (job.SpecialistId is { } id)
                {
                    if (RecoverySpecialist(job, network ??= Network())?.Id != id || !(busy ??= []).Add(id)) continue;
                }
                else
                {
                    if (depotBusy || !body.Depot.Accessible) continue;
                    depotBusy = true;
                }
                job.RemainingHours = Math.Max(0, job.RemainingHours.Value - hours);
                if (job.RemainingHours > 0) continue;
            }
            if (body.Local(job.Hex).Any(store => store.TryChange(job.Materials, MaterialReason.Recovery, job.Installation)))
                body.Recovery.RemoveAt(i--);
        }
    }
}

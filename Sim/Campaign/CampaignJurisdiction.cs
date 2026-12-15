using Sim.Buildings;

namespace Sim.Campaign;

/// <summary>One direct operator for a region and all its infrastructure.</summary>
public readonly record struct AdministrativeAssignment(Guid HeadquartersId, Guid OfficeId, bool Active);

public sealed partial class CampaignState
{
    private int _officeCount;
    private readonly Dictionary<(ulong, int), IReadOnlyList<ulong>> _windows = new();

    private IReadOnlyList<ulong> Disk(ulong region, int radius)
    {
        if (!_windows.TryGetValue((region, radius), out var disk))
            _windows[(region, radius)] = disk = _world.Geography.Window(region, radius);
        return disk;
    }

    private IEnumerable<(ulong Region, BuildingInstance Host)> Offices()
    {
        if (_officeCount == 0) yield break;
        foreach (var region in _developed)
            foreach (var host in Buildings(region))
                if (host.Office != null) yield return (region, host);
    }

    private sealed class AdministrationNetwork
    {
        public Dictionary<Guid, HashSet<ulong>> Districts { get; } = new();
        public Dictionary<Guid, IReadOnlyList<ulong>> Direct { get; } = new();
        public Dictionary<ulong, BuildingInstance> Owners { get; } = new();
        public HashSet<Guid> Autonomous { get; } = new();
        public HashSet<Guid> Delegated { get; } = new();
        public bool Working(Guid id) => Direct.ContainsKey(id) || Autonomous.Contains(id) || Delegated.Contains(id);
        public AdministrationStatus Status(Guid id) => Direct.ContainsKey(id) ? AdministrationStatus.Operational
            : Working(id) ? AdministrationStatus.Degraded : AdministrationStatus.Suspended;
        public double Efficiency(BuildingInstance host) => !Working(host.Id) ? 0
            : host.Office!.Staff!.Competence * host.Capacity * (Autonomous.Contains(host.Id) ? 0.5 : 1);
        public double Capacity(BuildingInstance host) => Efficiency(host) *
            (host.Office!.Role == SpecialistRole.SiteOperationsManager ? 20 : 8);
        public bool Covers(Guid parent, ulong region) =>
            Districts.TryGetValue(parent, out var district) && district.Contains(region);
    }

    // Validate remote references only after all shards have been installed, in any order.
    internal void ValidateAdministration()
    {
        var headquarters = new HashSet<(ulong, Guid)>();
        var ids = new HashSet<Guid>();
        foreach (var (region, host) in Offices())
        {
            if (!ids.Add(host.Id)) throw new InvalidDataException("Duplicate office identity.");
            if (host.Office!.HeadquartersId == null) headquarters.Add((region, host.Id));
            if (host.ClaimedRegions.Any(r => !Disk(region, host.DefId == LargeHabitat ? 2 : 1).Contains(r)))
                throw new InvalidDataException("Claim outside office disk.");
        }
        foreach (var (region, host) in Offices())
            if (host.Office!.HeadquartersId is Guid parent &&
                !headquarters.Contains((host.Office.HeadquartersRegion ?? region, parent)))
                throw new InvalidDataException("Missing parent headquarters.");
        Network(assignUnclaimed: true);
    }

    private AdministrationNetwork Network(bool assignUnclaimed = false)
    {
        var network = new AdministrationNetwork();
        var offices = Offices().OrderBy(o => o.Host.Office!.Role).ThenBy(o => o.Host.Id).ToArray();
        var pending = new Queue<(ulong Region, BuildingInstance Host)>();
        var locals = offices.Where(o => o.Host.Office!.HeadquartersId.HasValue)
            .ToLookup(o => (o.Host.Office!.HeadquartersId!.Value, o.Region));
        foreach (var entry in offices)
        {
            foreach (var claim in entry.Host.ClaimedRegions)
                if (!network.Owners.TryAdd(claim, entry.Host))
                    throw new InvalidDataException("Duplicate administrative claim.");
            if (entry.Host.Office!.HeadquartersId == null) pending.Enqueue(entry);
        }

        // Only a new region in this SOM's connected component can wake another relay.
        // A disconnected cycle cannot seed itself. No relay becomes another tier.
        while (pending.TryDequeue(out var entry))
        {
            var (region, host) = entry;
            if (host.Office!.Staff is not { Unpaid: false } || !CanOperate(host)) continue;
            var parent = host.Office.HeadquartersId ?? host.Id;
            if (parent == host.Id) network.Districts.Add(parent, new());
            var disk = Disk(region, parent == host.Id ? 2 : 1);
            network.Direct.Add(host.Id, disk);
            List<ulong>? additions = null;
            foreach (var id in disk)
            {
                if (network.Districts[parent].Add(id))
                    foreach (var local in locals[(parent, id)]) pending.Enqueue(local);
                if (!assignUnclaimed || !network.Owners.TryAdd(id, host)) continue;
                (additions ??= new()).Add(id);
            }
            if (additions != null) host.ClaimedRegions = host.ClaimedRegions.Concat(additions).ToArray();
        }
        ResolveContinuity(network, offices, assignUnclaimed);
        return network;
    }

    /// <summary>Active SOM district including relays, or an active local office's own disk.</summary>
    public IReadOnlySet<ulong> AdministrativeCoverage(Guid officeId)
    {
        var network = Network();
        if (network.Districts.TryGetValue(officeId, out var district)) return district;
        return network.Direct.TryGetValue(officeId, out var disk) ? disk.ToHashSet() : new HashSet<ulong>();
    }

    /// <summary>Snapshot keyed by H3 region. Unclaimed regions have no entry.</summary>
    public IReadOnlyDictionary<ulong, AdministrativeAssignment> Jurisdiction()
    {
        var network = Network();
        return network.Owners.ToDictionary(p => p.Key, p => new AdministrativeAssignment(
            p.Value.Office!.HeadquartersId ?? p.Value.Id, p.Value.Id, network.Working(p.Value.Id)));
    }

    public AdministrativeAssignment? ResponsibleOffice(ulong region, Guid installationId)
    {
        if (!Buildings(region).Any(b => b.Id == installationId)) return null;
        return Jurisdiction().TryGetValue(region, out var assignment) ? assignment : null;
    }

    public (bool Success, string Message) TryReassignRegion(ulong region, Guid officeId)
    {
        var network = Network();
        if (!network.Direct.TryGetValue(officeId, out var disk) || !disk.Contains(region))
            return (false, "Choose an active office with direct coverage.");
        var (home, target) = Offices().Single(o => o.Host.Id == officeId);
        network.Owners.TryGetValue(region, out var previous);
        if (previous?.Id == target.Id) return (true, "Already assigned.");
        if (previous != null)
            previous.ClaimedRegions = previous.ClaimedRegions.Where(id => id != region).ToArray();
        target.ClaimedRegions = target.ClaimedRegions.Append(region).ToArray();
        Touch(home);
        return (true, "Regional administration reassigned.");
    }
}

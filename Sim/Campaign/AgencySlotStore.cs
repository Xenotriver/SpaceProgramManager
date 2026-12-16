namespace Sim.Campaign;

/// <summary>Mixed slot browser: v10 agency slots are playable; v1–v9 are archived.</summary>
public sealed class AgencySlotStore
{
    public AgencySlotStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory { get; }

    public IReadOnlyList<SlotSummary> List(IReadOnlyDictionary<string, BakeFingerprint> expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (!Directory.Exists(RootDirectory)) return Array.Empty<SlotSummary>();
        return Directory.EnumerateDirectories(RootDirectory)
            .Select(path => TryGet(Path.GetFileName(path), expected))
            .Where(item => item is not null)
            .Select(item => item!)
            .OrderByDescending(item => item.LastPlayedUtc)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public SlotSummary? TryGet(string id, IReadOnlyDictionary<string, BakeFingerprint> expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var path = Path.Combine(RootDirectory, SafeId(id));
        var agencyStore = new AgencyCampaignStore(path);
        if (!File.Exists(agencyStore.MetaPath)) return null;
        var cacheStore = new CampaignStore(path);
        cacheStore.TryReadSummary(out var cached);
        try
        {
            var agency = agencyStore.Load(expected);
            return new SlotSummary
            {
                Id = id,
                Name = agency.Name,
                Path = path,
                CreatedUtc = agency.CreatedUtc,
                UpdatedUtc = agency.UpdatedUtc,
                LastPlayedUtc = cached?.LastPlayedUtc ?? agency.UpdatedUtc,
                BuildingCount = cached?.BuildingCount ?? 0,
                VisitedRegionCount = cached?.VisitedRegionCount ?? 0,
                BodyKey = agency.ActiveBodyKey,
                Credits = agency.Credits,
                State = SlotState.Ok,
                View = cached?.View ?? new SlotViewState(),
            };
        }
        catch (InvalidDataException ex)
        {
            var readableLegacy = cacheStore.TryReadHeader(out var header, out _);
            var incompatibleBake = ex.Message.Contains("Bake mismatch", StringComparison.Ordinal)
                || ex.Message.Contains("body set differs", StringComparison.Ordinal);
            var incompatible = readableLegacy || incompatibleBake || ex.Message.Contains("archived campaign", StringComparison.Ordinal);
            return new SlotSummary
            {
                Id = id,
                Name = cached?.Name ?? CampaignSlotStore.DefaultName(id),
                Path = path,
                CreatedUtc = cached?.CreatedUtc ?? header?.CreatedUtc ?? default,
                UpdatedUtc = cached?.UpdatedUtc ?? header?.UpdatedUtc ?? default,
                LastPlayedUtc = cached?.LastPlayedUtc ?? header?.UpdatedUtc ?? default,
                BodyKey = cached?.BodyKey ?? header?.Fingerprint.BodyKey ?? string.Empty,
                Credits = cached?.Credits ?? header?.Credits ?? 0,
                State = incompatible ? SlotState.Incompatible : SlotState.Unreadable,
                Problem = readableLegacy ? "Archived v1–v6 campaign; it remains untouched." : ex.Message,
                View = cached?.View ?? new SlotViewState(),
            };
        }
    }

    public string Create(string name, IReadOnlyDictionary<string, BakeFingerprint> fingerprints, string? rivers = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Directory.CreateDirectory(RootDirectory);
        string id, directory;
        do
        {
            id = $"agency-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..30];
            directory = Path.Combine(RootDirectory, id);
        } while (Directory.Exists(directory));
        var agency = AgencyCampaign.Create(fingerprints);
        agency.RiverDataset = rivers;
        agency.Name = name.Trim();
        new AgencyCampaignStore(directory).Save(agency);
        SaveSummary(id, new SlotSummary
        {
            Id = id,
            Name = agency.Name,
            Path = directory,
            CreatedUtc = agency.CreatedUtc,
            UpdatedUtc = agency.UpdatedUtc,
            LastPlayedUtc = agency.UpdatedUtc,
            BodyKey = agency.ActiveBodyKey,
            Credits = agency.Credits,
        });
        return id;
    }

    public void SaveSummary(string id, SlotSummary summary)
        => new CampaignStore(Path.Combine(RootDirectory, SafeId(id))).SaveSummary(summary);

    public bool Delete(string id)
    {
        var directory = Path.Combine(RootDirectory, SafeId(id));
        if (!Directory.Exists(directory)) return false;
        Directory.Delete(directory, recursive: true);
        return true;
    }

    private static string SafeId(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id is "." or ".." || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || id.Contains('/') || id.Contains('\\') || Path.GetFileName(id) != id)
            throw new ArgumentException("Invalid slot id.", nameof(id));
        return id;
    }
}

using Sim.Time;

namespace Sim.Campaign;

/// <summary>One body's physical inventory in a campaign shared by all three bodies.</summary>
public sealed class AgencyBodyState
{
    public Dictionary<string, double> Stockpile { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> EngineInventory { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>
/// Authoritative v7 agency metadata. Credits and research are shared; physical
/// inventory belongs to a body and must be moved by a mission.
/// </summary>
public sealed class AgencyCampaign
{
    public string ScenarioId { get; init; } = StartingScenarios.FoundingId;
    public DateTimeOffset EpochUtc { get; init; } = StartingScenarios.Founding.EpochUtc!.Value;
    public double GameTimeHours { get; set; }
    public double Credits { get; set; } = CampaignDefaults.StartingCredits;
    public double SciencePoints { get; set; }
    public Dictionary<string, BakeFingerprint> Fingerprints { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, AgencyBodyState> Bodies { get; init; } = new(StringComparer.Ordinal);

    public DateTimeOffset CurrentDateUtc => ScenarioCalendar.AtGameHour(EpochUtc, GameTimeHours);

    public static AgencyCampaign Create(IReadOnlyDictionary<string, BakeFingerprint> fingerprints)
    {
        ArgumentNullException.ThrowIfNull(fingerprints);
        var campaign = new AgencyCampaign();
        foreach (var (body, fingerprint) in fingerprints)
        {
            if (string.IsNullOrWhiteSpace(body) || fingerprint.BodyKey != body)
                throw new ArgumentException("Each fingerprint must match its body key.", nameof(fingerprints));
            campaign.Fingerprints.Add(body, fingerprint);
            campaign.Bodies.Add(body, new AgencyBodyState());
        }
        if (campaign.Bodies.Count == 0)
            throw new ArgumentException("At least one baked body is required.", nameof(fingerprints));

        // The founding scenario begins with materials on Earth only. A campaign
        // cannot build on another body until a mission transports the inventory.
        if (campaign.Bodies.TryGetValue("earth", out var earth))
            foreach (var (resource, amount) in CampaignDefaults.StartingStockpile)
                earth.Stockpile.Add(resource, amount);
        return campaign;
    }

    public AgencyBodyState Body(string bodyKey)
        => Bodies.TryGetValue(bodyKey, out var state)
            ? state
            : throw new ArgumentOutOfRangeException(nameof(bodyKey), bodyKey, "Body is not in this campaign.");
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sim.Time;

namespace Sim.Campaign;

/// <summary>Version 7 agency metadata; legacy body-keyed slots remain read-only.</summary>
public sealed class AgencyCampaignStore
{
    public const int Version = 7;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public AgencyCampaignStore(string slotDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotDirectory);
        SlotDirectory = Path.GetFullPath(slotDirectory);
    }

    public string SlotDirectory { get; }
    public string MetaPath => Path.Combine(SlotDirectory, "campaign.json");

    public AgencyCampaign Load(IReadOnlyDictionary<string, BakeFingerprint> expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        CampaignFile? file;
        try
        {
            file = JsonSerializer.Deserialize<CampaignFile>(File.ReadAllText(MetaPath, Encoding.UTF8), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{MetaPath}: invalid JSON.", ex);
        }
        if (file is null || file.Format != CampaignStore.FormatId || file.Version != Version || file.State is null)
            throw new InvalidDataException($"{MetaPath}: unsupported or archived campaign; it was not changed.");
        Validate(file.State, expected);
        return file.State;
    }

    public void Save(AgencyCampaign state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Validate(state, state.Fingerprints);
        if (File.Exists(MetaPath))
        {
            // Loading first also rejects an older schema and a changed bake.
            _ = Load(state.Fingerprints);
        }

        Directory.CreateDirectory(SlotDirectory);
        var json = JsonSerializer.Serialize(new CampaignFile(CampaignStore.FormatId, Version, state), JsonOptions);
        var temp = MetaPath + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(false));
        try
        {
            if (File.Exists(MetaPath))
                File.Copy(MetaPath, MetaPath + ".bak", overwrite: true);
            File.Move(temp, MetaPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static void Validate(AgencyCampaign state, IReadOnlyDictionary<string, BakeFingerprint> expected)
    {
        var scenario = StartingScenarios.Find(state.ScenarioId);
        if (scenario?.EpochUtc is not { } epoch || epoch != state.EpochUtc
            || !double.IsFinite(state.GameTimeHours) || state.GameTimeHours < 0
            || !double.IsFinite(state.Credits) || state.Credits < 0
            || !double.IsFinite(state.SciencePoints) || state.SciencePoints < 0)
            throw new InvalidDataException("Invalid agency scenario, calendar or economy.");
        if (state.Fingerprints.Count != expected.Count || state.Bodies.Count != expected.Count)
            throw new InvalidDataException("Agency body set differs from the available bakes.");
        foreach (var (key, fingerprint) in expected)
        {
            if (!state.Fingerprints.TryGetValue(key, out var stored) || stored != fingerprint
                || !state.Bodies.TryGetValue(key, out var body) || body is null)
                throw new InvalidDataException($"Bake mismatch or missing body: {key}.");
            if (body.Stockpile.Any(pair => string.IsNullOrWhiteSpace(pair.Key)
                    || !double.IsFinite(pair.Value) || pair.Value < 0)
                || body.EngineInventory.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value < 0))
                throw new InvalidDataException($"Invalid inventory on {key}.");
        }
    }

    private sealed record CampaignFile(string Format, int Version, AgencyCampaign State);
}

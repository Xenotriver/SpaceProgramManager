namespace Sim.Campaign;

/// <summary>
/// Bridges the v8 agency state to one body's existing CampaignState while the
/// region-shard format and building simulation remain body-local.
/// </summary>
public sealed partial class AgencyCampaign
{
    public void ApplyToBodyMeta(string bodyKey, CampaignMeta meta)
    {
        ArgumentNullException.ThrowIfNull(meta);
        var body = Body(bodyKey);
        meta.Credits = Credits;
        meta.SciencePoints = SciencePoints;
        meta.GameTimeHours = GameTimeHours;
        meta.RngSeed = RngSeed;
        meta.RngState = RngState;
        meta.EventCooldownGameHour = EventCooldownGameHour;
        meta.UnlockedTechs.Clear();
        meta.UnlockedTechs.UnionWith(UnlockedTechs);
        meta.Contracts.Clear();
        meta.Contracts.AddRange(Contracts);
        meta.PendingEvents.Clear();
        meta.PendingEvents.AddRange(PendingEvents);
        meta.EventLog.Clear();
        meta.EventLog.AddRange(EventLog);
        meta.Stockpile.Clear();
        foreach (var (resource, amount) in body.Stockpile)
            meta.Stockpile.Add(resource, amount);
        meta.EngineInventory.Clear();
        foreach (var (preset, count) in body.EngineInventory)
            meta.EngineInventory.Add(preset, count);
    }

    public void CaptureFromBodyMeta(string bodyKey, CampaignMeta meta, bool updateClockAndView = true)
    {
        ArgumentNullException.ThrowIfNull(meta);
        var body = Body(bodyKey);
        Credits = meta.Credits;
        SciencePoints = meta.SciencePoints;
        if (updateClockAndView)
        {
            GameTimeHours = meta.GameTimeHours;
            ActiveBodyKey = bodyKey;
            UpdatedUtc = DateTimeOffset.UtcNow;
        }
        RngSeed = meta.RngSeed;
        RngState = meta.RngState;
        EventCooldownGameHour = meta.EventCooldownGameHour;
        UnlockedTechs.Clear();
        UnlockedTechs.UnionWith(meta.UnlockedTechs);
        Contracts.Clear();
        Contracts.AddRange(meta.Contracts);
        PendingEvents.Clear();
        PendingEvents.AddRange(meta.PendingEvents);
        EventLog.Clear();
        EventLog.AddRange(meta.EventLog);
        body.Stockpile.Clear();
        foreach (var (resource, amount) in meta.Stockpile)
            body.Stockpile.Add(resource, amount);
        body.EngineInventory.Clear();
        foreach (var (preset, count) in meta.EngineInventory)
            body.EngineInventory.Add(preset, count);
    }
}

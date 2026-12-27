namespace Sim.Campaign;

/// <summary>
/// Bridges the v10 agency state to one body's existing CampaignState while the
/// region-shard format and building simulation remain body-local.
/// </summary>
public sealed partial class AgencyCampaign
{
    public void ApplyToBodyMeta(string bodyKey, CampaignMeta meta)
    {
        ArgumentNullException.ThrowIfNull(meta);
        var body = Body(bodyKey);
        // Older v7 shards know the rocket ID but predate physical hangars.
        if (meta.Economy != body)
            foreach (var rocket in meta.Rockets)
                if (!body.Equipment.Any(u => u.Id == rocket.Id))
                {
                    body.Register(EquipmentKind.TestRocket, rocket.PresetId, body.Depot.Hex, rocket.Id, "Imported");
                    if (rocket.Flight != null) body.RecordLaunch(rocket.Id);
                }
        meta.Agency = this;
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
        meta.Economy = body;
        meta.Stockpile = body.Stockpile;
        meta.EngineInventory = body.EngineInventory;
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
        if (!ReferenceEquals(meta.Stockpile, body.Stockpile))
        {
            body.Stockpile.Clear();
            foreach (var (resource, amount) in meta.Stockpile) body.Stockpile.Add(resource, amount);
            body.EngineInventory.Clear();
            foreach (var (preset, count) in meta.EngineInventory) body.EngineInventory.Add(preset, count);
        }
    }
}

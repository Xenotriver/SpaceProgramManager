using Sim.Time;
using Sim.Mission;

namespace Sim.Campaign;

/// <summary>One body's physical inventory in a campaign shared by all three bodies.</summary>
public sealed partial class AgencyBodyState
{
    public MaterialLedger Ledger { get; init; } = new();
    public List<Demand> Demands { get; init; } = [];
    public List<SurfaceShipment> Surface { get; init; } = [];
    public PowerGrid Grid { get; init; } = new();
    public Dictionary<ulong, Deposit> Deposits { get; init; } = [];
    public Dictionary<Guid, ProductionOrder> Orders { get; init; } = [];
    [System.Text.Json.Serialization.JsonRequired]
    public Inventory Depot { get; init; } = new();
    public Dictionary<ulong, Inventory> Outposts { get; init; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, double> Stockpile => Depot.Stock;

    internal void Deploy(Inventory store, ulong hex)
    {
        store.Hex = hex;
        store.Ledger = Ledger;
        if (store != Depot) Outposts.Add(hex, store);
        Grid.Batteries.TryAdd(hex, new Battery { CapacityKwh = 1000, EnergyKwh = 100, MaxKw = 100 });
    }

    public Inventory? At(ulong hex) => Depot.Hex == hex ? Depot : Outposts.GetValueOrDefault(hex);

    public IEnumerable<Inventory> Inventories() => Outposts.Values.Prepend(Depot).Concat(Warehouses.Values);
    public double Total(string id) => Inventories().Sum(i => i.Stock.GetValueOrDefault(id));
    public Dictionary<string, long> EngineInventory { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> TankInventory { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> PayloadInventory { get; init; } = new(StringComparer.Ordinal);
    public List<LauncherAsset> Launchers { get; init; } = new();
    public List<PartProductionOrder> PartOrders { get; init; } = new();
    public bool PartFactoryOperational { get; set; }
    public ProductionManager? Manager { get; set; }
    public ConstellationProgram? Constellation { get; set; }
}

/// <summary>
/// Authoritative v10 agency metadata. Credits and research are shared; physical
/// inventory belongs to a body and must be moved by a mission.
/// </summary>
public sealed partial class AgencyCampaign
{
    public string? RiverDataset { get; set; }
    public string Name { get; set; } = "Agency Campaign";
    public Guid GenerationId { get; init; } = Guid.NewGuid();
    public string ActiveBodyKey { get; set; } = "earth";
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string ScenarioId { get; init; } = StartingScenarios.FoundingId;
    public DateTimeOffset EpochUtc { get; init; } = StartingScenarios.Founding.EpochUtc!.Value;
    public double GameTimeHours { get; set; }
    public double Credits { get; set; } = CampaignDefaults.StartingCredits;
    public double SciencePoints { get; set; }
    public HashSet<string> UnlockedTechs { get; init; } = new(StringComparer.Ordinal);
    public List<CampaignContract> Contracts { get; init; } = new();
    public List<PendingCampaignEvent> PendingEvents { get; init; } = new();
    public List<CampaignEventLogEntry> EventLog { get; init; } = new();
    public double? EventCooldownGameHour { get; set; }
    public ulong RngSeed { get; set; }
    public ulong RngState { get; set; }
    public Dictionary<string, BakeFingerprint> Fingerprints { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, AgencyBodyState> Bodies { get; init; } = new(StringComparer.Ordinal);
    public List<SatelliteAsset> Satellites { get; init; } = new();
    public List<MissionFlightRecord> Flights { get; init; } = new();
    public List<LunarFlightRecord> LunarFlights { get; init; } = new();

    public void DeploySatellite(SatelliteAsset satellite)
    {
        ArgumentNullException.ThrowIfNull(satellite);
        if (!Bodies.ContainsKey(satellite.Slot.BodyKey)
            || satellite.Id == Guid.Empty || Satellites.Any(item => item.Id == satellite.Id)
            || satellite.DeploymentGameHour > GameTimeHours
            || !double.IsFinite(satellite.DeploymentGameHour) || satellite.DeploymentGameHour < 0
            || !double.IsFinite(satellite.ServiceLifeHours) || satellite.ServiceLifeHours <= 0
            || !double.IsFinite(satellite.Reliability) || satellite.Reliability is < 0 or > 1)
            throw new ArgumentException("Invalid or duplicate satellite deployment.", nameof(satellite));
        _ = OrbitGeometry.PeriodHours(satellite.Slot.BodyKey, satellite.Slot.AltitudeKm);
        Satellites.Add(satellite);
    }

    public DateTimeOffset CurrentDateUtc => ScenarioCalendar.AtGameHour(EpochUtc, GameTimeHours);

    public static AgencyCampaign Create(IReadOnlyDictionary<string, BakeFingerprint> fingerprints)
    {
        ArgumentNullException.ThrowIfNull(fingerprints);
        var campaign = new AgencyCampaign { FoundingDeliveryUsed = false, TerminalQueueVersion = 1, EquipmentVersion = 1 };
        foreach (var (body, fingerprint) in fingerprints)
        {
            if (string.IsNullOrWhiteSpace(body) || fingerprint.BodyKey != body)
                throw new ArgumentException("Each fingerprint must match its body key.", nameof(fingerprints));
            campaign.Fingerprints.Add(body, fingerprint);
            campaign.Bodies.Add(body, new AgencyBodyState());
        }
        if (campaign.Bodies.Count == 0)
            throw new ArgumentException("At least one baked body is required.", nameof(fingerprints));
        campaign.ActiveBodyKey = campaign.Bodies.ContainsKey("earth")
            ? "earth" : campaign.Bodies.Keys.First();
        campaign.RngSeed = CampaignDefaults.DeterministicSeed(campaign.CreatedUtc);
        campaign.RngState = campaign.RngSeed;

        // The founding scenario begins with materials on Earth only. A campaign
        // cannot build on another body until a mission transports the inventory.
        if (campaign.Bodies.TryGetValue("earth", out var earth))
            foreach (var (resource, amount) in CampaignDefaults.StartingStockpile)
                earth.Stockpile.Add(resource, amount);
        campaign.BindLedgers();
        return campaign;
    }

    public AgencyBodyState Body(string bodyKey)
        => Bodies.TryGetValue(bodyKey, out var state)
            ? state
            : throw new ArgumentOutOfRangeException(nameof(bodyKey), bodyKey, "Body is not in this campaign.");

    /// <summary>Sandbox-only shortcut: adds a complete vehicle without consuming inventory.</summary>
    public bool TryGrantTestLauncher(string bodyKey, string presetId,
        out LauncherAsset? launcher, out string reason, ulong hex = 0)
    {
        launcher = null;
        if (!Bodies.TryGetValue(bodyKey, out var body))
        {
            reason = "Body is not in this campaign.";
            return false;
        }
        var preset = TestLauncherCatalogue.Find(presetId);
        if (preset is null || preset.BodyKey is not null && preset.BodyKey != bodyKey)
        {
            reason = "Test launcher is not available on this body.";
            return false;
        }
        if (!body.CanHandle(hex) || body.Launchers.Count >= 64)
        {
            reason = "The launcher hangar is full.";
            return false;
        }
        var proposed = new LauncherAsset(Guid.NewGuid(), preset.Name, bodyKey,
            preset.Stages.ToArray(), preset.PayloadPartId);
        try { _ = VehicleAssembly.Manifest(proposed); }
        catch (ArgumentException ex) { reason = ex.Message; return false; }
        body.Register(EquipmentKind.Launcher, proposed.Name, hex, proposed.Id, "Assembled");
        body.Launchers.Add(proposed);
        launcher = proposed;
        reason = $"{preset.Name} is ready with {preset.PayloadPartId}.";
        return true;
    }

    public bool TryAssembleLauncher(string bodyKey, string name,
        IReadOnlyList<VehicleStageAssembly> stages, out LauncherAsset? launcher,
        out string reason, ulong hex = 0)
    {
        launcher = null;
        if (!Bodies.TryGetValue(bodyKey, out var body))
        {
            reason = "Body is not in this campaign.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(name) || body.Launchers.Count >= 64)
        {
            reason = "Name is empty or the launcher hangar is full.";
            return false;
        }
        var proposed = new LauncherAsset(Guid.NewGuid(), name.Trim(), bodyKey, stages.ToArray());
        try { _ = VehicleAssembly.Manifest(proposed); }
        catch (ArgumentException ex) { reason = ex.Message; return false; }
        var engines = stages.GroupBy(stage => stage.EnginePresetId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(stage => stage.EngineCount), StringComparer.Ordinal);
        var tanks = stages.Where(stage => stage.TankPartId is not null)
            .GroupBy(stage => stage.TankPartId!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(stage => stage.TankCount), StringComparer.Ordinal);
        if (body.Site(hex) == body.Depot.Hex) body.ImportDepot();
        var available = body.StoredAt(hex).ToLookup(u => (u.Kind, u.DesignId));
        var selected = engines.SelectMany(p => available[(EquipmentKind.Engine, p.Key)].Take(p.Value))
            .Concat(tanks.SelectMany(p => available[(EquipmentKind.Tank, p.Key)].Take(p.Value))).ToArray();
        if (selected.Length != engines.Values.Sum() + tanks.Values.Sum())
        {
            reason = "Finished engines or tanks are missing at this site.";
            return false;
        }
        // Use the test hangar's chemical units. Unplaced scenario inventories start pre-fuelled.
        var fuel = body.Depot.Hex == 0 ? 0 : Math.Ceiling(stages.Sum(stage =>
            (MissionParts.Tank(stage.TankPartId)?.PropellantCapacityKg ?? 0) * stage.TankCount) / 100);
        if (body.Local(body.Site(hex)).Sum(s => s.Available("chemicals")) < fuel)
        {
            reason = $"Fuelling requires {fuel:N0} local chemicals.";
            return false;
        }
        body.Spend(body.Site(hex), "chemicals", fuel, MaterialReason.Fuel, proposed.Id);
        foreach (var unit in selected) body.Move(unit, EquipmentStatus.Installed, "Installed", proposed.Id);
        body.Register(EquipmentKind.Launcher, proposed.Name, hex, proposed.Id, "Assembled");
        body.Launchers.Add(proposed);
        launcher = proposed;
        reason = "Launcher assembled and awaiting payload integration.";
        return true;
    }

    public bool TryIntegratePayload(string bodyKey, Guid launcherId, string payloadId,
        out string reason, int count = 1, double phaseSeparationDeg = 60, ulong hex = 0)
    {
        if (!Bodies.TryGetValue(bodyKey, out var body)
            || body.Launchers.FirstOrDefault(item => item.Id == launcherId) is not { } launcher
            || !body.VehicleAt(launcherId, hex) || launcher.Launched || launcher.PayloadPartId is not null)
        {
            reason = "Select an unlaunched launcher awaiting a payload.";
            return false;
        }
        var payload = MissionParts.Payload(payloadId);
        if (body.Site(hex) == body.Depot.Hex) body.ImportDepot();
        var parts = body.StoredAt(hex).Where(u => u.Kind == EquipmentKind.Payload && u.DesignId == payloadId)
            .Take(count).ToArray();
        if (payload is null || count is < 1 or > 8
            || count > 1 && payload.Kind != PayloadKind.Satellite
            || !double.IsFinite(phaseSeparationDeg)
            || phaseSeparationDeg is <= 0 or > 360
            || !OrbitGeometry.HasUniquePhases(count, phaseSeparationDeg)
            || parts.Length != count)
        {
            reason = "Invalid payload cluster or not enough finished payloads at this site.";
            return false;
        }
        foreach (var part in parts) body.Move(part, EquipmentStatus.Installed, "Integrated", launcherId);
        body.Launchers[body.Launchers.IndexOf(launcher)] = launcher with
        {
            PayloadPartId = payloadId,
            PayloadCount = count,
            PhaseSeparationDeg = phaseSeparationDeg,
        };
        reason = count == 1 ? "Payload integrated." : $"{count} satellites integrated.";
        return true;
    }
}

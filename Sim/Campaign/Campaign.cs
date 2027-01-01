using H3;
using Sim.Biomes;
using Sim.Buildings;
using Sim.Hex;
using Sim.Movement;
using Sim.Site;
using Sim.Time;
using Sim.World;

namespace Sim.Campaign;

/// <summary>
/// The single source of truth for what the player has built. Views render it and
/// call <see cref="TryPlace"/> / <see cref="TryRemove"/>; they never own building
/// state themselves, so the region overlay and the close-up management view can
/// both place without duplicating logic.
///
/// Engine-free: no Godot types, no file I/O (that is <c>CampaignStore</c>).
/// </summary>
public sealed partial class CampaignState
{
    public RiverNetwork? Rivers { get; private set; }
    public void EnableHydrology(string id)
    {
        if (_world.RiverData is not {} network || network.Id != id)
            throw new InvalidDataException("Required Earth river data is missing or changed");
        Rivers = network;
        _terminalTerrain.Clear();
    }

    private readonly BodyWorld _world;
    private readonly BuildingRegistry _registry;
    private readonly SiteScorerConfig _siteConfig;
    private readonly Dictionary<ulong, RegionState> _regions = new();
    private readonly HashSet<ulong> _loaded = new();
    private readonly SortedSet<ulong> _developed = new();
    internal IReadOnlyCollection<ulong> DevelopedRegions => _developed;
    private readonly Dictionary<string, RegionalRoutePlan> _roverRoutes =
        new(StringComparer.Ordinal);

    public CampaignState(BodyWorld world, BuildingRegistry registry, SiteScorerConfig? siteConfig = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(registry);

        _world = world;
        _registry = registry;
        _siteConfig = siteConfig ?? SiteScorerConfig.ForBody(world.BodyKey, world.Manifest.Body.RadiusKm);
        Random = new DeterministicRandom(Meta.RngSeed);
    }

    /// <summary>Campaign-wide state (clock, treasury, visited regions).</summary>
    public CampaignMeta Meta { get; private set; } = new();

    /// <summary>Seeded RNG for future reliability/event rolls; state is persisted.</summary>
    public DeterministicRandom Random { get; private set; }

    /// <summary>Replaces campaign-wide state with a snapshot read from storage.</summary>
    public void RestoreMeta(CampaignMeta meta)
    {
        ArgumentNullException.ThrowIfNull(meta);

        Meta = meta;
        Random = new DeterministicRandom(meta.RngSeed);
        Random.State = meta.RngState == 0 ? meta.RngSeed : meta.RngState;
    }

    /// <summary>Draws a number and records the new RNG position for the next save.</summary>
    public double NextRandom()
    {
        var value = Random.NextDouble();
        Meta.RngState = Random.State;
        return value;
    }

    /// <summary>Marks a technology as available to this campaign.</summary>
    public bool UnlockTech(string techId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(techId);

        if (!Meta.UnlockedTechs.Add(techId))
            return false;

        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        return true;
    }

    /// <summary>True when the campaign may build something requiring this tech.</summary>
    public bool IsTechUnlocked(string techId)
        => string.IsNullOrEmpty(techId) || Meta.UnlockedTechs.Contains(techId);

    /// <summary>
    /// Researches a tech immediately by spending accumulated science points.
    /// This is the only gameplay path that charges for tech; <see cref="UnlockTech"/>
    /// stays as the low-level marker used by code, tests and migrations.
    /// </summary>
    public TechPurchaseResult TryPurchaseTech(string techId)
    {
        if (!TechCatalogue.TryGet(techId, out var def) || def is null)
            return new TechPurchaseResult(
                TechPurchaseStatus.UnknownTech, $"unknown tech: {techId}");

        if (IsTechUnlocked(techId))
            return new TechPurchaseResult(
                TechPurchaseStatus.AlreadyUnlocked, $"{def.DisplayName} already researched");

        var missing = def.Prerequisites.Where(id => !IsTechUnlocked(id)).ToList();
        if (missing.Count > 0)
        {
            return new TechPurchaseResult(
                TechPurchaseStatus.PrerequisitesMissing,
                $"requires tech: {string.Join(", ", missing)}");
        }

        if (Meta.SciencePoints + 1e-9 < def.ScienceCost)
        {
            return new TechPurchaseResult(
                TechPurchaseStatus.InsufficientScience,
                $"need {def.ScienceCost:0.#} science (have {Meta.SciencePoints:0.#})");
        }

        Meta.SciencePoints = Math.Max(0.0, Meta.SciencePoints - def.ScienceCost);
        UnlockTech(techId);
        return new TechPurchaseResult(
            TechPurchaseStatus.Purchased, $"{def.DisplayName} researched");
    }

    /// <summary>Campaign-wide rover fleet; the save owns every field.</summary>
    public IReadOnlyList<RoverState> Rovers => Meta.Rovers;

    private static TerrainMode TerrainModeFor(RoverState rover)
        => RoverCatalogue.TryGet(rover.DefId, out var def) && def is not null
            ? def.TerrainMode
            : TerrainMode.Land;

    /// <summary>Materializes a lunar rover once per recorded landing.</summary>
    public bool DeployLandedRover(LunarSurfacePayload payload)
    {
        if (_world.BodyKey != KnownBodies.Moon || payload.PayloadPartId != "lunar_rover")
            return false;
        var id = payload.FlightId.ToString("D");
        var hex = new H3Index(payload.Hex);
        if (!hex.IsValidCell || hex.Resolution != _world.FineResolution
            || Meta.Rovers.Any(rover => rover.Id == id))
            return false;
        var region = (ulong)HexGrid.Region(hex, _world.RegionResolution);
        if (!_world.TryGetRegionEntry(region, out _)) return false;
        var model = RoverCatalogue.Mk1;
        Meta.Rovers.Add(new RoverState
        {
            Id = id,
            Name = $"Lunar rover {Meta.Rovers.Count + 1}",
            DefId = model.Id,
            Status = RoverStatus.Docked,
            Health = model.Health,
            SpeedKmh = model.SpeedKmh,
            LocationRegion = region,
            LocationHex = payload.Hex,
        });
        return true;
    }

    /// <summary>
    /// Buys a rover at an operational garage, or a barge at an operational port,
    /// in <paramref name="regionIndex"/>. New units are docked at the facility hex.
    /// </summary>
    public RoverActionResult TryPurchaseRover(
        ulong regionIndex,
        out RoverState? rover,
        double? speedKmh = null,
        string? roverDefId = null)
    {
        rover = null;

        var model = RoverCatalogue.TryGet(roverDefId, out var resolved) && resolved is not null
            ? resolved
            : RoverCatalogue.Mk1;
        var waterborne = model.TerrainMode == TerrainMode.Waterborne;
        if (model == RoverCatalogue.Amphibian && Rivers == null)
            return new(RoverActionStatus.WrongTerrain, "Amphibian requires Earth hydrology");
        var facilityDefId = waterborne ? RoverCatalogue.PortDefId : RoverCatalogue.GarageDefId;
        var facilityName = waterborne ? "port" : "garage";

        if (!_regions.TryGetValue(regionIndex, out var region))
        {
            return waterborne
                ? new RoverActionResult(RoverActionStatus.NoPort, "no port in this region")
                : new RoverActionResult(RoverActionStatus.NoGarage, "no garage in this region");
        }

        var facilities = region.Buildings
            .Where(building => building.DefId == facilityDefId
                               && !building.Paused
                               && building.Status is BuildingStatus.Operational or BuildingStatus.Idle)
            .ToList();

        if (facilities.Count == 0)
        {
            return waterborne
                ? new RoverActionResult(RoverActionStatus.NoPort, "no operational barge port here")
                : new RoverActionResult(RoverActionStatus.NoGarage, "no operational rover garage here");
        }

        var slotKey = waterborne ? "barge_slots" : "rover_slots";
        var capacity = 0;
        foreach (var facility in facilities)
        {
            if (_registry.TryGet(facility.DefId, out var def) && def is not null)
            {
                var slots = def.StorageCapacity.GetValueOrDefault(
                    slotKey, def.StorageCapacity.GetValueOrDefault("rover_slots", 0.0));
                capacity += (int)slots;
            }
        }

        var stationed = Meta.Rovers.Count(item =>
            item.Health > 0 && item.LocationRegion == regionIndex && (TerrainModeFor(item) == TerrainMode.Waterborne) == waterborne);
        if (stationed >= capacity)
            return new RoverActionResult(RoverActionStatus.NoCapacity, $"{facilityName} is full");

        var roverId = Guid.NewGuid();
        if (!TryPay(model.Cost, out var error, (ulong)facilities[0].ParentHex, order: roverId))
            return new RoverActionResult(RoverActionStatus.CannotAfford, error);

        var speed = speedKmh ?? model.SpeedKmh;
        if (speed <= 0.0)
            speed = model.SpeedKmh;

        var namePrefix = waterborne ? "Barge" : model == RoverCatalogue.Amphibian ? "Amphibian" : "Rover";
        var part = 0;
        if (Rivers != null)
        {
            var facility = facilities[0];
            var tile = _world.GetRegion(regionIndex);
            int i = tile.Cells.ToList().FindIndex(h => (ulong)h == (ulong)facility.ParentHex);
            var ground = Rivers.At(facility.ParentHex, tile.Biome(i, _world.Biomes), facility.LocalCenter);
            part = waterborne ? ground.Water : ground.Land;
        }
        rover = new RoverState
        {
            Id = roverId.ToString("D"),
            Name = $"{namePrefix} {Meta.Rovers.Count + 1}",
            DefId = model.Id,
            Status = RoverStatus.Docked,
            Health = model.Health,
            SpeedKmh = speed,
            LocationRegion = regionIndex,
            LocationPart = part,
            LocationHex = (ulong)facilities[0].ParentHex,
        };

        Meta.Rovers.Add(rover);
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        return new RoverActionResult(RoverActionStatus.Purchased, $"{rover.Name} ready at {facilityName}");
    }

    /// <summary>
    /// Sends an available rover from its current hex to a fine hex in
    /// <paramref name="toRegion"/>. Travel finishes during <see cref="Tick"/>.
    /// </summary>
    public RoverActionResult DispatchRover(string roverId, ulong toRegion, ulong toHex, int? targetPart = null)
    {
        if (Meta.Economy?.Surface.Any(s => s.UsesCarrier(roverId)) == true)
            return new(RoverActionStatus.NotAvailable, "Complete cargo delivery first.");
        return DispatchVehicle(roverId, toRegion, toHex, targetPart);
    }

    private RoverActionResult DispatchVehicle(string roverId, ulong toRegion, ulong toHex, int? targetPart)
    {
        var rover = Meta.Rovers.FirstOrDefault(item => item.Id == roverId);
        if (rover is null)
            return new RoverActionResult(RoverActionStatus.UnknownRover, "unknown rover");

        if (rover.Status is not (RoverStatus.Idle or RoverStatus.Docked) || rover.Health <= 0.0)
            return new RoverActionResult(RoverActionStatus.NotAvailable, $"{rover.Name} is not available");

        if (rover.LocationRegion is not { } fromRegion || rover.LocationHex is not { } fromHex)
            return new RoverActionResult(RoverActionStatus.WrongLocation, $"{rover.Name} has no location");

        if (!HasSurfaceLink(fromRegion) || !HasSurfaceLink(toRegion))
            return new RoverActionResult(RoverActionStatus.NotAvailable,
                "Surface link offline · check solar storms and relay power");

        var plan = SurfacePlan(rover, toRegion, toHex, targetPart);
        if (plan is null)
            return new RoverActionResult(RoverActionStatus.Unreachable, "destination is unreachable");

        rover.Route = Rivers == null ? null : plan.Legs.ToArray();
        rover.DestinationPart = plan.LegCount == 0 ? rover.LocationPart : plan.Legs[^1].ToPart;
        rover.Status = RoverStatus.Enroute;
        rover.DepartureGameHour = Meta.GameTimeHours;
        rover.ArrivalGameHour = Meta.GameTimeHours + plan.TotalHours;
        rover.DestinationRegion = toRegion;
        rover.DestinationHex = toHex;
        _roverRoutes[rover.Id] = plan;
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;

        return new RoverActionResult(
            RoverActionStatus.Dispatched,
            $"{rover.Name} en route · {plan.TotalDistanceKm:0.#} km · {plan.TotalHours:0.#} h");
    }

    /// <summary>
    /// Cached or rebuilt route for an en-route rover. Used by the area view to
    /// draw its track; it is derived from save fields and never persisted.
    /// </summary>
    public RegionalRoutePlan? RouteForRover(string roverId)
    {
        var rover = Meta.Rovers.FirstOrDefault(item => item.Id == roverId);
        if (rover?.Status != RoverStatus.Enroute
            || rover.LocationRegion is not { } fromRegion
            || rover.LocationHex is not { } fromHex
            || rover.DestinationRegion is not { } toRegion
            || rover.DestinationHex is not { } toHex)
            return null;

        if (_roverRoutes.TryGetValue(roverId, out var cached)
            && cached.StartRegion == fromRegion
            && cached.StartHex == fromHex
            && cached.GoalRegion == toRegion
            && cached.GoalHex == toHex)
            return cached;

        var rebuilt = rover.Route is {} legs
            ? new RegionalRoutePlan(legs, legs.Sum(l => l.DistanceKm), legs.Sum(l => l.Hours))
            : SurfacePlan(rover, toRegion, toHex, rover.DestinationPart);
        if (rebuilt is not null)
            _roverRoutes[roverId] = rebuilt;

        return rebuilt;
    }

    /// <summary>Scoring configuration used for placement validation.</summary>
    public SiteScorerConfig SiteConfig => _siteConfig;

    /// <summary>Building catalogue.</summary>
    public BuildingRegistry Registry => _registry;

    /// <summary>Raised after a region's buildings change (placement, removal, clear).</summary>
    public event Action<ulong>? RegionChanged;

    /// <summary>Regions whose stored buildings have been installed or modified this session.</summary>
    public IReadOnlyCollection<ulong> LoadedRegions => _loaded;

    /// <summary>True once a region has been installed from storage or mutated.</summary>
    public bool IsLoaded(ulong regionIndex) => _loaded.Contains(regionIndex);

    /// <summary>Returns the region's state, creating an empty one on first access.</summary>
    public RegionState GetRegion(ulong regionIndex)
    {
        if (!_regions.TryGetValue(regionIndex, out var state))
            _regions[regionIndex] = state = new RegionState(regionIndex);

        return state;
    }

    /// <summary>Buildings in a region (empty for regions not opened yet).</summary>
    public IReadOnlyList<BuildingInstance> Buildings(ulong regionIndex)
        => _regions.TryGetValue(regionIndex, out var state)
            ? state.Buildings
            : Array.Empty<BuildingInstance>();

    /// <summary>Number of buildings in a region.</summary>
    public int BuildingCount(ulong regionIndex) => Buildings(regionIndex).Count;

    /// <summary>Records that the player has opened a region.</summary>
    public void MarkVisited(ulong regionIndex)
    {
        if (Meta.VisitedRegions.Add(regionIndex))
            Meta.UpdatedUtc = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Validates a site placement and returns its local footprint for the ghost.
    /// The footprint is always included, so a rejected preview can be drawn red.
    /// </summary>
    public PlacementResult Preview(BuildingDef def, RegionTile tile, int hexOrdinal, LocalCell localCenter)
    {
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(tile);

        var footprint = LocalGrid.Footprint(localCenter, def.FootprintRadius);
        if ((uint)hexOrdinal >= (uint)tile.HexCount)
            return PlacementResult.FailLocal($"Hex ordinal {hexOrdinal} out of range (0..{tile.HexCount - 1})", footprint);

        if (!IsTechUnlocked(def.RequiredTech))
            return PlacementResult.FailLocal($"requires tech: {def.RequiredTech}", footprint);

        var parentHex = tile.Cells[hexOrdinal];

        var biomeCode = tile.BiomeCode(hexOrdinal);
        if (!_world.Biomes.TryGet(biomeCode, out var biome))
            return PlacementResult.FailLocal($"Unknown biome code {biomeCode}", footprint);

        if (!biome.Buildable)
            return PlacementResult.FailLocal($"Biome {biome.Id} is not buildable", footprint);

        if (Rivers == null && EarthBuildings.RequiresRivers(def.Id))
            return PlacementResult.FailLocal("Requires Earth hydrology", footprint);
        if (Rivers is {} rivers)
        {
            foreach (var cell in footprint)
            {
                if (Bridges.Any(b => b.Span!.End == new Bank((ulong)parentHex, cell)))
                    return PlacementResult.FailLocal("Occupied by bridge endpoint", footprint);
                var ground = rivers.At(parentHex, biome, cell);
                bool allowed = def.Id switch
                {
                    "barge_port" => rivers.Navigable(ground.Level) && (ground.Bank || ground.Level == 6),
                    "bridge_high" or "bridge_low" => ground.Land >= 0,
                    "river_water_intake" => ground.Bank || (ground.Dry && LakeShore(parentHex, cell)),
                    _ => def.BuildOnWater switch
                    {
                        WaterPlacement.Required => ground.Water >= 0 && !ground.Bank,
                        WaterPlacement.Forbidden => ground.Dry,
                        _ => true,
                    },
                };
                if (!allowed) return PlacementResult.FailLocal("Footprint requires compatible land or water", footprint);
            }
            if (biome.WaterKind == WaterKind.River && _world.Biomes.TryGetById("earth.plains", out var plains))
                biome = plains;
        }
        else if (!WaterPlacementRules.Allows(def.BuildOnWater, biome))
            return PlacementResult.FailLocal(
                $"{WaterPlacementRules.Describe(biome)} violates water placement {def.BuildOnWater}", footprint);

        if (def.AllowedBiomeIds.Count > 0 && !def.AllowedBiomeIds.Contains(biome.Id))
            return PlacementResult.FailLocal($"Biome {biome.Id} not in allowed list", footprint);

        if (def.ForbiddenBiomeIds.Contains(biome.Id))
            return PlacementResult.FailLocal($"Biome {biome.Id} is forbidden", footprint);

        var score = tile.ScoreSite(hexOrdinal, _world, _siteConfig, Rivers == null ? def.BuildOnWater : WaterPlacement.Allowed);
        if (!score.Factors.Buildable)
            return PlacementResult.FailLocal("Site is not buildable", footprint);

        var composite = score.Factors.Composite(_siteConfig.Weights);
        if (composite < def.MinSiteScore)
            return PlacementResult.FailLocal($"Site score {composite:P0} below minimum {def.MinSiteScore:P0}", footprint);

        foreach (var cell in footprint)
        {
            if (!LocalGrid.IsInside(cell))
                return PlacementResult.FailLocal("Footprint extends outside the site grid", footprint);
        }

        SiteState? site = null;
        if (_regions.TryGetValue(tile.Entry.Index, out var region))
            region.TryGetSite(parentHex, out site);

        if (site is not null)
        {
            foreach (var cell in footprint)
            {
                if (site.TryGetAt(cell, out var occupant) && occupant is not null)
                    return PlacementResult.FailLocal($"Cell {cell} already occupied by {occupant.DefId}", footprint);
            }
        }

        var warnings = new List<string>();
        if (def.Prerequisites.Count > 0)
        {
            var present = new HashSet<string>(
                (site?.Installations ?? Array.Empty<BuildingInstance>()).Select(b => b.DefId),
                StringComparer.Ordinal);
            var missing = def.Prerequisites.Where(p => !present.Contains(p)).ToList();
            if (missing.Count > 0)
                warnings.Add($"Missing prerequisites: {string.Join(", ", missing)}");
        }

        return PlacementResult.OkLocal(footprint, warnings);
    }

    /// <summary>Validates and, on success, pays for and places an installation in a site.</summary>
    public PlacementResult TryPlace(BuildingDef def, RegionTile tile, int hexOrdinal, LocalCell localCenter)
    {
        if (EarthBuildings.IsBridge(def.Id)) return PlacementResult.Fail("Choose two banks");
        return Place(def, tile, hexOrdinal, localCenter, null);
    }

    private PlacementResult Place(BuildingDef def, RegionTile tile, int hexOrdinal, LocalCell localCenter, BridgeSpan? span,
        bool regional = false, bool preview = false)
    {
        var result = Preview(def, tile, hexOrdinal, localCenter);
        if (!result.Success)
            return result;

        var hex = (ulong)tile.Cells[hexOrdinal];
        if (Meta.Economy is { Depot.Hex: 0 } && _world.BodyKey == "earth" &&
            !DepotLand(tile, hexOrdinal, localCenter))
            return PlacementResult.FailLocal("Select a land site for the founding depot.", result.LocalFootprint);
        var stores = regional && Meta.Economy is { } body ? ConstructionStores(body, hex).ToArray() : null;
        var installation = preview ? Guid.Empty : Guid.NewGuid();
        if (!TryPay(def.Cost, out var paymentError, hex, stores, preview, MaterialReason.Construction, installation))
            return PlacementResult.FailLocal(paymentError, result.LocalFootprint);
        if (preview) return result;
        if (Meta.Economy is { } supply)
            foreach (var d in supply.Demands.Where(d => d.Hex == hex))
                d.Construction = Math.Max(0, d.Construction - def.Cost.GetValueOrDefault(d.Resource));

        var regionIndex = tile.Entry.Index;
        if (Meta.Economy is { Depot.Hex: 0 } economy) economy.Deploy(economy.Depot, hex);
        var operational = def.BuildTimeHours <= 0.0;

        GetRegion(regionIndex).Add(new BuildingInstance
        {
            Id = installation, DefId = def.Id,
            State = def.ModelSize switch
            {
                ModelSize.Small => new() { ["modelSize"] = "small" },
                ModelSize.Large => new() { ["modelSize"] = "large" },
                _ => new()
            },
            ParentHex = tile.Cells[hexOrdinal],
            LocalCenter = localCenter,
            LocalFootprint = result.LocalFootprint,
            Span = span,
            Status = operational ? BuildingStatus.Operational : BuildingStatus.Planned,
            Progress = operational ? 1.0 : 0.0,
            ConstructionStartTime = Meta.GameTimeHours,
            ConstructionCompleteTime = operational ? Meta.GameTimeHours : null,
        });

        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        Touch(regionIndex);
        return result;
    }

    /// <summary>
    /// Pays a building cost from credits and the stockpile. Nothing is deducted
    /// when any line is short, so a refused placement changes no state.
    /// </summary>
    private bool TryPay(IReadOnlyDictionary<string, double> cost, out string error, ulong hex = 0,
        Inventory[]? stores = null, bool preview = false, MaterialReason reason = MaterialReason.Manufacturing,
        Guid? order = null)
    {
        var body = Meta.Economy;
        var destination = hex;
        if (body != null && (hex == 0 || body.Depot.Hex == 0)) hex = body.Depot.Hex;
        foreach (var (resource, amount) in cost)
        {
            if (amount <= 0.0)
                continue;

            if (string.Equals(resource, "credits", StringComparison.Ordinal))
            {
                if (Meta.Credits + 1e-9 < amount)
                {
                    error = $"not enough credits: {amount:N0} needed, {Meta.Credits:N0} available";
                    return false;
                }

                continue;
            }

            var stored = body == null ? Meta.Stockpile.GetValueOrDefault(resource)
                : (stores ?? body.Local(hex)).Sum(store => store.Available(resource));
            if (stored < amount)
            {
                error = $"not enough {resource}: {amount:N1} needed, {stored:N1} available";
                return false;
            }
        }

        error = string.Empty;
        if (preview) return true;
        foreach (var (resource, amount) in cost)
        {
            if (amount <= 0.0)
                continue;

            if (string.Equals(resource, "credits", StringComparison.Ordinal))
            {
                Meta.Credits = Math.Max(0.0, Meta.Credits - amount);
                continue;
            }

            if (body != null)
                AgencyBodyState.Spend(stores ?? body.Local(hex), resource, amount, reason, order, destination);
            else Meta.Stockpile[resource] -= amount;
        }

        return true;
    }

    /// <summary>Removes one installation and schedules local material recovery in an agency.</summary>
    public bool TryRemove(RegionTile tile, int hexOrdinal, LocalCell localCell, out BuildingInstance? removed)
    {
        ArgumentNullException.ThrowIfNull(tile);

        removed = null;
        if ((uint)hexOrdinal >= (uint)tile.HexCount)
            return false;

        var regionIndex = tile.Entry.Index;
        var state = GetRegion(regionIndex);

        if (!state.TryGetAt(tile.Cells[hexOrdinal], localCell, out removed) || removed is null)
            return false;

        if (HasPendingProduction(removed) || HasEngineOrders(removed) || HasLocalOffices(regionIndex, removed.Id))
        {
            removed = null;
            return false;
        }

        Meta.Economy?.Orders.Remove(removed.Id);
        Meta.Economy?.DismantleStorage(removed.Id, Meta.GameTimeHours);
        if (removed.Office != null) _officeCount--;
        state.Remove(removed);
        _solarSites.Remove((ulong)removed.ParentHex);
        if (removed.DefId == EngineFactoryState.BuildingId)
            Meta.EngineFactories.Remove(removed.Id);
        if (_registry.TryGet(removed.DefId, out var definition) && definition is not null)
        {
            definition = removed.Span?.Scale(definition) ?? definition;
            if (Meta.Economy is { } body)
                body.BeginSalvage(removed, definition, Meta.GameTimeHours);
            else foreach (var (resource, amount) in definition.Cost)
            {
                if (amount <= 0) continue;
                if (resource == "credits") Meta.Credits += amount;
                else Meta.Stockpile[resource] = Meta.Stockpile.GetValueOrDefault(resource) + amount;
            }
        }
        Touch(regionIndex);
        return true;
    }

    /// <summary>Removes every building in the region and returns how many were removed.</summary>
    public int Clear(RegionTile tile)
    {
        ArgumentNullException.ThrowIfNull(tile);

        var regionIndex = tile.Entry.Index;
        var region = GetRegion(regionIndex);
        if (region.Buildings.Any(HasPendingProduction) || region.Buildings.Any(HasEngineOrders) || Offices().Any(o =>
            o.Region != regionIndex && o.Host.Office!.HeadquartersRegion == regionIndex))
            return 0;

        foreach (var building in region.Buildings)
        {
            if (building.DefId == EngineFactoryState.BuildingId) Meta.EngineFactories.Remove(building.Id);
            Meta.Economy?.Orders.Remove(building.Id);
            Meta.Economy?.DismantleStorage(building.Id, Meta.GameTimeHours);
            _solarSites.Remove((ulong)building.ParentHex);
            if (Meta.Economy is { } body && _registry.TryGet(building.DefId, out var def) && def != null)
                body.BeginSalvage(building, building.Span?.Scale(def) ?? def, Meta.GameTimeHours);
        }
        _officeCount -= region.Buildings.Count(b => b.Office != null);
        var removed = region.Clear();

        if (removed > 0)
            Touch(regionIndex);

        return removed;
    }

    /// <summary>Returns the installation occupying a local cell of a site, if any.</summary>
    public bool TryGetAt(RegionTile tile, int hexOrdinal, LocalCell localCell, out BuildingInstance? building)
    {
        ArgumentNullException.ThrowIfNull(tile);

        building = null;
        if ((uint)hexOrdinal >= (uint)tile.HexCount)
            return false;

        return GetRegion(tile.Entry.Index).TryGetAt(tile.Cells[hexOrdinal], localCell, out building);
    }

    /// <summary>Sites in a region, keyed by parent fine hex.</summary>
    public IReadOnlyDictionary<ulong, SiteState> Sites(ulong regionIndex)
        => _regions.TryGetValue(regionIndex, out var region)
            ? region.Sites
            : new Dictionary<ulong, SiteState>();

    /// <summary>
    /// Validates stored installations against the live tile and installs them.
    /// Local footprints are rebuilt from the definition, so a save only needs the
    /// parent hex and local centre; records that no longer fit are dropped.
    /// </summary>
    public RegionLoadReport InstallRegion(RegionLoadResult stored, RegionTile tile)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(tile);

        var regionIndex = tile.Entry.Index;
        if (stored.RegionIndex != regionIndex)
            throw new ArgumentException(
                $"Stored region {stored.RegionIndex} does not match tile {regionIndex}.", nameof(stored));

        var warnings = new List<string>(stored.Warnings);
        var accepted = new List<BuildingInstance>(stored.Buildings.Count);
        var claimed = new Dictionary<ulong, Dictionary<LocalCell, BuildingInstance>>();
        var ordinals = BuildOrdinalMap(tile);

        foreach (var candidate in stored.Buildings)
        {
            if (!_registry.TryGet(candidate.DefId, out var def) || def is null)
            {
                warnings.Add($"{candidate.DefId}: unknown building definition");
                continue;
            }

            var parentHex = (ulong)candidate.ParentHex;
            if (!ordinals.TryGetValue(parentHex, out var hexOrdinal))
            {
                warnings.Add($"{def.Id}: parent hex {parentHex} is not in region {regionIndex}");
                continue;
            }

            var footprint = LocalGrid.Footprint(candidate.LocalCenter, def.FootprintRadius);
            if (footprint.Any(cell => !LocalGrid.IsInside(cell)))
            {
                warnings.Add($"{def.Id} at {parentHex}: footprint outside the site grid");
                continue;
            }

            if (!claimed.TryGetValue(parentHex, out var occupancy))
                claimed[parentHex] = occupancy = new Dictionary<LocalCell, BuildingInstance>();

            BuildingInstance? clash = null;
            foreach (var cell in footprint)
            {
                if (occupancy.TryGetValue(cell, out var other))
                {
                    clash = other;
                    break;
                }
            }

            if (clash is not null)
            {
                warnings.Add($"{def.Id} at {parentHex}: overlaps {clash.DefId} in the same site");
                continue;
            }

            var building = candidate with
            {
                Id = candidate.Id == Guid.Empty ? Guid.NewGuid() : candidate.Id,
                ParentHex = tile.Cells[hexOrdinal],
                LocalFootprint = footprint,
            };

            accepted.Add(building);
            foreach (var cell in footprint)
                occupancy[cell] = building;
        }

        ValidateOffices(regionIndex, accepted);
        var incomingStaff = accepted.Select(b => b.Office?.Staff).OfType<Specialist>().Select(s => s.Id).ToHashSet();
        if (incomingStaff.Count > 0 && _developed.Where(r => r != regionIndex).SelectMany(Buildings)
            .Any(b => b.Office?.Staff is { } person && incomingStaff.Contains(person.Id)))
            throw new InvalidDataException("Specialist already assigned in another region.");
        _officeCount += accepted.Count(b => b.Office != null) - Buildings(regionIndex).Count(b => b.Office != null);
        GetRegion(regionIndex).ReplaceAll(accepted);
        TrackRegion(regionIndex);
        MarkVisited(regionIndex);

        return new RegionLoadReport(
            regionIndex,
            accepted.Count,
            stored.Buildings.Count - accepted.Count,
            warnings);
    }

    /// <summary>Longest single simulation step. Callers may pass any duration.</summary>
    public const double MaxTickHours = 0.25;

    /// <summary>
    /// Advances time and simulates every region installed in memory. AgencySimulation installs all developed shards.
    /// </summary>
    public TickReport Tick(double hours)
    {
        if (hours <= 0.0 || double.IsNaN(hours) || double.IsInfinity(hours))
            return TickReport.None;

        var remaining = hours;
        var completed = 0;
        var idled = 0;
        var arrived = 0;
        var steps = 0;

        while (remaining > 1e-9)
        {
            var step = Math.Min(remaining, MaxTickHours);
            var report = Step(step);
            completed += report.Completed;
            idled += report.Idled;
            arrived += report.Arrived;
            steps += report.Steps;
            remaining -= step;
        }

        if (steps > 0)
            Meta.UpdatedUtc = DateTimeOffset.UtcNow;

        return new TickReport(hours, steps, completed, idled, arrived);
    }

    /// <summary>Pauses or resumes one installation's construction or operation.</summary>
    public bool TrySetPaused(RegionTile tile, int hexOrdinal, LocalCell localCell, bool paused, out string error)
    {
        ArgumentNullException.ThrowIfNull(tile);

        if (!TryGetAt(tile, hexOrdinal, localCell, out var building) || building is null)
        {
            error = "no installation on this cell";
            return false;
        }

        return TrySetPaused(tile.Entry.Index, building, paused, out error);
    }

    internal bool TrySetPaused(ulong region, BuildingInstance building, bool paused, out string error)
    {
        if (building.Status is BuildingStatus.Destroyed or BuildingStatus.Damaged)
        {
            error = $"cannot pause a {building.Status.ToString().ToLowerInvariant()} building";
            return false;
        }

        building.Paused = paused;
        building.StatusReason = paused
            ? building.Status is BuildingStatus.Planned or BuildingStatus.UnderConstruction
                ? "construction paused"
                : "paused"
            : string.Empty;

        Touch(region);
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Current power balance and status counts for one region. Reflects the last
    /// tick (or placement) without mutating anything.
    /// </summary>
    public RegionEconomy GetEconomy(ulong regionIndex)
    {
        if (!_regions.TryGetValue(regionIndex, out var region))
            return RegionEconomy.Empty;

        var supply = 0.0;
        var demand = 0.0;
        var idle = 0;
        var operational = 0;
        var construction = 0;
        var hazard = ActiveEnvironment(regionIndex);

        foreach (var building in region.Buildings)
        {
            if (!_registry.TryGet(building.DefId, out var def) || def is null)
                continue;

            switch (building.Status)
            {
                case BuildingStatus.Operational:
                    operational++;
                    if (building.Paused || (building.DefId == EngineFactoryState.BuildingId && !HasEngineOrders(building)))
                        break;
                    if (def.PowerKw < 0.0)
                        supply += Generation(building, def, hazard);
                    else
                        demand += def.PowerKw;
                    break;

                case BuildingStatus.Idle:
                    idle++;
                    break;

                case BuildingStatus.Planned or BuildingStatus.UnderConstruction:
                    construction++;
                    break;
            }
        }

        return new RegionEconomy(supply, demand, idle, operational, construction);
    }

    internal TickReport Step(double hours, bool settleAgency = true)
    {
        var previousHour = Meta.GameTimeHours;
        Meta.GameTimeHours += hours;
        if (Meta.Economy is { } economy) economy.Ledger.StepHour = Meta.GameTimeHours;
        CheckEnvironment(previousHour);

        var completed = 0;
        var idled = 0;
        var arrived = 0;
        var steps = 1;

        var technicalProbability = _developed.Count == 0 ? 0 : TechnicalHazardPerHour * hours;
        _gridLoads.Clear();
        _generation.Clear();
        // Sorted region order makes shared-stockpile updates reproducible.
        foreach (var regionIndex in _developed)
        {
            var region = _regions[regionIndex];

            AdvanceMaintenance(region, technicalProbability);
            SimulateRegion(region, hours, ref completed, ref idled);
            AdvanceSpecialists(region, hours);
        }

        if (Meta.Economy is { Depot.Hex: not 0 } body) RunGrid(body, hours, ref idled);
        AdvanceAdministration(hours);
        DelaySurfaceTraffic(hours);
        CheckCarrierFailures();
        CheckRoutes();
        arrived += CompleteRoverArrivals();
        UnloadCargo();
        Recover(hours);
        if (settleAgency)
        {
            SettleExpiredContracts();
            TryRaiseRandomEvent();
        }

        return new TickReport(hours, steps, completed, idled, arrived);
    }

    private int CompleteRoverArrivals()
    {
        var arrived = 0;
        var now = Meta.GameTimeHours;

        foreach (var rover in Meta.Rovers
                     .Where(item => item.Status == RoverStatus.Enroute
                                    && item.ArrivalGameHour is not null
                                    && item.ArrivalGameHour <= now)
                     .OrderBy(item => item.Id, StringComparer.Ordinal)
                     .ToList())
        {
            rover.LocationRegion = rover.DestinationRegion;
            rover.LocationHex = rover.DestinationHex;
            rover.LocationPart = rover.DestinationPart;
            rover.Route = null;
            rover.DestinationRegion = null;
            rover.DestinationHex = null;
            rover.DepartureGameHour = null;
            rover.ArrivalGameHour = null;
            rover.Status = RoverStatus.Docked;
            _roverRoutes.Remove(rover.Id);
            arrived++;
        }

        return arrived;
    }

    private void SimulateRegion(RegionState region, double hours, ref int completed, ref int idled)
    {
        var candidates = new List<Candidate>(region.Buildings.Count);
        var now = Meta.GameTimeHours;

        foreach (var building in region.Buildings)
        {
            if (!_registry.TryGet(building.DefId, out var def) || def is null)
                continue;

            def = building.Span?.Scale(def) ?? def;
            if (building.Status is not (BuildingStatus.Planned or BuildingStatus.UnderConstruction))
                Meta.Economy?.UpdateStorage(building);
            if (building.Capacity == 0)
                continue;

            if (building.Status is BuildingStatus.Planned or BuildingStatus.UnderConstruction)
            {
                if (building.Paused)
                {
                    building.StatusReason = "construction paused";
                    continue;
                }

                if (def.BuildTimeHours <= 0.0)
                {
                    CompleteConstruction(building, now);
                    completed++;
                    continue;
                }

                building.Status = BuildingStatus.UnderConstruction;
                building.StatusReason = string.Empty;
                building.Progress = Math.Min(1.0, building.Progress + hours / def.BuildTimeHours);

                if (building.Progress >= 1.0 - 1e-9)
                {
                    CompleteConstruction(building, now);
                    completed++;
                }

                continue;
            }

            // Operational/Idle is recomputed every step so a power or input
            // recovery reactivates the building without special cases.
            building.Status = BuildingStatus.Operational;
            building.StatusReason = building.Paused ? "paused" : string.Empty;

            if (building.Paused)
                continue;

            if (Meta.Economy is { Depot.Hex: not 0 } economy && Recipe.IsPlant(def.Id))
            {
                if (!economy.Orders.TryGetValue(building.Id, out var batch)
                    || batch.Stage is ProductionStage.Cancelled or ProductionStage.Completed) continue;
                // Grandfather issued v10 buffers, including those held by a legacy smelter.
                if (batch.Stage is not (ProductionStage.InProgress or ProductionStage.AwaitingPutaway)
                    && BatchBlock(building, Recipe.Catalogue[batch.RecipeIndex]) is { } reason)
                {
                    building.Status = BuildingStatus.Idle;
                    building.StatusReason = reason;
                    idled++;
                    continue;
                }
            }

            if (def.Id == BuildingCatalogue.Co2Collector)
            {
                if (CollectAtmosphere(building, def, hours, preview: true) is { } blocked)
                {
                    building.Status = BuildingStatus.Idle;
                    building.StatusReason = blocked;
                    idled++;
                    continue;
                }
            }
            else if (def.MaintenancePerHour.Count > 0 && !TryPay(def.MaintenancePerHour, out _, (ulong)building.ParentHex,
                reason: MaterialReason.Maintenance, order: building.Id))
            {
                building.Status = BuildingStatus.Idle;
                building.StatusReason = "maintenance unpaid";
                if (Meta.Economy?.Warehouses.TryGetValue(building.Id, out var store) == true)
                    store.Accessible = false;
                idled++;
                continue;
            }

            if (def.Id != EngineFactoryState.BuildingId || HasEngineOrders(building))
                candidates.Add(new Candidate(building, def));
        }

        if (candidates.Count == 0)
            return;

        var hazard = ActiveEnvironment(region.RegionIndex);
        if (Meta.Economy is { Depot.Hex: not 0 })
        {
            foreach (var c in candidates)
            {
                var hex = (ulong)c.Building.ParentHex;
                if (c.Def.PowerKw < 0)
                    _generation[hex] = _generation.GetValueOrDefault(hex) + Generation(c.Building, c.Def, hazard);
                else _gridLoads.Add(c);
            }
            return;
        }
        var active = ApplyPowerBalance(candidates, hazard, ref idled);
        ApplyInputBalance(active, hours, ref idled);
        ApplyThroughput(active, hours);
        foreach (var candidate in active)
        {
            if (candidate.Def.Id == EngineFactoryState.BuildingId && candidate.Building.Status == BuildingStatus.Operational)
                AdvanceFactory(candidate.Building.Id, hours * candidate.Building.Capacity);
        }
    }

    private List<Candidate> ApplyPowerBalance(List<Candidate> candidates, EnvironmentalEvent? hazard, ref int idled)
    {
        var active = new List<Candidate>(candidates.Count);
        var supply = 0.0;

        foreach (var candidate in candidates)
        {
            if (candidate.Def.PowerKw < 0.0)
                supply += Generation(candidate.Building, candidate.Def, hazard);
            else if (candidate.Def.PowerKw <= 0.0)
                active.Add(candidate);
        }

        var consumers = candidates
            .Where(candidate => candidate.Def.PowerKw > 0.0)
            .OrderBy(candidate => ConsumptionPriority(candidate.Def.Category))
            .ThenBy(candidate => candidate.Building.Id.ToString("D"), StringComparer.Ordinal);

        var remaining = supply;
        foreach (var consumer in consumers)
        {
            if (consumer.Def.PowerKw <= remaining + 1e-9)
            {
                remaining -= consumer.Def.PowerKw;
                active.Add(consumer);
                continue;
            }

            consumer.Building.Status = BuildingStatus.Idle;
            consumer.Building.StatusReason =
                $"power deficit: needs {consumer.Def.PowerKw:F0} kW, {remaining:F0} kW available";
            idled++;
        }

        return active;
    }

    private void ApplyInputBalance(List<Candidate> active, double hours, ref int idled)
    {
        var resources = active
            .SelectMany(candidate => candidate.Def.ThroughputPerHour.Keys)
            .Where(resource => !string.Equals(resource, "power", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(resource => resource, StringComparer.Ordinal)
            .ToList();

        foreach (var resource in resources)
        {
            while (true)
            {
                var net = 0.0;
                foreach (var candidate in active)
                    net += candidate.Def.ThroughputPerHour.GetValueOrDefault(resource) * candidate.Building.Capacity;

                var projected = Meta.Stockpile.GetValueOrDefault(resource) + net * hours;
                if (projected >= -1e-9)
                    break;

                var consumer = active
                    .Where(candidate => candidate.Def.ThroughputPerHour.GetValueOrDefault(resource) < 0.0)
                    .OrderBy(candidate => ConsumptionPriority(candidate.Def.Category))
                    .ThenBy(candidate => candidate.Building.CrewCapacity(candidate.Def))
                    .ThenBy(candidate => candidate.Building.Id.ToString("D"), StringComparer.Ordinal)
                    .FirstOrDefault();

                if (consumer is null)
                    break;

                active.Remove(consumer);
                consumer.Building.Status = BuildingStatus.Idle;
                consumer.Building.StatusReason = LifeSupportResources.Contains(resource)
                    ? $"life support shortfall: {resource}"
                    : $"input shortage: {resource}";
                idled++;
            }
        }
    }

    private void ApplyThroughput(List<Candidate> active, double hours)
    {
        foreach (var candidate in active)
        {
            foreach (var (resource, perHour) in candidate.Def.ThroughputPerHour)
            {
                if (string.Equals(resource, "power", StringComparison.Ordinal) || perHour == 0.0)
                    continue;

                var current = Meta.Stockpile.GetValueOrDefault(resource);
                Meta.Stockpile[resource] = Math.Max(0.0, current + perHour * hours * candidate.Building.Capacity);
            }

            if (candidate.Def.SciencePerHour > 0.0)
                Meta.SciencePoints += candidate.Def.SciencePerHour * hours * candidate.Building.Capacity;
        }
    }

    private static void CompleteConstruction(BuildingInstance building, double now)
    {
        building.Progress = 1.0;
        building.Status = BuildingStatus.Operational;
        building.ConstructionCompleteTime = now;
        building.StatusReason = string.Empty;
    }

    private static readonly HashSet<string> LifeSupportResources =
        new(StringComparer.Ordinal) { "oxygen", "water", "food" };

    /// <summary>Lower keeps power/inputs first when a region is short.</summary>
    private static int ConsumptionPriority(BuildingCategory category) => category switch
    {
        BuildingCategory.LifeSupport => 0,
        BuildingCategory.Habitat => 1,
        BuildingCategory.Science => 2,
        BuildingCategory.Production => 3,
        BuildingCategory.Storage => 4,
        BuildingCategory.Logistics => 5,
        BuildingCategory.Special => 6,
        BuildingCategory.Defense => 7,
        _ => 8,
    };

    private sealed record Candidate(BuildingInstance Building, BuildingDef Def);

    private void TrackRegion(ulong regionIndex)
    {
        _connections = null;
        _loaded.Add(regionIndex);
        if (BuildingCount(regionIndex) == 0) _developed.Remove(regionIndex);
        else if (!_developed.Contains(regionIndex)) _developed.Add(regionIndex);
    }

    private void Touch(ulong regionIndex)
    {
        TrackRegion(regionIndex);
        if (_officeCount > 0) Network(assignUnclaimed: true);
        Meta.VisitedRegions.Add(regionIndex);
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        RegionChanged?.Invoke(regionIndex);
    }

    private static Dictionary<ulong, int> BuildOrdinalMap(RegionTile tile)
    {
        var ordinals = new Dictionary<ulong, int>(tile.HexCount);
        for (var i = 0; i < tile.HexCount; i++)
            ordinals[(ulong)tile.Cells[i]] = i;

        return ordinals;
    }
}

/// <summary>Outcome of advancing the clock: buildings finished/stalled and rovers arrived.</summary>
public readonly record struct TickReport(double Hours, int Steps, int Completed, int Idled, int Arrived = 0)
{
    public static TickReport None => new(0.0, 0, 0, 0, 0);

    /// <summary>True when time actually advanced.</summary>
    public bool Changed => Steps > 0;
}

/// <summary>Power and status summary for one region, shown in the HUD.</summary>
public readonly record struct RegionEconomy(
    double SupplyKw,
    double DemandKw,
    int IdleCount,
    int OperationalCount,
    int UnderConstructionCount)
{
    public static RegionEconomy Empty => new(0.0, 0.0, 0, 0, 0);

    public double NetKw => SupplyKw - DemandKw;

    public bool HasDeficit => DemandKw > SupplyKw + 1e-9 || IdleCount > 0;
}

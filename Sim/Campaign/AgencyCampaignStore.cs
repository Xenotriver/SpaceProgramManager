using H3;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sim.Time;
using Sim.Mission;
using Sim.World;

namespace Sim.Campaign;

/// <summary>Version 8 agency metadata; v7 loads in memory and legacy body-keyed slots remain read-only.</summary>
public sealed class AgencyCampaignStore
{
    public const int Version = 8;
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
        if (file is null || file.Format != CampaignStore.FormatId
            || file.Version is not (7 or Version) || file.State is null)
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
            var existing = Load(state.Fingerprints);
            if (existing.GenerationId != state.GenerationId)
                throw new InvalidDataException("A different agency owns this slot; it was not changed.");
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
            || !double.IsFinite(state.SciencePoints) || state.SciencePoints < 0
            || string.IsNullOrWhiteSpace(state.Name)
            || state.GenerationId == Guid.Empty
            || state.Fingerprints is null || state.Bodies is null
            || !state.Bodies.ContainsKey(state.ActiveBodyKey)
            || state.CreatedUtc.Offset != TimeSpan.Zero
            || state.UpdatedUtc.Offset != TimeSpan.Zero
            || state.RngSeed == 0 || state.RngState == 0
            || state.UnlockedTechs is null || state.Contracts is null
            || state.PendingEvents is null || state.EventLog is null)
            throw new InvalidDataException("Invalid agency scenario, calendar or economy.");
        if (state.Fingerprints.Count != expected.Count || state.Bodies.Count != expected.Count)
            throw new InvalidDataException("Agency body set differs from the available bakes.");
        foreach (var (key, fingerprint) in expected)
        {
            if (!state.Fingerprints.TryGetValue(key, out var stored) || stored != fingerprint
                || !state.Bodies.TryGetValue(key, out var body) || body is null)
                throw new InvalidDataException($"Bake mismatch or missing body: {key}.");
            if (body.Stockpile is null || body.EngineInventory is null
                || body.TankInventory is null || body.PayloadInventory is null
                || body.Launchers is null || body.PartOrders is null)
                throw new InvalidDataException($"Missing inventory or vehicles on {key}.");
            if (body.Stockpile.Any(pair => string.IsNullOrWhiteSpace(pair.Key)
                    || !double.IsFinite(pair.Value) || pair.Value < 0)
                || body.EngineInventory.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value < 0)
                || body.TankInventory.Any(pair => MissionParts.Tank(pair.Key) is null || pair.Value < 0)
                || body.PayloadInventory.Any(pair => MissionParts.Payload(pair.Key) is null || pair.Value < 0))
                throw new InvalidDataException($"Invalid inventory on {key}.");
            var launcherIds = new HashSet<Guid>();
            foreach (var launcher in body.Launchers)
            {
                if (launcher is null || launcher.Id == Guid.Empty || !launcherIds.Add(launcher.Id)
                    || launcher.BodyKey != key)
                    throw new InvalidDataException($"Invalid launcher on {key}.");
                try { _ = VehicleAssembly.Manifest(launcher); }
                catch (ArgumentException ex) { throw new InvalidDataException($"Invalid launcher on {key}.", ex); }
            }
            if (body.PartOrders.Count > 8 || body.PartOrders.Any(order => order.Id == Guid.Empty
                || order.Quantity is < 1 or > 32 || !double.IsFinite(order.RemainingHours)
                || order.RemainingHours <= 0
                || (order.Kind == ProducedPartKind.Tank ? MissionParts.Tank(order.PartId) is null
                    : order.Kind != ProducedPartKind.Payload || MissionParts.Payload(order.PartId) is null)))
                throw new InvalidDataException($"Invalid production queue on {key}.");
        }
        if (state.Satellites is null || state.Flights is null || state.LunarFlights is null)
            throw new InvalidDataException("Missing agency flight assets.");
        var ids = new HashSet<Guid>();
        foreach (var satellite in state.Satellites)
        {
            if (satellite is null || satellite.Slot is null
                || satellite.Id == Guid.Empty || !ids.Add(satellite.Id)
                || !state.Bodies.ContainsKey(satellite.Slot.BodyKey)
                || !double.IsFinite(satellite.DeploymentGameHour)
                || satellite.DeploymentGameHour is < 0 || satellite.DeploymentGameHour > state.GameTimeHours
                || !double.IsFinite(satellite.ServiceLifeHours) || satellite.ServiceLifeHours <= 0
                || !double.IsFinite(satellite.Reliability) || satellite.Reliability is < 0 or > 1
                || !ValidTargetRegion(satellite.TargetAreaRegion, satellite.Slot.BodyKey, state))
                throw new InvalidDataException("Invalid satellite asset.");
            try { _ = OrbitGeometry.PeriodHours(satellite.Slot.BodyKey, satellite.Slot.AltitudeKm); }
            catch (ArgumentOutOfRangeException ex) { throw new InvalidDataException("Invalid satellite orbit.", ex); }
        }
        var flightIds = new HashSet<Guid>();
        foreach (var flight in state.Flights)
        {
            if (flight is null || flight.Target is null || flight.Result is null
                || flight.Id == Guid.Empty || !flightIds.Add(flight.Id)
                || !state.Bodies.TryGetValue(flight.BodyKey, out var body)
                || body.Launchers.All(launcher => launcher.Id != flight.LauncherId || !launcher.Launched)
                || flight.Target.BodyKey != flight.BodyKey
                || !double.IsFinite(flight.LaunchGameHour)
                || flight.LaunchGameHour < 0 || flight.LaunchGameHour > state.GameTimeHours
                || !double.IsFinite(flight.Result.DurationSeconds)
                || flight.Result.DurationSeconds < 0
                || !ValidVector(flight.Result.FinalPositionM)
                || !ValidVector(flight.Result.FinalVelocityMps)
                || !ValidTargetRegion(flight.TargetAreaRegion, flight.BodyKey, state))
                throw new InvalidDataException("Invalid mission flight record.");
        }
        foreach (var flight in state.LunarFlights)
        {
            if (flight is null || flight.Id == Guid.Empty || !flightIds.Add(flight.Id)
                || flight.ParkingOrbit?.BodyKey != KnownBodies.Earth
                || flight.Window is null || flight.Ascent is null
                || !state.Bodies.TryGetValue(KnownBodies.Earth, out var earth)
                || earth.Launchers.All(launcher => launcher.Id != flight.LauncherId || !launcher.Launched)
                || !double.IsFinite(flight.LaunchGameHour)
                || flight.LaunchGameHour < 0 || flight.LaunchGameHour > state.GameTimeHours
                || !double.IsFinite(flight.TargetApproachAltitudeKm)
                || flight.TargetApproachAltitudeKm is < 10 or > 60_000
                || flight.ActualApproachAltitudeKm is { } altitude && !double.IsFinite(altitude)
                || (flight.Outcome is LunarFlightOutcome.LaunchFailed or LunarFlightOutcome.NoTransfer)
                    != (flight.ActualApproachAltitudeKm is null)
                || !double.IsFinite(flight.InjectionDeltaVMps) || flight.InjectionDeltaVMps < 0
                || !double.IsFinite(flight.CaptureDeltaVMps) || flight.CaptureDeltaVMps < 0
                || !double.IsFinite(flight.RemainingDeltaVMps) || flight.RemainingDeltaVMps < 0
                || flight.Window.LaunchUtc.Offset != TimeSpan.Zero
                || flight.Window.ArrivalUtc <= flight.Window.BurnUtc
                || !ValidVector(flight.Ascent.FinalPositionM)
                || !ValidVector(flight.Ascent.FinalVelocityMps)
                || !Enum.IsDefined(flight.Goal) || !Enum.IsDefined(flight.Outcome)
                || (flight.Outcome == LunarFlightOutcome.Orbit) != (flight.CapturedOrbit is not null)
                || flight.CaptureByPayload && flight.Outcome != LunarFlightOutcome.Orbit
                || flight.CapturedOrbit is { } orbit
                    && (orbit.BodyKey != KnownBodies.Moon || orbit.AltitudeKm <= 0
                        || !double.IsFinite(orbit.AltitudeKm)
                        || !double.IsFinite(orbit.InclinationDeg)
                        || orbit.InclinationDeg is < 0 or > 180
                        || !double.IsFinite(orbit.AscendingNodeDeg)))
                throw new InvalidDataException("Invalid lunar flight record.");
            if (flight.Insertion is { } insertion
                && (flight.Goal != LunarMissionGoal.Orbit || !flight.CaptureByPayload
                    || !double.IsFinite(insertion.PeriapsisKm) || insertion.PeriapsisKm <= 0
                    || !double.IsFinite(insertion.ApoapsisKm) || insertion.ApoapsisKm < insertion.PeriapsisKm
                    || !double.IsFinite(insertion.InclinationDeg) || insertion.InclinationDeg is < 0 or > 180
                    || !double.IsFinite(insertion.AscendingNodeDeg) || !double.IsFinite(insertion.PhaseDeg)
                    || !double.IsFinite(insertion.ConsumedPropellantKg) || insertion.ConsumedPropellantKg < 0
                    || !double.IsFinite(insertion.RemainingPropellantKg) || insertion.RemainingPropellantKg < 0))
                throw new InvalidDataException("Invalid lunar insertion record.");
            if (flight.TransferTelemetry is { } path)
            {
                if (flight.InjectionBurn is null || path.Count == 0)
                    throw new InvalidDataException("Missing lunar transfer telemetry.");
                var previous = 0.0;
                foreach (var sample in path)
                {
                    if (sample is null || !double.IsFinite(sample.HoursAfterBurn)
                        || sample.HoursAfterBurn <= previous
                        || !double.IsFinite(sample.EarthDistanceKm) || sample.EarthDistanceKm <= 0
                        || !double.IsFinite(sample.MoonDistanceKm) || sample.MoonDistanceKm <= 0
                        || !double.IsFinite(sample.MoonRelativeSpeedMps) || sample.MoonRelativeSpeedMps < 0
                        || !ValidVector(sample.MoonRelativePositionKm)
                        || !ValidVector(sample.MoonRelativeVelocityKmPerSecond))
                        throw new InvalidDataException("Invalid lunar transfer sample.");
                    previous = sample.HoursAfterBurn;
                }
            }
            if (flight.InjectionBurn is { } burn
                && (!burn.Completed || burn.RequestedDeltaVMps != flight.InjectionDeltaVMps
                    || burn.ConsumedPropellantKg <= 0 || !double.IsFinite(burn.ConsumedPropellantKg)
                    || burn.FinalStageIndex < flight.Ascent.FinalStageIndex
                    || burn.FinalStageIndex >= earth.Launchers.First(item => item.Id == flight.LauncherId).Stages.Count
                    || !double.IsFinite(burn.FinalMassKg) || burn.FinalMassKg <= 0
                    || burn.FinalMassKg >= flight.Ascent.FinalMassKg
                    || burn.ConsumedPropellantKg > flight.Ascent.FinalMassKg - burn.FinalMassKg + 1e-6
                    || !double.IsFinite(burn.FinalRemainingPropellantKg)
                    || burn.FinalRemainingPropellantKg < 0
                    || burn.FinalRemainingPropellantKg > VehicleAssembly.Manifest(
                        earth.Launchers.First(item => item.Id == flight.LauncherId))
                        .Stages[burn.FinalStageIndex].PropellantKg
                    || !double.IsFinite(burn.RemainingIdealDeltaVMps)
                    || burn.RemainingIdealDeltaVMps < 0
                    || Math.Abs(burn.RemainingIdealDeltaVMps - flight.RemainingDeltaVMps) > 1e-5
                    || flight.Outcome is LunarFlightOutcome.LaunchFailed or LunarFlightOutcome.NoTransfer))
                throw new InvalidDataException("Invalid lunar injection burn record.");
        }
    }

    private static bool ValidVector(Vector3d vector)
        => double.IsFinite(vector.X) && double.IsFinite(vector.Y)
            && double.IsFinite(vector.Z);

    private static bool ValidTargetRegion(ulong? regionValue, string bodyKey, AgencyCampaign state)
    {
        if (regionValue is null) return true;
        if (!state.Fingerprints.TryGetValue(bodyKey, out var fingerprint)) return false;
        var region = new H3Index(regionValue.Value);
        return region.IsValidCell && region.Resolution == fingerprint.RegionResolution;
    }

    private sealed record CampaignFile(string Format, int Version, AgencyCampaign State);
}

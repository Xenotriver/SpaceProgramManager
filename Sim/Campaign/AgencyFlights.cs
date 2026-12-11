using H3;
using Sim.Hex;
using Sim.Mission;
using Sim.World;

namespace Sim.Campaign;

public sealed record MissionFlightRecord(Guid Id, Guid LauncherId, string BodyKey,
    OrbitTarget Target, double LaunchGameHour, GuidedFlightResult Result,
    string? ContractId = null, ulong? TargetAreaRegion = null);

public enum LunarMissionGoal { Flyby, Orbit }
public enum LunarFlightOutcome { LaunchFailed, NoTransfer, Miss, Impact, Flyby, Orbit, NoCaptureFuel }

public sealed record LunarFlightRecord(Guid Id, Guid LauncherId, LunarMissionGoal Goal,
    LunarFlightOutcome Outcome, double LaunchGameHour, OrbitTarget ParkingOrbit,
    LunarWindow Window, double TargetApproachAltitudeKm, double? ActualApproachAltitudeKm,
    double InjectionDeltaVMps, double CaptureDeltaVMps,
    double RemainingDeltaVMps, GuidedFlightResult Ascent, OrbitalSlot? CapturedOrbit = null,
    bool CaptureByPayload = false)
{
    // Absent in older v8 records; those results remain historical.
    public PropellantBurnResult? InjectionBurn { get; init; }
    public LunarInsertionResult? Insertion { get; init; }
    public IReadOnlyList<TranslunarSample>? TransferTelemetry { get; init; }
}

public sealed partial class AgencyCampaign
{
    public bool TryLaunchLunar(Guid launcherId, LunarMissionGoal goal, OrbitTarget parking,
        LunarWindow window, TranslunarResult approach, double launchLatitudeDeg,
        double launchLongitudeDeg, double diameterM, bool operationalPad,
        bool overridePrediction, out LunarFlightRecord? flight, out string reason,
        Func<DateTimeOffset, string?>? waitForWindow = null)
    {
        flight = null;
        if (!Bodies.TryGetValue(KnownBodies.Earth, out var earth)
            || earth.Launchers.FirstOrDefault(item => item.Id == launcherId) is not { } launcher
            || launcher.Launched || launcher.PayloadPartId is null || launcher.PayloadCount != 1)
        {
            reason = "Select a complete, unlaunched Earth vehicle.";
            return false;
        }
        if (!operationalPad || parking.BodyKey != KnownBodies.Earth
            || window.LaunchUtc < CurrentDateUtc || window.BurnUtc < window.LaunchUtc
            || window.ArrivalUtc <= window.BurnUtc
            || !Enum.IsDefined(goal)
            || !double.IsFinite(approach.InjectionDeltaVMps)
            || !double.IsFinite(approach.CaptureDeltaVMps)
            || !double.IsFinite(approach.CaptureOrbitAltitudeKm))
        {
            reason = "An operational Earth pad and a current lunar window are required.";
            return false;
        }
        VehicleManifest manifest;
        MissionBudget budget;
        var payloadPart = MissionParts.Payload(launcher.PayloadPartId)!;
        if (goal == LunarMissionGoal.Orbit && (payloadPart.CaptureMotor is null
            || !overridePrediction && payloadPart.LunarCaptureDeltaVCapacityMps < approach.CaptureDeltaVMps))
        {
            reason = "A payload with enough onboard lunar capture propulsion is required.";
            return false;
        }
        try
        {
            manifest = VehicleAssembly.Manifest(launcher);
            budget = MissionPlanner.Evaluate(manifest, parking, launchLatitudeDeg);
        }
        catch (ArgumentException ex)
        {
            reason = ex.Message;
            return false;
        }
        var required = budget.LaunchToParkingMps + budget.PlaneChangeMps
            + approach.InjectionDeltaVMps;
        if (!overridePrediction && (!budget.Feasible || !approach.CloseApproach
            || budget.VehicleIdealMps < required))
        {
            reason = "Lunar preflight lacks a safe encounter or enough delta-v; revise the plan or override the prediction.";
            return false;
        }
        GuidedFlightResult ascent;
        try
        {
            ascent = GuidedFlight.Simulate(manifest, parking, launchLatitudeDeg,
                launchLongitudeDeg, diameterM, launchUtc: window.LaunchUtc);
        }
        catch (ArgumentException ex)
        {
            reason = ex.Message;
            return false;
        }
        var available = ascent.OrbitAchieved
            ? VehicleAssembly.RemainingIdealDeltaV(manifest, ascent) : 0;
        var burnAfterAscent = (window.BurnUtc - window.LaunchUtc).TotalSeconds
            >= ascent.DurationSeconds;
        var actualApproach = approach;
        if (ascent.OrbitAchieved && burnAfterAscent)
            actualApproach = TranslunarTrajectory.Solve(window, parking,
                launchLatitudeDeg, launchLongitudeDeg,
                approach.TargetApproachAltitudeKm, ascent: ascent);
        var injectionBurn = ascent.OrbitAchieved && burnAfterAscent
            ? VehicleAssembly.Burn(manifest, ascent, actualApproach.InjectionDeltaVMps)
            : null;
        var outcome = ascent.OrbitAchieved && !burnAfterAscent
            ? LunarFlightOutcome.NoTransfer
            : ResolveLunarOutcome(LunarMissionGoal.Flyby, ascent.OrbitAchieved,
                injectionBurn is { Completed: false } ? 0 : available,
                actualApproach);
        LunarInsertionResult? insertion = null;
        TranslunarSample? insertionPoint = null;
        if (goal == LunarMissionGoal.Orbit && outcome == LunarFlightOutcome.Flyby)
        {
            var closest = actualApproach.Samples.MinBy(sample => sample.MoonDistanceKm)!;
            insertion = LunarInsertion.Execute(closest, payloadPart);
            outcome = insertion is null ? LunarFlightOutcome.NoCaptureFuel : LunarFlightOutcome.Orbit;
            if (insertion is not null) insertionPoint = closest;
        }
        if (waitForWindow?.Invoke(window.LaunchUtc) is { } interruption)
        {
            reason = interruption;
            return false;
        }
        var launchDelayHours = Math.Max(0, (window.LaunchUtc - CurrentDateUtc).TotalHours);
        AdvanceProduction(launchDelayHours, key => Bodies[key].PartFactoryOperational);
        var arrivalHours = outcome is LunarFlightOutcome.LaunchFailed or LunarFlightOutcome.NoTransfer
            ? Math.Ceiling(ascent.DurationSeconds / 3600)
            : Math.Ceiling(((insertionPoint is null ? window.ArrivalUtc
                : window.BurnUtc.AddHours(insertionPoint.HoursAfterBurn)) - CurrentDateUtc).TotalHours);
        var capturedOrbit = insertion is not null
            ? new OrbitalSlot(KnownBodies.Moon, (insertion.PeriapsisKm + insertion.ApoapsisKm) / 2,
                insertion.InclinationDeg, insertion.AscendingNodeDeg, insertion.PhaseDeg)
            : null;
        flight = new LunarFlightRecord(Guid.NewGuid(), launcherId, goal, outcome,
            GameTimeHours, parking, window, approach.TargetApproachAltitudeKm,
            outcome is LunarFlightOutcome.LaunchFailed or LunarFlightOutcome.NoTransfer
                ? null : actualApproach.CaptureOrbitAltitudeKm,
            actualApproach.InjectionDeltaVMps,
            actualApproach.CaptureDeltaVMps,
            injectionBurn is { Completed: true } ? injectionBurn.RemainingIdealDeltaVMps
                : available,
            ascent, capturedOrbit, insertion is not null)
        {
            InjectionBurn = injectionBurn is { Completed: true } ? injectionBurn : null,
            Insertion = insertion,
            TransferTelemetry = injectionBurn is not { Completed: true } ? null
                : insertionPoint is null ? actualApproach.Samples
                : actualApproach.Samples.TakeWhile(sample => sample.HoursAfterBurn <= insertionPoint.HoursAfterBurn).ToArray(),
        };
        earth.Launchers[earth.Launchers.IndexOf(launcher)] = launcher with { Launched = true };
        LunarFlights.Add(flight);
        AdvanceProduction(arrivalHours, key => Bodies[key].PartFactoryOperational);
        if (capturedOrbit is not null && Bodies.ContainsKey(KnownBodies.Moon)
            && MissionParts.Payload(launcher.PayloadPartId) is { Kind: PayloadKind.Satellite } payload)
            DeploySatellite(new SatelliteAsset(Guid.NewGuid(), payload.Name, capturedOrbit,
                GameTimeHours, 24 * 365, 0.9));
        reason = outcome switch
        {
            LunarFlightOutcome.Orbit => "Lunar orbit achieved.",
            LunarFlightOutcome.Flyby => "Lunar flyby recorded.",
            LunarFlightOutcome.NoCaptureFuel => "Lunar flyby: insufficient onboard fuel for orbit insertion.",
            LunarFlightOutcome.Impact => "Vehicle impacted the Moon.",
            LunarFlightOutcome.Miss => "Vehicle missed the Moon.",
            LunarFlightOutcome.NoTransfer => "Earth orbit reached, but transfer propellant was insufficient.",
            _ => "Launcher did not reach Earth parking orbit.",
        };
        return true;
    }

    public static LunarFlightOutcome ResolveLunarOutcome(LunarMissionGoal goal,
        bool earthOrbitAchieved, double availableDeltaVMps, TranslunarResult approach,
        double payloadCaptureDeltaVMps = 0)
    {
        ArgumentNullException.ThrowIfNull(approach);
        if (!earthOrbitAchieved) return LunarFlightOutcome.LaunchFailed;
        if (availableDeltaVMps < approach.InjectionDeltaVMps)
            return LunarFlightOutcome.NoTransfer;
        if (approach.LunarImpact) return LunarFlightOutcome.Impact;
        if (!approach.CloseApproach) return LunarFlightOutcome.Miss;
        return goal == LunarMissionGoal.Orbit
               && payloadCaptureDeltaVMps >= approach.CaptureDeltaVMps
            ? LunarFlightOutcome.Orbit : LunarFlightOutcome.Flyby;
    }

    public bool TryLaunchOrbital(string bodyKey, Guid launcherId, OrbitTarget target,
        double launchLatitudeDeg, double launchLongitudeDeg, double diameterM,
        bool operationalPad, bool overridePrediction, out MissionFlightRecord? flight,
        out string reason, string? contractId = null, ulong? targetAreaRegion = null)
    {
        flight = null;
        if (!Bodies.TryGetValue(bodyKey, out var body)
            || body.Launchers.FirstOrDefault(item => item.Id == launcherId) is not { } launcher
            || launcher.Launched || launcher.PayloadPartId is null)
        {
            reason = "Select a complete, unlaunched vehicle on this body.";
            return false;
        }
        if (!operationalPad)
        {
            reason = "An operational local launch pad is required.";
            return false;
        }
        if (target.BodyKey != bodyKey)
        {
            reason = "The target orbit belongs to another body.";
            return false;
        }
        if (contractId is not null && !Contracts.Any(contract => contract.Id == contractId
            && contract.DefId == ContractCatalogue.EarthOrbitContractId
            && contract.Status == ContractStatus.Active))
        {
            reason = "Select an active orbital flight contract or fly independently.";
            return false;
        }
        var targetNodeDeg = 0.0;
        if (targetAreaRegion is { } area)
        {
            var region = new H3Index(area);
            if (!region.IsValidCell || region.Resolution != Fingerprints[bodyKey].RegionResolution)
            {
                reason = "Target area must be a region on the selected body.";
                return false;
            }
            targetNodeDeg = OrbitGeometry.WrapDegrees(HexGrid.ToLatLon(region).Longitude);
        }
        VehicleManifest manifest;
        MissionBudget budget;
        try
        {
            manifest = VehicleAssembly.Manifest(launcher);
            budget = MissionPlanner.Evaluate(manifest, target, launchLatitudeDeg);
        }
        catch (ArgumentException ex)
        {
            reason = ex.Message;
            return false;
        }
        if (!budget.Feasible && !overridePrediction)
        {
            reason = string.Join(" ", budget.Blockers);
            return false;
        }
        GuidedFlightResult result;
        try
        {
            result = GuidedFlight.Simulate(manifest, target, launchLatitudeDeg,
                launchLongitudeDeg, diameterM);
        }
        catch (ArgumentException ex)
        {
            reason = ex.Message;
            return false;
        }
        flight = new MissionFlightRecord(Guid.NewGuid(), launcherId, bodyKey, target,
            GameTimeHours, result, contractId, targetAreaRegion);
        body.Launchers[body.Launchers.IndexOf(launcher)] = launcher with { Launched = true };
        Flights.Add(flight);
        AdvanceProduction(Math.Ceiling(result.DurationSeconds / 3600),
            key => Bodies[key].PartFactoryOperational);
        if (result.OrbitAchieved && MissionParts.Payload(launcher.PayloadPartId) is
            { Kind: PayloadKind.Satellite } payload)
        {
            var altitude = Math.Max(1, (result.FinalPeriapsisKm + result.FinalApoapsisKm) / 2);
            if (double.IsFinite(altitude))
                for (var index = 0; index < launcher.PayloadCount; index++)
                    DeploySatellite(new SatelliteAsset(Guid.NewGuid(), payload.Name,
                        new OrbitalSlot(bodyKey, altitude, target.InclinationDeg, targetNodeDeg,
                            OrbitGeometry.WrapDegrees(index * launcher.PhaseSeparationDeg)),
                        GameTimeHours, 24 * 365, 0.9, targetAreaRegion));
        }
        reason = result.OrbitAchieved ? "Orbit achieved." : "Flight ended below the target orbit.";
        return true;
    }
}

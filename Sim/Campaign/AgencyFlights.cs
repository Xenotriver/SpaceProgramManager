using H3;
using Sim.Hex;
using Sim.Mission;
using Sim.World;

namespace Sim.Campaign;

public sealed record MissionFlightRecord(Guid Id, Guid LauncherId, string BodyKey,
    OrbitTarget Target, double LaunchGameHour, GuidedFlightResult Result,
    string? ContractId = null, ulong? TargetAreaRegion = null)
{
    public EarthRecoveryResult? Recovery { get; init; }
    public Guid? ConstellationId { get; init; }
}

public sealed record ConstellationProgram(Guid Id, OrbitTarget Target, int SatelliteCount,
    double SeparationDeg, int DeployedCount = 0, double? FirstDeploymentHour = null,
    double? FirstOrbitalAltitudeKm = null);

public enum LunarMissionGoal { Flyby, Orbit, Landing }
public enum LunarFlightOutcome { LaunchFailed, NoTransfer, Miss, Impact, Flyby, Orbit, NoCaptureFuel, Landed, DescentAborted, CaptureGeometry }

public sealed record LunarSurfacePayload(Guid FlightId, ulong Hex, string PayloadPartId);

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
    public LunarLandingSite? LandingTarget { get; init; }
    public LunarDescentResult? Descent { get; init; }
    public LunarOrbitAim? OrbitAim { get; init; }
}

public sealed partial class AgencyCampaign
{
    internal Action<double>? FlightClock { get; set; }

    private void AdvanceFlightTime(double hours)
    {
        if (FlightClock is { } advance) advance(hours);
        else AdvanceProduction(hours, key => Bodies[key].PartFactoryOperational);
    }

    public IEnumerable<LunarSurfacePayload> LunarSurfacePayloads()
    {
        if (!Bodies.TryGetValue(KnownBodies.Earth, out var earth)) yield break;
        foreach (var flight in LunarFlights)
            if (flight.Outcome == LunarFlightOutcome.Landed && flight.LandingTarget is { } site
                && earth.Launchers.Find(item => item.Id == flight.LauncherId)?.PayloadPartId is { } payload)
                yield return new LunarSurfacePayload(flight.Id, site.Hex, payload);
    }

    public bool TryLaunchLunar(Guid launcherId, LunarMissionGoal goal, OrbitTarget parking,
        LunarWindow window, TranslunarResult approach, double launchLatitudeDeg,
        double launchLongitudeDeg, double diameterM, bool operationalPad,
        bool overridePrediction, out LunarFlightRecord? flight, out string reason,
        Func<DateTimeOffset, string?>? waitForWindow = null, LunarLandingSite? landingTarget = null,
        LunarOrbitAim? orbitAim = null, ulong hex = 0)
    {
        flight = null;
        if (!Bodies.TryGetValue(KnownBodies.Earth, out var earth)
            || !earth.VehicleAt(launcherId, hex) || earth.Launchers.FirstOrDefault(item => item.Id == launcherId) is not { } launcher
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
        if (orbitAim is not null && (goal != LunarMissionGoal.Orbit || !orbitAim.IsValid))
        {
            reason = "Select valid lunar orbit elements.";
            return false;
        }
        if ((goal == LunarMissionGoal.Landing) != (landingTarget is not null)
            || landingTarget is { } site && (!ValidLandingSite(site)
                || payloadPart.Kind is not (PayloadKind.Lander or PayloadKind.Rover)
                || payloadPart.DescentThrustN <= 0))
        {
            reason = "Select a lunar fine hex and a payload with a descent stage.";
            return false;
        }
        if (landingTarget is not null && !overridePrediction)
        {
            var sample = approach.Samples.MinBy(item => item.MoonDistanceKm);
            if (sample is null || LunarInsertion.Execute(sample, payloadPart) is not { } predictedInsertion)
            {
                reason = "The preview cannot establish a lunar orbit for descent.";
                return false;
            }
            var insertionUtc = window.BurnUtc.AddHours(sample.HoursAfterBurn);
            var predictedDescent = LunarDescent.Execute(sample, predictedInsertion, payloadPart,
                landingTarget, insertionUtc);
            if (predictedDescent.Outcome != LunarDescentOutcome.Landed)
            {
                reason = $"Descent prediction: {predictedDescent.Outcome}. Change the site or override the forecast.";
                return false;
            }
            var touchdownUtc = insertionUtc.AddHours(predictedDescent.CoastHours + predictedDescent.DurationSeconds / 3600);
            if (LunarDownlink(landingTarget.Hex, (touchdownUtc - EpochUtc).TotalHours) <= 0)
            {
                reason = "No downlink is predicted at touchdown. Choose a covered site or authorize autonomous descent with override.";
                return false;
            }
        }
        var predictedCapture = CaptureImpulse(approach, orbitAim);
        if (goal != LunarMissionGoal.Flyby && (payloadPart.CaptureMotor is null
            || !overridePrediction && payloadPart.LunarCaptureDeltaVCapacityMps < predictedCapture))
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
        LunarDescentResult? descent = null;
        if (goal != LunarMissionGoal.Flyby && outcome == LunarFlightOutcome.Flyby)
        {
            var closest = actualApproach.Samples.MinBy(sample => sample.MoonDistanceKm)!;
            insertion = LunarInsertion.Execute(closest, payloadPart, orbitAim);
            outcome = insertion is not null ? LunarFlightOutcome.Orbit
                : LunarInsertion.TargetVelocity(closest, orbitAim) is null ? LunarFlightOutcome.CaptureGeometry
                : LunarFlightOutcome.NoCaptureFuel;
            if (insertion is not null) insertionPoint = closest;
            if (insertion is not null && landingTarget is not null)
            {
                var insertionUtc = window.BurnUtc.AddHours(closest.HoursAfterBurn);
                descent = LunarDescent.Execute(closest, insertion, payloadPart, landingTarget, insertionUtc);
                outcome = descent.Outcome == LunarDescentOutcome.Landed
                    ? LunarFlightOutcome.Landed : LunarFlightOutcome.DescentAborted;
            }
        }
        if (waitForWindow?.Invoke(window.LaunchUtc) is { } interruption)
        {
            reason = interruption;
            return false;
        }
        var launchDelayHours = Math.Max(0, (window.LaunchUtc - CurrentDateUtc).TotalHours);
        AdvanceFlightTime(launchDelayHours);
        var arrivalHours = outcome is LunarFlightOutcome.LaunchFailed or LunarFlightOutcome.NoTransfer
            ? Math.Ceiling(ascent.DurationSeconds / 3600)
            : Math.Ceiling(((insertionPoint is null ? window.ArrivalUtc
                : window.BurnUtc.AddHours(insertionPoint.HoursAfterBurn
                    + (outcome == LunarFlightOutcome.Landed
                        ? descent!.CoastHours + descent.DurationSeconds / 3600 : 0)))
                - CurrentDateUtc).TotalHours);
        var capturedOrbit = insertion is not null && outcome != LunarFlightOutcome.Landed
            ? new OrbitalSlot(KnownBodies.Moon, (insertion.PeriapsisKm + insertion.ApoapsisKm) / 2,
                insertion.InclinationDeg, insertion.AscendingNodeDeg, insertion.PhaseDeg,
                (insertion.ApoapsisKm - insertion.PeriapsisKm)
                    / (insertion.ApoapsisKm + insertion.PeriapsisKm + 2 * LunarInsertion.RadiusKm))
            : null;
        flight = new LunarFlightRecord(Guid.NewGuid(), launcherId, goal, outcome,
            GameTimeHours, parking, window, approach.TargetApproachAltitudeKm,
            outcome is LunarFlightOutcome.LaunchFailed or LunarFlightOutcome.NoTransfer
                ? null : actualApproach.CaptureOrbitAltitudeKm,
            actualApproach.InjectionDeltaVMps,
            double.IsFinite(CaptureImpulse(actualApproach, orbitAim))
                ? CaptureImpulse(actualApproach, orbitAim) : actualApproach.CaptureDeltaVMps,
            injectionBurn is { Completed: true } ? injectionBurn.RemainingIdealDeltaVMps
                : available,
            ascent, capturedOrbit, insertion is not null)
        {
            InjectionBurn = injectionBurn is { Completed: true } ? injectionBurn : null,
            Insertion = insertion,
            LandingTarget = landingTarget,
            Descent = descent,
            OrbitAim = orbitAim,
            TransferTelemetry = injectionBurn is not { Completed: true } ? null
                : insertionPoint is null ? actualApproach.Samples
                : actualApproach.Samples.TakeWhile(sample => sample.HoursAfterBurn <= insertionPoint.HoursAfterBurn).ToArray(),
        };
        earth.RecordLaunch(launcherId);
        earth.Launchers[earth.Launchers.IndexOf(launcher)] = launcher with { Launched = true };
        LunarFlights.Add(flight);
        AdvanceFlightTime(arrivalHours);
        if (capturedOrbit is not null && Bodies.ContainsKey(KnownBodies.Moon)
            && MissionParts.Payload(launcher.PayloadPartId) is { Kind: PayloadKind.Satellite } payload)
            DeploySatellite(new SatelliteAsset(Guid.NewGuid(), payload.Name, capturedOrbit,
                GameTimeHours, 24 * 365, 0.9));
        reason = outcome switch
        {
            LunarFlightOutcome.Orbit => "Lunar orbit achieved.",
            LunarFlightOutcome.Flyby => "Lunar flyby recorded.",
            LunarFlightOutcome.NoCaptureFuel => "Lunar flyby: insufficient onboard fuel for orbit insertion.",
            LunarFlightOutcome.CaptureGeometry => "Lunar flyby: the reached perilune cannot enter the selected orbit.",
            LunarFlightOutcome.Landed => $"Payload landed at H3 {new H3Index(landingTarget!.Hex)}.",
            LunarFlightOutcome.DescentAborted => descent!.Outcome switch
            {
                LunarDescentOutcome.InsufficientFuel => "Descent aborted: insufficient fuel. Payload remains in orbit.",
                LunarDescentOutcome.InsufficientThrust => "Descent aborted: insufficient thrust. Payload remains in orbit.",
                _ => "Descent aborted: landing site outside the safe descent path. Payload remains in orbit.",
            },
            LunarFlightOutcome.Impact => "Vehicle impacted the Moon.",
            LunarFlightOutcome.Miss => "Vehicle missed the Moon.",
            LunarFlightOutcome.NoTransfer => "Earth orbit reached, but transfer propellant was insufficient.",
            _ => "Launcher did not reach Earth parking orbit.",
        };
        CreditFlightProgram(outcome switch
        {
            LunarFlightOutcome.Orbit => "mission:lunar-orbit",
            LunarFlightOutcome.Landed => "mission:lunar-landing",
            _ => null,
        }, flight.LaunchGameHour);
        return true;
    }

    internal bool ValidLandingSite(LunarLandingSite site)
        => Fingerprints.TryGetValue(KnownBodies.Moon, out var fingerprint)
            && new H3Index(site.Hex) is { IsValidCell: true } cell
            && cell.Resolution == fingerprint.FineResolution
            && double.IsFinite(site.ElevationM) && Math.Abs(site.ElevationM) <= short.MaxValue + 1;

    public double LunarDownlink(ulong hex, double gameHour)
    {
        var (lat, lon) = HexGrid.ToLatLon(new H3Index(hex));
        var earthLine = Math.Cos(lat * Math.PI / 180) * Math.Cos(lon * Math.PI / 180);
        return Math.Max(Math.Clamp(earthLine, 0, 1),
            OrbitGeometry.RelayCoverage(Satellites, KnownBodies.Moon, gameHour, lat, lon));
    }

    public static double CaptureImpulse(TranslunarResult approach, LunarOrbitAim? aim)
    {
        if (aim is null) return approach.CaptureDeltaVMps;
        var sample = approach.Samples.MinBy(item => item.MoonDistanceKm);
        return sample is not null && LunarInsertion.TargetVelocity(sample, aim) is { } velocity
            ? (velocity - sample.MoonRelativeVelocityKmPerSecond).Length * 1000 : double.PositiveInfinity;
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
        out string reason, string? contractId = null, ulong? targetAreaRegion = null,
        bool joinConstellation = false, ulong hex = 0)
    {
        flight = null;
        if (!Bodies.TryGetValue(bodyKey, out var body)
            || !body.VehicleAt(launcherId, hex) || body.Launchers.FirstOrDefault(item => item.Id == launcherId) is not { } launcher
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
        var program = joinConstellation ? body.Constellation : null;
        if (joinConstellation && (program is null || program.Target != target
            || MissionParts.Payload(launcher.PayloadPartId)?.Kind != PayloadKind.Satellite
            || program.DeployedCount + launcher.PayloadCount > program.SatelliteCount))
        {
            reason = "The constellation needs a matching orbit and enough free slots for this satellite cluster.";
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
                launchLongitudeDeg, diameterM, launchUtc: bodyKey == KnownBodies.Earth ? CurrentDateUtc : null);
        }
        catch (ArgumentException ex)
        {
            reason = ex.Message;
            return false;
        }
        var recovery = bodyKey == KnownBodies.Earth && result.OrbitAchieved
            && MissionParts.Payload(launcher.PayloadPartId) is { Kind: PayloadKind.RecoveryCapsule } capsule
            ? EarthRecovery.Execute(result, capsule, CurrentDateUtc) : null;
        flight = new MissionFlightRecord(Guid.NewGuid(), launcherId, bodyKey, target,
            GameTimeHours, result, contractId, targetAreaRegion)
        {
            Recovery = recovery,
            ConstellationId = program?.Id,
        };
        body.RecordLaunch(launcherId);
        body.Launchers[body.Launchers.IndexOf(launcher)] = launcher with { Launched = true };
        Flights.Add(flight);
        AdvanceFlightTime(Math.Ceiling(result.DurationSeconds / 3600 + (recovery?.Hours ?? 0)));
        if (result.OrbitAchieved && result.FinalApoapsisKm is { } achievedApoapsis
            && MissionParts.Payload(launcher.PayloadPartId) is
            { Kind: PayloadKind.Satellite } payload)
        {
            var altitude = Math.Max(1, (result.FinalPeriapsisKm + achievedApoapsis) / 2);
            if (double.IsFinite(altitude))
            {
                var compatible = program?.FirstOrbitalAltitudeKm is not { } firstAltitude
                    || Math.Abs(firstAltitude - altitude) <= Math.Max(30, firstAltitude * 0.02);
                var assigned = compatible ? program : null;
                var deploymentAltitude = assigned?.FirstOrbitalAltitudeKm ?? altitude;
                var phaseOffset = assigned?.FirstDeploymentHour is { } firstHour
                    ? 360 * (GameTimeHours - firstHour) / OrbitGeometry.PeriodHours(bodyKey, deploymentAltitude)
                    : 0;
                for (var index = 0; index < launcher.PayloadCount; index++)
                    DeploySatellite(new SatelliteAsset(Guid.NewGuid(), payload.Name,
                        new OrbitalSlot(bodyKey, deploymentAltitude, target.InclinationDeg,
                            assigned is null ? targetNodeDeg : 0,
                            OrbitGeometry.WrapDegrees(assigned is null ? index * launcher.PhaseSeparationDeg
                                : phaseOffset + (assigned.DeployedCount + index) * assigned.SeparationDeg)),
                        GameTimeHours, 24 * 365, 0.9, targetAreaRegion));
                if (assigned is not null)
                    body.Constellation = assigned with
                    {
                        DeployedCount = assigned.DeployedCount + launcher.PayloadCount,
                        FirstDeploymentHour = assigned.FirstDeploymentHour ?? GameTimeHours,
                        FirstOrbitalAltitudeKm = deploymentAltitude,
                    };
                if (bodyKey == KnownBodies.Earth)
                    CreditFlightProgram("mission:earth-relay-launch", flight.LaunchGameHour);
            }
        }
        reason = recovery?.Outcome switch
        {
            RecoveryOutcome.Recovered => "Earth capsule recovered.",
            RecoveryOutcome.NoDeorbitFuel => "Orbit achieved. Capsule lacks deorbit fuel.",
            RecoveryOutcome.EntryEnvelopeExceeded => "Orbit achieved. Capsule exceeded its entry limits.",
            _ => result.OrbitAchieved ? program is not null && body.Constellation == program
                ? "Orbit achieved outside constellation tolerance." : "Orbit achieved."
                : "Flight ended below the target orbit.",
        };
        return true;
    }

    private void CreditFlightProgram(string? counter, double launchHour)
    {
        if (counter is null) return;
        foreach (var contract in Contracts)
        {
            if (contract.Status != ContractStatus.Active || contract.AcceptedGameHour > launchHour
                || GameTimeHours > contract.DeadlineGameHour
                || !ContractCatalogue.TryGet(contract.DefId, out var definition)
                || definition is null || !definition.Targets.TryGetValue(counter, out var target))
                continue;
            contract.Progress[counter] = Math.Min(target, contract.Progress.GetValueOrDefault(counter) + 1);
            if (ContractCatalogue.CompletionFraction(contract, definition) >= 1)
                contract.Status = ContractStatus.Completed;
        }
    }
}

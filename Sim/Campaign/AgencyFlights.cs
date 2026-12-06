using H3;
using Sim.Hex;
using Sim.Mission;

namespace Sim.Campaign;

public sealed record MissionFlightRecord(Guid Id, Guid LauncherId, string BodyKey,
    OrbitTarget Target, double LaunchGameHour, GuidedFlightResult Result,
    string? ContractId = null, ulong? TargetAreaRegion = null);

public sealed partial class AgencyCampaign
{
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

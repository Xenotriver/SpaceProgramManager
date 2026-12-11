using Sim.Campaign;
using Sim.Mission;

namespace Sim.Tests;

public class MissionCompletionTests
{
    [Fact]
    public void OrbitProgramsDeploymentAndEngineeringProgressSurviveReload()
    {
        var fingerprints = new[] { "earth", "moon", "mars" }.ToDictionary(body => body,
            body => new BakeFingerprint(body, 6, 3, 41162, "fixture"));
        var agency = AgencyCampaign.Create(fingerprints);
        var relay = new CampaignContract
        {
            DefId = ContractCatalogue.RelayNetworkId, AcceptedGameHour = 0, DeadlineGameHour = 100,
        };
        agency.Contracts.Add(relay);
        var earthOrbit = new OrbitTarget("earth", 200, 200, 28.5);
        agency.Body("earth").Constellation = new ConstellationProgram(Guid.NewGuid(), earthOrbit, 4, 90);

        foreach (var body in new[] { "earth", "moon", "mars", "earth" })
        {
            Assert.True(agency.TryGrantTestLauncher(body, "quick-orbit", out var launcher, out var granted), granted);
            Assert.True(agency.TryLaunchOrbital(body, launcher!.Id,
                body == "earth" ? earthOrbit : new OrbitTarget(body, 200, 200, 0),
                body == "earth" ? 28.5 : 0, -80.6, 3.5, true, true,
                out var flight, out var reason, joinConstellation: body == "earth"), reason);
            Assert.True(flight!.Result.OrbitAchieved);
        }
        Assert.Equal(ContractStatus.Completed, relay.Status);
        Assert.Equal(2, agency.Body("earth").Constellation!.DeployedCount);
        var relays = agency.Satellites.Where(sat => sat.Slot.BodyKey == "earth").ToArray();
        Assert.Equal(2, relays.Length);
        var second = relays[1];
        var (lat, lon) = OrbitGeometry.SubSatellitePoint(second.Slot, 0);
        Assert.True(OrbitGeometry.RelayCoverage(relays, "earth", second.DeploymentGameHour, lat, lon) > 0);
        Assert.Equal(0, OrbitGeometry.RelayCoverage(relays, "earth", second.DeploymentGameHour + 24 * 366, lat, lon));

        agency.Body("earth").EngineInventory["rd107_1958"] = 1;
        var development = agency.DevelopmentUnits("rd108_1958");
        Assert.True(agency.TryQualifyEngine("earth", "rd107_1958", out var qualification), qualification);
        Assert.True(agency.DevelopmentUnits("rd108_1958") > development);
        var earth = agency.Body("earth");
        agency.Credits = Math.Max(agency.Credits, 50_000_000);
        earth.Stockpile["metals"] = 2_000;
        var stages = LunarLauncherTemplates.EarlyLuna;
        foreach (var group in stages.GroupBy(stage => stage.EnginePresetId))
            earth.EngineInventory[group.Key] = group.Sum(item => item.EngineCount);
        foreach (var group in stages.GroupBy(stage => stage.TankPartId!))
            Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Tank, group.Key,
                group.Sum(stage => stage.TankCount), true, out var order), order);
        Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Payload, "recovery_capsule", 1, true,
            out var payloadOrder), payloadOrder);
        agency.AdvanceProduction(24 * 11 + 48, _ => true);
        Assert.True(agency.TryAssembleLauncher("earth", "Recovery flight", stages,
            out var capsule, out var capsuleReason), capsuleReason);
        Assert.True(agency.TryIntegratePayload("earth", capsule!.Id, "recovery_capsule", out var integrated), integrated);
        Assert.True(agency.TryLaunchOrbital("earth", capsule!.Id, earthOrbit,
            28.5, -80.6, 3.5, true, true, out var recovery, out var flightReason), flightReason);
        Assert.Equal(RecoveryOutcome.Recovered, recovery!.Recovery?.Outcome);

        var directory = Path.Combine(Path.GetTempPath(), $"spm-mission-completion-{Guid.NewGuid():N}");
        try
        {
            var store = new AgencyCampaignStore(directory);
            store.Save(agency);
            var loaded = store.Load(fingerprints);
            Assert.Equal(agency.Body("earth").Constellation, loaded.Body("earth").Constellation);
            Assert.Equal(agency.DevelopmentUnits("rd108_1958"), loaded.DevelopmentUnits("rd108_1958"));
            Assert.Equal(recovery.Recovery, loaded.Flights[^1].Recovery);
            Assert.Equal(agency.Satellites, loaded.Satellites);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}

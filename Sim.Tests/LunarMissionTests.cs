using Sim.Campaign;
using Sim.Mission;
using Sim.Hardware;
using Sim.Hex;
using System.Text.Json.Nodes;
using Xunit;

namespace Sim.Tests;

public class LunarMissionTests
{
    [Fact]
    public void LunarLandingLaunchPersistsSurfacePayloadAndDescent()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
            ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        });
        var earth = agency.Body("earth");
        agency.Credits = 100_000_000;
        earth.Stockpile["metals"] = 2_000;
        var stages = LunarLauncherTemplates.OrbiterLuna;
        foreach (var group in stages.GroupBy(stage => stage.EnginePresetId))
            earth.EngineInventory[group.Key] = group.Sum(item => item.EngineCount);
        foreach (var group in stages.GroupBy(stage => stage.TankPartId!))
            Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Tank, group.Key,
                group.Sum(stage => stage.TankCount), true, out var order), order);
        Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Payload, "lunar_rover", 1,
            true, out var roverOrder), roverOrder);
        agency.AdvanceProduction(1849, _ => true);
        Assert.Empty(earth.PartOrders);
        Assert.True(agency.TryAssembleLauncher("earth", "Lunar delivery", stages, out var launcher, out var assembly),
            assembly);
        Assert.True(agency.TryIntegratePayload("earth", launcher!.Id, "lunar_rover", out var integration), integration);

        var contract = new CampaignContract
        {
            DefId = ContractCatalogue.LunarSurfaceId, AcceptedGameHour = 1849, DeadlineGameHour = 2500,
        };
        agency.Contracts.Add(contract);
        var (lat, lon) = HexGrid.ToLatLon(new H3.H3Index(591169675262427135));
        var parking = MissionProfiles.Target("earth", 0, lat);
        var window = MoonWindowFinder.Evaluate(parking, lat, lon, agency.CurrentDateUtc, 1.3497928385277778);
        var approach = TranslunarTrajectory.Solve(window, parking, lat, lon, 100);
        var site = new LunarLandingSite(605711434470391807, 125);
        Assert.True(agency.TryLaunchLunar(launcher!.Id, LunarMissionGoal.Landing, parking,
            window, approach, lat, lon, 3.5, true, true, out var flight, out var reason,
            landingTarget: site), reason);
        Assert.True(flight!.Outcome == LunarFlightOutcome.Landed,
            $"{reason} Approach: {flight.ActualApproachAltitudeKm:0} km. Descent: {flight.Descent?.Outcome}.");
        var surface = Assert.Single(agency.LunarSurfacePayloads());
        Assert.Equal(site.Hex, surface.Hex);
        Assert.Equal(ContractStatus.Completed, contract.Status);
        var directory = Path.Combine(Path.GetTempPath(), "spm-landing-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgencyCampaignStore(directory);
            store.Save(agency);
            var restored = store.Load(agency.Fingerprints);
            Assert.Equal(surface, Assert.Single(restored.LunarSurfacePayloads()));
            Assert.Equal(ContractStatus.Completed, Assert.Single(restored.Contracts).Status);
            var reloaded = Assert.Single(restored.LunarFlights);
            Assert.Equal(flight.Descent!.Samples, reloaded.Descent!.Samples);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void GuidedLunarDescentLandsAtSiteAndAbortsWithoutFuel()
    {
        var target = new LunarLandingSite((ulong)HexGrid.FromLatLon(0, 0, 6), 125);
        var vehicle = MissionParts.Payload("lunar_rover")!;
        var arrival = new TranslunarSample(72, 383_000, 1837.4, 2400,
            new Vector3d(1837.4, 0, 0), new Vector3d(0, 2.4, 0));
        var insertion = Assert.IsType<LunarInsertionResult>(LunarInsertion.Execute(arrival, vehicle));
        var descent = LunarDescent.Execute(arrival, insertion, vehicle, target, DateTimeOffset.UnixEpoch);
        Assert.Equal(LunarDescentOutcome.Landed, descent.Outcome);
        Assert.InRange(descent.RemainingPropellantKg, 0, insertion.RemainingPropellantKg - 1);
        Assert.InRange(descent.Samples[^1].HeightM, 0, 0.01);
        Assert.InRange(descent.Samples[^1].SpeedMps, 0, 0.01);
        var empty = LunarDescent.Execute(arrival, insertion with { RemainingPropellantKg = 0 },
            vehicle, target, DateTimeOffset.UnixEpoch);
        Assert.Equal(LunarDescentOutcome.InsufficientFuel, empty.Outcome);
        Assert.Empty(empty.Samples);
        var polar = target with { Hex = (ulong)HexGrid.FromLatLon(85, 0, 6) };
        Assert.Equal(LunarDescentOutcome.Unreachable,
            LunarDescent.Execute(arrival, insertion, vehicle, polar, DateTimeOffset.UnixEpoch).Outcome);
    }

    [Fact]
    public void TargetedInsertionAchievesSelectedApoapsisAndInclination()
    {
        var encounter = new TranslunarSample(72, 383_000, 1837.4, 2400,
            new Vector3d(1837.4, 0, 0), new Vector3d(0, 2.4, 0));
        var payload = MissionParts.Payload("lunar_rover")!;
        var orbit = Assert.IsType<LunarInsertionResult>(LunarInsertion.Execute(encounter, payload,
            new LunarOrbitAim(350, 25)));
        Assert.Equal(100, orbit.PeriapsisKm, 5);
        Assert.Equal(350, orbit.ApoapsisKm, 5);
        Assert.Equal(25, orbit.InclinationDeg, 5);
        Assert.Null(LunarInsertion.Execute(encounter, payload, new LunarOrbitAim(60, 25)));
    }

    [Fact]
    public void LunarInsertionUsesTheArrivingVelocityAndRespectsPayloadFuel()
    {
        var arrival = new TranslunarSample(72, 380_000, 1837.4, 2400,
            new Vector3d(1837.4, 0, 0), new Vector3d(0, 1.44, 1.92));
        var payload = MissionParts.Payload("lunar_orbiter")!;
        var orbit = Assert.IsType<LunarInsertionResult>(LunarInsertion.Execute(arrival, payload));
        Assert.Equal(100, orbit.PeriapsisKm, 6);
        Assert.Equal(100, orbit.ApoapsisKm, 6);
        Assert.Equal(53.130102, orbit.InclinationDeg, 5);
        Assert.Equal(payload.CaptureMotor!.PropellantKg,
            orbit.ConsumedPropellantKg + orbit.RemainingPropellantKg, 6);
        Assert.Null(LunarInsertion.Execute(arrival with
        {
            MoonRelativeVelocityKmPerSecond = new Vector3d(0, 3.5, 0),
        }, payload));
    }

    [Fact]
    public void ParallelBoostersContributeToLiftOffAndConsumeCorePropellant()
    {
        var parallel = new VehicleManifest(100,
        [new VehicleStage(100, 1_000, 300, 100_000, ParallelWithNext: true),
            new VehicleStage(100, 1_000, 300, 100_000)]);
        var serial = parallel with
        {
            Stages = parallel.Stages.Select(stage => stage with { ParallelWithNext = false }).ToArray()
        };
        var parking = new OrbitTarget("earth", 200, 200, 28.5);
        var parallelBudget = MissionPlanner.Evaluate(parallel, parking, 28.5);
        var serialBudget = MissionPlanner.Evaluate(serial, parking, 28.5);
        Assert.Equal(2 * serialBudget.VehicleLiftOffTwr,
            parallelBudget.VehicleLiftOffTwr, 10);
        Assert.True(parallelBudget.VehicleIdealMps < serialBudget.VehicleIdealMps);
    }

    [Fact]
    public void HistoricalEnginesMatchTheirMissionBenchmarks()
    {
        var booster = EngineEvaluator.Evaluate(EnginePresetCatalogue.Find("rd107_1958")!.Design);
        var core = EngineEvaluator.Evaluate(EnginePresetCatalogue.Find("rd108_1958")!.Design);
        var upper = EngineEvaluator.Evaluate(EnginePresetCatalogue.Find("rd0105_1958")!.Design);
        Assert.All(new[] { booster, core, upper }, engine => Assert.True(engine.CanRunTest));
        Assert.InRange(booster.VacuumThrustN / 1000, 900, 1_100);
        Assert.InRange(core.VacuumThrustN / 1000, 900, 1_050);
        Assert.InRange(upper.VacuumThrustN / 1000, 45, 55);
        Assert.InRange(upper.VacuumSpecificImpulseS, 305, 325);
        Assert.Equal("lunar_launchers", EnginePresetCatalogue.Find("rd107_1958")!.RequiredTech);
    }

    [Theory]
    [InlineData("survey_probe")]
    [InlineData("lunar_orbiter")]
    public void HistoricalLunaStyleLauncherReachesTransfer(string payloadId)
    {
        var launcher = new LauncherAsset(Guid.NewGuid(), "Luna-style", "earth",
            payloadId == "lunar_orbiter"
                ? LunarLauncherTemplates.OrbiterLuna : LunarLauncherTemplates.EarlyLuna,
            payloadId);
        var parking = new OrbitTarget("earth", 200, 200, 28.5);
        var manifest = VehicleAssembly.Manifest(launcher);
        var ascent = GuidedFlight.Simulate(manifest, parking, 28.5, -80.6, 3.5);
        Assert.True(ascent.OrbitAchieved);
        Assert.True(ascent.FinalPositionM.Length > 6_371_000);
        Assert.True(ascent.FinalVelocityMps.Length > 0);
        var budget = MissionPlanner.Evaluate(manifest, parking, 28.5);
        Assert.True(budget.Feasible,
            $"ideal={budget.VehicleIdealMps:0} launch={budget.LaunchToParkingMps:0} TWR={budget.VehicleLiftOffTwr:0.00}");
        var window = MoonWindowFinder.Recommend(parking, 28.5, -80.6,
            new DateTimeOffset(1946, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var approach = TranslunarTrajectory.Solve(window, parking, 28.5, -80.6);
        var available = VehicleAssembly.RemainingIdealDeltaV(manifest, ascent);
        Assert.True(budget.VehicleIdealMps >=
            budget.LaunchToParkingMps + budget.PlaneChangeMps + approach.InjectionDeltaVMps,
            $"ideal={budget.VehicleIdealMps:0} launch={budget.LaunchToParkingMps:0} TLI={approach.InjectionDeltaVMps:0}");
        var goal = payloadId == "lunar_orbiter" ? LunarMissionGoal.Orbit : LunarMissionGoal.Flyby;
        Assert.Equal(goal == LunarMissionGoal.Orbit
                ? LunarFlightOutcome.Orbit : LunarFlightOutcome.NoTransfer,
            AgencyCampaign.ResolveLunarOutcome(goal, true, available, approach,
                MissionParts.Payload(payloadId)!.LunarCaptureDeltaVCapacityMps));
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
            ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        });
        agency.Body("earth").Launchers.Add(launcher);
        Assert.True(agency.TryLaunchLunar(launcher.Id, goal, parking, window,
            approach, 28.5, -80.6, 3.5, true, false,
            out var flight, out var reason), reason);
        Assert.Equal(goal == LunarMissionGoal.Orbit
                ? LunarFlightOutcome.Orbit : LunarFlightOutcome.Flyby,
            flight!.Outcome);
        Assert.True(flight.Ascent.FinalPositionM.Length > 6_371_000);
        Assert.True(flight.Ascent.FinalVelocityMps.Length > 0);
        Assert.NotEqual(approach.InjectionDeltaVMps, flight.InjectionDeltaVMps);
        Assert.True(flight.InjectionDeltaVMps <= available);
        Assert.NotNull(flight.InjectionBurn);
        Assert.True(flight.InjectionBurn.Completed);
        Assert.True(flight.InjectionBurn.ConsumedPropellantKg > 0);
        Assert.True(flight.InjectionBurn.FinalMassKg < flight.Ascent.FinalMassKg);
        Assert.Equal(available - flight.InjectionDeltaVMps,
            flight.RemainingDeltaVMps, 6);
        if (goal == LunarMissionGoal.Orbit)
        {
            Assert.NotNull(flight.CapturedOrbit);
            Assert.True(flight.CaptureByPayload);
            Assert.NotNull(flight.Insertion);
            Assert.True(flight.Insertion.ConsumedPropellantKg > 0);
            Assert.True(flight.Insertion.RemainingPropellantKg > 0);
            Assert.Equal(flight.ActualApproachAltitudeKm!.Value, flight.Insertion.PeriapsisKm, 5);
            Assert.Equal(flight.Insertion.PeriapsisKm, flight.Insertion.ApoapsisKm, 5);
            Assert.Equal("moon", Assert.Single(agency.Satellites).Slot.BodyKey);
            var directory = Path.Combine(Path.GetTempPath(),
                "spm-lunar-orbit-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new AgencyCampaignStore(directory);
                store.Save(agency);
                var restored = store.Load(agency.Fingerprints);
                var savedFlight = Assert.Single(restored.LunarFlights);
                Assert.Equal(LunarFlightOutcome.Orbit, savedFlight.Outcome);
                Assert.Equal(flight.InjectionDeltaVMps, savedFlight.InjectionDeltaVMps);
                Assert.Equal(flight.Ascent.FinalPositionM, savedFlight.Ascent.FinalPositionM);
                Assert.Equal(flight.Ascent.FinalVelocityMps, savedFlight.Ascent.FinalVelocityMps);
                Assert.Equal(flight.InjectionBurn, savedFlight.InjectionBurn);
                Assert.Equal(flight.Insertion, savedFlight.Insertion);
                var original = File.ReadAllText(store.MetaPath);
                var corrupted = JsonNode.Parse(original)!;
                corrupted["state"]!["lunarFlights"]![0]!["injectionBurn"]!["consumedPropellantKg"] = -1;
                File.WriteAllText(store.MetaPath, corrupted.ToJsonString());
                Assert.Throws<InvalidDataException>(() => store.Load(agency.Fingerprints));
                var legacy = JsonNode.Parse(original)!;
                var legacyRecord = legacy["state"]!["lunarFlights"]![0]!.AsObject();
                legacyRecord.Remove("injectionBurn");
                legacyRecord.Remove("insertion");
                legacyRecord.Remove("transferTelemetry");
                File.WriteAllText(store.MetaPath, legacy.ToJsonString());
                var oldFlight = Assert.Single(store.Load(agency.Fingerprints).LunarFlights);
                Assert.Null(oldFlight.InjectionBurn);
                Assert.Null(oldFlight.Insertion);
                Assert.Null(oldFlight.TransferTelemetry);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void RemainingFuelAfterAscentLimitsTransferAndCapture()
    {
        var vehicle = new VehicleManifest(100,
        [new VehicleStage(100, 1_000, 300, 100_000),
            new VehicleStage(50, 500, 300, 20_000)]);
        var ascent = new GuidedFlightResult(true, true, 600, 200, 200, 200,
            [], [], 1, 500, 650);
        var available = VehicleAssembly.RemainingIdealDeltaV(vehicle, ascent);
        Assert.InRange(available, 4_300, 4_400);
        var burn = VehicleAssembly.Burn(vehicle, ascent, 3_000);
        Assert.True(burn.Completed);
        Assert.Equal(1, burn.FinalStageIndex);
        Assert.InRange(burn.ConsumedPropellantKg, 400, 450);
        Assert.Equal(available - 3_000, burn.RemainingIdealDeltaVMps, 6);
        var impossible = VehicleAssembly.Burn(vehicle, ascent, available + 1);
        Assert.False(impossible.Completed);
        Assert.Equal(0, impossible.ConsumedPropellantKg);
        var lowerStage = ascent with
        {
            FinalStageIndex = 0,
            FinalRemainingPropellantKg = 100,
            FinalMassKg = 850,
        };
        var stagedBurn = VehicleAssembly.Burn(vehicle, lowerStage, 1_000);
        Assert.True(stagedBurn.Completed);
        Assert.Equal(1, stagedBurn.FinalStageIndex);
        Assert.True(stagedBurn.ConsumedPropellantKg > 100);
        var sample = new TranslunarSample(72, 380_000, 1_837.4, 1_000,
            new Vector3d(1_837.4, 0, 0), new Vector3d(0, 1, 0));
        var approach = new TranslunarResult(true, 3_000, 0, 1_000, 800,
            72, 100, [sample]);
        Assert.Equal(LunarFlightOutcome.Flyby,
            AgencyCampaign.ResolveLunarOutcome(LunarMissionGoal.Flyby, true, available, approach));
        Assert.Equal(LunarFlightOutcome.Flyby,
            AgencyCampaign.ResolveLunarOutcome(LunarMissionGoal.Orbit, true, available, approach));
        Assert.Equal(LunarFlightOutcome.Flyby,
            AgencyCampaign.ResolveLunarOutcome(LunarMissionGoal.Orbit, true, 3_500, approach));
        Assert.Equal(LunarFlightOutcome.Orbit,
            AgencyCampaign.ResolveLunarOutcome(LunarMissionGoal.Orbit, true, 3_500,
                approach, payloadCaptureDeltaVMps: 1_200));
        Assert.Equal(LunarFlightOutcome.NoTransfer,
            AgencyCampaign.ResolveLunarOutcome(LunarMissionGoal.Flyby, true, 2_500, approach));
        Assert.Equal(LunarFlightOutcome.LaunchFailed,
            AgencyCampaign.ResolveLunarOutcome(LunarMissionGoal.Orbit, false, available, approach));
        var impact = approach with
        {
            Samples = [sample with { MoonDistanceKm = 1_700 }],
        };
        Assert.Equal(LunarFlightOutcome.Impact,
            AgencyCampaign.ResolveLunarOutcome(LunarMissionGoal.Flyby, true, available, impact));
    }

    [Fact]
    public void LunarLaunchConsumesOneVehicleAndPersistsTheResult()
    {
        var fingerprints = new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth-bake"),
            ["moon"] = new("moon", 6, 3, 41162, "moon-bake"),
        };
        var agency = AgencyCampaign.Create(fingerprints);
        var launcher = new LauncherAsset(Guid.NewGuid(), "Probe", "earth",
            [new VehicleStageAssembly("v2_a4_model39", 1, "medium_tank", 1, 200)],
            "survey_probe");
        agency.Body("earth").Launchers.Add(launcher);
        var parking = new OrbitTarget("earth", 200, 200, 28.5);
        var launchUtc = agency.CurrentDateUtc.AddHours(1);
        var launchGameHour = agency.GameTimeHours;
        var window = new LunarWindow(launchUtc, launchUtc, launchUtc.AddHours(72),
            72, 0, 0, 0);
        var approach = new TranslunarResult(true, 3_000, 0, 1_000, 800, 72,
            100, [new TranslunarSample(72, 380_000, 1_837.4, 1_000,
                new Vector3d(1_837.4, 0, 0), new Vector3d(0, 1, 0))]);
        Assert.False(agency.TryLaunchLunar(launcher.Id, LunarMissionGoal.Flyby,
            parking, window, approach, 28.5, -80.6, 1.8,
            true, true, out _, out var interrupted, waitForWindow: utc =>
            {
                Assert.Equal(launchUtc, utc);
                return "Campaign decision";
            }));
        Assert.Equal("Campaign decision", interrupted);
        Assert.False(agency.Body("earth").Launchers[0].Launched);
        Assert.Empty(agency.LunarFlights);
        Assert.True(agency.TryLaunchLunar(launcher.Id, LunarMissionGoal.Flyby,
            parking, window, approach, 28.5, -80.6, 1.8,
            true, true, out var flight, out var reason), reason);
        Assert.NotNull(flight);
        Assert.Equal(LunarFlightOutcome.LaunchFailed, flight.Outcome);
        Assert.Null(flight.InjectionBurn);
        Assert.Equal(launchGameHour + 1, flight.LaunchGameHour, 8);
        Assert.True(agency.Body("earth").Launchers[0].Launched);
        Assert.False(agency.TryLaunchLunar(launcher.Id, LunarMissionGoal.Flyby,
            parking, window, approach, 28.5, -80.6, 1.8,
            true, true, out _, out _));

        var directory = Path.Combine(Path.GetTempPath(), "spm-lunar-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgencyCampaignStore(directory);
            store.Save(agency);
            var restored = store.Load(fingerprints);
            Assert.Equal(flight.Outcome, Assert.Single(restored.LunarFlights).Outcome);
            Assert.True(restored.Body("earth").Launchers[0].Launched);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}

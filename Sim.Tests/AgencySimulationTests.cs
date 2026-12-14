using Sim.Campaign;
using Sim.Site;
using Sim.World;
using Xunit;
using Xunit.Abstractions;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class AgencySimulationTests(ITestOutputHelper output)
{
    [Fact]
    public void BackgroundAndObservedEconomiesMatchAcrossSwitches()
    {
        using var earth = new Fixture("earth");
        using var mars = new Fixture("mars");
        using var home = earth.Open();
        using var away = mars.Open();
        var region = (ulong)earth.Region;
        var tile = home.GetRegion(region);
        var plant = MakeDef("processor", throughput: new Dictionary<string, double>
            { ["feed"] = -2, ["product"] = 3 });

        (double, double, double, ulong) Run(bool switchViews)
        {
            var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            {
                ["earth"] = BakeFingerprint.From(home.Manifest),
                ["mars"] = BakeFingerprint.From(away.Manifest),
            });
            agency.RngState = agency.RngSeed = 42;
            agency.Body("earth").Stockpile["feed"] = 50;
            var state = earth.CreateCampaign(home, plant);
            var states = new Dictionary<string, CampaignState>
                { ["earth"] = state, ["mars"] = mars.CreateCampaign(away) };
            var simulation = new AgencySimulation(agency, states);
            state.Meta.ActiveRegionIndex = region;
            Assert.True(state.TryPlace(plant, tile, earth.CenterOrdinal, LocalGrid.Center).Success);
            Assert.Equal(SimulationTier.Observed, simulation.Tier("earth", region));
            Assert.Equal(SimulationTier.OnDemand, simulation.Tier("mars", region));
            simulation.Advance(1);
            if (switchViews) agency.ActiveBodyKey = "mars";
            Assert.Equal(switchViews ? SimulationTier.Background : SimulationTier.Observed,
                simulation.Tier("earth", region));
            simulation.Advance(8);
            agency.ActiveBodyKey = "earth";
            simulation.Advance(1);
            Assert.Equal(10, agency.GameTimeHours);
            Assert.All(states.Values, body => Assert.Equal(10, body.Meta.GameTimeHours));
            Assert.Empty(states["mars"].LoadedRegions);
            Assert.Empty(agency.Body("mars").Stockpile);
            var stock = agency.Body("earth").Stockpile;
            Assert.Equal(30, stock["feed"]);
            Assert.Equal(30, stock["product"]);
            return (stock["feed"], stock["product"], agency.Credits, agency.RngState);
        }

        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void ScheduledActionsAndRemoteEventsSurviveReloadAndExecuteOnce()
    {
        using var earth = new Fixture("earth");
        using var moon = new Fixture("moon");
        using var home = earth.Open();
        using var remote = moon.Open();
        var region = (ulong)moon.Region;
        var tile = remote.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = BakeFingerprint.From(home.Manifest),
            ["moon"] = BakeFingerprint.From(remote.Manifest),
        });
        agency.RngState = agency.RngSeed = 42;
        var plant = MakeDef("plant", throughput: new Dictionary<string, double> { ["ore"] = 1 });
        var state = moon.CreateCampaign(remote, plant);
        var states = new Dictionary<string, CampaignState>
            { ["earth"] = earth.CreateCampaign(home), ["moon"] = state };
        var simulation = new AgencySimulation(agency, states);
        Assert.True(state.TryPlace(plant, tile, moon.CenterOrdinal, LocalGrid.Center).Success);
        agency.CaptureFromBodyMeta("moon", state.Meta);
        agency.ActiveBodyKey = "earth";
        var id = state.Buildings(region).Single().Id;
        agency.ScheduledPauses.Add(new ScheduledPause(2, "moon", region, id, true));
        state.Meta.Rovers.Add(new RoverState
        {
            DefId = "rover_mk1", LocationRegion = region, LocationHex = (ulong)tile.Cells[0],
            Status = RoverStatus.Enroute, ArrivalGameHour = 3, DepartureGameHour = 0,
            DestinationRegion = region, DestinationHex = (ulong)tile.Cells[moon.CenterOrdinal],
        });
        simulation.Advance(1);
        var root = new AgencyCampaignStore(Path.Combine(earth.Root, "slot"));
        var store = new CampaignStore(Path.Combine(root.SlotDirectory, "bodies",
            agency.GenerationId.ToString("N"), "moon"));
        store.SaveRegion(region, state.Buildings(region));
        store.SaveMeta(state.Meta, agency.Fingerprints["moon"]);
        root.Save(agency);
        var restored = root.Load(agency.Fingerprints);
        var loaded = moon.CreateCampaign(remote, plant);
        loaded.RestoreMeta(store.LoadMeta(restored.Fingerprints["moon"]));
        loaded.InstallRegion(store.LoadRegion(region), tile);
        states["moon"] = loaded;
        var resumed = new AgencySimulation(restored, states);
        var messages = new List<(string Body, string Text)>();
        resumed.Notified += (body, text) => messages.Add((body, text));
        resumed.Advance(0);
        Assert.Single(restored.ScheduledPauses);
        resumed.Advance(23);
        Assert.Empty(restored.ScheduledPauses);
        Assert.Equal(2, restored.Body("moon").Stockpile["ore"]);
        Assert.True(loaded.Buildings(region).Single().Paused);
        Assert.Equal(RoverStatus.Docked, loaded.Meta.Rovers.Single().Status);
        Assert.Single(messages, m => m.Body == "moon" && m.Text.Contains("arrived"));
        Assert.Single(messages, m => m.Body == "moon" && m.Text.Contains("paused"));
        Assert.Contains(messages, m => m.Body == "moon" && m.Text.Contains("decision"));
        var decision = Assert.Single(states["earth"].Meta.PendingEvents);
        Assert.Equal("moon", decision.BodyKey);
        root.Save(restored);
        Assert.Equal("moon", root.Load(agency.Fingerprints).PendingEvents.Single().BodyKey);
        Assert.True(resumed.ResolveEvent(decision.Id, decision.Choices.First()).Success);
        Assert.False(resumed.ResolveEvent(decision.Id, decision.Choices.First()).Success);
        Assert.Single(restored.EventLog);
        Assert.Equal("earth", restored.ActiveBodyKey);
        Assert.Equal(24, restored.GameTimeHours);

        Assert.Equal(24, loaded.Meta.GameTimeHours);
    }

    [Fact]
    public void BackgroundManagerAndPrepaidPartsFollowFactoryAvailability()
    {
        using var earth = new Fixture("earth");
        using var mars = new Fixture("mars");
        using var home = earth.Open();
        using var away = mars.Open();
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = BakeFingerprint.From(home.Manifest),
            ["mars"] = BakeFingerprint.From(away.Manifest),
        });
        agency.RngState = agency.RngSeed = 42;
        var factory = MakeDef(EngineFactoryState.BuildingId);
        var state = earth.CreateCampaign(home, factory);
        var simulation = new AgencySimulation(agency, new Dictionary<string, CampaignState>
        {
            ["earth"] = state, ["mars"] = mars.CreateCampaign(away),
        });
        var region = (ulong)earth.Region;
        var tile = home.GetRegion(region);
        Assert.True(state.TryPlace(factory, tile, earth.CenterOrdinal, LocalGrid.Center).Success);
        var id = state.Buildings(region).Single().Id;
        const string preset = ContractCatalogue.Xlr11PresetId;
        Assert.True(state.TryInstallEngineTooling(region, id, preset, out _));
        agency.CaptureFromBodyMeta("earth", state.Meta);
        agency.Body("earth").Manager = new ProductionManager(region, id, preset);
        Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Tank, "small_tank", 1, true, out _));
        agency.ScheduledPauses.Add(new ScheduledPause(1, "earth", region, id, true));
        agency.ScheduledPauses.Add(new ScheduledPause(3, "earth", region, id, false));
        agency.ActiveBodyKey = "mars";
        simulation.Advance(3);
        Assert.Equal(2, state.Factory(id)!.Queue.Count);
        Assert.Equal(23, agency.Body("earth").PartOrders.Single().RemainingHours);
        simulation.Advance(23);
        Assert.Equal(1, agency.Body("earth").TankInventory["small_tank"]);
        Assert.Empty(agency.Body("mars").TankInventory);
        Assert.Empty(agency.Body("earth").PartOrders);
        agency.Body("earth").Manager = null;
        var design = Sim.Hardware.EnginePresetCatalogue.Find(preset)!;
        simulation.Advance(design.Hours * 2);
        Assert.Equal(2, state.Factory(id)!.CompletedWithTooling);
        Assert.Empty(state.Factory(id)!.Queue);
        Assert.Equal(2, state.EngineInventory[preset]);
    }

    [Fact]
    public void ThreeDevelopedBodiesShareOneClockOverTenThousandSteps()
    {
        using var earth = new Fixture("earth");
        using var moon = new Fixture("moon");
        using var mars = new Fixture("mars");
        using var first = earth.Open();
        using var second = moon.Open();
        using var third = mars.Open();
        var bodies = new[] { (earth, first), (moon, second), (mars, third) };
        var agency = AgencyCampaign.Create(bodies.ToDictionary(x => x.Item2.BodyKey,
            x => BakeFingerprint.From(x.Item2.Manifest)));
        agency.RngState = agency.RngSeed = 42;
        var plant = MakeDef("plant", throughput: new Dictionary<string, double> { ["ore"] = 1 });
        var states = bodies.ToDictionary(x => x.Item2.BodyKey,
            x => x.Item1.CreateCampaign(x.Item2, plant));
        var simulation = new AgencySimulation(agency, states);
        foreach (var (fixture, world) in bodies)
        {
            var state = states[world.BodyKey];
            var tile = world.GetRegion((ulong)fixture.Region);
            Assert.True(state.TryPlace(plant, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
            state.Meta.ActiveRegionIndex = (ulong)fixture.Region;
            agency.CaptureFromBodyMeta(world.BodyKey, state.Meta);
        }
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var report = simulation.Advance(2500);
        timer.Stop();
        Assert.Equal(10000, report.Steps);
        Assert.Equal(2500, agency.GameTimeHours);
        Assert.All(states.Values, s => Assert.Equal(2500, s.Meta.GameTimeHours));
        Assert.All(agency.Bodies.Values, b => Assert.True(b.Stockpile["ore"] > 0));
        Assert.Single(agency.PendingEvents);
        output.WriteLine($"10,000 shared steps in {timer.Elapsed.TotalMilliseconds:F2} ms");
    }
}

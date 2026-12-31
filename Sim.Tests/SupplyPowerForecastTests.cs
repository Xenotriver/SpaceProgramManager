using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyPowerForecastTests
{
    [Theory]
    [InlineData(1800, true)]
    [InlineData(100.5, false)]
    public void FullLunarNightPredictsSheddingByPriorityAndPreservesHistory(double reserve, bool sufficient)
    {
        using var fixture = new Fixture("moon");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var hex = (ulong)fixture.Cells[fixture.CenterOrdinal];
        var bake = BakeFingerprint.From(world.Manifest);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["moon"] = bake });
        // Hold the installed loads constant through sunset and the following dawn.
        agency.RngState = agency.RngSeed = (ulong)Enumerable.Range(1, 10000).First(seed =>
            Enumerable.Range(1, 24).All(day => EnvironmentalCatalogue.ForDay("moon", (ulong)seed, day, out _) == null));
        agency.GameTimeHours = 708.734 * .24;
        var body = agency.Body("moon");
        body.Depot.Hex = hex;
        var grid = body.Grid;
        grid.Batteries[hex] = new Battery { MaxKw = 10, CapacityKwh = 2000, EnergyKwh = reserve, Efficiency = 1 };
        var solar = MakeDef("solar_array_small", powerKw: -20);
        var life = MakeDef("life", powerKw: 2) with { Category = BuildingCategory.LifeSupport };
        var science = MakeDef("science", powerKw: 2);
        var state = new CampaignState(world, new BuildingRegistry(new[] { solar, life, science })) { Reliability = new(0) };
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["moon"] = state });
        foreach (var (def, cell) in new[] { solar, life, science }.Zip(LocalGrid.Cells))
            Assert.True(state.TryPlace(def, tile, fixture.CenterOrdinal, cell).Success);
        var buildings = state.Buildings(region);
        Assert.False(state.SolarAt(buildings[0])!.Value.Night);
        var forecast = Assert.IsType<PowerForecast>(state.ForecastPower(hex));
        Assert.True(forecast.SolarReturns);
        Assert.InRange(forecast.EndHour - forecast.StartHour, 340, 380);
        Assert.Equal(reserve, grid.Batteries[hex].EnergyKwh);
        Assert.Empty(grid.History);
        Assert.Equal(agency.GameTimeHours, forecast.StartHour);
        double? firstLife = null, firstScience = null;
        while (agency.GameTimeHours < forecast.EndHour - 1e-8)
        {
            sim.Advance(.25);
            if (buildings[1].StatusReason == "Local power deficit") firstLife ??= agency.GameTimeHours;
            if (buildings[2].StatusReason == "Local power deficit") firstScience ??= agency.GameTimeHours;
        }
        Assert.Equal(sufficient, firstLife == null);
        Assert.Equal(sufficient, firstScience == null);
        if (!sufficient) Assert.True(firstScience <= firstLife);
        Assert.Equal(firstLife, forecast.Priorities[0].FirstShortageHour);
        Assert.Equal(firstScience, forecast.Priorities[4].FirstShortageHour);
        Assert.Equal(forecast.FinalKwh, grid.Batteries[hex].EnergyKwh, 7);
        Assert.True(grid.History.Count >= 340);
        Assert.Equal(forecast.RequestedKwh, grid.History.Sum(s => s.RequestedKwh), 7);
        Assert.Equal(forecast.UnservedKwh, grid.History.Sum(s => s.RequestedKwh - s.ServedKwh), 7);
        var root = new AgencyCampaignStore(Path.Combine(fixture.Root, "agency"));
        root.Save(agency);
        var restored = root.Load(agency.Fingerprints);
        var history = restored.Body("moon").Grid.History;
        Assert.Equal(grid.History.ToArray(), history.ToArray());
        history[0] = history[0] with { ServedKwh = 1000 };
        Assert.Throws<InvalidDataException>(() => root.Save(restored));
        Assert.Equal(grid.History[0], root.Load(agency.Fingerprints).Body("moon").Grid.History[0]);
    }

    [Fact]
    public void UpgradeOutageAndNewRatingMatchTheLiveGridWithoutFinishingWorkEarly()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var source = (ulong)fixture.Cells[fixture.CenterOrdinal];
        int neighbor = fixture.NeighborOrdinals.First();
        var target = (ulong)fixture.Cells[neighbor];
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        body.Depot.Hex = source;
        body.Outposts[target] = new Inventory { Hex = target };
        var generator = MakeDef("generator", powerKw: -100);
        var load = MakeDef("load", powerKw: 60);
        var state = new CampaignState(world, new BuildingRegistry(new[] { generator, load })) { Reliability = new(0) };
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(generator, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(state.TryPlace(load, tile, neighbor, LocalGrid.Center).Success);
        Assert.True(body.Grid.Connect(source, target));
        var line = Assert.Single(body.Grid.Links);
        Assert.True(agency.StartLineWork("earth", line, LineWork.Upgrade));
        var forecast = Assert.IsType<PowerForecast>(state.ForecastPower(target));
        Assert.False(forecast.SolarReturns);
        Assert.Equal(24, forecast.EndHour);
        Assert.Equal(6 * 60, forecast.UnservedKwh);
        Assert.Equal(.25, forecast.Priorities[4].FirstShortageHour);
        Assert.Equal(6, line.RemainingHours);
        sim.Advance(6);
        Assert.All(body.Grid.History, h => Assert.Equal(0, h.ServedKwh));
        sim.Advance(.25);
        Assert.Equal(60 / .98, line.FlowKw, 7);
        Assert.Equal(15, body.Grid.History[^1].ServedKwh);
        Assert.Equal(15 / .98 - 15, body.Grid.History[^1].LineLossKwh, 7);
    }

    [Fact]
    public void PartialHoursIntegrateFlowsAndConversionLossesAndHistoryIsBounded()
    {
        using var s = new SupplyRoutingTests.District();
        var grid = new PowerGrid();
        Assert.True(grid.Connect(s.Home, s.A, 8, .25));
        grid.Batteries[s.Home] = new Battery { MaxKw = 5, CapacityKwh = 10, EnergyKwh = 10, Efficiency = .8 };
        grid.Begin(.25, new Dictionary<ulong, double> { [s.Home] = 4 });
        Assert.True(grid.Supply(s.A, 6));
        Assert.False(grid.Supply(s.A, 1));
        grid.Finish(.25);
        var sample = Assert.Single(grid.History);
        Assert.Equal(new PowerSample(0, .25, 1, 1.75, 1.5, 2, .5, .25, 8.75), sample);
        Assert.Equal(6, sample.ServedKw);
        grid.Begin(.75, new Dictionary<ulong, double> { [s.Home] = 5 });
        grid.Finish(1);
        sample = Assert.Single(grid.History);
        Assert.Equal(10, sample.StoredKwh);
        Assert.Equal(.5625, sample.BatteryLossKwh);
        Assert.Equal(4.75, sample.GenerationKw);
        for (int i = 1; i <= PowerGrid.HistoryLimit; i++)
        {
            grid.Begin(1, new Dictionary<ulong, double>());
            grid.Finish(i + 1);
        }
        Assert.Equal(PowerGrid.HistoryLimit, grid.History.Count);
        Assert.Equal(1, grid.History[0].Start);
    }
}

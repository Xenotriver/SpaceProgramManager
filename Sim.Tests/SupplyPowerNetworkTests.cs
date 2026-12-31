using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyPowerNetworkTests
{
    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 5)]
    public void MapTracesRejectedAndServedLoadsAndRebuildsAfterBackgroundRepair(bool reverse, double capacity)
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var source = (ulong)fixture.Cells[fixture.CenterOrdinal];
        int neighbor = fixture.NeighborOrdinals.First();
        var target = (ulong)fixture.Cells[neighbor];
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        body.Depot.Hex = source;
        body.Outposts[target] = new Inventory { Hex = target };
        var generator = MakeDef("generator", powerKw: -30);
        var life = MakeDef("life", powerKw: 4) with { Category = BuildingCategory.LifeSupport };
        var mill = MakeDef("mill", powerKw: 6);
        var state = new CampaignState(world, new BuildingRegistry(new[] { generator, life, mill })) { Reliability = new(0) };
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(generator, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(state.TryPlace(life, tile, neighbor, LocalGrid.Cells[0]).Success);
        Assert.True(state.TryPlace(mill, tile, neighbor, LocalGrid.Cells[1]).Success);
        Assert.True(body.Grid.Connect(reverse ? target : source, reverse ? source : target, capacity, .2));
        state.Meta.ActiveRegionIndex = null;
        Assert.Equal(SimulationTier.Background, sim.Tier("earth", region));
        var grid = body.Grid;
        var line = Assert.Single(grid.Links);
        var map = state.InspectPower();
        Assert.Equal(30, map.GenerationKw);
        Assert.Equal(10, map.DemandKw);
        Assert.Equal(4, map.ServedKw);
        Assert.Equal(1, map.LossKw);
        var route = Assert.Single(map.Routes);
        Assert.True(route.Overloaded);
        Assert.Equal(reverse ? 0 : 5, route.ForwardKw);
        Assert.Equal(reverse ? 5 : 0, route.ReverseKw);
        Assert.Equal("mill", Assert.Single(route.Blocked).Name);
        Assert.Equal("life", Assert.Single(route.Served).Name);
        Assert.Equal(0, line.FlowKw);
        Assert.Empty(grid.History);
        sim.Advance(.25);
        Assert.Equal(route.FlowKw, line.FlowKw);
        Assert.True(line.Trip(LineFault.Impact));
        map = state.InspectPower();
        Assert.Equal(0, map.ServedKw);
        Assert.True(map.Sites[target].Isolated);
        Assert.False(map.Sites[source].Isolated);
        Assert.False(Assert.Single(map.Routes).Online);
        if (reverse) return;
        Assert.True(agency.StartLineWork("earth", line, LineWork.Repair));
        sim.Advance(1.75);
        Assert.Equal(0, state.InspectPower().ServedKw);
        sim.Advance(.25);
        map = state.InspectPower();
        Assert.False(map.Sites[target].Isolated);
        Assert.Equal(4, map.ServedKw);
        double before = grid.History.Sum(h => h.ServedKwh);
        sim.Advance(.25);
        Assert.Equal(map.ServedKw * .25, grid.History.Sum(h => h.ServedKwh) - before, 7);
    }

    [Fact]
    public void MapKeepsAnUnservedOverloadVisibleAndReactsToPrioritySwitchesWithoutSpendingEnergy()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var home = (ulong)fixture.Cells[fixture.CenterOrdinal];
        var neighbor = fixture.NeighborOrdinals.First();
        var site = (ulong)fixture.Cells[neighbor];
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        body.Depot.Hex = home;
        var grid = body.Grid;
        grid.Batteries[home] = new Battery { CapacityKwh = 100, EnergyKwh = 75, MaxKw = 100 };
        var load = MakeDef("load", powerKw: 10);
        var state = fixture.CreateCampaign(world, load);
        _ = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(load, tile, neighbor, LocalGrid.Center).Success);
        Assert.True(grid.Connect(home, site, 8, .1));
        var route = Assert.Single(state.InspectPower().Routes);
        Assert.Equal(0, route.FlowKw);
        Assert.True(route.Overloaded);
        grid.Priorities[Assert.Single(route.Blocked).Id] = 1;
        Assert.Equal(1, Assert.Single(state.InspectPower().Sites[site].Installations).Priority);
        grid.Links.Single().Offline = true;
        Assert.True(state.InspectPower().Sites[site].Isolated);
        Assert.Equal(75, grid.Batteries[home].EnergyKwh);
        Assert.Empty(grid.History);
    }
}

using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyCalibrationTests
{
    [Fact]
    public void FoundingDepotCompletesFirstProductionWithOnePaidRailDelivery()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("earth"));
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.FoundDepot(tile, fixture.CenterOrdinal));
        var hex = body.Depot.Hex;
        Assert.True(agency.Purchase(hex, Terminal.Rail, "metals", 50));
        var factory = state.Registry.All[EngineFactoryState.BuildingId];
        var placement = state.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center);
        Assert.True(placement.Success, placement.Error);
        sim.Advance(24.25);
        Assert.Empty(agency.Shipments);
        Assert.Empty(body.Depot.Holds);
        var plant = Assert.Single(state.Buildings(region)).Id;
        const string design = ContractCatalogue.Xlr11PresetId;
        Assert.True(state.TryInstallEngineTooling(region, plant, design, out var error), error);
        Assert.True(state.TryQueueEngine(region, plant, design, out error), error);
        sim.Advance(12);
        Assert.Equal(1, body.Counts(EquipmentKind.Engine, hex)[design]);
        Assert.Equal(262, body.Depot.Available("metals"));
        Assert.Equal(262, body.Ledger.Balances["metals"].Expected);
        Assert.Equal(9_499_050, agency.Credits);
        Assert.Empty(body.Depot.Holds);
    }

    [Fact]
    public void EmergencyAirAndBulkRailAndPortHaveDifferentCostAndCapacityTradeoffs()
    {
        var root = TestBakes.Find("earth");
        if (root == null) return;
        using var world = BodyWorld.Open("earth", root);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("earth"));
        if (world.RiverData is { } rivers) state.EnableHydrology(rivers.Id);
        _ = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var hex = SettlementDirectory.ForResolution(world.FineResolution).Cities
            .Where(c => Enum.GetValues<Terminal>().All(c.Services.Contains)).Select(state.SettlementSite)
            .First(id => id is { } h && state.TerminalSite(h).Waterfront)!.Value;
        var body = agency.Body("earth");
        body.Depot.Hex = hex;
        Assert.True(agency.Purchase(hex, Terminal.Air, "electronics", 10));
        Assert.True(agency.Purchase(hex, Terminal.Rail, "metals", 8000));
        Assert.True(agency.Purchase(hex, Terminal.Port, "metals", 30000));
        Assert.Equal([450d, 136100, 390100], agency.Shipments.Select(s => s.Cost));
        Assert.Equal([6d, 24, 168], agency.Shipments.Select(s => s.Arrival));
        Assert.False(agency.Purchase(hex, Terminal.Port, "metals", 10000));
        Assert.False(agency.QuotePurchase(hex, Terminal.Air, "metals", 501).Allowed);
        Assert.False(AgencyCampaign.Limits(Terminal.Rail).Fits(Resources.Catalogue["food"], 6001));
        Assert.False(AgencyCampaign.Limits(Terminal.Port).Fits(Resources.Catalogue["food"], 40001));

        agency.GameTimeHours = 6.25;
        agency.AdvanceSupply();
        Assert.Equal(60, body.Depot.Available("electronics"));
        Assert.Equal(250, body.Depot.Available("metals"));
        agency.GameTimeHours = 32;
        agency.AdvanceSupply();
        Assert.Equal(8250, body.Depot.Available("metals"));
        agency.GameTimeHours = 202;
        agency.AdvanceSupply();
        Assert.Empty(body.Depot.Holds);
        Assert.Equal(38250, body.Depot.Available("metals"));
        Assert.Equal(38250, body.Ledger.Balances["metals"].Expected);
        Assert.True(agency.UpgradeTerminal(hex, Terminal.Rail));
        var fast = agency.QuotePurchase(hex, Terminal.Rail, "metals", 100);
        Assert.Equal(1350, fast.Price);
        Assert.Equal(204, fast.Arrival);
        agency.GameTimeHours += 720;
        Assert.Equal(1800, agency.QuotePurchase(hex, Terminal.Rail, "metals", 100).Price);
        var before = agency.Credits;
        Assert.True(agency.ServiceTerminal(hex, Terminal.Rail));
        Assert.Equal(before - 5000, agency.Credits);
        Assert.Equal(1350, agency.QuotePurchase(hex, Terminal.Rail, "metals", 100).Price);
    }
}

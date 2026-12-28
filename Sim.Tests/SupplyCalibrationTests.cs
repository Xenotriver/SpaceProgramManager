using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyCalibrationTests
{
    private static AgencyCampaign Warsaw()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = new("earth", 6, 3, 41162, "earth") });
        agency.Body("earth").Depot.Hex = SettlementDirectory.ForResolution(6).Find("Warsaw")!.Hex;
        return agency;
    }

    [Theory]
    [InlineData(Terminal.Air, 6, 500, 1500, 25)]
    [InlineData(Terminal.Rail, 24, 8000, 12000, 7)]
    [InlineData(Terminal.Port, 168, 50000, 80000, 3)]
    public void UpgradesScaleBothLimitsAndHandling(Terminal mode, double hours, double kg, double litres, double rate)
    {
        for (int level = 0; level <= 3; level++)
        {
            var n = level + 1;
            var cap = AgencyCampaign.Limits(mode, level);
            Assert.Equal(hours / n, cap.Hours);
            Assert.Equal(kg * n, cap.Kg);
            Assert.Equal(litres * n, cap.Litres);
            Assert.Equal(rate / n, cap.Rate);
            Assert.Equal(hours / (3 * n), cap.Kg / cap.KgPerHour, 8);
            Assert.Equal(hours / (3 * n), cap.Litres / cap.LitresPerHour, 8);
        }
    }

    [Fact]
    public void AirGetsEmergencyPartsBeforeRailAndDoesNotBlockTheRailLane()
    {
        var a = Warsaw();
        var depot = a.Body("earth").Depot;
        var hex = depot.Hex;
        var air = a.QuotePurchase(hex, Terminal.Air, "spare_parts", 5);
        var rail = a.QuotePurchase(hex, Terminal.Rail, "spare_parts", 5);
        Assert.Equal((275d, 6d), (air.Price, air.Arrival));
        Assert.Equal((185d, 24d), (rail.Price, rail.Arrival));
        Assert.Equal(500, air.BatchLimit);
        Assert.Equal(1, a.QuotePurchase(hex, Terminal.Air, "module", 2).BatchLimit);
        Assert.False(a.Purchase(hex, Terminal.Air, "module", 2)); // 500 kg fits, 1,600 L does not.
        Assert.False(a.Purchase(hex, Terminal.Air, "metals", 501));
        Assert.True(a.Purchase(hex, Terminal.Air, "spare_parts", 5));
        Assert.True(a.Purchase(hex, Terminal.Rail, "metals", 8000));
        Assert.Equal(136100, a.Shipments[1].Cost);
        a.GameTimeHours = 6.25;
        a.AdvanceSupply();
        Assert.Equal(5, depot.Available("spare_parts"));
        Assert.Equal(1600, depot.Reserved);
        a.GameTimeHours = 32;
        a.AdvanceSupply();
        Assert.Equal(8250, depot.Available("metals"));
        Assert.Empty(depot.Holds);
    }

    [Fact]
    public void QuotesUseOneCompatibleReceiverAndAccountForHoldsDamageAndRenewal()
    {
        var a = Warsaw();
        var body = a.Body("earth");
        var depot = body.Depot;
        var hex = depot.Hex;
        Assert.Equal(612.5, depot.Occupied);
        Assert.True(a.UpgradeTerminal(hex, Terminal.Rail));
        Assert.Equal(9_750_000, a.Credits);
        Assert.Equal(230, depot.Available("metals"));
        Assert.Equal(9391, a.QuotePurchase(hex, Terminal.Rail, "water", 1).BatchLimit);
        Assert.Equal(1_878_300, a.QuotePurchase(hex, Terminal.Rail, "oxygen", 1).BatchLimit);
        Assert.True(a.Purchase(hex, Terminal.Rail, "water", 9000));
        var order = Assert.Single(a.Shipments);
        Assert.Equal(121500, order.Cost);
        Assert.Equal(12, order.Arrival);
        var store = new Inventory { Hex = hex, Storage = StorageKind.General, MaxLitres = 2500, MaxKg = 2000 };
        body.Warehouses.Add(Guid.NewGuid(), store);
        Assert.Equal(391, a.QuotePurchase(hex, Terminal.Rail, "water", 1).BatchLimit);
        Assert.Equal(1250, a.QuotePurchase(hex, Terminal.Rail, "electronics", 1).BatchLimit);
        store.CapacityFraction = .5;
        Assert.Equal(625, a.QuotePurchase(hex, Terminal.Rail, "electronics", 1).BatchLimit);
        Assert.False(a.Purchase(hex, Terminal.Rail, "electronics", 626));
        Assert.True(a.CancelShipment(order.Id));
        Assert.Empty(depot.Holds);
        a.GameTimeHours = 720;
        Assert.Equal(TerminalAccess.Civilian, a.QuotePurchase(hex, Terminal.Rail, "water", 1).Access);
        Assert.True(a.ServiceTerminal(hex, Terminal.Rail));
        Assert.Equal(9_745_000, a.Credits);
        Assert.False(a.ServiceTerminal(hex, Terminal.Rail));
        Assert.Equal(1440, Assert.Single(a.Terminals).ServicedUntil);
    }

    [Fact]
    public void CoastalBulkLoadFitsStartingDepotAndBeatsFiveRailOrders()
    {
        var root = TestBakes.Find("earth");
        if (root == null) return;
        using var world = BodyWorld.Open("earth", root);
        var a = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("earth"));
        _ = new AgencySimulation(a, new Dictionary<string, CampaignState> { ["earth"] = state });
        var port = SettlementDirectory.ForResolution(world.FineResolution).Cities
            .Where(c => c.Services.Contains(Terminal.Port) && c.Services.Contains(Terminal.Rail))
            .Select(state.SettlementSite).First(h => h.HasValue && state.TerminalSite(h.Value).Waterfront)!.Value;
        var depot = a.Body("earth").Depot;
        depot.Hex = port;
        var ship = a.QuotePurchase(port, Terminal.Port, "metals", 40000);
        var train = a.QuotePurchase(port, Terminal.Rail, "metals", 8000);
        Assert.True(ship.Allowed && train.Allowed);
        Assert.Equal(46937, ship.BatchLimit);
        Assert.Equal(520100, ship.Price);
        Assert.Equal(680500, 5 * train.Price);
        Assert.True(a.Purchase(port, Terminal.Port, "metals", 40000));
        Assert.Equal(8000, depot.Reserved);
        a.GameTimeHours = 213;
        a.AdvanceSupply();
        Assert.Equal(40250, depot.Available("metals"), 7);
        Assert.Empty(depot.Holds);
        Assert.Empty(a.Shipments);
    }

    [Fact]
    public void RemoteEarthStartReachesFirstSmeltWithCataloguePricesAndNoStockGrants()
    {
        using var fixture = new Fixture("earth", "earth.plains");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var registry = BuildingCatalogue.RegistryFor("earth");
        var state = new CampaignState(world, registry);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = BakeFingerprint.From(world.Manifest) });
        agency.RngState = agency.RngSeed = 54;
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var body = agency.Body("earth");
        var depot = body.Depot;
        var ordinal = fixture.CenterOrdinal;
        Assert.True(state.FoundDepot(tile, ordinal));
        var hex = depot.Hex;
        void Build(string id, LocalCell cell)
        {
            var result = state.TryPlace(registry[id], tile, ordinal, cell);
            Assert.True(result.Success, $"{id}: {result.Error}");
        }

        Build("solar_array_large", new(-2, 0));
        Build("solar_array_large", new(2, -2));
        Build("science_lab", LocalGrid.Center);
        Assert.Equal(7_500_000, agency.Credits);
        Assert.Equal(TerminalAccess.Founding, agency.QuotePurchase(hex, Terminal.Rail, "ore", 10).Access);
        Assert.True(agency.Purchase(hex, Terminal.Rail, "ore", 10));
        sim.Advance(25);
        Assert.True(agency.UpgradeTerminal(hex, Terminal.Rail));
        Assert.True(agency.Purchase(hex, Terminal.Rail, "metals", 400));
        Assert.True(agency.Purchase(hex, Terminal.Rail, "electronics", 50));
        Assert.True(agency.Purchase(hex, Terminal.Rail, "composites", 80));
        sim.Advance(36);
        Assert.Empty(agency.Shipments);
        Assert.Empty(depot.Holds);
        Assert.Equal(540, depot.Available("metals"));
        Assert.Equal(60, depot.Available("electronics"));
        Assert.Equal(110, depot.Available("composites"));
        sim.Advance(720 - agency.GameTimeHours);
        Assert.True(state.TryPurchaseTech("nuclear_power").Success, $"Science: {agency.SciencePoints}");
        Assert.True(state.TryPurchaseTech("smelting").Success);
        Build("smelter", new(0, 2));
        Assert.Equal(2_242_575, agency.Credits);
        sim.Advance(1344);
        var furnace = state.Buildings(tile.Entry.Index).Single(b => b.DefId == "smelter");
        var order = body.Orders[furnace.Id] = new(furnace.Id, 0);
        Assert.True(order.Prepare(hex, state.ProductionStores(hex).ToArray()));
        sim.Advance(24);
        Assert.True(order.Stage == ProductionStage.Completed, $"{order.Stage}: {furnace.StatusReason}");
        Assert.Equal(48, depot.Available("metals"));
        Assert.Equal(2, depot.Available("minerals"));
        Assert.Equal(0, depot.Available("ore"));
        Assert.Empty(depot.Holds);
        Assert.Equal(48, body.Ledger!.Balances["metals"].Expected);
    }
}

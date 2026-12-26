using H3;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hex;
using Sim.World;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class TerminalAccessTests
{
    private static AgencyCampaign Earth(BakeFingerprint? fingerprint = null) =>
        AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = fingerprint ?? new("earth", 6, 3, 41162, "earth") });

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void DirectoryLinksServicesToRealCoordinatesAtTheBakeResolution(int resolution)
    {
        var catalog = SettlementDirectory.ForResolution(resolution);
        var city = catalog.Find("Gdansk, POL")!;
        Assert.Equal(city, catalog.Find("gdańsk"));
        Assert.Equal((ulong)HexGrid.FromLatLon(city.Latitude, city.Longitude, resolution), city.Hex);
        Assert.Equal(city, catalog.Local(city.Hex, Terminal.Port));
        Assert.Contains(Terminal.Air, city.Services);
        Assert.Contains(Terminal.Rail, city.Services);
        Assert.DoesNotContain(Terminal.Port, catalog.Find("Warsaw")!.Services);
        Assert.Equal("GBR", catalog.Find("London")!.Country);
        Assert.Equal("CAN", catalog.Find("London, CAN")!.Country);
        Assert.Null(catalog.Find("London, POL"));
    }

    [Fact]
    public void CivilianAccessIsLocalAndQuotesMatchBookings()
    {
        var agency = Earth();
        var body = agency.Body("earth");
        var city = SettlementDirectory.ForResolution(6).Find("Warsaw")!;
        var near = (ulong)HexGrid.Neighbors(new H3Index(city.Hex))[0];
        var far = (ulong)HexGrid.FromLatLon(0, 0, 6);
        body.Depot.Hex = city.Hex;
        body.Outposts[near] = new() { Hex = near };
        body.Outposts[far] = new() { Hex = far };
        var credits = agency.Credits;
        foreach (var kind in Enum.GetValues<Terminal>())
            Assert.False(agency.Purchase(far, kind, "metals", 10));
        Assert.False(agency.Purchase(near, Terminal.Air, "hydrogen", 100));
        Assert.False(agency.Purchase(near, Terminal.Rail, "module", 1.5));
        Assert.False(agency.Purchase(near, Terminal.Rail, "water", 25, 100));
        var quote = agency.QuotePurchase(near, Terminal.Rail, "water", 25);
        Assert.True(quote.Allowed);
        Assert.Equal(TerminalAccess.Civilian, quote.Access);
        Assert.Equal(city, quote.City);
        Assert.Equal(100, quote.Fee);
        Assert.Equal(525, quote.Price);
        Assert.Equal(24, quote.Arrival);
        Assert.Equal(credits, agency.Credits);
        Assert.Empty(body.Outposts[near].Holds);
        Assert.Empty(body.Outposts[far].Holds);
        Assert.True(agency.Purchase(near, Terminal.Rail, "water", 25));
        var shipment = Assert.Single(agency.Shipments);
        Assert.Equal(quote.Price, shipment.Cost);
        Assert.Equal(quote.Arrival, shipment.Arrival);
        Assert.Equal(credits - quote.Price, agency.Credits);
        Assert.Equal(48, agency.QuotePurchase(near, Terminal.Rail, "water", 25).Arrival);
    }

    [Fact]
    public void NewRemoteCampaignCanReceiveOneBatchAndBuildItsOwnTerminal()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var agency = Earth(BakeFingerprint.From(world.Manifest));
        var state = fixture.CreateCampaign(world);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.FoundDepot(world.GetRegion((ulong)fixture.Region), fixture.CenterOrdinal));
        var depot = agency.Body("earth").Depot;
        var hex = depot.Hex;
        Assert.Equal(TerminalAccess.Founding, agency.QuotePurchase(hex, Terminal.Rail, "metals", 50).Access);
        Assert.False(agency.Purchase(hex, Terminal.Air, "metals", 50));
        Assert.False(agency.UpgradeTerminal(hex, Terminal.Port));
        Assert.True(agency.Purchase(hex, Terminal.Rail, "metals", 50));
        Assert.False(agency.Purchase(hex, Terminal.Rail, "metals", 50));
        Assert.True(agency.CancelShipment(Assert.Single(agency.Shipments).Id));
        Assert.True(agency.Purchase(hex, Terminal.Rail, "metals", 50));
        sim.Advance(25);
        Assert.Equal(300, depot.Stock["metals"]);
        Assert.True(agency.FoundingDeliveryUsed);
        Assert.False(agency.Purchase(hex, Terminal.Rail, "metals", 50));
        Assert.True(agency.UpgradeTerminal(hex, Terminal.Rail));
        var owned = agency.QuotePurchase(hex, Terminal.Rail, "metals", 50);
        Assert.True(owned.Allowed);
        Assert.Equal(TerminalAccess.Agency, owned.Access);
        Assert.Equal(0, owned.Fee);
        agency.GameTimeHours += 720;
        Assert.False(agency.Purchase(hex, Terminal.Rail, "metals", 50));
        Assert.True(agency.ServiceTerminal(hex, Terminal.Rail));
        Assert.True(agency.Purchase(hex, Terminal.Rail, "metals", 50));
    }

    [Fact]
    public void ACompletedFoundingDeliverySurvivesReloadAndReceiptPruning()
    {
        var agency = Earth();
        var hex = agency.Body("earth").Depot.Hex = (ulong)HexGrid.FromLatLon(0, 0, 6);
        Assert.True(agency.Purchase(hex, Terminal.Rail, "metals", 10));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(dir.FullName);
            store.Save(agency);
            var loaded = store.Load(agency.Fingerprints);
            Assert.False(loaded.Purchase(hex, Terminal.Rail, "metals", 10));
            loaded.GameTimeHours = 25;
            loaded.AdvanceSupply();
            loaded.Delivered.Clear();
            store.Save(loaded);
            Assert.False(store.Load(agency.Fingerprints).Purchase(hex, Terminal.Rail, "metals", 10));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void BakedEarth_PortNeedsActualWaterEvenInACityWithPortService()
    {
        var root = TestBakes.Find("earth");
        if (root == null) return;
        using var world = BodyWorld.Open("earth", root);
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("earth"));
        var agency = Earth(BakeFingerprint.From(world.Manifest));
        _ = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var catalog = SettlementDirectory.ForResolution(world.FineResolution);
        // The synthetic CI coastline differs from the real one.
        var ports = catalog.Cities.Where(c => c.Services.Contains(Terminal.Port)).ToArray();
        var inland = ports.First(c => state.TerminalSite(c.Hex) is { Land: true, Waterfront: false });
        var depot = agency.Body("earth").Depot;
        depot.Hex = inland.Hex;
        Assert.False(agency.Purchase(depot.Hex, Terminal.Port, "metals", 50));
        Assert.False(agency.UpgradeTerminal(depot.Hex, Terminal.Port));
        depot.Hex = 0;
        var land = ports.Select(state.SettlementSite).First(id => id is { } h && state.TerminalSite(h).Waterfront);
        Assert.NotNull(land);
        var (region, ordinal, _) = world.Geography.Resolve(new H3Index(land.Value));
        Assert.True(state.FoundDepot(world.GetRegion(region), ordinal));
        Assert.True(agency.Purchase(depot.Hex, Terminal.Port, "metals", 50));
        Assert.True(agency.UpgradeTerminal(depot.Hex, Terminal.Port));
    }
}

using System.Text.Json.Nodes;
using Sim.Campaign;
using Sim.Hex;

namespace Sim.Tests;

public class MaterialLedgerTests
{
    private static readonly ulong Home = (ulong)HexGrid.FromLatLon(52.230872, 21.005347, 6);
    private static AgencyCampaign Create()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth"),
            ["moon"] = new("moon", 6, 3, 41162, "moon")
        });
        agency.Body("earth").Depot.Hex = Home;
        return agency;
    }

    private static void Check(AgencyCampaign agency, string key, string resource, double physical)
    {
        Assert.Equal(physical, agency.Positions(key, resource).Sum(p => p.Physical), 8);
        Assert.Equal(physical, agency.Body(key).Ledger!.Balances[resource].Expected, 8);
    }

    [Fact]
    public void ReservationAndBatchNeverDuplicateInputsAndCancellationRestoresAvailability()
    {
        var a = Create();
        var body = a.Body("earth");
        var order = new ProductionOrder(Guid.NewGuid(), 2);
        body.Orders.Add(order.Id, order);
        Assert.True(order.Prepare(body.Depot, body));
        var stored = Assert.Single(a.Positions("earth", "metals"));
        Assert.Equal((250d, 248d, 2d), (stored.Physical, stored.Free, stored.Reserved));
        order.Advance(body.Depot, .5, body);
        Check(a, "earth", "metals", 250);
        Assert.Contains(a.Positions("earth", "metals"), p => p.Location.Place == MaterialPlace.Batch && p.Physical == 2);
        Assert.True(order.Cancel(body.Depot, body));
        Check(a, "earth", "metals", 250);
        Assert.Equal(250, body.Depot.Available("metals"));
        Assert.All(body.Ledger!.History, e => Assert.Equal(order.Id, e.Order));
        var next = new ProductionOrder(Guid.NewGuid(), 2);
        body.Orders.Add(next.Id, next);
        next.Advance(body.Depot, 1, body);
        Check(a, "earth", "metals", 248);
        Check(a, "earth", "components", 1);
    }

    [Fact]
    public void OneLiveShortagePointsToReservationAndIncomingOrderThenClears()
    {
        var a = Create();
        var body = a.Body("earth");
        var id = Guid.NewGuid();
        body.Demands.Add(new(Home, "metals", 245, 250, 300, 0, 0));
        Assert.True(body.Depot.Reserve(id, new() { ["metals"] = 20 }, []));
        Assert.True(a.Purchase(Home, Terminal.Rail, "metals", 10));
        var alert = Assert.Single(a.Shortages("earth", body.Local));
        Assert.Equal(15, alert.Missing);
        Assert.Contains(alert.Details, d => d.Order == id && d.Amount == 20);
        Assert.Contains(alert.Details, d => d.Order == a.Shipments[0].Id && d.Hex == Home);
        a.GameTimeHours = Assert.Single(a.Shipments).Arrival;
        a.AdvanceSupply();
        Assert.Equal(15, Assert.Single(a.Shortages("earth", body.Local)).Missing);
        a.GameTimeHours += 1;
        a.AdvanceSupply();
        Assert.Equal(5, Assert.Single(a.Shortages("earth", body.Local)).Missing);
        body.Depot.Release(id);
        Assert.Empty(a.Shortages("earth", body.Local));
        Check(a, "earth", "metals", 260);
    }

    [Fact]
    public void ConnectedSmelterReportsOneUpdatedGapAndItsRemoteBlocker()
    {
        var agency = Create();
        var body = agency.Body("earth");
        var site = (ulong)HexGrid.Neighbors(new H3.H3Index(Home))[0];
        var order = new ProductionOrder(Guid.NewGuid(), 2);
        body.Orders.Add(order.Id, order);
        var blocker = Guid.NewGuid();
        Assert.True(body.Depot.Reserve(blocker, new() { ["metals"] = 249 }, []));
        Assert.False(order.Prepare(site, [body.Depot]));
        var alert = Assert.Single(agency.Shortages("earth", _ => [body.Depot]));
        Assert.Equal(site, alert.Hex);
        Assert.Equal(order.Id, alert.Installation);
        Assert.Equal(1, alert.Missing);
        var detail = Assert.Single(alert.Details);
        Assert.Equal(Home, detail.Hex);
        Assert.Equal(blocker, detail.Order);
        body.Depot.Release(blocker);
        Assert.Empty(agency.Shortages("earth", _ => [body.Depot]));
    }

    [Fact]
    public void FreightChangesBodyAtDepartureAndDeploymentUsesOneModule()
    {
        var a = Create();
        Assert.True(a.Body("earth").Depot.TryChange([new("module", 1)]));
        Assert.True(a.ScheduleCargo("earth", "moon", Home, new() { ["module"] = 1, ["metals"] = 5 }));
        var s = Assert.Single(a.Shipments);
        Check(a, "earth", "metals", 250);
        a.GameTimeHours = s.Departure;
        a.AdvanceSupply();
        Check(a, "earth", "metals", 245);
        Check(a, "moon", "metals", 5);
        Assert.Equal(MaterialPlace.Freight, Assert.Single(a.Positions("moon", "metals")).Location.Place);
        a.GameTimeHours = s.Arrival;
        a.AdvanceSupply();
        Check(a, "moon", "module", 0);
        Check(a, "moon", "metals", 5);
    }

    [Fact]
    public void HistoryRollsOverWithoutLosingTotalsAndOldSavesIncludeTerminalStock()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var a = Create();
            var store = new AgencyCampaignStore(dir.FullName);
            var depot = a.Body("earth").Depot;
            for (int i = 0; i < MaterialLedger.Limit + 5; i++)
            {
                a.GameTimeHours = i;
                Assert.True(depot.TryChange([new("metals", 1)]));
            }
            var expected = 250 + MaterialLedger.Limit + 5;
            store.Save(a);
            a = store.Load(a.Fingerprints);
            var history = a.Body("earth").Ledger!.History;
            Assert.Equal(MaterialLedger.Limit, history.Count);
            Assert.Equal(5, history.Peek().Hour);
            Check(a, "earth", "metals", expected);
            Assert.True(a.Purchase(Home, Terminal.Rail, "metals", 10));
            a.Body("earth").Depot.Accessible = false;
            a.GameTimeHours += 24;
            a.AdvanceSupply();
            Check(a, "earth", "metals", expected + 10);
            Assert.Equal(MaterialLedger.Limit, history.Count);
            store.Save(a);
            var root = JsonNode.Parse(File.ReadAllText(store.MetaPath))!;
            var earth = root["state"]!["bodies"]!["earth"]!.AsObject();
            earth["ledger"]!["history"]![0]!["amount"] = -1;
            var invalid = root.ToJsonString();
            File.WriteAllText(store.MetaPath, invalid);
            Assert.Throws<InvalidDataException>(() => store.Save(a));
            Assert.Equal(invalid, File.ReadAllText(store.MetaPath));
            earth.Remove("ledger");
            File.WriteAllText(store.MetaPath, root.ToJsonString());
            a = store.Load(a.Fingerprints);
            Assert.Empty(a.Body("earth").Ledger!.History);
            Check(a, "earth", "metals", expected + 10);
            a.Body("earth").Depot.Accessible = true;
            a.GameTimeHours += 24;
            a.AdvanceSupply();
            Check(a, "earth", "metals", expected + 10);
        }
        finally { dir.Delete(true); }
    }
}

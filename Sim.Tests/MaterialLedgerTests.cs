using System.Text.Json.Nodes;
using Sim.Campaign;
using Sim.Site;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class MaterialLedgerTests
{
    [Fact]
    public void RemoteReloadDuringUnloadingProcessingAndRecoveryMatchesContinuousPlay()
    {
        using var earth = new Fixture("earth");
        using var moon = new Fixture("moon");
        using var home = earth.Open();
        using var away = moon.Open();
        var region = (ulong)earth.Region;
        var tile = home.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = BakeFingerprint.From(home.Manifest),
            ["moon"] = BakeFingerprint.From(away.Manifest)
        });
        var warehouse = MakeDef("storage_warehouse") with { Cost = new Dictionary<string, double> { ["metals"] = 10 } };
        var workshop = MakeDef("workshop");
        var state = earth.CreateCampaign(home, warehouse, workshop);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState>
            { ["earth"] = state, ["moon"] = moon.CreateCampaign(away) });
        var body = agency.Body("earth");
        Assert.True(state.TryPlace(warehouse, tile, earth.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(state.TryPlace(workshop, tile, earth.CenterOrdinal, new(1, 0)).Success);
        Assert.True(agency.Purchase(body.Depot.Hex, Terminal.Rail, "metals", 1500));
        sim.Advance(24);
        var storeId = Assert.Single(body.Warehouses).Key;
        Assert.True(body.Transfer(storeId, "metals", 40, true));
        Assert.True(state.TryDamageBuilding(region, storeId, FailureCatalogue.PowerSurgeId, 1).Success);
        Assert.True(state.TryRemove(tile, earth.CenterOrdinal, LocalGrid.Center, out _));
        var plant = Assert.Single(state.Buildings(region)).Id;
        state.UnlockTech("fabrication");
        body.Orders[plant] = new(plant, 2);
        sim.Advance(.5);
        Assert.Equal(ProductionStage.InProgress, body.Orders[plant].Stage);
        Assert.Equal(ShipmentStage.Unloading, Assert.Single(agency.Shipments).Stage);
        Assert.Equal(.5, body.Recovery[0].RemainingHours);

        var root = new AgencyCampaignStore(Path.Combine(earth.Root, "slot"));
        var shard = new CampaignStore(Path.Combine(root.SlotDirectory, "bodies", agency.GenerationId.ToString("N"), "earth"));
        shard.SaveRegion(region, state.Buildings(region));
        shard.SaveMeta(state.Meta, agency.Fingerprints["earth"]);
        root.Save(agency);
        sim.Advance(4);

        var loaded = root.Load(agency.Fingerprints);
        loaded.ActiveBodyKey = "moon";
        var restored = earth.CreateCampaign(home, warehouse, workshop);
        restored.RestoreMeta(shard.LoadMeta(loaded.Fingerprints["earth"]));
        Assert.Equal(1, restored.InstallRegion(shard.LoadRegion(region), tile).Loaded);
        var resumed = new AgencySimulation(loaded, new Dictionary<string, CampaignState>
            { ["earth"] = restored, ["moon"] = moon.CreateCampaign(away) });
        for (int i = 0; i < 16; i++) resumed.Advance(.25);

        var remote = loaded.Body("earth");
        Assert.Equal(agency.RngState, loaded.RngState);
        Assert.Equal(agency.Credits, loaded.Credits);
        Assert.Equal(agency.GameTimeHours, loaded.GameTimeHours);
        Assert.Equal(body.Depot.Stock, remote.Depot.Stock);
        Assert.Equal(body.Ledger.History.ToArray(), remote.Ledger.History.ToArray());
        Assert.Equal(remote.Total("metals"), remote.Ledger.Balances["metals"].Expected, 8);
        Assert.Empty(remote.Depot.Holds);
        Assert.Empty(remote.Recovery);
        Assert.Single(loaded.Delivered);
        Assert.Equal(1, remote.Total("components"));
        Assert.Equal(ProductionStage.Completed, remote.Orders[plant].Stage);
    }

    [Fact]
    public void BoundedHistoryRetainsTotalsAndMigratesFromExistingStock()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        body.Depot.Hex = (ulong)fixture.Cells[fixture.CenterOrdinal];
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(dir.FullName);
            store.Save(agency);
            var root = JsonNode.Parse(File.ReadAllText(store.MetaPath))!;
            root["state"]!["bodies"]!["earth"]!.AsObject().Remove("ledger");
            File.WriteAllText(store.MetaPath, root.ToJsonString());
            agency = store.Load(agency.Fingerprints);
            body = agency.Body("earth");
            Assert.Equal(250, body.Ledger.Balances["metals"].Opening);
            for (int i = 1; i <= MaterialLedger.Limit + 5; i++)
            {
                agency.GameTimeHours = i;
                Assert.True(body.Depot.TryChange(new Dictionary<string, double> { ["metals"] = 1 }));
            }
            Assert.False(body.Depot.TryChange(new Dictionary<string, double> { ["metals"] = -1000 }));
            store.Save(agency);
            agency = store.Load(agency.Fingerprints);
            body = agency.Body("earth");
            Assert.Equal(MaterialLedger.Limit, body.Ledger.History.Count);
            Assert.Equal(6, body.Ledger.History.Peek().Hour);
            Assert.True(body.Depot.TryChange(new Dictionary<string, double> { ["metals"] = -1 }));
            Assert.Equal(7, body.Ledger.History.Peek().Hour);
            Assert.Equal(body.Total("metals"), body.Ledger.Balances["metals"].Expected);
            body.Ledger.History.Enqueue(default);
            Assert.Throws<InvalidDataException>(() => store.Save(agency));
            Assert.Equal(MaterialLedger.Limit, store.Load(agency.Fingerprints).Body("earth").Ledger.History.Count);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void ReportsTrackOneShortageWhileStockIsHeldInProductionOrInTransit()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        var factory = MakeDef("workshop");
        var hq = MakeDef(CampaignState.LargeHabitat);
        var state = fixture.CreateCampaign(world, factory, hq);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var plant = Assert.Single(state.Buildings(region)).Id;
        Assert.True(state.TryPlace(hq, tile, fixture.CenterOrdinal, new(1, 0)).Success);
        var office = state.Buildings(region).Last().Id;
        Assert.True(state.TryUpgradeHabitat(region, office).Success);
        Assert.True(state.TryHireAdministrator(region, office).Success);
        sim.Advance(1);
        var hex = body.Depot.Hex;
        var order = Guid.NewGuid();
        Assert.True(body.Depot.Reserve(order, new() { ["metals"] = 249 }, []));
        state.UnlockTech("fabrication");
        body.Orders[plant] = new(plant, 2);
        sim.Advance(1);
        var report = state.Materials("metals", hex, MaterialScope.District);
        Assert.Equal(250, report.Physical);
        Assert.Equal(249, report.Reserved);
        Assert.Equal(1, report.Free);
        Assert.Equal(order, Assert.Single(report.Shortages).Reservation);
        Assert.Empty(report.History);
        Assert.True(body.Depot.TryChange(new Dictionary<string, double> { ["metals"] = -.5 }));
        sim.Advance(1);
        Assert.Equal(1.5, Assert.Single(state.Materials("metals", hex, MaterialScope.Site).Shortages).Missing);
        body.Depot.Release(order);
        sim.Advance(.25);
        report = state.Materials("metals", hex, MaterialScope.Installation, plant);
        Assert.Empty(report.Shortages);
        Assert.Equal(2, report.InProduction);
        Assert.Equal(-2, Assert.Single(report.History).Delta);
        sim.Advance(1);
        var rover = new RoverState { LocationHex = hex, LocationRegion = region, DefId = RoverCatalogue.Mk1.Id };
        state.Meta.Rovers.Add(rover);
        var next = (ulong)tile.Cells[fixture.NeighborOrdinals.First()];
        Assert.True(state.Ship(rover.Id, region, next, "metals", 10).Success);
        report = state.Materials("metals", next, MaterialScope.Site);
        Assert.Equal(10, report.InTransit);
        Assert.Equal(10, report.IncomingCapacity);
        Assert.Equal(0, report.Physical);
        sim.Advance(rover.ArrivalGameHour!.Value - agency.GameTimeHours + 1);
        report = state.Materials("metals", next, MaterialScope.Body);
        Assert.Equal(0, report.InTransit);
        Assert.Equal(247.5, report.Physical);
        Assert.Equal(report.Physical, body.Ledger.Balances["metals"].Expected);
        Assert.Equal(1, body.Ledger.Balances["components"].Expected);
    }
}

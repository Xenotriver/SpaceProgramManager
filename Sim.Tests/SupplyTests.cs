using System.Text.Json.Nodes;
using Sim.Campaign;
using Sim.Hex;
using Sim.Mission;
using Sim.Site;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyTests
{
    // Warsaw has both civilian rail and air service.
    private static readonly ulong Home = (ulong)HexGrid.FromLatLon(52.230872, 21.005347, 6);
    private static readonly ulong Remote = (ulong)HexGrid.Neighbors(new H3.H3Index(Home))[0];
    private static AgencyCampaign Create()
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = new("earth", 6, 3, 41162, "earth"),
            ["moon"] = new("moon", 6, 3, 41162, "moon"),
            ["mars"] = new("mars", 6, 3, 41162, "mars")
        });
        agency.Body("earth").Depot.Hex = Home;
        return agency;
    }

    private static AgencyCampaign Reload(AgencyCampaign agency)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(dir.FullName);
            store.Save(agency);
            return store.Load(agency.Fingerprints);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void EarlyV10WarehousePairRetainsBothLotsWithoutRewritingTheSlot()
    {
        using var fixture = new Fixture("earth");
        var store = new AgencyCampaignStore(Path.Combine(fixture.Root, "agency"));
        var agency = Create();
        var body = agency.Body("earth");
        var installation = Guid.NewGuid();
        body.Recovery.Add(new(installation, Home, 1, new() { ["ore"] = 3 }, RecoveryKind.StoredGoods));
        body.Recovery.Add(new(installation, Home, 2, new() { ["metals"] = 1 }, RecoveryKind.Dismantle));
        store.Save(agency);
        var json = JsonNode.Parse(File.ReadAllText(store.MetaPath))!;
        var earth = json["state"]!["bodies"]!["earth"]!.AsObject();
        earth.Remove("technicians");
        earth.Remove("collectedLots");
        earth.Remove("suspendedCrews");
        foreach (var job in earth["recovery"]!.AsArray())
        {
            job!.AsObject().Remove("kind");
            job.AsObject().Remove("remainingHours");
        }
        var original = json.ToJsonString();
        File.WriteAllText(store.MetaPath, original);
        var loaded = store.Load(agency.Fingerprints).Body("earth");
        Assert.Equal(RecoveryKind.StoredGoods, loaded.Recovery[0].Kind);
        Assert.Equal(3, loaded.Recovery[0].Materials["ore"]);
        Assert.Equal(RecoveryKind.Dismantle, loaded.Recovery[1].Kind);
        Assert.Equal(1, loaded.Recovery[1].Materials["metals"]);
        Assert.Equal(original, File.ReadAllText(store.MetaPath));
    }

    [Fact]
    public void CargoCanExhaustEitherLimitAndDamagedStoresCanBeEmptied()
    {
        var dense = new Inventory { MaxKg = 10, MaxLitres = 12 };
        Assert.True(dense.TryChange([new("metals", 10)]));
        Assert.Equal(10, dense.FreeLitres);
        Assert.False(dense.TryChange([new("metals", 1)]));
        var light = new Inventory { MaxKg = 10, MaxLitres = 12 };
        Assert.True(light.TryChange([new("food", 6)]));
        Assert.False(light.TryChange([new("food", 1)]));
        light.CapacityFraction = .1;
        Assert.True(light.TryChange([new("food", -1)]));
        Assert.Equal(0, light.FreeLitres);
        Assert.True(new Inventory { MaxKg = 10, MaxLitres = null }.TryChange([new("food", 10)]));
        Assert.True(new Inventory { MaxLitres = 2 }.TryChange([new("metals", 10)]));
    }

    [Fact]
    public void MarketReservesACompatibleLocalWarehouseWhenDepotIsFull()
    {
        var agency = Create();
        var body = agency.Body("earth");
        body.Depot.CapacityFraction = 0;
        var id = Guid.NewGuid();
        body.Warehouses.Add(id, new() { Hex = Home, Storage = StorageKind.Bulk });
        Assert.False(agency.Purchase(Home, Terminal.Rail, "food", 1));
        Assert.True(agency.Purchase(Home, Terminal.Rail, "ore", 100));
        Assert.Equal(50, body.Warehouses[id].Reserved);
        Assert.True(agency.CancelShipment(Assert.Single(agency.Shipments).Id));
        Assert.Empty(body.Warehouses[id].Holds);
        Assert.True(agency.Purchase(Home, Terminal.Rail, "ore", 100));
        agency = Reload(agency);
        agency.GameTimeHours = Assert.Single(agency.Shipments).Arrival + 24;
        agency.AdvanceSupply();
        Assert.Equal(100, agency.Body("earth").Warehouses[id].Stock["ore"]);
        Assert.Empty(agency.Shipments);
    }

    [Fact]
    public void RecoveryWaitsForStaffAndLocalCapacityAcrossMultipleLoads()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var warehouse = MakeDef("storage_warehouse") with { Cost = new Dictionary<string, double> { ["metals"] = 10 } };
        var state = fixture.CreateCampaign(world, warehouse);
        AgencySimulation Bind() => new(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var sim = Bind();
        var body = agency.Body("earth");
        Assert.True(state.TryPlace(warehouse, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        sim.Advance(1);
        var hex = body.Depot.Hex;
        var id = Assert.Single(body.Warehouses).Key;
        Assert.True(body.Transfer(id, "metals", 100, true));
        Assert.True(state.TryDamageBuilding(tile.Entry.Index, id, FailureCatalogue.MicrometeoriteId, 1).Success);
        Assert.True(state.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        var contents = body.Recovery.Single(r => r.Kind == RecoveryKind.StoredGoods);
        var structure = body.Recovery.Single(r => r.Kind == RecoveryKind.Salvage);
        Assert.Equal(75, contents.Materials["metals"], 8);
        Assert.Equal(.9, structure.Materials["metals"], 8);
        Assert.True(body.AssignRecovery(hex, structure.Lot));
        sim.Advance(.5);
        var worker = body.Technicians[hex];
        Assert.Equal(.5, structure.RemainingHours);
        Assert.Equal(1, contents.RemainingHours);
        Assert.True(body.AssignRecovery(hex, null));
        agency = Reload(agency);
        sim = Bind();
        body = agency.Body("earth");
        sim.Advance(3);
        Assert.Equal(.5, body.Technicians[hex].HoursWorked);
        Assert.True(body.AssignRecovery(hex, structure.Lot));
        body.Depot.CapacityFraction = 0;
        sim.Advance(2);
        Assert.Equal(2, body.Recovery.Count);
        Assert.All(body.Recovery, r => Assert.Equal(0, r.RemainingHours));
        Assert.Equal(140, body.Total("metals"));
        agency = Reload(agency);
        sim = Bind();
        body = agency.Body("earth");
        Assert.Equal(worker.Id, body.Technicians[hex].Id);
        Assert.Equal(2, body.Technicians[hex].HoursWorked);
        body.Depot.CapacityFraction = (body.Depot.Occupied + 5) / body.Depot.MaxLitres!.Value;
        sim.Advance(.25);
        Assert.Equal(165, body.Total("metals"), 7);
        agency = Reload(agency);
        sim = Bind();
        body = agency.Body("earth");
        body.Depot.CapacityFraction = 1;
        sim.Advance(2);
        Assert.Empty(body.Recovery);
        Assert.Equal(215.9, body.Total("metals"), 7);
        Assert.Equal(2, body.CollectedLots.Count);
        body.Recovery.Add(contents);
        Assert.Throws<InvalidDataException>(() => Reload(agency));
    }

    [Fact]
    public void DuplicateRemovalLotsAreRejectedEvenWithDifferentDamageLabels()
    {
        var agency = Create();
        var body = agency.Body("earth");
        var job = new RecoveryJob(Guid.NewGuid(), Home, 1, new() { ["metals"] = 2 }, RecoveryKind.Salvage);
        body.Recovery.Add(job);
        body.Recovery.Add(job with { Kind = RecoveryKind.Dismantle });
        Assert.Throws<InvalidDataException>(() => Reload(agency));
    }

    [Fact]
    public void SplitInputsRemainReservedAcrossReloadAndCannotBeIssuedRemotely()
    {
        var agency = Create();
        var body = agency.Body("earth");
        body.Depot.Stock["ore"] = 4;
        body.Warehouses.Add(Guid.NewGuid(), new() { Hex = Home, Stock = new() { ["ore"] = 6 } });
        var id = Guid.NewGuid();
        var first = body.Orders[id] = new(id, 0);
        Assert.True(first.Prepare(body.Depot, body));
        Assert.Equal(10, body.LocalQuantity(Home, "ore"));
        Assert.Equal(0, body.LocalAvailable(Home, "ore"));
        Assert.False(new ProductionOrder(Guid.NewGuid(), 0).Prepare(body.Depot, body));
        body = Reload(agency).Body("earth");
        first = body.Orders[id];
        first.Advance(new Inventory { Hex = Remote }, 2, body);
        Assert.Equal(ProductionStage.Ready, first.Stage);
        first.Advance(body.Depot, 1, body);
        Assert.Equal(0, body.Total("ore"));
        Assert.Equal(10, first.Buffer["ore"]);
        Assert.True(first.Cancel(body.Depot, body));
        Assert.Equal(10, body.Total("ore"));
        Assert.All(body.Inventories(), s => Assert.Empty(s.Holds));
    }

    [Fact]
    public void StandbyBatchCannotClaimAnotherOrdersOutputSpace()
    {
        var store = new Inventory { MaxLitres = 13, Stock = new() { ["ore"] = 20 } };
        var first = new ProductionOrder(Guid.NewGuid(), 0);
        var other = new ProductionOrder(Guid.NewGuid(), 0);
        Assert.True(first.Prepare(store));
        Assert.False(other.Prepare(store));
        Assert.Equal(ProductionStage.AwaitingStorage, other.Stage);
        Assert.Equal(10, store.Available("ore"));
        Assert.True(first.Cancel(store));
        Assert.True(other.Prepare(store));
    }

    [Fact]
    public void ModernizationAndDismantlingShareOneCrewWithoutRepeatedSalvage()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        agency.UnlockedTechs.Add("smelting");
        var def = MakeDef("shed") with { Cost = new Dictionary<string, double> { ["metals"] = 10 } };
        var state = fixture.CreateCampaign(world, def);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var body = agency.Body("earth");
        Assert.True(state.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        sim.Advance(1);
        var id = Assert.Single(state.Buildings(tile.Entry.Index)).Id;
        Assert.True(state.TryService(tile.Entry.Index, id, ServiceKind.Upgrade).Success);
        Assert.False(state.TryService(tile.Entry.Index, id, ServiceKind.Upgrade).Success);
        Assert.True(state.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        Assert.False(state.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        var upgrade = body.Recovery.Single(j => j.Kind == RecoveryKind.Modernization);
        Assert.Equal(1.6, Assert.Single(upgrade.Materials).Value, 8);
        Assert.True(body.AssignRecovery(body.Depot.Hex, null));
        sim.Advance(2);
        Assert.Equal(2, Reload(agency).Body("earth").Recovery.Count);
        Assert.True(body.AssignRecovery(body.Depot.Hex, upgrade.Lot));
        sim.Advance(1);
        Assert.Equal(RecoveryKind.Dismantle, Assert.Single(body.Recovery).Kind);
        sim.Advance(2);
        Assert.Empty(body.Recovery);
        Assert.Equal(247.6, body.Total("metals"), 8);
    }

    [Fact]
    public void InterruptedWorkAndBlockedOutputSurviveReloadWithoutExtraReceipts()
    {
        var agency = Create();
        var body = agency.Body("earth");
        body.Depot.Stock["ore"] = 10;
        var id = Guid.NewGuid();
        var order = body.Orders[id] = new(id, 0);
        order.Advance(body.Depot, 1, body);
        order.Stage = ProductionStage.Interrupted;
        agency = Reload(agency);
        body = agency.Body("earth");
        body.Depot.Accessible = false;
        body.Orders[id].Advance(body.Depot, 1, body);
        body = Reload(agency).Body("earth");
        Assert.Equal(ProductionStage.AwaitingPutaway, body.Orders[id].Stage);
        body.Depot.Accessible = true;
        body.Orders[id].Advance(body.Depot, 1, body);
        body.Orders[id].Advance(body.Depot, 1, body);
        Assert.Equal(258, body.Total("metals"));
        Assert.Empty(body.Depot.Holds);
    }

    [Fact]
    public void PartsStopWithoutPowerEvenWhenTheEngineQueueIsEmpty()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var factory = MakeDef(EngineFactoryState.BuildingId, powerKw: 10);
        var state = new CampaignState(world, new Sim.Buildings.BuildingRegistry([factory])) { Reliability = new(0) };
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var body = agency.Body("earth");
        Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Tank, "small_tank", 1, true, out _));
        var battery = body.Grid.Batteries[body.Depot.Hex];
        battery.EnergyKwh = 0;
        sim.Advance(1);
        Assert.Equal(24, Assert.Single(body.PartOrders).RemainingHours);
        battery.EnergyKwh = 100;
        sim.Advance(1);
        Assert.Equal(23, Assert.Single(body.PartOrders).RemainingHours);
    }

    [Fact]
    public void WreckRemovalReleasesOutputCapacityAndRecoversIssuedMaterialsOnce()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var def = MakeDef("smelter");
        var state = fixture.CreateCampaign(world, def);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var body = agency.Body("earth");
        var id = Assert.Single(state.Buildings(tile.Entry.Index)).Id;
        body.Depot.Stock["ore"] = 10;
        body.Orders[id] = new(id, 0);
        sim.Advance(1);
        Assert.Equal(0, body.Total("ore"));
        Assert.False(state.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        Assert.True(state.TryDamageBuilding(tile.Entry.Index, id, FailureCatalogue.PowerSurgeId, 1).Success);
        Assert.True(state.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        Assert.Empty(body.Depot.Holds);
        Assert.Empty(body.Orders);
        Assert.Equal(10, Assert.Single(body.Recovery).Materials["ore"]);
        sim.Advance(2);
        Assert.Equal(10, body.Total("ore"));
    }

    [Fact]
    public void RegionBuildPaysOnceFromLocalThenAdjacentStoresAndRespectsExistingSites()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        var def = MakeDef("module") with
        {
            Cost = new Dictionary<string, double> { ["metals"] = 6, ["credits"] = 100, ["electronics"] = 2 }
        };
        var state = fixture.CreateCampaign(world, def);
        agency.ApplyToBodyMeta("earth", state.Meta);
        int home = fixture.CenterOrdinal, target = fixture.NeighborOrdinals[0];
        body.Depot.Hex = (ulong)tile.Cells[home];
        var local = new Inventory { Hex = (ulong)tile.Cells[target], Stock = { ["metals"] = 3 } };
        body.Outposts.Add(local.Hex, local);
        double credits = agency.Credits;
        Assert.True(state.RegionPlacement(def, tile, target, preview: true).Success);
        Assert.Equal(credits, agency.Credits);
        Assert.Equal(3, local.Stock["metals"]);
        Assert.Empty(state.Buildings((ulong)fixture.Region));
        body.Depot.Accessible = false;
        Assert.False(state.RegionPlacement(def, tile, target).Success);
        Assert.Equal(3, local.Stock["metals"]);
        body.Depot.Accessible = true;
        Assert.True(state.RegionPlacement(def, tile, target).Success);
        Assert.False(state.RegionPlacement(def, tile, target).Success);
        Assert.Equal(credits - 100, agency.Credits);
        Assert.Equal(0, local.Stock["metals"]);
        Assert.Equal(247, body.Depot.Stock["metals"]);
        Assert.True(state.TryPlace(def, tile, home, new(1, 0)).Success);
        Assert.False(state.RegionPlacement(def, tile, home).Success);
        Assert.Empty(state.Connections);
    }

    [Fact]
    public void CompletedModulesSharePowerAndSmelterStorageUntilDisconnected()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        int home = fixture.CenterOrdinal, target = fixture.NeighborOrdinals[0];
        body.Depot.Hex = (ulong)tile.Cells[home];
        var generator = MakeDef("generator", powerKw: -10);
        var factory = MakeDef("smelter", buildHours: 1, powerKw: 5);
        var state = fixture.CreateCampaign(world, generator, factory);
        agency.ApplyToBodyMeta("earth", state.Meta);
        Assert.True(state.RegionPlacement(generator, tile, home).Success);
        Assert.True(state.RegionPlacement(factory, tile, target).Success);
        var link = Assert.Single(state.Connections);
        Assert.False(link.Active);
        var smelter = state.Buildings((ulong)fixture.Region).Last();
        var job = body.Orders[smelter.Id] = new(smelter.Id, 2);
        state.Tick(1.25);
        Assert.True(link.Active);
        Assert.Equal(5 / .96, link.FlowKw, 8);
        Assert.Equal(ProductionStage.InProgress, job.Stage);
        Assert.Equal(248, body.Depot.Stock["metals"]);
        Assert.True(body.Depot.Holds.ContainsKey(job.Id));
        var source = state.Buildings((ulong)fixture.Region).First();
        source.Paused = true;
        var elapsed = job.Hours;
        state.Tick(1);
        Assert.Equal(ProductionStage.Interrupted, job.Stage);
        Assert.Equal(elapsed, job.Hours);
        Assert.True(body.Depot.Holds.ContainsKey(job.Id));
        Assert.Equal("Local power deficit", smelter.StatusReason);
        source.Paused = false;
        state.Tick(1);
        Assert.Equal(ProductionStage.Completed, job.Stage);
        Assert.Empty(body.Depot.Holds);
        Assert.Equal(1, body.Depot.Stock["components"]);
        Assert.Empty(body.Grid.Links);
        Assert.True(state.TryRemove(tile, home, LocalGrid.Center, out _));
        Assert.Empty(state.Connections);
        Assert.Empty(state.ProductionStores((ulong)tile.Cells[target]));
        state.Tick(.25);
        Assert.Equal("Local power deficit", smelter.StatusReason);
    }

    [Fact]
    public void ModuleChainsRelayPowerAndMaterialsButConstructionOnlyUsesOneRing()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        int middle = fixture.CenterOrdinal, start = fixture.NeighborOrdinals[0];
        int end = fixture.NeighborOrdinals.First(i => HexGrid.GridDistance(tile.Cells[start], tile.Cells[i]) == 2);
        ulong a = (ulong)tile.Cells[start], b = (ulong)tile.Cells[middle], c = (ulong)tile.Cells[end];
        body.Depot.Hex = a;
        var relay = MakeDef("relay");
        var generator = MakeDef("generator", powerKw: -10);
        var consumer = MakeDef("reclaimer", powerKw: 2, throughput: new Dictionary<string, double> { ["water"] = 1 });
        var expensive = MakeDef("warehouse") with { Cost = new Dictionary<string, double> { ["metals"] = 1 } };
        var state = fixture.CreateCampaign(world, generator, relay, consumer, expensive);
        agency.ApplyToBodyMeta("earth", state.Meta);
        Assert.True(state.RegionPlacement(generator, tile, start).Success);
        Assert.True(state.RegionPlacement(relay, tile, middle).Success);
        Assert.False(state.RegionPlacement(expensive, tile, end).Success);
        Assert.True(state.RegionPlacement(consumer, tile, end).Success);
        Assert.Equal(2, state.Connections.Count);
        Assert.Same(body.Depot, Assert.Single(state.ProductionStores(c)));
        state.Tick(1);
        Assert.Equal(201, body.Stockpile["water"]);
        Assert.True(body.Grid.Connect(a, b));
        body.Grid.Links.Single().Offline = true;
        state.Tick(1);
        Assert.Equal(201, body.Stockpile["water"]);
        body.Grid.Links.Single().Offline = false;
        state.Tick(1);
        Assert.Equal(202, body.Stockpile["water"]);
        Assert.True(state.TryRemove(tile, middle, LocalGrid.Center, out _));
        Assert.Empty(state.Connections);
        Assert.Empty(state.ProductionStores(c));
        Assert.Single(body.Grid.Links);
    }

    [Fact]
    public void StockAndCapacityAreAtomicAndRemainOccupiedUntilIssued()
    {
        var store = new Inventory { MaxKg = 10, MaxLitres = 6, Stock = new() { ["metals"] = 10 } };
        var id = Guid.NewGuid();
        Assert.False(store.Reserve(id, new() { ["metals"] = 10 }, new() { ["food"] = 1 }));
        Assert.Equal(10, store.Available("metals"));
        Assert.True(store.Reserve(id, new() { ["metals"] = 10 }, []));
        Assert.False(store.Reserve(Guid.NewGuid(), new() { ["metals"] = 1 }, []));
        Assert.Equal(2, store.Occupied);
        Assert.True(store.Issue(id, out var issued));
        Assert.Equal(10, issued["metals"]);
        Assert.False(store.Issue(id, out _));
        Assert.False(store.TryChange(new Dictionary<string, double> { ["food"] = 4 }));
        Assert.False(store.TryChange(new Dictionary<string, double> { ["components"] = .5 }));
        Assert.True(store.Reserve(Guid.NewGuid(), [], new() { ["food"] = 3 }));
        Assert.False(store.TryChange(new Dictionary<string, double> { ["metals"] = 1 }));
    }

    [Fact]
    public void LocalConstructionNeverSpendsAnAdjacentDepotsMaterials()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var def = MakeDef("shed") with { Cost = new Dictionary<string, double> { ["metals"] = 10 } };
        var state = fixture.CreateCampaign(world, def);
        _ = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.False(state.TryPlace(def, tile, (fixture.CenterOrdinal + 1) % tile.HexCount, LocalGrid.Center).Success);
        Assert.Equal(240, agency.Body("earth").Total("metals"));
    }

    [Fact]
    public void InterruptedPutawayAndDepletionNeverDuplicateMaterials()
    {
        var store = new Inventory();
        var deposit = new Deposit { OreKg = 10 };
        Assert.True(deposit.Extract(store, false, 10));
        Assert.False(deposit.Extract(store, false, 10));
        var order = new ProductionOrder(Guid.NewGuid(), 0);
        order.Advance(store, 1);
        store.Accessible = false;
        order.Advance(store, 1);
        Assert.Equal(ProductionStage.AwaitingPutaway, order.Stage);
        Assert.Equal(8, order.Buffer["metals"]);
        store.Accessible = true;
        order.Advance(store, 1);
        order.Advance(store, 1);
        Assert.Equal(8, store.Stock["metals"]);
        Assert.Empty(store.Holds);
        for (int i = 2; i <= 3; i++)
            new ProductionOrder(Guid.NewGuid(), i).Advance(store, 1);
        Assert.Equal(2, store.Stock["spare_parts"]);
    }

    [Fact]
    public void NetworkRespectsLossLimitsIsolationAndBatteryEfficiency()
    {
        var grid = new PowerGrid();
        Assert.True(grid.Connect(Home, Remote, 8, .25));
        var battery = new Battery { CapacityKwh = 10, MaxKw = 5, Efficiency = .8 };
        grid.Batteries.Add(Home, battery);
        grid.Begin(1, new Dictionary<ulong, double> { [Home] = 13 });
        Assert.False(grid.Supply(Remote, 7));
        Assert.True(grid.Supply(Remote, 6));
        grid.Finish();
        Assert.Equal(4, battery.EnergyKwh);
        grid.Links.Single().Offline = true;
        grid.Begin(1, new Dictionary<ulong, double>());
        Assert.False(grid.Supply(Remote, 1));
        Assert.True(grid.Supply(Home, 3.2));
        grid.Finish();
        Assert.Equal(0, battery.EnergyKwh, 8);
    }

    [Theory]
    [InlineData("earth", "moon")]
    [InlineData("moon", "earth")]
    [InlineData("earth", "mars")]
    [InlineData("mars", "earth")]
    [InlineData("moon", "mars")]
    [InlineData("mars", "moon")]
    public void FreightCrossesSaveBoundaryAndDeploysOnlyOnce(string from, string to)
    {
        var agency = Create();
        var origin = agency.Body(from).Depot;
        origin.Hex = Home;
        origin.Stock["module"] = 1;
        var items = new Dictionary<string, double> { ["module"] = 1 };
        Assert.False(agency.ScheduleCargo(from, to, Remote, items, deltaVBudget: 1));
        Assert.True(agency.ScheduleCargo(from, to, Remote, items));
        Assert.False(agency.ScheduleCargo(from, to, Remote, items));
        var flight = Assert.Single(agency.Shipments);
        agency.GameTimeHours = flight.Departure;
        agency.AdvanceSupply();
        Assert.Equal(0, origin.Stock["module"]);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(dir.FullName);
            store.Save(agency);
            var loaded = store.Load(agency.Fingerprints);
            loaded.GameTimeHours = flight.Arrival;
            loaded.AdvanceSupply();
            loaded.AdvanceSupply();
            Assert.Single(loaded.Delivered);
            Assert.Empty(loaded.Shipments);
            Assert.Equal(0, loaded.Body(to).At(Remote)!.Stock["module"]);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void MarketQueuesBatchesAndHoldsCapacityThroughAnOutage()
    {
        var agency = Create();
        var depot = agency.Body("earth").Depot;
        Assert.True(agency.Purchase(Home, Terminal.Rail, "metals", 100));
        Assert.True(agency.Purchase(Home, Terminal.Rail, "metals", 100));
        Assert.Equal(40, depot.Reserved);
        depot.Accessible = false;
        agency.GameTimeHours = 24;
        agency.AdvanceSupply();
        Assert.Equal(250, depot.Stock["metals"]);
        Assert.Equal(ShipmentStage.AwaitingStorage, agency.Shipments[0].Stage);
        Assert.Equal(100, agency.Shipments[0].Handling!.Buffer!.Stock["metals"]);
        depot.Accessible = true;
        agency.AdvanceSupply();
        Assert.Equal(250, depot.Stock["metals"]);
        agency.GameTimeHours += .25;
        agency.AdvanceSupply();
        Assert.Equal(350, depot.Stock["metals"]);
        Assert.Equal(20, depot.Reserved);
        agency.GameTimeHours = 48;
        agency.AdvanceSupply();
        Assert.Equal(350, depot.Stock["metals"]);
        Assert.Equal(ShipmentStage.Unloading, Assert.Single(agency.Shipments).Stage);
        agency.GameTimeHours += .25;
        agency.AdvanceSupply();
        Assert.Equal(450, depot.Stock["metals"]);
    }

    [Fact]
    public void SurfaceCargoUsesRealArrivalAndUnloadsOnce()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        var state = fixture.CreateCampaign(world);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var first = (ulong)tile.Cells[fixture.CenterOrdinal];
        var next = (ulong)tile.Cells[fixture.NeighborOrdinals.First()];
        body.Depot.Hex = first;
        var rover = new RoverState { LocationHex = first, LocationRegion = region, DefId = RoverCatalogue.Mk1.Id };
        state.Meta.Rovers.Add(rover);
        Assert.False(state.Ship(rover.Id, region, next, "metals", 501).Success);
        var result = state.Ship(rover.Id, region, next, "metals", 10);
        Assert.True(result.Success, result.Message);
        Assert.Equal(240, body.Total("metals"));
        Assert.Equal(10, rover.Cargo["metals"]);
        Assert.Equal(250, agency.Positions("earth", "metals").Sum(p => p.Physical));
        Assert.Equal(250, body.Ledger!.Balances["metals"].Expected);
        Assert.False(state.Ship(rover.Id, region, next, "metals", 10).Success);
        sim.Advance(rover.ArrivalGameHour!.Value + 1);
        Assert.Empty(rover.Cargo);
        Assert.Empty(body.Surface);
        Assert.Equal(250, body.Total("metals"));
        Assert.Equal(10, body.At(next)!.Available("metals"));
        Assert.Equal(250, agency.Positions("earth", "metals").Sum(p => p.Physical));
        Assert.Equal(250, body.Ledger.Balances["metals"].Expected);
    }

    [Fact]
    public void WarehouseSurvivorsRemainLocalUntilRecovered()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var building = MakeDef("storage_warehouse");
        var state = fixture.CreateCampaign(world, building);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var body = agency.Body("earth");
        Assert.True(state.TryPlace(building, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        sim.Advance(1);
        var id = Assert.Single(body.Warehouses).Key;
        Assert.False(body.Transfer(id, "oxygen", 10, true));
        Assert.True(body.Transfer(id, "metals", 100, true));
        Assert.Equal(250, body.Total("metals"));
        Assert.True(state.TryDamageBuilding(region, id, FailureCatalogue.PowerSurgeId, 1).Success);
        Assert.False(body.Transfer(id, "metals", 1, false));
        Assert.Equal(20, body.Losses[id]["metals"], 8);
        Assert.True(state.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        Assert.Equal(150, body.Total("metals"));
        Assert.Equal(230, agency.Positions("earth", "metals").Sum(p => p.Physical), 8);
        Assert.Equal(20, body.Ledger!.Balances["metals"].Lost, 8);
        sim.Advance(2);
        Assert.Equal(230, body.Ledger.Balances["metals"].Expected, 8);
        Assert.Empty(body.Recovery);
        Assert.Equal(230, body.Total("metals"), 8);
    }

    [Fact]
    public void TerminalServiceAndCancellationPreserveStockAndTreasury()
    {
        var agency = Create();
        Assert.True(agency.UpgradeTerminal(Home, Terminal.Rail));
        Assert.Equal(12, agency.Throughput(Home, Terminal.Rail).Hours);
        double credits = agency.Credits;
        Assert.True(agency.Purchase(Home, Terminal.Rail, "metals", 100));
        var order = agency.Shipments.Single();
        Assert.True(agency.CancelShipment(order.Id));
        Assert.False(agency.CancelShipment(order.Id));
        Assert.Equal(credits, agency.Credits);
        Assert.Empty(agency.Body("earth").Depot.Holds);
        agency.GameTimeHours = 720;
        Assert.Equal(24, agency.Throughput(Home, Terminal.Rail).Hours);
        Assert.True(agency.ServiceTerminal(Home, Terminal.Rail));
        Assert.Equal(12, agency.Throughput(Home, Terminal.Rail).Hours);
    }

    [Fact]
    public void MissingCapacityHoldRejectsSaveWithoutChangingCommittedGeneration()
    {
        var agency = Create();
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(dir.FullName);
            Assert.True(agency.Purchase(Home, Terminal.Air, "water", 10));
            store.Save(agency);
            agency.Body("earth").Depot.Holds.Clear();
            Assert.Throws<InvalidDataException>(() => store.Save(agency));
            var restored = store.Load(agency.Fingerprints);
            Assert.Single(restored.Body("earth").Depot.Holds);
            Assert.Single(restored.Shipments);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void SomPaysOnceWithinBudgetAndCountsInboundStock()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        var state = fixture.CreateCampaign(world, MakeDef(CampaignState.LargeHabitat));
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(state.Registry.All[CampaignState.LargeHabitat], tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var hq = Assert.Single(state.Buildings(region)).Id;
        Assert.True(state.TryUpgradeHabitat(region, hq).Success);
        Assert.True(state.TryHireAdministrator(region, hq).Success);
        Assert.True(state.SetDistrictPolicy(hq, 100, false, false).Success);
        body.Demands.Add(new(body.Depot.Hex, "metals", 280, 300, 300, 25, 1, true));
        sim.Advance(3);
        Assert.Empty(agency.Shipments);
        Assert.True(state.SetDistrictPolicy(hq, 5000, false, false).Success);
        sim.Advance(4);
        var order = Assert.Single(agency.Shipments);
        Assert.Equal(50, order.Manifest["metals"]);
        Assert.Equal(order.Cost, state.BudgetFor(hq)!.Spent);
        sim.Advance(18);
        Assert.Equal(300, body.Depot.Stock["metals"]);
        Assert.Empty(agency.Shipments);
        Assert.Single(agency.Delivered);
    }

    [Fact]
    public void ConcurrentChangesCannotConsumeReservedStock()
    {
        var depot = new Inventory { Stock = new() { ["metals"] = 100 } };
        var order = Guid.NewGuid();
        Assert.True(depot.Reserve(order, new() { ["metals"] = 80 }, []));
        Assert.False(depot.TryChange([new("metals", -15), new("metals", -15)]));
        Assert.Equal(100, depot.Stock["metals"]);
        Assert.Equal(20, depot.Available("metals"));
    }

    [Fact]
    public void ProcessingUsesLocalStoresAndReroutesWhenTheDestinationFails()
    {
        var agency = Create();
        var body = agency.Body("earth");
        var warehouse = new Inventory { Hex = Home, Stock = new() { ["ore"] = 6 } };
        body.Warehouses.Add(Guid.NewGuid(), warehouse);
        body.Depot.Stock["ore"] = 4;
        var order = new ProductionOrder(Guid.NewGuid(), 0);
        order.Advance(body.Depot, 1, body);
        Assert.Equal(0, body.Total("ore"));
        Assert.Single(body.Depot.Holds);
        body.Depot.Accessible = false;
        order.Advance(body.Depot, 1, body);
        Assert.Equal(ProductionStage.Completed, order.Stage);
        Assert.Equal(8, warehouse.Stock["metals"]);
        Assert.Empty(body.Depot.Holds);
        Assert.Empty(order.Buffer);
    }

    [Fact]
    public void EarthPurchaseFundsLunarIndustryAndLocalRepairs()
    {
        using var earth = new Fixture("earth");
        using var moon = new Fixture("moon");
        using var home = earth.Open();
        using var remote = moon.Open();
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = BakeFingerprint.From(home.Manifest),
            ["moon"] = BakeFingerprint.From(remote.Manifest)
        });
        var region = (ulong)moon.Region;
        var tile = remote.GetRegion(region);
        var landing = (ulong)tile.Cells[moon.CenterOrdinal];
        var origin = (ulong)home.GetRegion((ulong)earth.Region).Cells[earth.CenterOrdinal];
        var miner = MakeDef("regolith_miner", powerKw: 15) with
        {
            Cost = new Dictionary<string, double> { ["metals"] = 20 }
        };
        var smelter = MakeDef("smelter", powerKw: 100) with
        {
            Cost = new Dictionary<string, double> { ["metals"] = 30 }
        };
        var power = MakeDef("test_generator", powerKw: -120);
        var outpost = moon.CreateCampaign(remote, miner, smelter, power);
        var terrestrial = earth.CreateCampaign(home);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState>
        {
            ["moon"] = outpost, ["earth"] = terrestrial
        });
        Assert.True(terrestrial.FoundDepot(home.GetRegion((ulong)earth.Region), earth.CenterOrdinal));
        Assert.False(outpost.TryPlace(miner, tile, moon.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(agency.Purchase(origin, Terminal.Rail, "module", 1));
        double afterPurchase = agency.Credits;
        sim.Advance(24);
        Assert.Equal(0, agency.Body("earth").Depot.Available("module"));
        Assert.Equal(ShipmentStage.Unloading, Assert.Single(agency.Shipments).Stage);
        sim.Advance(.75);
        Assert.Equal(afterPurchase, agency.Credits);
        Assert.True(agency.ScheduleCargo("earth", "moon", landing, new() { ["metals"] = 50, ["module"] = 1 }));
        var eta = Assert.Single(agency.Shipments).Arrival;
        double afterBooking = agency.Credits;
        sim.Advance(eta - agency.GameTimeHours + .25);
        Assert.Equal(afterBooking, agency.Credits);
        var body = agency.Body("moon");
        Assert.Equal(landing, body.Depot.Hex);
        Assert.True(outpost.TryPlace(miner, tile, moon.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(outpost.TryPlace(smelter, tile, moon.CenterOrdinal, new(1, 0)).Success);
        Assert.True(outpost.TryPlace(power, tile, moon.CenterOrdinal, new(0, 1)).Success);
        var factory = outpost.Buildings(region).Single(b => b.DefId == smelter.Id);
        sim.Advance(6);
        foreach (var recipe in new[] { 0, 2, 3, 2, 3 })
        {
            body.Orders[factory.Id] = new(factory.Id, recipe);
            sim.Advance(Recipe.Catalogue[recipe].Hours);
            Assert.Equal(ProductionStage.Completed, body.Orders[factory.Id].Stage);
        }
        Assert.Equal(4, body.Total("spare_parts"));
        Assert.True(outpost.TryDamageBuilding(region, factory.Id, FailureCatalogue.PowerSurgeId, .5).Success);
        Assert.True(outpost.TryStartRepair(region, factory.Id).Success);
        Assert.Equal(1, body.Total("spare_parts"));
        Assert.Equal(200, agency.Body("earth").Total("metals"));
    }
}

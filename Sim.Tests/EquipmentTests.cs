using System.Text.Json.Nodes;
using Sim.Campaign;
using Sim.Mission;
using Sim.Site;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class EquipmentTests
{
    [Fact]
    public void RemoteFactoryEngineCannotBeUsedUntilUnloadedAndKeepsIdentityAcrossResume()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var a = (ulong)tile.Cells[fixture.CenterOrdinal];
        var b = (ulong)tile.Cells[fixture.NeighborOrdinals.First()];
        var fingerprint = BakeFingerprint.From(world.Manifest);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = fingerprint });
        var body = agency.Body("earth");
        body.Depot.Hex = b;
        body.Outposts[a] = new Inventory { Hex = a, Stock = { ["metals"] = 100, ["chemicals"] = 20 } };
        var factory = MakeDef(EngineFactoryState.BuildingId);
        var state = fixture.CreateCampaign(world, factory);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var plant = Assert.Single(state.Buildings(region)).Id;
        const string design = ContractCatalogue.Xlr11PresetId;
        Assert.True(state.TryInstallEngineTooling(region, plant, design, out _));
        Assert.True(state.TryQueueEngine(region, plant, design, out _));
        Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Tank, "small_tank", 1, true, out _, a));
        Assert.True(agency.TryQueuePart("earth", ProducedPartKind.Tank, "small_tank", 1, true, out _, b));
        sim.Advance(24);
        Assert.Equal(24, Assert.Single(body.PartOrders).RemainingHours);
        Assert.Equal(1, body.Counts(EquipmentKind.Tank, a)["small_tank"]);
        agency.AdvanceProduction(24, _ => true);
        var engine = Assert.Single(body.StoredAt(a), u => u.Kind == EquipmentKind.Engine);
        Assert.Empty(body.EngineInventory);
        VehicleStageAssembly[] stages = [new(design, 1, "small_tank", 1, 100)];
        Assert.False(agency.TryAssembleLauncher("earth", "B", stages, out _, out _, b));
        Assert.True(state.TryAcceptContract(ContractCatalogue.Xlr11OrderId).Success);
        var contract = Assert.Single(state.ActiveContracts).Id;
        Assert.False(state.TryDeliverContract(contract, hex: b).Success);
        var rover = new RoverState { LocationHex = a, LocationRegion = region, DefId = RoverCatalogue.Mk1.Id };
        state.Meta.Rovers.Add(rover);
        var dispatch = state.ShipEquipment(rover.Id, region, b, engine.Id);
        Assert.True(dispatch.Success, dispatch.Message);
        Assert.False(state.ShipEquipment(rover.Id, region, b, engine.Id).Success);
        Assert.False(state.TryDeliverContract(contract, hex: a).Success);
        Assert.False(agency.TryAssembleLauncher("earth", "A", stages, out _, out _, a));
        Assert.False(agency.TryAssembleLauncher("earth", "B", stages, out _, out _, b));
        Assert.False(agency.TryQualifyEngine("earth", design, out _, a));

        var root = new AgencyCampaignStore(Path.Combine(fixture.Root, "agency"));
        var shard = new CampaignStore(Path.Combine(fixture.Root, "body"));
        agency.CaptureFromBodyMeta("earth", state.Meta);
        root.Save(agency);
        shard.SaveMeta(state.Meta, fingerprint);
        var resumed = root.Load(agency.Fingerprints);
        var local = resumed.Body("earth");
        var restored = fixture.CreateCampaign(world, factory);
        restored.RestoreMeta(shard.LoadMeta(fingerprint));
        var clock = new AgencySimulation(resumed, new Dictionary<string, CampaignState> { ["earth"] = restored });
        Assert.False(resumed.TryAssembleLauncher("earth", "B", stages, out _, out _, b));
        clock.Advance(rover.ArrivalGameHour!.Value - resumed.GameTimeHours + 1);
        Assert.Empty(local.Surface);
        var delivered = Assert.Single(local.StoredAt(b), u => u.Kind == EquipmentKind.Engine);
        Assert.Equal(engine.Id, delivered.Id);
        var hold = Guid.NewGuid();
        Assert.True(local.Depot.Reserve(hold, new() { ["chemicals"] = 15 }, []));
        Assert.False(resumed.TryAssembleLauncher("earth", "B", stages, out _, out _, b));
        Assert.Equal(EquipmentStatus.Stored, delivered.Status);
        Assert.True(local.Depot.Release(hold));
        Assert.True(resumed.TryAssembleLauncher("earth", "B", stages, out var launcher, out var reason, b), reason);
        Assert.Equal(12, local.Depot.Stock["chemicals"]);
        Assert.False(restored.ShipEquipment(rover.Id, region, a, engine.Id).Success);
        Assert.False(restored.TryDeliverContract(contract, hex: b).Success);
        Assert.True(resumed.TryQueuePart("earth", ProducedPartKind.Payload, "survey_probe", 1, true, out _, b));
        resumed.AdvanceProduction(48, _ => true);
        Assert.False(resumed.TryIntegratePayload("earth", launcher!.Id, "survey_probe", out _, hex: a));
        Assert.True(resumed.TryIntegratePayload("earth", launcher.Id, "survey_probe", out _, hex: b));
        Assert.Equal(launcher.Id, Assert.Single(local.Equipment, u => u.Kind == EquipmentKind.Payload).ParentId);
        root.Save(resumed);
        var installed = root.Load(agency.Fingerprints).Body("earth").Equipment.Single(u => u.Id == engine.Id);
        Assert.Equal(launcher!.Id, installed.ParentId);
        Assert.Equal(design, installed.DesignId);
        Assert.Equal(["Produced", "Loaded", "Unloaded", "Installed"], installed.History.Select(e => e.Action));
    }

    [Fact]
    public void TestRocketCarriesItsEngineAndDisassemblyReturnsTheSameSerialForDelivery()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var a = (ulong)tile.Cells[fixture.CenterOrdinal];
        var b = (ulong)tile.Cells[fixture.NeighborOrdinals.First()];
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        body.Depot.Hex = a;
        const string design = ContractCatalogue.Xlr11PresetId;
        body.EngineInventory[design] = 1;
        var state = fixture.CreateCampaign(world);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        var rover = new RoverState { LocationHex = a, LocationRegion = region, DefId = RoverCatalogue.Mk1.Id };
        state.Meta.Rovers.Add(rover);
        Assert.True(state.TryAssembleRocket(design, 100, 100, .3, out var rocket, out var reason, a), reason);
        var engine = Assert.Single(body.Equipment, u => u.Kind == EquipmentKind.Engine);
        Assert.Equal(rocket!.Id, engine.ParentId);
        Assert.False(state.ShipEquipment(rover.Id, region, b, engine.Id).Success);
        var result = state.ShipEquipment(rover.Id, region, b, rocket.Id);
        Assert.True(result.Success, result.Message);
        Assert.False(state.TryDisassembleRocket(rocket.Id, out _, a));
        Assert.False(state.TryDisassembleRocket(rocket.Id, out _, b));
        sim.Advance(rover.ArrivalGameHour!.Value + 1);
        Assert.False(state.TryDisassembleRocket(rocket.Id, out _, a));
        Assert.True(state.TryDisassembleRocket(rocket.Id, out _, b));
        Assert.Same(engine, Assert.Single(body.StoredAt(b)));
        Assert.True(state.TryAcceptContract(ContractCatalogue.Xlr11OrderId).Success);
        Assert.True(state.TryDeliverContract(Assert.Single(state.ActiveContracts).Id, hex: b).Success);
        Assert.Equal(EquipmentStatus.Delivered, engine.Status);
        Assert.Empty(body.StoredAt(b));
    }

    [Fact]
    public void LegacyStockMigratesOnceAndInvalidSerialsCannotBeOverwritten()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var store = new AgencyCampaignStore(Path.Combine(fixture.Root, "slot"));
        store.Save(agency);
        var json = JsonNode.Parse(File.ReadAllText(store.MetaPath))!;
        var state = json["state"]!;
        state.AsObject().Remove("equipmentVersion");
        var earth = state["bodies"]!["earth"]!;
        earth.AsObject().Remove("equipment");
        earth["engineInventory"]!["custom-v3"] = 2;
        File.WriteAllText(store.MetaPath, json.ToJsonString());
        var upgraded = store.Load(agency.Fingerprints);
        var engines = upgraded.Body("earth").StoredAt(0).ToArray();
        Assert.Equal(2, engines.Length);
        Assert.All(engines, u => Assert.Equal("custom-v3", u.DesignId));
        store.Save(upgraded);
        Assert.Equal(engines.Select(u => u.Id), store.Load(agency.Fingerprints).Body("earth").Equipment.Select(u => u.Id));
        json = JsonNode.Parse(File.ReadAllText(store.MetaPath))!;
        json["state"]!["equipmentVersion"] = 2;
        File.WriteAllText(store.MetaPath, json.ToJsonString());
        Assert.Throws<InvalidDataException>(() => store.Save(upgraded));
        json["state"]!["equipmentVersion"] = 1;
        var units = json["state"]!["bodies"]!["earth"]!["equipment"]!;
        units[1]!["id"] = engines[0].Id;
        var corrupt = json.ToJsonString();
        File.WriteAllText(store.MetaPath, corrupt);
        Assert.Throws<InvalidDataException>(() => store.Save(upgraded));
        Assert.Equal(corrupt, File.ReadAllText(store.MetaPath));
    }
}

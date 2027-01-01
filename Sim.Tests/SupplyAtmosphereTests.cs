using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyAtmosphereTests
{
    private const string Gas = "co2_scrubbed";
    private static BuildingDef Collector => BuildingCatalogue.RegistryFor("mars")[BuildingCatalogue.Co2Collector];

    [Fact]
    public void MartianCollectorSuppliesMethaneByRoverWithoutConsumingASeam()
    {
        using var fixture = new Fixture("mars");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var source = (ulong)fixture.Cells[fixture.CenterOrdinal];
        int neighbor = fixture.NeighborOrdinals.First();
        var target = (ulong)fixture.Cells[neighbor];
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["mars"] = BakeFingerprint.From(world.Manifest) });
        agency.RngState = agency.RngSeed = (ulong)Enumerable.Range(1, 100).First(seed =>
            EnvironmentalCatalogue.ForDay("mars", (ulong)seed, 1, out _) == null);
        var body = agency.Body("mars");
        body.Depot.Hex = source;
        Assert.True(body.Depot.TryChange(new Dictionary<string, double> { ["metals"] = 15, ["electronics"] = 3, ["chemicals"] = 2 }));
        var mill = MakeDef("synthesis", powerKw: 2);
        var state = new CampaignState(world, new BuildingRegistry(new[] { Collector, mill })) { Reliability = new(0) };
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["mars"] = state });
        Assert.True(state.TryPlace(Collector, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        sim.Advance(Collector.BuildTimeHours);
        var unit = Assert.Single(state.Buildings(region));
        Assert.Equal(0, body.Total(Gas));
        sim.Advance(.25);
        Assert.Equal("Local power deficit", unit.StatusReason);
        Assert.Equal(2, body.Total("chemicals"));
        Assert.Equal(0, body.Total(Gas));
        body.Grid.Batteries[source] = new Battery { MaxKw = 5, EnergyKwh = 20, CapacityKwh = 20, Efficiency = 1 };
        var credits = agency.Credits;
        sim.Advance(4);
        Assert.Equal(1000, body.Total(Gas));
        Assert.Equal(0, body.Grid.Batteries[source].EnergyKwh);
        Assert.Equal(1.8, body.Total("chemicals"), 8);
        Assert.Equal(credits - 48, agency.Credits, 6);
        Assert.Empty(body.Deposits);
        Assert.Equal(1000, body.Ledger.History.Where(m => m.Reason == MaterialReason.Atmosphere &&
            m.Order == unit.Id && m.Resource == Gas).Sum(m => m.Delta));
        var rover = new RoverState { DefId = RoverCatalogue.Mk1Id, LocationHex = source,
            LocationRegion = region, SpeedKmh = 20 };
        state.Meta.Rovers.Add(rover);
        Assert.True(state.Ship(rover.Id, region, target, Gas, 1000).Success);
        Assert.Equal(1000, rover.Cargo[Gas]);
        var travelTicks = Math.Ceiling((rover.ArrivalGameHour!.Value - agency.GameTimeHours) / .25);
        sim.Advance(travelTicks * .25);
        Assert.NotNull(Assert.Single(body.Surface).UnloadHour);
        Assert.Equal(0, body.At(target)!.Available(Gas));
        sim.Advance(.25);
        Assert.Empty(body.Surface);
        var store = body.At(target)!;
        Assert.Equal(1000, store.Available(Gas));
        Assert.True(store.TryChange(new Dictionary<string, double> { ["hydrogen"] = 4000 }));
        Assert.True(state.TryPlace(mill, tile, neighbor, LocalGrid.Center).Success);
        body.Grid.Batteries[target] = new Battery { CapacityKwh = 10, MaxKw = 2, EnergyKwh = 10 };
        var id = state.Buildings(region).Single(b => b.DefId == "synthesis").Id;
        state.UnlockTech("electrochemistry");
        body.Orders[id] = new(id, Array.FindIndex(Recipe.Catalogue, r => r.Name == "Methane"));
        sim.Advance(2);
        Assert.Equal(ProductionStage.Completed, body.Orders[id].Stage);
        Assert.Equal(0, body.Total(Gas));
        Assert.Equal(1000, store.Available("methane"));
        Assert.Equal(1.61, store.Available("water"));
        Assert.Equal(0, body.Ledger.Balances[Gas].Expected);
        var root = new AgencyCampaignStore(Path.Combine(fixture.Root, "agency"));
        root.Save(agency);
        Assert.Equal(1000, root.Load(agency.Fingerprints).Body("mars").Total("methane"));
    }

    [Theory]
    [InlineData("mars", StorageKind.General, "No compatible gas capacity")]
    [InlineData("mars", StorageKind.All, "No compatible gas capacity")]
    [InlineData("moon", StorageKind.All, "Martian atmosphere required")]
    public void WrongBodyOrUnavailableTankCannotCreateGas(string key, StorageKind storage, string reason)
    {
        Assert.False(BuildingCatalogue.RegistryFor("moon").TryGet(Collector.Id, out _));
        using var fixture = new Fixture(key);
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var site = (ulong)fixture.Cells[fixture.CenterOrdinal];
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { [key] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body(key);
        body.Depot.Hex = (ulong)fixture.Cells[fixture.NeighborOrdinals.First()];
        var tank = new Inventory { Hex = site, Storage = storage, MaxLitres = 2 };
        body.Outposts[site] = tank;
        Assert.True(tank.TryChange(new Dictionary<string, double> { ["chemicals"] = 1 }));
        var hold = Guid.NewGuid();
        if (key == "mars" && storage == StorageKind.All)
            Assert.True(tank.Reserve(hold, [], new() { [Gas] = 200 }));
        body.Grid.Batteries[site] = new Battery { CapacityKwh = 20, MaxKw = 5, EnergyKwh = 20 };
        // Inject the same definition even on the Moon to exercise the runtime gate.
        var def = Collector with { Cost = new Dictionary<string, double>(), BuildTimeHours = 0 };
        var state = fixture.CreateCampaign(world, def);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { [key] = state });
        Assert.True(state.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        sim.Advance(.5);
        var unit = Assert.Single(state.Buildings(region));
        Assert.Equal(reason, unit.StatusReason);
        Assert.Equal(0, body.Total(Gas));
        Assert.Empty(body.Deposits);
        Assert.Equal(20, body.Grid.Batteries[site].EnergyKwh);
        Assert.Equal(0, state.InspectPower().DemandKw);
        if (key != "mars" || storage != StorageKind.All) return;
        tank.Release(hold);
        var service = Guid.NewGuid();
        Assert.True(tank.Reserve(service, new() { ["chemicals"] = 1 }, []));
        sim.Advance(.25);
        Assert.StartsWith("Collector service", unit.StatusReason);
        Assert.Equal(0, body.Total(Gas));
        tank.Release(service);
        sim.Advance(.25);
        Assert.Equal(62.5, body.Total(Gas));
        Assert.Equal(BuildingStatus.Operational, unit.Status);
        Assert.True(tank.TryChange(new Dictionary<string, double> { [Gas] = 130 }));
        sim.Advance(.25);
        Assert.Equal("No compatible gas capacity", unit.StatusReason);
        Assert.Equal(192.5, body.Total(Gas));
    }
}

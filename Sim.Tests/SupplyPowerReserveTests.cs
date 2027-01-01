using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyPowerReserveTests
{
    [Fact]
    public void ReservePausesBatchesStorageAndRadioUntilRechargeWithoutChangingManualPause()
    {
        using var s = new Station();
        var grid = s.Body.Grid;
        var cell = grid.Batteries[s.Home];
        var order = s.Body.Orders[s.Mill.Id];
        Assert.True(s.State.SetPowerReserve(s.Office.Id, new(20, 40, 0)).Success);
        s.Sim.Advance(.25);
        Assert.Equal(ProductionStage.InProgress, order.Stage);
        var hours = order.Hours;
        var balance = s.Body.Depot.Available("metals");
        Assert.True(s.Body.Transfer(s.Store.Id, "metals", 5, true));
        Assert.True(s.State.HasSurfaceLink(s.Region));
        cell.EnergyKwh = 15;
        s.Sim.Advance(.25);
        Assert.Equal(1, cell.RestrictedFrom);
        Assert.Equal("SOM power reserve", s.Mill.StatusReason);
        Assert.Equal(BuildingStatus.Operational, s.Life.Status);
        Assert.False(s.State.HasSurfaceLink(s.Region));
        Assert.False(s.Body.Transfer(s.Store.Id, "metals", 5, false));
        Assert.Equal(ReserveReason.LowCharge, Assert.Single(grid.Decisions).Reason);
        cell.EnergyKwh = 31;
        s.Sim.Advance(.5);
        Assert.Equal(hours, order.Hours);
        Assert.Equal(2, order.Buffer["metals"]);
        Assert.Single(grid.Decisions);
        var root = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        root.Save(s.Agency);
        var restored = root.Load(s.Agency.Fingerprints).Body("earth").Grid;
        Assert.Equal(1, restored.Batteries[s.Home].RestrictedFrom);
        Assert.Equal(grid.Decisions.Single(), restored.Decisions.Single());
        var shard = new CampaignStore(Path.Combine(s.Fixture.Root, "shard"));
        shard.SaveRegion(s.Region, s.State.Buildings(s.Region));
        var loaded = new CampaignState(s.World, s.State.Registry);
        loaded.InstallRegion(shard.LoadRegion(s.Region), s.World.GetRegion(s.Region));
        Assert.Equal(new PowerReserve(20, 40, 0), loaded.BudgetFor(s.Office.Id)!.Power);

        s.Pause(s.Source, false);
        s.Sim.Advance(2);
        Assert.Null(cell.RestrictedFrom);
        Assert.Equal(ReserveReason.Recharged, grid.Decisions.Last().Reason);
        Assert.Equal(2, grid.Decisions.Count);
        Assert.True(s.State.HasSurfaceLink(s.Region));
        Assert.True(s.Body.Transfer(s.Store.Id, "metals", 5, false));
        Assert.Equal(balance, s.Body.Depot.Available("metals"));
        Assert.Equal(ProductionStage.Completed, order.Stage);
        Assert.True(s.Manual.Paused);
    }

    [Fact]
    public void CrossSiteLoadsRespectProtectedPriorityAndOnlyWorkingAuthorizedOfficesControlReserves()
    {
        using var s = new Station();
        var grid = s.Body.Grid;
        var cell = grid.Batteries[s.Home];
        cell.EnergyKwh = 15;
        Assert.False(s.State.SetPowerReserve(s.Office.Id, new(40, 40, 1)).Success);
        Assert.True(s.State.SetPowerReserve(s.Office.Id, new()).Success);
        var prediction = s.State.ForecastPower(s.Remote)!;
        Assert.Equal(.25, prediction.Priorities[4].FirstShortageHour);
        Assert.Null(cell.RestrictedFrom);
        Assert.Empty(grid.Decisions);
        s.Sim.Advance(.25);
        Assert.Equal(2, cell.RestrictedFrom);
        Assert.True(s.State.HasSurfaceLink(s.Region));
        Assert.Equal(0, grid.Links.Single().FlowKw);
        grid.Priorities[s.RemoteLoad.Id] = 1;
        s.Sim.Advance(.25);
        Assert.True(grid.Links.Single().FlowKw > 0);
        grid.Priorities[s.RemoteLoad.Id] = 4;
        Assert.True(s.State.TryDismissSpecialist(s.Region, s.Office.Id).Success);
        s.Sim.Advance(.25);
        Assert.Null(cell.RestrictedFrom);
        Assert.Equal(ReserveReason.PolicyChanged, grid.Decisions.Last().Reason);
        Assert.True(grid.Links.Single().FlowKw > 0);
    }

    [Fact]
    public void ShedRadioDelaysAnEnrouteCarrierWithoutDroppingItsCargo()
    {
        using var s = new Station();
        var rover = new RoverState { DefId = RoverCatalogue.Mk1Id, LocationHex = s.Home,
            LocationRegion = s.Region, SpeedKmh = 8 };
        s.State.Meta.Rovers.Add(rover);
        Assert.True(s.State.Ship(rover.Id, s.Region, s.Remote, "metals", 5).Success);
        var eta = rover.ArrivalGameHour!.Value;
        Assert.True(s.State.SetPowerReserve(s.Office.Id, new(20, 40, 0)).Success);
        s.Body.Grid.Batteries[s.Home].EnergyKwh = 15;
        s.Sim.Advance(.5);
        Assert.Equal(eta + .5, rover.ArrivalGameHour!.Value, 7);
        Assert.Equal(5, rover.Cargo["metals"]);
        s.Pause(s.Source, false);
        s.Sim.Advance(eta + 3);
        Assert.Empty(s.Body.Surface);
        Assert.Equal(5, s.Body.At(s.Remote)!.Available("metals"));
    }

    [Fact]
    public void WholeLoadRejectedAboveItsFloorWaitsForRestart()
    {
        using var s = new Station();
        var cell = s.Body.Grid.Batteries[s.Home];
        Assert.True(s.State.SetPowerReserve(s.Office.Id, new()).Success);
        cell.EnergyKwh = 34.4;
        s.Sim.Advance(.25);
        Assert.True(cell.EnergyKwh > 100.0 / 3);
        Assert.Equal(4, cell.RestrictedFrom);
        cell.EnergyKwh = 39;
        s.Sim.Advance(.25);
        Assert.Equal("SOM power reserve", s.RemoteLoad.StatusReason);
        Assert.Single(s.Body.Grid.Decisions);
    }

    [Fact]
    public void LowerPriorityTiersShedEarlierAndRevocationReleasesAllLoads()
    {
        using var s = new Station();
        var cell = s.Body.Grid.Batteries[s.Home];
        Assert.True(s.State.SetPowerReserve(s.Office.Id, new()).Success);
        cell.EnergyKwh = 33;
        s.Sim.Advance(.25);
        Assert.Equal(4, cell.RestrictedFrom);
        Assert.Equal("SOM power reserve", s.RemoteLoad.StatusReason);
        Assert.NotEqual("SOM power reserve", s.Mill.StatusReason);
        cell.EnergyKwh = 26;
        s.Sim.Advance(.25);
        Assert.Equal(3, cell.RestrictedFrom);
        Assert.Equal("SOM power reserve", s.Mill.StatusReason);
        Assert.True(s.State.SetPowerReserve(s.Office.Id, null).Success);
        s.Sim.Advance(.25);
        Assert.Equal(BuildingStatus.Operational, s.RemoteLoad.Status);
        Assert.Null(cell.RestrictedFrom);
    }

    private sealed class Station : IDisposable
    {
        public readonly Fixture Fixture = new("earth");
        public readonly BodyWorld World;
        public readonly AgencyCampaign Agency;
        public readonly AgencyBodyState Body;
        public readonly CampaignState State;
        public readonly AgencySimulation Sim;
        public readonly ulong Region, Home, Remote;
        public readonly BuildingInstance Office, Source, Mill, Life, Store, Manual, RemoteLoad;
        public Station()
        {
            World = Fixture.Open();
            Region = (ulong)Fixture.Region;
            var tile = World.GetRegion(Region);
            Home = (ulong)Fixture.Cells[Fixture.CenterOrdinal];
            int neighbor = Fixture.NeighborOrdinals.First();
            Remote = (ulong)Fixture.Cells[neighbor];
            Agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(World.Manifest) });
            Body = Agency.Body("earth");
            var defs = new[] { MakeDef(CampaignState.LargeHabitat), MakeDef("generator", powerKw: -20),
                MakeDef("workshop", powerKw: 1) with { Category = BuildingCategory.Production },
                MakeDef("life", powerKw: 1) with { Category = BuildingCategory.LifeSupport },
                MakeDef("storage_warehouse", powerKw: 1), MakeDef("manual", powerKw: 1),
                MakeDef("comms_relay", powerKw: 1), MakeDef("remote", powerKw: 1) };
            State = new CampaignState(World, new BuildingRegistry(defs)) { Reliability = new(0) };
            Sim = new(Agency, new Dictionary<string, CampaignState> { ["earth"] = State });
            foreach (var (def, cell) in defs.Zip(LocalGrid.Cells))
                Assert.True(State.TryPlace(def, tile, def.Id == "remote" ? neighbor : Fixture.CenterOrdinal, cell).Success);
            var b = State.Buildings(Region);
            (Office, Source, Mill, Life, Store, Manual, RemoteLoad) = (b[0], b[1], b[2], b[3], b[4], b[5], b[7]);
            Assert.True(State.TryUpgradeHabitat(Region, Office.Id).Success);
            Assert.True(State.TryHireAdministrator(Region, Office.Id).Success);
            Body.Grid.Batteries[Home] = new Battery { MaxKw = 30, CapacityKwh = 100, EnergyKwh = 80, Efficiency = 1 };
            Assert.True(Body.Grid.Connect(Home, Remote));
            State.UnlockTech("fabrication");
            Assert.True(State.QueueBatch(Region, Mill.Id, Recipe.Catalogue[2]));
            Pause(Manual, true);
            Pause(Source, true);
        }
        public void Pause(BuildingInstance b, bool value) =>
            Assert.True(State.TrySetPaused(World.GetRegion(Region), Fixture.CenterOrdinal, b.LocalCenter, value, out _));

        public void Dispose()
        {
            World.Dispose();
            Fixture.Dispose();
        }
    }
}

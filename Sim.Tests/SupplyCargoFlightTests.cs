using H3;
using Sim.Campaign;
using Sim.Hex;
using Sim.Mission;

namespace Sim.Tests;

public class SupplyCargoFlightTests
{
    private static readonly ulong Home = (ulong)HexGrid.FromLatLon(52, 21, 6);
    private static readonly ulong Away = (ulong)HexGrid.Neighbors(new H3Index(Home))[0];
    private static readonly LaunchComplex Open = new(true, 12, 2500000, new HashSet<string> { "launch_hangar" });
    private static readonly Dictionary<string, double> Load = new() { ["ore"] = 50 };

    private static AgencyCampaign Create(string from, string to)
    {
        var agency = AgencyCampaign.Create(new[] { from, to }.ToDictionary(k => k,
            k => new BakeFingerprint(k, 6, 3, 41162, k)));
        agency.FreightSite = (_, _) => Open;
        agency.UnlockedTechs.UnionWith(["lunar_launchers", "deep_space_comms"]);
        agency.Body(to).Depot.Hex = Away;
        var body = agency.Body(from);
        body.Depot.Hex = Home;
        body.Stockpile.Clear();
        body.Stockpile["metals"] = 100;
        body.Stockpile["chemicals"] = 5000;
        body.Stockpile["ore"] = 500;
        Assemble(agency, from);
        return agency;
    }

    private static Guid Assemble(AgencyCampaign agency, string from)
    {
        var body = agency.Body(from);
        var design = LunarLauncherTemplates.Freighter;
        foreach (var stage in design)
        {
            body.EngineInventory[stage.EnginePresetId] = body.EngineInventory.GetValueOrDefault(stage.EnginePresetId) + stage.EngineCount;
            body.TankInventory[stage.TankPartId!] = body.TankInventory.GetValueOrDefault(stage.TankPartId!) + stage.TankCount;
        }
        Assert.True(agency.TryAssembleLauncher(from, "Freighter", design, out var launcher, out var reason), reason);
        return launcher!.Id;
    }

    private static AgencyCampaign Reload(AgencyCampaign agency)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(dir.FullName);
            store.Save(agency);
            var result = store.Load(agency.Fingerprints);
            result.FreightSite = agency.FreightSite;
            return result;
        }
        finally { dir.Delete(true); }
    }

    private static void At(AgencyCampaign agency, double hour)
    {
        agency.GameTimeHours = hour;
        agency.AdvanceSupply();
    }

    [Theory]
    [InlineData("earth", "moon")]
    [InlineData("earth", "mars")]
    [InlineData("mars", "earth")]
    [InlineData("moon", "earth")]
    [InlineData("moon", "mars")]
    [InlineData("mars", "moon")]
    public void ActualAssemblyCanFlyOnceAndRejectsOverload(string from, string to)
    {
        var a = Create(from, to);
        var body = a.Body(from);
        var id = body.Launchers.Single().Id;
        var before = a.Credits;
        var q = a.QuoteFlight(from, to, Away, id, Load);
        Assert.True(q.Allowed, $"{q.IdealMps} m/s · {q.WetKg} kg · {string.Join(" ", q.Blockers)}");
        Assert.False(a.BookFlight(from, to, Away, id, new() { ["ore"] = 2001 }));
        Assert.False(a.BookFlight(from, to, Away, id, new() { ["hydrogen"] = 900000 }));
        Assert.False(a.BookFlight(from, to, Away, id, Load, q.Cost - 1));
        Assert.Empty(body.Depot.Holds);
        Assert.Equal(before, a.Credits);
        Assert.True(a.BookFlight(from, to, Away, id, Load));
        Assert.False(a.BookFlight(from, to, Away, id, Load));
        Assert.False(body.VehicleAt(id, Home));
        var s = Assert.Single(a.Shipments);
        At(a, s.Departure);
        Assert.Equal(CargoPhase.Flying, s.Flight!.Phase);
        At(a, s.Arrival);
        a.AdvanceSupply();
        Assert.Single(a.Delivered);
        Assert.Equal(50, a.Body(to).Stockpile["ore"]);
        Assert.Equal(450, body.Stockpile["ore"]);
        Assert.True(body.Launchers.Single().Launched);
        Assert.Equal(before - q.Cost, a.Credits);
    }

    [Fact]
    public void MissingResearchOrSiteIsFreeAndCancellationReleasesAllHolds()
    {
        var a = Create("earth", "moon");
        var body = a.Body("earth");
        var id = body.Launchers.Single().Id;
        var before = a.Credits;
        a.UnlockedTechs.Clear();
        Assert.False(a.BookFlight("earth", "moon", Away, id, Load));
        a.UnlockedTechs.Add("lunar_launchers");
        a.FreightSite = (_, _) => Open with { Operational = false };
        Assert.False(a.BookFlight("earth", "moon", Away, id, Load));
        a.FreightSite = (_, _) => Open;
        Assert.Equal(before, a.Credits);
        Assert.True(a.BookFlight("earth", "moon", Away, id, Load));
        a = Reload(a);
        Assert.True(a.CancelShipment(a.Shipments.Single().Id));
        Assert.True(a.Body("earth").VehicleAt(id, Home));
        Assert.Equal(before, a.Credits);
        Assert.All(a.Bodies.Values, b => Assert.Empty(b.Depot.Holds));
    }

    [Fact]
    public void MissedWindowAndRestartKeepPhysicalCargoAndChargeOnce()
    {
        var a = Create("earth", "moon");
        var body = a.Body("earth");
        var fuel = body.Stockpile["chemicals"];
        Assert.True(a.BookFlight("earth", "moon", Away, body.Launchers.Single().Id, Load));
        var s = a.Shipments.Single();
        var cost = a.Credits;
        At(a, 2);
        Assert.Equal(CargoPhase.Handling, s.Flight!.Phase);
        Assert.False(a.CancelShipment(s.Id));
        var first = s.Departure;
        body.Depot.Accessible = false;
        At(a, first);
        Assert.True(s.Departure > first);
        Assert.Equal(1, s.Flight.MissedWindows);
        a = Reload(a);
        a.Body("earth").Depot.Accessible = true;
        At(a, s.Departure);
        At(a, s.Arrival);
        a = Reload(a);
        a.AdvanceSupply();
        Assert.Equal(cost, a.Credits);
        Assert.Equal(fuel - AgencyCampaign.DescentFuel(Load), a.Body("earth").Stockpile["chemicals"]);
        Assert.Equal(450, a.Body("earth").Stockpile["ore"]);
        Assert.Equal(50, a.Body("moon").Stockpile["ore"]);
        Assert.Single(a.Delivered);
    }

    private static AgencyCampaign InOrbit()
    {
        var a = Create("earth", "moon");
        Assert.True(a.BookFlight("earth", "moon", Away, a.Body("earth").Launchers.Single().Id, Load));
        var s = a.Shipments.Single();
        At(a, s.Departure);
        a.FreightSite = (_, _) => Open with { Operational = false };
        At(a, s.Arrival);
        Assert.Equal(CargoPhase.Orbit, s.Flight!.Phase);
        return Reload(a);
    }

    [Fact]
    public void OrbitHoldsOriginalDestinationUntilDiversionAndLandedCargoWaitsForRoom()
    {
        var a = InOrbit();
        var s = a.Shipments.Single();
        var moon = a.Body("moon");
        var alternate = new Inventory { Hex = Home };
        moon.Outposts.Add(Home, alternate);
        Assert.False(a.DivertFlight(s.Id, Home));
        a.FreightSite = (_, _) => Open;
        var q = a.QuoteDiversion(s.Id, Home);
        Assert.Null(q.Blocked);
        Assert.NotEmpty(moon.Depot.Holds);
        Assert.Empty(alternate.Holds);
        var before = a.Credits;
        Assert.True(a.DivertFlight(s.Id, Home));
        Assert.False(a.DivertFlight(s.Id, Home));
        Assert.Equal(before - q.Cost, a.Credits);
        Assert.Empty(moon.Depot.Holds);
        alternate.CapacityFraction = 0;
        At(a, s.Arrival);
        Assert.Equal(CargoPhase.Landed, s.Flight!.Phase);
        Assert.Empty(alternate.Stock);
        a = Reload(a);
        a.Body("moon").At(Home)!.CapacityFraction = 1;
        a.AdvanceSupply();
        a.AdvanceSupply();
        Assert.Equal(50, a.Body("moon").Total("ore"));
        Assert.Single(a.Delivered);
    }

    [Fact]
    public void EmergencyLandingWritesOffOnlyLostCargoOnce()
    {
        var a = InOrbit();
        var id = a.Shipments.Single().Id;
        Assert.True(a.EmergencyLanding(id));
        a = Reload(a);
        Assert.False(a.EmergencyLanding(id));
        a.AdvanceSupply();
        Assert.Equal(40, a.Body("moon").Total("ore"));
        Assert.Equal(10, a.Body("moon").Losses[id]["ore"]);
        Assert.Empty(a.Body("moon").Depot.Holds);
    }

    [Fact]
    public void StaffedOfficeRespectsFleetBudgetFillAndRevocation()
    {
        using var e = new SimulationTests.Fixture("earth");
        using var m = new SimulationTests.Fixture("moon");
        using var earth = e.Open();
        using var moon = m.Open();
        var a = Create("moon", "earth");
        var body = a.Body("earth");
        var site = body.Depot.Hex = (ulong)e.Cells[e.CenterOrdinal];
        var office = SimulationTests.MakeDef(CampaignState.LargeHabitat);
        var state = e.CreateCampaign(earth, office);
        var sim = new AgencySimulation(a, new Dictionary<string, CampaignState>
        {
            ["moon"] = m.CreateCampaign(moon), ["earth"] = state
        });
        a.FreightSite = (_, _) => Open;
        var region = (ulong)e.Region;
        Assert.True(state.TryPlace(office, earth.GetRegion(region), e.CenterOrdinal, Sim.Site.LocalGrid.Center).Success);
        var id = state.Buildings(region).Single().Id;
        Assert.True(state.TryUpgradeHabitat(region, id).Success);
        Assert.True(state.TryHireAdministrator(region, id).Success);
        Assert.True(state.SetDistrictPolicy(id, 100, false, false).Success);
        body.Stockpile.Remove("ore");
        var d = new Demand(site, "ore", 40, 40, 40, 0, 0) { AllowTransport = false };
        body.Demands.Add(d);
        var p = new FreightProfile("moon", "earth", site, "ore", 50, 200000, 24, 450)
            { LaunchSite = Home, MinimumFill = .8 };
        a.FreightProfiles.Add(p);
        sim.Advance(5);
        Assert.Empty(a.Shipments);
        Assert.True(state.SetDistrictPolicy(id, 200000, false, false).Success);
        sim.Advance(4);
        var s = Assert.Single(a.Shipments);
        Assert.Equal(40, s.Manifest["ore"]);
        Assert.Equal(0, state.Forecast(d).Needed);
        Assert.Equal(s.Cost, state.BudgetFor(id)!.Spent);
        a.FreightProfiles.Clear();
        sim.Advance(s.Departure - a.GameTimeHours);
        Assert.Equal(ShipmentStage.Scheduled, s.Stage);
        Assert.Contains("permission", s.Flight!.Delay);
        Assert.True(a.AssumeFlightControl(s.Id));
        sim.Advance(s.Departure - a.GameTimeHours);
        Assert.Equal(CargoPhase.Flying, s.Flight.Phase);
    }

    [Fact]
    public void CompetingDistrictsShareOneVehicleAndRespectLocalPadOutage()
    {
        using var e = new SimulationTests.Fixture("earth");
        using var m = new SimulationTests.Fixture("moon");
        using var r = new SimulationTests.Fixture("mars");
        using var earth = e.Open();
        using var moon = m.Open();
        using var mars = r.Open();
        var a = AgencyCampaign.Create(new[] { "earth", "moon", "mars" }.ToDictionary(k => k,
            k => new BakeFingerprint(k, 6, 3, 41162, k)));
        var hex = (ulong)e.Cells[e.CenterOrdinal];
        var region = (ulong)e.Region;
        var pad = SimulationTests.MakeDef("landing_pad");
        var hangar = SimulationTests.MakeDef("launch_hangar");
        var office = SimulationTests.MakeDef(CampaignState.LargeHabitat);
        var states = new Dictionary<string, CampaignState>
        {
            ["earth"] = e.CreateCampaign(earth, pad, hangar),
            ["moon"] = m.CreateCampaign(moon, pad, office),
            ["mars"] = r.CreateCampaign(mars, pad, office)
        };
        a.UnlockedTechs.UnionWith(["lunar_launchers", "deep_space_comms"]);
        var sim = new AgencySimulation(a, states);
        foreach (var world in new[] { earth, moon, mars })
        {
            var key = world.BodyKey;
            var state = states[key];
            var store = a.Body(key).Depot;
            store.Hex = hex;
            var tile = world.GetRegion(region);
            Assert.True(state.TryPlace(pad, tile, e.CenterOrdinal, Sim.Site.LocalGrid.Center).Success);
            Assert.True(state.TryPlace(key == "earth" ? hangar : office, tile, e.CenterOrdinal, new(1, 0)).Success);
            if (key == "earth") continue;
            var id = state.Buildings(region).Last().Id;
            Assert.True(state.TryUpgradeHabitat(region, id).Success);
            Assert.True(state.TryHireAdministrator(region, id).Success);
            Assert.True(state.SetDistrictPolicy(id, 200000, false, false).Success);
            a.Body(key).Demands.Add(new(hex, "ore", 50, 50, 50, 0, 0));
            a.FreightProfiles.Add(new("earth", key, hex, "ore", 50, 200000, 24, 0) { LaunchSite = hex });
        }
        var source = a.Body("earth");
        source.Stockpile["chemicals"] = 5000;
        source.Stockpile["ore"] = 100;
        Assemble(a, "earth");
        var funds = a.Credits;
        sim.Advance(6);
        var order = Assert.Single(a.Shipments);
        var payroll = states.Values.SelectMany(state => state.Specialists).Sum(staff => staff.HourlySalary) * 6;
        Assert.Equal(funds - order.Cost - payroll, a.Credits);
        Assert.Equal(50, source.Depot.Available("ore"));
        Assert.Single(a.FreightProfiles, p => p.Review != null);
        var ground = states["earth"];
        var platform = ground.Buildings(region).First();
        Assert.True(ground.TrySetPaused(earth.GetRegion(region), e.CenterOrdinal, platform.LocalCenter, true, out _));
        sim.Advance(.25);
        Assert.Contains("pad", order.Flight!.Delay);
        Assert.True(ground.TrySetPaused(earth.GetRegion(region), e.CenterOrdinal, platform.LocalCenter, false, out _));
        sim.Advance(.25);
        Assert.Null(order.Flight.Delay);
    }

    [Fact]
    public void InvalidFlightCannotReplaceCommittedReservations()
    {
        var a = Create("earth", "moon");
        var launcher = a.Body("earth").Launchers.Single().Id;
        Assert.True(a.BookFlight("earth", "moon", Away, launcher, Load));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(dir.FullName);
            store.Save(a);
            var s = a.Shipments.Single();
            s.Flight!.Phase = CargoPhase.Flying;
            Assert.Throws<InvalidDataException>(() => store.Save(a));
            s.Flight.Phase = CargoPhase.Planned;
            a.Body("earth").Depot.Holds[s.Id].Inputs["chemicals"] = 1;
            Assert.Throws<InvalidDataException>(() => store.Save(a));
            var previous = store.Load(a.Fingerprints);
            Assert.True(previous.CancelShipment(s.Id));
            Assert.True(previous.Body("earth").VehicleAt(launcher, Home));
        }
        finally { dir.Delete(true); }
    }
}

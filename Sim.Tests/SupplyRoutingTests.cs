using System.Text.Json.Nodes;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyRoutingTests
{
    [Theory]
    [InlineData(SurfacePriority.Cost)]
    [InlineData(SurfacePriority.Time)]
    public void SomDispatchMatchesQuoteAndSecuresCargoDuringEmptyApproach(SurfacePriority preference)
    {
        using var s = new District();
        var local = s.Vehicle(s.Home, 1);
        var fast = s.Vehicle(s.B, 30);
        var demand = new Demand(s.A, "metals", 15, 30, 30, 0, 1) { Routing = preference };
        s.Body.Demands.Add(demand);
        var cheap = s.State.QuoteSurface(demand with { Routing = SurfacePriority.Cost })!;
        var quick = s.State.QuoteSurface(demand with { Routing = SurfacePriority.Time })!;
        Assert.Equal(local.Id, cheap.RoverId);
        Assert.Equal(fast.Id, quick.RoverId);
        Assert.True(cheap.Cost < quick.Cost && cheap.Hours > quick.Hours);
        Assert.Equal(0, cheap.EmptyKm);
        Assert.True(quick.EmptyKm > 0);
        Assert.Empty(s.Body.Surface);
        Assert.All(s.State.Rovers, r => Assert.Null(r.DestinationHex));

        s.Sim.Advance(2);
        var job = Assert.Single(s.Body.Surface);
        var chosen = preference == SurfacePriority.Cost ? local : fast;
        Assert.Equal(chosen.Id, job.RoverId);
        Assert.Equal(preference == SurfacePriority.Time, job.Collecting);
        Assert.False(s.State.DispatchRover(chosen.Id, s.Region, s.A).Success);
        Assert.False(s.State.Ship(chosen.Id, s.Region, s.B, "metals", 1).Success);
        Assert.Equal(30, s.Body.At(s.A)!.Holds[job.Id].Outputs["metals"]);
        if (job.Collecting)
        {
            Assert.Empty(chosen.Cargo);
            Assert.Equal(30, s.Body.Depot.Holds[job.Id].Inputs["metals"]);
            Assert.Equal(s.Home, chosen.DestinationHex);
        }
        else Assert.Equal(30, chosen.Cargo["metals"]);
        var root = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        root.Save(s.Agency);
        var restored = root.Load(s.Agency.Fingerprints);
        var shard = new CampaignStore(Path.Combine(s.Fixture.Root, "shard"));
        var bake = s.Agency.Fingerprints["earth"];
        shard.SaveMeta(s.State.Meta, bake);
        var state = s.Fixture.CreateCampaign(s.World);
        state.RestoreMeta(shard.LoadMeta(bake));
        var resumed = new AgencySimulation(restored, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.Equal(preference, Assert.Single(restored.Body("earth").Demands).Routing);
        s.Sim.Advance(12);
        resumed.Advance(12);
        foreach (var body in new[] { s.Body, restored.Body("earth") })
        {
            Assert.Empty(body.Surface);
            Assert.Equal(30, body.At(s.A)!.Available("metals"));
            Assert.All(body.Inventories(), i => Assert.Empty(i.Holds));
        }
    }

    [Fact]
    public void SomCombinesLoadsProtectsLocalReservesAndBreaksVehicleTiesById()
    {
        using var s = new District();
        var high = s.Vehicle(s.Home);
        var low = s.Vehicle(s.Home);
        high.Id = "bbbbbbbb-1111-2222-3333-444444444444";
        low.Id = "aaaaaaaa-1111-2222-3333-444444444444";
        s.Body.Depot.Stock["spare_parts"] = 20;
        s.Body.Demands.Add(new(s.Home, "spare_parts", 1, 10, 10, 8, 2));
        s.Body.Demands.Add(new(s.A, "metals", 10, 20, 20, 0, 1));
        s.Body.Demands.Add(new(s.A, "spare_parts", 10, 20, 20, 0, 2));
        s.Sim.Advance(2);
        var job = Assert.Single(s.Body.Surface);
        Assert.Equal(low.Id, job.RoverId);
        Assert.Equal(20, low.Cargo["metals"]);
        Assert.Equal(12, low.Cargo["spare_parts"]);
        Assert.Equal(8, s.Body.Depot.Available("spare_parts"));
        Assert.Empty(high.Cargo);
        s.Sim.Advance(5);
        Assert.Empty(s.Body.Surface);
        Assert.Equal(20, s.Body.At(s.A)!.Available("metals"));
        Assert.Equal(12, s.Body.At(s.A)!.Available("spare_parts"));
        var next = s.State.Ship(low.Id, s.Region, s.Home, "metals", 1);
        Assert.True(next.Success, next.Message);
        Assert.NotEqual(job.Id, Assert.Single(s.Body.Surface).Id);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void FillReturnTripUnlessItWouldDelayUrgentSupply(int priority)
    {
        using var s = new District();
        var rover = s.Vehicle(s.A);
        s.Body.At(s.B)!.Stock["ore"] = 30;
        s.Body.At(s.A)!.Stock["ice"] = 20;
        s.Body.Demands.Add(new(s.A, "ore", 10, 30, 30, 0, priority));
        s.Body.Demands.Add(new(s.B, "ice", 10, 20, 20, 0, 2));
        s.Sim.Advance(2);
        var job = Assert.Single(s.Body.Surface);
        Assert.Equal(s.B, rover.DestinationHex);
        if (priority == 0)
        {
            Assert.True(job.Collecting);
            Assert.Equal(s.A, job.Hex);
            Assert.Empty(rover.Cargo);
        }
        else
        {
            Assert.False(job.Collecting);
            Assert.Equal(20, rover.Cargo["ice"]);
        }
        s.Sim.Advance(12);
        Assert.Empty(s.Body.Surface);
        Assert.Equal(30, s.Body.At(s.A)!.Available("ore"));
        Assert.Equal(20, s.Body.At(s.B)!.Available("ice"));
        Assert.Equal(priority == 0 ? s.B : s.A, rover.LocationHex);
    }

    [Fact]
    public void LegacyDirectTripResumesAndInvalidRouteOrCargoCannotReplaceCommittedState()
    {
        using var s = new District();
        var rover = s.Vehicle(s.Home);
        Assert.True(s.State.Ship(rover.Id, s.Region, s.A, "metals", 5).Success);
        var root = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        root.Save(s.Agency);
        var file = JsonNode.Parse(File.ReadAllText(root.MetaPath))!;
        var body = file["state"]!["bodies"]!["earth"]!;
        var order = body["surface"]![0]!.AsObject();
        var holds = body["outposts"]![s.A.ToString()]!["holds"]!.AsObject();
        var old = order["id"]!.GetValue<string>();
        holds[rover.Id] = holds[old]!.DeepClone();
        holds.Remove(old);
        order["id"] = rover.Id;
        foreach (var field in new[] { "ports", "leg", "collecting", "routing" }) order.Remove(field);
        File.WriteAllText(root.MetaPath, file.ToJsonString());
        var original = File.ReadAllBytes(root.MetaPath);
        var loaded = root.Load(s.Agency.Fingerprints);
        var job = Assert.Single(loaded.Body("earth").Surface);
        job.Leg = 1;
        Assert.Throws<InvalidDataException>(() => root.Save(loaded));
        Assert.Equal(original, File.ReadAllBytes(root.MetaPath));
        job.Leg = 0;
        rover.Cargo["metals"] = 6;
        var states = new Dictionary<string, CampaignState> { ["earth"] = s.State };
        Assert.Throws<InvalidDataException>(() => new AgencySimulation(loaded, states));
        rover.Cargo["metals"] = 5;
        new AgencySimulation(loaded, states).Advance(5);
        Assert.Empty(loaded.Body("earth").Surface);
        Assert.Equal(5, loaded.Body("earth").At(s.A)!.Available("metals"));
    }

    [Fact]
    public void ForecastOrdersBeforeMinimumAndCountsReservedInboundOnlyOnce()
    {
        using var s = new District();
        var store = s.Body.Depot;
        store.Stock["metals"] = 20;
        s.Body.At(s.A)!.Stock["metals"] = 40;
        s.Body.At(s.B)!.Stock["metals"] = 50;
        s.Vehicle(s.A, 1);
        s.Vehicle(s.B, 30);
        for (int i = 0; i < 3; i++)
        {
            s.Sim.Advance(1);
            Assert.True(store.TryChange([new("metals", -3)], MaterialReason.Processing));
        }
        var policy = new Demand(s.Home, "metals", 7, 30, 30, 0, 1) { SourceHex = s.A };
        s.Body.Demands.Add(policy);
        var f = s.State.Forecast(policy);
        Assert.Equal(3, f.PerHour);
        Assert.Equal(11d / 3, f.HoursLeft);
        Assert.True(f.Free > policy.Minimum);
        Assert.Equal(19, f.Needed);
        s.Sim.Advance(2);
        Assert.Equal(s.A, Assert.Single(s.Body.Surface).Origin);
        Assert.Equal(19, s.State.Forecast(policy).Incoming);
        Assert.Equal(0, s.State.Forecast(policy).Needed);
        s.Sim.Advance(8);
        Assert.Equal(30, store.Available("metals"));
        Assert.Equal(50, s.Body.At(s.B)!.Available("metals"));
    }

    [Fact]
    public void ConstructionAndReservationsRaiseDemandWithinCap()
    {
        using var s = new District();
        var store = s.Body.At(s.A)!;
        store.Stock["metals"] = 20;
        Assert.True(store.Reserve(Guid.NewGuid(), new() { ["metals"] = 5 }, []));
        var d = new Demand(s.A, "metals", 10, 20, 25, 0, 1);
        Assert.Equal(0, s.State.Forecast(d).Needed);
        Assert.Equal(10, s.State.Forecast(d with { Construction = 12 }).Needed);
    }

    internal sealed class District : IDisposable
    {
        public readonly Fixture Fixture = new("earth");
        public readonly BodyWorld World;
        public readonly AgencyCampaign Agency;
        public readonly AgencyBodyState Body;
        public readonly CampaignState State;
        public readonly AgencySimulation Sim;
        public readonly ulong Region, Home, A, B;

        public District()
        {
            World = Fixture.Open();
            Region = (ulong)Fixture.Region;
            var tile = World.GetRegion(Region);
            Agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(World.Manifest) });
            Body = Agency.Body("earth");
            var hq = MakeDef(CampaignState.LargeHabitat);
            State = Fixture.CreateCampaign(World, hq);
            Sim = new(Agency, new Dictionary<string, CampaignState> { ["earth"] = State });
            Assert.True(State.TryPlace(hq, tile, Fixture.CenterOrdinal, LocalGrid.Center).Success);
            var office = Assert.Single(State.Buildings(Region)).Id;
            Assert.True(State.TryUpgradeHabitat(Region, office).Success);
            Assert.True(State.TryHireAdministrator(Region, office).Success);
            Assert.True(State.SetDistrictPolicy(office, 5000, false, false).Success);
            Home = Body.Depot.Hex;
            var neighbors = Fixture.NeighborOrdinals.Select(i => (ulong)tile.Cells[i]).Order().ToArray();
            A = neighbors[0];
            B = neighbors[1];
            Body.Outposts.Add(A, new Inventory { Hex = A });
            Body.Outposts.Add(B, new Inventory { Hex = B });
        }

        public RoverState Vehicle(ulong start, double speed = 8)
        {
            var rover = new RoverState { DefId = RoverCatalogue.Mk1Id, LocationHex = start,
                LocationRegion = Region, SpeedKmh = speed };
            State.Meta.Rovers.Add(rover);
            return rover;
        }

        public void Dispose()
        {
            World.Dispose();
            Fixture.Dispose();
        }
    }
}

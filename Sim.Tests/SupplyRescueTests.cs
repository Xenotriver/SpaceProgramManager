using Sim.Campaign;
using District = Sim.Tests.SupplyRoutingTests.District;

namespace Sim.Tests;

public class SupplyRescueTests
{
    [Fact]
    public void DestroyedCarrierKeepsSurvivorsUntilReliefArrivesAcrossReload()
    {
        using var s = new District();
        var original = s.Vehicle(s.Home, 1);
        var spare = s.Vehicle(s.B, 1);
        Assert.True(s.State.Ship(original.Id, s.Region, s.A, "metals", 30).Success);
        var job = Assert.Single(s.Body.Surface);
        original.Health = 0;
        s.Sim.Advance(.5);
        Assert.True(job.Rescue!.Destroyed);
        Assert.Equal(s.Home, job.Rescue.Hex);
        Assert.Equal(24, s.Body.At(s.A)!.Holds[job.Id].Outputs["metals"]);
        Assert.False(s.State.RepairCarrier(job.Id));
        Assert.False(s.State.DamageCarrier(job.Id, 10));
        Assert.True(s.State.SendReplacement(job.Id, spare.Id));
        Assert.False(s.State.DispatchRover(spare.Id, s.Region, s.A).Success);
        s.Sim.Advance(.25);
        Assert.Equal(RoverStatus.Enroute, spare.Status);

        var root = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        var shard = new CampaignStore(Path.Combine(s.Fixture.Root, "earth"));
        var bake = s.Agency.Fingerprints["earth"];
        root.Save(s.Agency);
        shard.SaveMeta(s.State.Meta, bake);
        var agency = root.Load(s.Agency.Fingerprints);
        var body = agency.Body("earth");
        var restored = Assert.Single(body.Surface);
        Assert.Equal(job.Id, restored.Id);
        Assert.Equal(job.Rescue, restored.Rescue);
        var state = s.Fixture.CreateCampaign(s.World);
        state.RestoreMeta(shard.LoadMeta(bake));
        var resumed = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.Equal(spare.ArrivalGameHour, state.Rovers.Single(r => r.Id == spare.Id).ArrivalGameHour);
        s.Sim.Advance(24);
        resumed.Advance(24);
        foreach (var b in new[] { s.Body, body })
        {
            Assert.Empty(b.Surface);
            Assert.All(b.Inventories(), store => Assert.Empty(store.Holds));
            Assert.Equal(24, b.At(s.A)!.Available("metals"));
            Assert.Equal(30, b.At(s.A)!.Available("metals") + b.Losses[job.Id]["metals"]);
        }
        Assert.Equal(spare.Id, Assert.Single(state.Rovers).Id);
    }

    [Fact]
    public void FailureKeepsLastCompletedLegAndRejectsDuplicateReliefAssignments()
    {
        using var s = new District();
        var rover = s.Vehicle(s.Home, 1);
        var spare = s.Vehicle(s.Home);
        var target = (ulong)s.Fixture.Cells.First(h => (ulong)h != s.Home &&
            !s.Fixture.NeighborOrdinals.Any(i => s.Fixture.Cells[i] == h));
        Assert.True(s.State.Ship(rover.Id, s.Region, target, "metals", 12).Success);
        var route = s.State.RouteForRover(rover.Id)!;
        Assert.True(route.LegCount > 1);
        var first = route.Legs[0];
        s.Sim.Advance(rover.DepartureGameHour!.Value + first.Hours + .01);
        var order = Assert.Single(s.Body.Surface);
        Assert.True(s.State.DamageCarrier(order.Id, 80));
        Assert.Equal(first.ToHex, order.Rescue!.Hex);
        Assert.Equal(first.ToPart, order.Rescue.Part);
        Assert.True(s.State.SendReplacement(order.Id, spare.Id));
        var root = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        root.Save(s.Agency);
        var saved = File.ReadAllBytes(root.MetaPath);
        order.Rescue.ReplacementId = rover.Id;
        Assert.Throws<InvalidDataException>(() => root.Save(s.Agency));
        Assert.Equal(saved, File.ReadAllBytes(root.MetaPath));
        order.Rescue.ReplacementId = spare.Id;
        rover.LocationHex = s.Home;
        Assert.Throws<InvalidDataException>(s.State.ValidateSurfaceCargo);
    }

    [Fact]
    public void AbortReleasesReliefOnlyAndFieldRepairResumesOriginalTrip()
    {
        using var s = new District();
        var first = s.Vehicle(s.Home);
        var spare = s.Vehicle(s.B);
        Assert.True(s.State.Ship(first.Id, s.Region, s.A, "metals", 20).Success);
        var job = Assert.Single(s.Body.Surface);
        Assert.True(s.State.DamageCarrier(job.Id, 40));
        Assert.True(s.State.SendReplacement(job.Id, spare.Id));
        Assert.True(s.State.AbortRescue(job.Id));
        Assert.Null(spare.DestinationHex);
        Assert.False(job.UsesCarrier(spare.Id));
        Assert.Equal(20, first.Cargo["metals"]);
        Assert.False(s.State.RepairCarrier(job.Id));
        s.Body.Depot.Stock["spare_parts"] = 1;
        Assert.True(s.State.RepairCarrier(job.Id));
        Assert.False(s.State.SendReplacement(job.Id, spare.Id));
        s.Sim.Advance(1);
        Assert.Equal(RoverStatus.Disabled, first.Status);
        s.Sim.Advance(6);
        Assert.Empty(s.Body.Surface);
        Assert.Equal(0, s.Body.Depot.Available("spare_parts"));
        Assert.Equal(20, s.Body.At(s.A)!.Available("metals"));
    }

    [Fact]
    public void LocalRecoveryReleasesDestinationAndBooksTheSurvivingUnitsOnce()
    {
        using var s = new District();
        var first = s.Vehicle(s.Home);
        var spare = s.Vehicle(s.B);
        s.Body.Depot.Stock["spare_parts"] = 7;
        Assert.True(s.State.Ship(first.Id, s.Region, s.A, "spare_parts", 7).Success);
        var job = Assert.Single(s.Body.Surface);
        Assert.True(s.State.DamageCarrier(job.Id, 100));
        Assert.True(s.State.SendReplacement(job.Id, spare.Id));
        Assert.True(s.State.RecoverLocally(job.Id));
        Assert.False(s.State.RecoverLocally(job.Id));
        Assert.Empty(s.Body.Surface);
        Assert.Empty(s.Body.At(s.A)!.Holds);
        Assert.Null(spare.DestinationHex);
        Assert.Equal(5, Assert.Single(s.Body.Recovery).Materials["spare_parts"]);
        s.Sim.Advance(2);
        Assert.Empty(s.Body.Recovery);
        Assert.Equal(7, s.Body.Total("spare_parts") + s.Body.Losses[job.Id]["spare_parts"]);
    }

    [Theory]
    [InlineData("metals", 24)]
    [InlineData("oxygen", 0)]
    public void SomReplacesOnlyLossEvenWhenSurvivorsCoverMinimum(string item, double survivors)
    {
        using var s = new District();
        var first = s.Vehicle(s.Home);
        var spare = s.Vehicle(s.Home);
        Assert.True(s.State.Ship(first.Id, s.Region, s.A, item, 30).Success);
        var job = Assert.Single(s.Body.Surface);
        var policy = new Demand(s.A, item, 5, 30, 30, 0, 1);
        s.Body.Demands.Add(policy);
        Assert.True(s.State.DamageCarrier(job.Id, 100));
        Assert.Equal(30 - survivors, s.Body.Losses[job.Id][item]);
        s.Sim.Advance(2);
        Assert.Equal(30 - survivors, spare.Cargo[item]);
        Assert.Equal(0, s.State.Forecast(policy).Needed);
        if (survivors > 0) Assert.True(s.State.SendReplacement(job.Id, s.Vehicle(s.Home).Id));
        s.Sim.Advance(8);
        Assert.Empty(s.Body.Surface);
        Assert.Equal(30, s.Body.At(s.A)!.Available(item));
        Assert.Equal(0, policy.RestoreTo);
    }
}

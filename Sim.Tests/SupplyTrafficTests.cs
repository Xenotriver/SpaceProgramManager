using Sim.Campaign;
using District = Sim.Tests.SupplyRoutingTests.District;

namespace Sim.Tests;

public class SupplyTrafficTests
{
    [Fact]
    public void FilterAndInspectDelayedDeliveryWithoutModifyingSaveThenResume()
    {
        using var s = new District();
        var rover = s.Vehicle(s.Home);
        s.Vehicle(s.B);
        Assert.True(s.State.Ship(rover.Id, s.Region, s.A, "metals", 12).Success);
        var order = Assert.Single(s.Body.Surface);
        Assert.True(s.State.SetSurfacePriority(order.Id, 0));
        Assert.False(s.State.CancelSurface(order.Id));
        var moving = Assert.Single(s.State.SurfaceTraffic(), r => r.Status == TrafficStatus.Moving);
        Assert.True(moving.Hours > 0);
        Assert.Equal(rover.Id, moving.Vehicle);
        Assert.Equal(new[] { s.Home, s.A }, moving.Stops);
        s.Body.At(s.A)!.Accessible = false;
        s.Sim.Advance(4);
        var store = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        store.Save(s.Agency);
        var original = File.ReadAllBytes(store.MetaPath);
        var rows = s.State.SurfaceTraffic();
        var office = s.State.Jurisdiction()[s.Region].HeadquartersId;
        var delayed = Assert.Single(rows, r => r.Matches("metals", office, TrafficStatus.Delayed));
        Assert.Equal(0, delayed.Priority);
        Assert.Equal(s.A, delayed.Focus);
        Assert.Contains("storage", delayed.Next);
        Assert.DoesNotContain(rows, r => r.Matches("water", office, null));
        Assert.DoesNotContain(rows, r => r.Matches(null, Guid.NewGuid(), null));
        Assert.Single(rows, r => r.Status == TrafficStatus.Idle);
        store.Save(s.Agency);
        Assert.Equal(original, File.ReadAllBytes(store.MetaPath));
        Assert.Equal(0, Assert.Single(store.Load(s.Agency.Fingerprints).Body("earth").Surface).Priority);
        s.Body.At(s.A)!.Accessible = true;
        s.Sim.Advance(1);
        Assert.Equal(12, s.Body.At(s.A)!.Available("metals"));
        Assert.All(s.State.SurfaceTraffic(), r => Assert.Equal(TrafficStatus.Idle, r.Status));
    }

    [Fact]
    public void CancelBeforePickupReleasesBothHoldsAndChangingPolicyKeepsItsHistory()
    {
        using var s = new District();
        var rover = s.Vehicle(s.B, 1);
        var target = new Demand(s.A, "metals", 10, 30, 30, 0, 3) { RequestedHour = 0 };
        s.Body.Demands.Add(target);
        var row = Assert.Single(s.State.SurfaceTraffic(), r => r.Policy != null);
        Assert.True(s.State.ChangeSupplyTarget(row.Policy!, 1));
        Assert.Equal(0, s.Body.Demands.Single().RequestedHour);
        s.Sim.Advance(1);
        var job = Assert.Single(s.Body.Surface);
        Assert.Equal(1, job.Priority);
        Assert.True(job.Collecting);
        Assert.False(s.State.ChangeSupplyTarget(target, null));
        Assert.True(s.State.ChangeSupplyTarget(s.Body.Demands.Single(), null));
        Assert.True(s.State.CancelSurface(job.Id));
        Assert.False(s.State.CancelSurface(job.Id));
        Assert.Null(rover.DestinationHex);
        Assert.Equal(250, s.Body.Depot.Available("metals"));
        Assert.All(s.Body.Inventories(), i => Assert.Empty(i.Holds));
        s.Sim.Advance(4);
        Assert.Empty(s.Body.Surface);
    }
}

using H3;
using H3.Algorithms;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hex;
using Sim.Site;
using Sim.World;
using Xunit;

namespace Sim.Tests;

public sealed class JurisdictionTests
{
    private static readonly H3Index Center = HexGrid.FromLatLon(0.4159, 0.2300, 3);

    private static BuildingInstance Install(CampaignState state, RegionTile tile, string type)
    {
        var host = new BuildingInstance
        {
            DefId = type, ParentHex = tile.Cells[0], LocalCenter = LocalGrid.Center,
            LocalFootprint = Array.Empty<LocalCell>(), Progress = 1, Status = BuildingStatus.Operational
        };
        state.InstallRegion(new RegionLoadResult(tile.Entry.Index, new[] { host }, Array.Empty<string>()), tile);
        return state.Buildings(tile.Entry.Index).Single();
    }

    private static void Staff(CampaignState state, ulong region, BuildingInstance host, Guid? parent = null)
    {
        Assert.True(state.TryUpgradeHabitat(region, host.Id, parent).Success);
        Assert.True(state.TryHireAdministrator(region, host.Id).Success);
    }

    [Theory]
    [InlineData(false, 19)]
    [InlineData(true, 16)]
    public void ReducedCapacityDoesNotBlockAnyRegionInTheDisk(bool pentagon, int count)
    {
        var center = pentagon ? H3Index.GetPentagons(3).First() : Center;
        using var fixture = new WorldLoaderTests.BakedFixture(center.GridDiskDistances(2).Select(n => n.Index));
        using var world = BodyWorld.Open("moon", fixture.Root);
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("moon"));
        var host = Install(state, world.GetRegion((ulong)center), CampaignState.LargeHabitat);
        host.Failure = new BuildingFailure { Severity = 0.49 };
        Staff(state, (ulong)center, host);
        Assert.Equal(count, state.AdministrativeCoverage(host.Id).Count);
        Assert.True(state.AdministrativeCapacity((ulong)center, host.Id) < 12);
        host.Failure = null;
        Assert.True(state.TryDismissSpecialist((ulong)center, host.Id).Success);
        Assert.True(state.TryHireAdministrator((ulong)center, host.Id).Success);
        Assert.Equal(count, state.Jurisdiction().Count);
    }

    [Fact]
    public void ConnectedRelaysExtendOneDistrictAndPreserveClaimsAcrossOverlapAndReload()
    {
        var disk = Center.GridDiskDistances(5).ToDictionary(n => (ulong)n.Index, n => n.Distance);
        using var fixture = new WorldLoaderTests.BakedFixture(disk.Keys.Select(id => new H3Index(id)));
        using var world = BodyWorld.Open("moon", fixture.Root);
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("moon"));
        var path = new ulong[6];
        path[5] = disk.First(p => p.Value == 5).Key;
        for (var i = 4; i >= 0; i--)
            path[i] = world.Geography.Window(path[i + 1], 1).First(id => disk[id] == i);

        var hq = Install(state, world.GetRegion(path[0]), CampaignState.LargeHabitat);
        Staff(state, path[0], hq);
        var far = Install(state, world.GetRegion(path[4]), CampaignState.SmallHabitat);
        Assert.False(state.TryUpgradeHabitat(path[4], far.Id, hq.Id).Success);
        var first = Install(state, world.GetRegion(path[2]), CampaignState.SmallHabitat);
        Staff(state, path[2], first);
        Assert.Equal(7, state.AdministrativeCoverage(first.Id).Count);
        Assert.Equal(hq.Id, state.Jurisdiction()[path[2]].OfficeId);
        Assert.True(state.TryReassignRegion(path[2], first.Id).Success);
        var bridge = Install(state, world.GetRegion(path[3]), CampaignState.SmallHabitat);
        Staff(state, path[3], bridge);
        Staff(state, path[4], far, hq.Id);
        Assert.Contains(path[5], state.AdministrativeCoverage(hq.Id));
        Assert.Equal(hq.Id, far.Office!.HeadquartersId);
        Assert.Equal(0, state.Clear(world.GetRegion(path[0])));
        bridge.Paused = true;
        Assert.DoesNotContain(path[5], state.AdministrativeCoverage(hq.Id));
        Assert.False(state.IsOfficeActive(path[4], far.Id));
        Assert.False(state.Jurisdiction()[path[5]].Active);
        bridge.Paused = false;

        var rival = Install(state, world.GetRegion(path[5]), CampaignState.LargeHabitat);
        Staff(state, path[5], rival);
        Assert.Equal(far.Id, state.Jurisdiction()[path[5]].OfficeId);
        Assert.Equal(far.Id, state.ResponsibleOffice(path[5], rival.Id)?.OfficeId);
        Assert.False(state.TryReassignRegion(path[0], rival.Id).Success);
        Assert.True(state.TryReassignRegion(path[5], rival.Id).Success);
        Assert.Equal(rival.Id, state.Jurisdiction()[path[5]].HeadquartersId);
        Assert.Equal(rival.Id, state.ResponsibleOffice(path[5], rival.Id)?.OfficeId);
        var store = new CampaignStore(Path.Combine(fixture.Root, "slot"));
        var restored = new CampaignState(world, state.Registry);
        foreach (var id in path.Reverse().Where(id => state.BuildingCount(id) > 0))
        {
            store.SaveRegion(id, state.Buildings(id));
            restored.InstallRegion(store.LoadRegion(id), world.GetRegion(id));
        }
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["moon"] = BakeFingerprint.From(world.Manifest) });
        var states = new Dictionary<string, CampaignState> { ["moon"] = restored };
        _ = new AgencySimulation(agency, states);
        Assert.True(restored.AdministrativeCoverage(hq.Id).SetEquals(state.AdministrativeCoverage(hq.Id)));
        Assert.Equal(state.Jurisdiction().OrderBy(p => p.Key), restored.Jurisdiction().OrderBy(p => p.Key));

        var orphan = new CampaignState(world, state.Registry);
        orphan.InstallRegion(store.LoadRegion(path[4]), world.GetRegion(path[4]));
        states["moon"] = orphan;
        Assert.Throws<InvalidDataException>(() => new AgencySimulation(agency, states));
    }
}

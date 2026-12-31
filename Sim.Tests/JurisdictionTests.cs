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
        var generator = host with { DefId = "solar_array_large", Id = Guid.NewGuid(), ParentHex = tile.Cells[1] };
        state.InstallRegion(new RegionLoadResult(tile.Entry.Index, new[] { host, generator }, Array.Empty<string>()), tile);
        return state.Buildings(tile.Entry.Index).Single(b => b.Id == host.Id);
    }

    private static void Staff(CampaignState state, ulong region, BuildingInstance host, Guid? parent = null)
    {
        Assert.True(state.TryUpgradeHabitat(region, host.Id, parent).Success);
        Assert.True(state.TryHireAdministrator(region, host.Id).Success);
    }

    private static ulong[] PathThroughDistrict(BodyWorld world, Dictionary<ulong, int> disk)
    {
        var path = new ulong[6];
        path[5] = disk.First(p => p.Value == 5).Key;
        for (var i = 4; i >= 0; i--)
            path[i] = world.Geography.Window(path[i + 1], 1).First(id => disk[id] == i);
        return path;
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
    public void DistrictAndLocalMapsTrackClaimsAcrossAnIrregularChainAndPermanentTransfer()
    {
        var disk = Center.GridDiskDistances(5).ToDictionary(n => (ulong)n.Index, n => n.Distance);
        using var fixture = new WorldLoaderTests.BakedFixture(disk.Keys.Select(id => new H3Index(id)));
        using var world = BodyWorld.Open("moon", fixture.Root);
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("moon"));
        var path = PathThroughDistrict(world, disk);
        Assert.Empty(state.AreaOffices());
        Assert.Null(state.AreaForOffice(Guid.NewGuid()));

        var root = Install(state, world.GetRegion(path[0]), CampaignState.LargeHabitat);
        Staff(state, path[0], root);
        var original = state.AreaForOffice(root.Id)!;
        Assert.Equal(19, original.Regions.Count);

        var relay = Install(state, world.GetRegion(path[2]), CampaignState.SmallHabitat);
        Staff(state, path[2], relay, root.Id);
        var local = Install(state, world.GetRegion(path[3]), CampaignState.SmallHabitat);
        Staff(state, path[3], local, root.Id);
        var district = state.AreaForOffice(root.Id)!;
        Assert.Equal(path[0], district.Regions[0]);
        Assert.True(district.Regions.Count > original.Regions.Count);
        Assert.Equal(3, district.Offices.Count);
        Assert.Equal(district.Regions.Count, district.Regions.Distinct().Count());
        Assert.Equal(state.Jurisdiction().Keys.Order(), district.Regions.Order());
        Assert.DoesNotContain(path[4], original.Regions);
        Assert.Contains(path[4], district.Regions);
        var detail = state.AreaForOffice(local.Id)!;
        Assert.Equal(path[3], detail.Regions[0]);
        Assert.Single(detail.Offices);
        Assert.Equal(local.Id, district.Offices[detail.LocalNumber].Id);
        Assert.DoesNotContain(path[3], detail.Owners.Keys);
        Assert.Equal(local.Id, detail.Owners[path[4]].Id);

        Assert.True(state.TrySetPaused(world.GetRegion(path[2]), 0, LocalGrid.Center, true, out _));
        var isolated = state.AreaForOffice(root.Id)!;
        Assert.Equal(district.Regions, isolated.Regions);
        Assert.Equal(AdministrationStatus.Suspended, isolated.Offices.Single(o => o.Id == relay.Id).Status);
        Assert.Equal(AdministrationStatus.Degraded, isolated.Owners[path[4]].Status);
        var site = (ulong)world.GetRegion(path[4]).Cells[0];
        Assert.False(state.CanEditSupply(site));
        Assert.True(state.SetTemporaryDelegate(root.Id, local.Id, true).Success);
        Assert.True(state.CanEditSupply(site));
        Assert.True(state.AreaForOffice(root.Id)!.Owners[path[4]].Delegated);
        Assert.Equal(detail.Regions, state.AreaForOffice(local.Id)!.Regions);
        Assert.True(state.TrySetPaused(world.GetRegion(path[2]), 0, LocalGrid.Center, false, out _));
        Assert.False(state.AreaForOffice(local.Id)!.Focus.Delegated);

        var rival = Install(state, world.GetRegion(path[5]), CampaignState.LargeHabitat);
        Staff(state, path[5], rival);
        Assert.DoesNotContain(path[4], state.AreaForOffice(rival.Id)!.Regions);
        Assert.True(state.TryReassignRegion(path[4], rival.Id).Success);
        Assert.DoesNotContain(path[4], state.AreaForOffice(root.Id)!.Regions);
        Assert.DoesNotContain(path[4], state.AreaForOffice(local.Id)!.Regions);
        Assert.Contains(path[4], state.AreaForOffice(rival.Id)!.Regions);
    }

    [Fact]
    public void DamagedRelayAllowsOnlyAnExistingMemberToReconnectWithoutExpandingCoverage()
    {
        var disk = Center.GridDiskDistances(5).ToDictionary(n => (ulong)n.Index, n => n.Distance);
        using var fixture = new WorldLoaderTests.BakedFixture(disk.Keys.Select(id => new H3Index(id)));
        using var world = BodyWorld.Open("moon", fixture.Root);
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("moon"));
        var path = PathThroughDistrict(world, disk);
        var hq = Install(state, world.GetRegion(path[0]), CampaignState.LargeHabitat);
        Staff(state, path[0], hq);
        var relay = Install(state, world.GetRegion(path[2]), CampaignState.SmallHabitat);
        Staff(state, path[2], relay, hq.Id);
        var far = Install(state, world.GetRegion(path[3]), CampaignState.SmallHabitat);
        Staff(state, path[3], far, hq.Id);
        var next = Install(state, world.GetRegion(path[4]), CampaignState.SmallHabitat);
        var capacity = state.Workload(far.Id)!.Capacity;
        Assert.False(state.SetTemporaryDelegate(hq.Id, far.Id, true).Success);
        Assert.True(state.TryDamageBuilding(path[2], relay.Id, FailureCatalogue.PowerSurgeId, 0.6).Success);
        Assert.Equal(AdministrationStatus.Suspended, state.OfficeStatus(path[2], relay.Id));
        Assert.Equal(AdministrationStatus.Degraded, state.OfficeStatus(path[3], far.Id));
        Assert.Equal(capacity / 2, state.Workload(far.Id)!.Capacity);
        Assert.Equal(far.Id, state.ResponsibleOffice(path[4], next.Id)?.OfficeId);
        Assert.False(state.SetTemporaryDelegate(Guid.NewGuid(), far.Id, true).Success);
        Assert.False(state.SetTemporaryDelegate(hq.Id, next.Id, true).Success);
        Assert.True(state.SetTemporaryDelegate(hq.Id, far.Id, true).Success);
        Assert.Equal(capacity, state.Workload(far.Id)!.Capacity);
        Assert.False(state.TryReassignRegion(path[3], far.Id).Success);
        Assert.False(state.TryUpgradeHabitat(path[4], next.Id, hq.Id).Success);
        Assert.DoesNotContain(path[4], state.AdministrativeCoverage(hq.Id));
        Assert.Empty(state.AdministrativeCoverage(far.Id));
        Assert.True(state.SetTemporaryDelegate(hq.Id, far.Id, false).Success);
        Assert.Equal(capacity / 2, state.Workload(far.Id)!.Capacity);
        Assert.True(state.SetTemporaryDelegate(hq.Id, far.Id, true).Success);

        var store = new CampaignStore(Path.Combine(fixture.Root, "slot"));
        var restored = new CampaignState(world, state.Registry) { Reliability = new ReliabilitySettings(0) };
        foreach (var id in path.Reverse().Where(id => state.BuildingCount(id) > 0))
        {
            store.SaveRegion(id, state.Buildings(id));
            restored.InstallRegion(store.LoadRegion(id), world.GetRegion(id));
        }
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["moon"] = BakeFingerprint.From(world.Manifest) });
        foreach (var (key, value) in CampaignDefaults.StartingStockpile)
            agency.Body("moon").Stockpile[key] = value;
        _ = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["moon"] = restored });
        var local = restored.Buildings(path[3]).Single(b => b.Id == far.Id);
        Assert.Equal(far.Office!.SpecialistId, local.Office!.DelegateId);
        Assert.Equal(capacity, restored.Workload(far.Id)!.Capacity);
        Assert.True(restored.TryStartRepair(path[2], relay.Id).Success);
        restored.Tick(48);
        Assert.Equal(AdministrationStatus.Operational, restored.OfficeStatus(path[3], far.Id));
        Assert.Null(local.Office.DelegateId);
        Assert.Contains(path[4], restored.AdministrativeCoverage(hq.Id));
        Assert.True(restored.TryUpgradeHabitat(path[4], next.Id, hq.Id).Success);
    }

    [Fact]
    public void ConnectedRelaysExtendOneDistrictAndPreserveClaimsAcrossOverlapAndReload()
    {
        var disk = Center.GridDiskDistances(5).ToDictionary(n => (ulong)n.Index, n => n.Distance);
        using var fixture = new WorldLoaderTests.BakedFixture(disk.Keys.Select(id => new H3Index(id)));
        using var world = BodyWorld.Open("moon", fixture.Root);
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("moon"));
        var path = PathThroughDistrict(world, disk);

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
        Assert.Equal(AdministrationStatus.Degraded, state.OfficeStatus(path[4], far.Id));
        Assert.True(state.Jurisdiction()[path[5]].Active);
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

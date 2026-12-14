using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using Xunit;

namespace Sim.Tests;

public sealed class AdministrationTests : IDisposable
{
    private readonly SimulationTests.Fixture _fixture = new("moon");
    private readonly BodyWorld _world;
    private readonly RegionTile _tile;
    private readonly CampaignState _campaign;
    private readonly BuildingInstance _hq;
    private readonly BuildingInstance _local;
    private ulong Region => _tile.Entry.Index;

    public AdministrationTests()
    {
        _world = _fixture.Open();
        _tile = _world.GetRegion((ulong)_fixture.Region);
        _campaign = new CampaignState(_world, BuildingCatalogue.RegistryFor("moon"));
        BuildingInstance Host(string defId, int ordinal) => new()
        {
            DefId = defId, ParentHex = _tile.Cells[ordinal], LocalCenter = LocalGrid.Center,
            LocalFootprint = Array.Empty<LocalCell>(), Progress = 1, Status = BuildingStatus.Operational
        };
        _campaign.InstallRegion(new RegionLoadResult(Region, new[]
        {
            Host(CampaignState.LargeHabitat, 0), Host(CampaignState.SmallHabitat, 1),
            Host("solar_array_small", 2)
        }, Array.Empty<string>()), _tile);
        _hq = _campaign.Buildings(Region).Single(b => b.DefId == CampaignState.LargeHabitat);
        _local = _campaign.Buildings(Region).Single(b => b.DefId == CampaignState.SmallHabitat);
    }

    [Fact]
    public void UpgradePreservesResidenceAndRequiresAnOperationalHeadquarters()
    {
        var changes = new List<ulong>();
        _campaign.RegionChanged += changes.Add;
        var footprint = _hq.LocalFootprint;
        _hq.StoredResources["water"] = 20;
        Assert.False(_campaign.TryHireAdministrator(Region, _hq.Id).Success);
        Assert.False(_campaign.TryUpgradeHabitat(Region, _local.Id).Success);
        Assert.False(_campaign.TryUpgradeHabitat(Region, _campaign.Buildings(Region).Single(
            b => b.DefId == "solar_array_small").Id).Success);
        _hq.Status = BuildingStatus.UnderConstruction;
        Assert.False(_campaign.TryUpgradeHabitat(Region, _hq.Id).Success);
        _hq.Status = BuildingStatus.Operational;
        Assert.True(_campaign.TryUpgradeHabitat(Region, _hq.Id).Success);
        Assert.False(_campaign.TryUpgradeHabitat(Region, _hq.Id).Success);
        _hq.Paused = true;
        Assert.False(_campaign.TryUpgradeHabitat(Region, _local.Id).Success);
        _hq.Paused = false;
        Assert.False(_campaign.TryUpgradeHabitat(Region, _local.Id, _local.Id).Success);
        Assert.True(_campaign.TryUpgradeHabitat(Region, _local.Id).Success);
        Assert.Equal(new[] { Region, Region }, changes);
        Assert.Equal(_hq.Id, _local.Office!.HeadquartersId);
        Assert.Same(footprint, _hq.LocalFootprint);
        Assert.Equal(20, _hq.StoredResources["water"]);
        Assert.Equal(11.2, _hq.CrewCapacity(_campaign.Registry.All[_hq.DefId]), 6);
        Assert.Equal(2.8, _local.CrewCapacity(_campaign.Registry.All[_local.DefId]), 6);
        Assert.False(_campaign.TryRemove(_tile, 0, LocalGrid.Center, out _));
        Assert.True(_campaign.TryRemove(_tile, 1, LocalGrid.Center, out _));
        Assert.True(_campaign.TryRemove(_tile, 0, LocalGrid.Center, out _));
    }

    [Fact]
    public void AutomaticLinkPrefersStaffedHeadquartersAndStaysBoundDuringOutage()
    {
        var second = _hq with { Id = Guid.NewGuid(), ParentHex = _tile.Cells[3] };
        _campaign.InstallRegion(new RegionLoadResult(Region, new[] { _hq, second, _local },
            Array.Empty<string>()), _tile);
        var headquarters = _campaign.Buildings(Region).Where(b => b.DefId == CampaignState.LargeHabitat)
            .OrderBy(b => b.Id).ToArray();
        foreach (var host in headquarters)
            Assert.True(_campaign.TryUpgradeHabitat(Region, host.Id).Success);
        Assert.True(_campaign.TryHireAdministrator(Region, headquarters[1].Id).Success);
        Assert.True(_campaign.TryUpgradeHabitat(Region, _local.Id).Success);
        Assert.True(_campaign.TryHireAdministrator(Region, _local.Id).Success);
        Assert.True(_campaign.TryHireAdministrator(Region, headquarters[0].Id).Success);
        headquarters[1].Status = BuildingStatus.Damaged;
        Assert.False(_campaign.IsOfficeActive(Region, _local.Id));
        headquarters[1].Status = BuildingStatus.Operational;
        Assert.True(_campaign.IsOfficeActive(Region, _local.Id));
    }

    [Fact]
    public void StaffingSurvivesOutagesAndRoundTrip()
    {
        Assert.True(_campaign.TryUpgradeHabitat(Region, _hq.Id).Success);
        Assert.True(_campaign.TryUpgradeHabitat(Region, _local.Id).Success);
        Assert.False(_campaign.IsOfficeActive(Region, _hq.Id));
        Assert.False(_campaign.TryHireAdministrator(Region, _local.Id).Success);
        Assert.True(_campaign.TryHireAdministrator(Region, _hq.Id).Success);
        Assert.False(_campaign.TryHireAdministrator(Region, _hq.Id).Success);
        Assert.True(_campaign.TryHireAdministrator(Region, _local.Id).Success);
        Assert.NotEqual(_hq.Office!.SpecialistId, _local.Office!.SpecialistId);
        Assert.True(_campaign.IsOfficeActive(Region, _local.Id));
        _hq.Status = BuildingStatus.Idle;
        Assert.False(_campaign.IsOfficeActive(Region, _local.Id));
        _hq.Status = BuildingStatus.Operational;
        _local.Paused = true;
        Assert.False(_campaign.IsOfficeActive(Region, _local.Id));
        _local.Paused = false;

        var store = new CampaignStore(Path.Combine(_fixture.Root, "slot"));
        store.SaveRegion(Region, _campaign.Buildings(Region));
        var restored = new CampaignState(_world, _campaign.Registry);
        restored.InstallRegion(store.LoadRegion(Region), _tile);
        Assert.True(restored.IsOfficeActive(Region, _local.Id));
        Assert.True(restored.TryGetAt(_tile, 1, LocalGrid.Center, out var host));
        Assert.Equal(_local.Office, host!.Office);
        Assert.Equal(_hq.Office, restored.Buildings(Region).Single(b => b.Id == _hq.Id).Office);
        store.SaveRegion(Region, new[] { _local });
        Assert.Throws<InvalidDataException>(() => store.LoadRegion(Region));
    }

    public void Dispose()
    {
        _world.Dispose();
        _fixture.Dispose();
    }
}

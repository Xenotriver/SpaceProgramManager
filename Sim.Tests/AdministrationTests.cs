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
        _campaign = new CampaignState(_world, BuildingCatalogue.RegistryFor("moon"))
            { Reliability = new ReliabilitySettings(0) };
        BuildingInstance Host(string defId, int ordinal) => new()
        {
            DefId = defId, ParentHex = _tile.Cells[ordinal], LocalCenter = LocalGrid.Center,
            LocalFootprint = Array.Empty<LocalCell>(), Progress = 1, Status = BuildingStatus.Operational
        };
        _campaign.InstallRegion(new RegionLoadResult(Region, new[]
        {
            Host(CampaignState.LargeHabitat, 0), Host(CampaignState.SmallHabitat, 1),
            Host("solar_array_large", 2)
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
            b => b.DefId == "solar_array_large").Id).Success);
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
        Assert.Equal(AdministrationStatus.Dissolved, _campaign.OfficeStatus(Region, _local.Id));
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
        Assert.Equal(AdministrationStatus.Degraded, _campaign.OfficeStatus(Region, _local.Id));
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
        Assert.Equal(AdministrationStatus.Degraded, _campaign.OfficeStatus(Region, _local.Id));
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

    private void StaffBothOffices()
    {
        foreach (var host in new[] { _hq, _local })
        {
            Assert.True(_campaign.TryUpgradeHabitat(Region, host.Id).Success);
            Assert.True(_campaign.TryHireAdministrator(Region, host.Id).Success);
        }
    }

    [Fact]
    public void BackgroundPayrollUsesSharedCreditsAndOnlyActiveDutyImprovesCapacity()
    {
        StaffBothOffices();
        using var earth = new SimulationTests.Fixture("earth");
        using var home = earth.Open();
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = BakeFingerprint.From(home.Manifest),
            ["moon"] = BakeFingerprint.From(_world.Manifest)
        });
        foreach (var (resource, amount) in CampaignDefaults.StartingStockpile)
            agency.Body("moon").Stockpile[resource] = amount;
        var simulation = new AgencySimulation(agency, new Dictionary<string, CampaignState>
        {
            ["earth"] = earth.CreateCampaign(home), ["moon"] = _campaign
        });
        var credits = agency.Credits;
        Assert.Equal(12, _campaign.AdministrativeCapacity(Region, _hq.Id));
        Assert.Equal(4.8, _campaign.AdministrativeCapacity(Region, _local.Id), 6);
        simulation.Advance(2);
        Assert.Equal(credits - 120, agency.Credits);
        Assert.All(_campaign.Specialists, s => Assert.Equal(2, s.ExperienceHours));
        Assert.True(_campaign.ManagementEfficiency(Region, _hq.Id) > 0.6);
        Assert.True(_campaign.AdministrativeCapacity(Region, _local.Id) > 4.8);
        _hq.Paused = true;
        simulation.Advance(0.5);
        Assert.Equal(credits - 150, agency.Credits);
        Assert.Equal(2, _hq.Office!.Staff!.ExperienceHours);
        Assert.Equal(2.5, _local.Office!.Staff!.ExperienceHours);
        Assert.Equal(4 * _local.Office.Staff.Competence, _campaign.AdministrativeCapacity(Region, _local.Id));
    }

    [Fact]
    public void UnfundedStaffSuspendAndResumeWithoutNegativeCredits()
    {
        StaffBothOffices();
        _campaign.Meta.Credits = 0;
        _campaign.Tick(1);
        Assert.Equal(0, _campaign.Meta.Credits);
        Assert.All(_campaign.Specialists, s => Assert.True(s.Unpaid));
        Assert.False(_campaign.IsOfficeActive(Region, _hq.Id));
        _campaign.Meta.Credits = 15;
        _campaign.Tick(0.25);
        Assert.Equal(0, _campaign.Meta.Credits);
        Assert.True(_campaign.IsOfficeActive(Region, _local.Id));
        Assert.All(_campaign.Specialists, s => Assert.Equal(0.25, s.ExperienceHours));
    }

    [Fact]
    public void ShortPayrollFundsHeadquartersFirstEvenWhenLocalOfficeLoadsFirst()
    {
        StaffBothOffices();
        _campaign.InstallRegion(new RegionLoadResult(Region,
            _campaign.Buildings(Region).Reverse().ToArray(), Array.Empty<string>()), _tile);
        _campaign.Meta.Credits = 10;
        _campaign.Tick(0.25);
        Assert.True(_campaign.IsOfficeActive(Region, _hq.Id));
        Assert.False(_campaign.IsOfficeActive(Region, _local.Id));
        Assert.Equal(0, _campaign.Meta.Credits);
        _campaign.Meta.Credits = 15;
        _campaign.Tick(0.25);
        Assert.Equal(0.25, _campaign.Specialists.Single(s => s.AssignmentId == _local.Id).ExperienceHours);
    }

    [Fact]
    public void TransferPreservesCareerAndDismissalEndsPay()
    {
        var target = _hq with { Id = Guid.NewGuid(), ParentHex = _tile.Cells[3] };
        _campaign.InstallRegion(new RegionLoadResult(Region,
            _campaign.Buildings(Region).Append(target).ToArray(), Array.Empty<string>()), _tile);
        Assert.True(_campaign.TryUpgradeHabitat(Region, _hq.Id).Success);
        Assert.True(_campaign.TryUpgradeHabitat(Region, target.Id).Success);
        Assert.True(_campaign.TryHireAdministrator(Region, _hq.Id).Success);
        Assert.True(_campaign.TryUpgradeHabitat(Region, _local.Id).Success);
        _campaign.Tick(1);
        var person = Assert.Single(_campaign.Specialists);
        Assert.Equal(1, person.ExperienceHours);
        Assert.False(_campaign.TryTransferSpecialist(person.Id, Region, _local.Id).Success);
        Assert.False(_campaign.TryTransferSpecialist(person.Id, Region, _hq.Id).Success);
        Assert.Equal(person, Assert.Single(_campaign.Specialists));
        Assert.True(_campaign.TryTransferSpecialist(person.Id, Region, target.Id).Success);
        Assert.False(_campaign.IsOfficeActive(Region, _hq.Id));
        var moved = person with { AssignmentId = target.Id };
        Assert.Equal(moved, Assert.Single(_campaign.Specialists));
        var store = new CampaignStore(Path.Combine(_fixture.Root, "transfer"));
        store.SaveRegion(Region, _campaign.Buildings(Region));
        _campaign.InstallRegion(store.LoadRegion(Region), _tile);
        Assert.Equal(moved, Assert.Single(_campaign.Specialists));
        Assert.True(_campaign.TryDismissSpecialist(Region, target.Id).Success);
        Assert.False(_campaign.TryDismissSpecialist(Region, target.Id).Success);
        var credits = _campaign.Meta.Credits;
        _campaign.Tick(1);
        Assert.Equal(credits, _campaign.Meta.Credits);
        Assert.True(_campaign.TryHireAdministrator(Region, target.Id).Success);
        var replacement = Assert.Single(_campaign.Specialists);
        Assert.NotEqual(person.Id, replacement.Id);
        Assert.Equal(0, replacement.ExperienceHours);
    }

    [Fact]
    public void RejectsMandatesForOtherPeopleAndInvalidIsolationLimits()
    {
        StaffBothOffices();
        Assert.True(_campaign.TrySetPaused(_tile, 0, LocalGrid.Center, true, out _));
        var store = new CampaignStore(Path.Combine(_fixture.Root, "invalid-mandate"));
        store.SaveRegion(Region, _campaign.Buildings(Region));
        var path = store.RegionPath(Region);
        var shard = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var office = shard["sites"]!.AsArray().Select(site => site!["installations"]![0]!["office"])
            .OfType<System.Text.Json.Nodes.JsonObject>().Single(o => o["isolation"] != null);
        office["isolation"]!["monthlyLimit"] = -1;
        File.WriteAllText(path, shard.ToJsonString());
        Assert.Throws<InvalidDataException>(() => store.LoadRegion(Region));
        office.Remove("isolation");
        office["delegateId"] = _hq.Office!.SpecialistId!.Value;
        File.WriteAllText(path, shard.ToJsonString());
        Assert.Throws<InvalidDataException>(() => store.LoadRegion(Region));
    }

    [Fact]
    public void LegacyStaffIdsMigrateAndDuplicateAssignmentsAreRejected()
    {
        StaffBothOffices();
        var store = new CampaignStore(Path.Combine(_fixture.Root, "legacy"));
        store.SaveRegion(Region, _campaign.Buildings(Region));
        var path = store.RegionPath(Region);
        var shard = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var offices = shard["sites"]!.AsArray().Select(site => site!["installations"]![0]!["office"])
            .OfType<System.Text.Json.Nodes.JsonObject>().ToArray();
        foreach (var office in offices) office.Remove("staff");
        File.WriteAllText(path, shard.ToJsonString());
        var restored = store.LoadRegion(Region).Buildings;
        Assert.Equal(_hq.Office, restored.Single(b => b.Id == _hq.Id).Office);
        Assert.Equal(_local.Office, restored.Single(b => b.Id == _local.Id).Office);
        offices[1]["specialistId"] = offices[0]["specialistId"]!.DeepClone();
        File.WriteAllText(path, shard.ToJsonString());
        Assert.Throws<InvalidDataException>(() => store.LoadRegion(Region));
    }

    public void Dispose()
    {
        _world.Dispose();
        _fixture.Dispose();
    }
}

using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using Xunit;

namespace Sim.Tests;

public sealed class DistrictOperationsTests : IDisposable
{
    private readonly SimulationTests.Fixture _fixture = new("moon");
    private readonly BodyWorld _world;
    private readonly RegionTile _tile;
    private readonly CampaignState _state;
    private readonly Guid _hq;
    private readonly Guid _local;
    private readonly BuildingInstance[] _arrays;
    private ulong Region => _tile.Entry.Index;

    public DistrictOperationsTests()
    {
        _world = _fixture.Open();
        _tile = _world.GetRegion((ulong)_fixture.Region);
        _state = NewState();
        var types = new[] { CampaignState.LargeHabitat, CampaignState.SmallHabitat,
            "solar_array_large", "solar_array_large", "solar_array_large" };
        var hosts = types.Select((type, i) => new BuildingInstance
        {
            DefId = type, ParentHex = _tile.Cells[i], LocalCenter = LocalGrid.Center,
            LocalFootprint = Array.Empty<LocalCell>(), Progress = 1, Status = BuildingStatus.Operational
        }).ToArray();
        _state.InstallRegion(new RegionLoadResult(Region, hosts, Array.Empty<string>()), _tile);
        _arrays = _state.Buildings(Region).Where(b => b.DefId == types[2]).ToArray();
        _hq = hosts[0].Id;
        _local = hosts[1].Id;
        foreach (var id in new[] { _hq, _local })
        {
            Assert.True(_state.TryUpgradeHabitat(Region, id).Success);
            Assert.True(_state.TryHireAdministrator(Region, id).Success);
        }
    }

    private CampaignState NewState() => new(_world, BuildingCatalogue.RegistryFor("moon"))
        { Reliability = new ReliabilitySettings(0) };

    private void Damage(int i, string cause = FailureCatalogue.PowerSurgeId) =>
        Assert.True(_state.TryDamageBuilding(Region, _arrays[i].Id, cause, 0.5).Success);

    private CampaignState Reload()
    {
        var store = new CampaignStore(Path.Combine(_fixture.Root, "slot"));
        store.SaveRegion(Region, _state.Buildings(Region));
        var restored = NewState();
        restored.RestoreMeta(_state.Meta);
        restored.InstallRegion(store.LoadRegion(Region), _tile);
        return restored;
    }

    [Fact]
    public void IsolatedOfficeKeepsLastPermissionsAndCannotSpendNewFundsAfterReload()
    {
        Assert.True(_state.TryReassignRegion(Region, _local).Success);
        Assert.True(_state.SetDistrictPolicy(_hq, 30000, true, false).Success);
        Assert.True(_state.TrySetPaused(_tile, 0, LocalGrid.Center, true, out _));
        Assert.False(_state.GrantSupplement(_local, 30000).Success);
        Assert.False(_state.SetTemporaryDelegate(_hq, _local, true).Success);
        Assert.True(_state.SetDistrictPolicy(_hq, 60000, false, true).Success);
        Damage(0);
        Damage(1);
        var restored = Reload();
        Assert.Equal(AdministrationStatus.Degraded, restored.OfficeStatus(Region, _local));
        Assert.True(restored.BudgetFor(_local)!.TechnicalRepairs);
        Assert.False(restored.BudgetFor(_local)!.EnvironmentalRepairs);
        restored.Tick(restored.Workload(_local)!.ResponseHours!.Value + 1);
        Assert.Equal(30000, restored.BudgetFor(_hq)!.Spent);
        Assert.Equal(0, restored.BudgetFor(_local)!.Remaining);
        Assert.Equal(_local, Assert.Single(restored.BudgetFor(_hq)!.Expenses).OfficeId);
        Assert.Null(restored.BudgetFor(_hq)!.Request);
        Assert.True(restored.TrySetPaused(_tile, 0, LocalGrid.Center, false, out _));
        restored.Tick(1);
        Assert.False(restored.BudgetFor(_local)!.TechnicalRepairs);
        Assert.Equal(30000, restored.BudgetFor(_local)!.Remaining);
    }

    [Fact]
    public void DelegationMovesLoadOnceAndOverloadOnlyDelaysAutomaticResponse()
    {
        var before = _state.Workload(_hq)!;
        Assert.Equal(1, before.Coordination);
        Assert.Equal(1, before.ResponseHours);
        Assert.True(_state.TryReassignRegion(Region, _local).Success);
        var local = _state.Workload(_local)!;
        Assert.Equal(before.Infrastructure, local.Load);
        Assert.Equal(1, _state.Workload(_hq)!.Load);
        Assert.True(local.ResponseHours > 1);
        Assert.Equal(1 + 20 * (local.Load / local.Capacity - 1), local.ResponseHours!.Value, 8);
        _state.SetDistrictPolicy(_hq, 30000, true, false);
        Damage(0);
        Damage(1);
        _state.Tick(1);
        Assert.Null(_arrays[0].Failure!.RepairStartGameHour);
        Assert.True(_state.TryStartRepair(Region, _arrays[0].Id).Success);
        Assert.Equal(0, _state.BudgetFor(_local)!.Spent);
        _state.Tick(local.ResponseHours!.Value);
        var failure = _arrays[1].Failure!;
        Assert.True(failure.RepairStartGameHour > 1);
        Assert.Equal(18, FailureCatalogue.RepairHours(FailureCatalogue.PowerSurge, failure));
        Assert.Equal(_local, Assert.Single(_state.BudgetFor(_hq)!.Expenses).OfficeId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConcurrentBillsShareOneLimitAndAggregateNoticesInBothTiers(bool observed)
    {
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["moon"] = BakeFingerprint.From(_world.Manifest) });
        foreach (var (key, value) in CampaignDefaults.StartingStockpile)
            agency.Body("moon").Stockpile[key] = value;
        var simulation = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["moon"] = _state });
        _state.Meta.ActiveRegionIndex = observed ? Region : null;
        var notices = new List<string>();
        simulation.Notified += (_, text) => notices.Add(text);
        var credits = agency.Credits;
        _state.SetDistrictPolicy(_hq, 0, true, false);
        Damage(0);
        Damage(1);
        simulation.Advance(2);
        Assert.Single(notices, n => n.Contains("monthly limit"));
        Assert.Equal(new FundingRequest(2, 60000, 60000), _state.BudgetFor(_local)!.Request);
        Assert.Equal(credits - 120, agency.Credits);
        _state.SetDistrictPolicy(_hq, 30000, true, false);
        simulation.Advance(0.25);
        Assert.Single(_arrays, a => a.Failure?.RepairStartGameHour != null);
        Assert.Equal(credits - 135 - 30000, agency.Credits);
        var restored = Reload();
        var budget = restored.BudgetFor(_local)!;
        Assert.Equal(30000, budget.MonthlyLimit);
        Assert.Equal(30000, budget.Spent);
        Assert.Equal(new FundingRequest(1, 30000, 30000), budget.Request);
        Assert.True(restored.DeclineRequest(_local).Success);
        restored.Tick(0.25);
        Assert.Null(restored.BudgetFor(_hq)!.Request);
        Assert.True(restored.GrantSupplement(_hq, 30000).Success);
        restored.Tick(0.25);
        Assert.Equal(60000, restored.BudgetFor(_hq)!.Spent);
        Assert.Equal(2, restored.BudgetFor(_local)!.Expenses.Count);
        restored.Meta.GameTimeHours = 31 * 24 - 0.25;
        restored.Tick(0.25);
        var next = restored.BudgetFor(_hq)!;
        Assert.Equal(194602, next.Month);
        Assert.Equal(30000, next.Remaining);
        Assert.Equal(0, next.Supplement);
        Assert.Equal(0, next.Spent);
        Assert.Equal(2, next.Expenses.Count);
    }

    [Fact]
    public void PermissionsAndTreasuryGateSpendingAndPartialResponseSurvivesReload()
    {
        Damage(0, FailureCatalogue.DustIntrusionId);
        _state.SetDistrictPolicy(_hq, 18000, true, false);
        _state.Tick(1);
        Assert.Equal(0, _arrays[0].Failure!.ResponseProgress);
        _state.SetDistrictPolicy(_hq, 18000, false, true);
        _state.Tick(0.5);
        var restored = Reload();
        var failure = restored.Buildings(Region).Single(b => b.Id == _arrays[0].Id).Failure!;
        Assert.Equal(0.5, failure.ResponseProgress);
        restored.Meta.Credits = 100;
        restored.Tick(0.5);
        Assert.Null(failure.RepairStartGameHour);
        Assert.Empty(restored.BudgetFor(_hq)!.Expenses);
        restored.Meta.Credits = 20000;
        restored.Tick(0.25);
        Assert.NotNull(failure.RepairStartGameHour);
        Assert.Equal(18000, restored.BudgetFor(_hq)!.Spent);
    }

    [Fact]
    public void DestructionRequiresRebuildPermissionAndUsesNormalRepairTimer()
    {
        Assert.True(_state.TryDamageBuilding(Region, _arrays[0].Id, FailureCatalogue.PowerSurgeId, 1).Success);
        _state.SetDistrictPolicy(_hq, 100000, true, true);
        _state.Tick(2);
        Assert.Null(_arrays[0].Failure!.RepairStartGameHour);
        _state.SetServicePolicy(_local, false, false, true, false);
        _state.Tick(1);
        Assert.NotNull(_arrays[0].Failure!.RepairStartGameHour);
        Assert.Equal(BuildingStatus.Destroyed, _arrays[0].Status);
        _state.Tick(48);
        Assert.False(_arrays[0].HasDamage);
        var expense = Assert.Single(_state.BudgetFor(_hq)!.Expenses);
        Assert.Equal("Rebuild", expense.Cause);
        Assert.Equal(_arrays[0].Failure!.RepairCompleteGameHour, expense.CompletedGameHour);
    }

    [Fact]
    public void PreventiveJobsSurviveReloadAndManualWorkPreventsDoubleBilling()
    {
        _state.SetDistrictPolicy(_hq, 50000, false, false);
        _state.SetServicePolicy(_hq, true, false, false, false);
        _state.Meta.Stockpile["chemicals"] = 0;
        var notices = new List<string>();
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["moon"] = BakeFingerprint.From(_world.Manifest) });
        agency.CaptureFromBodyMeta("moon", _state.Meta);
        var simulation = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["moon"] = _state });
        simulation.Notified += (_, text) => notices.Add(text);
        simulation.Advance(1);
        Assert.Contains(notices, n => n.Contains("chemicals"));
        var restored = Reload();
        Assert.Equal(5, restored.DistrictJobs(_local).Count(j => j.Blocked != null));
        restored.Meta.Stockpile["chemicals"] = 5;
        Assert.True(restored.TryService(Region, _arrays[0].Id, ServiceKind.Preventive).Success);
        Assert.Equal(4, restored.DistrictJobs(_hq).Count);
        restored.Tick(1);
        Assert.Equal(4, restored.BudgetFor(_hq)!.Expenses.Count);
        Assert.Empty(restored.DistrictJobs(_hq));
        Assert.All(restored.Buildings(Region), b => Assert.True(b.Service.ProtectedUntil > 0));
    }

    [Fact]
    public void StockTargetsAndResearchGateApplyToManualAndDelegatedService()
    {
        _state.SetDistrictPolicy(_hq, 100000, false, false);
        _state.SetServicePolicy(_hq, false, true, false, true);
        _state.Meta.Stockpile["electronics"] = 0;
        _state.Tick(1);
        Assert.Equal(6, _state.Meta.Stockpile["electronics"]);
        Assert.False(_state.TryService(Region, _arrays[0].Id, ServiceKind.Upgrade).Success);
        Assert.Contains(_state.DistrictJobs(_hq), j => j.Blocked?.Contains("smelting") == true);
        _state.UnlockTech("smelting");
        _state.Tick(5);
        Assert.All(_arrays, b => Assert.True(b.Service.Upgraded));
        Assert.All(Reload().Buildings(Region), b => Assert.True(b.Service.Upgraded));
    }

    [Fact]
    public void ManualRepairWithdrawsBlockedRequestImmediately()
    {
        Damage(0);
        _state.SetDistrictPolicy(_hq, 0, true, true);
        _state.Tick(1);
        Assert.NotNull(_state.BudgetFor(_local)!.Request);
        Assert.True(_state.TryStartRepair(Region, _arrays[0].Id).Success);
        Assert.Null(_state.BudgetFor(_hq)!.Request);
        Assert.Empty(_state.DistrictJobs(_local));
    }

    public void Dispose()
    {
        _world.Dispose();
        _fixture.Dispose();
    }
}

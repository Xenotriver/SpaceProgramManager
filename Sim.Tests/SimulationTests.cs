using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using H3;
using H3.Algorithms;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hardware;
using Sim.Hex;
using Sim.Movement;
using Sim.Site;
using Sim.Time;
using Sim.World;
using Xunit;

namespace Sim.Tests;

/// <summary>
/// M1 simulation tests: the clock, seeded RNG, construction lifecycle, economy,
/// power idling, tech enforcement and deterministic replay.
/// </summary>
public class SimulationTests
{
    [Fact]
    public void Clock_AdvancesInFixedSteps_AndPauses()
    {
        var clock = new SimulationClock();
        clock.Reset(100.0);
        clock.SetSpeed(1);

        Assert.Equal(0, clock.Advance(0.2));
        Assert.Equal(1, clock.Advance(0.1));
        Assert.Equal(SimulationClock.FixedStepHours, clock.GameTimeHours - 100.0);
        Assert.Equal(2, clock.Advance(0.5));
        Assert.Equal(3 * SimulationClock.FixedStepHours, clock.GameTimeHours - 100.0);

        clock.SetSpeed(4);
        Assert.Equal(4, clock.Advance(0.25));
        clock.SetSpeed(8);
        Assert.Equal(4, clock.SpeedIndex);
        Assert.Equal(8, clock.Advance(0.25));

        clock.SetSpeed(0);
        Assert.Equal(0, clock.Advance(1.0));
        Assert.Equal(15 * SimulationClock.FixedStepHours, clock.GameTimeHours - 100.0);
        Assert.Equal(0.0, clock.PendingHours);
    }

    [Fact]
    public void Random_SameSeedAndState_ProducesSameSequence()
    {
        var first = new DeterministicRandom(12345);
        var second = new DeterministicRandom(12345);

        var expected = Enumerable.Range(0, 8).Select(_ => first.NextDouble()).ToList();
        var actual = Enumerable.Range(0, 8).Select(_ => second.NextDouble()).ToList();

        Assert.Equal(expected, actual);
        Assert.All(expected, value => Assert.InRange(value, 0.0, 1.0));

        second.State = first.State;
        Assert.Equal(first.NextULong(), second.NextULong());
    }

    [Fact]
    public void Construction_PlannedToUnderConstructionToOperational()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);

        var generator = MakeDef("generator", buildHours: 2.0, powerKw: -10.0);
        var habitat = MakeDef("habitat", buildHours: 4.0, powerKw: 5.0);
        var campaign = fixture.CreateCampaign(world, generator, habitat);

        Assert.True(campaign.TryPlace(generator, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(campaign.TryPlace(habitat, tile, fixture.NeighborOrdinals[0], LocalGrid.Center).Success);

        Assert.All(campaign.Buildings((ulong)fixture.Region),
            building => Assert.Equal(BuildingStatus.Planned, building.Status));

        campaign.Tick(1.0);
        var underConstruction = campaign.Buildings((ulong)fixture.Region);
        Assert.All(underConstruction, building =>
            Assert.Equal(BuildingStatus.UnderConstruction, building.Status));
        Assert.Equal(0.5, underConstruction[0].Progress, 3);
        Assert.Equal(0.25, underConstruction[1].Progress, 3);

        campaign.Tick(1.0);
        Assert.Equal(BuildingStatus.Operational, campaign.Buildings((ulong)fixture.Region)[0].Status);
        Assert.Equal(2.0, campaign.Buildings((ulong)fixture.Region)[0].ConstructionCompleteTime);

        campaign.Tick(2.0);
        var completed = campaign.Buildings((ulong)fixture.Region);
        Assert.All(completed, building =>
        {
            Assert.Equal(BuildingStatus.Operational, building.Status);
            Assert.Equal(1.0, building.Progress);
        });
    }

    [Fact]
    public void RestoringPower_ResumesReducedProductionWithoutRepairingDamage()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var lab = MakeDef("lab", powerKw: 5,
            throughput: new Dictionary<string, double> { ["samples"] = 4 }) with { SciencePerHour = 8 };
        var generator = MakeDef("generator", powerKw: -10);
        var campaign = fixture.CreateCampaign(world, lab, generator);
        Assert.True(campaign.TryPlace(lab, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var consumer = Assert.Single(campaign.Buildings(region));
        Assert.True(campaign.TryDamageBuilding(region, consumer.Id, FailureCatalogue.DustIntrusionId, 0.25).Success);
        campaign.Tick(1);
        Assert.Equal(OperationState.OperationalFailure, consumer.Operation);
        Assert.Contains("power deficit", consumer.StatusReason);
        Assert.Equal(0, campaign.Meta.Stockpile.GetValueOrDefault("samples"));
        Assert.True(campaign.TryPlace(generator, tile, fixture.NeighborOrdinals[0], LocalGrid.Center).Success);
        var science = campaign.Meta.SciencePoints;
        campaign.Tick(1);
        Assert.Equal(OperationState.Reduced, consumer.Operation);
        Assert.Equal(75, consumer.Health);
        Assert.Equal(3, campaign.Meta.Stockpile["samples"]);
        Assert.Equal(6, campaign.Meta.SciencePoints - science);
        Assert.Single(campaign.DamagedInstallations);
    }

    [Fact]
    public void PowerDeficit_IdlesConsumer_UntilGeneratorComesOnline()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var region = (ulong)fixture.Region;

        var habitat = MakeDef("habitat", powerKw: 5.0,
            throughput: new Dictionary<string, double> { ["oxygen"] = -0.1 });
        var generator = MakeDef("generator", powerKw: -10.0,
            throughput: new Dictionary<string, double> { ["power"] = 10.0 });
        var campaign = fixture.CreateCampaign(world, habitat, generator);

        Assert.True(campaign.TryPlace(habitat, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);

        campaign.Tick(0.25);
        var consumer = Assert.Single(campaign.Buildings(region));
        Assert.Equal(BuildingStatus.Idle, consumer.Status);
        Assert.Contains("power deficit", consumer.StatusReason);
        Assert.Equal(OperationState.OperationalFailure, consumer.Operation);
        Assert.False(consumer.HasDamage);
        Assert.Null(consumer.Failure);
        Assert.Equal(100, consumer.Health);
        Assert.True(campaign.GetEconomy(region).HasDeficit);

        Assert.True(campaign.TryPlace(generator, tile, fixture.NeighborOrdinals[0], LocalGrid.Center).Success);

        campaign.Tick(0.25);
        Assert.Equal(BuildingStatus.Operational, consumer.Status);
        Assert.Equal(string.Empty, consumer.StatusReason);
        Assert.False(campaign.GetEconomy(region).HasDeficit);
    }

    [Fact]
    public void Placement_ChargesExactCost_AndRefusesUnaffordableBuildings()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var campaign = fixture.CreateCampaign(world);
        var def = MakeDef("costly", cost: 10.0);

        campaign.Meta.Credits = 5.0;
        var refused = campaign.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center);
        Assert.False(refused.Success);
        Assert.Contains("not enough credits", refused.Error);
        Assert.Equal(5.0, campaign.Meta.Credits);
        Assert.Empty(campaign.Buildings((ulong)fixture.Region));

        campaign.Meta.Credits = 10.0;
        Assert.True(campaign.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.Equal(0.0, campaign.Meta.Credits);
        Assert.Single(campaign.Buildings((ulong)fixture.Region));
    }

    [Fact]
    public void TechRequirement_IsEnforcedInCampaignPreview()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var campaign = fixture.CreateCampaign(world);
        var def = MakeDef("restricted", requiredTech: "nuclear_power");

        var locked = campaign.Preview(def, tile, fixture.CenterOrdinal, LocalGrid.Center);
        Assert.False(locked.Success);
        Assert.Contains("requires tech", locked.Error);

        Assert.True(campaign.UnlockTech("nuclear_power"));
        Assert.True(campaign.Preview(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(
            campaign.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
    }

    [Fact]
    public void TechPurchase_SpendsScienceAndUnlocksTech()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var campaign = fixture.CreateCampaign(world);
        campaign.Meta.SciencePoints = 100.0;

        var result = campaign.TryPurchaseTech("nuclear_power");

        Assert.Equal(TechPurchaseStatus.Purchased, result.Status);
        Assert.True(result.Success);
        Assert.Equal(60.0, campaign.Meta.SciencePoints);
        Assert.True(campaign.IsTechUnlocked("nuclear_power"));
        Assert.Contains("Nuclear Power", result.Message);
    }

    [Fact]
    public void TechPurchase_RefusesUnknownAndDuplicateTechs()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var campaign = fixture.CreateCampaign(world);
        campaign.Meta.SciencePoints = 500.0;

        var unknown = campaign.TryPurchaseTech("not_a_tech");
        Assert.Equal(TechPurchaseStatus.UnknownTech, unknown.Status);
        Assert.Equal(500.0, campaign.Meta.SciencePoints);

        Assert.True(campaign.TryPurchaseTech("nuclear_power").Success);
        var duplicate = campaign.TryPurchaseTech("nuclear_power");
        Assert.Equal(TechPurchaseStatus.AlreadyUnlocked, duplicate.Status);
        Assert.Equal(460.0, campaign.Meta.SciencePoints);
    }

    [Fact]
    public void TechPurchase_RequiresPrerequisitesBeforeSpendingScience()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var campaign = fixture.CreateCampaign(world);
        campaign.Meta.SciencePoints = 500.0;

        var locked = campaign.TryPurchaseTech("deep_space_comms");
        Assert.Equal(TechPurchaseStatus.PrerequisitesMissing, locked.Status);
        Assert.Contains("radio_astronomy", locked.Message);
        Assert.Equal(500.0, campaign.Meta.SciencePoints);
        Assert.False(campaign.IsTechUnlocked("deep_space_comms"));

        Assert.True(campaign.TryPurchaseTech("nuclear_power").Success);
        Assert.True(campaign.TryPurchaseTech("radio_astronomy").Success);
        Assert.True(campaign.TryPurchaseTech("deep_space_comms").Success);
        Assert.Equal(190.0, campaign.Meta.SciencePoints);
    }

    [Fact]
    public void TechPurchase_RefusesInsufficientScienceWithoutChangingState()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var campaign = fixture.CreateCampaign(world);
        campaign.Meta.SciencePoints = 39.5;

        var result = campaign.TryPurchaseTech("nuclear_power");

        Assert.Equal(TechPurchaseStatus.InsufficientScience, result.Status);
        Assert.Contains("40", result.Message);
        Assert.Equal(39.5, campaign.Meta.SciencePoints);
        Assert.False(campaign.IsTechUnlocked("nuclear_power"));
    }

    [Fact]
    public void SameSeedAndTickSequence_ProducesSameState()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var def = MakeDef("habitat", buildHours: 3.0, powerKw: 5.0,
            throughput: new Dictionary<string, double> { ["oxygen"] = -0.1 });
        var first = fixture.CreateCampaign(world, def);
        var second = fixture.CreateCampaign(world, def);

        first.Meta.RngSeed = second.Meta.RngSeed = 99;
        first.Meta.RngState = second.Meta.RngState = 99;
        first.RestoreMeta(first.Meta);
        second.RestoreMeta(second.Meta);

        Assert.True(first.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(second.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        first.NextRandom();
        second.NextRandom();

        first.Tick(0.25);
        second.Tick(0.25);
        first.Tick(1.75);
        second.Tick(1.75);

        Assert.Equal(first.Meta.GameTimeHours, second.Meta.GameTimeHours);
        Assert.Equal(first.Meta.Credits, second.Meta.Credits);
        Assert.Equal(first.Meta.RngState, second.Meta.RngState);
        Assert.Equal(
            first.Meta.Stockpile.OrderBy(pair => pair.Key),
            second.Meta.Stockpile.OrderBy(pair => pair.Key));
        Assert.Equal(
            first.Buildings((ulong)fixture.Region).Select(b => (b.Status, b.Progress, b.StatusReason)),
            second.Buildings((ulong)fixture.Region).Select(b => (b.Status, b.Progress, b.StatusReason)));
    }

    [Fact]
    public void PentagonCell_HasExactlyFiveNeighbours()
    {
        var pentagon = H3Index.GetPentagons(6).First();

        Assert.True(pentagon.IsPentagon);
        var neighbours = pentagon.GridDiskDistances(1)
            .Where(cell => cell.Distance == 1)
            .ToList();

        Assert.Equal(5, neighbours.Count);
        Assert.Equal(5, neighbours.Select(cell => (ulong)cell.Index).Distinct().Count());
    }

    [Fact]
    public void Xlr11Contract_DeliversOneEngineAtATimeAcrossSavesAndPaysOnce()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MoonBuildings.All.Single(def => def.Id == EngineFactoryState.BuildingId);
        var campaign = fixture.CreateCampaign(world, factory, MakeDef("generator", powerKw: -5));
        campaign.Meta.RngState = 99;
        Assert.True(campaign.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var factoryId = Assert.Single(campaign.Buildings(index)).Id;
        campaign.Tick(factory.BuildTimeHours);
        Assert.True(campaign.TryPlace(MakeDef("generator", powerKw: -5), tile,
            fixture.NeighborOrdinals[0], LocalGrid.Center).Success);

        Assert.True(campaign.TryAcceptContract(ContractCatalogue.Xlr11OrderId).Success);
        var contractId = Assert.Single(campaign.ActiveContracts).Id;
        var counter = $"{ContractCatalogue.EngineCounterPrefix}{ContractCatalogue.Xlr11PresetId}";
        campaign.Meta.Stockpile[counter] = 100;
        Assert.Equal(ContractActionStatus.InsufficientStock, campaign.TryDeliverContract(contractId).Status);
        Assert.Equal(100, campaign.Meta.Stockpile[counter]);
        Assert.True(campaign.TryInstallEngineTooling(index, factoryId, ContractCatalogue.Xlr11PresetId, out _));
        Assert.True(campaign.TryQueueEngine(index, factoryId, ContractCatalogue.Xlr11PresetId, out _));
        Assert.True(campaign.TryQueueEngine(index, factoryId, ContractCatalogue.Xlr11PresetId, out _));

        var store = new CampaignStore(Path.Combine(fixture.Root, "xlr11-slot"));
        var fingerprint = BakeFingerprint.From(world.Manifest);
        var hours = EnginePresetCatalogue.Find(ContractCatalogue.Xlr11PresetId)!.Hours;
        campaign.Tick(hours);
        Assert.Equal(1L, campaign.EngineInventory[ContractCatalogue.Xlr11PresetId]);
        Assert.Equal(ContractActionStatus.Delivered, campaign.TryDeliverContract(contractId).Status);
        Assert.False(campaign.EngineInventory.ContainsKey(ContractCatalogue.Xlr11PresetId));
        Assert.Equal(1.0, campaign.ActiveContracts.Single().Progress[counter]);
        Assert.Equal(ContractActionStatus.InsufficientStock, campaign.TryDeliverContract(contractId).Status);

        store.SaveRegion(index, campaign.Buildings(index));
        store.SaveMeta(campaign.Meta, fingerprint);
        var resumed = fixture.CreateCampaign(world, factory, MakeDef("generator", powerKw: -5));
        resumed.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.Equal(2, resumed.InstallRegion(store.LoadRegion(index), tile).Loaded);
        Assert.Equal(1.0, resumed.ActiveContracts.Single().Progress[counter]);
        resumed.Tick(hours);
        Assert.Equal(1L, resumed.EngineInventory[ContractCatalogue.Xlr11PresetId]);
        Assert.Equal(ContractActionStatus.Delivered, resumed.TryDeliverContract(contractId).Status);
        Assert.Equal(2.0, resumed.Meta.Contracts.Single().Progress[counter]);
        Assert.Equal(ContractStatus.Completed, resumed.Meta.Contracts.Single().Status);
        Assert.Empty(resumed.ActiveContracts);
        Assert.False(resumed.EngineInventory.ContainsKey(ContractCatalogue.Xlr11PresetId));

        var credits = resumed.Meta.Credits;
        var science = resumed.Meta.SciencePoints;
        var payout = resumed.TryClaimReward(contractId);
        Assert.Equal(ContractActionStatus.Claimed, payout.Status);
        Assert.Equal(ContractCatalogue.Xlr11Order.CreditsReward * 1.1, payout.Credits);
        Assert.Equal(credits + payout.Credits, resumed.Meta.Credits);
        Assert.Equal(science + payout.Science, resumed.Meta.SciencePoints);
        Assert.Equal(ContractActionStatus.AlreadyClaimed, resumed.TryClaimReward(contractId).Status);
        store.SaveMeta(resumed.Meta, fingerprint);
        resumed.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.Equal(ContractActionStatus.AlreadyClaimed, resumed.TryClaimReward(contractId).Status);
        Assert.Equal(credits + payout.Credits, resumed.Meta.Credits);
        Assert.Equal(science + payout.Science, resumed.Meta.SciencePoints);
    }

    [Fact]
    public void EngineFactory_PersistsPaidFifoOrdersAndInventoryAcrossReload()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MoonBuildings.All.Single(def => def.Id == EngineFactoryState.BuildingId);
        var generator = MakeDef("generator", powerKw: -5);
        var campaign = fixture.CreateCampaign(world, factory, generator);
        campaign.Meta.RngState = 99;
        var first = EnginePresetCatalogue.All[0];
        var second = first;
        Assert.True(campaign.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var id = Assert.Single(campaign.Buildings(index)).Id;
        Assert.False(campaign.TryQueueEngine(index, id, first.Id, out _));

        campaign.Tick(factory.BuildTimeHours);
        var credits = campaign.Meta.Credits;
        var metals = campaign.Meta.Stockpile["metals"];
        Assert.False(campaign.TryQueueEngine(index, id, "unknown", out _));
        Assert.False(campaign.TryQueueEngine(index + 1, id, first.Id, out _));
        Assert.True(campaign.TryInstallEngineTooling(index, id, first.Id, out _));
        var toolingCost = CampaignState.ToolingCost(first);
        Assert.True(campaign.TryQueueEngine(index, id, first.Id, out _));
        Assert.True(campaign.TryQueueEngine(index, id, second.Id, out _));
        Assert.Equal(credits - toolingCost.Credits - first.Credits - second.Credits, campaign.Meta.Credits);
        Assert.Equal(metals - toolingCost.Metals - first.Metals - second.Metals, campaign.Meta.Stockpile["metals"]);
        Assert.False(campaign.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        campaign.Tick(2);
        Assert.Equal(first.Hours, campaign.Factory(id)!.Queue[0].RemainingHours);
        Assert.True(campaign.TryPlace(generator, tile, fixture.NeighborOrdinals[0], LocalGrid.Center).Success);
        Assert.Equal(0, campaign.Clear(tile));
        Assert.Equal(2, campaign.BuildingCount(index));
        Assert.True(campaign.TrySetPaused(tile, fixture.CenterOrdinal, LocalGrid.Center, true, out _));
        campaign.Tick(2);
        Assert.Equal(first.Hours, campaign.Factory(id)!.Queue[0].RemainingHours);
        Assert.True(campaign.TrySetPaused(tile, fixture.CenterOrdinal, LocalGrid.Center, false, out _));
        campaign.Tick(2);

        var store = new CampaignStore(Path.Combine(fixture.Root, "slot"));
        var fingerprint = BakeFingerprint.From(world.Manifest);
        store.SaveRegion(index, campaign.Buildings(index));
        store.SaveMeta(campaign.Meta, fingerprint);
        var reloaded = fixture.CreateCampaign(world);
        reloaded.RestoreMeta(store.LoadMeta(fingerprint));
        var savedCredits = reloaded.Meta.Credits;
        reloaded.Tick(1);
        Assert.Equal(first.Hours - 2, reloaded.Factory(id)!.Queue[0].RemainingHours);
        Assert.Equal(2, reloaded.InstallRegion(store.LoadRegion(index), tile).Loaded);
        reloaded.Tick(first.Hours - 2 + 0.25);
        Assert.Equal(1L, reloaded.EngineInventory[first.Id]);
        Assert.Equal(new EngineProductionOrder(second.Id, CampaignState.ProductionHours(second, 1) - 0.25), Assert.Single(reloaded.Factory(id)!.Queue));
        Assert.Equal(savedCredits, reloaded.Meta.Credits);
        store.SaveMeta(reloaded.Meta, fingerprint);
        reloaded.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.Equal(1L, reloaded.EngineInventory[first.Id]);
        Assert.True(reloaded.TryCancelEngineQueue(index, id));
        Assert.True(reloaded.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        reloaded.Tick(second.Hours);
        Assert.Equal(1L, reloaded.EngineInventory[first.Id]);
        Assert.Equal(savedCredits + factory.Cost["credits"], reloaded.Meta.Credits);
    }

    [Fact]
    public void EngineFactory_FullQueueAndUnfundedOrderDoNotCharge()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MakeDef(EngineFactoryState.BuildingId, powerKw: 5);
        var campaign = fixture.CreateCampaign(world, factory);
        Assert.True(campaign.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var id = Assert.Single(campaign.Buildings(index)).Id;
        var preset = EnginePresetCatalogue.All[0];
        var startingMetals = campaign.Meta.Stockpile["metals"];
        var startingCredits = campaign.Meta.Credits;
        campaign.Meta.Stockpile["metals"] = 0;
        Assert.False(campaign.TryQueueEngine(index, id, preset.Id, out _));
        Assert.Equal(startingCredits, campaign.Meta.Credits);
        Assert.Null(campaign.Factory(id));

        campaign.Meta.Stockpile["metals"] = startingMetals;
        var tooling = CampaignState.ToolingCost(preset);
        Assert.True(campaign.TryInstallEngineTooling(index, id, preset.Id, out _));
        for (var i = 0; i < EngineFactoryState.QueueCapacity; i++)
            Assert.True(campaign.TryQueueEngine(index, id, preset.Id, out _));
        Assert.False(campaign.TryQueueEngine(index, id, preset.Id, out _));
        Assert.Equal(startingCredits - tooling.Credits - EngineFactoryState.QueueCapacity * preset.Credits, campaign.Meta.Credits);
        Assert.Equal(startingMetals - tooling.Metals - EngineFactoryState.QueueCapacity * preset.Metals, campaign.Meta.Stockpile["metals"]);
        Assert.Equal(EngineFactoryState.QueueCapacity, campaign.Factory(id)!.Queue.Count);
    }

    [Fact]
    public void EngineFactory_BatchAndSinglesLearnAtTheSameRateAndRetainHalfOnChangeover()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MakeDef(EngineFactoryState.BuildingId);
        var preset = EnginePresetCatalogue.All[0];
        foreach (var batch in new[] { true, false })
        {
            var campaign = new CampaignState(world, new BuildingRegistry(new[] { factory }))
                { Reliability = new ReliabilitySettings(0) };
            campaign.Meta.Stockpile["metals"] = 10000;
            Assert.True(campaign.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
            var id = Assert.Single(campaign.Buildings(index)).Id;
            Assert.True(campaign.TryInstallEngineTooling(index, id, preset.Id, out _));
            var credits = campaign.Meta.Credits;
            var metals = campaign.Meta.Stockpile["metals"];
            if (batch)
                for (var i = 0; i < 3; i++)
                    Assert.True(campaign.TryQueueEngine(index, id, preset.Id, out _));
            for (var i = 0; i < 3; i++)
            {
                if (!batch) Assert.True(campaign.TryQueueEngine(index, id, preset.Id, out _));
                campaign.Tick(CampaignState.ProductionHours(preset, i) - 0.125);
                Assert.Equal(0.125, campaign.Factory(id)!.Queue[0].RemainingHours, 7);
                campaign.Tick(0.125);
                Assert.Equal(i + 1, campaign.EngineInventory[preset.Id]);
                Assert.All(campaign.Factory(id)!.Queue, order => Assert.NotNull(order.Reservation));
            }
            Assert.Equal(credits - 3 * preset.Credits, campaign.Meta.Credits);
            Assert.Equal(metals - 3 * preset.Metals, campaign.Meta.Stockpile["metals"]);
            Assert.True(campaign.TryInstallEngineTooling(index, id, EnginePresetCatalogue.All[1].Id, out _));
            Assert.Equal(1, campaign.Factory(id)!.CompletedWithTooling);
            Assert.True(campaign.TryInstallEngineTooling(index, id, preset.Id, out _));
            Assert.Equal(0, campaign.Factory(id)!.CompletedWithTooling);
        }
    }

    [Fact]
    public void EngineFactory_RefundsOnlyUnusedInputsOnceAcrossReloadAndRejectsInflatedReservations()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MakeDef(EngineFactoryState.BuildingId);
        var campaign = new CampaignState(world, new BuildingRegistry(new[] { factory }))
            { Reliability = new ReliabilitySettings(0) };
        var preset = EnginePresetCatalogue.All[0];
        Assert.True(campaign.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var id = Assert.Single(campaign.Buildings(index)).Id;
        Assert.True(campaign.TryInstallEngineTooling(index, id, preset.Id, out _));
        var credits = campaign.Meta.Credits;
        var metals = campaign.Meta.Stockpile["metals"];
        Assert.True(campaign.TryQueueEngine(index, id, preset.Id, out _));
        Assert.True(campaign.TryCancelEngineQueue(index, id));
        Assert.Equal(credits, campaign.Meta.Credits);
        Assert.Equal(metals, campaign.Meta.Stockpile["metals"]);
        for (var i = 0; i < 3; i++)
            Assert.True(campaign.TryQueueEngine(index, id, preset.Id, out _));
        campaign.Tick(preset.Hours + 0.25);

        var store = new CampaignStore(Path.Combine(fixture.Root, "refund"));
        var fingerprint = BakeFingerprint.From(world.Manifest);
        store.SaveMeta(campaign.Meta, fingerprint);
        campaign.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.True(campaign.TryCancelEngineQueue(index, id));
        Assert.False(campaign.TryCancelEngineQueue(index, id));
        Assert.Equal(credits - 2 * preset.Credits, campaign.Meta.Credits);
        Assert.Equal(metals - 2 * preset.Metals, campaign.Meta.Stockpile["metals"]);
        Assert.Equal(1, campaign.EngineInventory[preset.Id]);
        Assert.Equal(1, campaign.Factory(id)!.CompletedWithTooling);

        var json = JsonNode.Parse(File.ReadAllText(store.MetaPath))!;
        json["engineFactories"]![id.ToString("D")]![1]!["reservation"]!["credits"] = preset.Credits + 1;
        File.WriteAllText(store.MetaPath, json.ToJsonString());
        Assert.Throws<InvalidDataException>(() => store.LoadMeta(fingerprint));
    }

    [Fact]
    public void EngineFactory_ToolingLearningAndChangeoverSurviveReloadWithoutFreeWork()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MakeDef(EngineFactoryState.BuildingId);
        var campaign = fixture.CreateCampaign(world, factory);
        // A wall-clock-derived RNG seed can randomly damage the factory before
        // its first order finishes; this test covers tooling, not hazards.
        campaign.Random.State = 1;
        campaign.Meta.RngState = 1;
        var first = EnginePresetCatalogue.All[0];
        var second = EnginePresetCatalogue.All[1];
        Assert.True(campaign.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var id = Assert.Single(campaign.Buildings(index)).Id;

        Assert.False(campaign.TryQueueEngine(index, id, first.Id, out _));
        Assert.False(campaign.TryInstallEngineTooling(index, id, "unknown", out _));
        Assert.True(campaign.TryInstallEngineTooling(index, id, first.Id, out _));
        Assert.False(campaign.TryInstallEngineTooling(index, id, first.Id, out _));
        Assert.True(campaign.TryQueueEngine(index, id, first.Id, out _));
        Assert.False(campaign.TryQueueEngine(index, id, second.Id, out _));
        Assert.False(campaign.TryInstallEngineTooling(index, id, second.Id, out _));
        campaign.Tick(first.Hours);
        Assert.Equal(1, campaign.Factory(id)!.CompletedWithTooling);
        Assert.Empty(campaign.Factory(id)!.Queue);

        var store = new CampaignStore(Path.Combine(fixture.Root, "tooling-slot"));
        var fingerprint = BakeFingerprint.From(world.Manifest);
        store.SaveRegion(index, campaign.Buildings(index));
        store.SaveMeta(campaign.Meta, fingerprint);
        var resumed = fixture.CreateCampaign(world, factory);
        resumed.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.Equal(1, resumed.Factory(id)!.CompletedWithTooling);
        Assert.Equal(first.Id, resumed.Factory(id)!.ToolingPresetId);
        Assert.Equal(1, resumed.InstallRegion(store.LoadRegion(index), tile).Loaded);
        Assert.True(resumed.TryQueueEngine(index, id, first.Id, out _));
        Assert.Equal(CampaignState.ProductionHours(first, 1), Assert.Single(resumed.Factory(id)!.Queue).RemainingHours);
        Assert.True(resumed.TryCancelEngineQueue(index, id));

        var cost = CampaignState.ToolingCost(second);
        var credits = resumed.Meta.Credits;
        var metals = resumed.Meta.Stockpile["metals"];
        Assert.True(resumed.TryInstallEngineTooling(index, id, second.Id, out _));
        Assert.Equal(credits - cost.Credits, resumed.Meta.Credits);
        Assert.Equal(metals - cost.Metals, resumed.Meta.Stockpile["metals"]);
        Assert.Equal(0, resumed.Factory(id)!.CompletedWithTooling);
        Assert.Equal(second.Hours, CampaignState.ProductionHours(second, resumed.Factory(id)!.CompletedWithTooling));
        Assert.Equal(second.Hours * 0.75, CampaignState.ProductionHours(second, 100));
        Assert.True(resumed.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        Assert.Null(resumed.Factory(id));
    }

    [Fact]
    public void EngineFactory_OldV5PaidQueueCompletesWithoutToolingOrExtraCharges()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MakeDef(EngineFactoryState.BuildingId);
        var campaign = fixture.CreateCampaign(world, factory);
        var preset = EnginePresetCatalogue.All[0];
        Assert.True(campaign.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var id = Assert.Single(campaign.Buildings(index)).Id;
        Assert.True(campaign.TryInstallEngineTooling(index, id, preset.Id, out _));
        Assert.True(campaign.TryQueueEngine(index, id, preset.Id, out _));
        var store = new CampaignStore(Path.Combine(fixture.Root, "old-v5-slot"));
        var fingerprint = BakeFingerprint.From(world.Manifest);
        store.SaveRegion(index, campaign.Buildings(index));
        store.SaveMeta(campaign.Meta, fingerprint);
        var json = JsonNode.Parse(File.ReadAllText(store.MetaPath))!.AsObject();
        json["version"] = 5;
        json["engineFactories"]![id.ToString("D")]![0]!.AsObject().Remove("reservation");
        json.Remove("factoryTooling");
        json.Remove("rockets");
        File.WriteAllText(store.MetaPath, json.ToJsonString());
        var original = File.ReadAllText(store.MetaPath);

        var resumed = fixture.CreateCampaign(world, factory);
        resumed.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.Equal(original, File.ReadAllText(store.MetaPath));
        Assert.Null(resumed.Factory(id)!.ToolingPresetId);
        Assert.Equal(1, resumed.InstallRegion(store.LoadRegion(index), tile).Loaded);
        var credits = resumed.Meta.Credits;
        var metals = resumed.Meta.Stockpile["metals"];
        resumed.Tick(preset.Hours);
        Assert.Equal(1L, resumed.EngineInventory[preset.Id]);
        Assert.Equal(credits, resumed.Meta.Credits);
        Assert.Equal(metals, resumed.Meta.Stockpile["metals"]);
        Assert.False(resumed.TryQueueEngine(index, id, preset.Id, out _));

        var invalid = JsonNode.Parse(original)!.AsObject();
        invalid["factoryTooling"] = new JsonObject
        {
            [id.ToString("D")] = new JsonObject { ["presetId"] = "unknown", ["completed"] = 0 },
        };
        File.WriteAllText(store.MetaPath, invalid.ToJsonString());
        var unsupported = File.ReadAllText(store.MetaPath);
        Assert.Throws<InvalidDataException>(() => store.LoadMeta(fingerprint));
        Assert.Equal(unsupported, File.ReadAllText(store.MetaPath));
    }

    [Fact]
    public void ReleasedRevision_FlowsThroughProductionFlightAndOneRewardAcrossReloads()
    {
        using var fixture = new Fixture(KnownBodies.Earth);
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MakeDef(EngineFactoryState.BuildingId, powerKw: 5);
        var pad = MakeDef("landing_pad");
        var generator = MakeDef("generator", powerKw: -5);
        var state = fixture.CreateCampaign(world, factory, pad, generator);
        var design = EnginePresetCatalogue.Find("aerojet_wac_corporal")!.Design with { TestPropellantMassKg = 164 };
        var preset = Assert.IsType<EnginePreset>(state.ReleaseDesign(design));
        Assert.Same(preset, state.ReleaseDesign(design));
        Assert.NotEqual(preset.Id, state.ReleaseDesign(design with { TestPropellantMassKg = 165 })!.Id);
        Assert.True(state.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var id = Assert.Single(state.Buildings(index)).Id;
        Assert.True(state.TryPlace(generator, tile, fixture.NeighborOrdinals[0], LocalGrid.Center).Success);
        Assert.True(state.TryPlace(pad, tile, fixture.NeighborOrdinals[1], LocalGrid.Center).Success);
        Assert.True(state.TryInstallEngineTooling(index, id, preset.Id, out _));
        Assert.True(state.TryQueueEngine(index, id, preset.Id, out _));
        var store = new CampaignStore(Path.Combine(fixture.Root, "revision-slot"));
        var fingerprint = BakeFingerprint.From(world.Manifest);
        void Reload()
        {
            store.SaveMeta(state.Meta, fingerprint);
            state.RestoreMeta(store.LoadMeta(fingerprint));
        }
        Reload();
        Assert.Equal(design, state.ResolveEngine(preset.Id)!.Design);
        state.Tick(preset.Hours);
        var metals = state.Meta.Stockpile["metals"];
        state.Meta.Stockpile["chemicals"] = 1;
        Assert.False(state.TryAssembleRocket(preset.Id, 100, 164, 0.3, out _, out _));
        Assert.Equal(metals, state.Meta.Stockpile["metals"]);
        Assert.Equal(1, state.EngineInventory[preset.Id]);
        state.Meta.Stockpile["chemicals"] = 2;
        Assert.True(state.TryAssembleRocket(preset.Id, 100, 164, 0.3, out var rocket, out _));
        Assert.Equal(metals - 1, state.Meta.Stockpile["metals"]);
        Assert.Equal(0, state.Meta.Stockpile["chemicals"]);
        Assert.True(state.TryAcceptContract(ContractCatalogue.TestFlightId).Success);
        var contract = Assert.Single(state.ActiveContracts);
        Assert.False(state.TryDeliverContract(contract.Id).Success);
        Reload();
        Assert.Equal(rocket, Assert.Single(state.Hangar));
        Assert.True(state.TryLaunchRocket(index, rocket!.Id, out var flight, out _));
        Assert.True(flight!.ApogeeKm >= 1);
        Assert.Empty(state.Hangar);
        Reload();
        Assert.Equal(flight, Assert.Single(state.FlightHistory).Flight);
        Assert.Equal(ContractStatus.Completed, Assert.Single(state.Meta.Contracts).Status);
        Assert.Equal(150000, state.TryClaimReward(contract.Id).Credits);
        Reload();
        Assert.Equal(ContractActionStatus.AlreadyClaimed, state.TryClaimReward(contract.Id).Status);
        Assert.False(state.TryLaunchRocket(index, rocket.Id, out _, out _));
    }

    [Fact]
    public void FinishedEngine_AssemblesOneRocketAndFliesOnceAcrossV6Save()
    {
        using var fixture = new Fixture(KnownBodies.Earth);
        using var world = fixture.Open();
        var index = (ulong)fixture.Region;
        var tile = world.GetRegion(index);
        var factory = MakeDef(EngineFactoryState.BuildingId, powerKw: 5);
        var pad = MakeDef("landing_pad");
        var generator = MakeDef("generator", powerKw: -5);
        var preset = EnginePresetCatalogue.Find("aerojet_wac_corporal")!;
        var campaign = fixture.CreateCampaign(world, factory, pad, generator);
        Assert.True(campaign.TryPlace(factory, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var id = Assert.Single(campaign.Buildings(index)).Id;
        Assert.True(campaign.TryPlace(generator, tile, fixture.NeighborOrdinals[0], LocalGrid.Center).Success);
        Assert.True(campaign.TryInstallEngineTooling(index, id, preset.Id, out _));
        Assert.True(campaign.TryQueueEngine(index, id, preset.Id, out _));
        campaign.Tick(preset.Hours);
        Assert.Equal(1L, campaign.EngineInventory[preset.Id]);
        Assert.False(campaign.TryAssembleRocket(preset.Id, 0, 165, 0.3, out _, out _));
        Assert.True(campaign.TryAssembleRocket(preset.Id, 100, 165, 0.3, out var rocket, out _));
        Assert.False(campaign.EngineInventory.ContainsKey(preset.Id));
        Assert.False(campaign.TryAssembleRocket(preset.Id, 100, 165, 0.3, out _, out _));
        Assert.False(campaign.TryLaunchRocket(index, rocket!.Id, out _, out _));
        Assert.True(campaign.TryPlace(pad, tile, fixture.NeighborOrdinals[1], LocalGrid.Center).Success);

        var store = new CampaignStore(Path.Combine(fixture.Root, "rocket-slot"));
        var fingerprint = BakeFingerprint.From(world.Manifest);
        store.SaveRegion(index, campaign.Buildings(index));
        store.SaveMeta(campaign.Meta, fingerprint);
        var reloaded = fixture.CreateCampaign(world, factory, pad, generator);
        reloaded.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.Equal(3, reloaded.InstallRegion(store.LoadRegion(index), tile).Loaded);
        Assert.Equal(rocket, Assert.Single(reloaded.Rockets));
        Assert.True(reloaded.TryLaunchRocket(index, rocket.Id, out var flight, out _));
        Assert.True(flight!.LiftedOff);
        Assert.True(flight.ApogeeKm > 0);
        Assert.False(reloaded.TryLaunchRocket(index, rocket.Id, out _, out _));
        Assert.False(reloaded.TryDisassembleRocket(rocket.Id, out _));
        store.SaveMeta(reloaded.Meta, fingerprint);
        reloaded.RestoreMeta(store.LoadMeta(fingerprint));
        var launched = Assert.Single(reloaded.Rockets);
        Assert.Equal(flight, launched.Flight);
        Assert.False(reloaded.EngineInventory.ContainsKey(preset.Id));

        // A full history can coexist with a new active rocket.
        var archive = JsonNode.Parse(File.ReadAllText(store.MetaPath))!.AsObject();
        var rockets = archive["rockets"]!.AsArray();
        for (int i = 1; i < CampaignState.MaxRockets; i++)
        {
            var copy = rockets[0]!.DeepClone();
            copy["id"] = Guid.NewGuid();
            rockets.Add(copy);
        }
        archive["engineInventory"]![preset.Id] = 1;
        File.WriteAllText(store.MetaPath, archive.ToJsonString());
        reloaded.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.True(reloaded.TryAssembleRocket(preset.Id, 100, 165, 0.3, out _, out _));
        store.SaveMeta(reloaded.Meta, fingerprint);
        reloaded.RestoreMeta(store.LoadMeta(fingerprint));
        Assert.Equal(CampaignState.MaxRockets, reloaded.FlightHistory.Count);
        Assert.Single(reloaded.Hangar);

        var tampered = JsonNode.Parse(File.ReadAllText(store.MetaPath))!.AsObject();
        tampered["rockets"]![0]!["presetId"] = "missing-preset";
        File.WriteAllText(store.MetaPath, tampered.ToJsonString());
        var original = File.ReadAllText(store.MetaPath);
        Assert.Throws<InvalidDataException>(() => store.LoadMeta(fingerprint));
        Assert.Equal(original, File.ReadAllText(store.MetaPath));
    }

    [Fact]
    public void TestResources_IncludeUnownedMaterialsAndPersistExactOverrides()
    {
        using var fixture = new Fixture();
        using var world = fixture.Open();
        var campaign = fixture.CreateCampaign(world);
        var ids = campaign.TestResourceIds();
        Assert.Contains("metals", ids);
        Assert.Contains("radioactives", ids);
        Assert.Contains("regolith", ids);
        Assert.Contains("refined_metals", ids);
        Assert.DoesNotContain("power", ids);
        Assert.DoesNotContain("cargo", ids);
        Assert.DoesNotContain("credits", ids);

        Assert.False(campaign.TrySetTestResource("metals", -1, out _));
        Assert.False(campaign.TrySetTestResource("metals", double.PositiveInfinity, out _));
        Assert.False(campaign.TrySetTestResource("unknown", 1, out _));
        Assert.Equal(250, campaign.Meta.Stockpile["metals"]);
        Assert.True(campaign.TrySetTestResource("metals", 0, out _));
        Assert.True(campaign.TrySetTestResource("metals", 500.5, out _));
        Assert.True(campaign.TrySetTestResource("regolith", 0, out _));
        Assert.True(campaign.TrySetTestResource("radioactives", 10, out _));
        Assert.True(campaign.TrySetTestResource("credits", 1234, out _));
        Assert.True(campaign.TrySetTestResource("science", 17.5, out _));

        var store = new CampaignStore(Path.Combine(fixture.Root, "test-resources-slot"));
        var fingerprint = BakeFingerprint.From(world.Manifest);
        store.SaveMeta(campaign.Meta, fingerprint);
        var restored = store.LoadMeta(fingerprint);
        Assert.Equal(500.5, restored.Stockpile["metals"]);
        Assert.Equal(0, restored.Stockpile["regolith"]);
        Assert.Equal(10, restored.Stockpile["radioactives"]);
        Assert.Equal(1234, restored.Credits);
        Assert.Equal(17.5, restored.SciencePoints);
    }

    internal static BuildingDef MakeDef(
        string id,
        double buildHours = 0.0,
        double powerKw = 0.0,
        IReadOnlyDictionary<string, double>? throughput = null,
        string requiredTech = "",
        double cost = 1.0)
        => new()
        {
            Id = id,
            DisplayName = id,
            Category = BuildingCategory.Special,
            MinSiteScore = 0.0,
            MaxSlopeM = 500.0,
            AllowSingleCellCrater = true,
            Cost = new Dictionary<string, double> { ["credits"] = cost },
            BuildTimeHours = buildHours,
            PowerKw = powerKw,
            ThroughputPerHour = throughput ?? new Dictionary<string, double>(),
            RequiredTech = requiredTech,
        };

    internal sealed class Fixture : IDisposable
    {
        private const int FineResolution = 6;
        private const int RegionResolution = 3;
        private readonly string _bodyKey;

        public Fixture(string bodyKey = "sim-test", string biomeId = "test.buildable")
        {
            _bodyKey = bodyKey;
            Region = HexGrid.FromLatLon(0.41590091884368713, 0.23004777276206262, RegionResolution);
            Cells = HexGrid.FineHexesInRegion(Region, FineResolution);

            var ordinalByHex = new Dictionary<ulong, int>();
            for (var i = 0; i < Cells.Count; i++)
                ordinalByHex[(ulong)Cells[i]] = i;

            CenterOrdinal = Enumerable.Range(0, Cells.Count).First(ordinal =>
                Cells[ordinal].GridDiskDistances(1)
                    .Where(cell => cell.Distance == 1)
                    .All(cell => ordinalByHex.ContainsKey((ulong)cell.Index)));

            NeighborOrdinals = Cells[CenterOrdinal].GridDiskDistances(1)
                .Where(cell => cell.Distance == 1)
                .Select(cell => ordinalByHex[(ulong)cell.Index])
                .ToList();

            Registry = new BuildingRegistry(Array.Empty<BuildingDef>());

            Root = Path.Combine(Path.GetTempPath(), "spm-sim-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Root, _bodyKey));
            Save(biomeId);
        }

        public H3Index Region { get; }

        public IReadOnlyList<H3Index> Cells { get; }

        public int CenterOrdinal { get; }

        public IReadOnlyList<int> NeighborOrdinals { get; }

        public BuildingRegistry Registry { get; private set; }

        public string Root { get; }

        public BodyWorld Open() => BodyWorld.Open(_bodyKey, Root);

        public CampaignState CreateCampaign(BodyWorld world, params BuildingDef[] defs)
        {
            if (defs.Length > 0)
                Registry = new BuildingRegistry(defs);

            return new CampaignState(world, Registry);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // Temp cleanup is best-effort.
            }
        }

        private void Save(string biomeId)
        {
            var biomes = new byte[Cells.Count];
            var elevations = new short[Cells.Count];
            var craters = new CraterKind[Cells.Count];
            var length = TileFormat.HeaderBytes + Cells.Count * TileFormat.RecordBytes;

            using (var stream = File.Create(Path.Combine(Root, _bodyKey, "fine.bin")))
            {
                var header = new byte[TileFormat.HeaderBytes];
                Encoding.ASCII.GetBytes(TileFormat.Magic, header);
                BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), TileFormat.Version);
                BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), FineResolution);
                BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), RegionResolution);
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)Cells.Count);
                stream.Write(header);

                var record = new byte[TileFormat.RecordBytes];
                record[0] = 0; // buildable biome code
                for (var i = 0; i < Cells.Count; i++)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(1), elevations[i]);
                    record[3] = (byte)craters[i];
                    stream.Write(record);
                }
            }

            var manifest = JsonSerializer.Serialize(new
            {
                format = "spm-region-tiles",
                version = TileFormat.Version,
                generatedUtc = "2026-01-01T00:00:00+00:00",
                body = new { key = _bodyKey, displayName = "Sim Test Body", radiusKm = 1737.4 },
                fineResolution = FineResolution,
                regionResolution = RegionResolution,
                recordBytes = TileFormat.RecordBytes,
                tileHeaderBytes = TileFormat.HeaderBytes,
                tilesFile = "fine.bin",
                biomes = new object[]
                {
                    new { code = 0, id = biomeId, displayName = "Buildable", elevationRank = 1, buildable = true },
                },
                sources = new Dictionary<string, string>(),
                regions = new object[]
                {
                    new
                    {
                        index = ((ulong)Region).ToString(CultureInfo.InvariantCulture),
                        dominantBiome = 0,
                        hexCount = Cells.Count,
                        offset = 0L,
                        length,
                    },
                },
            });

            File.WriteAllText(Path.Combine(Root, _bodyKey, "manifest.json"), manifest);
        }
    }
}

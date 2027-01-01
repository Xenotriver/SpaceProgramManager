using System.Text.Json.Nodes;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyIndustryTests
{
    [Fact]
    public void EveryBatchBalancesMassAndHasResearchAndPowerOnAllBodies()
    {
        foreach (var recipe in Recipe.Catalogue)
        {
            Assert.InRange(recipe.WasteKg, 0, .011);
            Assert.True(recipe.EnergyKwh > 0);
            Assert.True(TechCatalogue.IsKnown(recipe.Research));
            foreach (var body in new[] { "earth", "mars", "moon" })
            {
                var plant = BuildingCatalogue.RegistryFor(body)[recipe.Plant];
                Assert.Equal(recipe.Research, plant.RequiredTech);
                Assert.Equal(recipe.EnergyKwh, recipe.Hours * plant.PowerKw);
            }
        }
    }

    [Fact]
    public void IceToOxygenRequiresBothResearchAndTheRightPlant()
    {
        using var s = new Site();
        var melt = Recipe.Catalogue[4];
        var split = Recipe.Catalogue[5];
        Assert.Contains("Research", s.State.BatchBlock(s.Water, melt));
        Assert.False(s.State.QueueBatch(s.Region, s.Water.Id, melt));
        s.State.UnlockTech(melt.Research);
        s.State.UnlockTech(split.Research);
        Assert.Contains("Electrolyzer", s.State.BatchBlock(s.Water, split));
        Assert.False(s.State.QueueBatch(s.Region, s.Water.Id, split));
        s.Body.Deposits[s.Hex] = new() { IceKg = 10 };
        var start = s.Body.Total("water");
        var oxygen = s.Body.Total("oxygen");
        s.Sim.Advance(2);
        Assert.Equal(10, s.Body.Total("ice"));
        Assert.True(s.State.QueueBatch(s.Region, s.Water.Id, melt));
        s.Sim.Advance(1);
        Assert.True(s.State.QueueBatch(s.Region, s.Cell.Id, split));
        s.Sim.Advance(2);
        Assert.Equal(start + 9, s.Body.Total("water"));
        Assert.Equal(oxygen + 620, s.Body.Total("oxygen"));
    }

    [Fact]
    public void IssuedVersionTenSmelterBatchFinishesOnceWithoutNewResearch()
    {
        using var s = new Site();
        var job = s.Body.Orders[s.Mill.Id] = new(s.Mill.Id, 2);
        job.Advance(s.Body.Depot, .5);
        var save = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        save.Save(s.Agency);
        var root = JsonNode.Parse(File.ReadAllText(save.MetaPath))!;
        var orders = root["state"]!["bodies"]!["earth"]!["orders"]!.AsObject();
        Assert.True(orders.Single().Value!.AsObject().Remove("priority"));
        File.WriteAllText(save.MetaPath, root.ToJsonString());
        var restored = save.Load(s.Agency.Fingerprints);
        Assert.Equal(2, restored.Body("earth").Orders[s.Mill.Id].Priority);
        var sim = new AgencySimulation(restored, new Dictionary<string, CampaignState> { ["earth"] = s.State });
        sim.Advance(2);
        Assert.Equal(1, restored.Body("earth").Total("components"));
        Assert.Empty(restored.Body("earth").Depot.Holds);
        Assert.False(s.State.QueueBatch(s.Region, s.Mill.Id, Recipe.Catalogue[2]));
    }

    [Fact]
    public void SomReplansAroundBrokenSmelterAndUsesOneBatchAtATime()
    {
        using var s = new Site();
        s.State.UnlockTech("smelting");
        s.State.UnlockTech("fabrication");
        Assert.True(s.State.TryUpgradeHabitat(s.Region, s.Office.Id).Success);
        Assert.True(s.State.TryHireAdministrator(s.Region, s.Office.Id).Success);
        Assert.True(s.State.SetDistrictPolicy(s.Office.Id, 5000, false, false).Success);
        Assert.True(s.Body.Depot.TryChange(new Dictionary<string, double> { ["metals"] = -s.Body.Total("metals"), ["ore"] = 10 }));
        var target = new Demand(s.Hex, "spare_parts", 2, 2, 2, 0, 1, true) { DeadlineHour = 15 };
        s.Body.Demands.Add(target);
        var plan = s.State.PlanIndustry(s.Hex, target.Resource, 2);
        Assert.Null(plan.Blocked);
        Assert.Equal(new[] { "Smelt ore", "Components", "Spare parts" }, plan.Steps.Select(p => p.Recipe.Name));
        Assert.Equal(4, plan.Hours);
        s.Sim.Advance(3.25);
        var job = s.Body.Orders[s.Mill.Id];
        Assert.Equal(ProductionStage.InProgress, job.Stage);
        Assert.True(s.State.TryDamageBuilding(s.Region, s.Mill.Id, FailureCatalogue.PowerSurgeId, 1).Success);
        s.Sim.Advance(2);
        Assert.Equal(10, job.Buffer["ore"]);
        Assert.Contains("offline", s.State.PlanIndustry(s.Hex, target.Resource, 2).Blocked);
        Assert.Empty(s.Agency.Shipments);
        Assert.True(s.State.SetBatchPriority(job.Id, 0));
        Assert.False(s.State.SetBatchPriority(job.Id, 5));
        s.Mill.Failure = null;
        s.Mill.Status = BuildingStatus.Operational;
        s.Sim.Advance(10);
        Assert.Empty(s.Agency.Shipments);
        Assert.Equal(2, s.Body.Total("spare_parts"));
        Assert.Equal(6, s.Body.Total("metals"));
        Assert.Empty(s.Body.Depot.Holds);
        Assert.Single(s.Body.Ledger.History, m => m.Resource == "components" && m.Delta > 0);
    }

    [Fact]
    public void UnitCostAllocatesCoProductsOnceAndImportShareUsesReceipts()
    {
        using var s = new Site();
        // One part consumes half a component, one kg of metal and a
        // mass-allocated tenth of a smelting batch.
        var cost = IndustryCost.Unit("spare_parts", raw => new(0, 0, raw == "ore" ? 1 : 0, 0, 2));
        Assert.Equal(1, cost.Materials, 8);
        Assert.Equal(4, cost.Energy, 8);
        Assert.Equal(4.8, cost.Labour, 8);
        Assert.Equal(1.2, cost.Upkeep, 8);
        Assert.Equal(13, cost.Total, 8);
        var purchased = IndustryCost.Unit("spare_parts", _ => new(0, 0, 1, 0, 2));
        Assert.Equal(1, purchased.Materials);
        Assert.Equal(1, purchased.Energy);
        Assert.Equal(1, purchased.Transport);
        var ledger = s.Body.Ledger.History;
        ledger.Enqueue(new(0, MaterialReason.Processing, "spare_parts", 6, s.Hex, null, null, 0, null));
        ledger.Enqueue(new(0, MaterialReason.Surface, "spare_parts", 2, s.Hex, null, null, 0, null));
        ledger.Enqueue(new(0, MaterialReason.Maintenance, "spare_parts", -8, s.Hex, null, null, 0, null));
        var flow = s.State.IndustryReceipts(s.Hex, "spare_parts");
        Assert.Equal(.25, flow.ImportShare);
        Assert.Equal(.75, flow.LocalCoverage);
        Assert.Equal(.5, flow.Transport);
        s.Agency.GameTimeHours = 73;
        Assert.Null(s.State.IndustryReceipts(s.Hex, "spare_parts").ImportShare);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(25, true)]
    public void DeadlineCanFavourOneRailDeliveryOverManyCheapBatches(int due, bool rail)
    {
        using var s = new Site();
        s.State.UnlockTech("fabrication");
        Assert.True(s.State.TryUpgradeHabitat(s.Region, s.Office.Id).Success);
        Assert.True(s.State.TryHireAdministrator(s.Region, s.Office.Id).Success);
        Assert.True(s.State.SetDistrictPolicy(s.Office.Id, 5000, false, false).Success);
        s.Body.Demands.Add(new(s.Hex, "spare_parts", 60, 60, 60, 0, 1, true)
            { DeadlineHour = due == 0 ? null : due });
        s.Sim.Advance(4);
        Assert.Equal(rail, s.Agency.Shipments.Count == 1);
        Assert.Equal(!rail, s.Body.Orders.ContainsKey(s.Workshop.Id));
    }

    [Fact]
    public void PreviewChecksWholeLoadWithoutDischargingBattery()
    {
        using var s = new Site(20);
        s.State.UnlockTech("fabrication");
        var battery = s.Body.Grid.Batteries[s.Hex] = new Battery { CapacityKwh = 100, EnergyKwh = 0, MaxKw = 20 };
        Assert.Equal("Local power deficit", s.State.PlanIndustry(s.Hex, "components", 1).Blocked);
        battery.EnergyKwh = 100;
        Assert.Null(s.State.PlanIndustry(s.Hex, "components", 1).Blocked);
        Assert.Equal(100, battery.EnergyKwh);
        Assert.Empty(s.Body.Orders);
    }

    [Fact]
    public void CrossingLowWaterMarkDoesNotAbandonRemainingBatches()
    {
        using var s = new Site();
        s.State.UnlockTech("fabrication");
        Assert.True(s.State.TryUpgradeHabitat(s.Region, s.Office.Id).Success);
        Assert.True(s.State.TryHireAdministrator(s.Region, s.Office.Id).Success);
        Assert.True(s.State.SetDistrictPolicy(s.Office.Id, 5000, false, false).Success);
        var target = new Demand(s.Hex, "spare_parts", 1, 6, 6, 0, 2);
        s.Body.Demands.Add(target);
        s.Sim.Advance(14);
        Assert.Equal(6, s.Body.Total("spare_parts"));
        Assert.Equal(0, target.RestoreTo);
        Assert.Empty(s.Body.Depot.Holds);
    }

    [Fact]
    public void PriorityMovesPowerToTheBlockedOperationWithoutDiscardingTheFirstBuffer()
    {
        using var s = new Site(20);
        s.State.UnlockTech("fabrication");
        var def = s.State.Registry["workshop"];
        Assert.True(s.State.TryPlace(def, s.World.GetRegion(s.Region), s.Fixture.CenterOrdinal, new(2, 0)).Success);
        var other = s.State.Buildings(s.Region).Last();
        s.Body.Grid.Batteries[s.Hex] = new Battery { CapacityKwh = 100, EnergyKwh = 100, MaxKw = 20 };
        Assert.True(s.State.QueueBatch(s.Region, s.Workshop.Id, Recipe.Catalogue[2]));
        Assert.True(s.State.QueueBatch(s.Region, other.Id, Recipe.Catalogue[2]));
        Assert.True(s.State.SetBatchPriority(s.Workshop.Id, 1));
        s.Sim.Advance(.25);
        Assert.Equal("Local power deficit", other.StatusReason);
        Assert.True(s.State.SetBatchPriority(other.Id, 0));
        s.Sim.Advance(.25);
        Assert.Equal("Local power deficit", s.Workshop.StatusReason);
        Assert.Equal(2, s.Body.Orders[s.Workshop.Id].Buffer["metals"]);
        Assert.Equal(.25, s.Body.Orders[other.Id].Hours);
    }

    [Fact]
    public void InvalidPriorityOrDeadlineCannotReplaceValidAgency()
    {
        using var s = new Site();
        s.State.UnlockTech("fabrication");
        Assert.True(s.State.QueueBatch(s.Region, s.Workshop.Id, Recipe.Catalogue[2]));
        var save = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        s.Body.Demands.Add(new(s.Hex, "components", 1, 2, 2, 0, 1) { DeadlineHour = 24 });
        save.Save(s.Agency);
        var original = File.ReadAllBytes(save.MetaPath);
        var order = s.Body.Orders[s.Workshop.Id];
        order.Priority = 9;
        Assert.Throws<InvalidDataException>(() => save.Save(s.Agency));
        order.Priority = 2;
        s.Body.Demands[0] = s.Body.Demands[0] with { DeadlineHour = -1 };
        Assert.Throws<InvalidDataException>(() => save.Save(s.Agency));
        Assert.Equal(original, File.ReadAllBytes(save.MetaPath));
        Assert.Equal(24, save.Load(s.Agency.Fingerprints).Body("earth").Demands.Single().DeadlineHour);
    }

    [Fact]
    public void LayoutSurvivesSiteAndRegionalPlacementWithoutChangingTheRecipeOrCost()
    {
        using var s = new Site();
        var tile = s.World.GetRegion(s.Region);
        var def = s.State.Registry["workshop"];
        var before = s.State.Meta.Credits;
        Assert.True(s.State.TryPlace(def with { ModelSize = ModelSize.Small },
            tile, s.Fixture.CenterOrdinal, new(2, 0)).Success);
        var large = def with { ModelSize = ModelSize.Large };
        var neighbour = s.Fixture.NeighborOrdinals.First();
        Assert.True(s.State.RegionPlacement(large, tile, neighbour, preview: true).Success);
        Assert.True(s.State.RegionPlacement(large, tile, neighbour).Success);
        Assert.Equal(before - 2 * def.Cost["credits"], s.State.Meta.Credits);
        var store = new CampaignStore(Path.Combine(s.Fixture.Root, "layout"));
        store.SaveRegion(s.Region, s.State.Buildings(s.Region));
        var loaded = store.LoadRegion(s.Region).Buildings.Where(b => b.DefId == def.Id).ToArray();
        Assert.Equal(3, loaded.Length);
        Assert.Equal(ModelSize.Medium, loaded.Single(b => b.Id == s.Workshop.Id).ModelSize);
        Assert.Equal(ModelSize.Small, loaded.Single(b => b.LocalCenter == new LocalCell(2, 0)).ModelSize);
        Assert.Equal(ModelSize.Large, loaded.Single(b => b.ParentHex == tile.Cells[neighbour]).ModelSize);
        Assert.Equal(ModelSize.Medium, def.ModelSize);
    }

    private sealed class Site : IDisposable
    {
        public readonly Fixture Fixture = new("earth");
        public readonly Sim.World.BodyWorld World;
        public readonly AgencyCampaign Agency;
        public readonly AgencyBodyState Body;
        public readonly CampaignState State;
        public readonly AgencySimulation Sim;
        public readonly ulong Region, Hex;
        public readonly BuildingInstance Mill, Workshop, Water, Cell, Office;

        public Site(double kw = 0)
        {
            World = Fixture.Open();
            Region = (ulong)Fixture.Region;
            Agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(World.Manifest) });
            Body = Agency.Body("earth");
            var defs = new[] { MakeDef("smelter"), MakeDef("workshop", powerKw: kw), MakeDef("water_plant"),
                MakeDef("electrolyzer"), MakeDef(CampaignState.LargeHabitat), MakeDef("ice_extractor") };
            State = Fixture.CreateCampaign(World, defs);
            Sim = new(Agency, new Dictionary<string, CampaignState> { ["earth"] = State });
            foreach (var (def, cell) in defs.Zip(LocalGrid.Cells))
                Assert.True(State.TryPlace(def, World.GetRegion(Region), Fixture.CenterOrdinal, cell).Success);
            Hex = Body.Depot.Hex;
            var b = State.Buildings(Region);
            (Mill, Workshop, Water, Cell, Office) = (b[0], b[1], b[2], b[3], b[4]);
        }

        public void Dispose()
        {
            World.Dispose();
            Fixture.Dispose();
        }
    }
}

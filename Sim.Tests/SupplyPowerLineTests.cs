using Sim.Campaign;
using Sim.Hex;
using District = Sim.Tests.SupplyRoutingTests.District;

namespace Sim.Tests;

public class SupplyPowerLineTests
{
    [Fact]
    public void ConstructionAndUpgradeUseUnreservedMaterialsAndSwitchOnlyAfterCompletion()
    {
        using var s = new District();
        var credits = s.Agency.Credits;
        var hold = Guid.NewGuid();
        Assert.True(s.Body.Depot.Reserve(hold, new() { ["metals"] = 249 }, []));
        Assert.False(s.Agency.ConnectPower("earth", s.Home, s.A));
        Assert.Empty(s.Body.Grid.Links);
        Assert.Equal(credits, s.Agency.Credits);
        s.Body.Depot.Release(hold);
        Assert.True(s.Agency.ConnectPower("earth", s.Home, s.A));
        Assert.False(s.Agency.ConnectPower("earth", s.Home, s.A));
        Assert.Equal(credits - 10000, s.Agency.Credits);
        Assert.Equal(245, s.Body.Depot.Available("metals"));
        var line = Assert.Single(s.Body.Grid.Links);
        s.Sim.Advance(3.75);
        Assert.False(line.Online);
        Assert.False(s.Agency.StartLineWork("earth", line, LineWork.Upgrade));
        s.Sim.Advance(.25);
        Assert.True(line.Online);
        Assert.True(s.Agency.StartLineWork("earth", line, LineWork.Upgrade));
        s.Sim.Advance(4);
        var root = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        root.Save(s.Agency);
        var restored = root.Load(s.Agency.Fingerprints);
        var sim = new AgencySimulation(restored, new Dictionary<string, CampaignState> { ["earth"] = s.State });
        var upgraded = Assert.Single(restored.Body("earth").Grid.Links);
        Assert.Equal(2, upgraded.RemainingHours);
        sim.Advance(1.75);
        Assert.False(upgraded.Online);
        Assert.Equal(50, upgraded.MaxKw);
        sim.Advance(.25);
        Assert.True(upgraded.Online);
        Assert.Equal(100, upgraded.MaxKw);
        Assert.Equal(.02, upgraded.Loss);
        Assert.Equal(2, upgraded.Level);
        root.Save(restored);
        Assert.Equal(100, root.Load(s.Agency.Fingerprints).Body("earth").Grid.Links.Single().MaxKw);
    }

    [Fact]
    public void FailedPrimaryIsolatesSiteUntilBackupCanCarryWholeLoadWithLosses()
    {
        using var s = new District();
        var grid = s.Body.Grid;
        grid.Batteries.Clear();
        var backup = s.Fixture.NeighborOrdinals.Select(i => (ulong)s.Fixture.Cells[i])
            .First(h => HexGrid.GridDistance(new(h), new(s.A)) == 1);
        Assert.True(grid.Connect(s.Home, s.A));
        var direct = grid.Links.Single();
        var generation = new Dictionary<ulong, double> { [s.Home] = 100 };
        grid.Begin(1, generation);
        Assert.True(grid.Supply(s.A, 10));
        grid.Finish();
        Assert.True(direct.Trip(LineFault.Impact));
        grid.Begin(1, generation);
        Assert.False(grid.Supply(s.A, 1));
        grid.Finish();
        Assert.True(grid.Connect(s.Home, backup, 8, .25));
        Assert.True(grid.Connect(backup, s.A, 6, .25));
        grid.Begin(1, generation);
        Assert.False(grid.Supply(s.A, 5));
        Assert.True(grid.Supply(s.A, 4.5));
        Assert.Equal(0, direct.FlowKw);
        Assert.Equal(8, grid.Links[1].FlowKw);
        Assert.Equal(6, grid.Links[2].FlowKw);
        grid.Finish();
    }

    [Fact]
    public void LegacyLineNeedsNoRebuildAndOverdueServiceTripsItWithoutLosingItsRating()
    {
        using var s = new District();
        Assert.True(s.Body.Grid.Connect(s.Home, s.A, 32, .03));
        var root = new AgencyCampaignStore(Path.Combine(s.Fixture.Root, "agency"));
        root.Save(s.Agency);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(root.MetaPath))!;
        var oldGrid = json["state"]!["bodies"]!["earth"]!["grid"]!.AsObject();
        oldGrid.Remove("history");
        var line = oldGrid["links"]![0]!.AsObject();
        foreach (var name in new[] { "work", "remainingHours", "fault", "serviceHours", "response", "level" })
            line.Remove(name);
        File.WriteAllText(root.MetaPath, json.ToJsonString());
        var restoredGrid = root.Load(s.Agency.Fingerprints).Body("earth").Grid;
        Assert.Empty(restoredGrid.History);
        var legacy = Assert.Single(restoredGrid.Links);
        Assert.True(legacy.Online);
        Assert.Equal(PowerLink.ServiceInterval, legacy.ServiceHours);
        line["serviceHours"] = .25;
        File.WriteAllText(root.MetaPath, json.ToJsonString());
        var agency = root.Load(s.Agency.Fingerprints);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = s.State });
        var link = Assert.Single(agency.Body("earth").Grid.Links);
        sim.Advance(.25);
        Assert.Equal(LineFault.Wear, link.Fault);
        Assert.False(link.Online);
        Assert.True(agency.StartLineWork("earth", link, LineWork.Repair));
        sim.Advance(2.25);
        Assert.Equal(32, link.MaxKw);
        Assert.True(agency.StartLineWork("earth", link, LineWork.Service));
        sim.Advance(1);
        Assert.Equal(PowerLink.ServiceInterval, link.ServiceHours);
        Assert.True(link.Online);
    }

    [Fact]
    public void StormTriggersBudgetedDistrictRepairWithoutOverridingSwitch()
    {
        using var s = new District();
        var hq = Assert.Single(s.State.Buildings(s.Region)).Id;
        Assert.True(s.State.SetDistrictPolicy(hq, 1000, true, true).Success);
        Assert.True(s.Body.Grid.Connect(s.Home, s.A));
        var line = s.Body.Grid.Links.Single();
        s.State.Meta.RngSeed = (ulong)Enumerable.Range(1, 100000).First(seed =>
            EnvironmentalCatalogue.ForDay("earth", (ulong)seed, 1, out _)?.Id == "solar_storm");
        s.Sim.Advance(26);
        Assert.Equal(LineFault.Surge, line.Fault);
        Assert.Equal(LineWork.None, line.Work);
        Assert.Equal(1000, s.State.BudgetFor(hq)!.Request!.Shortfall);
        Assert.True(s.State.GrantSupplement(hq, 1000).Success);
        s.Sim.Advance(.25);
        Assert.Equal(LineWork.Repair, line.Work);
        Assert.Equal(2000, s.State.BudgetFor(hq)!.Spent);
        line.Offline = true;
        s.Sim.Advance(2);
        Assert.False(line.Online);
        Assert.Equal(LineFault.None, line.Fault);
        Assert.Equal(s.Agency.GameTimeHours, Assert.Single(s.State.BudgetFor(hq)!.Expenses).CompletedGameHour);
        line.Offline = false;
        Assert.True(line.Online);
    }
}

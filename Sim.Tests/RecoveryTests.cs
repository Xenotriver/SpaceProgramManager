using Sim.Campaign;
using Sim.Site;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class RecoveryTests
{
    [Fact]
    public void LegacyWarehouseAndStructureResumeFromTheirDeadlinesOnlyOnce()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        body.Depot.Hex = (ulong)fixture.Cells[fixture.CenterOrdinal];
        var id = Guid.NewGuid();
        agency.GameTimeHours = 9;
        body.Recovery.Add(new(id, body.Depot.Hex, 8, new() { ["metals"] = 20 }));
        body.Recovery.Add(new(id, body.Depot.Hex, 10, new() { ["metals"] = 8 }));
        var store = new AgencyCampaignStore(Path.Combine(fixture.Root, "slot"));
        store.Save(agency);
        var data = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(store.MetaPath))!;
        foreach (var job in data["state"]!["bodies"]!["earth"]!["recovery"]!.AsArray())
        {
            job!.AsObject().Remove("kind");
            job.AsObject().Remove("paused");
        }
        File.WriteAllText(store.MetaPath, data.ToJsonString());
        agency = store.Load(agency.Fingerprints);
        var state = fixture.CreateCampaign(world);
        var states = new Dictionary<string, CampaignState> { ["earth"] = state };
        var sim = new AgencySimulation(agency, states);
        sim.Advance(.25);
        body = agency.Body("earth");
        Assert.Equal(270, body.Total("metals"));
        var pending = Assert.Single(body.Recovery);
        Assert.Equal(.75, pending.RemainingHours);
        Assert.True(state.AssignRecovery(pending, false, pause: true));
        store.Save(agency);
        agency = store.Load(agency.Fingerprints);
        sim = new AgencySimulation(agency, states);
        sim.Advance(2);
        body = agency.Body("earth");
        pending = Assert.Single(body.Recovery);
        Assert.Equal(.75, pending.RemainingHours);
        Assert.True(state.AssignRecovery(pending, false));
        sim.Advance(1);
        Assert.Empty(body.Recovery);
        Assert.Equal(278, body.Total("metals"));
        Assert.Equal(278, body.Ledger.Balances["metals"].Expected);
    }

    [Fact]
    public void UpgradeOnlyDisplacesFittedPartsAndBlockedBatchesSurviveReload()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        agency.UnlockedTechs.Add("smelting");
        var def = MakeDef("storage_warehouse") with
        {
            Cost = new Dictionary<string, double> { ["metals"] = 10, ["electronics"] = 1, ["composites"] = 10 }
        };
        var body = agency.Body("earth");
        var state = fixture.CreateCampaign(world, def);
        var states = new Dictionary<string, CampaignState> { ["earth"] = state };
        var sim = new AgencySimulation(agency, states);
        Assert.True(state.TryPlace(def, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        sim.Advance(1);
        var id = Assert.Single(body.Warehouses).Key;
        Assert.True(body.Transfer(id, "metals", 30, true));
        Assert.True(state.TryService(region, id, ServiceKind.Upgrade).Success);
        Assert.False(state.TryService(region, id, ServiceKind.Upgrade).Success);
        var parts = Assert.Single(body.Recovery);
        Assert.Equal(RecoveryKind.Replacement, parts.Kind);
        Assert.Equal(1.6, parts.Materials["metals"]);
        Assert.Equal(.5, parts.Materials["electronics"]);
        Assert.DoesNotContain("composites", parts.Materials);
        Assert.True(state.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        Assert.False(state.TryRemove(tile, fixture.CenterOrdinal, LocalGrid.Center, out _));
        Assert.Equal(30, body.Recovery.Single(j => j.Kind == RecoveryKind.Contents).Materials["metals"]);
        Assert.Equal(8, body.Recovery.Single(j => j.Kind == RecoveryKind.Structure).Materials["metals"]);
        sim.Advance(.5);
        Assert.Equal(.5, parts.RemainingHours);
        body.Depot.Accessible = false;
        sim.Advance(1);
        Assert.Equal(.5, parts.RemainingHours);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(dir.FullName);
            store.Save(agency);
            body.Recovery.Add(parts);
            Assert.Throws<InvalidDataException>(() => store.Save(agency));
            agency = store.Load(agency.Fingerprints);
            body = agency.Body("earth");
            sim = new AgencySimulation(agency, states);
            Assert.Equal(.5, body.Recovery[0].RemainingHours);
            body.Depot.Accessible = true;
            body.Depot.CapacityFraction = 0;
            sim.Advance(3);
            Assert.All(body.Recovery, j => Assert.Equal(0, j.RemainingHours));
            Assert.Equal(208, body.Total("metals"));
            store.Save(agency);
            agency = store.Load(agency.Fingerprints);
            body = agency.Body("earth");
            body.Depot.CapacityFraction = 1;
            new AgencySimulation(agency, states).Advance(2);
            Assert.Empty(body.Recovery);
            Assert.Equal(247.6, body.Total("metals"), 8);
            Assert.Equal(body.Total("metals"), body.Ledger.Balances["metals"].Expected, 8);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void DistrictCrewStopsOnDismissalUntilReassigned()
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var hq = MakeDef(CampaignState.LargeHabitat);
        var def = MakeDef("store") with { Cost = new Dictionary<string, double> { ["metals"] = 10 } };
        var state = fixture.CreateCampaign(world, hq, def);
        var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        Assert.True(state.TryPlace(hq, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        var host = Assert.Single(state.Buildings(region));
        Assert.True(state.TryUpgradeHabitat(region, host.Id).Success);
        Assert.True(state.TryHireAdministrator(region, host.Id).Success);
        Assert.True(state.TryPlace(def, tile, fixture.CenterOrdinal, new(1, 0)).Success);
        sim.Advance(1);
        var id = state.Buildings(region).Single(b => b.Id != host.Id).Id;
        Assert.True(state.TryDamageBuilding(region, id, FailureCatalogue.MicrometeoriteId, 1).Success);
        Assert.True(state.TryRemove(tile, fixture.CenterOrdinal, new(1, 0), out _));
        var body = agency.Body("earth");
        var job = Assert.Single(body.Recovery);
        Assert.Equal(.9, job.Materials["metals"], 8);
        Assert.True(state.AssignRecovery(job, true));
        sim.Advance(.5);
        Assert.True(state.TryDismissSpecialist(region, host.Id).Success);
        sim.Advance(3);
        Assert.Equal(.5, job.RemainingHours);
        Assert.False(state.AssignRecovery(job, true));
        Assert.True(state.AssignRecovery(job, false));
        sim.Advance(.5);
        Assert.Empty(body.Recovery);
        Assert.Equal(240.9, body.Total("metals"), 8);
    }
}

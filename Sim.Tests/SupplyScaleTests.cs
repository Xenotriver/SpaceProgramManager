using System.Diagnostics;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using Xunit.Abstractions;

namespace Sim.Tests;

public class SupplyScaleTests(ITestOutputHelper log)
{
    [Theory]
    [InlineData(1000)]
    [InlineData(10000)]
    [InlineData(50000)]
    public void DevelopedIndustrialSites(int size)
    {
        if (Environment.GetEnvironmentVariable("SPM_SUPPLY_BENCHMARK") != "1") return;
        using var world = BodyWorld.Open("earth");
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
            { ["earth"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("earth");
        var state = new CampaignState(world, BuildingCatalogue.RegistryFor("earth"))
            { Reliability = new ReliabilitySettings(0) };
        var remaining = size;
        for (int region = 0; remaining > 0; region++)
        {
            var tile = world.GetRegionAt(region);
            var buildings = new List<BuildingInstance>();
            foreach (var cell in tile.Cells)
            {
                if (remaining == 0) break;
                var hex = (ulong)cell;
                if (body.Depot.Hex == 0) body.Depot.Hex = hex;
                else body.Outposts.Add(hex, new Inventory { Hex = hex });
                body.Grid.Batteries.Add(hex, new() { EnergyKwh = 1000, MaxKw = 250, CapacityKwh = 1000 });
                foreach (var local in LocalGrid.Cells.Take(Math.Min(remaining, 10)))
                {
                    buildings.Add(new()
                    {
                        DefId = local == LocalGrid.Center ? "regolith_miner" : "comms_relay",
                        ParentHex = cell, LocalCenter = local, LocalFootprint = [local],
                        Status = BuildingStatus.Operational, Progress = 1
                    });
                    remaining--;
                }
            }
            Assert.Equal(buildings.Count, state.InstallRegion(new(tile.Entry.Index, buildings, []), tile).Loaded);
        }
        var simulation = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["earth"] = state });
        simulation.Advance(1);
        var timer = Stopwatch.StartNew();
        var report = simulation.Advance(5);
        timer.Stop();
        Assert.Equal(20, report.Steps);
        Assert.True(body.Total("ore") > 0);
        log.WriteLine($"{size:N0} installations: {timer.Elapsed.TotalMilliseconds / report.Steps:F2} ms/step");
    }
}

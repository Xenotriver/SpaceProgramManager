using System.Diagnostics;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using Xunit.Abstractions;

namespace Sim.Tests;

public class AdministrationScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    [InlineData(1000)]
    public void SwitchingTiersPreservesDistrictAccountsDuringConcurrentFailures(int size)
    {
        using var fixture = new SimulationTests.Fixture("moon");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);

        CampaignState NewState() => new(world, BuildingCatalogue.RegistryFor("moon"))
            { Reliability = new ReliabilitySettings(0) };

        (OfficeWorkload Load, double Credits, double Spent, FundingRequest? Request, double Parts) Run(bool switchViews)
        {
            var state = NewState();
            // Synthetic density, independent of placement rules and real bakes.
            var hosts = tile.Cells.Skip(1).SelectMany(hex => LocalGrid.Cells.Take(10).Select(local => (hex, local)))
                .Prepend((hex: tile.Cells[0], local: LocalGrid.Center))
                .Take(size).Select((cell, i) => new BuildingInstance
                {
                    DefId = i == 0 ? CampaignState.LargeHabitat : "solar_array_small",
                    ParentHex = cell.hex, LocalCenter = cell.local, LocalFootprint = [cell.local],
                    Progress = 1, Status = BuildingStatus.Operational
                }).ToArray();
            Assert.Equal(size, state.InstallRegion(new(region, hosts, []), tile).Loaded);
            var hq = hosts[0].Id;
            Assert.True(state.TryUpgradeHabitat(region, hq).Success);
            Assert.True(state.TryHireAdministrator(region, hq).Success);
            Assert.True(state.SetDistrictPolicy(hq, 30000, true, false).Success);
            foreach (var panel in hosts.Skip(1).Take(8))
                Assert.True(state.TryDamageBuilding(region, panel.Id, FailureCatalogue.PowerSurgeId, 0.5).Success);

            var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
                { ["moon"] = BakeFingerprint.From(world.Manifest) });
            var body = agency.Body("moon");
            body.Depot.Hex = (ulong)hosts[0].ParentHex;
            body.Grid.Batteries.Add(body.Depot.Hex, new Battery { EnergyKwh = 1000, CapacityKwh = 1000, MaxKw = 50 });
            var site = (ulong)hosts[1].ParentHex;
            body.Outposts.Add(site, new Inventory { Hex = site, Stock = new() { ["spare_parts"] = 30 } });
            foreach (var (key, value) in CampaignDefaults.StartingStockpile)
                body.Stockpile[key] = value;
            var credits = agency.Credits;
            var sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["moon"] = state });
            var load = state.Workload(hq)!;
            Assert.Equal(1 + 1.5 * (size - 1), load.Infrastructure);
            var timer = new Stopwatch();
            for (int hour = 0; hour < 24; hour++)
            {
                if (switchViews && hour == 4)
                {
                    var root = new AgencyCampaignStore(Path.Combine(fixture.Root, "slot"));
                    var store = new CampaignStore(Path.Combine(root.SlotDirectory, "bodies",
                        agency.GenerationId.ToString("N"), "moon"));
                    store.SaveRegion(region, state.Buildings(region));
                    store.SaveMeta(state.Meta, agency.Fingerprints["moon"]);
                    root.Save(agency);
                    agency = root.Load(agency.Fingerprints);
                    state = NewState();
                    state.RestoreMeta(store.LoadMeta(agency.Fingerprints["moon"]));
                    Assert.Equal(size, state.InstallRegion(store.LoadRegion(region), tile).Loaded);
                    sim = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["moon"] = state });
                }
                var observed = !switchViews || hour % 2 == 0;
                state.Meta.ActiveRegionIndex = observed ? region : null;
                Assert.Equal(observed ? SimulationTier.Observed : SimulationTier.Background, sim.Tier("moon", region));
                timer.Start();
                var report = sim.Advance(1);
                timer.Stop();
                Assert.Equal(4, report.Steps);
            }
            var budget = state.BudgetFor(hq)!;
            output.WriteLine($"size={size} switch={switchViews} AC={load.Load}/{load.Capacity} delay={load.ResponseHours}h spent={budget.Spent} credits={agency.Credits} ms/step={timer.Elapsed.TotalMilliseconds / 96:F3}");
            Assert.Equal(credits - 24 * 40 - budget.Spent, agency.Credits);
            Assert.Equal(size == 10 ? 30000d : 0d, budget.Spent);
            var parts = agency.Body("moon").Outposts[site].Stock["spare_parts"];
            Assert.Equal(size == 10 ? 27d : 30d, parts);
            return (state.Workload(hq)!, agency.Credits, budget.Spent, budget.Request, parts);
        }

        Assert.Equal(Run(false), Run(true));
    }
}

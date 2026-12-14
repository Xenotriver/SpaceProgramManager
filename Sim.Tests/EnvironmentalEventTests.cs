using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;
using Xunit;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class EnvironmentalEventTests
{
    private static ulong SeedFor(string body, string id)
        => (ulong)Enumerable.Range(1, 100000).First(seed =>
            EnvironmentalCatalogue.ForDay(body, (ulong)seed, 1, out _)?.Id == id);

    [Theory]
    [InlineData("earth", "solar_storm")]
    [InlineData("moon", "nearby_impact,solar_storm")]
    [InlineData("mars", "dust_storm,nearby_impact,solar_storm")]
    [InlineData("unknown", "")]
    public void NaturalEventsRespectBodyExposure(string body, string expected)
    {
        var eligible = EnvironmentalCatalogue.All.Where(e =>
            EnvironmentalCatalogue.Conditions(body).HasFlag(e.Requires)).ToList();
        Assert.Equal(expected, string.Join(",", eligible.Select(e => e.Id).Order()));
        Assert.True(eligible.Sum(e => e.DailyChance) <= 1);
        Assert.All(eligible, e =>
        {
            Assert.InRange(e.Hours, 1, 24);
            Assert.True(TechCatalogue.TryGet(e.ProtectionTech, out _));
            Assert.NotEqual(e.Id, EventCatalogue.Pick(0).Id);
        });
    }

    [Fact]
    public void Dust_ReducesSolarPowerAndStopsTrafficUntilRelayRecoversAcrossReload()
    {
        using var fixture = new Fixture("mars");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var solar = MakeDef("solar_array_small", powerKw: -10);
        var relay = MakeDef("comms_relay", powerKw: 3);
        var registry = new BuildingRegistry(new[] { solar, relay });
        var campaign = new CampaignState(world, registry) { Reliability = new(0) };
        campaign.Meta.RngSeed = SeedFor("mars", "dust_storm");
        campaign.Meta.GameTimeHours = 23.75;
        Assert.True(campaign.TryPlace(solar, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(campaign.TryPlace(relay, tile, fixture.NeighborOrdinals[0], LocalGrid.Center).Success);
        campaign.Meta.Rovers.Add(new RoverState
        {
            DefId = "rover_mk1", LocationRegion = region, DestinationRegion = region,
            LocationHex = (ulong)tile.Cells[0], DestinationHex = (ulong)tile.Cells[1],
            Status = RoverStatus.Enroute, DepartureGameHour = 23, ArrivalGameHour = 26,
        });
        campaign.Tick(0.25);
        Assert.Equal(2, campaign.GetEconomy(region).SupplyKw, 6);
        Assert.False(campaign.HasSurfaceLink(region));
        Assert.Contains("power deficit", campaign.Buildings(region).Single(b => b.DefId == relay.Id).StatusReason);
        Assert.Empty(campaign.DamagedInstallations);
        Assert.Equal(26.25, campaign.Meta.Rovers.Single().ArrivalGameHour);

        var store = new CampaignStore(fixture.Root);
        var fingerprint = BakeFingerprint.From(world.Manifest);
        store.SaveMeta(campaign.Meta, fingerprint);
        store.SaveRegion(region, campaign.Buildings(region));
        var resumed = new CampaignState(world, registry) { Reliability = new(0) };
        resumed.RestoreMeta(store.LoadMeta(fingerprint));
        resumed.InstallRegion(store.LoadRegion(region), tile);
        Assert.Equal("dust_storm", resumed.ActiveEnvironment(region)?.Id);
        Assert.Null(resumed.ActiveEnvironment(region + 1));
        resumed.UnlockTech("advanced_habitats");
        resumed.Tick(1);
        Assert.True(resumed.HasSurfaceLink(region));
        Assert.Equal(6, resumed.GetEconomy(region).SupplyKw, 6);
        Assert.Equal(26.5, resumed.Meta.Rovers.Single().ArrivalGameHour);
        resumed.Tick(23);
        Assert.NotEqual("dust_storm", resumed.ActiveEnvironment(region)?.Id);
        Assert.Equal(RoverStatus.Docked, resumed.Meta.Rovers.Single().Status);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 8.5)]
    public void SolarStorm_TechProtectsRadiosAndPowerWithoutChangingOccurrence(bool protectedSite, double supply)
    {
        using var fixture = new Fixture("earth");
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var solar = MakeDef("solar_array_large", powerKw: -10);
        var campaign = fixture.CreateCampaign(world, solar);
        campaign.Meta.RngSeed = SeedFor("earth", "solar_storm");
        campaign.Meta.GameTimeHours = 23.75;
        if (protectedSite) campaign.UnlockTech("deep_space_comms");
        Assert.True(campaign.TryPlace(solar, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        campaign.Tick(0.25);
        Assert.Equal("solar_storm", campaign.ActiveEnvironment(region)?.Id);
        Assert.Equal(protectedSite, campaign.HasSurfaceLink(region));
        Assert.Equal(supply, campaign.GetEconomy(region).SupplyKw, 6);
        if (!protectedSite)
        {
            var rover = new RoverState
            {
                DefId = "rover_mk1", LocationRegion = region, LocationHex = (ulong)tile.Cells[fixture.CenterOrdinal],
            };
            campaign.Meta.Rovers.Add(rover);
            Assert.Equal(RoverActionStatus.NotAvailable,
                campaign.DispatchRover(rover.Id, region, (ulong)tile.Cells[fixture.NeighborOrdinals[0]]).Status);
            Assert.Null(rover.ArrivalGameHour);
        }
        campaign.Tick(8);
        Assert.Null(campaign.ActiveEnvironment(region));
        Assert.True(campaign.HasSurfaceLink(region));
        Assert.Equal(10, campaign.GetEconomy(region).SupplyKw);
    }

    [Theory]
    [InlineData(false, 0.65)]
    [InlineData(true, 0.325)]
    public void Impact_DamagesOneRemoteInstallationOnceAndPersistsAfterDebrisClears(bool shielded, double severity)
    {
        using var fixture = new Fixture("moon");
        using var home = new Fixture("earth");
        using var world = fixture.Open();
        using var earth = home.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var plant = MakeDef("plant");
        var campaign = new CampaignState(world, new BuildingRegistry(new[] { plant })) { Reliability = new(0) };
        var local = home.CreateCampaign(earth, plant);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint>
        {
            ["earth"] = BakeFingerprint.From(earth.Manifest), ["moon"] = BakeFingerprint.From(world.Manifest),
        });
        agency.RngSeed = SeedFor("moon", "nearby_impact");
        agency.GameTimeHours = 23.75;
        if (shielded) agency.UnlockedTechs.Add("advanced_habitats");
        var simulation = new AgencySimulation(agency, new Dictionary<string, CampaignState>
            { ["earth"] = local, ["moon"] = campaign });
        Assert.True(campaign.TryPlace(plant, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(campaign.TryPlace(plant, tile, fixture.NeighborOrdinals[0], LocalGrid.Center).Success);
        simulation.Advance(0.25);
        Assert.Equal("nearby_impact", campaign.ActiveEnvironment(region)?.Id);
        Assert.Null(local.ActiveEnvironment(region));
        var store = new AgencyCampaignStore(Path.Combine(fixture.Root, "agency"));
        store.Save(agency);
        var restored = store.Load(agency.Fingerprints);
        Assert.Equal("moon", Assert.Single(restored.EventLog).BodyKey);
        var resumed = new AgencySimulation(restored, new Dictionary<string, CampaignState>
            { ["earth"] = local, ["moon"] = campaign });
        Assert.Equal("nearby_impact", campaign.ActiveEnvironment(region)?.Id);
        resumed.Advance(6);
        Assert.Null(campaign.ActiveEnvironment(region));
        var failure = Assert.Single(campaign.DamagedInstallations).Building.Failure!;
        Assert.Equal(FailureCatalogue.MicrometeoriteId, failure.Cause);
        Assert.Equal(severity, failure.Severity, 6);
    }
}

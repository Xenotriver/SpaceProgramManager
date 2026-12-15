using H3;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hex;
using Sim.Site;
using Sim.World;
using Xunit;

namespace Sim.Tests;

public class RiverTests
{
    [Fact]
    public void AgencyCannotSilentlySwitchHydrology()
    {
        var root = TestBakes.Find("earth");
        if (root == null) return;
        using var world = BodyWorld.Open("earth", root);
        var fingerprints = new Dictionary<string, BakeFingerprint> { ["earth"] = BakeFingerprint.From(world.Manifest) };
        var agency = AgencyCampaign.Create(fingerprints);
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var store = new AgencyCampaignStore(directory.FullName);
            store.Save(agency);
            var original = File.ReadAllText(store.MetaPath);
            agency.RiverDataset = "1:" + new string('A', 64);
            Assert.Throws<InvalidDataException>(() => store.Save(agency));
            Assert.Equal(original, File.ReadAllText(store.MetaPath));
            Assert.Null(store.Load(fingerprints).RiverDataset);
            var state = new CampaignState(world, BuildingCatalogue.RegistryFor("earth"));
            Assert.Throws<InvalidDataException>(() => state.EnableHydrology(agency.RiverDataset));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void BanksCrossingsAndRoutesSurviveRoundTrip()
    {
        var root = TestBakes.Find("earth");
        if (root == null) return;
        using var world = BodyWorld.Open("earth", root);
        if (world.RiverData is not {} rivers) return;
        var registry = BuildingCatalogue.RegistryFor("earth");
        var state = new CampaignState(world, registry);
        state.EnableHydrology(rivers.Id);
        state.Meta.Credits = 20000000;
        state.Meta.Stockpile["metals"] = 1000;
        var cell = rivers.Cells.Prepend(604026482292948991UL).First(h =>
        {
            if (rivers.Get(h) is not {Length: 3} p || p[1].Wet || p[2].Level < 3) return false;
            var index = new H3Index(h);
            var tile = world.GetRegion((ulong)HexGrid.Region(index, 3));
            var biome = tile.Biome(tile.Cells.ToList().FindIndex(c => (ulong)c == h), world.Biomes);
            return LocalGrid.Cells.Select(c => rivers.At(index, biome, c)).Where(g => g.Dry)
                .Select(g => g.Land).Distinct().Count() == 2;
        });
        var hex = new H3Index(cell);
        var region = (ulong)HexGrid.Region(hex, 3);
        var tile = world.GetRegion(region);
        var ordinal = tile.Cells.ToList().FindIndex(h => (ulong)h == cell);
        var biome = tile.Biome(ordinal, world.Biomes);
        Ground At(LocalCell c) => rivers.At(hex, biome, c);
        var a = LocalGrid.Cells.First(c => At(c).Dry && At(c).Land == 0);
        var b = LocalGrid.Cells.First(c => At(c).Dry && At(c).Land == 1);
        var shore = LocalGrid.Cells.First(c => At(c).Bank);
        Assert.False(state.Preview(registry.All["rover_garage"], tile, ordinal, shore).Success);
        Assert.True(state.Preview(registry.All["river_water_intake"], tile, ordinal, shore).Success);
        var placed = state.TryBridge(registry.All["bridge_high"], new(cell, a), new(cell, b));
        Assert.True(placed.Success, placed.Error);
        var bridge = Assert.Single(state.Buildings(region));
        Assert.False(state.Preview(registry.All["rover_garage"], tile, ordinal, b).Success);
        bridge.Status = BuildingStatus.Operational;
        bridge.Progress = 1;
        var rover = new RoverState { DefId = RoverCatalogue.Mk1Id, LocationRegion = region, LocationHex = cell };
        state.Meta.Rovers.Add(rover);
        var sent = state.DispatchRover(rover.Id, region, cell, 1);
        Assert.True(sent.Success, sent.Message);
        Assert.True(Assert.Single(rover.Route!).Bridge);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new CampaignStore(dir.FullName);
            var fingerprint = BakeFingerprint.From(world.Manifest);
            store.SaveMeta(state.Meta, fingerprint);
            store.SaveRegion(region, state.Buildings(region));
            var loaded = new CampaignState(world, registry);
            loaded.EnableHydrology(rivers.Id);
            loaded.RestoreMeta(store.LoadMeta(fingerprint));
            loaded.InstallRegion(store.LoadRegion(region), tile);
            loaded.ValidateWaterways();
            Assert.Equal(bridge.Span!.End, Assert.Single(loaded.Buildings(region)).Span!.End);
            Assert.Equal(rover.Route, Assert.Single(loaded.Rovers).Route);
            loaded.Tick(1);
            Assert.Equal(1, loaded.Rovers[0].LocationPart);
        }
        finally { dir.Delete(true); }
    }
    [Fact]
    public void NavigationHonoursClearanceCollapseAndGarageCapacity()
    {
        var root = TestBakes.Find("earth");
        if (root == null) return;
        using var world = BodyWorld.Open("earth", root);
        if (world.RiverData is not {} rivers) return;
        Assert.False(rivers.Navigable(1));
        Assert.False(rivers.Navigable(2));
        Assert.True(rivers.Navigable(3));
        bool synthetic = world.Manifest.Sources["dem"].Contains("Synthetic");
        ulong cell = synthetic ? 604026938230571007UL : 604026497593769983UL;
        var hex = new H3Index(cell);
        var region = (ulong)HexGrid.Region(hex, 3);
        var tile = world.GetRegion(region);
        int i = tile.Cells.ToList().FindIndex(h => (ulong)h == cell);
        var registry = BuildingCatalogue.RegistryFor("earth");
        var state = new CampaignState(world, registry);
        state.EnableHydrology(rivers.Id);
        state.Meta.Credits = 50000000;
        state.Meta.Stockpile["metals"] = 5000;
        state.Meta.Stockpile["electronics"] = 1000;
        Ground At(LocalCell c) => rivers.At(hex, tile.Biome(i, world.Biomes), c);
        var dry = LocalGrid.Cells.Where(c => At(c).Dry).ToArray();
        var a = dry.First(c => At(c).Land == 0);
        var b = dry.First(c => At(c).Land == 1);
        var shore = LocalGrid.Cells.First(c => At(c).Bank);
        var port = registry.All["barge_port"];
        Assert.True(state.Preview(port, tile, i, shore).Success);
        foreach (var water in LocalGrid.Cells.Where(c => !At(c).Bank && !At(c).Dry))
            Assert.False(state.Preview(port, tile, i, water).Success);
        var garage = dry.First(c => At(c).Land == 0 && c != a);
        Assert.True(state.TryPlace(registry.All["rover_garage"], tile, i, garage).Success);
        state.Buildings(region).Single().Status = BuildingStatus.Operational;
        Assert.True(state.TryPurchaseRover(region, out var amphibian, roverDefId: RoverCatalogue.Amphibian.Id).Success);
        for (int k = 0; k < 3; k++) Assert.True(state.TryPurchaseRover(region, out _).Success);
        Assert.Equal(RoverActionStatus.NoCapacity, state.TryPurchaseRover(region, out _).Status);
        Assert.True(state.DispatchRover(amphibian!.Id, region, cell, 1).Success);
        Assert.Contains(amphibian.Route!, leg => leg.ToPart == 2 && !leg.Bridge);
        var start = HexGrid.Neighbors(hex).SelectMany(h =>
            (rivers.Get(h) ?? []).Select((p, index) => (h, p, index))).First(t =>
                rivers.Navigable(t.p.Level) && t.p.Meets(rivers.Get(cell)![2].Shape));
        var barge = new RoverState
        {
            DefId = RoverCatalogue.BargeId, SpeedKmh = 25,
            LocationRegion = (ulong)HexGrid.Region(start.h, 3), LocationHex = (ulong)start.h,
            LocationPart = start.index,
        };
        state.Meta.Rovers.Add(barge);
        BuildingInstance Build(string id)
        {
            var result = state.TryBridge(registry.All[id], new(cell, a), new(cell, b));
            Assert.True(result.Success, result.Error);
            var bridge = state.Buildings(region).Single(x => x.Span != null);
            bridge.Status = BuildingStatus.Operational;
            bridge.Progress = 1;
            return bridge;
        }
        Build("bridge_low");
        Assert.False(state.DispatchRover(barge.Id, region, cell, 2).Success);
        Assert.True(state.TryRemove(tile, i, a, out _));
        var high = Build("bridge_high");
        Assert.True(state.DispatchRover(barge.Id, region, cell, 2).Success);
        Assert.True(state.TryDamageBuilding(region, high.Id, FailureCatalogue.PowerSurgeId, 1).Success);
        var notices = new List<string>();
        state.RouteChanged += notices.Add;
        state.Tick(.25);
        Assert.NotEmpty(notices);
        Assert.Equal(RoverStatus.Idle, barge.Status);
        Assert.Equal((ulong)start.h, barge.LocationHex);
        Assert.True(state.TryStartRepair(region, high.Id).Success);
        state.Tick(96);
        Assert.False(high.HasDamage);
        Assert.True(state.DispatchRover(barge.Id, region, cell, 2).Success);
    }
}

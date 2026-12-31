using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hex;
using Sim.Site;
using Sim.World;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SolarGenerationTests
{
    [Theory]
    [InlineData("earth", 24, 6371)]
    [InlineData("mars", 24.6597, 3389.5)]
    [InlineData("moon", 708.734, 1737.4)]
    public void RidgeAcrossRegionBoundaryShadesMorningThenClearsInBothTiersAfterReload(
        string key, double day, double radius)
    {
        using var fixture = new Fixture(key);
        var east = fixture.Cells.MaxBy(h => HexGrid.ToLatLon(h).Longitude)!;
        var west = fixture.Cells.MinBy(h => HexGrid.ToLatLon(h).Longitude)!;
        var peak = HexGrid.Neighbors(east).MaxBy(h => HexGrid.ToLatLon(h).Longitude)!;
        AddRidge(fixture, key, radius, (ulong)HexGrid.Region(peak, 3));
        using var world = fixture.Open();
        var region = (ulong)fixture.Region;
        var tile = world.GetRegion(region);
        var bake = BakeFingerprint.From(world.Manifest);
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { [key] = bake });
        agency.RngState = agency.RngSeed = 42;
        agency.GameTimeHours = day * .755;
        var body = agency.Body(key);
        body.Depot.Hex = (ulong)east;
        body.Outposts[(ulong)west] = new Inventory { Hex = (ulong)west };
        foreach (var h in new[] { east, west })
            body.Grid.Batteries[(ulong)h] = new Battery { CapacityKwh = 10000, MaxKw = 100 };
        var def = MakeDef("solar_array_small", powerKw: -10);
        var state = fixture.CreateCampaign(world, def);
        var simulation = new AgencySimulation(agency, new Dictionary<string, CampaignState> { [key] = state });
        state.Meta.ActiveRegionIndex = region;
        foreach (var h in new[] { east, west })
            Assert.True(state.TryPlace(def, tile, tile.Cells.ToList().IndexOf(h), LocalGrid.Center).Success);
        var panels = state.Buildings(region);
        var shadow = state.SolarAt(panels[0])!.Value;
        var exposed = state.SolarAt(panels[1])!.Value;
        Assert.InRange(shadow.Azimuth, 75, 105);
        Assert.True(shadow.Shaded);
        Assert.True(shadow.TerrainLossKw > 0);
        Assert.True(exposed.OutputKw > shadow.OutputKw);
        Assert.Equal(exposed.OutputKw, state.GetEconomy(region).SupplyKw);
        simulation.Advance(.25);
        Assert.Equal(0, body.Grid.Batteries[(ulong)east].EnergyKwh);
        Assert.True(body.Grid.Batteries[(ulong)west].EnergyKwh > 0);

        var root = new AgencyCampaignStore(Path.Combine(fixture.Root, "agency"));
        var shard = new CampaignStore(Path.Combine(fixture.Root, "shard"));
        root.Save(agency);
        shard.SaveMeta(state.Meta, bake);
        shard.SaveRegion(region, panels);
        var restored = root.Load(agency.Fingerprints);
        var background = fixture.CreateCampaign(world);
        background.RestoreMeta(shard.LoadMeta(bake));
        Assert.Equal(2, background.InstallRegion(shard.LoadRegion(region), tile).Loaded);
        background.Meta.ActiveRegionIndex = null;
        var resumed = new AgencySimulation(restored, new Dictionary<string, CampaignState> { [key] = background });
        Assert.Equal(SimulationTier.Observed, simulation.Tier(key, region));
        Assert.Equal(SimulationTier.Background, resumed.Tier(key, region));
        Assert.Equal(state.SolarAt(panels[0]), background.SolarAt(background.Buildings(region)[0]));
        simulation.Advance(day * .245 - .25);
        resumed.Advance(day * .245 - .25);
        Assert.True(state.SolarAt(panels[0])!.Value.OutputKw > 9);
        foreach (var (hex, battery) in body.Grid.Batteries)
        {
            Assert.True(battery.EnergyKwh > 0);
            Assert.Equal(battery.EnergyKwh, restored.Body(key).Grid.Batteries[hex].EnergyKwh);
        }
        state.Meta.GameTimeHours = day * 1.24;
        var evening = state.SolarAt(panels[0])!.Value;
        Assert.InRange(evening.Azimuth, 255, 285);
        Assert.True(evening.Elevation < shadow.Horizon);
        Assert.True(evening.OutputKw > 0);
        state.Meta.GameTimeHours = day * 1.5;
        var night = state.SolarAt(panels[0])!.Value;
        Assert.True(night.Night);
        Assert.False(night.Shaded);
        Assert.Equal(0, night.OutputKw);
    }

    [Fact]
    public void DustAndPanelDamageHaveSeparateLossesInFullSun()
    {
        using var fixture = new Fixture("mars");
        using var world = fixture.Open();
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["mars"] = BakeFingerprint.From(world.Manifest) });
        var region = (ulong)fixture.Region;
        var panel = MakeDef("solar_array_large", powerKw: -10);
        var state = fixture.CreateCampaign(world, panel);
        agency.Body("mars").Depot.Hex = (ulong)fixture.Cells[fixture.CenterOrdinal];
        agency.ApplyToBodyMeta("mars", state.Meta);
        Assert.True(state.TryPlace(panel, world.GetRegion(region), fixture.CenterOrdinal, LocalGrid.Center).Success);
        var building = Assert.Single(state.Buildings(region));
        state.Meta.EventLog.Add(new() { BodyKey = "mars", TargetRegion = region, DefId = EventCatalogue.DustStormId });
        Assert.True(state.TryDamageBuilding(region, building.Id, FailureCatalogue.PowerSurgeId, .25).Success);
        var sun = state.SolarAt(building)!.Value;
        Assert.Equal(0, sun.TerrainLossKw);
        Assert.Equal(sun.ClearSkyKw * .8, sun.WeatherLossKw, 9);
        Assert.Equal(sun.ClearSkyKw * .05, sun.DamageLossKw, 9);
        Assert.Equal(sun.ClearSkyKw * .15, state.GetEconomy(region).SupplyKw, 9);
        Assert.Equal(sun.OutputKw, state.GetEconomy(region).SupplyKw);
    }

    private static void AddRidge(Fixture fixture, string key, double radius, ulong neighbor)
    {
        var path = Path.Combine(fixture.Root, key, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!;
        manifest["body"]!["radiusKm"] = radius;
        var regions = manifest["regions"]!.AsArray();
        var entry = regions[0]!.DeepClone();
        entry["index"] = neighbor.ToString();
        var binary = Path.Combine(fixture.Root, key, "fine.bin");
        var tile = File.ReadAllBytes(binary);
        entry["offset"] = tile.Length;
        for (int i = 0; i < fixture.Cells.Count; i++)
            BinaryPrimitives.WriteInt16LittleEndian(tile.AsSpan(TileFormat.HeaderBytes + i * TileFormat.RecordBytes + 1), 1800);
        using var file = File.Open(binary, FileMode.Append);
        file.Write(tile);
        regions.Add(entry);
        File.WriteAllText(path, manifest.ToJsonString());
    }
}

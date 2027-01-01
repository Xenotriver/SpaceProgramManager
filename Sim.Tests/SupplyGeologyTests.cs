using System.Text.Json.Nodes;
using Sim.Campaign;
using Sim.Hex;
using Sim.Movement;
using Sim.Site;
using Sim.World;
using static Sim.Tests.SimulationTests;

namespace Sim.Tests;

public class SupplyGeologyTests
{
    [Fact]
    public void LocalGeologyAffectsConcentrationIceAndWorkPerKilogram()
    {
        var hex = (ulong)HexGrid.FromLatLon(82, 10, 6);
        var plain = Deposit.Model("mars", hex, 20, "mars.lowlands");
        var volcano = Deposit.Model("mars", hex, 20, "mars.volcanic", 3100, CraterKind.SingleCell);
        Assert.True(volcano.OreGrade > plain.OreGrade);
        Assert.True(volcano.OreKg > plain.OreKg);
        Assert.True(volcano.EffortPercent > plain.EffortPercent);
        Assert.True(Deposit.Model("mars", hex, 20, "mars.pole_north").IceKg > plain.IceKg);
        Assert.True(Deposit.Model("moon", hex, 20, "luna.pole_north_midlands", 0, CraterKind.MultiCell).IceKg
            > Deposit.Model("moon", hex, 20, "luna.pole_north_midlands").IceKg);
        var store = new Inventory();
        Assert.True(volcano.Extract(store, false, 1));
        Assert.Equal(1000.0 / volcano.EffortPercent, store.Available("ore") + store.Available("regolith"), 8);
    }

    [Fact]
    public void OrbitalPreviewIsReadOnlyAndSurveysNarrowBoundsWithoutReplacingMinedStock()
    {
        using var fixture = new Fixture("mars");
        using var world = fixture.Open();
        var tile = world.GetRegion((ulong)fixture.Region);
        var hex = (ulong)tile.Cells[fixture.CenterOrdinal];
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["mars"] = BakeFingerprint.From(world.Manifest) });
        var body = agency.Body("mars");
        var lab = MakeDef("science_lab");
        var state = fixture.CreateCampaign(world, lab);
        _ = new AgencySimulation(agency, new Dictionary<string, CampaignState> { ["mars"] = state });
        var map = state.SurveyMap(tile);
        Assert.Equal(tile.HexCount, map.Length);
        Assert.All(map, r =>
        {
            Assert.Equal(0, r.Level);
            Assert.True(r.OreKg.High > r.OreKg.Low);
            Assert.True(r.IceKg.High > r.IceKg.Low);
            Assert.True(r.GradePercent.High > r.GradePercent.Low);
        });
        Assert.Empty(body.Deposits);
        Assert.Equal(0UL, body.Depot.Hex);
        Assert.False(state.Survey(hex));
        state.Meta.Rovers.Add(new RoverState { DefId = RoverCatalogue.Mk1Id, LocationHex = hex, LocationRegion = (ulong)fixture.Region });
        Assert.True(state.Survey(hex));
        Assert.False(state.Survey(hex));
        var ore = map[fixture.CenterOrdinal].OreKg;
        var surface = state.SurveyMap(tile)[fixture.CenterOrdinal];
        Assert.Equal(1, surface.Level);
        Assert.InRange(surface.OreKg.Low, ore.Low, ore.High);
        Assert.InRange(surface.OreKg.High, ore.Low, ore.High);
        Assert.True(surface.OreKg.High - surface.OreKg.Low < ore.High - ore.Low);
        var deposit = body.Deposits[hex];
        Assert.True(deposit.Extract(new Inventory(), false, 3));
        var remaining = deposit.OreKg;
        var root = new AgencyCampaignStore(Path.Combine(fixture.Root, "agency"));
        root.Save(agency);
        var loaded = root.Load(agency.Fingerprints);
        _ = new AgencySimulation(loaded, new Dictionary<string, CampaignState> { ["mars"] = state });
        Assert.True(state.TryPlace(lab, tile, fixture.CenterOrdinal, LocalGrid.Center).Success);
        Assert.True(state.Survey(hex));
        Assert.False(state.Survey(hex));
        var exact = state.SurveyMap(tile)[fixture.CenterOrdinal];
        Assert.Equal(2, exact.Level);
        Assert.Equal(new SurveyRange(remaining, remaining), exact.OreKg);
        root.Save(loaded);
        Assert.Equal(remaining, root.Load(agency.Fingerprints).Body("mars").Deposits[hex].OreKg);
        loaded.Body("mars").Deposits[hex].OreKg++;
        Assert.Throws<InvalidDataException>(() => root.Save(loaded));
        Assert.Equal(remaining, root.Load(agency.Fingerprints).Body("mars").Deposits[hex].OreKg);
    }

    [Fact]
    public void UnknownGeologyIsRejectedBeforeOverwriteAndUnversionedDepositsKeepTheirYield()
    {
        using var fixture = new Fixture("moon");
        using var world = fixture.Open();
        var hex = (ulong)fixture.Cells[fixture.CenterOrdinal];
        var agency = AgencyCampaign.Create(new Dictionary<string, BakeFingerprint> { ["moon"] = BakeFingerprint.From(world.Manifest) });
        agency.Body("moon").Deposits[hex] = new Deposit { OreKg = 17, OreGrade = 30, Survey = 1 };
        var root = new AgencyCampaignStore(Path.Combine(fixture.Root, "agency"));
        root.Save(agency);
        var json = JsonNode.Parse(File.ReadAllText(root.MetaPath))!;
        var node = json["state"]!["bodies"]!["moon"]!["deposits"]![hex.ToString()]!.AsObject();
        node.Remove("modelVersion");
        node.Remove("effortPercent");
        File.WriteAllText(root.MetaPath, json.ToJsonString());
        var old = root.Load(agency.Fingerprints).Body("moon").Deposits[hex];
        Assert.True(old.Extract(new Inventory(), false, 1));
        Assert.Equal(14, old.OreKg);
        node["modelVersion"] = 99;
        var incompatible = json.ToJsonString();
        File.WriteAllText(root.MetaPath, incompatible);
        Assert.Throws<InvalidDataException>(() => root.Save(agency));
        Assert.Equal(incompatible, File.ReadAllText(root.MetaPath));
        var path = Path.Combine(fixture.Root, "moon", "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!;
        manifest["geologyVersion"] = 99;
        File.WriteAllText(path, manifest.ToJsonString());
        Assert.Throws<InvalidDataException>(() => BodyManifest.Load(path));
    }
}

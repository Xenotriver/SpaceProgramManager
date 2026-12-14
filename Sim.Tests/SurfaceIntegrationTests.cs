using Sim.Biomes;
using Sim.Campaign;
using Sim.Hex;
using Sim.Movement;
using Sim.Site;
using Sim.World;

namespace Sim.Tests;

public class SurfaceIntegrationTests
{
    // On synthetic Earth use the same coordinates but do not assume real geography.
    private static readonly (double Lat, double Lon, string EarthBiome)[] Samples =
    [
        (49, 3, "forest"), (64, -110, "taiga"), (64, -105, "tundra"),
        (40.78, -113.85, "salt_flat"), (-20.2, -67.5, "salt_flat"),
        (-18.85, 16.3, "salt_flat"), (23, 15, "desert"), (-25, 135, "desert"),
        (-4, -63, "forest"), (62, 130, "taiga"), (47.7, -87, "lake"),
        (0, -30, "ocean"), (-80, 10, "pole_south"), (31.5, 35.5, "lake")
    ];

    [Theory]
    [InlineData(KnownBodies.Earth)]
    [InlineData(KnownBodies.Mars)]
    [InlineData(KnownBodies.Moon)]
    public void BakedCellsDriveSiteFactorsAndDirectedTravel(string body)
    {
        var root = TestBakes.Find(body);
        if (root is null) return;
        using var world = BodyWorld.Open(body, root);
        var radius = world.Manifest.Body.RadiusKm;
        var config = SiteScorerConfig.ForBody(body, radius) with { FootprintRadius = 0 };
        var batch = new RegionTileScoring.Batch(world, config);
        var modes = new HashSet<TerrainMode>();
        foreach (var (lat, lon, expected) in Samples)
        {
            var hex = HexGrid.FromLatLon(lat, lon, world.FineResolution);
            var (region, ordinal, record) = world.Geography.Resolve(hex);
            var tile = world.GetRegion(region);
            Assert.Equal((ulong)hex, (ulong)tile.Cells[ordinal]);
            var biome = tile.Biome(ordinal, world.Biomes);
            if (body == KnownBodies.Earth && world.Manifest.Sources.ContainsKey("ecoregions"))
                Assert.Equal("earth." + expected, biome.Id);

            var score = batch.Score(tile, ordinal);
            Assert.Equal(tile.ScoreSite(ordinal, world, config).Factors, score.Factors);
            Assert.Equal(biome.Buildable && !biome.IsWater, score.Factors.Buildable);
            Assert.Equal(biome.Buildable && biome.IsWater,
                batch.Score(tile, ordinal, WaterPlacement.Required).Factors.Buildable);
            var (actualLat, actualLon) = HexGrid.ToLatLon(hex);
            var openSun = SolarExposure.AnnualDaylightFraction(actualLat, config.AxialTiltDeg, config.MinSunElevationDeg);
            var openLink = CommunicationVisibility.MeanQuality(body, actualLat, actualLon, 0, config);
            Assert.InRange(score.Factors.Sunlight, 0, openSun + 1e-12);
            Assert.InRange(score.Factors.Comms, 0, openLink + 1e-12);
            if (body != KnownBodies.Moon)
            {
                Assert.Equal(openSun, score.Factors.Sunlight);
                Assert.Equal(openLink, score.Factors.Comms);
            }

            var mode = biome.IsWater ? TerrainMode.Waterborne : TerrainMode.Land;
            var neighbours = HexGrid.Neighbors(hex).Select(n => (ulong)n).ToHashSet();
            var next = Enumerable.Range(0, tile.HexCount).FirstOrDefault(i =>
                neighbours.Contains((ulong)tile.Cells[i]) && tile.Biome(i, world.Biomes).IsWater == biome.IsWater, -1);
            if (next < 0) continue; // An isolated island or river cell has no legal local leg.
            modes.Add(mode);
            var route = RegionalRoutePlanner.PlanLocal(world, tile, ordinal, next, 8, mode);
            Assert.NotNull(route);
            var dispatch = RegionalRoutePlanner.Plan(world, region, (ulong)hex, region,
                (ulong)tile.Cells[next], 8, mode);
            Assert.NotNull(dispatch);
            Assert.Equal(route.TotalHours, dispatch.TotalHours);
            Assert.Equal(route.TotalDistanceKm, dispatch.TotalDistanceKm);
            var first = route.Legs[0];
            var km = HexGrid.DistanceKm(hex, tile.Cells[first.To], radius);
            var speed = MovementModel.SpeedMultiplierFromGrade(biome, tile.Biome(first.To, world.Biomes),
                record.ElevationM, tile.ElevationM(first.To), km, tile.Crater(first.To), mode);
            Assert.Equal(km / (8 * speed), first.Hours);
        }
        Assert.Contains(TerrainMode.Land, modes);
        Assert.Equal(body == KnownBodies.Earth, modes.Contains(TerrainMode.Waterborne));
    }

    [Fact]
    public void ChangedEarthBakeRejectsAgencyLoadAndWriteWithoutChangingSavedBytes()
    {
        var fingerprints = KnownBodies.ReadyKeys.ToDictionary(key => key,
            key => new BakeFingerprint(key, 6, 3, 41162, "2026-12-01T00:00:00Z"));
        var agency = AgencyCampaign.Create(fingerprints);
        using var slot = new TemporarySlot();
        var store = new AgencyCampaignStore(slot.Path);
        store.Save(agency);
        var saved = File.ReadAllBytes(store.MetaPath);
        var earth = fingerprints[KnownBodies.Earth];
        foreach (var changed in new[]
        {
            earth with { GeneratedUtc = "2026-12-02T00:00:00Z" },
            earth with { RegionCount = 41161 }, earth with { BodyKey = KnownBodies.Mars },
            earth with { FineResolution = 7 }, earth with { RegionResolution = 4 }
        })
        {
            agency.Fingerprints[KnownBodies.Earth] = changed;
            Assert.Throws<InvalidDataException>(() => store.Load(agency.Fingerprints));
            Assert.Throws<InvalidDataException>(() => store.Save(agency));
            Assert.Equal(saved, File.ReadAllBytes(store.MetaPath));
        }
        agency.Fingerprints[KnownBodies.Earth] = earth;
        Assert.Equal(agency.GenerationId, store.Load(agency.Fingerprints).GenerationId);
    }

    private sealed class TemporarySlot : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("spm-surface-").FullName;
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}

using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Linq;
using H3;
using H3.Algorithms;
using H3.Extensions;
using Sim.Biomes;
using Sim.Hex;
using Sim.Movement;
using Sim.World;

namespace Sim.Site;

/// <summary>
/// Extension methods on <see cref="RegionTile"/> for site scoring.
/// </summary>
public static class RegionTileScoring
{
    // Overlapping footprints reuse results for the lifetime of the immutable tile.
    private static readonly ConditionalWeakTable<RegionTile, TileCache> Tiles = new();

    private sealed class TileCache(RegionTile tile)
    {
        public readonly Dictionary<ulong, int> Ordinals = tile.Cells
            .Select((cell, i) => (Id: (ulong)cell, Index: i)).ToDictionary(p => p.Id, p => p.Index);
        public readonly ConcurrentDictionary<(ulong Cell, bool Lunar, double Radius, double Tilt, double Minimum), double>
            Fractions = new();
        private readonly ConcurrentDictionary<(ulong Cell, double Radius), double[]> _horizons = new();

        public double[] Horizon(H3Index cell, double radiusKm)
            => _horizons.GetOrAdd(((ulong)cell, radiusKm),
                _ => TerrainHorizon.Calculate(tile, cell, Ordinals, radiusKm));
    }

    private static TileCache Cache(RegionTile tile) => Tiles.GetValue(tile, static t => new TileCache(t));

    /// <summary>One synchronous scoring pass. Discard before the clock or network changes.</summary>
    public sealed class Batch(BodyWorld world, SiteScorerConfig config)
    {
        private readonly Dictionary<ulong, double> _links = new();
        private readonly double _hour = config.GameHour?.Invoke() ?? 0;

        public SiteScore Score(RegionTile tile, int ordinal, WaterPlacement water = WaterPlacement.Forbidden)
            => ScoreCore(tile, ordinal, world, config, water, _hour, _links);
    }

    /// <summary>
    /// Scores a site footprint centered on <paramref name="centerOrdinal"/> within this region.
    /// </summary>
    /// <param name="tile">The region tile to score within.</param>
    /// <param name="centerOrdinal">Ordinal index of the center hex in this region's tile.</param>
    /// <param name="world">The parent BodyWorld (for biome registry and body metadata).</param>
    /// <param name="config">Scoring configuration (weights, body radius, resource deposits, etc.).</param>
    /// <param name="waterPlacement">Water permission for the placement centre; neighbours only need buildable terrain.</param>
    /// <returns>A <see cref="SiteScore"/> with factor breakdown and composite score.</returns>
    public static SiteScore ScoreSite(
        this RegionTile tile,
        int centerOrdinal,
        BodyWorld world,
        SiteScorerConfig config,
        WaterPlacement waterPlacement = WaterPlacement.Forbidden)
        => ScoreCore(tile, centerOrdinal, world, config, waterPlacement, config?.GameHour?.Invoke() ?? 0, null);

    private static SiteScore ScoreCore(RegionTile tile, int centerOrdinal, BodyWorld world,
        SiteScorerConfig config, WaterPlacement waterPlacement, double hour, Dictionary<ulong, double>? links)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(config);

        if ((uint)centerOrdinal >= (uint)tile.HexCount)
            throw new ArgumentOutOfRangeException(nameof(centerOrdinal), centerOrdinal, $"Region has {tile.HexCount} hexes.");

        // Build footprint: center + neighbors within radius
        var footprint = BuildFootprint(tile, centerOrdinal, config.FootprintRadius);
        var centerHex = tile.Cells[centerOrdinal];

        // Water permission applies to the placement centre. The surrounding
        // scoring footprint only tests whether its terrain is buildable at all:
        // a coastal water site can legitimately have land neighbours, and a
        // land site can have water neighbours. Multi-hex building footprints
        // enforce their own water rule in BuildingDef.CanPlaceAt.
        var buildable = world.Biomes.TryGet(tile.BiomeCode(centerOrdinal), out var centerBiome)
                        && centerBiome.Buildable
                        && WaterPlacementRules.Allows(waterPlacement, centerBiome)
                        && footprint.All(h => IsBuildable(tile, world, h));

        // Compute factors
        var sunlight = ComputeSunlight(tile, footprint, world.BodyKey, config);
        var comms = ComputeComms(tile, footprint, world.BodyKey, config, hour, links);
        var terrain = ComputeTerrain(tile, footprint);
        var resources = ComputeResources(footprint, config);
        var craterClearance = ComputeCraterClearance(tile, footprint);

        var factors = new SiteFactors
        {
            Sunlight = sunlight,
            Comms = comms,
            Terrain = terrain,
            Resources = resources,
            CraterClearance = craterClearance,
            Buildable = buildable
        };

        return new SiteScore
        {
            Center = centerHex,
            Footprint = footprint,
            Factors = factors
        };
    }

    /// <summary>
    /// Scores all valid sites in this region and returns the top <paramref name="count"/> results.
    /// </summary>
    public static IReadOnlyList<SiteScore> FindBestSites(
        this RegionTile tile,
        BodyWorld world,
        SiteScorerConfig config,
        int count = 10,
        WaterPlacement waterPlacement = WaterPlacement.Forbidden)
    {
        var scores = new List<SiteScore>(tile.HexCount);
        var batch = new Batch(world, config);

        for (int i = 0; i < tile.HexCount; i++)
        {
            var score = batch.Score(tile, i, waterPlacement);
            if (score.IsViable(config))
                scores.Add(score);
        }

        return scores
            .OrderByDescending(s => s.CompositeWith(config.Weights))
            .Take(count)
            .ToList();
    }

    /// <summary>
    /// Builds the footprint hex list: center + all hexes within <paramref name="radius"/> rings.
    /// </summary>
    private static IReadOnlyList<H3Index> BuildFootprint(RegionTile tile, int centerOrdinal, int radius)
    {
        var centerHex = tile.Cells[centerOrdinal];
        var footprint = new List<H3Index> { centerHex };

        if (radius > 0)
        {
            var ordinals = Cache(tile).Ordinals;
            var neighbors = centerHex.GridDiskDistances(radius)
                .Where(c => c.Distance >= 1 && c.Distance <= radius)
                .Select(c => c.Index);

            // Only keep neighbors that are in this region's tile
            footprint.AddRange(neighbors.Where(h => ordinals.ContainsKey((ulong)h)));
        }

        return footprint;
    }

    private static bool IsBuildable(RegionTile tile, BodyWorld world, H3Index hex)
    {
        var ordinal = FindOrdinal(tile, hex);
        if (ordinal < 0) return false;

        var biomeCode = tile.BiomeCode(ordinal);
        return world.Biomes.TryGet(biomeCode, out var biome) && biome.Buildable;
    }

    private static int FindOrdinal(RegionTile tile, H3Index hex)
        => Cache(tile).Ordinals.GetValueOrDefault((ulong)hex, -1);

    /// <summary>
    /// Annual fraction of local time with the Sun above the configured horizon.
    /// </summary>
    private static double ComputeSunlight(RegionTile tile, IReadOnlyList<H3Index> footprint,
        string bodyKey, SiteScorerConfig config)
    {
        if (footprint.Count == 0) return 0.0;

        var cache = Cache(tile);
        var lunar = bodyKey == KnownBodies.Moon;
        double total = 0.0;
        foreach (var hex in footprint)
        {
            var key = ((ulong)hex, lunar, config.BodyRadiusKm, config.AxialTiltDeg, config.MinSunElevationDeg);
            total += cache.Fractions.GetOrAdd(key, _ => SolarExposure.AnnualDaylightFraction(
                HexGrid.ToLatLon(hex).Latitude, config.AxialTiltDeg, config.MinSunElevationDeg,
                lunar ? cache.Horizon(hex, config.BodyRadiusKm) : []));
        }

        return total / footprint.Count;
    }

    /// <summary>
    /// Average the same forecast window across all footprint cells.
    /// </summary>
    private static double ComputeComms(RegionTile tile, IReadOnlyList<H3Index> footprint,
        string bodyKey, SiteScorerConfig config, double startHour, Dictionary<ulong, double>? links)
    {
        if (footprint.Count == 0) return 0.0;

        var cache = Cache(tile);
        double total = 0.0;
        foreach (var hex in footprint)
        {
            if (links is null || !links.TryGetValue((ulong)hex, out var quality))
            {
                var (lat, lon) = HexGrid.ToLatLon(hex);
                quality = CommunicationVisibility.MeanQuality(bodyKey, lat, lon, startHour, config,
                    bodyKey == KnownBodies.Moon ? cache.Horizon(hex, config.BodyRadiusKm) : []);
                links?.Add((ulong)hex, quality);
            }
            total += quality;
        }

        return total / footprint.Count;
    }

    /// <summary>
    /// Terrain suitability: inverse of slope/roughness within footprint.
    /// Uses elevation differences between center and neighbors.
    /// </summary>
    private static double ComputeTerrain(RegionTile tile, IReadOnlyList<H3Index> footprint)
    {
        if (footprint.Count <= 1) return 1.0;

        var centerOrdinal = FindOrdinal(tile, footprint[0]);
        if (centerOrdinal < 0) return 0.5;

        var centerElev = tile.ElevationM(centerOrdinal);
        double maxDiff = 0.0;

        foreach (var hex in footprint.Skip(1))
        {
            var ordinal = FindOrdinal(tile, hex);
            if (ordinal < 0) continue;

            var elev = tile.ElevationM(ordinal);
            var diff = Math.Abs(elev - centerElev);
            if (diff > maxDiff) maxDiff = diff;
        }

        return Math.Clamp(1.0 - maxDiff / 1000.0, 0.0, 1.0);
    }

    /// <summary>
    /// Resource proximity: inverse distance to nearest known deposit.
    /// </summary>
    private static double ComputeResources(IReadOnlyList<H3Index> footprint, SiteScorerConfig config)
    {
        if (footprint.Count == 0 || config.ResourceDeposits.Count == 0)
            return 0.5;

        double bestScore = 0.0;

        foreach (var hex in footprint)
        {
            var (lat, lon) = HexGrid.ToLatLon(hex);
            var hexVec = LatLonToVector(lat, lon);

            foreach (var deposit in config.ResourceDeposits)
            {
                var depVec = LatLonToVector(deposit.LatitudeDeg, deposit.LongitudeDeg);
                var dot = VectorDot(hexVec, depVec);
                var angle = Math.Acos(Math.Clamp(dot, -1.0, 1.0));
                var distanceKm = angle * config.BodyRadiusKm;

                var score = deposit.Richness * Math.Exp(-distanceKm / 50.0);
                if (score > bestScore) bestScore = score;
            }
        }

        return Math.Clamp(bestScore, 0.0, 1.0);
    }

    /// <summary>
    /// Crater clearance: 1.0 = no craters in footprint, lower = rim/floor presence.
    /// Single-cell crater = 0.7, multi-cell = 0.5, mixed = average.
    /// </summary>
    private static double ComputeCraterClearance(RegionTile tile, IReadOnlyList<H3Index> footprint)
    {
        if (footprint.Count == 0) return 1.0;

        double total = 0.0;
        foreach (var hex in footprint)
        {
            var ordinal = FindOrdinal(tile, hex);
            if (ordinal < 0) { total += 1.0; continue; }

            total += tile.Crater(ordinal) switch
            {
                CraterKind.None => 1.0,
                CraterKind.SingleCell => 0.7,
                CraterKind.MultiCell => 0.5,
                _ => 1.0
            };
        }

        return total / footprint.Count;
    }

    private static (double X, double Y, double Z) LatLonToVector(double latDeg, double lonDeg)
    {
        var lat = latDeg * Math.PI / 180.0;
        var lon = lonDeg * Math.PI / 180.0;
        var cosLat = Math.Cos(lat);
        return (cosLat * Math.Cos(lon), Math.Sin(lat), cosLat * Math.Sin(lon));
    }

    private static double VectorDot((double X, double Y, double Z) a, (double X, double Y, double Z) b)
        => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}

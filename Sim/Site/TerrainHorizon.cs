using H3;
using H3.Algorithms;
using Sim.Hex;
using Sim.World;

namespace Sim.Site;

/// <summary>Local skyline from two rings of baked fine-cell elevations.</summary>
internal static class TerrainHorizon
{
    public static double[] Calculate(RegionTile tile, H3Index cell, Dictionary<ulong, int> ordinals,
        double radiusKm) => Calculate(cell, radiusKm,
            h => ordinals.TryGetValue((ulong)h, out var i) ? tile.ElevationM(i) : null);

    // Live generation needs the full disk, including cells in other shards.
    // Read each touched tile once, then retain only the 24 angular bins.
    public static double[] ForSite(BodyWorld world, H3Index cell)
    {
        var tiles = new Dictionary<ulong, Dictionary<ulong, short>>();
        short? Elevation(H3Index h)
        {
            var region = (ulong)HexGrid.Region(h, world.RegionResolution);
            if (!tiles.TryGetValue(region, out var heights))
            {
                if (!world.TryGetRegion(region, out var tile)) return null; // Partial scenario bake.
                tiles.Add(region, heights = new(tile.HexCount));
                for (int i = 0; i < tile.HexCount; i++) heights[(ulong)tile.Cells[i]] = tile.ElevationM(i);
            }
            return heights[(ulong)h];
        }
        return Calculate(cell, world.Manifest.Body.RadiusKm, Elevation);
    }

    private static double[] Calculate(H3Index cell, double radiusKm, Func<H3Index, short?> elevation)
    {
        const int sectors = 24;
        var horizon = new double[sectors];
        Array.Fill(horizon, -90);
        var (lat, lon) = HexGrid.ToLatLon(cell);
        var (sinLat, cosLat) = Math.SinCos(lat * Math.PI / 180);
        var radius = radiusKm * 1000;
        var observer = radius + (elevation(cell) ?? throw new InvalidDataException("Missing observer elevation."));
        foreach (var neighbor in cell.GridDiskDistances(2))
        {
            if (neighbor.Distance == 0 || elevation(neighbor.Index) is not { } height)
                continue;

            // Project the neighbour's radial vector onto local east, north and up.
            var (otherLat, otherLon) = HexGrid.ToLatLon(neighbor.Index);
            var (s, c) = Math.SinCos(otherLat * Math.PI / 180);
            var (sinDelta, cosDelta) = Math.SinCos((otherLon - lon) * Math.PI / 180);
            var east = c * sinDelta;
            var north = cosLat * s - sinLat * c * cosDelta;
            var up = sinLat * s + cosLat * c * cosDelta;
            var r = radius + height;
            var angle = Math.Atan2(r * up - observer, r * Math.Sqrt(east * east + north * north))
                * 180 / Math.PI;

            // Six neighbours in ring one, twelve in ring two. Centre each
            // approximate angular footprint on its true bearing clockwise from north.
            var bearing = Math.Atan2(east, north) * sectors / Math.Tau;
            var width = sectors / (6 * neighbor.Distance);
            var start = (int)Math.Round(bearing - width / 2.0) + sectors;
            for (int j = 0; j < width; j++)
            {
                var bin = (start + j) % sectors;
                horizon[bin] = Math.Max(horizon[bin], angle);
            }
        }
        return horizon;
    }
}

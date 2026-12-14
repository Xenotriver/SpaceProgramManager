using H3;
using H3.Algorithms;
using Sim.Hex;
using Sim.World;

namespace Sim.Site;

/// <summary>Local skyline from two rings of baked fine-cell elevations.</summary>
internal static class LunarHorizon
{
    public static double Calculate(RegionTile tile, H3Index cell, Dictionary<ulong, int> ordinals,
        SiteScorerConfig config)
    {
        const int sectors = 24;
        var horizon = new double[sectors];
        Array.Fill(horizon, config.MinSunElevationDeg);
        var (lat, lon) = HexGrid.ToLatLon(cell);
        var (sinLat, cosLat) = Math.SinCos(lat * Math.PI / 180);
        var radius = config.BodyRadiusKm * 1000;
        var observer = radius + tile.ElevationM(ordinals[(ulong)cell]);
        foreach (var neighbor in cell.GridDiskDistances(2))
        {
            if (neighbor.Distance == 0 || !ordinals.TryGetValue((ulong)neighbor.Index, out var i))
                continue;

            // Project the neighbour's radial vector onto local east, north and up.
            var (otherLat, otherLon) = HexGrid.ToLatLon(neighbor.Index);
            var (s, c) = Math.SinCos(otherLat * Math.PI / 180);
            var (sinDelta, cosDelta) = Math.SinCos((otherLon - lon) * Math.PI / 180);
            var east = c * sinDelta;
            var north = cosLat * s - sinLat * c * cosDelta;
            var up = sinLat * s + cosLat * c * cosDelta;
            var r = radius + tile.ElevationM(i);
            var angle = Math.Atan2(r * up - observer, r * Math.Sqrt(east * east + north * north))
                * 180 / Math.PI;
            if (angle <= config.MinSunElevationDeg) continue;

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
        return SolarExposure.AnnualDaylightFraction(lat, config.AxialTiltDeg,
            config.MinSunElevationDeg, horizon);
    }
}

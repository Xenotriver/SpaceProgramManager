using H3;
using H3.Algorithms;
using Sim.Hex;
using Sim.World;

namespace Sim.Movement;

/// <summary>One adjacent fine-hex crossing in a route that may span regions.</summary>
public readonly record struct RegionalRouteLeg(
    ulong FromRegion,
    ulong FromHex,
    ulong ToRegion,
    ulong ToHex,
    double DistanceKm,
    double Hours, int FromPart = 0, int ToPart = 0, bool Bridge = false);

/// <summary>A planned route across any number of region tiles.</summary>
public sealed record RegionalRoutePlan(
    IReadOnlyList<RegionalRouteLeg> Legs,
    double TotalDistanceKm,
    double TotalHours)
{
    public int LegCount => Legs.Count;

    public ulong StartRegion => LegCount == 0 ? 0UL : Legs[0].FromRegion;

    public ulong StartHex => LegCount == 0 ? 0UL : Legs[0].FromHex;

    public ulong GoalRegion => LegCount == 0 ? 0UL : Legs[^1].ToRegion;

    public ulong GoalHex => LegCount == 0 ? 0UL : Legs[^1].ToHex;

    /// <summary>Number of fine-hex steps that cross a region boundary.</summary>
    public int RegionCrossings => Legs.Count(leg => leg.FromRegion != leg.ToRegion);
}

/// <summary>
/// Select a corridor on the region graph, then optimise travel time on all
/// fine cells in that corridor, including the approaches to each crossing.
/// </summary>
public static class RegionalRoutePlanner
{
    private readonly record struct Cell(RegionTile Tile, int Ordinal)
    {
        public H3Index Index => Tile.Cells[Ordinal];
        public ulong Region => Tile.Entry.Index;
    }

    /// <summary>Single-tile preview. Local ids are the original tile ordinals.</summary>
    public static RoutePlan? PlanLocal(BodyWorld world, RegionTile tile, int start, int goal,
        double baseSpeedKmh, TerrainMode mode = TerrainMode.Land)
    {
        var cells = Cells([tile]);
        return PlanFine(world, cells, start, goal, baseSpeedKmh, mode);
    }

    public static RegionalRoutePlan? Plan(
        BodyWorld world, ulong fromRegion, ulong fromHex, ulong toRegion, ulong toHex,
        double baseSpeedKmh, TerrainMode mode = TerrainMode.Land)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!double.IsFinite(baseSpeedKmh) || baseSpeedKmh <= 0)
            throw new ArgumentOutOfRangeException(nameof(baseSpeedKmh));

        var tiles = new Dictionary<ulong, RegionTile>();
        RegionTile Tile(ulong region)
        {
            if (!tiles.TryGetValue(region, out var tile))
                tiles[region] = tile = world.GetRegion(region);
            return tile;
        }

        bool ValidEndpoint(ulong region, ulong hex)
        {
            if (!world.TryGetRegionEntry(region, out _)) return false;
            var tile = Tile(region);
            for (int i = 0; i < tile.HexCount; i++)
                if ((ulong)tile.Cells[i] == hex)
                    return MovementModel.CanEnter(tile.Biome(i, world.Biomes), mode);
            return false;
        }

        if (!ValidEndpoint(fromRegion, fromHex) || !ValidEndpoint(toRegion, toHex))
            return null;

        var corridor = RegionPath(world, fromRegion, toRegion, mode, Tile);
        if (corridor is null) return null;
        var cells = Cells(IncludeAlternatives(world, corridor).Select(Tile));
        var start = Array.FindIndex(cells, c => (ulong)c.Index == fromHex);
        var goal = Array.FindIndex(cells, c => (ulong)c.Index == toHex);
        var route = PlanFine(world, cells, start, goal, baseSpeedKmh, mode);
        if (route is null) return null;

        var legs = route.Legs.Select(leg =>
        {
            var a = cells[leg.From];
            var b = cells[leg.To];
            return new RegionalRouteLeg(a.Region, (ulong)a.Index, b.Region, (ulong)b.Index,
                leg.DistanceKm, leg.Hours);
        }).ToArray();
        return new RegionalRoutePlan(legs, route.TotalDistanceKm, route.TotalHours);
    }

    private static Cell[] Cells(IEnumerable<RegionTile> tiles)
        => tiles.SelectMany(tile => tile.Cells.Select((_, i) => new Cell(tile, i))).ToArray();

    // At a bend either of two regions can connect the same pair of tiles.
    // Let fine A* choose between them using actual grades and water access.
    private static IEnumerable<ulong> IncludeAlternatives(BodyWorld world, List<ulong> path)
    {
        var seen = new HashSet<ulong>(path);
        foreach (var region in path) yield return region;
        for (int i = 2; i < path.Count; i++)
        {
            var exits = HexGrid.Neighbors(new H3Index(path[i]));
            foreach (var entry in HexGrid.Neighbors(new H3Index(path[i - 2])))
            {
                var id = (ulong)entry;
                if (exits.Any(exit => (ulong)exit == id) && seen.Add(id) && world.TryGetRegionEntry(id, out _))
                    yield return id;
            }
        }
    }

    private static RoutePlan? PlanFine(BodyWorld world, Cell[] cells, int start, int goal,
        double speedKmh, TerrainMode mode)
    {
        var ids = new Dictionary<ulong, int>(cells.Length);
        for (int i = 0; i < cells.Length; i++)
            ids.Add((ulong)cells[i].Index, i);

        var adjacency = new int[cells.Length][];
        for (int i = 0; i < cells.Length; i++)
        {
            var adjacent = new List<int>(6);
            foreach (var n in cells[i].Index.GridDiskDistances(1))
                if (n.Distance == 1 && ids.TryGetValue((ulong)n.Index, out var id))
                    adjacent.Add(id);
            adjacency[i] = adjacent.ToArray();
        }

        return RoutePlanner.Plan(start, goal, adjacency,
            i => cells[i].Tile.Biome(cells[i].Ordinal, world.Biomes),
            i => cells[i].Tile.Crater(cells[i].Ordinal),
            (a, b) => HexGrid.DistanceKm(cells[a].Index, cells[b].Index, world.Manifest.Body.RadiusKm),
            speedKmh, mode, i => cells[i].Tile.ElevationM(cells[i].Ordinal));
    }

    // Coarse A* uses kilometres for both edge weights and the great-circle
    // lower bound. Only fine-cell travel times contribute to the actual ETA.
    private static List<ulong>? RegionPath(BodyWorld world, ulong start, ulong goal,
        TerrainMode mode, Func<ulong, RegionTile> tile)
    {
        if (start == goal) return [start];
        var unrestricted = world.Biomes.All.All(b => MovementModel.CanEnter(b, mode));
        var best = new Dictionary<ulong, double> { [start] = 0 };
        var previous = new Dictionary<ulong, ulong>();
        var closed = new HashSet<ulong>();
        var open = new PriorityQueue<ulong, double>();
        open.Enqueue(start, 0);
        while (open.TryDequeue(out var current, out _))
        {
            if (!closed.Add(current)) continue;
            if (current == goal)
            {
                var path = new List<ulong> { goal };
                for (var node = goal; node != start; node = previous[node])
                    path.Add(previous[node]);
                path.Reverse();
                return path;
            }

            var center = new H3Index(current);
            foreach (var neighbour in HexGrid.Neighbors(center))
            {
                var next = (ulong)neighbour;
                if (closed.Contains(next) || !world.TryGetRegionEntry(next, out _)) continue;
                var km = best[current] + HexGrid.DistanceKm(center, neighbour, world.Manifest.Body.RadiusKm);
                if (km >= best.GetValueOrDefault(next, double.PositiveInfinity)) continue;
                if (!unrestricted && !HasCrossing(tile(current), tile(next), world, mode)) continue;
                best[next] = km;
                previous[next] = current;
                var remaining = next == goal ? 0 :
                    HexGrid.DistanceKm(neighbour, new H3Index(goal), world.Manifest.Body.RadiusKm);
                open.Enqueue(next, km + remaining);
            }
        }
        return null;
    }

    private static bool HasCrossing(RegionTile from, RegionTile to, BodyWorld world, TerrainMode mode)
    {
        var destinations = new HashSet<ulong>();
        for (int i = 0; i < to.HexCount; i++)
            if (MovementModel.CanEnter(to.Biome(i, world.Biomes), mode))
                destinations.Add((ulong)to.Cells[i]);
        if (destinations.Count == 0) return false;

        for (int i = 0; i < from.HexCount; i++)
        {
            if (!MovementModel.CanEnter(from.Biome(i, world.Biomes), mode)) continue;
            foreach (var n in from.Cells[i].GridDiskDistances(1))
                if (n.Distance == 1 && destinations.Contains((ulong)n.Index)) return true;
        }
        return false;
    }
}

using H3;
using NetTopologySuite.Geometries;
using Sim.Biomes;
using Sim.Buildings;
using Sim.Hex;
using Sim.Movement;
using Sim.World;

namespace Sim.Campaign;

public readonly record struct SurfaceNode(ulong Hex, int Part);
public sealed record Crossing(SurfaceNode A, SurfaceNode B, SurfaceNode[] Channel,
    double Clearance, bool Open);

public sealed partial class CampaignState
{
    private IEnumerable<Crossing> Crossings => EnumerateCrossings();
    partial void GatherCrossings(List<Crossing> result);
    private List<Crossing> EnumerateCrossings()
    {
        var result = new List<Crossing>();
        GatherCrossings(result);
        return result;
    }

    public RoutePlan? PreviewLandRoute(RegionTile tile, int from, int to, double speed)
    {
        if (Rivers == null) return RegionalRoutePlanner.PlanLocal(_world, tile, from, to, speed);
        var planner = new WaterRoutes(_world, Rivers, Crossings.ToArray(), TerrainMode.Land, speed, tile.Entry.Index);
        var plan = planner.Plan(new((ulong)tile.Cells[from], 0), tile.Entry.Index, (ulong)tile.Cells[to], null);
        if (plan == null) return null;
        var ids = tile.Cells.Select((h, i) => ((ulong)h, i)).ToDictionary(p => p.Item1, p => p.i);
        return new(plan.Legs.Select(l => new RouteLeg(ids[l.FromHex], ids[l.ToHex], l.DistanceKm,
            l.DistanceKm / (l.Hours * speed), l.Hours)).ToArray(), plan.TotalDistanceKm, plan.TotalHours);
    }

    private RegionalRoutePlan? SurfacePlan(RoverState rover, ulong region, ulong hex, int? target,
        double maxHours = double.PositiveInfinity)
    {
        var start = new SurfaceNode(rover.LocationHex!.Value, rover.LocationPart);
        if (Rivers == null)
            return RegionalRoutePlanner.Plan(_world, rover.LocationRegion!.Value, start.Hex,
                region, hex, rover.SpeedKmh, TerrainModeFor(rover));
        return new WaterRoutes(_world, Rivers, Crossings.ToArray(), TerrainModeFor(rover), rover.SpeedKmh)
            .Plan(start, region, hex, target, maxHours);
    }
}

internal sealed class WaterRoutes(BodyWorld world, RiverNetwork rivers, Crossing[] bridges,
    TerrainMode mode, double speed, ulong? within = null)
{
    private sealed record Cell(ulong Region, H3Index Index, Biome Biome, double Height, RiverPart[]? Parts)
    {
        private Geometry? _boundary;
        public int Count => Parts?.Length ?? 1;
        public int Level(int i) => Parts?[i].Level ?? (Biome.IsWater ? 6 : 0);
        public Geometry Shape(int i) => Parts?[i].Shape ?? (_boundary ??= RiverNetwork.Boundary(Index));
    }

    private readonly Dictionary<ulong, RegionTile> _tiles = new();
    private readonly Dictionary<ulong, Cell> _cells = new();
    private Cell Load(ulong id)
    {
        if (_cells.TryGetValue(id, out var cached)) return cached;
        var index = new H3Index(id);
        var region = (ulong)HexGrid.Region(index, world.RegionResolution);
        if (!_tiles.TryGetValue(region, out var tile)) _tiles[region] = tile = world.GetRegion(region);
        for (int i = 0; i < tile.HexCount; i++)
        {
            if ((ulong)tile.Cells[i] != id) continue;
            var biome = tile.Biome(i, world.Biomes);
            if (biome.WaterKind == WaterKind.River) biome = biome with { WaterKind = WaterKind.None };
            return _cells[id] = new(region, index, biome, tile.ElevationM(i), biome.IsWater ? null : rivers.Get(id));
        }
        throw new InvalidDataException("Unknown surface cell");
    }

    private bool Allows(int level) => mode switch
    {
        TerrainMode.Waterborne => rivers.Navigable(level),
        TerrainMode.Land => level == 0,
        _ => true,
    };

    private IEnumerable<(SurfaceNode Node, double Km, double Hours, bool Bridge)> Edges(SurfaceNode node)
    {
        var a = Load(node.Hex);
        int level = a.Level(node.Part);
        if (mode == TerrainMode.Land)
        {
            foreach (var span in bridges)
            {
                if (!span.Open || (span.A != node && span.B != node)) continue;
                var end = span.A == node ? span.B : span.A;
                if (within.HasValue && Load(end.Hex).Region != within) continue;
                double length = Math.Max(.05, span.Channel.Sum(w => rivers.Width(Load(w.Hex).Level(w.Part))) / 1000);
                yield return (end, length, length / speed, true);
            }
            if (a.Parts != null)
            foreach (var water in a.Parts.Where(p => p.Level is 1 or 2 && p.Meets(a.Shape(node.Part))))
            {
                double km = rivers.Width(water.Level) / 1000;
                for (int i = 0; i < a.Count; i++)
                    if (i != node.Part && !a.Parts[i].Wet && water.Meets(a.Shape(i)))
                        yield return (new(node.Hex, i), km, km / speed * (water.Level == 1 ? 2 : 4), false);
            }
        }
        foreach (var next in HexGrid.Neighbors(a.Index).Append(a.Index))
        {
            var id = (ulong)next;
            if (within.HasValue && (ulong)HexGrid.Region(next, world.RegionResolution) != within) continue;
            var b = Load(id);
            for (int i = 0; i < b.Count; i++)
            {
                int nextLevel = b.Level(i);
                if (!Allows(nextLevel) || (id == node.Hex && i == node.Part)) continue;
                if (id == node.Hex && level == 0 && nextLevel == 0) continue;
                var dest = new SurfaceNode(id, i);
                if (nextLevel > 0 && bridges.Any(s => s.Channel.Contains(dest)
                    && s.Clearance < (mode == TerrainMode.Waterborne ? 5 : 1))) continue;
                if (a.Parts != null ? !a.Parts[node.Part].Meets(b.Shape(i))
                    : b.Parts != null && !b.Parts[i].Meets(a.Shape(node.Part))) continue;
                double km = id == node.Hex ? rivers.Width(Math.Max(level, nextLevel)) / 1000
                    : HexGrid.DistanceKm(a.Index, next, world.Manifest.Body.RadiusKm);
                double mult = level > 0 || nextLevel > 0 ? (mode == TerrainMode.Amphibious ? .65 : 1)
                    : MovementModel.SpeedMultiplierFromGrade(a.Biome, b.Biome, a.Height, b.Height, km);
                if (mult > 0) yield return (dest, km, km / (speed * mult), false);
            }
        }
    }

    public RegionalRoutePlan? Plan(SurfaceNode start, ulong region, ulong hex, int? part,
        double maxHours = double.PositiveInfinity)
    {
        if (!new H3Index(hex).IsValidCell || new H3Index(hex).Resolution != world.FineResolution
            || Load(hex).Region != region) return null;
        var goal = Load(hex);
        int target = part ?? Enumerable.Range(0, goal.Count).FirstOrDefault(i => Allows(goal.Level(i)), -1);
        if ((uint)target >= goal.Count || !Allows(goal.Level(target))
            || (uint)start.Part >= Load(start.Hex).Count || !Allows(Load(start.Hex).Level(start.Part))) return null;
        if (goal.Level(target) > 0 && bridges.Any(s => s.Channel.Contains(new(hex, target))
            && s.Clearance < (mode == TerrainMode.Waterborne ? 5 : 1))) return null;
        var queue = new PriorityQueue<SurfaceNode, double>();
        var best = new Dictionary<SurfaceNode, double> { [start] = 0 };
        var prev = new Dictionary<SurfaceNode, RegionalRouteLeg>();
        var closed = new HashSet<SurfaceNode>();
        queue.Enqueue(start, 0);
        while (queue.TryDequeue(out var node, out _) && closed.Count < 50000)
        {
            if (!closed.Add(node)) continue;
            if (node == new SurfaceNode(hex, target))
            {
                var legs = new List<RegionalRouteLeg>();
                while (prev.TryGetValue(node, out var leg))
                {
                    legs.Add(leg);
                    node = new(leg.FromHex, leg.FromPart);
                }
                legs.Reverse();
                return new(legs, legs.Sum(l => l.DistanceKm), legs.Sum(l => l.Hours));
            }
            foreach (var (dest, km, hours, bridge) in Edges(node))
            {
                double cost = best[node] + hours;
                if (cost > maxHours || cost >= best.GetValueOrDefault(dest, double.PositiveInfinity)) continue;
                best[dest] = cost;
                var b = Load(dest.Hex);
                prev[dest] = new(Load(node.Hex).Region, node.Hex, b.Region, dest.Hex, km, hours, node.Part, dest.Part, bridge);
                queue.Enqueue(dest, cost + HexGrid.DistanceKm(b.Index, goal.Index, world.Manifest.Body.RadiusKm) / (speed * 1.15));
            }
        }
        return null;
    }
}

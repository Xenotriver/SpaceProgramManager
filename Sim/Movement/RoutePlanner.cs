using Sim.Biomes;

namespace Sim.Movement;

/// <summary>One leg of a planned route: the cost of entering <see cref="To"/>.</summary>
public readonly record struct RouteLeg(int From, int To, double DistanceKm, double SpeedMultiplier, double Hours);

/// <summary>A planned route across a grid of cells identified by integer ids.</summary>
public sealed record RoutePlan(IReadOnlyList<RouteLeg> Legs, double TotalDistanceKm, double TotalHours)
{
    public int LegCount => Legs.Count;

    public int Start => Legs.Count == 0 ? -1 : Legs[0].From;

    public int Goal => Legs.Count == 0 ? -1 : Legs[^1].To;
}

/// <summary>
/// Cheapest-time route between two cells (design doc §2.3).
///
/// The grid is passed in as plain integer ids plus delegates, so the planner is
/// engine-free and testable without H3. Edge cost is the travel time of entering
/// a cell: distance / (base speed × speed multiplier), where the multiplier comes
/// from directed grade or the <b>destination</b> cell's crater.
/// </summary>
public static class RoutePlanner
{
    /// <summary>
    /// Plans the fastest route from <paramref name="start"/> to <paramref name="goal"/>,
    /// or returns <see langword="null"/> when the goal cannot be reached.
    /// </summary>
    /// <param name="neighbours">Adjacency list, indexed by cell id.</param>
    /// <param name="biomeOf">Biome of a cell (land or water access).</param>
    /// <param name="craterOf">Crater overlay of a cell (penalty applies on entry).</param>
    /// <param name="distanceKm">Surface distance for any pair, including the heuristic to goal.</param>
    /// <param name="elevationM">Height in metres. Missing or non-finite samples give a flat leg.</param>
    public static RoutePlan? Plan(
        int start,
        int goal,
        IReadOnlyList<int[]> neighbours,
        Func<int, Biome> biomeOf,
        Func<int, CraterKind> craterOf,
        Func<int, int, double> distanceKm,
        double baseSpeedKmh,
        TerrainMode mode = TerrainMode.Land,
        Func<int, double>? elevationM = null)
    {
        ArgumentNullException.ThrowIfNull(neighbours);
        ArgumentNullException.ThrowIfNull(biomeOf);
        ArgumentNullException.ThrowIfNull(craterOf);
        ArgumentNullException.ThrowIfNull(distanceKm);

        if (!double.IsFinite(baseSpeedKmh) || baseSpeedKmh <= 0)
            throw new ArgumentOutOfRangeException(nameof(baseSpeedKmh), "Base speed must be positive.");

        var count = neighbours.Count;
        if ((uint)start >= (uint)count)
            throw new ArgumentOutOfRangeException(nameof(start), start, $"Grid has {count} cells.");
        if ((uint)goal >= (uint)count)
            throw new ArgumentOutOfRangeException(nameof(goal), goal, $"Grid has {count} cells.");

        if (!MovementModel.CanEnter(biomeOf(start), mode)
            || !MovementModel.CanEnter(biomeOf(goal), mode))
            return null;

        if (start == goal)
            return new RoutePlan(Array.Empty<RouteLeg>(), 0.0, 0.0);

        // An admissible heuristic: no edge is faster than this mode's best multiplier.
        var bestMultiplier = MovementModel.MaxSpeedMultiplier(mode);

        var best = new double[count];
        var incoming = new RouteLeg[count];
        var closed = new bool[count];
        Array.Fill(best, double.PositiveInfinity);

        var open = new PriorityQueue<int, double>();
        best[start] = 0.0;
        open.Enqueue(start, Heuristic(start));

        while (open.TryDequeue(out var current, out _))
        {
            if (closed[current])
                continue;

            if (current == goal)
                return Reconstruct(incoming, start, goal);

            closed[current] = true;
            var currentBiome = biomeOf(current);

            foreach (var next in neighbours[current])
            {
                if (closed[next])
                    continue;

                var nextBiome = biomeOf(next);
                if (!MovementModel.CanEnter(nextBiome, mode))
                    continue;

                var km = distanceKm(current, next);
                var multiplier = MovementModel.SpeedMultiplierFromGrade(currentBiome, nextBiome,
                    elevationM?.Invoke(current) ?? 0, elevationM?.Invoke(next) ?? 0, km, craterOf(next), mode);
                if (multiplier <= 0.0)
                    continue;

                var hours = MovementModel.TravelTimeHours(km, baseSpeedKmh, multiplier);
                var tentative = best[current] + hours;

                if (tentative >= best[next])
                    continue;

                best[next] = tentative;
                incoming[next] = new RouteLeg(current, next, km, multiplier, hours);
                open.Enqueue(next, tentative + Heuristic(next));
            }
        }

        return null;

        double Heuristic(int cell)
            => cell == goal ? 0 : distanceKm(cell, goal) / (baseSpeedKmh * bestMultiplier);
    }

    private static RoutePlan Reconstruct(RouteLeg[] incoming, int start, int goal)
    {
        // Keep the exact directed costs that won the search.
        var legs = new List<RouteLeg>();
        for (var cell = goal; cell != start; cell = incoming[cell].From)
            legs.Add(incoming[cell]);

        legs.Reverse();
        return new RoutePlan(legs, legs.Sum(leg => leg.DistanceKm), legs.Sum(leg => leg.Hours));
    }
}

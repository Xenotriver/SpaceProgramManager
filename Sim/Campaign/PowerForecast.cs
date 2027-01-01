using Sim.Buildings;

namespace Sim.Campaign;

public sealed record PriorityForecast(int Priority, double DemandKw, double? FirstShortageHour);
public sealed record PowerForecast(double StartHour, double EndHour, bool SolarReturns,
    double RequestedKwh, double UnservedKwh, double InitialKwh, double FinalKwh,
    IReadOnlyList<PriorityForecast> Priorities);

public sealed partial class CampaignState
{
    // Project the current load mix until sunlight returns, or for one local
    // solar day if it never does. Run the normal allocator on private copies.
    public PowerForecast? ForecastPower(ulong site)
    {
        if (Meta.Economy is not { Depot.Hex: not 0 } body || site == 0) return null;
        var (grid, sites) = CopyCircuit(body.Grid, site);
        ConfigureReserves(grid);
        var loads = new List<(Guid Id, ulong Hex, int Priority, double Kw)>();
        var panels = new List<(ulong Region, ulong Hex, BuildingInstance Panel, BuildingDef Def)>();
        var steady = new Dictionary<ulong, double>();
        var demand = new double[5];
        foreach (var (region, hex, b, def, enabled) in PowerAssets())
        {
            if (!enabled || !sites.Contains(hex)) continue;
            if (def.PowerKw > 0)
            {
                var priority = body.Grid.Priorities.GetValueOrDefault(b.Id, DefaultPowerPriority(b, def));
                loads.Add((b.Id, hex, priority, def.PowerKw));
                demand[priority] += def.PowerKw;
            }
            else if (def.PowerKw < 0 && def.Id.StartsWith("solar_array_", StringComparison.Ordinal))
                panels.Add((region, hex, b, def));
            else steady[hex] = steady.GetValueOrDefault(hex) - def.PowerKw * b.Capacity;
        }
        var ordered = loads.OrderBy(l => l.Priority)
            .ThenBy(l => body.Orders.GetValueOrDefault(l.Id)?.Priority ?? 2).ThenBy(l => l.Id).ToArray();
        var generation = new Dictionary<ulong, double>();
        bool Generate(double hour)
        {
            generation.Clear();
            foreach (var (hex, kw) in steady) generation[hex] = kw;
            bool sun = false;
            foreach (var (region, hex, panel, def) in panels)
            {
                var kw = PanelOutput(panel, def, EnvironmentAt(region, hour), hour).OutputKw;
                generation[hex] = generation.GetValueOrDefault(hex) + kw;
                sun |= kw > 0;
            }
            return sun;
        }

        double Stored() => grid.Batteries.Values.Sum(b => b.EnergyKwh);
        var initial = Stored();
        var start = Meta.GameTimeHours;
        var end = start;
        var shortages = new double?[5];
        double unserved = 0;
        var dark = !Generate(start);
        bool sunrise = false;
        int steps = (int)Math.Ceiling(SolarCycle.Day / MaxTickHours);
        for (int step = 1; step <= steps; step++)
        {
            end = start + step * MaxTickHours;
            var sun = Generate(end);
            grid.Begin(MaxTickHours, generation);
            foreach (var load in ordered)
                if (!grid.Supply(load.Hex, load.Kw, load.Priority))
                {
                    shortages[load.Priority] ??= end;
                    unserved += load.Kw * MaxTickHours;
                }
            grid.Finish();
            foreach (var line in grid.Links) line.Advance(MaxTickHours);
            if (dark && sun)
            {
                sunrise = true;
                break;
            }
            dark = !sun;
        }
        return new(start, end, sunrise, demand.Sum() * (end - start), unserved, initial, Stored(),
            demand.Select((kw, i) => new PriorityForecast(i, kw, shortages[i])).ToArray());
    }

    private (PowerGrid Grid, HashSet<ulong> Sites) CopyCircuit(PowerGrid original, ulong site)
    {
        // Include committed work, but never let a derived cable bypass a
        // switched-off or failed manual connection between the same sites.
        var candidates = new List<PowerLink>();
        foreach (var route in PowerRoutes(original))
        {
            var line = route.Link;
            if (route.Automatic ? route.Online : !line.Offline && (line.Fault == LineFault.None || line.Work == LineWork.Repair))
                candidates.Add(line with { FlowKw = 0, Offline = false });
        }

        var neighbors = new Dictionary<ulong, List<ulong>>();
        void Join(ulong from, ulong to)
        {
            if (!neighbors.TryGetValue(from, out var sites)) neighbors[from] = sites = [];
            sites.Add(to);
        }
        foreach (var link in candidates)
        {
            Join(link.A, link.B);
            Join(link.B, link.A);
        }
        var circuit = new HashSet<ulong> { site };
        var queue = new Queue<ulong>();
        queue.Enqueue(site);
        var copy = new PowerGrid();
        while (queue.TryDequeue(out var hex))
        {
            if (original.Batteries.TryGetValue(hex, out var cell))
                copy.Batteries[hex] = CopyBattery(cell);
            if (neighbors.TryGetValue(hex, out var others))
                foreach (var other in others)
                    if (circuit.Add(other)) queue.Enqueue(other);
        }
        copy.Links.AddRange(candidates.Where(l => circuit.Contains(l.A)));
        return (copy, circuit);
    }
}

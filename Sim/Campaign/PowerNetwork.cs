using Sim.Buildings;

namespace Sim.Campaign;

public sealed record PowerInstallation(Guid Id, string Name, double RatedKw, double OutputKw,
    int Priority, bool Enabled, string Status)
{
    public double DemandKw => Enabled ? Math.Max(0, RatedKw) : 0;
    public bool Supplied { get; internal set; }
    public bool HeldForReserve { get; internal set; }
}

public sealed class PowerSite(ulong hex, Battery? battery)
{
    public ulong Hex { get; } = hex;
    public Battery? Battery { get; } = battery;
    public ulong Circuit { get; internal set; }
    public bool Isolated { get; internal set; }
    public List<PowerInstallation> Installations { get; } = [];
    public double GenerationKw => Installations.Sum(b => b.OutputKw);
    public double DemandKw => Installations.Sum(b => b.DemandKw);
    public double ServedKw => Installations.Where(b => b.Supplied).Sum(b => b.DemandKw);
}

public sealed class PowerRoute(PowerLink link, bool automatic, bool online)
{
    public PowerLink Link { get; } = link;
    public bool Automatic { get; } = automatic;
    public bool Online { get; } = online;
    public double ForwardKw { get; internal set; }
    public double ReverseKw { get; internal set; }
    public double FlowKw => ForwardKw + ReverseKw;
    public double LossKw => FlowKw * Link.Loss;
    public List<PowerInstallation> Served { get; } = [];
    public List<PowerInstallation> Blocked { get; } = [];
    public bool Overloaded => Blocked.Count > 0;
}

public sealed record PowerNetwork(IReadOnlyDictionary<ulong, PowerSite> Sites, IReadOnlyList<PowerRoute> Routes)
{
    public double GenerationKw => Sites.Values.Sum(s => s.GenerationKw);
    public double DemandKw => Sites.Values.Sum(s => s.DemandKw);
    public double ServedKw => Sites.Values.Sum(s => s.ServedKw);
    public double LossKw => Routes.Sum(r => r.LossKw);
}

// Only the read-only preview requests tracing. No per-consumer history is
// allocated or persisted during ordinary campaign ticks.
internal sealed class PowerTrace
{
    internal Dictionary<PowerLink, PowerRoute> Routes { get; } = new(ReferenceEqualityComparer.Instance);
    internal PowerInstallation Consumer { get; set; } = null!;

    internal void Transfer(PowerLink edge, bool forward, double kw)
    {
        var route = Routes[edge];
        if (forward) route.ForwardKw += kw;
        else route.ReverseKw += kw;
        route.Served.Add(Consumer);
    }

    internal void Rejected(ulong target, Dictionary<ulong, (ulong Next, PowerLink Link)> parent,
        Dictionary<PowerLink, double> attempted)
    {
        // The allocator rolls back a rejected load. Include lines that would
        // saturate on this attempt as well as a full edge across the BFS cut.
        bool Reached(ulong h) => h == target || parent.ContainsKey(h);
        foreach (var (edge, route) in Routes)
        {
            if (!edge.Online) continue;
            var draw = attempted.GetValueOrDefault(edge);
            if (edge.FlowKw + draw >= edge.MaxKw - 1e-9 &&
                (draw > 0 || Reached(edge.A) != Reached(edge.B))) route.Blocked.Add(Consumer);
        }
    }
}

public sealed partial class CampaignState
{
    private IEnumerable<(ulong Region, ulong Hex, BuildingInstance Building, BuildingDef Def, bool Enabled)> PowerAssets()
    {
        foreach (var region in _developed)
        foreach (var b in Buildings(region))
        {
            if (!_registry.TryGet(b.DefId, out var def) || def == null) continue;
            def = b.Span?.Scale(def) ?? def;
            if (def.PowerKw == 0) continue;
            var enabled = !b.Paused && b.Capacity > 0 && b.Status is BuildingStatus.Operational or BuildingStatus.Idle
                && b.StatusReason != "maintenance unpaid" && (b.DefId != EngineFactoryState.BuildingId || HasEngineOrders(b));
            if (enabled && Recipe.IsPlant(def.Id))
                enabled = Meta.Economy?.Orders.GetValueOrDefault(b.Id) is { } job
                    && job.Stage is not (ProductionStage.Completed or ProductionStage.Cancelled)
                    && (job.Stage is ProductionStage.InProgress or ProductionStage.AwaitingPutaway
                        || BatchBlock(b, Recipe.Catalogue[job.RecipeIndex]) == null);
            if (enabled && def.Id == BuildingCatalogue.Co2Collector)
                enabled = CollectAtmosphere(b, def, MaxTickHours, preview: true) == null;
            yield return (region, (ulong)b.ParentHex, b, def, enabled);
        }
    }

    private IEnumerable<PowerRoute> PowerRoutes(PowerGrid original)
    {
        var manual = new HashSet<(ulong, ulong)>();
        foreach (var line in original.Links)
        {
            manual.Add((Math.Min(line.A, line.B), Math.Max(line.A, line.B)));
            yield return new(line, false, line.Online);
        }
        foreach (var module in Connections)
            if (!manual.Contains((Math.Min(module.A, module.B), Math.Max(module.A, module.B))))
                yield return new(module.Cable, true, module.Active);
    }

    private static Battery CopyBattery(Battery cell) => new()
    {
        CapacityKwh = cell.CapacityKwh, EnergyKwh = cell.EnergyKwh, MaxKw = cell.MaxKw,
        Efficiency = cell.Efficiency, RestrictedFrom = cell.RestrictedFrom
    };

    // Dispatch a quarter hour at the current sun angle without touching live
    // charge, flow counters, work, history or the simulation clock.
    public PowerNetwork InspectPower() => InspectPower(null, 2);

    private PowerNetwork InspectPower(Guid? proposedPlant, int priority)
    {
        var sites = new Dictionary<ulong, PowerSite>();
        if (Meta.Economy is not { Depot.Hex: not 0 } body) return new(sites, []);
        var original = body.Grid;
        PowerSite Site(ulong hex)
        {
            if (!sites.TryGetValue(hex, out var site))
                sites[hex] = site = new(hex, original.Batteries.GetValueOrDefault(hex));
            return site;
        }
        Site(body.Depot.Hex);
        foreach (var hex in body.Outposts.Keys) Site(hex);
        var trace = new PowerTrace();
        var copy = new PowerGrid { Trace = trace };
        foreach (var (hex, cell) in original.Batteries)
        {
            Site(hex);
            copy.Batteries.Add(hex, CopyBattery(cell));
        }
        var routes = PowerRoutes(original).ToArray();
        var neighbors = new Dictionary<ulong, List<ulong>>();
        void Join(ulong a, ulong b)
        {
            if (!neighbors.TryGetValue(a, out var others)) neighbors[a] = others = [];
            others.Add(b);
        }
        foreach (var route in routes)
        {
            var line = route.Link;
            Site(line.A);
            Site(line.B);
            if (!route.Online) continue;
            var edge = line with { FlowKw = 0, Offline = false };
            copy.Links.Add(edge);
            trace.Routes.Add(edge, route);
            Join(line.A, line.B);
            Join(line.B, line.A);
        }
        var loads = new List<(ulong Hex, PowerInstallation Load)>();
        foreach (var (region, hex, b, def, enabled) in PowerAssets())
        {
            var output = enabled && def.PowerKw < 0 ? Generation(b, def, ActiveEnvironment(region)) : 0;
            var installation = new PowerInstallation(b.Id, def.DisplayName, def.PowerKw, output,
                original.Priorities.GetValueOrDefault(b.Id, DefaultPowerPriority(b, def)), enabled || b.Id == proposedPlant,
                b.Paused ? "paused" : b.StatusReason.Length > 0 ? b.StatusReason : b.Operation.ToString());
            Site(hex).Installations.Add(installation);
            if (installation.DemandKw > 0) loads.Add((hex, installation));
        }
        var queue = new Queue<PowerSite>();
        foreach (var root in sites.Values.OrderByDescending(s => s.Hex == body.Depot.Hex).ThenBy(s => s.Hex))
        {
            if (root.Circuit != 0) continue;
            root.Circuit = root.Hex;
            queue.Enqueue(root);
            while (queue.TryDequeue(out var site))
            {
                site.Isolated = root.Hex != body.Depot.Hex;
                if (!neighbors.TryGetValue(site.Hex, out var others)) continue;
                foreach (var other in others)
                {
                    if (sites[other].Circuit != 0) continue;
                    sites[other].Circuit = root.Hex;
                    queue.Enqueue(sites[other]);
                }
            }
        }
        ConfigureReserves(copy);
        copy.Begin(MaxTickHours, sites.ToDictionary(p => p.Key, p => p.Value.GenerationKw));
        foreach (var (hex, load) in loads.OrderBy(l => l.Load.Priority)
            .ThenBy(l => l.Load.Id == proposedPlant ? priority : body.Orders.GetValueOrDefault(l.Load.Id)?.Priority ?? 2).ThenBy(l => l.Load.Id))
        {
            trace.Consumer = load;
            load.Supplied = copy.Supply(hex, load.DemandKw, load.Priority);
            load.HeldForReserve = !load.Supplied && copy.ReserveLimited;
        }
        return new(sites, routes);
    }
}

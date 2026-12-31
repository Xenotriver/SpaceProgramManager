using H3;
using Sim.Hex;

namespace Sim.Campaign;

public sealed class Battery
{
    public double CapacityKwh { get; init; }
    public double MaxKw { get; init; }
    public double EnergyKwh { get; set; }
    [System.Text.Json.Serialization.JsonInclude] public int? RestrictedFrom { get; internal set; }
    public double Efficiency { get; init; } = .95;
}

public sealed partial class PowerGrid
{
    public Dictionary<ulong, Battery> Batteries { get; init; } = [];
    public List<PowerLink> Links { get; init; } = [];
    public Dictionary<Guid, int> Priorities { get; init; } = [];
    private readonly Dictionary<ulong, List<PowerLink>> _adjacent = [];
    private readonly Dictionary<ulong, double> _available = [];
    private readonly Dictionary<ulong, double> _discharged = [];
    internal PowerTrace? Trace { get; init; }
    private double _hours;
    private bool _hasGeneration;
    private IReadOnlyList<ModuleConnection>? _connectors;

    public bool Connect(ulong a, ulong b, double kw = 50, double loss = .04)
    {
        if (a == b || !double.IsFinite(kw) || kw <= 0 || !double.IsFinite(loss) || loss is < 0 or >= 1
            || !HexGrid.Neighbors(new H3Index(a)).Any(n => (ulong)n == b)
            || Links.Any(l => l.A == a && l.B == b || l.B == a && l.A == b)) return false;
        Links.Add(new(a, b, kw, loss));
        _adjacent.Clear();
        return true;
    }

    public void Begin(double hours, IReadOnlyDictionary<ulong, double> generation,
        IReadOnlyList<ModuleConnection>? connectors = null, double? startHour = null)
    {
        if (hours <= 0 || !double.IsFinite(hours)) throw new ArgumentOutOfRangeException(nameof(hours));
        _hours = hours;
        _rejectedTiers.Clear();
        foreach (var hex in Reserves.Keys) SettleReserve(hex, Batteries[hex], startHour);
        _discharged.Clear();
        _available.Clear();
        _hasGeneration = false;
        _generatedKw = _requestedKw = _servedKw = 0;
        foreach (var (hex, kw) in generation)
        {
            _available.Add(hex, kw);
            _generatedKw += kw;
            _hasGeneration |= kw > 0;
        }
        bool rebuild = _adjacent.Count == 0 || !ReferenceEquals(_connectors, connectors);
        if (rebuild)
        {
            _connectors = connectors;
            _adjacent.Clear();
        }
        foreach (var link in Links)
        {
            link.FlowKw = 0;
            if (rebuild) AddEdge(link);
        }
        // Keep derived cables outside the persisted manual links. A manual switch wins.
        if (connectors == null) return;
        foreach (var c in connectors)
        {
            c.Cable.FlowKw = 0;
            c.Cable.Offline = !c.Active;
            if (rebuild && !Links.Any(l => l.A == c.A && l.B == c.B || l.A == c.B && l.B == c.A))
                AddEdge(c.Cable);
        }

        void AddEdge(PowerLink link)
        {
            foreach (var h in new[] { link.A, link.B })
            {
                if (!_adjacent.TryGetValue(h, out var edges)) _adjacent[h] = edges = [];
                edges.Add(link);
            }
        }
    }

    // Search outwards from the consumer. Commit only when the entire load can be served.
    public bool Supply(ulong target, double kw, int priority = 0)
    {
        ReserveLimited = false;
        _limitedSources.Clear();
        if (!double.IsFinite(kw) || kw < 0 || _hours <= 0) return false;
        _requestedKw += kw;
        if (!TrySupply(target, kw, priority))
        {
            foreach (var hex in _limitedSources)
                _rejectedTiers[hex] = Math.Min(priority, _rejectedTiers.GetValueOrDefault(hex, 4));
            return false;
        }
        _servedKw += kw;
        return true;
    }

    private bool TrySupply(ulong target, double kw, int priority)
    {
        var localGeneration = GenerationFor(target, priority);
        if (localGeneration >= kw)
        {
            if (kw > 0) _available[target] -= kw;
            return true;
        }
        // With no generation, the local cell is first in BFS order even on a
        // connected grid. Only traverse it if we need another source.
        bool isolated = !_adjacent.ContainsKey(target);
        if (isolated || !_hasGeneration)
        {
            var deficit = kw - localGeneration;
            if (Batteries.TryGetValue(target, out var local)
                && deficit <= DischargeFor(target, local, priority))
            {
                _available[target] = _available.GetValueOrDefault(target) - localGeneration;
                local.EnergyKwh = Math.Max(0, local.EnergyKwh - deficit * _hours / local.Efficiency);
                _discharged[target] = _discharged.GetValueOrDefault(target) + deficit;
                return true;
            }
            if (isolated) return false;
        }
        var parent = new Dictionary<ulong, (ulong Next, PowerLink Link)>();
        var nodes = new List<ulong> { target };
        for (int i = 0; i < nodes.Count; i++)
        {
            var h = nodes[i];
            if (!_adjacent.TryGetValue(h, out var edges)) continue;
            foreach (var edge in edges)
            {
                var other = h == edge.A ? edge.B : edge.A;
                if (edge.Online && edge.FlowKw < edge.MaxKw && other != target && parent.TryAdd(other, (h, edge)))
                    nodes.Add(other);
            }
        }
        var flows = new Dictionary<PowerLink, double>();
        var draws = new List<(ulong Hex, double Amount, bool Battery)>();
        foreach (bool battery in new[] { false, true })
        foreach (var source in nodes)
        {
            double amount;
            if (battery)
            {
                if (!Batteries.TryGetValue(source, out var cell)) continue;
                amount = DischargeFor(source, cell, priority);
            }
            else amount = GenerationFor(source, priority);
            if (amount <= 0) continue;
            double efficiency = 1;
            for (var h = source; h != target; h = parent[h].Next)
            {
                var link = parent[h].Link;
                amount = Math.Min(amount, (link.MaxKw - link.FlowKw - flows.GetValueOrDefault(link)) / efficiency);
                efficiency *= 1 - link.Loss;
            }
            if (amount <= 0) continue;
            amount = Math.Min(amount, kw / efficiency);
            draws.Add((source, amount, battery));
            kw -= amount * efficiency;
            for (var h = source; h != target; h = parent[h].Next)
            {
                var link = parent[h].Link;
                flows[link] = flows.GetValueOrDefault(link) + amount;
                amount *= 1 - link.Loss;
            }
            if (kw > 1e-9) continue;
            foreach (var (edge, flow) in flows)
            {
                Trace?.Transfer(edge, parent.TryGetValue(edge.A, out var hop) && ReferenceEquals(hop.Link, edge), flow);
                edge.FlowKw += flow;
            }
            foreach (var draw in draws)
            {
                if (!draw.Battery) _available[draw.Hex] -= draw.Amount;
                else
                {
                    var cell = Batteries[draw.Hex];
                    cell.EnergyKwh = Math.Max(0, cell.EnergyKwh - draw.Amount * _hours / cell.Efficiency);
                    _discharged[draw.Hex] = _discharged.GetValueOrDefault(draw.Hex) + draw.Amount;
                }
            }
            return true;
        }
        Trace?.Rejected(target, parent, flows);
        return false;
    }

    public void Finish(double? endHour = null)
    {
        double stored = 0, losses = 0;
        foreach (var (hex, cell) in Batteries)
        {
            if (_discharged.TryGetValue(hex, out var output))
                losses += output * _hours * (1 / cell.Efficiency - 1);
            else
            {
                var kw = Math.Min(cell.MaxKw, _available.GetValueOrDefault(hex));
                var before = cell.EnergyKwh;
                cell.EnergyKwh = Math.Min(cell.CapacityKwh, before + kw * _hours * cell.Efficiency);
                losses += (cell.EnergyKwh - before) * (1 / cell.Efficiency - 1);
            }
            SettleReserve(hex, cell, endHour);
            stored += cell.EnergyKwh;
        }
        if (endHour is { } end && _hours > 0) RecordPower(end, stored, losses);
        _hours = 0;
    }
}

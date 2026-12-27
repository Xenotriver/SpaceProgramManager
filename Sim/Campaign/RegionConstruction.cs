using H3;
using Sim.Buildings;
using Sim.Hex;
using Sim.Site;
using Sim.World;

namespace Sim.Campaign;

/// <summary>Socket index clockwise from north and rotation about the model Y axis in radians.</summary>
public readonly record struct ModuleSocket(int Index, double Yaw);

public sealed record ModuleConnection(BuildingInstance From, BuildingInstance To, ModuleSocket Start, ModuleSocket End)
{
    public ulong A => (ulong)From.ParentHex;
    public ulong B => (ulong)To.ParentHex;
    internal PowerLink Cable { get; } = new((ulong)From.ParentHex, (ulong)To.ParentHex, 50, .04);
    public double FlowKw => Active ? Cable.FlowKw : 0;
    public bool Active => Ready(From) && Ready(To);
    private static bool Ready(BuildingInstance b) => !b.Paused && b.Capacity > 0
        && b.Status is BuildingStatus.Operational or BuildingStatus.Idle or BuildingStatus.Damaged;
}

public sealed partial class CampaignState
{
    // Region placement uses an ordinary site centre, so old saves and Site View share occupancy.
    public PlacementResult RegionPlacement(BuildingDef def, RegionTile tile, int ordinal, bool preview = false)
    {
        if ((uint)ordinal >= (uint)tile.HexCount) return PlacementResult.Fail("Select a hex");
        if (EarthBuildings.IsBridge(def.Id)) return PlacementResult.Fail("Select both banks in Site View");
        var cell = tile.Cells[ordinal];
        if ((_regions.TryGetValue(tile.Entry.Index, out var region) && region.BuildingsAt(cell).Count != 0)
            || Bridges.Any(b => b.Span!.End.Hex == (ulong)cell))
            return PlacementResult.Fail("Occupied site · leave build mode to inspect");
        return Place(def, tile, ordinal, LocalGrid.Center, null, regional: true, preview: preview);
    }

    private List<ModuleConnection>? _connections;
    private readonly Dictionary<ulong, List<ModuleConnection>> _byModule = [];
    public IReadOnlyList<ModuleConnection> Connections => _connections ??= FindConnections();

    private List<ModuleConnection> FindConnections()
    {
        var modules = _developed.SelectMany(Buildings)
            .Where(b => b.Span == null && b.LocalCenter == LocalGrid.Center)
            .ToDictionary(b => (ulong)b.ParentHex);
        var links = new List<ModuleConnection>();
        _byModule.Clear();
        var sockets = modules.ToDictionary(p => p.Key, p => Sockets(p.Value.ParentHex));
        foreach (var (a, from) in modules.OrderBy(p => p.Key))
        foreach (var (b, start) in sockets[a].OrderBy(p => p.Key))
        {
            if (a >= b || !modules.TryGetValue(b, out var to)) continue;
            var end = sockets[b][a];
            // Keep the south berth open for barges.
            if (from.DefId == "barge_port" && start.Index == 3 || to.DefId == "barge_port" && end.Index == 3) continue;
            var link = new ModuleConnection(from, to, start, end);
            links.Add(link);
            if (!_byModule.TryGetValue(a, out var left)) _byModule[a] = left = [];
            if (!_byModule.TryGetValue(b, out var right)) _byModule[b] = right = [];
            left.Add(link);
            right.Add(link);
        }
        return links;
    }

    // H3 has no fixed north axis. Rank the whole ring to keep sockets unique on distorted cells.
    private static Dictionary<ulong, ModuleSocket> Sockets(H3Index cell)
    {
        const double rad = Math.PI / 180;
        var (lat, lon) = HexGrid.ToLatLon(cell);
        double Bearing(H3Index other)
        {
            var (lat2, lon2) = HexGrid.ToLatLon(other);
            double delta = (lon2 - lon) * rad;
            return Math.Atan2(Math.Sin(delta) * Math.Cos(lat2 * rad),
                Math.Cos(lat * rad) * Math.Sin(lat2 * rad) - Math.Sin(lat * rad) * Math.Cos(lat2 * rad) * Math.Cos(delta));
        }
        var ring = HexGrid.Neighbors(cell).Select(h => (Hex: (ulong)h, Angle: Bearing(h))).ToArray();
        double north = ring.MinBy(p => Math.Abs(p.Angle)).Angle;
        return ring.OrderBy(p => (p.Angle - north + Math.Tau) % Math.Tau)
            .Select((p, i) => (p.Hex, Socket: new ModuleSocket((int)Math.Round(i * 6.0 / ring.Length), -north)))
            .ToDictionary(p => p.Hex, p => p.Socket);
    }

    // Only production can traverse a chain. Construction draws from at most one ring.
    public IEnumerable<Inventory> ProductionStores(ulong hex)
    {
        if (Meta.Economy is not { } body) yield break;
        foreach (var store in body.Local(hex)) yield return store;
        if (Connections.Count == 0) yield break;
        var seen = new HashSet<ulong> { hex };
        var queue = new Queue<ulong>();
        queue.Enqueue(hex);
        while (queue.TryDequeue(out var current))
        {
            if (!_byModule.TryGetValue(current, out var adjacent)) continue;
            foreach (var link in adjacent)
            {
                if (!link.Active) continue;
                ulong next = link.A == current ? link.B : link.A;
                if (!seen.Add(next)) continue;
                queue.Enqueue(next);
                foreach (var store in body.Local(next)) yield return store;
            }
        }
    }

    private static IEnumerable<Inventory> ConstructionStores(AgencyBodyState body, ulong hex)
    {
        if (body.Depot.Hex == 0) return [body.Depot];
        return body.Local(hex).Concat(HexGrid.Neighbors(new H3Index(hex))
            .Select(h => (ulong)h).Order().SelectMany(body.Local));
    }
}

using H3;
using NetTopologySuite.Geometries;
using Sim.Biomes;
using Sim.Buildings;
using Sim.Hex;
using Sim.Movement;
using Sim.Site;
using Sim.World;

namespace Sim.Campaign;

public readonly record struct Bank(ulong Hex, LocalCell Cell);
public sealed record BridgeSpan(Bank End, SurfaceNode A, SurfaceNode B, SurfaceNode[] Channel, int Level)
{
    public BuildingDef Scale(BuildingDef def)
    {
        double factor = Level switch { 1 => 1, 2 => 1.5, 3 => 2, 4 => 3, 5 => 5,
            _ => throw new InvalidDataException("Invalid bridge class") };
        return def with { Cost = def.Cost.ToDictionary(p => p.Key, p => p.Value * factor),
            BuildTimeHours = def.BuildTimeHours * factor };
    }
}

public sealed partial class CampaignState
{
    private IEnumerable<BuildingInstance> Bridges => _regions.Values.SelectMany(r => r.Buildings)
        .Where(b => b.Span != null);

    private (RegionTile Tile, int Ordinal) Locate(H3Index cell)
    {
        var tile = _world.GetRegion((ulong)HexGrid.Region(cell, _world.RegionResolution));
        for (int i = 0; i < tile.HexCount; i++)
            if ((ulong)tile.Cells[i] == (ulong)cell) return (tile, i);
        throw new InvalidDataException("Unknown bank");
    }

    private bool LakeShore(H3Index cell, LocalCell local)
    {
        if (LocalGrid.Distance(default, local) != LocalGrid.DiskRadius) return false;
        var center = RiverNetwork.Footprint(cell, local).Centroid;
        var nearest = HexGrid.Neighbors(cell).MinBy(h => RiverNetwork.Boundary(h).Distance(center))!;
        var (tile, i) = Locate(nearest);
        return tile.Biome(i, _world.Biomes).WaterKind == WaterKind.Lake;
    }

    public BridgeSpan? SpanBetween(Bank start, Bank end)
    {
        var a = new H3Index(start.Hex);
        var b = new H3Index(end.Hex);
        if (Rivers == null || !LocalGrid.IsInside(start.Cell) || !LocalGrid.IsInside(end.Cell)
            || !a.IsValidCell || !b.IsValidCell || a.Resolution != _world.FineResolution
            || b.Resolution != a.Resolution || (start.Hex != end.Hex && !HexGrid.Neighbors(a).Any(h => (ulong)h == end.Hex)))
            return null;
        Ground GroundAt(H3Index h, LocalCell cell)
        {
            var (tile, i) = Locate(h);
            return Rivers.At(h, tile.Biome(i, _world.Biomes), cell);
        }
        var from = GroundAt(a, start.Cell);
        var to = GroundAt(b, end.Cell);
        if (from.Land < 0 || to.Land < 0 || (start.Hex == end.Hex && from.Land == to.Land)) return null;
        Coordinate Anchor(H3Index cell, LocalCell local, Ground ground)
        {
            var site = RiverNetwork.Footprint(cell, local);
            return ground.Dry ? site.Centroid.Coordinate
                : Rivers.Get(cell)![ground.Land].Shape.Intersection(site).InteriorPoint.Coordinate;
        }
        var line = new LineString([Anchor(a, start.Cell, from), Anchor(b, end.Cell, to)]);
        var channel = new List<SurfaceNode>();
        int level = 0;
        var bankLine = RiverNetwork.Boundary(a);
        Geometry bounds = start.Hex == end.Hex ? bankLine : bankLine.Union(RiverNetwork.Boundary(b));
        if (!bounds.Buffer(1e-8).Covers(line)) return null;
        var intervals = new List<(double Start, double End)>();
        foreach (var id in new[] {start.Hex, end.Hex}.Distinct())
        {
            if (Rivers.Get(id) is not {} parts) continue;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!parts[i].Wet) continue;
                var hit = parts[i].Shape.Intersection(line);
                if (hit.Length <= 1e-8) continue;
                for (int j = 0; j < hit.NumGeometries; j++)
                {
                    var distances = hit.GetGeometryN(j).Coordinates.Select(p => p.Distance(line.Coordinate)).ToArray();
                    intervals.Add((distances.Min(), distances.Max()));
                }
                channel.Add(new(id, i));
                level = Math.Max(level, parts[i].Level);
            }
        }
        if (level == 0) return null;
        double? last = null;
        foreach (var interval in intervals.OrderBy(v => v.Start))
        {
            if (interval.Start > last + 1e-8) return null;
            last = interval.End;
        }
        return new(end, new(start.Hex, from.Land), new(end.Hex, to.Land), channel.ToArray(), level);
    }

    public string[] AffectedBarges(BridgeSpan span) => Rovers.Where(r => TerrainModeFor(r) == TerrainMode.Waterborne
        && r.Route?.Any(l => span.Channel.Contains(new(l.ToHex, l.ToPart))) == true)
        .Select(r => r.Name).ToArray();

    public PlacementResult TryBridge(BuildingDef def, Bank start, Bank end, bool preview = false)
    {
        if (!EarthBuildings.IsBridge(def.Id) || SpanBetween(start, end) is not {} span)
            return PlacementResult.Fail("Choose sites on opposite banks of a single river");
        var (tile, i) = Locate(new(start.Hex));
        var (other, j) = Locate(new(end.Hex));
        var scaled = span.Scale(def);
        var check = Preview(scaled, other, j, end.Cell);
        if (!check.Success) return check;
        if (Bridges.Any(b => b.Span!.Channel.Intersect(span.Channel).Any()))
            return PlacementResult.Fail("This channel already has a bridge");
        var result = preview ? Preview(scaled, tile, i, start.Cell) : Place(scaled, tile, i, start.Cell, span);
        if (!result.Success) return result;
        var affected = AffectedBarges(span);
        string warning = def.Id == "bridge_low" ? $" · blocks barges ({affected.Length} routes)" : " · 12 m clearance";
        if (def.Id == "bridge_low" && affected.Length > 0) warning += " · " + string.Join(", ", affected);
        return result with { Warnings = [$"Class {span.Level} · {scaled.Cost["credits"]:N0} cr · {scaled.Cost["metals"]} metals · {scaled.BuildTimeHours} h{warning}"] };
    }

    partial void GatherCrossings(List<Crossing> result)
    {
        foreach (var building in Bridges)
        {
            if (building.Status is BuildingStatus.Planned or BuildingStatus.UnderConstruction) continue;
            var span = building.Span!;
            bool collapsed = building.Status == BuildingStatus.Destroyed || building.Health <= 0;
            result.Add(new(span.A, span.B, span.Channel, collapsed ? 0 : building.DefId == "bridge_low" ? 1 : 12,
                !collapsed && !building.HasDamage && !building.Paused && building.Status == BuildingStatus.Operational));
        }
    }

    public void ValidateWaterways()
    {
        var ends = new HashSet<Bank>();
        foreach (var b in _regions.Values.SelectMany(r => r.Buildings))
        {
            if (EarthBuildings.IsBridge(b.DefId) != (b.Span != null)
                || (Rivers == null && EarthBuildings.RequiresRivers(b.DefId)))
                throw new InvalidDataException("Unexpected river installation");
            if (b.Span is not {} saved) continue;
            var span = SpanBetween(new((ulong)b.ParentHex, b.LocalCenter), saved.End);
            if (span == null || span.A != saved.A || span.B != saved.B || span.Level != saved.Level
                || saved.Channel == null || !span.Channel.SequenceEqual(saved.Channel) || !ends.Add(saved.End))
                throw new InvalidDataException("Invalid bridge geometry");
            var (tile, i) = Locate(new(saved.End.Hex));
            if (TryGetAt(tile, i, saved.End.Cell, out _))
                throw new InvalidDataException("Occupied bridge endpoint");
        }
        foreach (var rover in Rovers)
        {
            if (Rivers == null)
            {
                if (rover.Route != null || rover.DefId == RoverCatalogue.Amphibian.Id)
                    throw new InvalidDataException("Unexpected hydrology vehicle");
                continue;
            }
            if (rover.Status != RoverStatus.Enroute) continue;
            if (rover.Route == null || rover.ArrivalGameHour == null || rover.LocationHex == null
                || rover.DestinationHex == null || rover.DestinationRegion == null)
                throw new InvalidDataException("Missing river route");
            var node = new SurfaceNode(rover.LocationHex.Value, rover.LocationPart);
            foreach (var leg in rover.Route)
            {
                if (node != new SurfaceNode(leg.FromHex, leg.FromPart) || !double.IsFinite(leg.Hours)
                    || leg.Hours <= 0 || (uint)leg.ToPart >= (Rivers.Get(leg.ToHex)?.Length ?? 1))
                    throw new InvalidDataException("Invalid route leg");
                node = new(leg.ToHex, leg.ToPart);
            }
            if (node != new SurfaceNode(rover.DestinationHex.Value, rover.DestinationPart))
                throw new InvalidDataException("River route destination mismatch");
        }
    }

    public event Action<string>? RouteChanged;
    private void CheckRoutes()
    {
        if (Rivers == null) return;
        var spans = EnumerateCrossings();
        foreach (var rover in Rovers)
        {
            if (rover.Route is not {} legs || rover.Status != RoverStatus.Enroute) continue;
            var mode = TerrainModeFor(rover);
            double elapsed = legs.Sum(l => l.Hours) - (rover.ArrivalGameHour!.Value - Meta.GameTimeHours);
            int safe = 0;
            for (int i = 0; i < legs.Length; i++)
            {
                var l = legs[i];
                var a = new SurfaceNode(l.FromHex, l.FromPart);
                var b = new SurfaceNode(l.ToHex, l.ToPart);
                bool blocked = mode == TerrainMode.Land
                    ? l.Bridge && !spans.Any(s => s.Open && ((a == s.A && b == s.B) || (a == s.B && b == s.A)))
                    : spans.Any(s => s.Channel.Contains(b) && s.Clearance < (mode == TerrainMode.Waterborne ? 5 : 1));
                if (!blocked)
                {
                    elapsed -= l.Hours;
                    if (elapsed >= 0) safe = i + 1;
                    continue;
                }
                var last = legs[safe];
                rover.LocationRegion = last.FromRegion;
                rover.LocationHex = last.FromHex;
                rover.LocationPart = last.FromPart;
                rover.Status = RoverStatus.Idle;
                rover.Route = null;
                _roverRoutes.Remove(rover.Id);
                var region = rover.DestinationRegion!.Value;
                var hex = rover.DestinationHex!.Value;
                rover.DestinationHex = rover.DestinationRegion = null;
                rover.ArrivalGameHour = rover.DepartureGameHour = null;
                var result = DispatchVehicle(rover.Id, region, hex, rover.DestinationPart);
                RouteChanged?.Invoke($"{rover.Name} · crossing closed · " + (result.Success ? "rerouted" : "stopped"));
                break;
            }
        }
    }
}

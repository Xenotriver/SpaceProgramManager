using H3;
using H3.Extensions;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Union;
using Sim.Biomes;
using Sim.Hex;
using Sim.Site;
using System.Security.Cryptography;
using System.Text.Json;

namespace Sim.World;

public sealed record RiverPart(int Level, Coordinate[] Triangles)
{
    private Geometry? _shape;
    public Geometry Shape => _shape ??= UnaryUnionOp.Union(Triangles.Chunk(3)
        .Select(t => (Geometry)new Polygon(new LinearRing([t[0], t[1], t[2], t[0]]))).ToArray());
    public bool Wet => Level != 0;
    public double AreaSquareMetres => Shape.Area * Math.Pow(111195, 2)
        * Math.Cos(Shape.Centroid.Y * Math.PI / 180);
    public bool Meets(Geometry other) => Shape.IsWithinDistance(other, 1e-8)
        && Shape.Buffer(1e-8, 1).Intersection(other.Boundary).Length > 1e-6;
}

public readonly record struct Ground(int Land, int Water, int Level)
{
    public bool Bank => Land >= 0 && Water >= 0;
    public bool Dry => Water < 0 && Land >= 0;
}

/// <summary>Indexed immutable bake. Only visited cells have resident geometry.</summary>
public sealed class RiverNetwork : IDisposable
{
    private readonly Dictionary<ulong, long> _offsets = new();
    private readonly Dictionary<ulong, RiverPart[]> _cache = new();
    private readonly BinaryReader _reader;
    private readonly double[] _profiles;
    public string Id { get; }
    public double[][][] GlobeLines { get; }
    public double Width(int level) => _profiles[level - 1];
    public double Depth(int level) => _profiles[level + 4];
    public bool Navigable(int level) => level == 6 || (level > 0 && Width(level) >= 30 && Depth(level) >= 1.5);
    public IEnumerable<ulong> Cells => _offsets.Keys;

    internal static RiverNetwork? Open(BodyWorld world)
    {
        var dir = Path.Combine(world.DataDirectory, world.BodyKey);
        var file = Path.Combine(dir, "rivers.json");
        if (world.BodyKey != "earth" || !File.Exists(file)) return null;
        try { return Read(world, dir, file); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            throw new InvalidDataException("Malformed Earth river metadata", ex);
        }
    }

    private static RiverNetwork Read(BodyWorld world, string dir, string file)
    {
        var meta = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file));
        using var tiles = File.OpenRead(Path.Combine(dir, world.Manifest.TilesFile));
        if (meta.GetProperty("format").GetString() != "spm-rivers" || meta.GetProperty("version").GetInt32() != 1
            || meta.GetProperty("generatedUtc").GetString() != world.Manifest.GeneratedUtc
            || meta.GetProperty("tilesSha256").GetString() != Convert.ToHexString(SHA256.HashData(tiles)))
            throw new InvalidDataException("River dataset does not match Earth tiles");
        var stream = File.OpenRead(Path.Combine(dir, "rivers.bin"));
        try { return new RiverNetwork(stream, meta); }
        catch { stream.Dispose(); throw; }
    }

    private RiverNetwork(Stream stream, JsonElement meta)
    {
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        if (hash != meta.GetProperty("riversSha256").GetString())
            throw new InvalidDataException("Damaged river data");
        Id = "1:" + hash;
        GlobeLines = meta.TryGetProperty("globe", out var lines) ? lines.Deserialize<double[][][]>() ?? [] : [];
        if (GlobeLines.Any(line => line == null || line.Any(p => p == null || p.Length != 2 || !p.All(double.IsFinite))))
            throw new InvalidDataException("Invalid river overview");
        stream.Position = 0;
        _reader = new BinaryReader(stream);
        _profiles = Enumerable.Range(0, 10).Select(_ => _reader.ReadDouble()).ToArray();
        while (stream.Position < stream.Length)
        {
            _offsets.Add(_reader.ReadUInt64(), stream.Position);
            var length = _reader.ReadUInt32();
            stream.Position += length;
        }
        if (_offsets.Count == 0 || _offsets.Count != meta.GetProperty("cellCount").GetInt32()
            || stream.Position != stream.Length || _profiles.Any(v => !double.IsFinite(v) || v <= 0))
            throw new InvalidDataException("Invalid river index");
    }

    public RiverPart[]? Get(ulong hex)
    {
        if (!_offsets.TryGetValue(hex, out long offset)) return null;
        lock (_reader)
        {
            if (_cache.TryGetValue(hex, out var found)) return found;
            var stream = _reader.BaseStream;
            stream.Position = offset;
            var end = offset + 4 + _reader.ReadUInt32();
            var parts = new List<RiverPart>();
            while (stream.Position < end)
            {
                int level = _reader.ReadByte();
                var count = _reader.ReadUInt32();
                if (level > 5 || count == 0 || count > (end - stream.Position) / 48)
                    throw new InvalidDataException("Invalid river triangles");
                var points = new Coordinate[count * 3];
                for (int i = 0; i < points.Length; i++)
                    points[i] = new Coordinate(_reader.ReadDouble(), _reader.ReadDouble());
                parts.Add(new(level, points));
            }
            if (_cache.Count >= 8192) _cache.Clear();
            return _cache[hex] = parts.ToArray();
        }
    }

    public static Polygon Boundary(H3Index cell)
    {
        var points = cell.GetCellBoundaryVertices().Select(p => new Coordinate(p.LongitudeDegrees, p.LatitudeDegrees)).ToList();
        points.Add(points[0]);
        return new Polygon(new LinearRing(points.ToArray()));
    }

    public static Polygon Footprint(H3Index cell, LocalCell local)
    {
        var (lat, lon) = HexGrid.ToLatLon(cell);
        double scale = Math.Cos(lat * Math.PI / 180);
        var radius = Boundary(cell).Coordinates.Min(p => Math.Sqrt(Math.Pow((p.X - lon)*scale, 2)
            + Math.Pow(p.Y - lat, 2))) * .13;
        var points = Enumerable.Range(0, 6).Select(i =>
        {
            double angle = (i + .5) * Math.PI / 3;
            return new Coordinate(lon + radius * (Math.Sqrt(3) * (local.Q + local.R * .5) + Math.Cos(angle)) / scale,
                lat - radius * (1.5 * local.R + Math.Sin(angle)));
        }).ToList();
        points.Add(points[0]);
        return new Polygon(new LinearRing(points.ToArray()));
    }

    public Ground At(H3Index cell, Biome biome, LocalCell local)
    {
        if (biome.WaterKind is WaterKind.Ocean or WaterKind.Lake) return new(-1, 0, 6);
        if (Get(cell) is not {} parts) return new(0, -1, 0);
        var shape = Footprint(cell, local);
        int land = -1, water = -1, level = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            if (!parts[i].Shape.Intersects(shape)) continue;
            if (!parts[i].Wet && land < 0) land = i;
            if (parts[i].Level > level) (water, level) = (i, parts[i].Level);
        }
        return new(land, water, level);
    }
    public void Dispose() => _reader.Dispose();
}

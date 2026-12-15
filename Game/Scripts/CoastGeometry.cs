using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using H3;
using Sim.Biomes;
using Sim.World;

/// <summary>Optional presentation geometry. Only load an exact match for this Earth bake.</summary>
public sealed class CoastGeometry
{
    private const string LandHash = "E547D749445EAA0964ABA76738090EC88F5E63C4585122170F98C67A7EA922DC";
    private readonly Dictionary<ulong, (int Offset, int Vertices)> _index = new();
    private readonly byte[] _data;

    private CoastGeometry(byte[] data, int count)
    {
        _data = data;
        var offset = 0;
        while (offset < data.Length)
        {
            if (data.Length - offset < 12)
                throw new InvalidDataException("Truncated coastline header");
            var id = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset));
            var triangles = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + 8));
            offset += 12;
            var cell = new H3Index(id);
            if (!cell.IsValidCell || cell.Resolution != 6 || triangles <= 0 ||
                triangles > (data.Length - offset) / 24 || !_index.TryAdd(id, (offset, triangles * 3)))
                throw new InvalidDataException($"Invalid coastline cell {id}");
            offset += triangles * 24;
        }
        if (_index.Count != count || count == 0)
            throw new InvalidDataException("Coastline cell count mismatch");
    }

    public static CoastGeometry? TryLoad(BodyWorld world)
    {
        if (world.BodyKey != KnownBodies.Earth) return null;
        var dir = Path.Combine(world.DataDirectory, world.BodyKey);
        var metadata = Path.Combine(dir, "coast.json");
        if (!File.Exists(metadata)) return null;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(metadata));
            var root = document.RootElement;
            string? Text(string key) => root.GetProperty(key).GetString();
            int Number(string key) => root.GetProperty(key).GetInt32();
            if (Text("format") != "spm-coast" || Number("version") != 1 ||
                Text("bodyKey") != world.BodyKey || Text("generatedUtc") != world.Manifest.GeneratedUtc ||
                Number("regionCount") != world.Regions.Count || Number("regionResolution") != world.RegionResolution ||
                Number("fineResolution") != world.FineResolution || Text("sourceSha256") != LandHash)
                throw new InvalidDataException("Coastline fingerprint mismatch");
            using var tiles = File.OpenRead(Path.Combine(dir, world.Manifest.TilesFile));
            if (Text("tilesSha256") != Convert.ToHexString(SHA256.HashData(tiles)))
                throw new InvalidDataException("Coastline tile hash mismatch");
            var path = Path.Combine(dir, "coast.bin");
            if (new FileInfo(path).Length > 128 * 1024 * 1024)
                throw new InvalidDataException("Oversized coastline payload");
            var data = File.ReadAllBytes(path);
            if (Text("coastSha256") != Convert.ToHexString(SHA256.HashData(data)))
                throw new InvalidDataException("Coastline checksum mismatch");
            var coast = new CoastGeometry(data, Number("cellCount"));
            GD.Print($"coast: {coast._index.Count} mixed cells · Natural Earth 1:10m");
            return coast;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            GD.PushWarning($"Coast geometry unavailable: {ex.Message}. Using baked cells.");
            return null;
        }
    }

    public Vector2[]? Project(ulong id, WaterKind kind, Func<Vector3, Vector2> project)
    {
        if (kind is WaterKind.Lake or WaterKind.River || !_index.TryGetValue(id, out var patch))
            return null;
        var points = new Vector2[patch.Vertices];
        for (var i = 0; i < points.Length; i++)
        {
            var offset = patch.Offset + i * 8;
            var lon = BinaryPrimitives.ReadSingleLittleEndian(_data.AsSpan(offset)) * (Math.PI / 180);
            var lat = BinaryPrimitives.ReadSingleLittleEndian(_data.AsSpan(offset + 4)) * (Math.PI / 180);
            var cos = Math.Cos(lat);
            points[i] = project(new Vector3((float)(cos * Math.Cos(lon)), (float)Math.Sin(lat),
                (float)(cos * Math.Sin(lon))));
        }
        return points;
    }
}

/// <summary>Clipped land triangles in one map projection. The original hex is the sea underlay.</summary>
public sealed class CoastWindow
{
    private readonly Dictionary<int, Vector2[]> _patches = new();
    public int VertexCount { get; private set; }
    public static readonly Color Sea = BiomePalette.For("earth.ocean");
    public static readonly Color Land = BiomePalette.For("earth.shore");

    public bool Hydrology { get; set; }
    private readonly Dictionary<int, Color[]> _classes = new();
    public static Color ChannelColor(int level) => new(level switch
    {
        1 => "c2e9ff", 2 => "68d9ee", 3 => "15c1b6", 4 => "1684d8", _ => "1749af"
    });
    public bool AddChannel(int ordinal, RiverNetwork? rivers, ulong cell, WaterKind kind,
        Func<Vector3, Vector2> project)
    {
        if (kind is WaterKind.Lake or WaterKind.Ocean || rivers?.Get(cell) is not {} parts) return false;
        var vertices = new List<Vector2>();
        var palette = new List<Color>();
        foreach (var part in parts)
        {
            if (!part.Wet) continue;
            foreach (var p in part.Triangles)
            {
                palette.Add(ChannelColor(part.Level));
                double lon = p.X * Math.PI / 180, lat = p.Y * Math.PI / 180;
                vertices.Add(project(new Vector3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat),
                    (float)(Math.Cos(lat) * Math.Sin(lon)))));
            }
        }
        _classes.Add(ordinal, palette.ToArray());
        return Add(ordinal, vertices.ToArray());
    }

    public bool Add(int ordinal, Vector2[]? points)
    {
        if (points is null) return false;
        _patches.Add(ordinal, points);
        VertexCount += points.Length;
        return true;
    }

    public static bool Show(RegionViewMode mode) =>
        mode is RegionViewMode.Hydrology or RegionViewMode.Terrain or RegionViewMode.Imagery or RegionViewMode.Biome;

    public Color Base(int ordinal, Color fallback) => HasChannel(ordinal)
        ? fallback : _patches.ContainsKey(ordinal) ? Sea : fallback;

    // Use the same triangular surface as the terrain mesh. Projecting every
    // river at sea level leaves gaps wherever adjoining cells have relief.
    public static Vector2 Drape(Vector2 point, Vector2 center, Vector2[] corners,
        float height, float[] heights, float depth)
    {
        var offset = point - center;
        for (int i = 0; i < corners.Length; i++)
        {
            int j = (i + 1) % corners.Length;
            var a = corners[i] - center;
            var b = corners[j] - center;
            float determinant = a.Cross(b);
            float u = offset.Cross(b) / determinant;
            float v = a.Cross(offset) / determinant;
            if (u < -.001f || v < -.001f) continue;
            var z = height + u * (heights[i] - height) + v * (heights[j] - height);
            return IsoProjection.Project(point, z - depth);
        }
        return IsoProjection.Project(point, height);
    }

    public bool HasChannel(int ordinal) => _classes.ContainsKey(ordinal);

    public void Append(int ordinal, Vector2[] vertices, Color[] colors, ref int index,
        Func<Vector2, Vector2>? transform = null)
    {
        if (!_patches.TryGetValue(ordinal, out var points)) return;
        var color = HasChannel(ordinal) ? new Color("268ad1") : Land;
        var palette = Hydrology ? _classes.GetValueOrDefault(ordinal) : null;
        int n = 0;
        foreach (var point in points)
        {
            vertices[index] = transform is null ? point : transform(point);
            colors[index++] = palette == null ? color : palette[n++];
        }
    }
}

using H3;
using Sim.Hex;

namespace Sim.World;

/// <summary>Read-only geography shared by navigation and map views. No campaign state.</summary>
public sealed class GeographyProvider
{
    private readonly BodyWorld _world;

    internal GeographyProvider(BodyWorld world) => _world = world;

    /// <summary>Centre first, then stable H3 rings. A policy may restrict expansion
    /// to connected regions without altering the underlying bake.</summary>
    public IReadOnlyList<ulong> Window(ulong center, int rings, Func<ulong, bool>? include = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rings);
        if (!_world.TryGetRegionEntry(center, out _))
            return Array.Empty<ulong>();

        var result = new List<ulong> { center };
        var seen = new HashSet<ulong> { center };
        var start = 0;
        for (var ring = 0; ring < rings && start < result.Count; ring++)
        {
            var end = result.Count;
            for (; start < end; start++)
            {
                foreach (var neighbor in HexGrid.Neighbors(new H3Index(result[start])))
                {
                    var id = (ulong)neighbor;
                    if (seen.Add(id) && _world.TryGetRegionEntry(id, out _) &&
                        (include is null || include(id)))
                        result.Add(id);
                }
            }
        }
        return result;
    }

    /// <summary>Resolve a fine or finer display cell back to the exact baked record.</summary>
    public (ulong Region, int Ordinal, HexRecord Record) Resolve(H3Index cell)
    {
        if (!cell.IsValidCell || cell.Resolution < _world.FineResolution)
            throw new ArgumentException("Expected a fine or finer H3 cell.", nameof(cell));
        var fine = HexGrid.Region(cell, _world.FineResolution);
        var region = (ulong)HexGrid.Region(fine, _world.RegionResolution);
        var tile = _world.GetRegion(region);
        for (var i = 0; i < tile.HexCount; i++)
            if (tile.Cells[i] == fine)
                return (region, i, tile[i]);
        throw new InvalidDataException($"Missing fine cell {fine} in region {region}");
    }

    /// <summary>Return codes keyed by H3 identity. Finer display tiers reuse the
    /// fine map. The caller owns the map and its cache lifetime.</summary>
    public IReadOnlyDictionary<ulong, byte> Biomes(ulong parent, int resolution)
    {
        if (resolution < _world.RegionResolution || resolution > 15)
            throw new ArgumentOutOfRangeException(nameof(resolution));
        if (!_world.TryGetRegionEntry(parent, out var entry))
            throw new KeyNotFoundException($"Unknown region {parent}");
        if (resolution == _world.RegionResolution)
            return new Dictionary<ulong, byte> { [parent] = entry.DominantBiomeCode };

        var tile = _world.GetRegion(parent);
        var codes = new Dictionary<ulong, byte>();
        if (resolution >= _world.FineResolution)
        {
            for (var i = 0; i < tile.HexCount; i++)
                codes.Add((ulong)tile.Cells[i], tile.BiomeCode(i));
            return codes;
        }

        // Count actual descendants, including the short pentagon branches.
        // In a tie prefer the lowest catalogue code, as in the Earth bake.
        var counts = new Dictionary<ulong, int[]>();
        for (var i = 0; i < tile.HexCount; i++)
        {
            var key = (ulong)HexGrid.Region(tile.Cells[i], resolution);
            if (!counts.TryGetValue(key, out var histogram))
                counts[key] = histogram = new int[_world.Biomes.Count];
            var code = tile.BiomeCode(i);
            var votes = ++histogram[code];
            if (!codes.TryGetValue(key, out var best) || votes > histogram[best] ||
                (votes == histogram[best] && code < best))
                codes[key] = code;
        }
        return codes;
    }
}

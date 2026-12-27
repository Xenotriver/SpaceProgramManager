using System.Collections.Concurrent;
using System.Globalization;
using H3;
using Sim.Hex;

namespace Sim.Campaign;

public sealed record Settlement(string Name, string Alias, string Country, double Latitude,
    double Longitude, ulong Hex, IReadOnlyList<Terminal> Services);

/// <summary>Natural Earth settlement points indexed at the campaign's fine resolution.
/// The catalogue is ordered by descending population to disambiguate short names.</summary>
public sealed class SettlementDirectory
{
    private static readonly ConcurrentDictionary<int, SettlementDirectory> Directories = new();
    public static SettlementDirectory ForResolution(int resolution) =>
        Directories.GetOrAdd(resolution, r => new SettlementDirectory(r));

    public IReadOnlyList<Settlement> Cities { get; }
    private readonly ILookup<ulong, Settlement> _byHex;

    private SettlementDirectory(int resolution)
    {
        var cities = new List<Settlement>();
        using var stream = typeof(SettlementDirectory).Assembly
            .GetManifestResourceStream("Sim.World.earth-terminals.tsv")
            ?? throw new InvalidDataException("Missing Earth terminal catalogue.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            var latitude = double.Parse(fields[3], CultureInfo.InvariantCulture);
            var longitude = double.Parse(fields[4], CultureInfo.InvariantCulture);
            var services = fields[5].Select(c => c switch
            {
                'R' => Terminal.Rail, 'P' => Terminal.Port, 'A' => Terminal.Air,
                _ => throw new InvalidDataException("Unknown settlement service.")
            }).ToArray();
            cities.Add(new(fields[0], fields[1], fields[2], latitude, longitude,
                (ulong)HexGrid.FromLatLon(latitude, longitude, resolution), Array.AsReadOnly(services)));
        }
        Cities = cities.AsReadOnly();
        _byHex = cities.ToLookup(c => c.Hex);
    }

    public Settlement? Find(string text)
    {
        var parts = text.Split(',', 2, StringSplitOptions.TrimEntries);
        if (parts[0].Length == 0) return null;
        return Cities.FirstOrDefault(c =>
            (parts[0].Equals(c.Name, StringComparison.OrdinalIgnoreCase)
             || parts[0].Equals(c.Alias, StringComparison.OrdinalIgnoreCase))
            && (parts.Length == 1 || parts[1].Equals(c.Country, StringComparison.OrdinalIgnoreCase)));
    }

    // A coastal city centre may fall in water. Only its immediate ring is local.
    public Settlement? Local(ulong hex, Terminal kind)
    {
        Settlement? At(ulong id) => _byHex[id].FirstOrDefault(c => c.Services.Contains(kind));
        if (At(hex) is { } centre) return centre;
        foreach (var neighbour in HexGrid.Neighbors(new H3Index(hex)))
            if (At((ulong)neighbour) is { } city) return city;
        return null;
    }
}

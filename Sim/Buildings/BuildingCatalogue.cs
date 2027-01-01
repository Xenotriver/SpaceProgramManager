using System.Collections.Generic;
using System.Linq;

namespace Sim.Buildings;

/// <summary>
/// Body-specific building definitions.
///
/// Shared installations keep stable IDs. Mars also has a dedicated collector
/// for atmospheric CO₂.
/// </summary>
public static class BuildingCatalogue
{
    public const string Co2Collector = "atmospheric_co2_collector";
    private static readonly IReadOnlyList<BuildingDef> MarsDefinitions = BuildMarsDefinitions();

    /// <summary>Definitions for <paramref name="bodyKey"/> (case-insensitive).</summary>
    public static IReadOnlyList<BuildingDef> For(string bodyKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bodyKey);

        return bodyKey.ToLowerInvariant() switch
        {
            "moon" => MoonBuildings.All,
            "mars" => MarsDefinitions,
            "earth" => EarthBuildings.All,
            _ => throw new ArgumentException(
                $"No building catalogue for body '{bodyKey}'.", nameof(bodyKey)),
        };
    }

    /// <summary>Convenience factory for the registry used by a body.</summary>
    public static BuildingRegistry RegistryFor(string bodyKey) => new(For(bodyKey));

    /// <summary>Session-only catalogue for testing placement. Keep resource keys for bridge scaling.</summary>
    public static BuildingRegistry FreeBuildRegistry(string bodyKey) => new(For(bodyKey).Select(def => def with
    {
        Cost = def.Cost.ToDictionary(p => p.Key, _ => 0.0),
        BuildTimeHours = 0,
        RequiredTech = string.Empty
    }));

    private static IReadOnlyList<BuildingDef> BuildMarsDefinitions()
        => MoonBuildings.All
            .Select(def => def with
            {
                AllowedBiomeIds = Translate(def.AllowedBiomeIds),
                ForbiddenBiomeIds = Translate(def.ForbiddenBiomeIds),
            })
            .Append(new BuildingDef
            {
                Id = Co2Collector,
                DisplayName = "Atmospheric CO₂ Collector",
                Category = BuildingCategory.Production,
                Description = "Compresses renewable Martian CO₂ into gas storage. Requires power and local filter chemicals.",
                MinSiteScore = .1, MaxSlopeM = 500, AllowSingleCellCrater = true,
                Cost = new Dictionary<string, double> { ["credits"] = 150_000, ["metals"] = 15, ["electronics"] = 3 },
                BuildTimeHours = 24,
                PowerKw = 5,
                ThroughputPerHour = new Dictionary<string, double> { ["co2_scrubbed"] = 250 },
                MaintenancePerHour = new Dictionary<string, double> { ["credits"] = 12, ["chemicals"] = .05 },
                VisualKey = "air_reclaimer",
                FootprintColor = "#62BFD888"
            })
            .ToArray();

    private static string[] Translate(IReadOnlyList<string> biomeIds)
    {
        var translated = new List<string>(biomeIds.Count);

        foreach (var biomeId in biomeIds)
        {
            var mapped = Translate(biomeId);
            if (!translated.Contains(mapped, StringComparer.Ordinal))
                translated.Add(mapped);
        }

        return translated.ToArray();
    }

    private static string Translate(string biomeId) => biomeId.ToLowerInvariant() switch
    {
        // Mare is the Moon's smooth basaltic plain; Mars' closest building
        // analogue is the northern lowlands, not the steep volcanic provinces.
        "luna.mare" => "mars.lowlands",
        "luna.lowlands" => "mars.lowlands",
        "luna.midlands" => "mars.midlands",
        "luna.highlands" => "mars.highlands",
        // Mars has one polar cap per hemisphere instead of three elevation
        // tiers, so all Moon polar tiers collapse onto the same biome.
        "luna.pole_north_lowlands" => "mars.pole_north",
        "luna.pole_north_midlands" => "mars.pole_north",
        "luna.pole_north_highlands" => "mars.pole_north",
        "luna.pole_south_lowlands" => "mars.pole_south",
        "luna.pole_south_midlands" => "mars.pole_south",
        "luna.pole_south_highlands" => "mars.pole_south",
        _ => throw new InvalidOperationException(
            $"No Mars biome equivalent for Moon biome '{biomeId}'."),
    };
}

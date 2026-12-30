using System.IO.Compression;
using Sim.Buildings;

/// <summary>Derive visuals from the existing construction state, including paused sites.</summary>
internal static class ConstructionStage
{
    public const int Ready = 5;

    public static int For(BuildingStatus status, double progress) =>
        status is BuildingStatus.Planned or BuildingStatus.UnderConstruction
            ? progress switch { < .25 => 1, < .5 => 2, < .75 => 3, < 1 => 4, _ => Ready }
            : Ready;
}

/// <summary>Self-contained GLBs. Only inflate a variant when first requested by a view.</summary>
internal static class BuildingAssets
{
    public const int Ready = ConstructionStage.Ready;
    private static readonly ZipArchive Archive = new(
        typeof(BuildingAssets).Assembly.GetManifestResourceStream("Buildings.zip")
        ?? throw new InvalidDataException("Missing embedded building models."));

    public static IReadOnlyList<string> Names { get; } = Archive.Entries
        .Select(e => Path.GetFileNameWithoutExtension(e.Name))
        .Where(n => !n.Contains("_stage") && !n.Contains("_LOD"))
        .Order(StringComparer.Ordinal).ToArray();

    public static string Variant(string stem, int stage, int tier)
        => stem + (stage == Ready ? "" : $"_stage{stage}") + (tier == 0 ? "" : $"_LOD{tier}");

    public static bool Contains(string stem) => Archive.GetEntry(stem.ToLowerInvariant() + ".glb") != null;

    public static byte[]? Read(string stem, int stage, int tier)
    {
        var entry = Archive.GetEntry(Variant(stem.ToLowerInvariant(), stage, tier) + ".glb");
        if (entry == null) return null;
        using var stream = entry.Open();
        var bytes = new byte[entry.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}

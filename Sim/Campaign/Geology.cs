using H3;
using Sim.Buildings;
using Sim.Hex;
using Sim.Movement;
using Sim.World;

namespace Sim.Campaign;

// Estimates are nested bins. A map receives bounds only, so legends, colour
// scales and tooltips cannot accidentally disclose the centre of a deposit.
public readonly record struct SurveyRange(double Low, double High)
{
    internal static SurveyRange For(double value, int level, double step, double max = double.MaxValue)
    {
        if (level == 2) return new(value, value);
        var width = level == 0 ? 5 * step : step;
        var low = Math.Floor(Math.Min(value, Math.BitDecrement(max)) / width) * width;
        return new(low, Math.Min(low + width, max));
    }
}

public sealed record SurveyReport(ulong Hex, int ModelVersion, int Level, SurveyRange OreKg, SurveyRange IceKg,
    SurveyRange RegolithKg, SurveyRange GradePercent, SurveyRange EffortPercent);

public sealed class Deposit
{
    public const int CurrentModel = 2;
    // Unversioned v10 deposits retain their original grade, speed and remaining mass.
    public int ModelVersion { get; init; } = 1;
    public int EffortPercent { get; init; } = 100;
    public double OreKg { get; set; }
    public double IceKg { get; set; }
    public double RegolithKg { get; set; }
    public int Survey { get; set; }
    public int OreGrade { get; init; } = 20;

    // Gameplay calibration. The regional proxy comes from relief and impact
    // coverage. Local lithology, altitude and crater exposure adjust the yield.
    public static Deposit Model(string body, ulong hex, int grade = 20, string biome = "",
        int elevationM = 0, CraterKind crater = CraterKind.None)
    {
        var latitude = Math.Abs(HexGrid.ToLatLon(new H3Index(hex)).Latitude);
        var seed = unchecked((hex >> 24) * 11400714819323198485UL);
        var (enrichment, effort) = biome switch
        {
            "luna.mare" => (8, 95),
            "mars.volcanic" or "earth.volcanic" => (12, 135),
            "mars.canyon" or "earth.mountains" => (6, 145),
            "luna.highlands" or "mars.highlands" or "earth.hills" => (3, 120),
            "earth.salt_flat" or "earth.desert" => (-3, 90),
            _ => (0, 100)
        };
        var impact = (int)crater;
        var altitude = Math.Clamp(elevationM / 1500, -3, 5);
        var polar = biome.Contains(".pole_", StringComparison.Ordinal);
        var fraction = Math.Clamp(grade + enrichment + 3 * impact + altitude, 1, 80);
        var ice = body switch
        {
            "moon" => latitude >= 80 || polar ? (impact > 0 ? 1.5 : .35) : 0,
            "mars" => polar ? 2 : latitude >= 45 ? .75 : 0,
            _ => polar ? 1.5 : biome == "earth.tundra" || latitude >= 60 ? .5 : 0
        };
        return new()
        {
            ModelVersion = CurrentModel,
            OreGrade = fraction,
            EffortPercent = effort + 15 * impact + Math.Abs(altitude) * 5 + (polar ? 20 : 0),
            OreKg = (1000 + seed % 50000) * (fraction / 20.0),
            RegolithKg = (100000 + (seed >> 17) % 500000) * (1 + .1 * impact - .01 * enrichment),
            IceKg = ice * (5000 + (seed >> 32) % 100000)
        };
    }

    internal SurveyReport Report(ulong hex) => new(hex, ModelVersion, Survey,
        SurveyRange.For(OreKg, Survey, 2000), SurveyRange.For(IceKg, Survey, 5000),
        SurveyRange.For(RegolithKg, Survey, 20000), SurveyRange.For(OreGrade, Survey, 2, 100),
        SurveyRange.For(EffortPercent, Survey, 5, 250));

    public bool Extract(Inventory store, bool ice, double hours, Guid? installation = null, ulong hex = 0)
    {
        if (!(hours > 0) || !double.IsFinite(hours)) return false;
        var work = hours * 100 / EffortPercent;
        var rock = ice ? 0 : Math.Min(RegolithKg, (100 - OreGrade) * .1 * work);
        var ore = ice ? 0 : Math.Min(OreKg, OreGrade * .1 * work);
        var water = ice ? Math.Min(IceKg, 5 * work) : 0;
        if (rock + ore + water <= 0 || !store.TryChange(new Dictionary<string, double>
            { ["regolith"] = rock, ["ore"] = ore, ["ice"] = water }, MaterialReason.Extraction, installation, hex)) return false;
        RegolithKg -= rock;
        OreKg -= ore;
        IceKg -= water;
        return true;
    }
}

public sealed partial class CampaignState
{
    private Deposit ModelDeposit(ulong hex, int grade, HexRecord record)
    {
        if (Meta.Economy?.Deposits.TryGetValue(hex, out var saved) == true) return saved;
        return Deposit.Model(_world.BodyKey, hex, grade, _world.Biomes[record.BiomeCode].Id,
            record.ElevationM, record.Crater);
    }

    public Deposit Prospect(ulong hex)
    {
        if (Meta.Economy?.Deposits.TryGetValue(hex, out var saved) == true) return saved;
        var cell = new H3Index(hex);
        if (!cell.IsValidCell || cell.Resolution != _world.FineResolution) throw new ArgumentOutOfRangeException(nameof(hex));
        var (region, _, record) = _world.Geography.Resolve(cell);
        if (!_world.TryGetRegionEntry(region, out var entry)) throw new InvalidDataException("Missing geology region.");
        return ModelDeposit(hex, entry.OreGradeV1, record);
    }

    public SurveyReport[] SurveyMap(RegionTile tile)
    {
        var reports = new SurveyReport[tile.HexCount];
        for (int i = 0; i < reports.Length; i++)
        {
            var hex = (ulong)tile.Cells[i];
            reports[i] = ModelDeposit(hex, tile.Entry.OreGradeV1, tile[i]).Report(hex);
        }
        return reports;
    }

    public bool Survey(ulong hex)
    {
        if (Meta.Economy is not { } body || hex == 0) return false;
        var cell = new H3Index(hex);
        if (!cell.IsValidCell || cell.Resolution != _world.FineResolution) return false;
        var region = (ulong)HexGrid.Region(cell, _world.RegionResolution);
        if (!_world.TryGetRegionEntry(region, out _)) return false;
        var deposit = Prospect(hex);
        bool lab = Buildings(region).Any(b => (ulong)b.ParentHex == hex && b.DefId == "science_lab"
            && b.Status == BuildingStatus.Operational && !b.Paused && b.Capacity > 0);
        if (deposit.Survey >= 2 || !lab && (deposit.Survey == 1 ||
            !Meta.Rovers.Any(r => r.LocationHex == hex && r.Health > 0 && r.Status is RoverStatus.Idle or RoverStatus.Docked)))
            return false;
        deposit.Survey++;
        body.Deposits[hex] = deposit;
        return true;
    }
}

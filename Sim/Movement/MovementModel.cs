using Sim.Biomes;

namespace Sim.Movement;

/// <summary>Whether a hex is affected by a crater, and how many cells it spans.</summary>
public enum CraterKind
{
    None = 0,
    SingleCell = 1,
    MultiCell = 2,
}

/// <summary>
/// Vessel-speed movement model (design doc §2.3).
///
/// Speed is modified by the directed grade between two hexes and by a crater
/// overlay. The crater penalty does <b>not</b> stack with the terrain modifier: on a
/// crater hex only the crater multiplier applies.
/// </summary>
public static class MovementModel
{
    /// <summary>Steepest uphill speed is bounded so every traversable edge has finite cost.</summary>
    public const double MinimumUphillSpeedMultiplier = 0.25;

    /// <summary>Maximum downhill speed bonus, reached at a 5% descent.</summary>
    public const double DownhillSpeedMultiplier = 1.15;

    /// <summary>Single-cell crater: 30% speed penalty.</summary>
    public const double SingleCellCraterSpeedMultiplier = 0.70;

    /// <summary>Multi-cell crater: 20% speed penalty.</summary>
    public const double MultiCellCraterSpeedMultiplier = 0.80;

    /// <summary>Land units cannot enter water.</summary>
    public const double LandWaterSpeedMultiplier = 0.0;

    /// <summary>Amphibious units pay a penalty when moving through water.</summary>
    public const double AmphibiousWaterSpeedMultiplier = 0.65;

    /// <summary>Waterborne units travel faster over water than over land.</summary>
    public const double WaterborneWaterSpeedMultiplier = 1.10;

    /// <summary>Waterborne units cannot beach on ordinary land.</summary>
    public const double WaterborneLandSpeedMultiplier = 0.0;

    /// <summary>Whether a unit in <paramref name="mode"/> may occupy <paramref name="biome"/>.</summary>
    public static bool CanEnter(Biome biome, TerrainMode mode = TerrainMode.Land)
    {
        ArgumentNullException.ThrowIfNull(biome);

        return mode switch
        {
            TerrainMode.Land => !biome.IsWater,
            TerrainMode.Amphibious => true,
            TerrainMode.Waterborne => biome.IsWater,
            _ => false,
        };
    }

    /// <summary>Fastest multiplier any edge can have for a terrain mode (A* heuristic bound).</summary>
    public static double MaxSpeedMultiplier(TerrainMode mode) => mode switch
    {
        TerrainMode.Amphibious => Math.Max(DownhillSpeedMultiplier, AmphibiousWaterSpeedMultiplier),
        TerrainMode.Waterborne => WaterborneWaterSpeedMultiplier,
        _ => DownhillSpeedMultiplier,
    };

    /// <summary>Access, water and crater rules. Missing elevation means level ground.</summary>
    public static double SpeedMultiplier(
        Biome from,
        Biome to,
        CraterKind crater = CraterKind.None,
        TerrainMode mode = TerrainMode.Land)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);

        if (!CanEnter(from, mode) || !CanEnter(to, mode))
            return 0.0;

        if (to.IsWater || from.IsWater)
        {
            return mode switch
            {
                TerrainMode.Amphibious => AmphibiousWaterSpeedMultiplier,
                TerrainMode.Waterborne => WaterborneWaterSpeedMultiplier,
                _ => LandWaterSpeedMultiplier,
            };
        }

        if (crater != CraterKind.None)
        {
            return crater == CraterKind.SingleCell
                ? SingleCellCraterSpeedMultiplier
                : MultiCellCraterSpeedMultiplier;
        }

        return 1.0;
    }

    /// <summary>
    /// Speed from directed rise over surface distance. Biome ranks are deliberately
    /// ignored: two cells of the same biome may have a steep grade. A 5% climb
    /// yields the old 0.8 speed factor, while a 5% descent reaches the 1.15 cap.
    /// Destination craters retain their existing non-stacking penalty.
    /// </summary>
    public static double SpeedMultiplierFromGrade(
        Biome from,
        Biome to,
        double fromElevationM,
        double toElevationM,
        double distanceKm,
        CraterKind crater = CraterKind.None,
        TerrainMode mode = TerrainMode.Land)
    {
        if (!double.IsFinite(distanceKm) || distanceKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(distanceKm));
        var terrain = SpeedMultiplier(from, to, crater, mode);
        if (terrain != 1.0 || !double.IsFinite(fromElevationM) || !double.IsFinite(toElevationM))
            return terrain;

        var grade = (toElevationM - fromElevationM) / (distanceKm * 1000.0);
        return grade >= 0
            ? Math.Clamp(1.0 - 4.0 * grade, MinimumUphillSpeedMultiplier, 1.0)
            : Math.Min(1.0 - 3.0 * grade, DownhillSpeedMultiplier);
    }

    /// <summary>
    /// Travel time in hours to cross one hex edge of <paramref name="distanceKm"/> at
    /// <paramref name="baseSpeedKmh"/> with the given speed multiplier.
    /// </summary>
    public static double TravelTimeHours(double distanceKm, double baseSpeedKmh, double speedMultiplier)
    {
        if (!double.IsFinite(distanceKm) || distanceKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(distanceKm));
        if (!double.IsFinite(baseSpeedKmh) || baseSpeedKmh <= 0)
            throw new ArgumentOutOfRangeException(nameof(baseSpeedKmh), "Base speed must be positive.");

        if (speedMultiplier <= 0.0)
            return double.PositiveInfinity;

        return distanceKm / (baseSpeedKmh * speedMultiplier);
    }
}

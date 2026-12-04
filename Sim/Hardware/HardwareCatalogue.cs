namespace Sim.Hardware;

/// <summary>
/// Static engine-design catalogue. Values are deliberately explicit so the UI and
/// tests can distinguish historical benchmarks from tuned or paper-only entries.
/// No catalogue entry is player state, so this does not touch the save schema.
/// </summary>
public static class HardwareCatalogue
{
    public const string DefaultLiquidPairId = "rfna-aniline";
    public const string DefaultSolidPropellantId = "galcit-53";

    public static IReadOnlyList<LiquidPropellantPair> LiquidPairs { get; } = new[]
    {
        new LiquidPropellantPair(
            "rfna-aniline",
            "RFNA / Aniline",
            "RFNA (IRFNA IIIa proxy)",
            "Aniline",
            "Nitric acid / amine",
            true,
            Gamma: 1.23,
            MolarMassKgPerMol: 0.0240,
            CharacteristicVelocityMps: 1510,
            OptimalMixtureRatio: 2.8,
            OptimalLStarM: 1.15,
            MinLStarM: 0.65,
            MaxLStarM: 2.10,
            MaxPressureFedPcBar: 22,
            MaxPumpPcBar: 38,
            DevelopmentDifficulty: 0.42,
            Fidelity: "historical benchmark",
            Notes: "XASR-1 / 21AL-2600 family; hypergolic, pressure-fed early Aerobee era."),
        new LiquidPropellantPair(
            "svstoff-tonka250",
            "SV-Stoff / Tonka-250",
            "SV-Stoff (94% HNO3 / 6% N2O4)",
            "Tonka-250 (R-Stoff)",
            "Nitric acid / amine",
            true,
            Gamma: 1.24,
            MolarMassKgPerMol: 0.0222,
            CharacteristicVelocityMps: 1580,
            OptimalMixtureRatio: 2.4,
            OptimalLStarM: 1.05,
            MinLStarM: 0.60,
            MaxLStarM: 1.90,
            MaxPressureFedPcBar: 18,
            MaxPumpPcBar: 32,
            DevelopmentDifficulty: 0.55,
            Fidelity: "historical benchmark",
            Notes: "Wasserfall / TG-02 lineage; hypergolic, historically pressure-fed."),
        new LiquidPropellantPair(
            "lox-ethanol75",
            "LOX / 75% ethanol",
            "Liquid oxygen",
            "75% ethanol / 25% water",
            "Cryogenic alcohol",
            false,
            Gamma: 1.22,
            MolarMassKgPerMol: 0.0230,
            CharacteristicVelocityMps: 1660,
            OptimalMixtureRatio: 1.30,
            OptimalLStarM: 1.40,
            MinLStarM: 0.85,
            MaxLStarM: 2.40,
            MaxPressureFedPcBar: 14,
            MaxPumpPcBar: 26,
            DevelopmentDifficulty: 0.50,
            Fidelity: "historical benchmark",
            Notes: "A-4 class turbopump pair; water dilution lowers temperature and performance."),
        new LiquidPropellantPair(
            "lox-gasoline",
            "LOX / gasoline",
            "Liquid oxygen",
            "Gasoline",
            "Cryogenic hydrocarbon",
            false,
            Gamma: 1.23,
            MolarMassKgPerMol: 0.0234,
            CharacteristicVelocityMps: 1740,
            OptimalMixtureRatio: 2.45,
            OptimalLStarM: 1.30,
            MinLStarM: 0.75,
            MaxLStarM: 2.20,
            MaxPressureFedPcBar: 15,
            MaxPumpPcBar: 30,
            DevelopmentDifficulty: 0.45,
            Fidelity: "tuned approximation",
            Notes: "Early hydrocarbon LOX pair; tuned to plausible 1950s performance."),
        new LiquidPropellantPair(
            "lox-kerosene",
            "LOX / kerosene",
            "Liquid oxygen",
            "Kerosene",
            "Cryogenic hydrocarbon",
            false,
            Gamma: 1.22,
            MolarMassKgPerMol: 0.0236,
            CharacteristicVelocityMps: 1800,
            OptimalMixtureRatio: 2.60,
            OptimalLStarM: 1.25,
            MinLStarM: 0.70,
            MaxLStarM: 2.10,
            MaxPressureFedPcBar: 16,
            MaxPumpPcBar: 34,
            DevelopmentDifficulty: 0.48,
            Fidelity: "historical benchmark",
            Notes: "AJ-10 class lineage; tuned as an early-era benchmark, not a modern staged-combustion engine."),
        new LiquidPropellantPair(
            "lox-ethanol", "LOX / ethanol", "Liquid oxygen", "Ethyl alcohol",
            "Cryogenic alcohol", false,
            Gamma: 1.22, MolarMassKgPerMol: 0.0230, CharacteristicVelocityMps: 1660,
            OptimalMixtureRatio: 1.30, OptimalLStarM: 1.40, MinLStarM: 0.85, MaxLStarM: 2.40,
            MaxPressureFedPcBar: 14, MaxPumpPcBar: 26, DevelopmentDifficulty: 0.50,
            Fidelity: "gameplay proxy", Notes: "Uses the alcohol benchmark coefficients pending separate calibration."),
    };

    public static IReadOnlyList<SolidPropellant> SolidPropellants { get; } = new[]
    {
        new SolidPropellant(
            "galcit-53",
            "GALCIT 53",
            "Asphalt / perchlorate composite",
            DensityKgM3: 1650,
            BurnRateCoefficientSi: 3.0e-5,
            BurnRateExponent: 0.32,
            Gamma: 1.25,
            MolarMassKgPerMol: 0.0242,
            CharacteristicVelocityMps: 1510,
            MinKn: 200,
            MaxKn: 900,
            MaxChamberPressureBar: 85,
            RecommendedLStarM: 0.85,
            DevelopmentDifficulty: 0.52,
            Fidelity: "tuned approximation",
            Notes: "WAC Corporal / early Aerojet booster era; burn law tuned to plausible 1940s data."),
        new SolidPropellant(
            "galcit-61c",
            "GALCIT 61-C",
            "Improved composite",
            DensityKgM3: 1720,
            BurnRateCoefficientSi: 4.0e-5,
            BurnRateExponent: 0.30,
            Gamma: 1.24,
            MolarMassKgPerMol: 0.0235,
            CharacteristicVelocityMps: 1560,
            MinKn: 250,
            MaxKn: 1000,
            MaxChamberPressureBar: 95,
            RecommendedLStarM: 0.80,
            DevelopmentDifficulty: 0.60,
            Fidelity: "paper-only tuning",
            Notes: "Experimental successor line; parameters chosen to be internally consistent and distinct from GALCIT 53."),
        new SolidPropellant(
            "ballistite",
            "Ballistite",
            "Nitrocellulose / nitroglycerine double-base",
            DensityKgM3: 1600,
            BurnRateCoefficientSi: 2.5e-5,
            BurnRateExponent: 0.38,
            Gamma: 1.26,
            MolarMassKgPerMol: 0.0248,
            CharacteristicVelocityMps: 1480,
            MinKn: 250,
            MaxKn: 1100,
            MaxChamberPressureBar: 110,
            RecommendedLStarM: 0.75,
            DevelopmentDifficulty: 0.40,
            Fidelity: "historical benchmark",
            Notes: "Classic double-base composition; pressure exponent is higher than the composites."),
    };

    public static bool TryGetLiquid(string? id, out LiquidPropellantPair? pair)
    {
        pair = string.IsNullOrWhiteSpace(id) ? null : LiquidPairs.FirstOrDefault(p => p.Id == id);
        return pair is not null;
    }

    public static bool TryGetSolid(string? id, out SolidPropellant? propellant)
    {
        propellant = string.IsNullOrWhiteSpace(id) ? null : SolidPropellants.FirstOrDefault(p => p.Id == id);
        return propellant is not null;
    }

    public static LiquidPropellantPair GetLiquid(string id) =>
        TryGetLiquid(id, out var pair)
            ? pair!
            : throw new ArgumentException($"Unknown liquid propellant pair '{id}'.", nameof(id));

    public static SolidPropellant GetSolid(string id) =>
        TryGetSolid(id, out var propellant)
            ? propellant!
            : throw new ArgumentException($"Unknown solid propellant '{id}'.", nameof(id));

    public static IReadOnlyList<string> LiquidPairIds => LiquidPairs.Select(p => p.Id).ToArray();
    public static IReadOnlyList<string> SolidPropellantIds => SolidPropellants.Select(p => p.Id).ToArray();
}

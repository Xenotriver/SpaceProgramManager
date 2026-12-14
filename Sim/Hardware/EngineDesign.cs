namespace Sim.Hardware;

public enum EngineArchitecture
{
    PressureFed,
    TurbopumpOpenExhaust,
    SolidMotor,
}

public enum NozzleType
{
    Conical,
    Bell,
}

public enum ChamberSizingMode
{
    Dimensions,
    TargetLStar,
}

public enum GrainGeometry
{
    EndBurner,
    Tubular,
    Cruciform,
    MultiPerforated7,
    InternalBurningStar,
    WagonWheel,
    DogBone,
}

public enum EngineQuality
{
    Interactive,
    Accurate,
}

/// <summary>
/// Player-owned engine design. Units are millimetres and bar at the UI boundary;
/// the evaluator converts to SI before doing any work.
/// </summary>
public sealed record EngineDesign
{
    public EngineArchitecture Architecture { get; init; } = EngineArchitecture.PressureFed;
    public string PropellantId { get; init; } = HardwareCatalogue.DefaultLiquidPairId;

    public ChamberSizingMode ChamberMode { get; init; } = ChamberSizingMode.Dimensions;
    public int ChamberCount { get; init; } = 1;
    public double ChamberDiameterMm { get; init; } = 220;
    public double ChamberLengthMm { get; init; } = 120;
    public double TargetLStarM { get; init; } = 0.91;
    public double ChamberPressureBar { get; init; } = 20;

    public double ThroatDiameterMm { get; init; } = 80;
    public NozzleType Nozzle { get; init; } = NozzleType.Conical;
    public double NozzleLengthMm { get; init; } = 650;
    public double ExitDiameterMm { get; init; } = 260;
    public double TestAltitudeKm { get; init; } = 0;

    public double InjectorPressureDropBar { get; init; } = 4;
    public double PumpMarginPercent { get; init; } = 25;

    public double GrainOuterDiameterMm { get; init; } = 240;
    public double GrainLengthMm { get; init; } = 720;
    public double GrainWebMm { get; init; } = 42;
    public GrainGeometry Grain { get; init; } = GrainGeometry.Tubular;

    public double TestPropellantMassKg { get; init; } = 220;
    public double DevelopmentPace { get; init; } = 0.5;
    public EngineQuality Quality { get; init; } = EngineQuality.Accurate;
    public IReadOnlyList<EngineCurvePoint>? ThrustCurve { get; init; }

    public static EngineDesign PressureFedDefault => new();

    public static EngineDesign TurbopumpDefault => new()
    {
        Architecture = EngineArchitecture.TurbopumpOpenExhaust,
        PropellantId = "lox-kerosene",
        ChamberPressureBar = 35,
        InjectorPressureDropBar = 7,
        PumpMarginPercent = 30,
    };

    public static EngineDesign SolidDefault => new()
    {
        Architecture = EngineArchitecture.SolidMotor,
        PropellantId = HardwareCatalogue.DefaultSolidPropellantId,
        ThroatDiameterMm = 45,
        ExitDiameterMm = 110,
        NozzleLengthMm = 300,
        Grain = GrainGeometry.Tubular,
    };

    public EngineDesign With(EngineArchitecture architecture, string propellantId, GrainGeometry? grain = null) =>
        this with
        {
            Architecture = architecture,
            PropellantId = propellantId,
            Grain = grain ?? Grain,
        };

    public EngineDesign Normalized()
    {
        var architecture = Architecture;
        var propellantId = architecture == EngineArchitecture.SolidMotor
            ? HardwareCatalogue.SolidPropellants.Any(p => p.Id == PropellantId)
                ? PropellantId
                : HardwareCatalogue.DefaultSolidPropellantId
            : HardwareCatalogue.LiquidPairs.Any(p => p.Id == PropellantId)
                ? PropellantId
                : HardwareCatalogue.DefaultLiquidPairId;

        return this with
        {
            Architecture = architecture,
            PropellantId = propellantId,
            ChamberCount = architecture == EngineArchitecture.SolidMotor ? 1 : Math.Clamp(ChamberCount, 1, DesignLimits.MaxChambers),
            ChamberDiameterMm = DesignLimits.ChamberDiameterMm.Clamp(ChamberDiameterMm),
            ChamberLengthMm = DesignLimits.ChamberLengthMm.Clamp(ChamberLengthMm),
            TargetLStarM = DesignLimits.TargetLStarM.Clamp(TargetLStarM),
            ChamberPressureBar = DesignLimits.ChamberPressureBar.Clamp(ChamberPressureBar),
            ThroatDiameterMm = DesignLimits.ThroatDiameterMm.Clamp(ThroatDiameterMm),
            NozzleLengthMm = DesignLimits.NozzleLengthMm.Clamp(NozzleLengthMm),
            ExitDiameterMm = DesignLimits.ExitFor(ThroatDiameterMm).Clamp(ExitDiameterMm),
            TestAltitudeKm = DesignLimits.TestAltitudeKm.Clamp(TestAltitudeKm),
            InjectorPressureDropBar = DesignLimits.InjectorPressureDropBar.Clamp(InjectorPressureDropBar),
            PumpMarginPercent = DesignLimits.PumpMarginPercent.Clamp(PumpMarginPercent),
            GrainOuterDiameterMm = DesignLimits.GrainOuterDiameterMm.Clamp(GrainOuterDiameterMm),
            GrainLengthMm = DesignLimits.GrainLengthMm.Clamp(GrainLengthMm),
            GrainWebMm = DesignLimits.GrainWebMm.Clamp(GrainWebMm),
            TestPropellantMassKg = DesignLimits.TestPropellantMassKg.Clamp(TestPropellantMassKg),
            DevelopmentPace = DesignLimits.DevelopmentPace.Clamp(DevelopmentPace),
            ThrustCurve = EngineCurve.Normalize(ThrustCurve),
        };
    }
}

public sealed record LiquidPropellantPair(
    string Id,
    string Label,
    string Oxidizer,
    string Fuel,
    string Family,
    bool Hypergolic,
    double Gamma,
    double MolarMassKgPerMol,
    double CharacteristicVelocityMps,
    double OptimalMixtureRatio,
    double OptimalLStarM,
    double MinLStarM,
    double MaxLStarM,
    double MaxPressureFedPcBar,
    double MaxPumpPcBar,
    double DevelopmentDifficulty,
    string Fidelity,
    string Notes);

public sealed record SolidPropellant(
    string Id,
    string Label,
    string Composition,
    double DensityKgM3,
    double BurnRateCoefficientSi,
    double BurnRateExponent,
    double Gamma,
    double MolarMassKgPerMol,
    double CharacteristicVelocityMps,
    double MinKn,
    double MaxKn,
    double MaxChamberPressureBar,
    double RecommendedLStarM,
    double DevelopmentDifficulty,
    string Fidelity,
    string Notes);

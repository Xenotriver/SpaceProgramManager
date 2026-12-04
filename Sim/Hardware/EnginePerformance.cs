namespace Sim.Hardware;

/// <summary>Range of anomaly penalties implied by an uncertain benchmark boundary.</summary>
public readonly record struct AnomalyPenaltyRange(double Low, double High);

public sealed record StabilityFlag(
    string Code,
    string Title,
    string Detail,
    double Severity,
    double ReliabilityPenalty,
    double VisualInstability)
{
    /// <summary>When present, the central penalty contributes to anomaly odds only.</summary>
    public AnomalyPenaltyRange? AnomalyRange { get; init; }
}

public sealed record BurnSample(
    double TimeS,
    double ChamberPressureBar,
    double ThrustN,
    double Kn,
    double MassFlowKgS);

/// <summary>
/// Deterministic parameter-to-outcome result for one engine design. The cutaway,
/// result panel and tests all consume this same record.
/// </summary>
public sealed record EnginePerformance(
    EngineDesign Design,
    string PropellantLabel,
    string PropellantFidelity,
    double ChamberPressureBar,
    double ChamberVolumeM3,
    double CharacteristicLengthM,
    double ThroatAreaM2,
    double ExpansionRatio,
    double CharacteristicVelocityMps,
    double MassFlowKgS,
    double ThrustN,
    double VacuumThrustN,
    double SpecificImpulseS,
    double VacuumSpecificImpulseS,
    double BurnTimeS,
    double TotalImpulseNs,
    double PropellantMassKg,
    double DryMassKg,
    double ComplexityIndex,
    double DevelopmentMonths,
    double CostCredits,
    double Reliability,
    double Instability,
    bool RudRisk,
    double ExitPressureBar,
    double ExitMach,
    NozzleContour Contour,
    IReadOnlyList<StabilityFlag> Flags,
    IReadOnlyList<BurnSample> BurnCurve)
{
    public bool CanRunTest => BurnTimeS > 0;
}

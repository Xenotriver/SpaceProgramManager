using Sim.Hardware;

namespace Sim.Mission;

public enum PayloadKind { Satellite, Probe, Lander, Rover }

public sealed record TankPart(string Id, string Name, double DryMassKg,
    double PropellantCapacityKg, double DiameterM, int MetalsCost, int CreditsCost);

public sealed record PayloadPart(string Id, string Name, PayloadKind Kind,
    double MassKg, int MetalsCost, int ElectronicsCost, int CreditsCost);

public static class MissionParts
{
    public static IReadOnlyList<TankPart> Tanks { get; } =
    [
        new("small_tank", "Small propellant tank", 80, 800, 0.8, 8, 80_000),
        new("medium_tank", "Medium propellant tank", 450, 5_000, 1.8, 35, 300_000),
        new("large_tank", "Large propellant tank", 2_500, 35_000, 3.5, 120, 1_200_000),
    ];

    public static IReadOnlyList<PayloadPart> Payloads { get; } =
    [
        new("relay_satellite", "Relay satellite", PayloadKind.Satellite, 250, 8, 15, 250_000),
        new("survey_probe", "Survey probe", PayloadKind.Probe, 300, 10, 12, 300_000),
        new("lunar_lander", "Lunar lander", PayloadKind.Lander, 1_500, 40, 25, 1_000_000),
        new("lunar_rover", "Lunar rover", PayloadKind.Rover, 400, 16, 20, 400_000),
    ];

    public static TankPart? Tank(string? id)
        => Tanks.FirstOrDefault(part => string.Equals(part.Id, id, StringComparison.Ordinal));

    public static PayloadPart? Payload(string? id)
        => Payloads.FirstOrDefault(part => string.Equals(part.Id, id, StringComparison.Ordinal));
}

public sealed record VehicleStageAssembly(string EnginePresetId, int EngineCount,
    string? TankPartId, int TankCount, double StructureMassKg);

public sealed record LauncherAsset(Guid Id, string Name, string BodyKey,
    IReadOnlyList<VehicleStageAssembly> Stages, string? PayloadPartId = null,
    bool Launched = false, int PayloadCount = 1,
    double PhaseSeparationDeg = 60);

public static class VehicleAssembly
{
    public static VehicleManifest Manifest(LauncherAsset launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        if (launcher.Stages is null || launcher.Stages.Count is < 1 or > 8)
            throw new ArgumentException("Launcher needs one to eight stages.", nameof(launcher));
        var payload = launcher.PayloadPartId is null ? null : MissionParts.Payload(launcher.PayloadPartId)
            ?? throw new ArgumentException("Unknown payload part.", nameof(launcher));
        var stages = new List<VehicleStage>(launcher.Stages.Count);
        foreach (var assembly in launcher.Stages)
        {
            var preset = EnginePresetCatalogue.Find(assembly.EnginePresetId)
                ?? throw new ArgumentException("Unknown engine preset.", nameof(launcher));
            if (assembly.EngineCount is < 1 or > 16 || assembly.TankCount is < 0 or > 32
                || !double.IsFinite(assembly.StructureMassKg) || assembly.StructureMassKg <= 0)
                throw new ArgumentException("Invalid stage parts.", nameof(launcher));
            var tank = assembly.TankPartId is null ? null : MissionParts.Tank(assembly.TankPartId)
                ?? throw new ArgumentException("Unknown tank part.", nameof(launcher));
            var performance = EngineEvaluator.Evaluate(preset.Design);
            if (!performance.CanRunTest || performance.VacuumSpecificImpulseS <= 0
                || performance.VacuumThrustN <= 0)
                throw new ArgumentException("Engine cannot power a stage.", nameof(launcher));
            var solid = preset.Design.Architecture == EngineArchitecture.SolidMotor;
            if (solid && (tank is not null || assembly.TankCount != 0)
                || !solid && (tank is null || assembly.TankCount == 0))
                throw new ArgumentException("Tank configuration does not match the engine.", nameof(launcher));
            var propellant = solid
                ? performance.PropellantMassKg * assembly.EngineCount
                : tank!.PropellantCapacityKg * assembly.TankCount;
            var dryMass = assembly.StructureMassKg + performance.DryMassKg * assembly.EngineCount
                + (tank?.DryMassKg ?? 0) * assembly.TankCount;
            stages.Add(new VehicleStage(dryMass, propellant,
                performance.VacuumSpecificImpulseS,
                performance.VacuumThrustN * assembly.EngineCount));
        }
        if (launcher.PayloadCount is < 1 or > 8
            || !double.IsFinite(launcher.PhaseSeparationDeg)
            || launcher.PhaseSeparationDeg is <= 0 or > 360
            || !OrbitGeometry.HasUniquePhases(launcher.PayloadCount, launcher.PhaseSeparationDeg)
            || launcher.PayloadCount > 1 && payload?.Kind != PayloadKind.Satellite)
            throw new ArgumentException("Invalid payload cluster.", nameof(launcher));
        return new VehicleManifest((payload?.MassKg ?? 0) * launcher.PayloadCount, stages);
    }
}

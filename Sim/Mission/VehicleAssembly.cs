using Sim.Hardware;
using Sim.World;

namespace Sim.Mission;

public enum PayloadKind { Satellite, Probe, Lander, Rover, RecoveryCapsule }

public sealed record TankPart(string Id, string Name, double DryMassKg,
    double PropellantCapacityKg, double DiameterM, int MetalsCost, int CreditsCost);

public sealed record PayloadPart(string Id, string Name, PayloadKind Kind,
    double MassKg, int MetalsCost, int ElectronicsCost, int CreditsCost,
    LunarCaptureMotor? CaptureMotor = null, double DescentThrustN = 0)
{
    public double LunarCaptureDeltaVCapacityMps => CaptureMotor?.CapacityMps(MassKg) ?? 0;
}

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
        new("recovery_capsule", "Earth recovery capsule", PayloadKind.RecoveryCapsule, 300, 12, 14, 380_000,
            new LunarCaptureMotor(75, 235)),
        new("lunar_lander", "Lunar lander", PayloadKind.Lander, 1_500, 40, 25, 1_000_000,
            new LunarCaptureMotor(1_100, 310), 20_000),
        new("lunar_rover", "Lunar rover and descent stage", PayloadKind.Rover, 400, 16, 20, 400_000,
            new LunarCaptureMotor(325, 310), 7_000),
        new("lunar_orbiter", "Lunar orbiter", PayloadKind.Satellite, 385.6,
            18, 30, 850_000, new LunarCaptureMotor(152, 240)),
    ];

    public static TankPart? Tank(string? id)
        => Tanks.FirstOrDefault(part => string.Equals(part.Id, id, StringComparison.Ordinal));

    public static PayloadPart? Payload(string? id)
        => Payloads.FirstOrDefault(part => string.Equals(part.Id, id, StringComparison.Ordinal));
}

public sealed record VehicleStageAssembly(string EnginePresetId, int EngineCount,
    string? TankPartId, int TankCount, double StructureMassKg,
    bool ParallelWithNext = false);

public sealed record LauncherAsset(Guid Id, string Name, string BodyKey,
    IReadOnlyList<VehicleStageAssembly> Stages, string? PayloadPartId = null,
    bool Launched = false, int PayloadCount = 1,
    double PhaseSeparationDeg = 60);

public static class LunarLauncherTemplates
{
    // R-7/8K72 layout adapted to the game's discrete tank modules: four
    // parallel RD-107 boosters, one longer-burning RD-108 core and Block E.
    public static IReadOnlyList<VehicleStageAssembly> EarlyLuna { get; } =
    [
        new("rd107_1958", 4, "large_tank", 6, 11_000, ParallelWithNext: true),
        new("rd108_1958", 1, "large_tank", 3, 8_000),
        new("rd0105_1958", 2, "medium_tank", 2, 350),
    ];

    // Later four-stage development carries a motorized mapping orbiter.
    public static IReadOnlyList<VehicleStageAssembly> OrbiterLuna { get; } =
    [
        new("rd107_1958", 4, "large_tank", 6, 11_000, ParallelWithNext: true),
        new("rd108_1958", 1, "large_tank", 2, 8_000),
        new("rd0105_1958", 3, "medium_tank", 3, 350),
        new("rd0105_1958", 1, "medium_tank", 1, 150),
    ];

    // A small final stage carries the freight bus beyond the orbital transfer.
    public static IReadOnlyList<VehicleStageAssembly> Freighter { get; } =
    [
        .. OrbiterLuna,
        new("rd0105_1958", 1, "small_tank", 2, 60),
    ];
}

public sealed record TestLauncherPreset(string Id, string Name, string Description,
    IReadOnlyList<VehicleStageAssembly> Stages, string PayloadPartId,
    string? BodyKey = null);

/// <summary>Explicit sandbox vehicles; these bypass part production and are never rewards.</summary>
public static class TestLauncherCatalogue
{
    public static IReadOnlyList<TestLauncherPreset> All { get; } =
    [
        new("quick-orbit", "TEST orbital launcher",
            "Ready relay satellite for local orbit tests", LunarLauncherTemplates.EarlyLuna,
            "relay_satellite"),
        new("lunar-flyby", "TEST lunar flyby",
            "Early Luna launcher with survey probe", LunarLauncherTemplates.EarlyLuna,
            "survey_probe", KnownBodies.Earth),
        new("lunar-orbiter", "TEST lunar orbiter",
            "Four-stage launcher with capture-capable orbiter", LunarLauncherTemplates.OrbiterLuna,
            "lunar_orbiter", KnownBodies.Earth),
        new("lunar-landing", "TEST lunar landing",
            "Lunar launcher with rover and descent stage", LunarLauncherTemplates.OrbiterLuna,
            "lunar_rover", KnownBodies.Earth),
        new("earth-recovery", "TEST Earth recovery",
            "Orbital launcher with an uncrewed recovery capsule", LunarLauncherTemplates.EarlyLuna,
            "recovery_capsule", KnownBodies.Earth),
    ];

    public static IReadOnlyList<TestLauncherPreset> ForBody(string bodyKey)
        => All.Where(preset => preset.BodyKey is null || preset.BodyKey == bodyKey).ToArray();

    public static TestLauncherPreset? Find(string? id)
        => All.FirstOrDefault(preset => string.Equals(preset.Id, id, StringComparison.Ordinal));
}

public sealed record PropellantBurnResult(bool Completed, double RequestedDeltaVMps,
    double ConsumedPropellantKg, int FinalStageIndex,
    double FinalRemainingPropellantKg, double FinalMassKg,
    double RemainingIdealDeltaVMps);

public static class VehicleAssembly
{
    /// <summary>Consumes real staged propellant for an impulsive vacuum burn.</summary>
    public static PropellantBurnResult Burn(VehicleManifest vehicle,
        GuidedFlightResult ascent, double requestedDeltaVMps)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(ascent);
        if (!double.IsFinite(requestedDeltaVMps) || requestedDeltaVMps < 0)
            throw new ArgumentOutOfRangeException(nameof(requestedDeltaVMps));
        var available = RemainingIdealDeltaV(vehicle, ascent);
        if (requestedDeltaVMps > available + 1e-6)
            return new PropellantBurnResult(false, requestedDeltaVMps, 0,
                ascent.FinalStageIndex, ascent.FinalRemainingPropellantKg,
                ascent.FinalMassKg, available);
        if (requestedDeltaVMps == 0)
            return new PropellantBurnResult(true, 0, 0,
                ascent.FinalStageIndex, ascent.FinalRemainingPropellantKg,
                ascent.FinalMassKg, available);

        var stageIndex = ascent.FinalStageIndex;
        var remaining = ascent.FinalRemainingPropellantKg;
        var mass = ascent.FinalMassKg;
        var consumed = 0.0;
        var left = requestedDeltaVMps;
        while (left > 1e-6 && stageIndex < vehicle.Stages.Count)
        {
            var stage = vehicle.Stages[stageIndex];
            var exhaust = stage.VacuumSpecificImpulseS * MissionPlanner.StandardGravity;
            var capacity = exhaust * Math.Log(mass / (mass - remaining));
            if (left <= capacity + 1e-6)
            {
                var burned = Math.Min(remaining, mass * (1 - Math.Exp(-left / exhaust)));
                mass -= burned;
                remaining -= burned;
                consumed += burned;
                left = 0;
                break;
            }
            mass -= remaining;
            consumed += remaining;
            left -= capacity;
            remaining = 0;
            if (stageIndex == vehicle.Stages.Count - 1) break;
            mass -= stage.DryMassKg;
            stageIndex++;
            remaining = vehicle.Stages[stageIndex].PropellantKg;
        }
        var after = ascent with
        {
            FinalStageIndex = stageIndex,
            FinalRemainingPropellantKg = remaining,
            FinalMassKg = mass,
        };
        return new PropellantBurnResult(left <= 1e-6, requestedDeltaVMps,
            consumed, stageIndex, remaining, mass,
            RemainingIdealDeltaV(vehicle, after));
    }

    public static double RemainingIdealDeltaV(VehicleManifest vehicle, GuidedFlightResult ascent)
    {
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(ascent);
        if (ascent.FinalStageIndex < 0 || ascent.FinalStageIndex >= vehicle.Stages.Count)
            return 0;
        // A still-attached parallel booster needs its core's actual remaining
        // propellant, which older ascent records do not contain.
        if (ascent.FinalStageIndex == 0 && vehicle.Stages[0].ParallelWithNext)
            return 0;
        var mass = ascent.FinalMassKg;
        var remaining = ascent.FinalRemainingPropellantKg;
        if (!double.IsFinite(mass) || mass <= 0 || !double.IsFinite(remaining)
            || remaining < 0 || remaining > vehicle.Stages[ascent.FinalStageIndex].PropellantKg)
            return 0;
        var deltaV = 0.0;
        for (var index = ascent.FinalStageIndex; index < vehicle.Stages.Count; index++)
        {
            var stage = vehicle.Stages[index];
            var propellant = index == ascent.FinalStageIndex ? remaining : stage.PropellantKg;
            if (mass <= propellant) return 0;
            deltaV += stage.VacuumSpecificImpulseS * MissionPlanner.StandardGravity
                * Math.Log(mass / (mass - propellant));
            mass -= propellant;
            if (index < vehicle.Stages.Count - 1) mass -= stage.DryMassKg;
        }
        return deltaV;
    }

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
                performance.VacuumThrustN * assembly.EngineCount,
                assembly.ParallelWithNext));
        }
        if (stages.Any(stage => stage.ParallelWithNext)
            && (stages.Count < 2 || !stages[0].ParallelWithNext
                || stages.Skip(1).Any(stage => stage.ParallelWithNext)))
            throw new ArgumentException("Only the first booster stage may burn beside the core.", nameof(launcher));
        if (stages[0].ParallelWithNext)
        {
            var boosterBurnSeconds = stages[0].PropellantKg * stages[0].VacuumSpecificImpulseS
                * MissionPlanner.StandardGravity / stages[0].VacuumThrustN;
            var coreBurnSeconds = stages[1].PropellantKg * stages[1].VacuumSpecificImpulseS
                * MissionPlanner.StandardGravity / stages[1].VacuumThrustN;
            if (boosterBurnSeconds >= coreBurnSeconds)
                throw new ArgumentException("The core must outlast the parallel boosters.", nameof(launcher));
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

using Sim.Buildings;
using Sim.Hardware;

namespace Sim.Campaign;

/// <summary>One manufactured engine committed to a single-stage test rocket.</summary>
public sealed record RocketState(Guid Id, string PresetId, double StructureMassKg,
    double PropellantMassKg, double DiameterM, FlightResult? Flight = null);

public sealed partial class CampaignState
{
    public const int MaxRockets = 64;

    public IReadOnlyList<RocketState> Rockets => Meta.Rockets.AsReadOnly();

    public static double DefaultRocketPropellantKg(EnginePreset preset) =>
        preset.Design.Architecture == EngineArchitecture.SolidMotor
            ? EngineEvaluator.Evaluate(preset.Design).PropellantMassKg
            : preset.Design.TestPropellantMassKg;

    public static double DefaultRocketStructureKg(EnginePreset preset) => preset.Id switch
    {
        "aerojet_wac_corporal" => 143,
        "v2_a4_model39" => 3000,
        "tiny_tim_booster" => 222,
        "xlr10_rm2_viking" => 1100,
        _ => Math.Max(40, Math.Ceiling(DefaultRocketPropellantKg(preset) * 0.1)),
    };

    public static double DefaultRocketDiameterM(EnginePreset preset) => preset.Id switch
    {
        "v2_a4_model39" or "glushko_rd100" => 1.65,
        "xlr10_rm2_viking" => 0.81,
        "aerojet_wac_corporal" or "tiny_tim_booster" => 0.3,
        _ => Math.Max(0.3, preset.Design.ChamberDiameterMm / 500),
    };

    public bool TryAssembleRocket(string presetId, double structureMassKg, double propellantMassKg,
        double diameterM, out RocketState? rocket, out string message)
    {
        rocket = null;
        var preset = EnginePresetCatalogue.Find(presetId);
        if (preset is null)
        {
            message = $"Unknown engine preset: {presetId}";
            return false;
        }
        if (Meta.Rockets.Count >= MaxRockets)
        {
            message = "Rocket hangar is full.";
            return false;
        }
        if (Meta.EngineInventory.GetValueOrDefault(preset.Id) < 1)
        {
            message = $"No finished {preset.Name} engine in inventory.";
            return false;
        }
        try
        {
            _ = VerticalFlight.Simulate(preset, _world.BodyKey, structureMassKg, propellantMassKg, diameterM);
        }
        catch (ArgumentException ex)
        {
            message = ex.Message;
            return false;
        }

        var count = Meta.EngineInventory[preset.Id];
        if (count == 1)
            Meta.EngineInventory.Remove(preset.Id);
        else
            Meta.EngineInventory[preset.Id] = count - 1;
        rocket = new RocketState(Guid.NewGuid(), preset.Id, structureMassKg, propellantMassKg, diameterM);
        Meta.Rockets.Add(rocket);
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        message = $"Assembled test rocket with {preset.Name}.";
        return true;
    }

    public bool TryDisassembleRocket(Guid rocketId, out string message)
    {
        var rocket = Meta.Rockets.FirstOrDefault(item => item.Id == rocketId);
        if (rocket is null || rocket.Flight is not null)
        {
            message = "Only unflown rockets can be disassembled.";
            return false;
        }

        var count = Meta.EngineInventory.GetValueOrDefault(rocket.PresetId);
        if (count == long.MaxValue)
        {
            message = "Engine inventory is full.";
            return false;
        }
        Meta.Rockets.Remove(rocket);
        Meta.EngineInventory[rocket.PresetId] = count + 1;
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        message = "Rocket disassembled; engine returned to inventory.";
        return true;
    }

    public bool TryLaunchRocket(ulong regionIndex, Guid rocketId, out FlightResult? flight, out string message)
    {
        flight = null;
        var rocket = Meta.Rockets.FirstOrDefault(item => item.Id == rocketId);
        if (rocket is null || rocket.Flight is not null)
        {
            message = "Select an unflown rocket.";
            return false;
        }
        if (!Buildings(regionIndex).Any(building => building.DefId is "landing_pad" or "offshore_pad"
                && building.Status == BuildingStatus.Operational))
        {
            message = "A finished landing or offshore pad in this region is required.";
            return false;
        }

        var preset = EnginePresetCatalogue.Find(rocket.PresetId)!;
        flight = VerticalFlight.Simulate(preset, _world.BodyKey, rocket.StructureMassKg, rocket.PropellantMassKg, rocket.DiameterM);
        Meta.Rockets[Meta.Rockets.IndexOf(rocket)] = rocket with { Flight = flight };
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        message = flight.LiftedOff
            ? $"Flight complete: apogee {flight.ApogeeKm:0.##} km."
            : "Test fired, but thrust was insufficient for lift-off.";
        return true;
    }
}

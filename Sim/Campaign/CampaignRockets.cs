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

    public IReadOnlyList<RocketState> Hangar => Meta.Rockets.Where(r => r.Flight == null).ToArray();
    public IReadOnlyList<RocketState> FlightHistory => Meta.Rockets.Where(r => r.Flight != null).ToArray();

    public static (double Metals, double Chemicals) AssemblyCost(double structureKg, double propellantKg)
        => (Math.Ceiling(structureKg / 100), Math.Ceiling(propellantKg / 100));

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
        double diameterM, out RocketState? rocket, out string message, ulong hex = 0)
    {
        rocket = null;
        var preset = Meta.ResolveEngine(presetId);
        if (preset is null)
        {
            message = $"Unknown engine preset: {presetId}";
            return false;
        }
        if (Meta.Rockets.Count(r => r.Flight == null) >= MaxRockets)
        {
            message = "Rocket hangar is full.";
            return false;
        }
        var body = Meta.Economy;
        var engine = body?.FindPart(EquipmentKind.Engine, preset.Id, hex);
        if (body == null ? Meta.EngineInventory.GetValueOrDefault(preset.Id) < 1 : engine == null)
        {
            message = $"No finished {preset.Name} engine in inventory.";
            return false;
        }
        if (structureMassKg > 100000)
        {
            message = "Test rocket structure exceeds the 100,000 kg assembly limit.";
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

        var rocketId = Guid.NewGuid();
        var bill = AssemblyCost(structureMassKg, propellantMassKg);
        if (!TryPay(new Dictionary<string, double>
            { ["metals"] = bill.Metals, ["chemicals"] = bill.Chemicals }, out message, hex, order: rocketId)) return false;

        rocket = new RocketState(rocketId, preset.Id, structureMassKg, propellantMassKg, diameterM);
        if (body != null)
        {
            body.Register(EquipmentKind.TestRocket, preset.Id, hex, rocket.Id, "Assembled");
            body.Move(engine!, EquipmentStatus.Installed, "Installed", rocket.Id);
        }
        else if (--Meta.EngineInventory[preset.Id] == 0) Meta.EngineInventory.Remove(preset.Id);
        Meta.Rockets.Add(rocket);
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        message = $"Assembled test rocket with {preset.Name}.";
        return true;
    }

    public bool TryDisassembleRocket(Guid rocketId, out string message, ulong hex = 0)
    {
        var rocket = Meta.Rockets.FirstOrDefault(item => item.Id == rocketId);
        if (rocket is null || rocket.Flight is not null || Meta.Economy?.VehicleAt(rocketId, hex) == false)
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
        if (Meta.Economy is { } body)
        {
            if (body.Equipment.Find(u => u.Id == rocketId) is { } vehicle)
                body.Move(vehicle, EquipmentStatus.Disassembled, "Disassembled");
            if (body.Equipment.Find(u => u.ParentId == rocketId) is { } engine)
                body.Move(engine, EquipmentStatus.Stored, "Recovered", rocketId);
            else body.Register(EquipmentKind.Engine, rocket.PresetId, hex, action: "Recovered");
        }
        else Meta.EngineInventory[rocket.PresetId] = count + 1;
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
                && building.Status == BuildingStatus.Operational && !building.Paused
                && Meta.Economy?.VehicleAt(rocketId, (ulong)building.ParentHex) != false))
        {
            message = "A finished landing or offshore pad in this region is required.";
            return false;
        }

        var preset = Meta.ResolveEngine(rocket.PresetId)!;
        flight = VerticalFlight.Simulate(preset, _world.BodyKey, rocket.StructureMassKg, rocket.PropellantMassKg, rocket.DiameterM);
        Meta.Economy?.RecordLaunch(rocketId);
        Meta.Rockets[Meta.Rockets.IndexOf(rocket)] = rocket with { Flight = flight };
        Meta.UpdatedUtc = DateTimeOffset.UtcNow;
        var objective = Meta.Contracts.FirstOrDefault(c => c.DefId == ContractCatalogue.TestFlightId
            && c.Status == ContractStatus.Active);
        if (objective != null && flight.LiftedOff && flight.ApogeeKm >= 1)
        {
            objective.Progress[ContractCatalogue.TestFlightCounter] = 1;
            objective.Status = ContractStatus.Completed;
            message = "First Kilometre complete · claim the reward in Missions.";
            return true;
        }
        message = flight.LiftedOff
            ? $"Flight complete: apogee {flight.ApogeeKm:0.##} km."
            : "Test fired, but thrust was insufficient for lift-off.";
        return true;
    }
}

using Sim.Hardware;

namespace Sim.Campaign;

public sealed record EngineQualification(string BodyKey, string PresetId, double GameHour,
    EngineTestOutcome Outcome);

public sealed record ProductionManager(ulong Region, Guid FactoryId, string PresetId);

public sealed partial class AgencyCampaign
{
    public List<EngineQualification> EngineQualifications { get; init; } = new();

    public static string EngineFamily(string presetId) => presetId switch
    {
        "rd107_1958" or "rd108_1958" => "RD-107/108",
        "v2_a4_model39" or "glushko_rd100" => "A-4/RD-100",
        _ => EnginePresetCatalogue.Find(presetId)?.Name ?? presetId,
    };

    public int DevelopmentUnits(string presetId)
    {
        var family = EngineFamily(presetId);
        var tests = EngineQualifications.Where(test => EngineFamily(test.PresetId) == family)
            .Sum(test => test.Outcome == EngineTestOutcome.Nominal ? 2 : 1);
        var missions = Flights.Select(flight => (flight.BodyKey, flight.LauncherId, Success: flight.Result.OrbitAchieved))
            .Concat(LunarFlights.Select(flight => (BodyKey: "earth", flight.LauncherId,
                Success: flight.Outcome is LunarFlightOutcome.Flyby or LunarFlightOutcome.Orbit or LunarFlightOutcome.Landed)));
        foreach (var mission in missions)
            if (Bodies[mission.BodyKey].Launchers.Any(launcher => launcher.Id == mission.LauncherId
                && launcher.Stages.Any(stage => EngineFamily(stage.EnginePresetId) == family)))
                tests += mission.Success ? 3 : 1;
        return tests;
    }

    public bool TryQualifyEngine(string bodyKey, string presetId, out string reason, ulong hex = 0)
    {
        const double testCost = 25_000;
        var preset = EnginePresetCatalogue.Find(presetId);
        if (preset is null || !Bodies.TryGetValue(bodyKey, out var body)
            || body.FindPart(EquipmentKind.Engine, preset.Id, hex) is not { } engine || Credits < testCost)
        {
            reason = "Qualification requires a finished local engine and 25,000 credits.";
            return false;
        }
        var test = EngineTestRunner.Create(preset.Design, (ulong)EngineQualifications.Count);
        if (test.Outcome == EngineTestOutcome.Unavailable)
        {
            reason = "This design cannot run a qualification test.";
            return false;
        }

        Credits -= testCost;
        if (test.Outcome != EngineTestOutcome.Nominal)
            body.Move(engine, EquipmentStatus.Scrapped, "Qualification failed");
        else engine.History.Add(new("Qualified", body.Site(hex)));
        EngineQualifications.Add(new EngineQualification(bodyKey, preset.Id, GameTimeHours, test.Outcome));
        reason = test.Outcome == EngineTestOutcome.Nominal
            ? $"{preset.Name} passed qualification." : $"{preset.Name} failed qualification and was scrapped.";
        return true;
    }
}

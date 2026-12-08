namespace Sim.Time;

/// <summary>A campaign starting point. Only scenarios with an epoch can be selected.</summary>
public sealed record StartingScenario(string Id, string Name, DateTimeOffset? EpochUtc)
{
    public bool Available => EpochUtc is not null;
}

public static class StartingScenarios
{
    public const string FoundingId = "founding_1946";
    public const string ApolloEraId = "apollo_1969";
    public const string MillenniumId = "millennium_2000";

    public static readonly StartingScenario Founding = new(
        FoundingId, "1946 — Founding the Agency",
        new DateTimeOffset(1946, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public static IReadOnlyList<StartingScenario> All { get; } =
    [
        Founding,
        new StartingScenario(ApolloEraId, "1969 — Apollo-Era Agency", null),
        new StartingScenario(MillenniumId, "2000 — Turn-of-the-Millennium", null),
    ];

    public static StartingScenario? Find(string? id)
        => All.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal));
}

/// <summary>Converts deterministic game hours to the scenario's UTC calendar.</summary>
public static class ScenarioCalendar
{
    public static DateTimeOffset AtGameHour(DateTimeOffset epochUtc, double gameHour)
    {
        if (epochUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("The scenario epoch must be UTC.", nameof(epochUtc));
        if (!double.IsFinite(gameHour) || gameHour < 0)
            throw new ArgumentOutOfRangeException(nameof(gameHour));
        return epochUtc.AddHours(gameHour);
    }

    public static double GameHourOf(DateTimeOffset epochUtc, DateTimeOffset dateUtc)
    {
        if (epochUtc.Offset != TimeSpan.Zero || dateUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("Scenario dates must be UTC.");
        var hours = (dateUtc - epochUtc).TotalHours;
        if (hours < 0)
            throw new ArgumentOutOfRangeException(nameof(dateUtc), "Date precedes the scenario.");
        return hours;
    }

    public static double RoundedMissionHours(double flightSeconds)
    {
        if (!double.IsFinite(flightSeconds) || flightSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(flightSeconds));
        return Math.Ceiling(flightSeconds / 3600.0);
    }
}

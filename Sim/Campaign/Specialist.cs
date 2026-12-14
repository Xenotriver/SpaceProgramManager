using System.Text.Json.Serialization;

namespace Sim.Campaign;

[JsonConverter(typeof(JsonStringEnumConverter<SpecialistRole>))]
public enum SpecialistRole { SiteOperationsManager, LocalAdministrator }

/// <summary>Career data travels with the person. The assignment identifies the current installation.</summary>
public sealed record Specialist(
    Guid Id, SpecialistRole Role, Guid AssignmentId, double BaseCompetence,
    double ExperienceHours, double HourlySalary, bool Unpaid = false)
{
    [JsonIgnore]
    public double Competence => Math.Min(1, BaseCompetence + ExperienceHours / 2000);

    internal static Specialist Recruit(Guid id, SpecialistRole role, Guid assignment) =>
        new(id, role, assignment, 0.6, 0, Salary(role));

    public static double Salary(SpecialistRole role) => role switch
    {
        SpecialistRole.SiteOperationsManager => 40,
        SpecialistRole.LocalAdministrator => 20,
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    internal bool IsValid => Id != Guid.Empty && AssignmentId != Guid.Empty && Enum.IsDefined(Role)
        && double.IsFinite(BaseCompetence) && BaseCompetence is >= 0 and <= 1
        && double.IsFinite(ExperienceHours) && ExperienceHours >= 0
        && double.IsFinite(HourlySalary) && HourlySalary > 0;
}

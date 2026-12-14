using Sim.Buildings;

namespace Sim.Campaign;

/// <summary>The host installation supplies identity, role and physical location.</summary>
public sealed record AdministrationOffice(Guid? HeadquartersId, Specialist? Staff)
{
    public Guid? SpecialistId => Staff?.Id;
    public SpecialistRole Role => HeadquartersId.HasValue
        ? SpecialistRole.LocalAdministrator : SpecialistRole.SiteOperationsManager;
}

public sealed partial class CampaignState
{
    public const string LargeHabitat = "habitat_module_large";
    public const string SmallHabitat = "habitat_module_small";

    public static string? OfficeName(string defId) => defId switch
    {
        LargeHabitat => "SOM Headquarters",
        SmallHabitat => "Local Administration",
        _ => null
    };

    private static bool CanOperate(BuildingInstance building) =>
        building.Status == BuildingStatus.Operational && !building.Paused && building.Capacity > 0;

    public bool HasLocalOffices(ulong region, Guid headquartersId) =>
        Buildings(region).Any(b => b.Office?.HeadquartersId == headquartersId);

    public bool IsOfficeActive(ulong region, Guid id) =>
        IsOfficeActive(region, Buildings(region).FirstOrDefault(b => b.Id == id));

    private bool IsOfficeActive(ulong region, BuildingInstance? host)
    {
        if (host?.Office is not { Staff.Unpaid: false } office || !CanOperate(host))
            return false;
        return office.HeadquartersId is not Guid parent || Buildings(region).Any(b =>
            b.Id == parent && b.DefId == LargeHabitat && b.Office?.Staff?.Unpaid == false && CanOperate(b));
    }

    public (bool Success, string Message) TryUpgradeHabitat(ulong region, Guid id, Guid? headquartersId = null)
    {
        var host = Buildings(region).FirstOrDefault(b => b.Id == id);
        if (host is null || OfficeName(host.DefId) is not string name)
            return (false, "Choose a small or large habitat.");
        if (host.Office != null)
            return (false, "This habitat already has an office.");
        if (!CanOperate(host))
            return (false, "The habitat must be operational.");
        if (host.DefId == LargeHabitat && headquartersId != null)
            return (false, "SOM Headquarters cannot have a parent.");
        if (host.DefId == SmallHabitat)
        {
            var parent = Buildings(region).Where(b => b.DefId == LargeHabitat && b.Office != null
                && CanOperate(b) && (headquartersId == null || b.Id == headquartersId))
                .OrderByDescending(b => b.Office!.Staff is { Unpaid: false })
                .ThenByDescending(b => b.Office!.SpecialistId.HasValue)
                .ThenBy(b => b.Id).FirstOrDefault();
            if (parent is null)
                return (false, "An operational SOM Headquarters is required in this region.");
            headquartersId = parent.Id;
        }

        host.Office = new AdministrationOffice(headquartersId, null);
        Touch(region);
        return (true, $"{name} created · position vacant");
    }

    private string? VacancyError(ulong region, BuildingInstance? host)
    {
        if (host?.Office is not { } office)
            return "Upgrade a habitat first.";
        if (office.SpecialistId != null)
            return "This position is already filled.";
        if (!CanOperate(host))
            return "The habitat must be operational.";
        if (office.HeadquartersId is Guid parent && !IsOfficeActive(region, parent))
            return "Staff and restore the parent SOM Headquarters first.";
        return null;
    }

    public (bool Success, string Message) TryHireAdministrator(ulong region, Guid id)
    {
        var host = Buildings(region).FirstOrDefault(b => b.Id == id);
        if (VacancyError(region, host) is string error) return (false, error);
        var office = host!.Office!;
        host.Office = office with { Staff = Specialist.Recruit(Guid.NewGuid(), office.Role, id) };
        Touch(region);
        return (true, host.DefId == LargeHabitat ? "Site Operations Manager hired" : "Local administrator hired");
    }

    public IEnumerable<Specialist> Specialists => _developed.SelectMany(Buildings)
        .Select(b => b.Office?.Staff).OfType<Specialist>();

    public (bool Success, string Message) TryDismissSpecialist(ulong region, Guid id)
    {
        var host = Buildings(region).FirstOrDefault(b => b.Id == id);
        if (host?.Office?.Staff == null) return (false, "No specialist assigned.");
        host.Office = host.Office with { Staff = null };
        Touch(region);
        return (true, "Specialist dismissed.");
    }

    public (bool Success, string Message) TryTransferSpecialist(Guid specialistId, ulong region, Guid id)
    {
        var target = Buildings(region).FirstOrDefault(b => b.Id == id);
        if (VacancyError(region, target) is string error) return (false, error);
        foreach (var sourceRegion in _developed)
        {
            var source = Buildings(sourceRegion).FirstOrDefault(b => b.Office?.SpecialistId == specialistId);
            if (source?.Office?.Staff is not { } person) continue;
            if (person.Role != target!.Office!.Role)
                return (false, "Choose a vacancy with the same role.");

            // Commit both ends before RegionChanged triggers a save of all loaded regions.
            source.Office = source.Office with { Staff = null };
            target.Office = target.Office with { Staff = person with { AssignmentId = id } };
            Touch(region);
            if (sourceRegion != region) Touch(sourceRegion);
            return (true, "Specialist transferred.");
        }
        return (false, "Specialist no longer assigned on this body.");
    }

    public double ManagementEfficiency(ulong region, Guid id) =>
        ManagementEfficiency(region, Buildings(region).FirstOrDefault(b => b.Id == id));

    private double ManagementEfficiency(ulong region, BuildingInstance? host) =>
        IsOfficeActive(region, host) ? host!.Office!.Staff!.Competence * host.Capacity : 0;

    public double AdministrativeCapacity(ulong region, Guid id)
    {
        var host = Buildings(region).FirstOrDefault(b => b.Id == id);
        var maximum = host?.Office?.Role == SpecialistRole.SiteOperationsManager ? 20 : 8;
        return ManagementEfficiency(region, host) * maximum;
    }

    private void AdvanceSpecialists(RegionState region, double hours)
    {
        // Shards group by site, so placement order is not stable across reloads.
        // Pay headquarters first so subordinates see their parent's current funding.
        List<BuildingInstance>? staffed = null;
        foreach (var host in region.Buildings)
            if (host.Office?.Staff != null) (staffed ??= new()).Add(host);
        if (staffed == null) return;
        staffed.Sort(static (left, right) =>
        {
            var byRole = left.Office!.Role.CompareTo(right.Office!.Role);
            return byRole != 0 ? byRole : left.Id.CompareTo(right.Id);
        });
        foreach (var host in staffed)
        {
            var person = host.Office!.Staff!;
            var pay = person.HourlySalary * hours;
            var unpaid = Meta.Credits < pay;
            if (!unpaid) Meta.Credits -= pay;
            if (unpaid != person.Unpaid)
            {
                person = person with { Unpaid = unpaid };
                host.Office = host.Office with { Staff = person };
            }
            if (!IsOfficeActive(region.RegionIndex, host)) continue;
            host.Office = host.Office with
            {
                Staff = person with { ExperienceHours = person.ExperienceHours + hours }
            };
        }
    }

    internal static void ValidateOffices(IReadOnlyList<BuildingInstance> buildings)
    {
        var staff = new HashSet<Guid>();
        foreach (var host in buildings)
        {
            if (host.Office is not { } office) continue;
            if (buildings.Count(b => b.Id == host.Id) != 1
                || office.Staff is { } specialist && (!specialist.IsValid || specialist.Role != office.Role
                    || specialist.AssignmentId != host.Id || !staff.Add(specialist.Id)))
                throw new InvalidDataException("Invalid office or specialist identity.");
            var valid = host.DefId switch
            {
                LargeHabitat => office.HeadquartersId == null,
                SmallHabitat => buildings.Any(b => b.Id == office.HeadquartersId
                    && b.DefId == LargeHabitat && b.Office != null),
                _ => false
            };
            if (!valid) throw new InvalidDataException($"Invalid administration link on {host.Id}.");
        }
    }
}

using Sim.Buildings;

namespace Sim.Campaign;

/// <summary>The host installation supplies identity, role and physical location.</summary>
public sealed record AdministrationOffice(Guid? HeadquartersId, Guid? SpecialistId);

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

    public bool IsOfficeActive(ulong region, Guid id)
    {
        var host = Buildings(region).FirstOrDefault(b => b.Id == id);
        if (host?.Office is not { SpecialistId: not null } office || !CanOperate(host))
            return false;
        return office.HeadquartersId is not Guid parent || Buildings(region).Any(b =>
            b.Id == parent && b.DefId == LargeHabitat && b.Office?.SpecialistId != null && CanOperate(b));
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
                .OrderByDescending(b => b.Office!.SpecialistId.HasValue)
                .ThenBy(b => b.Id).FirstOrDefault();
            if (parent is null)
                return (false, "An operational SOM Headquarters is required in this region.");
            headquartersId = parent.Id;
        }

        host.Office = new AdministrationOffice(headquartersId, null);
        Touch(region);
        return (true, $"{name} created · position vacant");
    }

    public (bool Success, string Message) TryHireAdministrator(ulong region, Guid id)
    {
        var host = Buildings(region).FirstOrDefault(b => b.Id == id);
        if (host?.Office is not { } office)
            return (false, "Upgrade a habitat first.");
        if (office.SpecialistId != null)
            return (false, "This position is already filled.");
        if (!CanOperate(host))
            return (false, "The habitat must be operational.");
        if (office.HeadquartersId is Guid parent && !IsOfficeActive(region, parent))
            return (false, "Staff and restore the parent SOM Headquarters first.");

        host.Office = office with { SpecialistId = Guid.NewGuid() };
        Touch(region);
        return (true, host.DefId == LargeHabitat ? "Site Operations Manager hired" : "Local administrator hired");
    }

    internal static void ValidateOffices(IReadOnlyList<BuildingInstance> buildings)
    {
        var staff = new HashSet<Guid>();
        foreach (var host in buildings)
        {
            if (host.Office is not { } office) continue;
            if (buildings.Count(b => b.Id == host.Id) != 1
                || office.SpecialistId is Guid specialist && (specialist == Guid.Empty || !staff.Add(specialist)))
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

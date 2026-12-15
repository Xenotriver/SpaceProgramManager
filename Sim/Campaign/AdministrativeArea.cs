namespace Sim.Campaign;

/// <summary>Office labels and permanent assignments for one map snapshot.</summary>
public sealed record AreaOffice(Guid Id, Guid Headquarters, ulong Home, AdministrationStatus Status,
    bool Delegated, IReadOnlyList<ulong> Claims)
{
    public bool IsHeadquarters => Id == Headquarters;
}

public sealed class AdministrativeArea
{
    public AreaOffice Focus { get; }
    public int LocalNumber { get; }
    public IReadOnlyList<AreaOffice> Offices { get; }
    public IReadOnlyDictionary<ulong, AreaOffice> Owners { get; }
    public IReadOnlyList<ulong> Regions { get; }

    internal AdministrativeArea(AreaOffice focus, AreaOffice[] district)
    {
        Focus = focus;
        // Headquarters is first. Keep local numbering stable when drilling in.
        LocalNumber = Array.IndexOf(district, focus);
        Offices = focus.IsHeadquarters ? district : new[] { focus };
        var owners = new Dictionary<ulong, AreaOffice>();
        foreach (var office in Offices)
            foreach (var region in office.Claims)
                owners.Add(region, office);
        Owners = owners;
        // A host can lie in another office's territory or have no claims yet.
        // Include it as a locator without assigning it any extra jurisdiction.
        Regions = owners.Keys.Concat(Offices.Select(o => o.Home)).Distinct()
            .OrderByDescending(r => r == focus.Home).ThenBy(r => r).ToArray();
    }
}

public sealed partial class CampaignState
{
    public IReadOnlyList<AreaOffice> AreaOffices()
    {
        var network = Network();
        return Offices().Select(o =>
        {
            var id = o.Host.Id;
            return new AreaOffice(id, o.Host.Office!.HeadquartersId ?? id, o.Region,
                network.Status(id), network.Delegated.Contains(id), o.Host.ClaimedRegions.ToArray());
        }).OrderByDescending(o => o.IsHeadquarters).ThenBy(o => o.Home).ThenBy(o => o.Id).ToArray();
    }

    public AdministrativeArea? AreaForOffice(Guid id)
    {
        var offices = AreaOffices();
        var focus = offices.FirstOrDefault(o => o.Id == id);
        return focus == null ? null : new AdministrativeArea(focus,
            offices.Where(o => o.Headquarters == focus.Headquarters).ToArray());
    }
}

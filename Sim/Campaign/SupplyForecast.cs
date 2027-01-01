using Sim.Mission;

namespace Sim.Campaign;

public sealed record SupplyForecast(double Free, double Incoming, double PerHour,
    double? HoursLeft, double LeadHours, double Needed);

public sealed partial class CampaignState
{
    // An isolated office can execute the last policy but cannot receive edits.
    public bool CanEditSupply(ulong hex)
    {
        var network = Network();
        return !network.Owners.TryGetValue(SurfaceRegion(hex), out var host)
            || host.Office!.HeadquartersId == null || network.Direct.ContainsKey(host.Id)
            || network.Delegated.Contains(host.Id);
    }

    private static double Consumption(AgencyBodyState body, Demand d, double now)
    {
        // The first observation starts the interval. Its own preceding interval
        // is unknown. Include idle time after the last withdrawal in the mean.
        double? first = null;
        double used = 0;
        foreach (var m in body.Ledger.History)
        {
            if (m.Hour < now - 72 || m.Hex != d.Hex || m.Warehouse != null || m.Resource != d.Resource
                || m.Delta >= 0 || m.Reason is not (MaterialReason.Processing or MaterialReason.Maintenance
                    or MaterialReason.Manufacturing or MaterialReason.Fuel or MaterialReason.Event)) continue;
            first ??= m.Hour;
            if (m.Hour > first) used -= m.Delta;
        }
        return first is { } start && now > start ? used / (now - start) : 0;
    }

    public SupplyForecast Forecast(Demand d)
    {
        if (Meta.Economy is not { } body || Meta.Agency is not { } agency
            || body.At(d.Hex) is not { Accessible: true } store
            || !Resources.Catalogue.TryGetValue(d.Resource, out var def)) return new(0, 0, 0, null, 0, 0);

        // A port hold protects space for a relay, never replenishes port stock.
        var incoming = store.Holds.Where(p => !body.Surface.Any(s => s.Id == p.Key && s.Hex != d.Hex))
            .Sum(p => p.Value.Outputs.GetValueOrDefault(d.Resource));
        var free = store.Available(d.Resource);
        var rate = Consumption(body, d, agency.GameTimeHours);
        var projected = free + incoming;
        var target = Math.Min(d.Maximum, Math.Max(d.RestoreTo, d.Target + d.Construction));
        var gap = Math.Max(0, target - projected);
        if (def.Unit == "units") gap = Math.Floor(gap);
        double lead = 0;
        if (rate > 0 && gap > 0)
        {
            // Include the hourly planning cadence and the office response delay.
            lead = 1;
            if (Jurisdiction().TryGetValue(SurfaceRegion(d.Hex), out var office))
                lead += Math.Ceiling(Workload(office.OfficeId)?.ResponseHours ?? 0);
            if (FindSurfaceTrip(d, gap) is { } trip) lead += trip.Hours;
            else if (d.AllowFlights && agency.FreightProfiles.FirstOrDefault(p => p.Destination == _world.BodyKey
                && p.Hex == d.Hex && p.Resource == d.Resource && p.Quantity * p.MinimumFill <= gap) is { } profile
                && CargoWindow.Find(profile.Source, profile.Destination,
                    agency.CurrentDateUtc.AddHours(profile.LaunchSite == null ? 0 :
                        6 + AgencyCampaign.LoadingHours(new() { [profile.Resource] = profile.Quantity }))) is { } window)
                lead += (window.Arrival - agency.CurrentDateUtc).TotalHours;
            else if (d.AllowPurchases && _world.BodyKey == "earth")
            {
                var quote = agency.QuotePurchase(d.Hex, Terminal.Rail, d.Resource, gap);
                lead += Math.Max(0, quote.Arrival - agency.GameTimeHours)
                    + gap / agency.Throughput(d.Hex, Terminal.Rail).UnitsPerHour(def);
            }
        }
        var threshold = Math.Max(d.Minimum, d.SafetyStock) + d.Construction + rate * lead;
        return new(free, incoming, rate, rate > 0 ? Math.Max(0, free - d.Construction) / rate : null,
            lead, projected < threshold ? gap : Math.Max(0, d.RestoreTo - projected));
    }
}

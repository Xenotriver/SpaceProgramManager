using H3;
using Sim.Hex;

namespace Sim.Campaign;

public sealed record DiversionQuote(double Cost, double Hours, double DeltaVMps, string? Blocked);

public sealed partial class AgencyCampaign
{
    public bool AbortApproach(Guid id)
    {
        if (Shipments.Find(s => s.Id == id) is not { Flight: { Phase: CargoPhase.Flying } f } s
            || GameTimeHours < s.Arrival - 1) return false;
        f.Phase = CargoPhase.Orbit;
        f.Delay = "Approach aborted by Flight Control.";
        return true;
    }

    public DiversionQuote QuoteDiversion(Guid id, ulong hex)
    {
        if (Shipments.Find(s => s.Id == id) is not { Flight: { Phase: CargoPhase.Orbit } f } s
            || !ValidHex(s.Destination, hex))
            return new(0, 0, 0, "Select a flight in orbit and a valid site.");
        var radius = s.Destination switch { "moon" => 1737.4, "mars" => 3389.5, _ => 6371 };
        var distance = HexGrid.DistanceKm(new H3Index(s.Hex), new H3Index(hex), radius);
        var dv = hex == s.Hex ? 0 : 20 + .03 * distance;
        var cost = Math.Ceiling(dv * (100 + Inventory.Mass(s.Manifest)) * .2);
        var target = Body(s.Destination).At(hex);
        return new(cost, 1 + distance / 3000, dv,
            !LandingPad(s.Destination, hex) ? "Pad offline."
            : target == null || !target.CanReserveCapacity(hex == s.Hex ? [] : s.Manifest) ? "No receiving capacity."
            : dv > f.ReserveMps ? "Insufficient diversion reserve."
            : cost > Credits ? "Insufficient credits." : null);
    }

    public bool DivertFlight(Guid id, ulong hex)
    {
        var q = QuoteDiversion(id, hex);
        if (q.Blocked != null) return false;
        var s = Shipments.Single(s => s.Id == id);
        var body = Body(s.Destination);
        if (s.Hex != hex)
        {
            if (!body.At(hex)!.Reserve(id, [], s.Manifest)) return false;
            body.At(s.Hex)!.Release(id);
            s.Hex = hex;
        }
        Credits -= q.Cost;
        s.Cost += q.Cost;
        s.Arrival = GameTimeHours + q.Hours;
        s.Flight!.ReserveMps -= q.DeltaVMps;
        s.Flight.Phase = CargoPhase.Flying;
        s.Flight.Delay = null;
        return true;
    }

    public bool EmergencyLanding(Guid id)
    {
        if (Shipments.Find(s => s.Id == id) is not { Flight: { Phase: CargoPhase.Orbit } f } s) return false;
        var body = Body(s.Destination);
        var target = body.At(s.Hex)!;
        var losses = new Dictionary<string, double>();
        foreach (var (item, amount) in s.Manifest.ToArray())
        {
            var def = Resources.Catalogue[item];
            var left = amount * def.Recovery;
            if (def.Unit == "units") left = Math.Floor(left);
            losses[item] = amount - left;
            if (left > 0) s.Manifest[item] = left;
            else s.Manifest.Remove(item);
        }
        body.Losses.Add(id, losses);
        f.Emergency = true;
        f.Delay = null;
        s.Arrival = GameTimeHours;
        if (s.Manifest.Count == 0)
        {
            target.Release(id);
            f.Phase = CargoPhase.Lost;
            CompleteShipment(s);
            return true;
        }
        target.Holds[id] = new([], new(s.Manifest));
        f.Phase = CargoPhase.Landed;
        AdvanceFlight(s, f);
        return true;
    }
}

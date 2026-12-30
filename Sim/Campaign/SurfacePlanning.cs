using Sim.Movement;

namespace Sim.Campaign;

/// <summary>Cost is a comparative fleet operating score, not a treasury charge.</summary>
public sealed record SurfaceQuote(string RoverId, ulong Origin, double Amount, SurfacePort[] Ports,
    double Hours, double Cost, double EmptyKm);

public sealed partial class CampaignState
{
    private sealed record CarrierTrip(RoverState Carrier, double Hours, double Cost, double EmptyKm);

    // Estimate both the approach and the loaded route without moving the real vehicle.
    private CarrierTrip? EstimateTrip(RoverState rover, ulong from, int? fromPart, ulong to, int? toPart,
        SurfacePriority routing, double limit)
    {
        var pickup = SurfaceRegion(from);
        var destination = SurfaceRegion(to);
        var start = rover.LocationRegion!.Value;
        if (!HasSurfaceLink(start) || !HasSurfaceLink(pickup) || !HasSurfaceLink(destination)) return null;
        // A slower route cannot beat a known time. For a cost bound, even the
        // slowest grade can only spend this many hours within the remaining km.
        var wear = 1 + (1 - Math.Clamp(rover.Health / CampaignDefaults.DefaultRoverHealth, 0, 1));
        var maxHours = routing == SurfacePriority.Time ? limit
            : limit / (wear * rover.SpeedKmh * MovementModel.MinimumUphillSpeedMultiplier);
        var vehicle = rover;
        double emptyKm = 0, hours = 2 * HandlingHours;
        if (rover.LocationHex != from || fromPart != null && rover.LocationPart != fromPart)
        {
            var approach = SurfacePlan(rover, pickup, from, fromPart, maxHours);
            if (approach == null) return null;
            emptyKm = approach.TotalDistanceKm;
            maxHours -= approach.TotalHours;
            hours += approach.TotalHours / (1 - Math.Max(TravelLoss(start), TravelLoss(pickup)));
            vehicle = new RoverState
            {
                Id = rover.Id, DefId = rover.DefId, SpeedKmh = rover.SpeedKmh,
                LocationRegion = pickup, LocationHex = from,
                LocationPart = approach.LegCount == 0 ? rover.LocationPart : approach.Legs[^1].ToPart
            };
        }
        var loaded = SurfacePlan(vehicle, destination, to, toPart, maxHours);
        if (loaded == null) return null;
        hours += loaded.TotalHours / (1 - Math.Max(TravelLoss(pickup), TravelLoss(destination)));
        if (!double.IsFinite(hours) || hours <= 0) return null;
        var cost = (emptyKm + loaded.TotalDistanceKm + 2 * HandlingHours) * wear;
        return new(rover, hours, cost, emptyKm);
    }

    private CarrierTrip? BestConnection(AgencyBodyState body, bool water, ulong from, int? fromPart,
        ulong to, int? toPart, SurfacePriority routing, double limit = double.PositiveInfinity, string? exclude = null)
    {
        var fleet = Meta.Rovers.Where(r => r.Id != exclude && AvailableCarrier(body, r)
                && (TerrainModeFor(r) == TerrainMode.Waterborne) == water);
        CarrierTrip? Best(IEnumerable<RoverState> candidates) => candidates
            .Select(r => EstimateTrip(r, from, fromPart, to, toPart, routing, limit)).OfType<CarrierTrip>()
            .OrderBy(t => routing == SurfacePriority.Time ? t.Hours : t.Cost)
            .ThenBy(t => t.Cost).ThenBy(t => t.Hours).ThenBy(t => t.Carrier.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        bool AtDock(RoverState r) => r.LocationHex == from && (fromPart == null || r.LocationPart == fromPart);
        return Best(fleet.Where(AtDock)) ?? Best(fleet.Where(r => !AtDock(r)));
    }

    private RoverState? SelectTransferCarrier(AgencyBodyState body, SurfaceShipment order) =>
        BestConnection(body, order.Leg == 1, order.Pickup(), order.PickupPart(),
            order.Dropoff(), order.DropoffPart(), order.Routing)?.Carrier;

    // A transfer hold reserves space only. Counting it as replenishment would
    // starve a port with its own local demand for the same resource.
    private static double Needed(AgencyBodyState body, Demand d)
    {
        if (body.At(d.Hex) is not { Accessible: true } store) return 0;
        var projected = store.Available(d.Resource) + store.Holds
            .Where(p => !body.Surface.Any(s => s.Id == p.Key && s.Hex != d.Hex))
            .Sum(p => p.Value.Outputs.GetValueOrDefault(d.Resource));
        return projected < d.Minimum ? Math.Min(d.Target, d.Maximum) - projected : 0;
    }

    private static double Exportable(AgencyBodyState body, Inventory source, string resource)
    {
        var floor = body.Demands.Find(d => d.Hex == source.Hex && d.Resource == resource)?.SafetyStock ?? 0;
        return source.Available(resource) - floor;
    }

    private static double BatchSize(ResourceDefinition def, double amount, double kg, double litres)
    {
        var load = Math.Min(amount, Math.Min(kg / def.Kg, litres / def.Litres));
        return def.Unit == "units" ? Math.Floor(load) : load;
    }

    private static double ReceivingLimit(Inventory store, string resource, double amount)
    {
        var def = Resources.Catalogue[resource];
        if (!store.Accessible || (def.Storage & store.Storage) == 0) return 0;
        var kg = store.MaxKg - Inventory.Mass(store.Stock) - store.Holds.Values.Sum(h => Inventory.Mass(h.Outputs));
        var litres = store.MaxLitres * store.CapacityFraction - store.Occupied - store.Reserved;
        return BatchSize(def, amount, kg ?? double.PositiveInfinity, litres ?? double.PositiveInfinity);
    }

    public SurfaceQuote? QuoteSurface(Demand demand)
    {
        if (Meta.Economy is not { } body || body.At(demand.Hex) is not { } target
            || !Resources.Catalogue.TryGetValue(demand.Resource, out var def)) return null;
        var required = ReceivingLimit(target, demand.Resource, Needed(body, demand));
        if (required <= 0) return null;
        var available = Meta.Rovers.Where(r => AvailableCarrier(body, r)).ToArray();
        if (available.Length == 0) return null;
        var docks = available.Where(r => TerrainModeFor(r) == TerrainMode.Waterborne)
            .Select(r => r.LocationHex!.Value).ToHashSet();
        var ports = docks.Count > 0 ? TransferPorts().Where(p => p.Hex != demand.Hex)
            .OrderByDescending(p => docks.Contains(p.Hex)).ToArray() : [];
        var options = new List<SurfaceQuote>();
        double best = double.PositiveInfinity;
        double Score(SurfaceQuote q) => demand.Routing == SurfacePriority.Time
            ? q.Hours * Math.Ceiling(required / q.Amount) : q.Cost / q.Amount;
        double Bound(double amount) => demand.Routing == SurfacePriority.Time
            ? best / Math.Ceiling(required / amount) : best * amount;
        void Consider(SurfaceQuote q)
        {
            options.Add(q);
            best = Math.Min(best, Score(q));
        }
        foreach (var source in body.Outposts.Values.Prepend(body.Depot))
        {
            if (source.Hex == 0 || source.Hex == demand.Hex || !source.CanReserveCapacity([])) continue;
            var supply = Math.Min(required, Exportable(body, source, demand.Resource));
            if (supply <= 0) continue;
            foreach (var rover in available.OrderByDescending(r => r.LocationHex == source.Hex))
            {
                var (kg, litres) = LoadLimits(rover);
                var amount = BatchSize(def, supply, kg, litres);
                if (amount <= 0) continue;
                foreach (var a in ports)
                {
                    if (TerrainModeFor(rover) == TerrainMode.Waterborne || ports.Length < 2) break;
                    if (a.Hex == source.Hex || EstimateTrip(rover, source.Hex, null, a.Hex, a.Land,
                            demand.Routing, Bound(amount)) is not { } first)
                        continue;
                    foreach (var b in ports)
                    {
                        if (a.Hex == b.Hex || b.Hex == source.Hex) continue;
                        var load = ReceivingLimit(body.At(a.Hex) ?? new(), demand.Resource, amount);
                        load = ReceivingLimit(body.At(b.Hex) ?? new(), demand.Resource, load);
                        if (load <= 0 || BestConnection(body, true, a.Hex, a.Water, b.Hex, b.Water,
                                demand.Routing, Bound(load)) is not { } barge
                            || BestConnection(body, false, b.Hex, b.Land, demand.Hex, null,
                                demand.Routing, Bound(load), rover.Id) is not { } last) continue;
                        Consider(new(rover.Id, source.Hex, load, [a, b],
                            first.Hours + barge.Hours + last.Hours + 2 * HandlingHours,
                            first.Cost + barge.Cost + last.Cost + 2 * HandlingHours,
                            first.EmptyKm + barge.EmptyKm + last.EmptyKm));
                    }
                }
                if (EstimateTrip(rover, source.Hex, null, demand.Hex, null, demand.Routing, Bound(amount)) is { } direct)
                    Consider(new(rover.Id, source.Hex, amount, [], direct.Hours, direct.Cost, direct.EmptyKm));
            }
        }
        // Compare the work to cover the same shortfall even when one trip is smaller.
        return options.OrderBy(Score)
            .ThenBy(q => q.EmptyKm).ThenBy(q => q.Hours).ThenBy(q => q.Cost)
            .ThenBy(q => q.Origin).ThenBy(q => q.RoverId, StringComparer.Ordinal).FirstOrDefault();
    }

    private bool SendSupply(AgencyBodyState body, Demand d, IReadOnlyList<Demand> ready)
    {
        if (QuoteSurface(d) is not { } quote) return false;
        var rover = Meta.Rovers.Single(r => r.Id == quote.RoverId);
        var source = body.At(quote.Origin)!;
        // Fill a necessary empty approach with a ready reverse load. Never
        // add handling time to a P0 delivery or pre-empt more urgent requests.
        if (quote.EmptyKm > 0 && rover.LocationHex == d.Hex && d.Priority > 0)
        {
            foreach (var back in ready.Where(p => p.Hex == source.Hex && p.Priority == d.Priority))
            {
                var stock = Exportable(body, body.At(d.Hex)!, back.Resource);
                var (kg, litres) = LoadLimits(rover);
                var amount = BatchSize(Resources.Catalogue[back.Resource],
                    ReceivingLimit(source, back.Resource, Math.Min(stock, Needed(body, back))), kg, litres);
                if (amount > 0 && Ship(rover.Id, SurfaceRegion(source.Hex), source.Hex, back.Resource, amount).Success)
                    return true;
            }
        }
        var items = new Dictionary<string, double> { [d.Resource] = quote.Amount };
        var limits = LoadLimits(rover);
        foreach (var extra in ready.Where(p => p.Hex == d.Hex && p.Resource != d.Resource))
        {
            var amount = BatchSize(Resources.Catalogue[extra.Resource],
                Math.Min(Needed(body, extra), Exportable(body, source, extra.Resource)),
                limits.Kg - Inventory.Mass(items), limits.Litres - Inventory.Volume(items));
            if (amount <= 0) continue;
            items[extra.Resource] = amount;
            if (!body.At(d.Hex)!.CanReserveCapacity(items)
                || quote.Ports.Any(p => !(body.At(p.Hex) ?? new Inventory()).CanReserveCapacity(items)))
                items.Remove(extra.Resource);
        }
        return DispatchCargo(rover.Id, SurfaceRegion(d.Hex), d.Hex, items, Inventory.Mass(items),
            Inventory.Volume(items), 0, 0, sourceHex: source.Hex, routing: d.Routing, selectedPorts: quote.Ports).Success;
    }
}

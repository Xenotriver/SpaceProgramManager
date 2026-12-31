namespace Sim.Campaign;

// Cargo stays on the disabled carrier until the relief vehicle reaches the
// same navigable part. Its normal route and ETA live in the vehicle shard.
public sealed record SurfaceRescue(ulong Hex, int Part, bool Destroyed)
{
    public string? ReplacementId { get; set; }
    public double? RepairUntil { get; set; }
}

public sealed partial class CampaignState
{
    private void StopAtSafeNode(RoverState rover)
    {
        if (rover.ArrivalGameHour is { } arrival && RouteForRover(rover.Id) is { } route)
        {
            var elapsed = route.TotalHours - (arrival - Meta.GameTimeHours);
            foreach (var leg in route.Legs)
            {
                elapsed -= leg.Hours;
                if (elapsed < 0) break;
                rover.LocationRegion = leg.ToRegion;
                rover.LocationHex = leg.ToHex;
                rover.LocationPart = leg.ToPart;
            }
        }
        rover.Route = null;
        rover.DestinationHex = rover.DestinationRegion = null;
        rover.ArrivalGameHour = rover.DepartureGameHour = null;
        rover.Status = RoverStatus.Idle;
        _roverRoutes.Remove(rover.Id);
    }

    public bool DamageCarrier(Guid id, double damage)
    {
        if (Meta.Economy is not { } body || !double.IsFinite(damage) || damage <= 0
            || body.Surface.Find(s => s.Id == id) is not { Rescue: null, RoverId: not null } order
            || Meta.Rovers.Find(r => r.Id == order.RoverId) is not { LocationHex: not null } rover) return false;
        StopAtSafeNode(rover);
        rover.Health = Math.Max(0, rover.Health - damage);
        rover.Status = RoverStatus.Disabled;
        order.UnloadHour = null;
        order.RetryHour = 0;
        order.Rescue = new(rover.LocationHex.Value, rover.LocationPart, rover.Health == 0);
        MaintenanceNotice?.Invoke($"{rover.Name} {(rover.Health == 0 ? "destroyed" : "disabled")} at {rover.LocationHex} · F4 Logistics");
        if (rover.Health == 0 && rover.Cargo.Count > 0) WriteOffCargo(body, order, rover);
        return true;
    }

    private void WriteOffCargo(AgencyBodyState body, SurfaceShipment order, RoverState rover)
    {
        // The source already issued the stock. Record only the transit loss,
        // never a second debit to a stationary inventory.
        var lost = new Dictionary<string, double>();
        foreach (var (resource, amount) in rover.Cargo.ToArray())
        {
            var def = Resources.Catalogue[resource];
            var left = amount * def.Recovery;
            if (def.Unit == "units") left = Math.Floor(left);
            if (left == 0) rover.Cargo.Remove(resource);
            else rover.Cargo[resource] = left;
            lost[resource] = amount - left;
            foreach (var policy in body.Demands.Where(d => d.Hex == order.Hex && d.Resource == resource))
            {
                var f = Forecast(policy);
                policy.RestoreTo = Math.Min(policy.Maximum, Math.Max(policy.RestoreTo, f.Free + f.Incoming));
            }
        }
        if (!body.Losses.TryGetValue(order.Id, out var losses)) body.Losses.Add(order.Id, losses = []);
        foreach (var (key, quantity) in lost) losses[key] = losses.GetValueOrDefault(key) + quantity;
        foreach (var hex in order.Ports.Skip(order.Leg).Select(p => p.Hex).Append(order.Hex))
        {
            var store = body.At(hex)!;
            if (rover.Cargo.Count == 0) store.Release(order.Id);
            else store.Holds[order.Id] = new([], new(rover.Cargo));
        }
        if (rover.Cargo.Count == 0)
        {
            body.Surface.Remove(order);
            Meta.Rovers.Remove(rover);
        }
    }

    public bool RepairCarrier(Guid id)
    {
        if (Meta.Economy is not { } body || body.Surface.Find(s => s.Id == id)?.Rescue is not
            { Destroyed: false, RepairUntil: null, ReplacementId: null } rescue
            || body.Depot.Available("spare_parts") < 1) return false;
        body.Depot.Debit("spare_parts", 1, MaterialReason.Maintenance, id);
        rescue.RepairUntil = Meta.GameTimeHours + 2;
        return true;
    }

    // A site crew can salvage materials locally instead of continuing the
    // trip. Never create an outpost in the wilderness just to hold a wreck.
    public bool RecoverLocally(Guid id)
    {
        if (Meta.Economy is not { } body || body.Surface.Find(s => s.Id == id) is not
            { Rescue: { } rescue, Collecting: false, EquipmentId: null } order
            || !body.Local(rescue.Hex).Any() || Meta.Rovers.Find(r => r.Id == order.RoverId) is not { } rover)
            return false;
        AbortRescue(id);
        body.Recovery.Add(new(id, rescue.Hex, Meta.GameTimeHours + 1, new(rover.Cargo))
            { Kind = RecoveryKind.SurfaceCargo, RemainingHours = 1 });
        foreach (var hex in order.Ports.Skip(order.Leg).Select(p => p.Hex).Append(order.Hex))
            body.At(hex)!.Release(id);
        ReleaseCarrier(rover, rescue);
        body.Surface.Remove(order);
        return true;
    }

    private void ReleaseCarrier(RoverState rover, SurfaceRescue rescue)
    {
        rover.Cargo.Clear();
        if (rescue.Destroyed) Meta.Rovers.Remove(rover);
        else rover.Status = RoverStatus.Idle; // unloaded by the crew, still at reduced health
    }

    public bool SendReplacement(Guid id, string roverId)
    {
        if (Meta.Economy is not { } body || body.Surface.Find(s => s.Id == id) is not
            { Rescue: { ReplacementId: null, RepairUntil: null } rescue } order
            || Meta.Rovers.Find(r => r.Id == roverId) is not { } spare || !AvailableCarrier(body, spare)
            || TerrainModeFor(spare) != TerrainModeFor(Meta.Rovers.Single(r => r.Id == order.RoverId))) return false;
        if (!order.Collecting && (spare.LocationHex != rescue.Hex || spare.LocationPart != rescue.Part)
            && !DispatchVehicle(spare.Id, SurfaceRegion(rescue.Hex), rescue.Hex, rescue.Part).Success) return false;
        order.RetryHour = 0;
        rescue.ReplacementId = spare.Id;
        return true;
    }

    public bool AbortRescue(Guid id)
    {
        if (Meta.Economy?.Surface.Find(s => s.Id == id)?.Rescue is not { } rescue
            || rescue.ReplacementId == null && rescue.RepairUntil == null) return false;
        if (rescue.ReplacementId != null)
            StopAtSafeNode(Meta.Rovers.Single(r => r.Id == rescue.ReplacementId));
        rescue.ReplacementId = null;
        rescue.RepairUntil = null;
        return true;
    }

    private void CheckCarrierFailures()
    {
        if (Meta.Economy is not { Surface.Count: > 0 } body) return;
        foreach (var order in body.Surface.ToArray())
        {
            if (order.Rescue != null || order.RoverId == null) continue;
            var rover = Meta.Rovers.Find(r => r.Id == order.RoverId);
            if (rover is { Health: <= 0 }) DamageCarrier(order.Id, CampaignDefaults.DefaultRoverHealth);
        }
    }

    private void ContinueRescue(SurfaceShipment order, RoverState rover, SurfaceRescue rescue)
    {
        if (rescue.RepairUntil is { } end && end <= Meta.GameTimeHours)
        {
            rover.Health = CampaignDefaults.DefaultRoverHealth;
            rover.Status = RoverStatus.Idle;
            order.Rescue = null;
            return;
        }
        if (rescue.ReplacementId == null) return;
        var spare = Meta.Rovers.Single(r => r.Id == rescue.ReplacementId);
        if (spare.Status == RoverStatus.Enroute) return;
        if (!order.Collecting && (spare.LocationHex != rescue.Hex || spare.LocationPart != rescue.Part))
        {
            if (!DispatchVehicle(spare.Id, SurfaceRegion(rescue.Hex), rescue.Hex, rescue.Part).Success)
                order.RetryHour = Meta.GameTimeHours + 1;
            return;
        }
        foreach (var (key, amount) in rover.Cargo) spare.Cargo.Add(key, amount);
        ReleaseCarrier(rover, rescue);
        order.RoverId = spare.Id;
        order.Rescue = null;
        order.RetryHour = Meta.GameTimeHours + HandlingHours;
    }
}

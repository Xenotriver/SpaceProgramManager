namespace Sim.Campaign;

public enum TrafficStatus { Moving, Handling, Queued, Delayed, Rescue, Idle }

public sealed record TrafficEntry(Guid? Shipment, string? Vehicle, string[] Resources, string Cargo,
    ulong[] Stops, int Leg, TrafficStatus Status, string Next, ulong Focus, double? Hours,
    Guid? District, int Priority, bool CanCancel, Demand? Policy = null)
{
    public bool Matches(string? resource, Guid? district, TrafficStatus? status) =>
        (resource == null || Resources.Contains(resource)) && (district == null || District == district)
        && (status == null || status == Status);
}

public sealed partial class CampaignState
{
    // One snapshot per window. Filtering, drawing and selecting rows do not advance orders.
    public IReadOnlyList<TrafficEntry> SurfaceTraffic()
    {
        if (Meta.Economy is not { } body) return [];
        var offices = Jurisdiction();
        Guid? Owner(ulong hex) => offices.TryGetValue(SurfaceRegion(hex), out var o) ? o.HeadquartersId : null;
        var entries = new List<TrafficEntry>();
        var now = Meta.GameTimeHours;
        var ports = body.Surface.Any(s => s.Ports.Length > 0) ? TransferPorts() : [];
        var fleet = Rovers.ToDictionary(r => r.Id);
        foreach (var s in body.Surface.OrderBy(s => s.Priority))
        {
            var items = body.At(s.Hex)!.Holds[s.Id].Outputs;
            var unit = body.Equipment.Find(u => u.Id == s.EquipmentId);
            var cargo = unit?.DesignId ?? string.Join(", ", items.Select(p =>
                $"{p.Key} {Resources.Catalogue[p.Key].Format(p.Value)}"));
            var stops = s.Ports.Select(p => p.Hex).Prepend(s.Origin).Append(s.Hex).ToArray();
            var rover = s.RoverId == null ? null : fleet[s.RoverId];
            var goal = s.Collecting ? s.Pickup() : s.Dropoff();
            void Add(TrafficStatus status, string next, ulong focus, double? due = null) =>
                entries.Add(new(s.Id, s.RoverId, unit == null ? items.Keys.ToArray() : ["equipment"], cargo,
                    stops, s.Leg, status, next, focus, due.HasValue ? Math.Max(0, due.Value - now) : null,
                    Owner(s.Hex), s.Priority, s.Rescue == null && (s.Collecting || rover == null)));

            if (s.Rescue is { } rescue)
            {
                var relief = rescue.ReplacementId == null ? null : fleet[rescue.ReplacementId];
                Add(TrafficStatus.Rescue, relief != null ? $"Transfer to {relief.Name}" :
                    rescue.RepairUntil != null ? "Complete field repair" : "Choose a rescue in Dispatch",
                    rescue.Hex, rescue.RepairUntil ?? relief?.ArrivalGameHour);
            }
            else if (rover?.Status == RoverStatus.Enroute)
            {
                var start = rover.LocationHex!.Value;
                if (!HasSurfaceLink(SurfaceRegion(start)) || !HasSurfaceLink(SurfaceRegion(goal)))
                    Add(TrafficStatus.Delayed, "Restore radio link", !HasSurfaceLink(SurfaceRegion(start)) ? start : goal);
                else Add(TrafficStatus.Moving, s.Collecting ? "Collect reserved cargo" : "Unload", goal, rover.ArrivalGameHour);
            }
            else if (rover == null || s.Collecting)
            {
                if (body.At(s.Pickup()) is not { Accessible: true } || s.Leg > 0 && !ports.Contains(s.Ports[s.Leg - 1]))
                    Add(TrafficStatus.Delayed, "Restore pickup store or port", s.Pickup());
                else if (s.RetryHour > now && s.RetryHour - now <= HandlingHours && rover == null)
                    Add(TrafficStatus.Handling, "Prepare transfer", s.Pickup(), s.RetryHour);
                else Add(TrafficStatus.Queued, rover == null ? "Waiting for carrier and route" : "Load cargo",
                    s.Pickup(), s.RetryHour);
            }
            else if (rover.LocationHex != goal || s.DropoffPart() is { } part && part != rover.LocationPart)
                Add(TrafficStatus.Delayed, "Check crossing and route", rover.LocationHex!.Value, s.RetryHour);
            else if (s.Leg < s.Ports.Length && !ports.Contains(s.Ports[s.Leg]))
                Add(TrafficStatus.Delayed, "Restore transfer port", goal);
            else if (body.At(goal) is not { } store || !store.CanReserveCapacity([])
                || unit != null && !body.CanHandle(goal))
                Add(TrafficStatus.Delayed, "Restore receiving storage", goal);
            else Add(TrafficStatus.Handling, goal == s.Hex ? "Finish unloading" : "Transfer at port", goal, s.UnloadHour);
        }

        foreach (var d in body.Demands.OrderBy(d => d.Priority))
        {
            var needed = Forecast(d).Needed;
            if (needed <= 0) continue;
            var active = offices.TryGetValue(SurfaceRegion(d.Hex), out var office) && office.Active;
            entries.Add(new(null, null, [d.Resource], $"{d.Resource} {Resources.Catalogue[d.Resource].Format(needed)}",
                [d.Hex], 0, !active || d.FundingShortfall > 0 ? TrafficStatus.Delayed : TrafficStatus.Queued,
                !active ? "Staff the district" : d.FundingShortfall > 0 ? $"Fund {d.FundingShortfall:N0} cr" :
                "Awaiting SOM dispatch", d.Hex, null, Owner(d.Hex), d.Priority, CanEditSupply(d.Hex), d));
        }
        foreach (var r in Rovers.Where(r => r.LocationHex != null && !body.Surface.Any(s => s.UsesCarrier(r.Id))))
        {
            var site = r.LocationHex!.Value;
            entries.Add(new(null, r.Id, [], "Empty", r.DestinationHex is { } target ? [site, target] : [site],
                0, r.Health <= 0 || r.Status == RoverStatus.Disabled ? TrafficStatus.Delayed :
                r.Status == RoverStatus.Enroute ? TrafficStatus.Moving : TrafficStatus.Idle,
                r.Status.ToString(), site, r.ArrivalGameHour - now, Owner(site), 0, false));
        }
        return entries;
    }

    public bool SetSurfacePriority(Guid id, int priority)
    {
        if (priority is < 0 or > 4 || Meta.Economy?.Surface.Find(s => s.Id == id) is not { } order) return false;
        order.Priority = priority;
        return true;
    }

    public bool ChangeSupplyTarget(Demand demand, int? priority)
    {
        if (Meta.Economy is not { } body || !CanEditSupply(demand.Hex) || priority is < 0 or > 4) return false;
        var index = body.Demands.FindIndex(d => ReferenceEquals(d, demand));
        if (index < 0) return false;
        if (priority == null) body.Demands.RemoveAt(index);
        else body.Demands[index] = demand with { Priority = priority.Value };
        return true;
    }

    // Only unissued cargo can be cancelled. Port stock remains at the last handoff.
    public bool CancelSurface(Guid id)
    {
        if (Meta.Economy is not { } body || body.Surface.Find(s => s.Id == id) is not { Rescue: null } s
            || !s.Collecting && s.RoverId != null || body.At(s.Pickup()) is not { } source
            || !source.Holds.ContainsKey(id)) return false;
        if (s.RoverId != null) StopAtSafeNode(Meta.Rovers.Single(r => r.Id == s.RoverId));
        source.Release(id);
        foreach (var hex in s.Ports.Skip(s.Leg).Select(p => p.Hex).Append(s.Hex)) body.At(hex)!.Release(id);
        if (s.EquipmentId is { } equipment)
            body.Move(body.Equipment.Single(u => u.Id == equipment), EquipmentStatus.Stored, "Cancelled", id, s.Pickup());
        return body.Surface.Remove(s);
    }
}

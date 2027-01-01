using H3;
using Sim.Buildings;
using Sim.Hex;
using Sim.Movement;

namespace Sim.Campaign;

public enum SurfacePriority { Cost, Time }

// Land and water are parts of the same fine hex. A handoff must never cross
// to a port on the opposite bank, even if the original building disappears.
public sealed record SurfacePort(ulong Hex, int Land, int Water);

public sealed class SurfaceShipment
{
    public Guid Id { get; init; }
    public string? RoverId { get; set; }
    public SurfaceRescue? Rescue { get; set; }
    public bool UsesCarrier(string id) => RoverId == id || Rescue?.ReplacementId == id;
    public ulong Origin { get; init; }
    public ulong Hex { get; init; }
    public ulong Region { get; init; }
    public Guid? EquipmentId { get; init; }
    public double? UnloadHour { get; set; }
    public double RetryHour { get; set; }
    public SurfacePort[] Ports { get; init; } = [];
    public int Leg { get; set; }
    public bool Collecting { get; set; }
    public int Priority { get; set; } = 2;
    public SurfacePriority Routing { get; init; }

    public ulong Pickup() => Leg == 0 ? Origin : Ports[Leg - 1].Hex;
    public ulong Dropoff() => Leg == Ports.Length ? Hex : Ports[Leg].Hex;
    internal int? PickupPart() => Leg switch { 1 => Ports[0].Water, 2 => Ports[1].Land, _ => null };
    internal int? DropoffPart() => Leg == Ports.Length ? null : Leg == 0 ? Ports[0].Land : Ports[1].Water;
}

public sealed partial class CampaignState
{
    private const double HandlingHours = .25;
    private ulong SurfaceRegion(ulong hex) => (ulong)HexGrid.Region(new H3Index(hex), _world.RegionResolution);

    public IReadOnlyList<SurfacePort> TransferPorts()
    {
        if (Rivers == null) return [];
        var ports = new List<SurfacePort>();
        foreach (var region in _developed)
        foreach (var building in Buildings(region))
        {
            if (building.DefId != RoverCatalogue.PortDefId || building.Status != BuildingStatus.Operational
                || building.Paused || building.Capacity <= 0) continue;
            var (tile, i) = Locate(building.ParentHex);
            var bank = Rivers.At(building.ParentHex, tile.Biome(i, _world.Biomes), building.LocalCenter);
            if (bank.Bank && Rivers.Navigable(bank.Level))
                ports.Add(new((ulong)building.ParentHex, bank.Land, bank.Water));
        }
        return ports.Distinct().OrderBy(p => p.Hex).ThenBy(p => p.Land).ThenBy(p => p.Water).ToArray();
    }

    private static (double Kg, double Litres) LoadLimits(RoverState rover) =>
        TerrainModeFor(rover) == TerrainMode.Waterborne ? (10000, 20000) : (500, 800);

    private static bool AvailableCarrier(AgencyBodyState body, RoverState r) =>
        r.Status is RoverStatus.Idle or RoverStatus.Docked && r.Health > 0 && r.SpeedKmh > 0
        && r.LocationHex != null && r.LocationRegion != null && r.Cargo.Count == 0
        && Guid.TryParse(r.Id, out var id) && id != Guid.Empty && !body.Surface.Any(s => s.UsesCarrier(r.Id));

    private RoverActionResult DispatchCargo(string roverId, ulong region, ulong hex,
        Dictionary<string, double> items, double kg, double litres, ulong firstPort, ulong secondPort,
        EquipmentUnit? unit = null, ulong? sourceHex = null, SurfacePriority routing = SurfacePriority.Cost,
        SurfacePort[]? selectedPorts = null, int priority = 2)
    {
        var rover = Meta.Rovers.Find(r => r.Id == roverId);
        if (Meta.Economy is not { } body || Meta.Agency is not { } agency || rover == null
            || !AvailableCarrier(body, rover) || (sourceHex ?? rover.LocationHex) is not { } start
            || start == hex || body.At(start) is not { Accessible: true } source
            || unit != null && (body.Site(unit.Hex) != start || !body.CanHandle(start)
                || body.At(hex) != null && !body.CanHandle(hex)))
            return new(RoverActionStatus.NotAvailable, "Check location and cargo.");
        if (!new H3Index(hex).IsValidCell || new H3Index(hex).Resolution != _world.FineResolution
            || SurfaceRegion(hex) != region)
            return new(RoverActionStatus.WrongLocation, "Invalid destination.");
        var limits = LoadLimits(rover);
        if (!double.IsFinite(kg) || kg <= 0 || kg > limits.Kg || litres > limits.Litres)
            return new(RoverActionStatus.NoCapacity, "Vehicle load limit exceeded.");

        if (firstPort != 0 || secondPort != 0)
        {
            var ports = TransferPorts();
            if (ports.FirstOrDefault(p => p.Hex == firstPort) is not { } a
                || ports.FirstOrDefault(p => p.Hex == secondPort) is not { } b)
                return new(RoverActionStatus.NoPort, "Select two operational river ports.");
            selectedPorts = [a, b];
        }
        var order = new SurfaceShipment
        {
            Id = agency.NextId(), RoverId = roverId, Origin = start, Hex = hex, Region = region,
            EquipmentId = unit?.Id, Ports = selectedPorts ?? [], Routing = routing,
            Priority = Math.Clamp(priority, 0, 4), Collecting = start != rover.LocationHex
        };
        var stops = order.Ports.Select(p => p.Hex).Append(hex).ToArray();
        if (stops.Contains(start) || stops.Distinct().Count() != stops.Length ||
            order.Ports.Length > 0 && TerrainModeFor(rover) == TerrainMode.Waterborne)
            return new(RoverActionStatus.WrongLocation, "Use distinct stops and a land vehicle.");
        var stores = stops.Select(h => body.At(h) ?? new Inventory { Hex = h, Ledger = body.Ledger }).ToArray();
        if (items.Any(p => source.Available(p.Key) < p.Value)
            || stores.Any(s => !s.CanReserveCapacity(items) || s.Holds.ContainsKey(order.Id)
                || unit != null && !s.Storage.HasFlag(StorageKind.Equipment))
            || source.Holds.ContainsKey(order.Id) || order.Collecting && !source.CanReserveCapacity([]))
            return new(RoverActionStatus.NoCapacity, "Source short or receiving store full.");

        // Commit all holds together only once the first trip is feasible.
        var result = SendCarrier(order, rover);
        if (!result.Success) return result;
        agency.NextShipment++;
        foreach (var store in stores)
        {
            if (body.At(store.Hex) == null) body.Outposts.Add(store.Hex, store);
            store.Reserve(order.Id, [], items);
        }
        if (order.Collecting) source.Reserve(order.Id, items, []);
        else LoadCarrier(body, order, rover, source, items, unit);
        body.Surface.Add(order);
        return result;
    }

    private RoverActionResult SendCarrier(SurfaceShipment order, RoverState rover)
    {
        var goal = order.Collecting ? order.Pickup() : order.Dropoff();
        return DispatchVehicle(rover.Id, SurfaceRegion(goal), goal,
            order.Collecting ? order.PickupPart() : order.DropoffPart());
    }

    private static void LoadCarrier(AgencyBodyState body, SurfaceShipment order, RoverState rover,
        Inventory store, Dictionary<string, double> items, EquipmentUnit? unit)
    {
        store.Release(order.Id);
        foreach (var (resource, amount) in items)
        {
            store.Debit(resource, amount, MaterialReason.Surface, order.Id, order.Dropoff());
            rover.Cargo.Add(resource, amount);
        }
        if (unit != null) body.Move(unit, EquipmentStatus.InTransit, "Loaded", order.Id);
        rover.DepartureGameHour += HandlingHours;
        rover.ArrivalGameHour += HandlingHours;
    }

    private void UnloadCargo()
    {
        if (Meta.Economy is not { Surface.Count: > 0 } body) return;
        var now = Meta.GameTimeHours;
        foreach (var order in body.Surface.OrderBy(s => s.Priority).ToArray())
        {
            var rover = Meta.Rovers.Find(r => r.Id == order.RoverId);
            if (rover?.Status == RoverStatus.Enroute || order.RetryHour > now) continue;
            if (order.RoverId == null)
            {
                TryCollectTransfer(body, order);
                continue;
            }
            if (rover == null) continue;
            if (order.Rescue is { } rescue)
            {
                ContinueRescue(order, rover, rescue);
                continue;
            }
            if (rover.Health <= 0) continue;
            // A closed crossing can leave the vehicle on the wrong bank of
            // the destination hex. It still has to reach the booked part.
            var part = order.Collecting ? order.PickupPart() : order.DropoffPart();
            if (rover.LocationHex != (order.Collecting ? order.Pickup() : order.Dropoff())
                || part != null && rover.LocationPart != part)
            {
                if (!SendCarrier(order, rover).Success) order.RetryHour = now + 1;
                continue;
            }
            if (order.Collecting)
            {
                TryCollectTransfer(body, order);
                continue;
            }
            order.UnloadHour ??= now + HandlingHours;
            var destination = order.Dropoff();
            var final = destination == order.Hex;
            if (order.UnloadHour > now || !final && !TransferPorts().Contains(order.Ports[order.Leg])
                || body.At(destination) is not { } store || !store.Holds.TryGetValue(order.Id, out var hold)
                || order.EquipmentId != null && !body.CanHandle(destination)
                || !SameCargo(rover.Cargo, hold.Outputs)
                || !store.Receive(order.Id, MaterialReason.Surface, order.Pickup())) continue;
            if (order.EquipmentId is { } id)
                body.Move(body.Equipment.Single(u => u.Id == id),
                    final ? EquipmentStatus.Stored : EquipmentStatus.InTransit,
                    final ? "Unloaded" : "Transferred", order.Id, destination);
            rover.Cargo.Clear();
            if (final)
            {
                body.Surface.Remove(order);
                continue;
            }
            // The port owns physical stock, but only the onward leg may issue it.
            store.Holds.Add(order.Id, new(hold.Outputs, []));
            order.Leg++;
            order.RoverId = null;
            order.UnloadHour = null;
            order.RetryHour = now + HandlingHours;
        }
    }

    private static bool SameCargo(Dictionary<string, double> a, Dictionary<string, double> b) =>
        a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

    public void ValidateSurfaceCargo()
    {
        if (Meta.Economy is not { } body) return;
        foreach (var order in body.Surface)
        {
            foreach (var port in order.Ports)
                if (Rivers?.Get(port.Hex) is not { } parts || (uint)port.Land >= parts.Length
                    || (uint)port.Water >= parts.Length || parts[port.Land].Wet
                    || !Rivers.Navigable(parts[port.Water].Level))
                    throw new InvalidDataException("Invalid river transfer point.");
            if (order.RoverId == null) continue;
            var rover = Meta.Rovers.Find(r => r.Id == order.RoverId);
            var goal = order.Collecting ? order.Pickup() : order.Dropoff();
            var part = order.Collecting ? order.PickupPart() : order.DropoffPart();
            if (rover == null || body.At(order.Hex)?.Holds.GetValueOrDefault(order.Id) is not { } hold
                || (order.Collecting ? rover.Cargo.Count != 0 : !SameCargo(rover.Cargo, hold.Outputs))
                || order.Ports.Length > 0 && (TerrainModeFor(rover) == TerrainMode.Waterborne) != (order.Leg == 1)
                || rover.Status == RoverStatus.Enroute && (rover.DestinationHex != goal
                    || part != null && rover.DestinationPart != part || order.UnloadHour != null)
                || order.UnloadHour != null && (rover.LocationHex != goal || part != null && rover.LocationPart != part))
                throw new InvalidDataException("Surface cargo does not match the vehicle shard.");
            if (order.Rescue is not { } rescue) continue;
            if (rover.Status != RoverStatus.Disabled || rover.LocationHex != rescue.Hex
                || rover.LocationRegion != SurfaceRegion(rescue.Hex) || rover.LocationPart != rescue.Part
                || (uint)rescue.Part >= (Rivers?.Get(rescue.Hex)?.Length ?? 1)
                || rescue.Destroyed != (rover.Health == 0))
                throw new InvalidDataException("Invalid disabled carrier.");
            if (rescue.ReplacementId is { } replacement &&
                (Meta.Rovers.Find(r => r.Id == replacement) is not { Cargo.Count: 0, Health: > 0 } spare
                    || spare.LocationHex == null || spare.LocationRegion == null || spare.Status == RoverStatus.Disabled
                    || TerrainModeFor(spare) != TerrainModeFor(rover)
                    || spare.Status == RoverStatus.Enroute && (order.Collecting || spare.DestinationHex != rescue.Hex
                        || spare.DestinationPart != rescue.Part || spare.ArrivalGameHour == null)))
                throw new InvalidDataException("Invalid relief vehicle.");
        }
    }

    private void TryCollectTransfer(AgencyBodyState body, SurfaceShipment order)
    {
        var source = body.At(order.Pickup())!;
        order.RetryHour = Meta.GameTimeHours + 1;
        if (!source.Accessible || !source.Holds.TryGetValue(order.Id, out var hold)
            || order.Leg > 0 && !TransferPorts().Contains(order.Ports[order.Leg - 1])) return;
        var unit = order.EquipmentId is { } id ? body.Equipment.Single(u => u.Id == id) : null;
        if (unit != null && !body.CanHandle(source.Hex)) return;
        var rover = order.RoverId != null ? Meta.Rovers.Find(r => r.Id == order.RoverId)
            : SelectTransferCarrier(body, order);
        if (rover == null) return;
        order.Collecting = rover.LocationHex != source.Hex
            || order.PickupPart() is { } part && part != rover.LocationPart;
        if (!SendCarrier(order, rover).Success)
        {
            order.Collecting = order.Leg == 0;
            if (!order.Collecting) order.RoverId = null;
            return;
        }
        order.RoverId = rover.Id;
        order.RetryHour = 0;
        if (!order.Collecting) LoadCarrier(body, order, rover, source, hold.Inputs, unit);
    }
}

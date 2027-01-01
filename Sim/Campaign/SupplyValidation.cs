using H3;
using Sim.Hex;

namespace Sim.Campaign;

public sealed partial class AgencyCampaign
{
    internal bool ValidHex(string key, ulong id) => Fingerprints.TryGetValue(key, out var fp)
        && new H3Index(id) is { IsValidCell: true } cell && cell.Resolution == fp.FineResolution;

    internal void ValidateSupply()
    {
        static bool Valid(double n) => n >= 0 && double.IsFinite(n);
        static bool Equal(Dictionary<string, double> a, Dictionary<string, double> b) =>
            a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v == p.Value);

        if (TerminalQueueVersion is not (0 or 1)
            || Terminals == null || Terminals.Any(t => t == null || !ValidHex("earth", t.Hex)
                || !Enum.IsDefined(t.Kind) || t.Level is < 1 or > 3 || !Valid(t.ServicedUntil))
            || Terminals.DistinctBy(t => (t.Hex, t.Kind)).Count() != Terminals.Count
            || NextShipment < 0 || Shipments == null || Delivered == null
            || Delivered.Any(s => s == null || s.Handling != null) || FreightProfiles == null
            || FreightProfiles.Any(p => p == null || p.Source == null || p.Destination == null || p.Resource == null
                || !Bodies.ContainsKey(p.Source) || p.Source == p.Destination || !ValidHex(p.Destination, p.Hex)
                || !Resources.Catalogue.TryGetValue(p.Resource, out var d) || !d.Valid(p.Quantity) || p.Quantity == 0
                || p.LaunchSite is { } site && (!ValidHex(p.Source, site) || Body(p.Source).At(site) == null)
                || p.LastFlight is { } last && !Valid(last) || !(p.MinimumFill is > 0 and <= 1)
                || !Valid(p.MaximumCost) || !Valid(p.MinimumInterval) || !Valid(p.SafetyStock)))
            throw new InvalidDataException("Invalid freight configuration.");
        var ids = new HashSet<Guid>();
        var vehicles = new HashSet<Guid>();
        var reservations = new HashSet<Guid>();
        foreach (var receipt in Delivered)
        {
            if (!ids.Add(receipt.Id)) throw new InvalidDataException("Duplicate delivery.");
            if (receipt.Flight != null) ValidateCargoFlight(receipt, vehicles, reservations, true);
        }
        var arrivals = new Dictionary<(ulong, Terminal), double>();
        foreach (var s in Shipments)
        {
            if (s == null || s.Source == null || s.Destination == null || s.Id == Guid.Empty || !ids.Add(s.Id)
                || !Enum.IsDefined(s.Stage) || s.Stage == ShipmentStage.Delivered || !Valid(s.Departure) || !Valid(s.Arrival) || s.Departure > s.Arrival
                || !Valid(s.Cost) || !Valid(s.DeltaV) || !ValidHex(s.Destination, s.Hex)
                || s.Manifest == null || s.Manifest.Count == 0 || s.Manifest.Any(p =>
                    !Resources.Catalogue.TryGetValue(p.Key, out var def) || !def.Valid(p.Value) || p.Value <= 0))
                throw new InvalidDataException("Invalid cargo manifest.");
            var expected = s.Manifest;
            if (s.Flight != null) ValidateCargoFlight(s, vehicles, reservations, false);
            else if (s.Terminal is { } terminal)
            {
                var lane = (s.Hex, terminal);
                var first = !arrivals.TryGetValue(lane, out var previous);
                if (!Enum.IsDefined(terminal) || s.Source != "market" || s.Destination != "earth"
                    || s.Origin != 0 || s.Manifest.Count != 1 || !first && s.Arrival <= previous)
                    throw new InvalidDataException("Invalid market delivery.");
                arrivals[lane] = s.Arrival;
                expected = ValidateTerminalOrder(s, terminal, first);
            }
            else if (s.Handling != null || s.Stage > ShipmentStage.AwaitingStorage
                || !Bodies.TryGetValue(s.Source, out var source) || s.Source == s.Destination
                || s.Origin != source.Depot.Hex || s.Stage == ShipmentStage.Scheduled &&
                    (!source.Depot.Holds.TryGetValue(s.Id, out var hold) || !Equal(hold.Inputs, s.Manifest)))
                throw new InvalidDataException("Missing reserved freight.");
            var target = Body(s.Destination).At(s.Hex);
            if (target != null && target.Holds.TryGetValue(s.Id, out var incoming)
                ? incoming.Inputs.Count != 0 || !Equal(incoming.Outputs, expected)
                : s.Flight != null || s.Terminal != null || s.Manifest.GetValueOrDefault("module") < 1)
                throw new InvalidDataException("Missing reserved cargo capacity.");
        }

        foreach (var (key, b) in Bodies)
        {
            if (b.Equipment == null || b.Equipment.Any(u => u == null ||
                u.Status == EquipmentStatus.Reserved && !reservations.Contains(u.Id)))
                throw new InvalidDataException("Orphan launcher reservation.");
            if (b.Ledger == null || !b.Ledger.Valid(this, key)
                || b.Warehouses == null || b.Losses == null || b.Recovery == null
                || b.Losses.Any(p => p.Key == Guid.Empty || p.Value == null || p.Value.Any(item =>
                    !Resources.Catalogue.TryGetValue(item.Key, out var def) || !def.Valid(item.Value)))
                || b.Warehouses.Any(p => p.Value == null || !p.Value.Valid() || !ValidHex(key, p.Value.Hex))
                || b.Recovery.Any(r => r == null || !ValidHex(key, r.Hex) || !Valid(r.ReadyHour)
                    || r.Materials == null || r.Materials.Any(p => !Resources.Catalogue.TryGetValue(p.Key, out var d)
                        || !d.Valid(p.Value)))
                || !b.ValidRecovery()
                || b.Depot.Hex != 0 && !ValidHex(key, b.Depot.Hex) || b.Outposts.Keys.Any(h => !ValidHex(key, h))
                || b.Grid == null || !b.Grid.ValidHistory(GameTimeHours) || b.Grid.Batteries == null || b.Grid.Links == null || b.Grid.Priorities == null
                || b.Grid.Decisions == null || b.Grid.Decisions.Count > PowerGrid.DecisionLimit
                || b.Grid.Decisions.Any(d => d == null || !ValidHex(key, d.Hex) || !Valid(d.Hour)
                    || d.Hour > GameTimeHours || !Valid(d.ChargeKwh) || !Enum.IsDefined(d.Reason)
                    || d.FromPriority is < 1 or > 4)
                || b.Grid.Priorities.Values.Any(p => p is < 0 or > 4)
                || b.Grid.Batteries.Any(p => !ValidHex(key, p.Key) || p.Value is not { } cell
                    || cell.RestrictedFrom is < 1 or > 4 || !Valid(cell.MaxKw) || !Valid(cell.CapacityKwh) || !Valid(cell.EnergyKwh)
                    || cell.EnergyKwh > cell.CapacityKwh || !(cell.Efficiency > 0 && cell.Efficiency <= 1))
                || b.Grid.Links.Any(l => l == null || !ValidHex(key, l.A) || !ValidHex(key, l.B)
                    || !l.Valid() || !Valid(l.MaxKw) || !Valid(l.Loss) || l.Loss >= 1 || l.A == l.B)
                || b.Deposits == null || b.Deposits.Any(p => !ValidHex(key, p.Key) || p.Value == null
                    || p.Value.ModelVersion is < 1 or > Deposit.CurrentModel
                    || p.Value.EffortPercent is < 90 or > 220 || p.Value.ModelVersion == 1 && p.Value.EffortPercent != 100
                    || p.Value.Survey is < 0 or > 2 || p.Value.OreGrade is < 1 or > 100
                    || !Valid(p.Value.OreKg) || !Valid(p.Value.IceKg) || !Valid(p.Value.RegolithKg))
                || b.Orders == null || b.Orders.Any(p => p.Value is not { } order || order.Id != p.Key
                    || (uint)order.RecipeIndex >= Recipe.Catalogue.Length || !Valid(order.Hours)
                    || order.Priority is < 0 or > 4 || !Enum.IsDefined(order.Stage) || order.Buffer == null ||
                    (order.Stage switch
                    {
                        ProductionStage.InProgress => !Equal(order.Buffer, Recipe.Catalogue[order.RecipeIndex].Inputs),
                        ProductionStage.AwaitingPutaway => !Equal(order.Buffer, Recipe.Catalogue[order.RecipeIndex].Outputs),
                        _ => order.Buffer.Count != 0
                    }))
                || b.Surface == null
                || b.Demands == null || b.Demands.Any(d => d == null || !ValidHex(key, d.Hex)
                    || d.Resource == null || !Resources.Catalogue.ContainsKey(d.Resource) || !Valid(d.Minimum)
                    || !Valid(d.Target) || !Valid(d.Maximum) || d.Minimum > d.Target || d.Target > d.Maximum
                    || d.SourceHex is { } source && (source == d.Hex || !ValidHex(key, source))
                    || !Valid(d.RestoreTo) || d.RestoreTo > d.Maximum || !Valid(d.Construction) || !Valid(d.FundingShortfall)
                    || d.DeadlineHour is { } due && !Valid(due)
                    || d.RequestedHour is { } requested && !Valid(requested)
                    || !Enum.IsDefined(d.Routing) || !Valid(d.SafetyStock)))
                throw new InvalidDataException($"Invalid supply infrastructure on {key}.");
            var carriers = new HashSet<Guid>();
            foreach (var s in b.Surface)
            {
                if (s == null || s.Id == Guid.Empty || !ids.Add(s.Id) || !ValidHex(key, s.Origin)
                    || !ValidHex(key, s.Hex) || s.Origin == s.Hex || !Valid(s.RetryHour)
                    || s.Region != (ulong)HexGrid.Region(new H3Index(s.Hex), Fingerprints[key].RegionResolution)
                    || s.Priority is < 0 or > 4 || !Enum.IsDefined(s.Routing) || s.Ports == null || s.Ports.Length is not (0 or 2)
                    || s.Ports.Length > 0 && (key != "earth" || RiverDataset == null
                        || s.Ports.Any(p => p == null || !ValidHex(key, p.Hex) || p.Hex == s.Hex
                            || p.Hex == s.Origin || p.Land < 0 || p.Water < 0 || p.Water == p.Land)
                        || s.Ports[0].Hex == s.Ports[1].Hex)
                    || (uint)s.Leg > s.Ports.Length
                    || s.UnloadHour is { } time && (!Valid(time) || s.Collecting || s.RoverId == null)
                    || s.RoverId == null && (s.Leg == 0 || s.Collecting)
                    || s.RoverId != null && (!Guid.TryParse(s.RoverId, out var carrier)
                        || carrier == Guid.Empty || !carriers.Add(carrier))
                    || s.Rescue is { } rescue && (s.RoverId == null || s.UnloadHour != null
                        || !ValidHex(key, rescue.Hex) || rescue.Part < 0
                        || rescue.RepairUntil is { } end && (rescue.Destroyed || !Valid(end) || rescue.ReplacementId != null)
                        || rescue.ReplacementId is { } spare && (!Guid.TryParse(spare, out var replacement)
                            || replacement == Guid.Empty || !carriers.Add(replacement)))
                    || b.At(s.Hex)?.Holds.GetValueOrDefault(s.Id) is not { Inputs.Count: 0 } destination
                    || (s.EquipmentId == null) != (destination.Outputs.Count > 0)
                    || destination.Outputs.Values.Any(n => n <= 0))
                    throw new InvalidDataException($"Invalid surface shipment on {key}.");

                var buffered = s.Collecting || s.RoverId == null;
                var pickup = b.At(s.Pickup())?.Holds.GetValueOrDefault(s.Id);
                if (buffered ? pickup == null || pickup.Outputs.Count != 0 || !Equal(pickup.Inputs, destination.Outputs)
                    : pickup != null)
                    throw new InvalidDataException($"Inconsistent reserved surface cargo on {key}.");
                for (int i = 0; i < s.Ports.Length; i++)
                {
                    if (i == s.Leg - 1) continue; // Already checked as pickup.
                    var hold = b.At(s.Ports[i].Hex)?.Holds.GetValueOrDefault(s.Id);
                    if (i < s.Leg ? hold != null : hold == null || hold.Inputs.Count != 0
                        || !Equal(hold.Outputs, destination.Outputs))
                        throw new InvalidDataException($"Invalid port capacity on {key}.");
                }
            }
        }
    }

    private void ValidateCargoFlight(Shipment s, HashSet<Guid> vehicles, HashSet<Guid> reserved, bool receipt)
    {
        var f = s.Flight!;
        var ground = f.Phase <= CargoPhase.Ready;
        var expected = f.Phase switch
        {
            CargoPhase.Delivered or CargoPhase.Lost => ShipmentStage.Delivered,
            CargoPhase.Landed => ShipmentStage.AwaitingStorage,
            CargoPhase.Flying or CargoPhase.Orbit => ShipmentStage.InTransit,
            _ => ShipmentStage.Scheduled
        };
        if (s.Terminal != null || s.AutomaticContract || s.Handling != null || !Enum.IsDefined(f.Phase) || s.Stage != expected
            || receipt != (expected == ShipmentStage.Delivered) || s.Source == null || s.Destination == null
            || s.Source == s.Destination || !ValidHex(s.Destination, f.OriginalTarget)
            || !ValidHex(s.Source, s.Origin) || !ValidHex(s.Destination, s.Hex)
            || !vehicles.Add(f.LauncherId) || !double.IsFinite(f.LastHour) || f.LastHour < 0 || f.LastHour > GameTimeHours
            || !double.IsFinite(f.WorkHours) || f.WorkHours < 0 || f.MissedWindows < 0
            || !double.IsFinite(s.Cost) || s.Cost <= 0 || !double.IsFinite(s.DeltaV) || s.DeltaV <= 0
            || !double.IsFinite(s.Departure) || !double.IsFinite(s.Arrival) || s.Departure < 0 || s.Arrival < s.Departure
            || !ground && s.Departure > GameTimeHours || f.Phase == CargoPhase.Lost && !f.Emergency
            || f.ReserveMps is not (>= 0 and <= 300) || f.Emergency && f.Phase < CargoPhase.Landed
            || !Bodies.TryGetValue(s.Source, out var source) || source.Equipment == null
            || source.Equipment.Find(u => u?.Id == f.LauncherId) is not { Kind: EquipmentKind.Launcher } unit
            || source.Site(unit.Hex) != s.Origin || source.At(s.Origin) is not { } store
            || unit.Status != (ground ? EquipmentStatus.Reserved : EquipmentStatus.Flown)
            || !source.Launchers.Any(l => l.Id == f.LauncherId && l.PayloadPartId == null && l.Launched != ground)
            || Body(s.Destination).At(s.Hex) is not { } destination
            || receipt && destination.Holds.ContainsKey(s.Id)
            || f.Emergency && Body(s.Destination).Losses?.ContainsKey(s.Id) != true
            || ground && s.Hex != f.OriginalTarget
            || s.Manifest == null || (s.Manifest.Count == 0) != (f.Phase == CargoPhase.Lost)
            || s.Manifest.Any(p => !Resources.Catalogue.TryGetValue(p.Key, out var def) || !def.Valid(p.Value) || p.Value <= 0)
            || Inventory.Mass(s.Manifest) > 2000 || Inventory.Volume(s.Manifest) > 4000
            || ground && GroundPhase(f.WorkHours, LoadingHours(s.Manifest)) != f.Phase
            || !f.Emergency && (f.WorkHours > 6 + LoadingHours(s.Manifest)
                || (f.Phase >= CargoPhase.Ready) != (f.WorkHours == 6 + LoadingHours(s.Manifest))))
            throw new InvalidDataException("Invalid agency cargo flight.");
        if (ground) reserved.Add(f.LauncherId);
        var hold = store.Holds.GetValueOrDefault(s.Id);
        if (f.Issued ? hold != null : f.WorkHours != 0 || hold == null || hold.Outputs.Count != 0
            || !PadInputs(s.Manifest).OrderBy(p => p.Key).SequenceEqual(hold.Inputs.OrderBy(p => p.Key)))
            throw new InvalidDataException("Invalid launch store reservation.");
    }

    private Dictionary<string, double> ValidateTerminalOrder(Shipment s, Terminal kind, bool first)
    {
        var (resource, amount) = s.Manifest.Single();
        var def = Resources.Catalogue[resource];
        if (TerminalQueueVersion == 0)
        {
            if (s.Handling != null || s.Stage > ShipmentStage.AwaitingStorage || !Limits(kind, 3).Fits(def, amount))
                throw new InvalidDataException("Invalid legacy terminal queue.");
            return s.Manifest;
        }
        if (s.Handling is not { } h || h.Level is < 0 or > 3 || !Enum.IsDefined(h.Access)
            || h.Access == TerminalAccess.Unavailable || !double.IsFinite(h.LastHour)
            || h.LastHour < s.Departure || h.LastHour > GameTimeHours
            || !(h.Fraction >= 0 && h.Fraction < 1) || h.Fraction != 0 && def.Unit != "units"
            || h.Access is TerminalAccess.Civilian or TerminalAccess.Founding && h.Level != 0
            || h.Access == TerminalAccess.Founding && (kind != Terminal.Rail || s.Hex != Body("earth").Depot.Hex)
            || h.Access == TerminalAccess.Agency && (h.Level == 0 ||
                !Terminals.Any(t => t.Kind == kind && t.Hex == s.Hex && t.Level >= h.Level)))
            throw new InvalidDataException("Invalid terminal handling terms.");
        var capacity = Limits(kind, h.Level);
        if (!capacity.Fits(def, amount)) throw new InvalidDataException("Incompatible terminal load.");
        if (h.Buffer is not { } buffer)
        {
            if (h.Fraction != 0 || s.Stage != ShipmentStage.Scheduled &&
                (s.Stage != ShipmentStage.WaitingForBuffer || first || h.LastHour < s.Arrival))
                throw new InvalidDataException("Invalid terminal waiting order.");
            return s.Manifest;
        }
        if (!first || h.LastHour < s.Arrival
            || s.Stage is not (ShipmentStage.Unloading or ShipmentStage.AwaitingStorage or ShipmentStage.AwaitingService)
            || s.Stage == ShipmentStage.AwaitingService && h.Access != TerminalAccess.Agency
            || !buffer.Valid() || buffer.Hex != s.Hex || buffer.MaxKg != capacity.Kg
            || buffer.MaxLitres != capacity.Litres || buffer.Storage != capacity.Storage
            || !buffer.Accessible || buffer.CapacityFraction != 1 || buffer.Holds.Count != 0
            || buffer.Stock.Count != 1 || !buffer.Stock.TryGetValue(resource, out var left)
            || left <= 0 || left > amount
            || amount - left + h.Fraction > (h.LastHour - s.Arrival) * capacity.UnitsPerHour(def) + 1e-7)
            throw new InvalidDataException("Invalid terminal buffer or unloading progress.");
        return buffer.Stock;
    }
}

using H3;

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
                || !Valid(p.MaximumCost) || !Valid(p.MinimumInterval) || !Valid(p.SafetyStock)))
            throw new InvalidDataException("Invalid freight configuration.");
        var ids = new HashSet<Guid>();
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
            if (s.Terminal is { } terminal)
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
            var destination = Body(s.Destination);
            var target = destination.At(s.Hex);
            if (s.Terminal != null)
            {
                var receivers = destination.Local(s.Hex).Where(store => store.Holds.ContainsKey(s.Id)).ToArray();
                if (target == null || receivers.Length != 1)
                    throw new InvalidDataException("Missing or duplicate terminal reservation.");
                target = receivers[0];
            }
            if (target != null && target.Holds.TryGetValue(s.Id, out var incoming)
                ? incoming.Inputs.Count != 0 || !Equal(incoming.Outputs, expected)
                : s.Terminal != null || s.Manifest.GetValueOrDefault("module") < 1)
                throw new InvalidDataException("Missing reserved cargo capacity.");
        }

        foreach (var (key, b) in Bodies)
        {
            if (b.Warehouses == null || b.Losses == null || b.Recovery == null
                || b.Warehouses.Any(p => p.Value == null || !p.Value.Valid() || !ValidHex(key, p.Value.Hex))
                || b.SuspendedCrews == null || b.SuspendedCrews.Any(h => b.At(h) == null)
                || b.Recovery.Any(r => r == null || r.Installation == Guid.Empty || !Enum.IsDefined(r.Kind) || r.Kind == RecoveryKind.Legacy
                    || !Valid(r.RemainingHours) || r.RequiredEquipment != null && !Resources.Catalogue.ContainsKey(r.RequiredEquipment)
                    || !ValidHex(key, r.Hex) || !Valid(r.ReadyHour)
                    || r.Materials == null || r.Materials.Any(p => !Resources.Catalogue.TryGetValue(p.Key, out var d)
                        || !d.Valid(p.Value)))
                || b.Depot.Hex != 0 && !ValidHex(key, b.Depot.Hex) || b.Outposts.Keys.Any(h => !ValidHex(key, h))
                || b.Grid == null || b.Grid.Batteries == null || b.Grid.Links == null || b.Grid.Priorities == null
                || b.Grid.Batteries.Any(p => !ValidHex(key, p.Key) || p.Value is not { } cell
                    || !Valid(cell.MaxKw) || !Valid(cell.CapacityKwh) || !Valid(cell.EnergyKwh)
                    || cell.EnergyKwh > cell.CapacityKwh || !(cell.Efficiency > 0 && cell.Efficiency <= 1))
                || b.Grid.Links.Any(l => l == null || !ValidHex(key, l.A) || !ValidHex(key, l.B)
                    || !Valid(l.MaxKw) || !Valid(l.Loss) || l.Loss >= 1 || l.A == l.B)
                || b.Deposits == null || b.Deposits.Any(p => !ValidHex(key, p.Key) || p.Value == null
                    || p.Value.Survey is < 0 or > 2 || p.Value.OreGrade is < 1 or > 100
                    || !Valid(p.Value.OreKg) || !Valid(p.Value.IceKg) || !Valid(p.Value.RegolithKg))
                || b.Orders == null || b.Orders.Any(p => p.Value is not { } order || order.Id != p.Key
                    || (uint)order.RecipeIndex >= Recipe.Catalogue.Length || !Valid(order.Hours)
                    || !Enum.IsDefined(order.Stage) || order.Buffer == null ||
                    (order.Stage switch
                    {
                        ProductionStage.InProgress or ProductionStage.Interrupted => !Equal(order.Buffer, Recipe.Catalogue[order.RecipeIndex].Inputs),
                        ProductionStage.AwaitingPutaway => !Equal(order.Buffer, Recipe.Catalogue[order.RecipeIndex].Outputs),
                        _ => order.Buffer.Count != 0
                    }))
                || b.Surface == null || b.Surface.Any(s => s == null || !ValidHex(key, s.Origin)
                    || !ValidHex(key, s.Hex) || !Valid(s.RetryHour) || s.UnloadHour is { } time && !Valid(time)
                    || b.At(s.Hex)?.Holds.ContainsKey(s.Id) != true)
                || b.Demands == null || b.Demands.Any(d => d == null || !ValidHex(key, d.Hex)
                    || d.Resource == null || !Resources.Catalogue.ContainsKey(d.Resource) || !Valid(d.Minimum)
                    || !Valid(d.Target) || !Valid(d.Maximum) || d.Minimum > d.Target || d.Target > d.Maximum
                    || !Valid(d.SafetyStock)))
                throw new InvalidDataException($"Invalid supply infrastructure on {key}.");

            var lots = b.Recovery.Select(r => r.Lot).ToHashSet();
            if (b.CollectedLots == null || b.Technicians == null
                || b.CollectedLots.Any(l => l == null || l.Installation == Guid.Empty || !Enum.IsDefined(l.Kind)
                    || l.Kind is RecoveryKind.Legacy or RecoveryKind.Salvage)
                || lots.Count != b.Recovery.Count || lots.Overlaps(b.CollectedLots)
                || b.Technicians.Any(p => b.At(p.Key) == null || p.Value == null || p.Value.Id == Guid.Empty
                    || !Valid(p.Value.HoursWorked) || p.Value.Assignment is { } assignment
                        && (b.SuspendedCrews.Contains(p.Key)
                            || !b.Recovery.Any(r => r.Hex == p.Key && r.Lot == assignment && r.RemainingHours > 0)))
                || b.Technicians.Values.Select(t => t.Id).Distinct().Count() != b.Technicians.Count)
                throw new InvalidDataException($"Invalid recovery allocation on {key}.");

            // Older v10 work may lack a location until the first simulation tick.
            var holds = b.Inventories().SelectMany(s => s.Holds).ToLookup(h => h.Key, h => h.Value);
            foreach (var order in b.Orders.Values)
            {
                var recipe = Recipe.Catalogue[order.RecipeIndex];
                var lines = holds[order.Id];
                var outputs = lines.Where(h => h.Outputs.Count > 0).ToArray();
                var ready = order.Stage == ProductionStage.Ready;
                if (order.Hex != 0 && !ValidHex(key, order.Hex)
                    || lines.Any(h => h.Inputs.Keys.Any(k => !recipe.Inputs.ContainsKey(k)))
                    || outputs.Length > 1 || outputs.Any(h => !Equal(h.Outputs, recipe.Outputs))
                    || ready && (outputs.Length != 1
                        || recipe.Inputs.Any(p => Math.Abs(lines.Sum(h => h.Inputs.GetValueOrDefault(p.Key)) - p.Value) > 1e-9))
                    || !ready && lines.Any(h => h.Inputs.Count > 0)
                    || order.Stage is ProductionStage.Completed or ProductionStage.Cancelled && lines.Any())
                    throw new InvalidDataException($"Inconsistent production reservations on {key}.");
            }
        }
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

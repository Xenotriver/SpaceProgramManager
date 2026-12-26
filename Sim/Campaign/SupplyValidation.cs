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

        if (Terminals == null || Terminals.Any(t => t == null || !ValidHex("earth", t.Hex)
                || !Enum.IsDefined(t.Kind) || t.Level is < 1 or > 3 || !Valid(t.ServicedUntil))
            || NextShipment < 0 || Shipments == null || Delivered == null || Delivered.Any(s => s == null) || FreightProfiles == null
            || FreightProfiles.Any(p => p == null || p.Source == null || p.Destination == null || p.Resource == null
                || !Bodies.ContainsKey(p.Source) || p.Source == p.Destination || !ValidHex(p.Destination, p.Hex)
                || !Resources.Catalogue.TryGetValue(p.Resource, out var d) || !d.Valid(p.Quantity) || p.Quantity == 0
                || !Valid(p.MaximumCost) || !Valid(p.MinimumInterval) || !Valid(p.SafetyStock)))
            throw new InvalidDataException("Invalid freight configuration.");
        var ids = new HashSet<Guid>();
        foreach (var s in Shipments)
        {
            if (s == null || s.Source == null || s.Destination == null || s.Id == Guid.Empty || !ids.Add(s.Id)
                || !Enum.IsDefined(s.Stage) || s.Stage == ShipmentStage.Delivered || !Valid(s.Departure) || !Valid(s.Arrival) || s.Departure > s.Arrival
                || !Valid(s.Cost) || !Valid(s.DeltaV) || !ValidHex(s.Destination, s.Hex)
                || s.Manifest == null || s.Manifest.Count == 0 || s.Manifest.Any(p =>
                    !Resources.Catalogue.TryGetValue(p.Key, out var def) || !def.Valid(p.Value) || p.Value <= 0))
                throw new InvalidDataException("Invalid cargo manifest.");
            if (s.Terminal is { } terminal)
            {
                if (!Enum.IsDefined(terminal) || s.Source != "market" || s.Destination != "earth")
                    throw new InvalidDataException("Invalid market delivery.");
            }
            else if (!Bodies.TryGetValue(s.Source, out var source) || s.Source == s.Destination
                || s.Origin != source.Depot.Hex || s.Stage == ShipmentStage.Scheduled &&
                    (!source.Depot.Holds.TryGetValue(s.Id, out var hold) || !Equal(hold.Inputs, s.Manifest)))
                throw new InvalidDataException("Missing reserved freight.");
            var target = Body(s.Destination).At(s.Hex);
            if (target != null && target.Holds.TryGetValue(s.Id, out var incoming)
                ? !Equal(incoming.Outputs, s.Manifest) : s.Terminal != null || s.Manifest.GetValueOrDefault("module") < 1)
                throw new InvalidDataException("Missing reserved cargo capacity.");
        }

        foreach (var (key, b) in Bodies)
        {
            if (b.Warehouses == null || b.Losses == null || b.Recovery == null
                || b.Warehouses.Any(p => p.Value == null || !p.Value.Valid() || !ValidHex(key, p.Value.Hex))
                || b.Recovery.Any(r => r == null || !ValidHex(key, r.Hex) || !Valid(r.ReadyHour)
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
                        ProductionStage.InProgress => !Equal(order.Buffer, Recipe.Catalogue[order.RecipeIndex].Inputs),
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
        }
    }
}

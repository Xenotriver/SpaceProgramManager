using System.Text.Json.Serialization;

namespace Sim.Campaign;

[Flags]
public enum StorageKind { General = 1, Bulk = 2, Liquid = 4, Gas = 8, Cryogenic = 16, Equipment = 32, All = 63 }

public sealed record ResourceDefinition(string Unit, double Kg, double Litres, StorageKind Storage,
    double Recovery = .8)
{
    public bool Valid(double amount) => double.IsFinite(amount) && amount >= 0
        && (Unit != "units" || Math.Truncate(amount) == amount);

    public string Format(double value) => Unit == "units" ? $"{value:N0} units"
        : value < 1000 ? $"{value:N2} {Unit}" : $"{value / 1000:N2} {(Unit == "kg" ? "t" : "kL")}";
}

public static class Resources
{
    // Gas quantities use litres at 0 C and 101.325 kPa. Storage volumes are compressed.
    public static readonly IReadOnlyDictionary<string, ResourceDefinition> Catalogue =
        new Dictionary<string, ResourceDefinition>
        {
            ["regolith"] = new("kg", 1, .7, StorageKind.Bulk),
            ["feed"] = new("kg", 1, 1, StorageKind.Bulk),
            ["product"] = new("kg", 1, 1, StorageKind.General),
            ["samples"] = new("kg", 1, 1, StorageKind.General),
            ["ore"] = new("kg", 1, .5, StorageKind.Bulk),
            ["ice"] = new("kg", 1, 1.1, StorageKind.Bulk),
            ["minerals"] = new("kg", 1, .6, StorageKind.Bulk),
            ["metals"] = new("kg", 1, .2, StorageKind.General),
            ["refined_metals"] = new("kg", 1, .15, StorageKind.General),
            ["electronics"] = new("kg", 1, 2, StorageKind.General, .5),
            ["composites"] = new("kg", 1, .8, StorageKind.General),
            ["chemicals"] = new("kg", 1, 1, StorageKind.General),
            ["radioactives"] = new("kg", 1, .2, StorageKind.General),
            ["glass"] = new("kg", 1, .4, StorageKind.General),
            ["water"] = new("L", 1, 1, StorageKind.Liquid),
            ["oxygen"] = new("L", .001429, .005, StorageKind.Gas | StorageKind.Cryogenic, 0),
            ["hydrogen"] = new("L", .00009, .005, StorageKind.Gas | StorageKind.Cryogenic, 0),
            ["methane"] = new("L", .000717, .005, StorageKind.Gas | StorageKind.Cryogenic, 0),
            ["co2_scrubbed"] = new("L", .001977, .005, StorageKind.Gas, 0),
            ["food"] = new("kg", 1, 2, StorageKind.General, .2),
            ["components"] = new("units", 2, 4, StorageKind.Equipment),
            ["spare_parts"] = new("units", 1, 2, StorageKind.Equipment),
            ["module"] = new("units", 250, 800, StorageKind.Equipment)
        };
}

public sealed record Reservation(Dictionary<string, double> Inputs, Dictionary<string, double> Outputs);

/// <summary>Stock and capacity holds are independent. Issuing stock frees physical space.</summary>
public sealed class Inventory
{
    internal MaterialLedger? Log { get; set; }
    internal Guid? Installation { get; set; }
    internal MaterialLocation Location => new(MaterialPlace.Store, Hex, Installation);
    public ulong Hex { get; set; }
    public StorageKind Storage { get; init; } = StorageKind.All;
    public double? MaxKg { get; init; }
    public double? MaxLitres { get; init; } = 10000;
    public double CapacityFraction { get; set; } = 1;
    public bool Accessible { get; set; } = true;
    public Dictionary<string, double> Stock { get; init; } = new();
    public Dictionary<Guid, Reservation> Holds { get; init; } = new();

    public double Available(string id) => !Accessible ? 0 : AvailableIgnoringAccess(id);
    internal double AvailableIgnoringAccess(string id) => Stock.GetValueOrDefault(id)
        - Holds.Values.Sum(r => r.Inputs.GetValueOrDefault(id));

    public static double Mass(Dictionary<string, double> items) =>
        items.Sum(p => Resources.Catalogue[p.Key].Kg * p.Value);
    public static double Volume(Dictionary<string, double> items) =>
        items.Sum(p => Resources.Catalogue[p.Key].Litres * p.Value);

    [JsonIgnore] public double Occupied => Volume(Stock);
    [JsonIgnore] public double Reserved => Holds.Values.Sum(r => Volume(r.Outputs));

    private bool Compatible(Dictionary<string, double> items) => items != null && items.All(p =>
        Resources.Catalogue.TryGetValue(p.Key, out var def) && (def.Storage & Storage) != 0 && def.Valid(p.Value));

    // A transfer can split an exactly full store between stock and a shrinking
    // hold across hundreds of ticks. Allow for floating point summation error.
    private static bool Exceeds(double load, double? limit) =>
        limit is { } cap && load - cap > cap * 1e-12;

    [JsonIgnore] public double? FreeLitres => MaxLitres is double max
        ? Math.Max(0, max * CapacityFraction - Occupied - Reserved) : null;

    internal bool CanReceive => Accessible && Fits([]);

    internal double ReceivingLimit(ResourceDefinition resource)
    {
        if (!CanReceive || (Storage & resource.Storage) == 0) return 0;
        var limit = (FreeLitres ?? double.PositiveInfinity) / resource.Litres;
        if (MaxKg is { } kg)
        {
            var free = kg - Mass(Stock) - Holds.Values.Sum(h => Mass(h.Outputs));
            limit = Math.Min(limit, free / resource.Kg);
        }
        return Math.Max(0, limit);
    }

    private bool Fits(Dictionary<string, double> extra) =>
        !Exceeds(Occupied + Reserved + Volume(extra), MaxLitres * CapacityFraction)
        && !Exceeds(Mass(Stock) + Holds.Values.Sum(r => Mass(r.Outputs)) + Mass(extra), MaxKg);

    public bool Valid() => Stock != null && Holds != null && Compatible(Stock)
        && (MaxKg == null || double.IsFinite(MaxKg.Value) && MaxKg >= 0)
        && (MaxLitres == null || double.IsFinite(MaxLitres.Value) && MaxLitres >= 0)
        && Holds.All(p => p.Key != Guid.Empty && p.Value != null && Compatible(p.Value.Inputs)
            && Compatible(p.Value.Outputs))
        && Holds.Values.SelectMany(r => r.Inputs).GroupBy(p => p.Key)
            .All(g => Stock.GetValueOrDefault(g.Key) >= g.Sum(p => p.Value))
        && CapacityFraction is >= 0 and <= 1
        && !Exceeds(Occupied + Reserved, MaxLitres)
        && !Exceeds(Mass(Stock) + Holds.Values.Sum(r => Mass(r.Outputs)), MaxKg);

    internal bool CanReserveCapacity(Dictionary<string, double> outputs) =>
        Accessible && Compatible(outputs) && Fits(outputs);

    public bool Reserve(Guid order, Dictionary<string, double> inputs, Dictionary<string, double> outputs)
    {
        if (order == Guid.Empty || !Compatible(inputs) || !CanReserveCapacity(outputs)
            || inputs.Any(p => p.Value <= 0 || Available(p.Key) < p.Value)) return false;
        if (!Holds.TryAdd(order, new(new(inputs), new(outputs)))) return false;
        foreach (var (id, amount) in inputs) Log?.Move(id, amount, "Reserved", Location, Location, order);
        return true;
    }

    public bool Release(Guid order)
    {
        if (!Holds.Remove(order, out var hold)) return false;
        foreach (var (id, amount) in hold.Inputs) Log?.Move(id, amount, "Released", Location, Location, order);
        return true;
    }

    public bool Issue(Guid order, out Dictionary<string, double> cargo, MaterialLocation? destination = null)
    {
        cargo = [];
        if (!Accessible || !Holds.TryGetValue(order, out var hold) || hold.Inputs.Count == 0) return false;
        foreach (var (id, amount) in hold.Inputs)
        {
            Stock[id] -= amount;
            Log?.Move(id, amount, "Issued", Location, destination ?? new(MaterialPlace.Consumed, Hex), order);
        }
        cargo = hold.Inputs;
        Holds[order] = hold with { Inputs = [] };
        return true;
    }

    public bool Receive(Guid order, MaterialLocation? source = null)
    {
        if (!Accessible || !Holds.TryGetValue(order, out var hold) || hold.Inputs.Count > 0 || !Fits([]))
            return false;
        foreach (var (id, amount) in hold.Outputs)
        {
            Stock[id] = Stock.GetValueOrDefault(id) + amount;
            Log?.Move(id, amount, "Received", source ?? new(MaterialPlace.External, Hex), Location, order);
        }
        return Release(order);
    }

    /// <summary>Move physical cargo and reduce the matching incoming hold in one operation.
    /// A loss of usable capacity can strand the rest of the batch in the terminal.</summary>
    internal double Unload(Guid order, Inventory buffer, string resource, double work, out bool blocked)
    {
        blocked = true;
        if (!Accessible || !buffer.Accessible || !Holds.TryGetValue(order, out var hold)
            || hold.Inputs.Count != 0 || hold.Outputs.Count != 1
            || !hold.Outputs.TryGetValue(resource, out var pending) || pending != buffer.Available(resource))
            return 0;
        var def = Resources.Catalogue[resource];
        if ((Storage & def.Storage) == 0) return 0;
        var room = pending;
        if (MaxLitres is { } litres) room = Math.Min(room, (litres * CapacityFraction - Occupied) / def.Litres);
        if (MaxKg is { } kg) room = Math.Min(room, (kg - Mass(Stock)) / def.Kg);
        // Avoid leaving a rounding residue when the last unit fits exactly.
        if (room > 0 && pending - room < 1e-9) room = pending;
        if (def.Unit == "units") room = Math.Floor(room);
        if (room <= 0) return 0;
        var amount = Math.Min(room, work);
        blocked = amount == room && room < pending;
        if (amount <= 0) return 0;
        Stock[resource] = Stock.GetValueOrDefault(resource) + amount;
        Log?.Move(resource, amount, "Unloaded", new(MaterialPlace.Terminal, Hex), Location, order);
        if (amount == pending)
        {
            buffer.Stock.Remove(resource);
            Release(order);
        }
        else
        {
            buffer.Stock[resource] = hold.Outputs[resource] = pending - amount;
        }
        return amount;
    }

    public bool TryChange(IEnumerable<KeyValuePair<string, double>> changes, string reason = "Stock change",
        Guid? order = null, MaterialLocation? source = null, ulong? receivingHex = null)
    {
        if (!Accessible) return false;
        var next = new Dictionary<string, double>(Stock);
        foreach (var (key, delta) in changes)
        {
            if (delta < 0 && next.GetValueOrDefault(key) + delta < Stock.GetValueOrDefault(key) - Available(key)) return false;
            next[key] = next.GetValueOrDefault(key) + delta;
        }
        // Let operators free physical space even if damage has stranded existing holds.
        if (!Compatible(next)) return false;
        var volume = Volume(next);
        if (volume > Occupied && Exceeds(volume + Reserved, MaxLitres * CapacityFraction) ||
            Exceeds(Mass(next) + Holds.Values.Sum(r => Mass(r.Outputs)), MaxKg)) return false;
        foreach (var (key, value) in next)
        {
            var delta = value - Stock.GetValueOrDefault(key);
            Stock[key] = value;
            if (delta > 0) Log?.Move(key, delta, reason, source ?? new(MaterialPlace.External, Hex),
                Location with { Hex = receivingHex ?? Hex }, order);
            if (delta < 0) Log?.Move(key, -delta, reason, Location, new(MaterialPlace.Consumed, Hex), order);
        }
        return true;
    }
}

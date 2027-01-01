using System.Text.Json.Serialization;

namespace Sim.Campaign;

public enum MaterialReason
{
    Adjustment, Construction, Maintenance, Manufacturing, Fuel, Transfer, Loss, Dismantle,
    Recovery, Market, Freight, Surface, Extraction, Processing, Cancellation, Contract, Event, Terminal, Atmosphere
}

// Delta is signed from the perspective of the stationary store. The opposite
// endpoint may be a vehicle, an installation, a dock or an external provider.
public readonly record struct MaterialMovement(double Hour, MaterialReason Reason, string Resource,
    double Delta, ulong Hex, Guid? Warehouse, Guid? Order, ulong OtherHex, Guid? Installation);

public sealed class MaterialBalance
{
    public double Opening { get; set; }
    public double Received { get; set; }
    public double Issued { get; set; }
    public double Lost { get; set; }
    [JsonIgnore] public double Expected => Opening + Received - Issued - Lost;
}

public sealed class MaterialLedger
{
    public const int Limit = 256;
    public Queue<MaterialMovement> History { get; init; } = [];
    public Dictionary<string, MaterialBalance> Balances { get; init; } = [];
    internal AgencyCampaign? Agency { get; set; }
    internal double StepHour { get; set; }

    internal void Record(Inventory store, string resource, double delta, MaterialReason reason,
        Guid? order = null, ulong otherHex = 0, Guid? installation = null)
    {
        if (delta == 0) return;
        if (!Balances.TryGetValue(resource, out var balance)) Balances.Add(resource, balance = new());
        if (delta > 0) balance.Received += delta;
        else if (reason == MaterialReason.Loss) balance.Lost -= delta;
        else balance.Issued -= delta;
        if (History.Count == Limit) History.Dequeue();
        History.Enqueue(new(Math.Max(StepHour, Agency?.GameTimeHours ?? 0), reason, resource,
            delta, store.Hex, store.Warehouse, order, otherHex, installation));
    }

    internal bool Valid(AgencyCampaign agency, string key)
    {
        static bool Quantity(double n) => n >= 0 && double.IsFinite(n);
        return History is { Count: <= Limit } && Balances != null && Balances.All(p =>
            Resources.Catalogue.ContainsKey(p.Key) && p.Value is {} b && Quantity(b.Opening)
            && Quantity(b.Received) && Quantity(b.Issued) && Quantity(b.Lost) && double.IsFinite(b.Expected))
            && History.All(m => Quantity(m.Hour) && Enum.IsDefined(m.Reason) && m.Resource != null
                && Resources.Catalogue.TryGetValue(m.Resource, out var def) && def.Valid(Math.Abs(m.Delta))
                && m.Delta != 0 && Balances.ContainsKey(m.Resource) && (m.Hex == 0 || agency.ValidHex(key, m.Hex))
                && (m.OtherHex == 0 || (m.Reason == MaterialReason.Freight
                    ? agency.Bodies.Keys.Any(body => agency.ValidHex(body, m.OtherHex))
                    : agency.ValidHex(key, m.OtherHex)))
                && m.Order != Guid.Empty && m.Installation != Guid.Empty && m.Warehouse != Guid.Empty);
    }
}

public sealed partial class AgencyCampaign
{
    internal void BindLedgers()
    {
        foreach (var body in Bodies.Values)
        {
            var ledger = body.Ledger;
            ledger.Agency = this;
            body.Depot.Ledger = ledger;
            foreach (var store in body.Outposts.Values) store.Ledger = ledger;
            foreach (var (id, store) in body.Warehouses)
            {
                store.Ledger = ledger;
                store.Warehouse = id;
            }
            // Earlier v10 roots have no history. Only stationary stores seed the opening balance.
            if (ledger.Balances.Count != 0) continue;
            foreach (var store in body.Inventories())
                foreach (var (resource, amount) in store.Stock)
                {
                    if (!ledger.Balances.TryGetValue(resource, out var balance))
                        ledger.Balances.Add(resource, balance = new());
                    balance.Opening += amount;
                }
        }
    }
}

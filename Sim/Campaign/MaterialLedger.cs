using System.Text.Json.Serialization;

namespace Sim.Campaign;

public enum MaterialPlace { Store, Vehicle, Freight, Terminal, Batch, Recovery, External, Consumed, Lost }
public readonly record struct MaterialLocation(MaterialPlace Place, ulong Hex, Guid? Installation = null, string? Body = null);
public sealed record MaterialEntry(double Hour, string Resource, double Amount, string Reason,
    MaterialLocation From, MaterialLocation To, Guid? Order);

public sealed class MaterialBalance
{
    public double Opening { get; set; }
    public double Received { get; set; }
    public double Used { get; set; }
    public double Lost { get; set; }
    [JsonIgnore] public double Expected => Opening + Received - Used - Lost;
}

public sealed class MaterialLedger
{
    public const int Limit = 512;
    public Queue<MaterialEntry> History { get; init; } = new();
    public Dictionary<string, MaterialBalance> Balances { get; init; } = [];
    internal AgencyCampaign? Agency { get; set; }

    internal void Move(string resource, double amount, string reason, MaterialLocation from,
        MaterialLocation to, Guid? order = null)
    {
        if (amount <= 0) return;
        if (!Balances.TryGetValue(resource, out var balance)) Balances.Add(resource, balance = new());
        if (from.Place == MaterialPlace.External) balance.Received += amount;
        if (to.Place is MaterialPlace.Consumed or MaterialPlace.External) balance.Used += amount;
        if (to.Place == MaterialPlace.Lost) balance.Lost += amount;
        if (History.Count == Limit) History.Dequeue();
        History.Enqueue(new(Agency?.GameTimeHours ?? 0, resource, amount, reason, from, to, order));
    }

    internal bool Valid(double hour)
    {
        static bool Quantity(double n) => double.IsFinite(n) && n >= 0;
        static bool Location(MaterialLocation p) => Enum.IsDefined(p.Place) && p.Installation != Guid.Empty
            && p.Body is null or "earth" or "moon" or "mars";
        return History is { Count: <= Limit } && Balances != null
            && Balances.All(p => Resources.Catalogue.ContainsKey(p.Key) && p.Value is { } b
                && Quantity(b.Opening) && Quantity(b.Received) && Quantity(b.Used) && Quantity(b.Lost)
                && double.IsFinite(b.Expected))
            && History.All(e => e != null && Quantity(e.Hour) && e.Hour <= hour
                && e.Resource != null && Balances.ContainsKey(e.Resource) && e.Amount > 0
                && Resources.Catalogue[e.Resource].Valid(e.Amount) && e.Order != Guid.Empty
                && !string.IsNullOrWhiteSpace(e.Reason) && e.Reason.Length <= 80
                && Location(e.From) && Location(e.To));
    }
}

public sealed record MaterialPosition(MaterialLocation Location, double Physical, double Free, double Reserved,
    Guid? Order = null);

public sealed partial class AgencyBodyState
{
    public MaterialLedger? Ledger { get; set; }

    internal Inventory Track(Inventory store, Guid? installation = null)
    {
        store.Log = Ledger;
        store.Installation = installation;
        return store;
    }
}

public sealed partial class AgencyCampaign
{
    internal void BindLedgers()
    {
        foreach (var (key, body) in Bodies)
        {
            // Old v10 saves have no audit trail. Include only physical stock at migration.
            if (body.Ledger == null)
            {
                body.Ledger = new();
                foreach (var id in Resources.Catalogue.Keys)
                {
                    var opening = Positions(key, id).Sum(p => p.Physical);
                    if (opening > 0) body.Ledger.Balances[id] = new() { Opening = opening };
                }
            }
            body.Ledger.Agency = this;
            body.Track(body.Depot);
            foreach (var store in body.Outposts.Values) body.Track(store);
            foreach (var (id, store) in body.Warehouses) body.Track(store, id);
        }
    }

    public IEnumerable<MaterialPosition> Positions(string key, string resource)
    {
        var body = Body(key);
        foreach (var store in body.Inventories())
        {
            var stock = store.Stock.GetValueOrDefault(resource);
            var held = store.Holds.Values.Sum(h => h.Inputs.GetValueOrDefault(resource));
            if (stock > 0) yield return new(store.Location, stock, store.Available(resource), held);
        }
        foreach (var s in body.Surface)
        {
            // The destination hold mirrors the loaded manifest validated against the rover shard.
            var amount = body.At(s.Hex)?.Holds.GetValueOrDefault(s.Id)?.Outputs.GetValueOrDefault(resource) ?? 0;
            if (amount > 0) yield return new(new(MaterialPlace.Vehicle, s.Hex), amount, 0, 0, s.Id);
        }
        foreach (var s in Shipments.Where(s => s.Destination == key))
        {
            if (s.Handling?.Buffer is { } buffer)
            {
                var amount = buffer.Stock.GetValueOrDefault(resource);
                if (amount > 0) yield return new(new(MaterialPlace.Terminal, s.Hex), amount, 0, 0, s.Id);
            }
            else if (s.Terminal == null && s.Stage is ShipmentStage.InTransit or ShipmentStage.AwaitingStorage
                && s.Manifest.GetValueOrDefault(resource) is > 0 and var cargo)
                yield return new(new(MaterialPlace.Freight, s.Hex), cargo, 0, 0, s.Id);
        }
        foreach (var order in body.Orders.Values)
            if (order.Buffer.GetValueOrDefault(resource) is > 0 and var batch)
                yield return new(new(MaterialPlace.Batch, order.Hex, order.Id), batch, 0, 0, order.Id);
        foreach (var job in body.Recovery)
            if (job.Materials.GetValueOrDefault(resource) is > 0 and var materials)
                yield return new(new(MaterialPlace.Recovery, job.Hex, job.Installation), materials, 0, 0, job.Installation);
    }
}

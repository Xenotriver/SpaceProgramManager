using Sim.Mission;

namespace Sim.Campaign;

public enum ProducedPartKind { Tank, Payload }

public sealed record PartProductionOrder(Guid Id, ProducedPartKind Kind, string PartId,
    int Quantity, double RemainingHours, ulong Hex = 0);

public sealed partial class AgencyCampaign
{
    public bool TryQueuePart(string bodyKey, ProducedPartKind kind, string partId,
        int quantity, bool hasOperationalFactory, out string reason, ulong hex = 0)
    {
        if (!Bodies.TryGetValue(bodyKey, out var body)
            || !body.CanHandle(hex) || !hasOperationalFactory || body.PartOrders.Count >= 8)
        {
            reason = "An operational local factory and a free queue slot are required.";
            return false;
        }
        if (quantity is < 1 or > 32)
        {
            reason = "Order quantity must be between 1 and 32.";
            return false;
        }
        var tank = kind == ProducedPartKind.Tank ? MissionParts.Tank(partId) : null;
        var payload = kind == ProducedPartKind.Payload ? MissionParts.Payload(partId) : null;
        if (tank is null && payload is null)
        {
            reason = "Unknown part.";
            return false;
        }
        var credits = (long)(tank?.CreditsCost ?? payload!.CreditsCost) * quantity;
        var metals = (long)(tank?.MetalsCost ?? payload!.MetalsCost) * quantity;
        var electronics = (long)(payload?.ElectronicsCost ?? 0) * quantity;
        hex = body.Site(hex);
        var stores = body.Local(hex).ToArray();
        if (Credits < credits || stores.Sum(s => s.Available("metals")) < metals
            || stores.Sum(s => s.Available("electronics")) < electronics)
        {
            reason = "Insufficient local materials or agency credits.";
            return false;
        }
        Credits -= credits;
        var id = Guid.NewGuid();
        AgencyBodyState.Spend(stores, "metals", metals, MaterialReason.Manufacturing, id);
        if (electronics > 0) AgencyBodyState.Spend(stores, "electronics", electronics, MaterialReason.Manufacturing, id);
        // A single factory produces one part at a time; each queued order is FIFO.
        var hoursPerUnit = kind == ProducedPartKind.Tank ? 24 : 48;
        body.PartOrders.Add(new PartProductionOrder(id, kind, partId,
            quantity, hoursPerUnit * quantity, hex));
        reason = "Production order queued and paid.";
        return true;
    }

    public void AdvanceProduction(double hours, Func<string, bool> factoryOperational)
    {
        ArgumentNullException.ThrowIfNull(factoryOperational);
        AdvanceProductionAtCapacity(hours, (key, _) => factoryOperational(key) ? 1 : 0);
    }

    internal void AdvanceProductionAtCapacity(double hours, Func<string, ulong, double> capacity)
    {
        if (!double.IsFinite(hours) || hours < 0)
            throw new ArgumentOutOfRangeException(nameof(hours));
        foreach (var (bodyKey, body) in Bodies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (body.PartOrders.Count == 0) continue;
            foreach (var hex in body.PartOrders.Select(o => body.Site(o.Hex)).Distinct().ToArray())
            {
                var remaining = hours * capacity(bodyKey, hex);
                while (remaining > 0 && body.CanHandle(hex))
                {
                    var index = body.PartOrders.FindIndex(o => body.Site(o.Hex) == hex);
                    if (index < 0) break;
                    var order = body.PartOrders[index];
                    if (order.RemainingHours > remaining)
                    {
                        body.PartOrders[index] = order with { RemainingHours = order.RemainingHours - remaining };
                        break;
                    }
                    remaining -= order.RemainingHours;
                    body.PartOrders.RemoveAt(index);
                    var kind = order.Kind == ProducedPartKind.Tank ? EquipmentKind.Tank : EquipmentKind.Payload;
                    for (var i = 0; i < order.Quantity; i++) body.Register(kind, order.PartId, hex);
                }
            }
        }
        GameTimeHours += hours;
    }
}

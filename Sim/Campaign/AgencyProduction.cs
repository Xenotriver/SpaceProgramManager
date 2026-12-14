using Sim.Mission;

namespace Sim.Campaign;

public enum ProducedPartKind { Tank, Payload }

public sealed record PartProductionOrder(Guid Id, ProducedPartKind Kind, string PartId,
    int Quantity, double RemainingHours);

public sealed partial class AgencyCampaign
{
    public bool TryQueuePart(string bodyKey, ProducedPartKind kind, string partId,
        int quantity, bool hasOperationalFactory, out string reason)
    {
        if (!Bodies.TryGetValue(bodyKey, out var body)
            || !hasOperationalFactory || body.PartOrders.Count >= 8)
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
        if (Credits < credits || body.Stockpile.GetValueOrDefault("metals") < metals
            || body.Stockpile.GetValueOrDefault("electronics") < electronics)
        {
            reason = "Insufficient local materials or agency credits.";
            return false;
        }
        Credits -= credits;
        body.Stockpile["metals"] -= metals;
        if (electronics > 0) body.Stockpile["electronics"] -= electronics;
        // A single factory produces one part at a time; each queued order is FIFO.
        var hoursPerUnit = kind == ProducedPartKind.Tank ? 24 : 48;
        body.PartOrders.Add(new PartProductionOrder(Guid.NewGuid(), kind, partId,
            quantity, hoursPerUnit * quantity));
        reason = "Production order queued and paid.";
        return true;
    }

    public void AdvanceProduction(double hours, Func<string, bool> factoryOperational)
    {
        ArgumentNullException.ThrowIfNull(factoryOperational);
        AdvanceProductionAtCapacity(hours, key => factoryOperational(key) ? 1 : 0);
    }

    internal void AdvanceProductionAtCapacity(double hours, Func<string, double> capacity)
    {
        if (!double.IsFinite(hours) || hours < 0)
            throw new ArgumentOutOfRangeException(nameof(hours));
        foreach (var (bodyKey, body) in Bodies.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var remaining = hours * capacity(bodyKey);
            while (remaining > 0 && body.PartOrders.Count > 0)
            {
                var order = body.PartOrders[0];
                if (order.RemainingHours > remaining)
                {
                    body.PartOrders[0] = order with { RemainingHours = order.RemainingHours - remaining };
                    break;
                }
                remaining -= order.RemainingHours;
                body.PartOrders.RemoveAt(0);
                var inventory = order.Kind == ProducedPartKind.Tank
                    ? body.TankInventory : body.PayloadInventory;
                inventory[order.PartId] = checked(inventory.GetValueOrDefault(order.PartId) + order.Quantity);
            }
        }
        GameTimeHours += hours;
    }
}

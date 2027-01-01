namespace Sim.Campaign;

// Standard costs in credits, for comparing options only. Actual spending
// remains in the district and freight ledgers.
public readonly record struct IndustryCost(double Materials, double Energy, double Labour, double Upkeep, double Transport)
{
    public double Total => Materials + Energy + Labour + Upkeep + Transport;

    public static IndustryCost Unit(string product, Func<string, IndustryFlow>? receipts = null)
    {
        var path = new HashSet<string>();
        double materials = 0, energy = 0, labour = 0, upkeep = 0, transport = 0;
        void Add(string id, double amount)
        {
            var recipe = Recipe.Catalogue.FirstOrDefault(r => r.Outputs.ContainsKey(id));
            // Imported intermediates replace their share of upstream work.
            // Exclude finished imports when quoting a locally made product.
            if (id != product && receipts?.Invoke(id) is { ImportShare: { } share } flow)
            {
                transport += amount * flow.Transport / (flow.Local + flow.Imported);
                materials += amount * share * Resources.Catalogue[id].Kg;
                amount *= 1 - share;
            }
            if (recipe == null)
            {
                materials += amount * Resources.Catalogue[id].Kg;
                return;
            }
            if (!path.Add(id)) throw new InvalidOperationException($"Recipe cycle at {id}");
            // Share the batch among all co-products by recovered mass.
            var batches = amount * Resources.Catalogue[id].Kg / Inventory.Mass(recipe.Outputs);
            energy += .1 * recipe.EnergyKwh * batches;
            labour += 4 * recipe.Hours * batches;
            upkeep += recipe.Hours * batches;
            foreach (var (input, units) in recipe.Inputs) Add(input, units * batches);
            path.Remove(id);
        }
        Add(product, 1);
        return new(materials, energy, labour, upkeep, transport);
    }
}

public sealed record IndustryFlow(double Since, double Local, double Imported, double Used, double Transport)
{
    public double? ImportShare => Local + Imported > 0 ? Imported / (Local + Imported) : null;
    public double? LocalCoverage => Used > 0 ? Math.Min(1, Local / Used) : null;
}

public sealed partial class CampaignState
{
    public IndustryCost LocalUnitCost(ulong hex, string id) =>
        IndustryCost.Unit(id, input => IndustryReceipts(hex, input));

    public IEnumerable<(string Resource, SurveyRange Hours)> DepletionTimes(ulong hex)
    {
        if (Meta.Economy is not { } body || !body.Deposits.TryGetValue(hex, out var deposit)) yield break;
        var survey = deposit.Report(hex);
        var since = IndustryReceipts(hex, "ore").Since;
        var elapsed = Meta.GameTimeHours - since;
        if (elapsed <= 0) yield break;
        foreach (var (id, range) in new[] { ("ore", survey.OreKg), ("ice", survey.IceKg), ("regolith", survey.RegolithKg) })
        {
            var extracted = body.Ledger.History.Where(m => m.Hour >= since && m.Reason == MaterialReason.Extraction
                && m.OtherHex == hex && m.Resource == id).Sum(m => m.Delta);
            if (extracted > 0) yield return (id, new(range.Low * elapsed / extracted, range.High * elapsed / extracted));
        }
    }

    public IndustryFlow IndustryReceipts(ulong hex, string id, double hours = 72)
    {
        if (Meta.Economy is not { } body || Meta.Agency is not { } agency) return new(0, 0, 0, 0, 0);
        var history = body.Ledger.History;
        var since = Math.Max(0, agency.GameTimeHours - hours);
        if (history.Count == MaterialLedger.Limit) since = Math.Max(since, history.Peek().Hour);
        double local = 0, imported = 0, used = 0, transport = 0;
        foreach (var m in history)
        {
            if (m.Hour < since || m.Hex != hex || m.Resource != id) continue;
            if (m.Delta < 0)
            {
                if (m.Reason is MaterialReason.Processing or MaterialReason.Maintenance or MaterialReason.Manufacturing
                    or MaterialReason.Fuel or MaterialReason.Construction or MaterialReason.Event) used -= m.Delta;
                continue;
            }
            if (m.Reason == MaterialReason.Cancellation) used = Math.Max(0, used - m.Delta);
            else if (m.Reason is MaterialReason.Processing or MaterialReason.Extraction or MaterialReason.Atmosphere or MaterialReason.Recovery)
                local += m.Delta;
            else if (m.Reason is MaterialReason.Surface or MaterialReason.Market or MaterialReason.Freight)
            {
                imported += m.Delta;
                var kg = Resources.Catalogue[id].Kg * m.Delta;
                if (m.Reason == MaterialReason.Surface) transport += .25 * kg;
                else if (agency.Delivered.Concat(agency.Shipments).FirstOrDefault(s => s.Id == m.Order) is { } shipment)
                {
                    var fee = shipment.Cost - (shipment.Terminal == null ? 0 : 10 * shipment.Manifest.Values.Sum());
                    transport += fee * kg / Inventory.Mass(shipment.Manifest);
                }
            }
        }
        return new(since, local, imported, used, transport);
    }

    public bool SetBatchPriority(Guid plant, int priority)
    {
        if (priority is < 0 or > 4 || Meta.Economy?.Orders.GetValueOrDefault(plant) is not { } job
            || job.Stage is ProductionStage.Completed or ProductionStage.Cancelled) return false;
        job.Priority = priority;
        return true;
    }
}

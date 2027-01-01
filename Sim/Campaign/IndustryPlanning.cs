using Sim.Buildings;
using Sim.Mission;

namespace Sim.Campaign;

public sealed record BatchStep(Guid Plant, Recipe Recipe, double Batches, double Hours, bool Running);
public sealed record IndustryPlan(IReadOnlyList<BatchStep> Steps, string? Blocked)
{
    public double Hours => Steps.Sum(s => s.Hours);
    public double EnergyKwh => Steps.Sum(s => s.Recipe.Facility.PowerKw * s.Hours);
}

public sealed partial class CampaignState
{
    // Rebuild the remaining chain from real inventory every planning hour.
    // Only the next operation owns a plant. Later steps are estimates, so
    // changing a target or losing a plant cannot strand future reservations.
    public IndustryPlan PlanIndustry(ulong hex, string product, double quantity, int priority = 2)
    {
        List<BatchStep> steps = [];
        if (Meta.Economy is not { } body || hex == 0 || !double.IsFinite(quantity) || quantity <= 0)
            return new(steps, "No outstanding demand");
        var plants = Buildings(SurfaceRegion(hex)).Where(b => (ulong)b.ParentHex == hex && Recipe.IsPlant(b.DefId))
            .OrderBy(b => b.Id).ToArray();
        var stores = ProductionStores(hex).ToArray();
        var stock = new Dictionary<string, double>();
        var path = new HashSet<string>();
        var counted = new HashSet<Guid>();

        ProductionOrder? Job(BuildingInstance b) =>
            body.Orders.GetValueOrDefault(b.Id) is { Stage: not (ProductionStage.Completed or ProductionStage.Cancelled) } job
                ? job : null;

        string? Expand(string id, double need)
        {
            if (!path.Add(id)) return $"Recipe cycle at {id}";
            var recipe = Recipe.Catalogue.FirstOrDefault(r => r.Outputs.ContainsKey(id));
            if (recipe == null) return $"Missing {need:N2} {id}";
            var running = plants.FirstOrDefault(b => Job(b) is { } j && Recipe.Catalogue[j.RecipeIndex] == recipe);
            if (running != null && counted.Add(running.Id))
            {
                var job = Job(running)!;
                steps.Add(new(running.Id, recipe, 1, Math.Max(0, recipe.Hours - job.Hours) / Math.Max(.01, running.Capacity), true));
                if (running.Paused || running.Capacity <= 0) return $"{recipe.Name} offline";
                if (running.StatusReason.Length > 0) return running.StatusReason;
                if (job.Stage is ProductionStage.AwaitingStorage or ProductionStage.AwaitingPutaway or ProductionStage.AwaitingMaterials)
                    return $"{recipe.Name} · {job.Stage}";
                need -= recipe.Outputs[id];
                if (need <= 0) { path.Remove(id); return null; }
            }
            if (!IsTechUnlocked(recipe.Research)) return $"Research {recipe.Research}";
            var batches = Math.Ceiling(need / recipe.Outputs[id]);
            foreach (var (input, perBatch) in recipe.Inputs)
            {
                var available = stock.GetValueOrDefault(input, stores.Sum(s => s.Available(input)));
                var missing = perBatch * batches - available;
                stock[input] = Math.Max(0, -missing);
                if (missing > 0 && Expand(input, missing) is { } reason) return reason;
            }
            path.Remove(id);
            var plant = plants.FirstOrDefault(b => BatchBlock(b, recipe) == null && Job(b) == null)
                ?? plants.FirstOrDefault(b => counted.Contains(b.Id) && BatchBlock(b, recipe) == null);
            if (plant == null) return $"No available {recipe.Facility.DisplayName}";
            if (steps.Count == 0 && !stores.Any(s => s.CanReserveCapacity(recipe.Outputs)))
                return $"No output storage for {recipe.Name}";
            steps.Add(new(plant.Id, recipe, batches, recipe.Hours * batches / plant.Capacity, false));
            return null;
        }
        var blocked = Expand(product, quantity);
        // Preview the same whole-load allocation as RunGrid, including
        // earlier bookings in this pass. Real energy is committed per tick.
        if (blocked == null && steps.FirstOrDefault() is { Running: false } first &&
            Registry[first.Recipe.Plant].PowerKw > 0)
        {
            var load = InspectPower(first.Plant, priority).Sites[hex].Installations.Single(i => i.Id == first.Plant);
            if (!load.Supplied) blocked = load.HeldForReserve ? "SOM power reserve" : "Local power deficit";
        }
        return new(steps, blocked);
    }

    private sealed record SourceOption(double Hours, double UnitCost, Func<bool> Start);

    private bool SourceDemand(AgencyCampaign agency, AgencyBodyState body, Demand d, double needed,
        IReadOnlyList<Demand> ready, double funds, out double shortfall)
    {
        shortfall = double.PositiveInfinity;
        var options = new List<SourceOption>();
        var now = agency.GameTimeHours;
        var def = Resources.Catalogue[d.Resource];
        if (Recipe.Catalogue.Any(r => r.Outputs.ContainsKey(d.Resource)))
        {
            var plan = PlanIndustry(d.Hex, d.Resource, needed, d.Priority);
            if (plan.Steps.Any(s => s.Running)) return true;
            if (plan.Blocked == null && plan.Steps.FirstOrDefault() is { } step)
            {
                options.Add(new(plan.Hours, LocalUnitCost(d.Hex, d.Resource).Total, () =>
                {
                    if (!QueueBatch(SurfaceRegion(d.Hex), step.Plant, step.Recipe)) return false;
                    body.Orders[step.Plant].Priority = Math.Clamp(d.Priority, 0, 4);
                    // A partial batch may cross the reorder threshold before
                    // the target is filled. Keep the remaining commitment.
                    d.RestoreTo = Math.Max(d.RestoreTo, d.Target);
                    return true;
                }));
            }
        }
        if (FindSurfaceTrip(d, needed) is { } trip)
            options.Add(new(trip.Hours, trip.Cost / trip.Amount, () => SendSupply(body, d, trip, ready)));
        foreach (var p in agency.FreightProfiles.Where(p => p.Destination == _world.BodyKey
            && p.Hex == d.Hex && p.Resource == d.Resource))
        {
            p.Review = null;
            if (!d.AllowFlights || p.LastFlight + p.MinimumInterval > now) continue;
            var origin = agency.Body(p.Source);
            var depot = origin.At(p.LaunchSite ?? origin.Depot.Hex)!;
            var amount = Math.Min(needed, Math.Min(p.Quantity, depot.Available(d.Resource) - p.SafetyStock));
            if (def.Unit == "units") amount = Math.Floor(amount);
            if (amount < p.Quantity * p.MinimumFill)
            {
                p.Review = "Below minimum load or source reserve.";
                continue;
            }
            var items = new Dictionary<string, double> { [d.Resource] = amount };
            if (p.LaunchSite is { } site)
            {
                p.Review = "No available launcher at the approved site.";
                foreach (var vehicle in origin.Launchers.Where(l => !l.Launched && l.PayloadPartId == null
                             && origin.VehicleAt(l.Id, site)))
                {
                    var q = agency.QuoteFlight(p.Source, p.Destination, p.Hex, vehicle.Id, items);
                    if (q.Cost > funds) shortfall = Math.Min(shortfall, q.Cost - funds);
                    if (!q.Allowed || q.Cost > Math.Min(funds, p.MaximumCost))
                    {
                        p.Review = q.Blockers.FirstOrDefault() ?? "Flight exceeds approved cost or district funds.";
                        continue;
                    }
                    if (depot.Available(d.Resource) - amount - (d.Resource switch
                        { "metals" => 2, "chemicals" => AgencyCampaign.DescentFuel(items), _ => 0 }) < p.SafetyStock)
                    {
                        p.Review = "Ground consumables would breach the source reserve.";
                        break;
                    }
                    p.Review = null;
                    options.Add(new((q.Window!.Arrival - agency.CurrentDateUtc).TotalHours, q.Cost / amount,
                        () => agency.BookFlight(p.Source, p.Destination, p.Hex, vehicle.Id, items, funds, p)));
                    break;
                }
                continue;
            }
            if (CargoWindow.Find(p.Source, p.Destination, agency.CurrentDateUtc) is not { } window) continue;
            var price = AgencyCampaign.CargoPrice(def.Kg * amount, window.DeltaV);
            if (price > p.MaximumCost) { p.Review = "Contract exceeds approved cost."; continue; }
            if (price > funds) { shortfall = Math.Min(shortfall, price - funds); continue; }
            options.Add(new((window.Arrival - agency.CurrentDateUtc).TotalHours, price / amount, () =>
            {
                if (!agency.ScheduleCargo(p.Source, p.Destination, p.Hex, items, Math.Min(p.MaximumCost, funds))) return false;
                var shipment = agency.Shipments[^1];
                shipment.AutomaticContract = true;
                p.LastFlight = shipment.Departure;
                return true;
            }));
        }
        if (_world.BodyKey == "earth" && d.AllowPurchases)
        {
            var quote = agency.QuotePurchase(d.Hex, Terminal.Rail, d.Resource, needed, funds);
            if (quote.Allowed)
                options.Add(new(quote.Arrival - now + needed / agency.Throughput(d.Hex, Terminal.Rail).UnitsPerHour(def),
                    quote.Price / needed, () => agency.Purchase(d.Hex, Terminal.Rail, d.Resource, needed, funds)));
            else if (quote.Blocked == "Insufficient budget.") shortfall = Math.Min(shortfall, quote.Price - funds);
        }
        return options.OrderBy(o => d.DeadlineHour is { } due ? Math.Max(0, now + o.Hours - due) : 0)
            .ThenBy(o => d.Routing == SurfacePriority.Time ? o.Hours : o.UnitCost)
            .ThenBy(o => o.Hours).Any(o => o.Start());
    }
}

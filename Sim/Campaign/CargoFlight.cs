using H3;
using Sim.Hardware;
using Sim.Hex;
using Sim.Mission;
using System.Text.Json.Serialization;

namespace Sim.Campaign;

public enum CargoPhase { Planned, ToPad, Handling, Loading, Preparing, Ready, Flying, Orbit, Landed, Delivered, Lost }

public sealed class CargoFlight
{
    public required Guid LauncherId { get; init; }
    public required ulong OriginalTarget { get; init; }
    public required double LastHour { get; set; }
    public double WorkHours { get; set; }
    public CargoPhase Phase { get; set; }
    public int MissedWindows { get; set; }
    public double ReserveMps { get; set; } = 300;
    public string? Delay { get; set; }
    public bool Automatic { get; set; }
    public bool Emergency { get; set; }
    [JsonIgnore] public bool Issued => Phase != CargoPhase.Planned;
}

public sealed record CargoQuote(CargoWindow? Window, ulong Origin, double Cost, double Hours,
    double WetKg, double IdealMps, double PropellantKg, List<string> Blockers)
{
    public bool Allowed => Blockers.Count == 0;
}

public sealed partial class CampaignState
{
    internal LaunchComplex FreightComplex(ulong hex) =>
        LaunchComplex.Inspect(Buildings(SurfaceRegion(hex)).Where(b => (ulong)b.ParentHex == hex && b.Capacity > 0));
}

public sealed partial class AgencyCampaign
{
    // Like the market terrain lookup, this is rebound from the active shards on load.
    [JsonIgnore] public Func<string, ulong, LaunchComplex>? FreightSite { get; set; }

    internal static double LoadingHours(Dictionary<string, double> items) =>
        Math.Max(.25, Math.Ceiling(Math.Max(Inventory.Mass(items) / 250, Inventory.Volume(items) / 500) * 4) / 4);

    // Launcher stages arrive fuelled from assembly. These are additional descent
    // consumables and the crate, not a second payment for the stage propellant.
    public static double DescentFuel(Dictionary<string, double> items) => Math.Ceiling((100 + Inventory.Mass(items)) / 10);

    private static Dictionary<string, double> PadInputs(Dictionary<string, double> items) => new(items)
    {
        ["metals"] = items.GetValueOrDefault("metals") + 2,
        ["chemicals"] = items.GetValueOrDefault("chemicals") + DescentFuel(items)
    };

    private static CargoPhase GroundPhase(double work, double loading) => work switch
    {
        0 => CargoPhase.Planned, < 1 => CargoPhase.ToPad, < 3 => CargoPhase.Handling,
        _ when work < 3 + loading => CargoPhase.Loading,
        _ when work < 6 + loading => CargoPhase.Preparing,
        _ => CargoPhase.Ready
    };

    private static double Diameter(LauncherAsset launcher) => launcher.Stages.Max(stage =>
        MissionParts.Tank(stage.TankPartId)?.DiameterM ??
        CampaignState.DefaultRocketDiameterM(EnginePresetCatalogue.Find(stage.EnginePresetId)!));

    private string? GroundBlocker(string key, ulong site, LauncherAsset launcher, VehicleManifest vehicle)
    {
        if (FreightSite?.Invoke(key, site) is not { } complex || !complex.Modules.Contains("launch_hangar"))
            return "Power a launch hangar at the assembly site.";
        return complex.Blocker(vehicle, Diameter(launcher));
    }

    private bool LandingPad(string key, ulong site) => FreightSite?.Invoke(key, site)?.Operational == true;

    private static VehicleManifest Loaded(LauncherAsset launcher, Dictionary<string, double> items) =>
        VehicleAssembly.Manifest(launcher) with { PayloadKg = 100 + Inventory.Mass(items) + DescentFuel(items) };

    public CargoQuote QuoteFlight(string from, string to, ulong hex, Guid launcherId, Dictionary<string, double> items)
    {
        var errors = new List<string>();
        CargoQuote Invalid(string why) => new(null, 0, 0, 0, 0, 0, 0, [why]);
        if (from == to || !Bodies.TryGetValue(from, out var source) || !Bodies.TryGetValue(to, out var target)
            || !ValidHex(to, hex) || items.Count == 0 || items.Any(p => !Resources.Catalogue.TryGetValue(p.Key,
                out var d) || !d.Valid(p.Value) || p.Value <= 0))
            return Invalid("Check destination and manifest.");
        if (source.Launchers.Find(l => l.Id == launcherId) is not { Launched: false, PayloadPartId: null } launcher
            || source.Equipment.Find(u => u.Id == launcherId) is not { Status: EquipmentStatus.Stored } unit
            || source.Site(unit.Hex) is not > 0 || !source.VehicleAt(launcherId, unit.Hex))
            return Invalid("Assemble an available launcher without a payload at a stocked site.");
        var site = source.Site(unit.Hex);
        var mass = Inventory.Mass(items);
        if (mass > 2000 || Inventory.Volume(items) > 4000) return Invalid("Bay limit is 2,000 kg and 4,000 L.");
        var vehicle = Loaded(launcher, items);
        var budget = MissionPlanner.Evaluate(vehicle, new(from, 200, 200, 90), 0);
        var duration = 6 + LoadingHours(items);
        var window = CargoWindow.Find(from, to, CurrentDateUtc.AddHours(duration - 1e-6));
        var cost = 20000 + duration * 500 + (window?.DeltaV ?? 0) * vehicle.PayloadKg * 5;
        if (window == null) errors.Add("No transfer window in the ephemeris.");
        else if (budget.VehicleIdealMps < window.DeltaV * 1000 + 300)
            errors.Add($"Need {window.DeltaV * 1000 + 300:N0} m/s including diversion reserve.");
        if (budget.VehicleLiftOffTwr <= 1) errors.Add("Insufficient lift-off thrust.");
        foreach (var tech in launcher.Stages.Select(s => EnginePresetCatalogue.Find(s.EnginePresetId)!.RequiredTech)
                     .Append(from == "mars" || to == "mars" ? "deep_space_comms" : "lunar_launchers").Distinct())
            if (tech != null && !UnlockedTechs.Contains(tech)) errors.Add($"Research {tech}.");
        if (GroundBlocker(from, site, launcher, vehicle) is { } why) errors.Add(why);
        if (!LandingPad(to, hex)) errors.Add("Power a receiving pad.");
        if (target.At(hex)?.CanReserveCapacity(items) != true) errors.Add("Receiving storage unavailable or full.");
        var store = source.At(site)!;
        foreach (var (id, need) in PadInputs(items))
            if (store.Available(id) < need) errors.Add($"Deliver {need - store.Available(id):N2} {id} to {site}.");
        if (!store.CanReserveCapacity([])) errors.Add("Launch store inaccessible or over capacity.");
        if (Credits < cost) errors.Add("Insufficient credits.");
        return new(window, site, cost, duration, vehicle.PayloadKg + vehicle.Stages.Sum(s => s.DryMassKg + s.PropellantKg),
            budget.VehicleIdealMps, vehicle.Stages.Sum(s => s.PropellantKg), errors);
    }

    public bool BookFlight(string from, string to, ulong hex, Guid launcherId, Dictionary<string, double> items,
        double limit = double.MaxValue) => BookFlight(from, to, hex, launcherId, items, limit, null);

    internal bool BookFlight(string from, string to, ulong hex, Guid launcherId, Dictionary<string, double> items,
        double limit, FreightProfile? program)
    {
        var q = QuoteFlight(from, to, hex, launcherId, items);
        if (!q.Allowed || q.Window is not { } window || !double.IsFinite(limit) || q.Cost > limit) return false;
        var source = Body(from);
        var origin = source.At(q.Origin)!;
        var id = NextId();
        if (!origin.Reserve(id, PadInputs(items), [])) return false;
        if (!Body(to).At(hex)!.Reserve(id, [], items))
        {
            origin.Release(id);
            return false;
        }
        source.Move(source.Equipment.Single(u => u.Id == launcherId), EquipmentStatus.Reserved, "Cargo booked", id);
        Credits -= q.Cost;
        NextShipment++;
        var shipment = new Shipment(id, from, q.Origin, to, hex, new(items),
            (window.Departure - EpochUtc).TotalHours, (window.Arrival - EpochUtc).TotalHours, q.Cost, window.DeltaV)
        {
            Flight = new() { LauncherId = launcherId, OriginalTarget = hex, LastHour = GameTimeHours, Automatic = program != null }
        };
        Shipments.Add(shipment);
        if (program != null) program.LastFlight = shipment.Departure;
        return true;
    }

    public bool RebookFlight(Guid id)
    {
        if (Shipments.Find(s => s.Id == id) is not { Stage: ShipmentStage.Scheduled, Flight: { } f } s
            || CargoWindow.Find(s.Source, s.Destination, EpochUtc.AddHours(Math.Max(s.Departure,
                GameTimeHours + 6 + LoadingHours(s.Manifest) - f.WorkHours - 1e-6))) is not { } next) return false;
        s.Departure = (next.Departure - EpochUtc).TotalHours;
        s.Arrival = (next.Arrival - EpochUtc).TotalHours;
        if (f.Automatic && ProgramFor(s) is { } p) p.LastFlight = s.Departure;
        return true;
    }

    private FreightProfile? ProgramFor(Shipment s) => FreightProfiles.Find(p =>
        p.Source == s.Source && p.LaunchSite == s.Origin && p.Destination == s.Destination && p.Hex == s.Hex
        && s.Manifest.Count == 1 && s.Manifest.TryGetValue(p.Resource, out var count)
        && count <= p.Quantity && count >= p.Quantity * p.MinimumFill && s.Cost <= p.MaximumCost
        && Body(s.Destination).Demands.Any(d => d.Hex == s.Hex && d.Resource == p.Resource && d.AllowFlights));

    public bool AssumeFlightControl(Guid id)
    {
        if (Shipments.Find(s => s.Id == id) is not { Stage: ShipmentStage.Scheduled, Flight: { Automatic: true } f }) return false;
        f.Automatic = false;
        return true;
    }

    private void AdvanceFlight(Shipment s, CargoFlight f)
    {
        if (s.Stage == ShipmentStage.Scheduled)
        {
            // Mars bookings can wait for years. Recheck a ready vehicle at the
            // actual launch gate, without rebuilding its manifest every tick.
            if (f.Phase == CargoPhase.Ready && GameTimeHours < s.Departure && f.Delay == null
                && (!f.Automatic || ProgramFor(s) != null)) return;
            var body = Body(s.Source);
            var depot = body.At(s.Origin)!;
            var launcher = body.Launchers.Single(l => l.Id == f.LauncherId);
            var until = Math.Min(GameTimeHours, s.Departure);
            var elapsed = Math.Max(0, until - f.LastHour);
            f.LastHour = GameTimeHours;
            f.Delay = f.Automatic && ProgramFor(s) == null ? "SOM permission withdrawn. Take manual control."
                : !depot.Accessible ? "Launch store offline."
                : GroundBlocker(s.Source, s.Origin, launcher, Loaded(launcher, s.Manifest));
            var loading = LoadingHours(s.Manifest);
            if (elapsed > 0 && f.Delay == null)
            {
                if (!f.Issued)
                {
                    depot.Release(s.Id);
                    foreach (var (item, amount) in s.Manifest) depot.Debit(item, amount, MaterialReason.Freight, s.Id, s.Hex);
                    depot.Debit("metals", 2, MaterialReason.Manufacturing, s.Id);
                    depot.Debit("chemicals", DescentFuel(s.Manifest), MaterialReason.Fuel, s.Id);
                }
                f.WorkHours = Math.Min(6 + loading, f.WorkHours + elapsed);
                f.Phase = GroundPhase(f.WorkHours, loading);
            }
            if (GameTimeHours < s.Departure) return;
            if (f.Delay != null || f.Phase != CargoPhase.Ready)
            {
                f.Delay ??= "Ground work incomplete.";
                if (RebookFlight(s.Id)) f.MissedWindows++;
                else f.Delay = "No further transfer window.";
                return;
            }
            body.RecordLaunch(launcher.Id);
            body.Launchers[body.Launchers.IndexOf(launcher)] = launcher with { Launched = true };
            s.Stage = ShipmentStage.InTransit;
            f.Phase = CargoPhase.Flying;
        }
        if (GameTimeHours < s.Arrival || f.Phase == CargoPhase.Orbit) return;
        if (f.Phase == CargoPhase.Flying && !LandingPad(s.Destination, s.Hex))
        {
            f.Phase = CargoPhase.Orbit;
            f.Delay = "Approach aborted. Receiving pad offline.";
            return;
        }
        f.Phase = CargoPhase.Landed;
        s.Stage = ShipmentStage.AwaitingStorage;
        if (!Body(s.Destination).At(s.Hex)!.Receive(s.Id, MaterialReason.Freight, s.Origin))
        {
            f.Delay = "Landed with cargo aboard. Restore storage access or capacity.";
            return;
        }
        f.Delay = null;
        f.Phase = CargoPhase.Delivered;
        CompleteShipment(s);
    }
}

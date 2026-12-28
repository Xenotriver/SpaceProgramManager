namespace Sim.Campaign;

public readonly record struct TerminalCapacity(double Hours, double Kg, double Litres, double Rate)
{
    public StorageKind Storage { get; init; }
    // At nominal capacity a full batch occupies the dock for a third of its interval.
    public double KgPerHour => 3 * Kg / Hours;
    public double LitresPerHour => 3 * Litres / Hours;
    public double UnitsPerHour(ResourceDefinition def) => Math.Min(KgPerHour / def.Kg, LitresPerHour / def.Litres);

    public bool Fits(ResourceDefinition def, double amount) => (Storage & def.Storage) != 0
        && amount * def.Kg <= Kg && amount * def.Litres <= Litres;
}

/// <summary>Captured booking terms and the physical contents of the occupied dock.
/// The immutable original manifest remains available for receipts and auditing.</summary>
public sealed record TerminalHandling(TerminalAccess Access, int Level)
{
    public Inventory? Buffer { get; set; }
    public double LastHour { get; set; }
    public double Fraction { get; set; }
    public bool Paused { get; set; }
}

public sealed partial class AgencyCampaign
{
    public int TerminalQueueVersion { get; set; }

    public static TerminalCapacity Limits(Terminal kind, int level = 0)
    {
        if (level is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(level));
        var (hours, kg, litres, rate) = kind switch
        {
            Terminal.Port => (168d, 50000, 80000, 3d),
            Terminal.Rail => (24d, 8000, 12000, 7d),
            Terminal.Air => (6d, 500, 1500, 25d),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var multiplier = 1 + level;
        return new(hours / multiplier, kg * multiplier, litres * multiplier, rate / multiplier)
        {
            Storage = kind == Terminal.Air
                ? StorageKind.All & ~(StorageKind.Gas | StorageKind.Cryogenic) : StorageKind.All
        };
    }

    internal void UpgradeTerminalQueues()
    {
        if (TerminalQueueVersion != 0) return;
        foreach (var s in Shipments)
        {
            if (s.Terminal is not { } kind) continue;
            var (resource, amount) = s.Manifest.Single();
            var def = Resources.Catalogue[resource];
            var level = Enumerable.Range(0, 4).First(i => Limits(kind, i).Fits(def, amount));
            s.Handling = new(TerminalAccess.Legacy, level) { LastHour = GameTimeHours };
            s.Stage = ShipmentStage.Scheduled;
        }
        TerminalQueueVersion = 1;
    }

    public bool SetShipmentPaused(Guid id, bool paused)
    {
        if (Shipments.Find(s => s.Id == id)?.Handling is not { } h || h.Paused == paused) return false;
        h.Paused = paused;
        h.LastHour = GameTimeHours;
        return true;
    }

    // An occupied dock blocks later orders on this lane. If it clears between
    // ticks, only the time left after completion belongs to the next batch.
    private double UnloadMarket(Shipment s, Terminal kind, double freeAt)
    {
        var h = s.Handling!;
        var capacity = Limits(kind, h.Level);
        if (h.Buffer == null)
        {
            var buffer = new Inventory
            {
                Hex = s.Hex, MaxKg = capacity.Kg, MaxLitres = capacity.Litres, Storage = capacity.Storage
            };
            if (!buffer.TryChange(s.Manifest)) throw new InvalidDataException("Invalid terminal manifest.");
            h.Buffer = buffer;
            foreach (var (item, amount) in s.Manifest)
                Body(s.Destination).Ledger?.Move(item, amount, "Market arrival",
                    new(MaterialPlace.External, 0), new(MaterialPlace.Terminal, s.Hex), s.Id);
        }
        var start = Math.Max(Math.Max(freeAt, s.Arrival), h.LastHour);
        h.LastHour = GameTimeHours;
        var until = h.Access == TerminalAccess.Agency
            ? Terminals.Find(t => t.Hex == s.Hex && t.Kind == kind)?.ServicedUntil ?? 0
            : double.PositiveInfinity;
        s.Stage = until <= GameTimeHours ? ShipmentStage.AwaitingService : ShipmentStage.Unloading;
        if (h.Paused || until <= start) return double.PositiveInfinity;
        var (resource, pending) = h.Buffer.Stock.Single();
        var def = Resources.Catalogue[resource];
        var speed = capacity.UnitsPerHour(def);
        var elapsed = Math.Max(0, Math.Min(until, GameTimeHours) - start);
        var work = h.Fraction + elapsed * speed;
        if (work > 0 && pending - work < 1e-9) work = pending;
        var transferable = def.Unit == "units" ? Math.Floor(work) : work;
        var target = Body("earth").Local(s.Hex).First(store => store.Holds.ContainsKey(s.Id));
        var moved = target.Unload(s.Id, h.Buffer, resource, transferable, out var blocked);
        if (moved == pending) return Math.Min(GameTimeHours, start + (pending - h.Fraction) / speed);
        if (blocked)
        {
            if (moved > 0) h.Fraction = 0;
            if (until > GameTimeHours) s.Stage = ShipmentStage.AwaitingStorage;
        }
        else if (def.Unit == "units") h.Fraction = work - moved;
        return double.PositiveInfinity;
    }
}

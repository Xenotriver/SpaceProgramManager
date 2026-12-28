using H3;
using Sim.Biomes;
using Sim.Hex;
using Sim.Site;

namespace Sim.Campaign;

public readonly record struct TerminalTerrain(bool Land, bool Waterfront);

public sealed partial class CampaignState
{
    private readonly Dictionary<ulong, TerminalTerrain> _terminalTerrain = new();

    // Terrain is immutable for a given bake and river dataset. Avoid reopening
    // the same tiles for every quote or hourly SOM retry.
    public TerminalTerrain TerminalSite(ulong hex)
    {
        if (_terminalTerrain.TryGetValue(hex, out var cached)) return cached;
        var cell = new H3Index(hex);
        if (_world.BodyKey != "earth" || !cell.IsValidCell || cell.Resolution != _world.FineResolution
            || !_world.TryGetRegionEntry((ulong)HexGrid.Region(cell, _world.RegionResolution), out _))
            return default;
        var (tile, ordinal) = Locate(cell);
        if (!LocalGrid.Cells.Any(local => DepotLand(tile, ordinal, local)))
            return _terminalTerrain[hex] = default;

        bool Water(H3Index neighbour)
        {
            if (!_world.TryGetRegionEntry((ulong)HexGrid.Region(neighbour, _world.RegionResolution), out _))
                return false;
            var (adjacent, i) = Locate(neighbour);
            var kind = adjacent.Biome(i, _world.Biomes).WaterKind;
            return kind is WaterKind.Ocean or WaterKind.Lake || Rivers == null && kind == WaterKind.River;
        }

        var river = Rivers?.Get(hex)?.Any(part => Rivers.Navigable(part.Level)) == true;
        return _terminalTerrain[hex] = new(true, river || HexGrid.Neighbors(cell).Any(Water));
    }

    /// <summary>Prefer a waterfront landing for port cities, then the centre or its nearest dry neighbour.</summary>
    public ulong? SettlementSite(Settlement city)
    {
        var centre = new H3Index(city.Hex);
        var sites = HexGrid.Neighbors(centre).OrderBy(n => HexGrid.DistanceKm(centre, n, _world.Manifest.Body.RadiusKm))
            .ThenBy(n => (ulong)n).Prepend(centre);
        ulong? first = null;
        foreach (var site in sites)
        {
            var terrain = TerminalSite((ulong)site);
            if (!terrain.Land) continue;
            if (!city.Services.Contains(Terminal.Port) || terrain.Waterfront) return (ulong)site;
            first ??= (ulong)site;
        }
        return first;
    }
}

public enum TerminalAccess { Unavailable, Civilian, Agency, Founding, Legacy }

public sealed record PurchaseQuote(TerminalAccess Access, Settlement? City, double Fee,
    double Price, double Arrival, string? Blocked)
{
    public bool Allowed => Blocked == null;
    /// <summary>Whole resource units fitting one dock and one receiver, before budget checks.</summary>
    public double BatchLimit { get; init; }
}

public sealed partial class AgencyCampaign
{
    internal Func<ulong, TerminalTerrain>? EarthTerrain { get; set; }
    public bool? FoundingDeliveryUsed { get; set; }

    // A standalone agency can operate an existing land depot. Water access
    // always needs confirmation from the bound Earth campaign.
    private TerminalTerrain Terrain(ulong hex) => EarthTerrain?.Invoke(hex) ?? new(true, false);

    public bool TerminalAllowed(ulong hex, Terminal kind) =>
        ValidHex("earth", hex) && Enum.IsDefined(kind) && Terrain(hex) is { Land: true } site
        && (kind != Terminal.Port || site.Waterfront);

    /// <summary>The UI, manual orders and SOM use the same availability, tariff and booking rules.</summary>
    public PurchaseQuote QuotePurchase(ulong hex, Terminal kind, string resource, double quantity,
        double limit = double.MaxValue)
    {
        if (!Bodies.TryGetValue("earth", out var earth) || !ValidHex("earth", hex) || !Enum.IsDefined(kind))
            return new(TerminalAccess.Unavailable, null, 0, 0, 0, "Select a valid Earth site.");
        var city = SettlementDirectory.ForResolution(Fingerprints["earth"].FineResolution).Local(hex, kind);
        var facility = Terminals.Find(t => t.Hex == hex && t.Kind == kind);
        var target = earth.At(hex);
        var terrain = Terrain(hex);
        var access = TerminalAccess.Unavailable;
        string? blocked = null;
        if (!terrain.Land) blocked = "Land required.";
        else if (kind == Terminal.Port && !terrain.Waterfront)
            blocked = "Requires a coast, lake shore or navigable river.";
        else if (facility?.ServicedUntil > GameTimeHours) access = TerminalAccess.Agency;
        else if (city != null) access = TerminalAccess.Civilian;
        else if (facility != null) blocked = "Service the terminal to restore access.";
        else if (kind == Terminal.Rail && earth.Depot.Hex == hex && FoundingDeliveryUsed == false
                 && !Shipments.Any(s => s.Terminal != null && s.Hex == hex))
            access = TerminalAccess.Founding;
        else blocked = "No local civilian service. Build a terminal or arrange surface transport.";

        var fee = access == TerminalAccess.Agency ? 0 : 100;
        if (!Resources.Catalogue.TryGetValue(resource, out var def) || !def.Valid(quantity) || quantity <= 0)
            return new(access, city, fee, 0, 0, blocked ?? "Select a valid quantity.");
        var capacity = Throughput(hex, kind);
        var (hours, kg, litres, rate) = capacity;
        var price = fee + quantity * (10 + def.Kg * rate);
        var previous = Shipments.Where(s => s.Terminal == kind && s.Hex == hex)
            .Select(s => s.Arrival).DefaultIfEmpty(0).Max();
        var due = (Math.Floor(Math.Max(previous, GameTimeHours) / hours) + 1) * hours;
        double batchLimit = 0;
        if (blocked == null && target is { Accessible: true } && (capacity.Storage & def.Storage) != 0)
        {
            // A booking is never split across stores. Holds already reduce each receiver's free space.
            var room = earth.Local(hex).Max(store => store.ReceivingLimit(def));
            batchLimit = Math.Floor(Math.Min(Math.Min(kg / def.Kg, litres / def.Litres), room) + 1e-9);
        }
        if (blocked == null)
        {
            if (target == null) blocked = "A local depot or receiving store is required.";
            else if (!target.Accessible) blocked = "Storage offline.";
            else if ((capacity.Storage & def.Storage) == 0) blocked = "No gases by air.";
            else if (quantity * def.Kg > kg || quantity * def.Litres > litres) blocked = "Exceeds batch limits.";
            else if (!double.IsFinite(limit) || price > Credits || price > limit) blocked = "Insufficient budget.";
            else if (!earth.Local(hex).Any(s => s.CanReserveCapacity(new() { [resource] = quantity })))
                blocked = "Insufficient compatible storage.";
        }
        return new(access, city, fee, price, due, blocked) { BatchLimit = batchLimit };
    }
}

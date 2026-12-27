using Sim.Mission;

namespace Sim.Campaign;

public enum EquipmentKind { Engine, Tank, Payload, Launcher, TestRocket }
public enum EquipmentStatus { Stored, InTransit, Installed, Delivered, Scrapped, Flown, Disassembled }
public sealed record EquipmentEvent(string Action, ulong Hex, Guid? Reference = null);

/// <summary>DesignId includes the immutable revision for custom engines (custom-vN).
/// Zero follows the founding depot until placement. Installed parts travel with their parent.</summary>
public sealed record EquipmentUnit(Guid Id, EquipmentKind Kind, string DesignId)
{
    public ulong Hex { get; set; }
    public EquipmentStatus Status { get; set; }
    public Guid? ParentId { get; set; }
    public List<EquipmentEvent> History { get; init; } = [];
}

public sealed partial class AgencyBodyState
{
    public List<EquipmentUnit> Equipment { get; init; } = [];

    public ulong Site(ulong hex) => hex == 0 ? Depot.Hex : hex;

    public bool CanHandle(ulong hex) => At(Site(hex)) is { Accessible: true, Storage: var storage }
        && storage.HasFlag(StorageKind.Equipment);

    public IEnumerable<EquipmentUnit> StoredAt(ulong hex) => Equipment.Where(u =>
        u.Status == EquipmentStatus.Stored && Site(u.Hex) == Site(hex) && CanHandle(hex));

    private Dictionary<string, long> DepotCounts(EquipmentKind kind) => kind switch
    {
        EquipmentKind.Engine => EngineInventory,
        EquipmentKind.Tank => TankInventory,
        EquipmentKind.Payload => PayloadInventory,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public IReadOnlyDictionary<string, long> Counts(EquipmentKind kind, ulong hex)
    {
        if (!CanHandle(hex)) return new Dictionary<string, long>();
        if (Site(hex) == Depot.Hex) return DepotCounts(kind);
        return StoredAt(hex).Where(u => u.Kind == kind).GroupBy(u => u.DesignId)
            .ToDictionary(g => g.Key, g => g.LongCount());
    }

    internal EquipmentUnit Register(EquipmentKind kind, string design, ulong hex, Guid? id = null,
        string action = "Produced")
    {
        var unit = new EquipmentUnit(id ?? Guid.NewGuid(), kind, design) { Hex = Site(hex) };
        unit.History.Add(new(action, unit.Hex));
        Equipment.Add(unit);
        AdjustCount(unit, 1);
        return unit;
    }

    private void AdjustCount(EquipmentUnit unit, int delta)
    {
        if (unit.Kind is EquipmentKind.Launcher or EquipmentKind.TestRocket || Site(unit.Hex) != Depot.Hex) return;
        var counts = DepotCounts(unit.Kind);
        var count = checked(counts.GetValueOrDefault(unit.DesignId) + delta);
        if (count == 0 && Depot.Hex != 0) counts.Remove(unit.DesignId);
        else counts[unit.DesignId] = count;
    }

    internal void Move(EquipmentUnit unit, EquipmentStatus status, string action, Guid? reference = null,
        ulong? destination = null)
    {
        if (unit.Status == EquipmentStatus.Stored) AdjustCount(unit, -1);
        unit.Status = status;
        unit.ParentId = status == EquipmentStatus.Installed ? reference : null;
        unit.Hex = Site(destination ?? unit.Hex);
        unit.History.Add(new(action, unit.Hex, reference));
        if (status == EquipmentStatus.Stored) AdjustCount(unit, 1);
        if (unit.Kind is EquipmentKind.Launcher or EquipmentKind.TestRocket)
            foreach (var child in Equipment.Where(u => u.ParentId == unit.Id))
            {
                child.Hex = unit.Hex;
                child.History.Add(new(action, unit.Hex, unit.Id));
            }
    }

    // Older v10 saves and scenario builders supply depot counts without serial numbers.
    internal void ImportDepot()
    {
        foreach (var kind in new[] { EquipmentKind.Engine, EquipmentKind.Tank, EquipmentKind.Payload })
        {
            var known = Equipment.Where(u => u.Kind == kind && u.Status == EquipmentStatus.Stored
                && Site(u.Hex) == Depot.Hex).GroupBy(u => u.DesignId).ToDictionary(g => g.Key, g => g.LongCount());
            foreach (var (design, count) in DepotCounts(kind))
            {
                var missing = count - known.GetValueOrDefault(design);
                if (missing > 100_000 - Equipment.Count && missing > 0) throw new InvalidDataException("Equipment count exceeds migration limit.");
                for (long i = 0; i < missing; i++)
                    Equipment.Add(new(Guid.NewGuid(), kind, design)
                        { Hex = Depot.Hex, History = [new("Imported", Depot.Hex)] });
            }
        }
    }

    internal EquipmentUnit? FindPart(EquipmentKind kind, string design, ulong hex)
    {
        if (Site(hex) == Depot.Hex && DepotCounts(kind).GetValueOrDefault(design) > 0) ImportDepot();
        return StoredAt(hex).FirstOrDefault(u => u.Kind == kind && u.DesignId == design);
    }

    public bool VehicleAt(Guid id, ulong hex)
    {
        var unit = Equipment.Find(u => u.Id == id);
        // Scenario builders can supply complete launchers before depot placement.
        if (unit == null) return Depot.Hex == 0 && hex == 0 && Launchers.Any(l => l.Id == id && !l.Launched);
        return unit.Status == EquipmentStatus.Stored && Site(unit.Hex) == Site(hex) && CanHandle(hex);
    }

    internal void RecordLaunch(Guid id)
    {
        var unit = Equipment.Find(u => u.Id == id)
            ?? Register(EquipmentKind.Launcher, Launchers.Single(l => l.Id == id).Name, Depot.Hex, id, "Imported");
        Move(unit, EquipmentStatus.Flown, "Launched");
    }
}

public sealed partial class AgencyCampaign
{
    public int EquipmentVersion { get; set; }

    internal void UpgradeEquipment()
    {
        if (EquipmentVersion != 0) return;
        foreach (var body in Bodies.Values)
        {
            body.ImportDepot();
            foreach (var launcher in body.Launchers)
            {
                var unit = body.Register(EquipmentKind.Launcher, launcher.Name, body.Depot.Hex, launcher.Id, "Imported");
                if (launcher.Launched) body.RecordLaunch(unit.Id);
            }
        }
        EquipmentVersion = 1;
    }

    internal void ValidateEquipment()
    {
        if (EquipmentVersion is not (0 or 1)) throw new InvalidDataException("Unknown equipment version.");
        var ids = new HashSet<Guid>();
        foreach (var (key, body) in Bodies)
        {
            bool SiteExists(ulong hex) => body.At(body.Site(hex)) != null;
            var shipments = body.Surface.Where(s => s.EquipmentId != null).ToArray();
            if (body.Equipment == null || body.PartOrders.Any(o => !SiteExists(o.Hex))
                || body.Surface.DistinctBy(s => s.RoverId).Count() != body.Surface.Count)
                throw new InvalidDataException($"Invalid equipment locations on {key}.");
            if (EquipmentVersion == 0)
            {
                if (body.Equipment.Count != 0 || shipments.Length != 0 || body.PartOrders.Any(o => o.Hex != 0))
                    throw new InvalidDataException("Mixed equipment formats.");
                continue;
            }

            var units = new Dictionary<Guid, EquipmentUnit>();
            foreach (var u in body.Equipment)
            {
                if (u == null || u.Id == Guid.Empty || !ids.Add(u.Id) || !Enum.IsDefined(u.Kind)
                    || !Enum.IsDefined(u.Status) || string.IsNullOrWhiteSpace(u.DesignId) || !SiteExists(u.Hex)
                    || u.History is not { Count: > 0 } || u.History.Any(e => e == null
                        || string.IsNullOrWhiteSpace(e.Action) || e.Hex != 0 && !ValidHex(key, e.Hex))
                    || (u.Status == EquipmentStatus.Installed) != u.ParentId.HasValue
                    || u.Kind == EquipmentKind.Tank && MissionParts.Tank(u.DesignId) == null
                    || u.Kind == EquipmentKind.Payload && MissionParts.Payload(u.DesignId) == null
                    || u.Kind is EquipmentKind.Launcher or EquipmentKind.TestRocket
                        && u.Status is not (EquipmentStatus.Stored or EquipmentStatus.InTransit or EquipmentStatus.Flown)
                        && !(u.Kind == EquipmentKind.TestRocket && u.Status == EquipmentStatus.Disassembled)
                    || u.Kind == EquipmentKind.Launcher && !body.Launchers.Any(l => l.Id == u.Id
                        && l.Launched == (u.Status == EquipmentStatus.Flown)))
                    throw new InvalidDataException($"Invalid equipment record on {key}.");
                units.Add(u.Id, u);
            }
            if (body.Launchers.Any(l => !units.TryGetValue(l.Id, out var u) || u.Kind != EquipmentKind.Launcher))
                throw new InvalidDataException($"Missing launcher location on {key}.");
            foreach (var u in units.Values)
                if (u.ParentId is { } parent && (!units.TryGetValue(parent, out var vehicle)
                    || vehicle.Kind is not (EquipmentKind.Launcher or EquipmentKind.TestRocket)
                    || u.Kind is EquipmentKind.Launcher or EquipmentKind.TestRocket
                    || vehicle.Status == EquipmentStatus.Disassembled || body.Site(vehicle.Hex) != body.Site(u.Hex)))
                    throw new InvalidDataException($"Invalid installed equipment on {key}.");

            var transit = units.Values.Where(u => u.Status == EquipmentStatus.InTransit).ToDictionary(u => u.Id);
            foreach (var s in shipments)
                if (!transit.Remove(s.EquipmentId!.Value, out var unit) || body.Site(unit.Hex) != s.Origin
                    || !Guid.TryParse(s.RoverId, out var rover) || rover != s.Id
                    || body.At(s.Hex)!.Holds[s.Id] is not { Inputs.Count: 0, Outputs.Count: 0 })
                    throw new InvalidDataException($"Invalid equipment shipment on {key}.");
            if (transit.Count != 0) throw new InvalidDataException("Unassigned equipment in transit.");

            var counts = units.Values.Where(u => u.Status == EquipmentStatus.Stored && body.Site(u.Hex) == body.Depot.Hex)
                .GroupBy(u => (u.Kind, u.DesignId)).ToDictionary(g => g.Key, g => g.LongCount());
            void Check(EquipmentKind kind, Dictionary<string, long> inventory)
            {
                if (inventory.Any(p => counts.GetValueOrDefault((kind, p.Key)) != p.Value)
                    || counts.Keys.Any(k => k.Kind == kind && !inventory.ContainsKey(k.DesignId)))
                    throw new InvalidDataException($"Inconsistent depot inventory on {key}.");
            }
            Check(EquipmentKind.Engine, body.EngineInventory);
            Check(EquipmentKind.Tank, body.TankInventory);
            Check(EquipmentKind.Payload, body.PayloadInventory);
        }
    }
}

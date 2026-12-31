using System.Buffers.Binary;
using System.Text.Json.Serialization;
using Sim.Buildings;

namespace Sim.Campaign;

public enum LineWork { None, Build, Service, Repair, Upgrade }
public enum LineFault { None, Wear, Impact, Surge }

public sealed record LineBill(int Credits, int Metals, int Electronics, double Hours)
{
    public static LineBill For(LineWork work) => work switch
    {
        LineWork.Build => new(10000, 5, 1, 4),
        LineWork.Service => new(500, 1, 0, 1),
        LineWork.Repair => new(2000, 2, 1, 2),
        LineWork.Upgrade => new(15000, 8, 2, 6),
        _ => throw new ArgumentOutOfRangeException(nameof(work))
    };
}

public sealed record PowerLink(ulong A, ulong B, double MaxKw, double Loss)
{
    public const double ServiceInterval = 720;
    public double MaxKw { get; private set; } = MaxKw;
    public double Loss { get; private set; } = Loss;
    public bool Offline { get; set; }
    public double FlowKw { get; internal set; }
    [JsonInclude] public int Level { get; private set; } = 1;
    [JsonInclude] public double ServiceHours { get; private set; } = ServiceInterval;
    [JsonInclude] public LineFault Fault { get; private set; }
    [JsonInclude] public LineWork Work { get; private set; }
    [JsonInclude] public double RemainingHours { get; private set; }
    [JsonInclude] public double Response { get; internal set; }
    [JsonInclude] public double? DistrictStart { get; internal set; }
    [JsonIgnore] public bool Online => !Offline && Fault == LineFault.None && Work == LineWork.None;

    // The undirected endpoints identify a line in the existing SOM expense history.
    internal Guid ExpenseId()
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, Math.Min(A, B));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], Math.Max(A, B));
        return new(bytes);
    }

    internal bool Valid() => Level is >= 1 and <= 3 && Enum.IsDefined(Fault) && Enum.IsDefined(Work)
        && ServiceHours is >= 0 and <= ServiceInterval && (ServiceHours == 0) == (Fault == LineFault.Wear)
        && Response is >= 0 and <= 1 && (Work == LineWork.None || Response == 0)
        && (DistrictStart == null || Work is LineWork.Service or LineWork.Repair
            && DistrictStart >= 0 && double.IsFinite(DistrictStart.Value))
        && (Work == LineWork.None ? RemainingHours == 0 : RemainingHours > 0 && RemainingHours <= LineBill.For(Work).Hours)
        && (Work == LineWork.None || (Work == LineWork.Repair) == (Fault != LineFault.None))
        && (Work != LineWork.Build || Level == 1) && (Work != LineWork.Upgrade || Level < 3);

    public bool CanStart(LineWork work) => Work == LineWork.None && work switch
    {
        LineWork.Repair => Fault != LineFault.None,
        LineWork.Service => Fault == LineFault.None && ServiceHours < ServiceInterval,
        LineWork.Upgrade => Fault == LineFault.None && Level < 3 && double.IsFinite(MaxKw * 2),
        _ => false
    };

    internal void Start(LineWork work)
    {
        Work = work;
        RemainingHours = LineBill.For(work).Hours;
        Response = FlowKw = 0;
    }

    public bool Trip(LineFault cause)
    {
        if (!Online || cause is not (LineFault.Impact or LineFault.Surge)) return false;
        Fault = cause;
        FlowKw = Response = 0;
        return true;
    }

    // Settle work after allocating this interval. A completed line can carry
    // power from the next interval onwards, never for time spent under repair.
    internal void Advance(double hours)
    {
        if (Work == LineWork.None)
        {
            if (!Online) return;
            ServiceHours = Math.Max(0, ServiceHours - hours);
            if (ServiceHours == 0)
            {
                Fault = LineFault.Wear;
                Response = 0;
            }
            return;
        }
        RemainingHours = Math.Max(0, RemainingHours - hours);
        if (RemainingHours > 0) return;
        if (Work == LineWork.Upgrade)
        {
            Level++;
            MaxKw *= 2;
            Loss /= 2;
        }
        ServiceHours = ServiceInterval;
        Fault = LineFault.None;
        Work = LineWork.None;
        DistrictStart = null;
    }
}

public sealed partial class AgencyCampaign
{
    // Construction and service draw from endpoint A, chosen when placing the line.
    public bool ConnectPower(string key, ulong a, ulong b)
    {
        var body = Body(key);
        if (!ValidHex(key, a) || !ValidHex(key, b) || body.At(b) == null ||
            !CanPayLine(body, a, LineWork.Build) || !body.Grid.Connect(a, b)) return false;
        PayLine(body, body.Grid.Links[^1], LineWork.Build);
        return true;
    }

    public bool StartLineWork(string key, PowerLink line, LineWork work)
    {
        var body = Body(key);
        if (!body.Grid.Links.Any(l => ReferenceEquals(l, line)) || !line.CanStart(work)
            || !CanPayLine(body, line.A, work)) return false;
        PayLine(body, line, work);
        return true;
    }

    private bool CanPayLine(AgencyBodyState body, ulong hex, LineWork work)
    {
        var bill = LineBill.For(work);
        return Credits >= bill.Credits && body.At(hex) != null
            && body.Local(hex).Sum(i => i.Available("metals")) >= bill.Metals
            && body.Local(hex).Sum(i => i.Available("electronics")) >= bill.Electronics;
    }

    private void PayLine(AgencyBodyState body, PowerLink line, LineWork work)
    {
        var bill = LineBill.For(work);
        Credits -= bill.Credits;
        var reason = work == LineWork.Build ? MaterialReason.Construction : MaterialReason.Maintenance;
        var stores = body.Local(line.A).ToArray();
        AgencyBodyState.Spend(stores, "metals", bill.Metals, reason, line.ExpenseId(), line.B);
        if (bill.Electronics > 0)
            AgencyBodyState.Spend(stores, "electronics", bill.Electronics, reason, line.ExpenseId(), line.B);
        line.Start(work);
    }
}

public sealed partial class CampaignState
{
    private void AdvanceLines(PowerGrid grid, double hours)
    {
        foreach (var line in grid.Links)
        {
            var start = line.DistrictStart;
            var wasOnline = line.Online;
            line.Advance(hours);
            if (start != null && line.Work == LineWork.None)
                CompleteDistrictRepair(line.ExpenseId(), start.Value, Meta.GameTimeHours);
            if (wasOnline && line.Fault == LineFault.Wear)
                MaintenanceNotice?.Invoke($"Line {line.A} ↔ {line.B} failed · service overdue");
        }
    }

    private void ServiceLines(AdministrationNetwork network, Dictionary<Guid, BuildingInstance> headquarters,
        Dictionary<Guid, (int Count, double Cost)> blocked, Dictionary<Guid, OfficeWorkload> workloads, double hours)
    {
        if (Meta.Economy is not { } body || Meta.Agency is not { } agency) return;
        foreach (var line in body.Grid.Links)
        {
            if (line.Work != LineWork.None || line.Offline ||
                line.Fault == LineFault.None && line.ServiceHours > 24) continue;
            if (!network.Owners.TryGetValue(SurfaceRegion(line.A), out var owner) || !network.Working(owner.Id)
                || !headquarters.TryGetValue(owner.Office!.HeadquartersId ?? owner.Id, out var hq)) continue;
            var live = hq.Budget!;
            var policy = owner.Office.Isolation?.Apply(live) ?? live;
            bool allowed = line.Fault switch
            {
                LineFault.None => policy.Preventive,
                LineFault.Wear => policy.TechnicalRepairs,
                _ => policy.EnvironmentalRepairs
            };
            if (!allowed) continue;
            if (!workloads.TryGetValue(owner.Id, out var workload))
                workloads[owner.Id] = workload = Workload(owner, network);
            if (workload.ResponseHours is not { } delay) continue;
            line.Response = Math.Min(1, line.Response + hours / delay);
            if (line.Response < 1 - 1e-9) continue;
            var work = line.Fault == LineFault.None ? LineWork.Service : LineWork.Repair;
            var cost = LineBill.For(work).Credits;
            if (policy.Remaining < cost)
            {
                if (owner.Office.Isolation != null) continue;
                var waiting = blocked.GetValueOrDefault(hq.Id);
                blocked[hq.Id] = (waiting.Count + 1, waiting.Cost + cost);
                continue;
            }
            if (!agency.StartLineWork(_world.BodyKey, line, work)) continue;
            line.DistrictStart = Meta.GameTimeHours;
            var expense = new RepairExpense(Meta.GameTimeHours, owner.Id, line.ExpenseId(), $"Line {work}", cost);
            hq.Budget = live with { Spent = live.Spent + cost, Expenses = Array.AsReadOnly(live.Expenses.Append(expense).ToArray()) };
        }
    }
}

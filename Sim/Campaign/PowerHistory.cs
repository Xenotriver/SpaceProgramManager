using System.Text.Json.Serialization;

namespace Sim.Campaign;

// Integrate the actual step durations. The last bin can be shorter than one
// hour, especially when flight events split a simulation step.
public sealed record PowerSample(double Start, double End, double GeneratedKwh, double RequestedKwh,
    double ServedKwh, double TransferredKwh, double LineLossKwh, double BatteryLossKwh, double StoredKwh)
{
    [JsonIgnore] public double Hours => End - Start;
    [JsonIgnore] public double GenerationKw => GeneratedKwh / Hours;
    [JsonIgnore] public double DemandKw => RequestedKwh / Hours;
    [JsonIgnore] public double ServedKw => ServedKwh / Hours;

    internal PowerSample Append(PowerSample next) => new(Start, next.End,
        GeneratedKwh + next.GeneratedKwh, RequestedKwh + next.RequestedKwh, ServedKwh + next.ServedKwh,
        TransferredKwh + next.TransferredKwh, LineLossKwh + next.LineLossKwh,
        BatteryLossKwh + next.BatteryLossKwh, next.StoredKwh);

    internal bool Valid(double previous) => Start >= previous && Hours is > 0 and <= 1.000000001
        && GeneratedKwh >= 0 && RequestedKwh >= ServedKwh && ServedKwh >= 0
        && TransferredKwh >= LineLossKwh && LineLossKwh >= 0 && BatteryLossKwh >= 0 && StoredKwh >= 0
        && double.IsFinite(GenerationKw + DemandKw + TransferredKwh + BatteryLossKwh + StoredKwh);
}

public sealed partial class PowerGrid
{
    public const int HistoryLimit = 720;
    public List<PowerSample> History { get; init; } = [];
    private double _generatedKw;
    private double _requestedKw;
    private double _servedKw;

    internal bool ValidHistory(double now)
    {
        if (History == null || History.Count > HistoryLimit) return false;
        double previous = 0;
        foreach (var sample in History)
        {
            if (sample == null || sample.End > now || !sample.Valid(previous)) return false;
            previous = sample.End;
        }
        return true;
    }

    private void RecordPower(double end, double stored, double batteryLoss)
    {
        double transferred = 0, losses = 0;
        void Count(PowerLink link)
        {
            transferred += link.FlowKw;
            losses += link.FlowKw * link.Loss;
        }
        foreach (var link in Links) Count(link);
        if (_connectors != null)
            foreach (var module in _connectors) Count(module.Cable);
        var start = History.Count > 0 && Math.Abs(History[^1].End - (end - _hours)) < 1e-9
            ? History[^1].End : Math.Max(0, end - _hours);
        var sample = new PowerSample(start, end, _generatedKw * _hours, _requestedKw * _hours,
            _servedKw * _hours, transferred * _hours, losses * _hours, batteryLoss, stored);
        if (History.Count > 0 && History[^1].End == start && end - History[^1].Start <= 1 + 1e-9)
            History[^1] = History[^1].Append(sample);
        else
        {
            if (History.Count == HistoryLimit) History.RemoveAt(0);
            History.Add(sample);
        }
    }
}

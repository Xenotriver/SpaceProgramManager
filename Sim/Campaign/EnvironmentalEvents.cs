using Sim.Buildings;
using Sim.Time;
using Sim.World;

namespace Sim.Campaign;

[Flags]
public enum Exposure { None = 0, AirborneDust = 1, SolarActivity = 2, ThinAtmosphere = 4 }

public sealed record EnvironmentalEvent(
    string Id, string Name, Exposure Requires, double DailyChance, double Hours,
    string ProtectionTech, double SolarLoss = 0, double TravelLoss = 0,
    bool RadioBlackout = false, double ImpactSeverity = 0);

public static class EnvironmentalCatalogue
{
    public static IReadOnlyList<EnvironmentalEvent> All { get; } = new EnvironmentalEvent[]
    {
        new(EventCatalogue.DustStormId, "Dust storm", Exposure.AirborneDust, 0.035, 24,
            "advanced_habitats", SolarLoss: 0.8, TravelLoss: 0.5),
        new("solar_storm", "Solar storm", Exposure.SolarActivity, 0.015, 8,
            "deep_space_comms", SolarLoss: 0.3, RadioBlackout: true),
        new("nearby_impact", "Nearby meteorite impact", Exposure.ThinAtmosphere, 0.005, 6,
            "advanced_habitats", TravelLoss: 0.6, ImpactSeverity: 0.65),
    };

    public static Exposure Conditions(string body) => body switch
    {
        KnownBodies.Mars => Exposure.AirborneDust | Exposure.SolarActivity | Exposure.ThinAtmosphere,
        KnownBodies.Moon => Exposure.SolarActivity | Exposure.ThinAtmosphere,
        KnownBodies.Earth => Exposure.SolarActivity,
        _ => Exposure.None,
    };

    // One independent draw per body-day. Technical rolls, view switches and
    // decisions cannot move a storm or change the next day's probability.
    public static EnvironmentalEvent? ForDay(string body, ulong seed, long day, out ulong target)
    {
        var exposure = Conditions(body);
        var random = new DeterministicRandom(seed ^ DeterministicRandom.SeedFrom((ulong)day)
            ^ ((ulong)exposure << 56));
        var roll = random.NextDouble();
        target = random.NextULong();
        foreach (var item in All)
        {
            if ((exposure & item.Requires) != item.Requires) continue;
            roll -= item.DailyChance;
            if (roll < 0) return item;
        }
        return null;
    }
}

public sealed partial class CampaignState
{
    private void CheckEnvironment(double previousHour)
    {
        var day = (long)Math.Floor(Meta.GameTimeHours / 24);
        if (_developed.Count == 0 || day <= Math.Floor(previousHour / 24)) return;
        var hazard = EnvironmentalCatalogue.ForDay(_world.BodyKey, Meta.RngSeed, day, out var target);
        if (hazard is null) return;
        var region = _developed.ElementAt((int)(target % (ulong)_developed.Count));
        var summary = $"{hazard.Name} · H3 {region} · {hazard.Hours:0} h";
        if (hazard.SolarLoss > 0) summary += $" · solar −{hazard.SolarLoss * Vulnerability(hazard):P0}";
        if (hazard.TravelLoss > 0) summary += $" · travel −{hazard.TravelLoss * Vulnerability(hazard):P0}";
        if (hazard.RadioBlackout && !IsTechUnlocked(hazard.ProtectionTech)) summary += " · radio blackout";
        if ((hazard.ImpactSeverity > 0 || hazard.RadioBlackout && !IsTechUnlocked(hazard.ProtectionTech))
            && Meta.Economy?.Grid.Links.FirstOrDefault(l => l.Online &&
                (SurfaceRegion(l.A) == region || SurfaceRegion(l.B) == region)) is { } line
            && line.Trip(hazard.ImpactSeverity > 0 ? LineFault.Impact : LineFault.Surge))
            summary += $" · line {line.A} ↔ {line.B} down";
        if (hazard.ImpactSeverity > 0)
        {
            var trip = Meta.Economy?.Surface.FirstOrDefault(s => s.Rescue == null && s.RoverId != null
                && Meta.Rovers.Any(r => r.Id == s.RoverId && r.LocationRegion == region));
            // Reuse the daily target draw so adding freight never changes the event sequence.
            if (trip != null)
            {
                var severity = (target >> 62) == 0 ? 1 : hazard.ImpactSeverity;
                DamageCarrier(trip.Id, CampaignDefaults.DefaultRoverHealth * severity * Vulnerability(hazard));
            }
            var building = Buildings(region)
                .Where(b => !b.HasDamage && b.Status is BuildingStatus.Operational or BuildingStatus.Idle)
                .OrderBy(b => b.Id).FirstOrDefault();
            if (building is not null)
            {
                var damage = TryDamageBuilding(region, building.Id, FailureCatalogue.MicrometeoriteId,
                    hazard.ImpactSeverity * Vulnerability(hazard));
                summary += $" · {damage.Message}";
            }
        }
        Meta.AppendEventLog(new CampaignEventLogEntry
        {
            BodyKey = _world.BodyKey, TargetRegion = region, GameHour = day * 24.0,
            DefId = hazard.Id, Summary = summary,
        });
        MaintenanceNotice?.Invoke(summary);
    }

    private double Vulnerability(EnvironmentalEvent hazard)
        => IsTechUnlocked(hazard.ProtectionTech) ? 0.5 : 1;

    // All durations are at most a day, shorter than the bounded history window.
    public EnvironmentalEvent? ActiveEnvironment(ulong region) => EnvironmentAt(region, Meta.GameTimeHours);

    private EnvironmentalEvent? EnvironmentAt(ulong region, double hour)
    {
        for (var i = Meta.EventLog.Count - 1; i >= 0; i--)
        {
            var entry = Meta.EventLog[i];
            var age = hour - entry.GameHour;
            if (age >= 24) break;
            if (age < 0 || entry.BodyKey != _world.BodyKey || entry.TargetRegion != region) continue;
            return EnvironmentalCatalogue.All.FirstOrDefault(e => e.Id == entry.DefId && age < e.Hours);
        }
        return null;
    }

    private double Generation(BuildingInstance building, BuildingDef def, EnvironmentalEvent? hazard)
    {
        var output = -def.PowerKw * building.Capacity;
        if (!def.Id.StartsWith("solar_array_", StringComparison.Ordinal)) return output;
        if (Meta.Economy is { Depot.Hex: not 0 }) return PanelOutput(building, def, hazard, Meta.GameTimeHours).OutputKw;
        return output * WeatherFactor(hazard);
    }

    private double WeatherFactor(EnvironmentalEvent? hazard) =>
        hazard == null ? 1 : 1 - hazard.SolarLoss * Vulnerability(hazard);

    public bool HasSurfaceLink(ulong region)
    {
        if (ActiveEnvironment(region) is { RadioBlackout: true } storm && !IsTechUnlocked(storm.ProtectionTech))
            return false;
        // Outposts use local radios until a relay network is installed.
        var installed = false;
        foreach (var building in Buildings(region))
        {
            if (building.DefId != "comms_relay" || building.Operation == OperationState.Construction) continue;
            installed = true;
            if (building.Operation is OperationState.Running or OperationState.Reduced) return true;
        }
        return !installed;
    }

    private double TravelLoss(ulong region)
    {
        if (!HasSurfaceLink(region)) return 1;
        var hazard = ActiveEnvironment(region);
        return hazard is null ? 0 : hazard.TravelLoss * Vulnerability(hazard);
    }

    private void DelaySurfaceTraffic(double hours)
    {
        foreach (var rover in Meta.Rovers)
        {
            if (rover.Status != RoverStatus.Enroute || rover.LocationRegion is not { } from
                || rover.DestinationRegion is not { } to) continue;
            rover.ArrivalGameHour += hours * Math.Max(TravelLoss(from), TravelLoss(to));
        }
    }
}

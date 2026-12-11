using Sim.Buildings;
using Sim.Mission;

namespace Sim.Campaign;

public sealed record LaunchComplex(bool Operational, double MaximumDiameterM,
    double MaximumWetMassKg, IReadOnlySet<string> Modules)
{
    public static LaunchComplex Inspect(IEnumerable<BuildingInstance> buildings)
    {
        var operational = buildings.Where(building =>
            building.Status == BuildingStatus.Operational && !building.Paused)
            .Select(building => building.DefId).ToHashSet(StringComparer.Ordinal);
        var hasPad = operational.Contains("landing_pad") || operational.Contains("offshore_pad");
        var heavy = operational.Contains("launch_trench") && operational.Contains("launch_tower")
            && operational.Contains("launch_fuel") && operational.Contains("launch_control")
            && operational.Contains("launch_hangar");
        return new LaunchComplex(hasPad, heavy ? 12 : 4, heavy ? 2_500_000 : 400_000, operational);
    }

    public string? Blocker(VehicleManifest vehicle, double diameterM)
    {
        if (!Operational) return "An operational local pad is required.";
        var wetMass = vehicle.PayloadKg + vehicle.Stages.Sum(stage => stage.DryMassKg + stage.PropellantKg);
        if (diameterM > MaximumDiameterM || wetMass > MaximumWetMassKg)
            return $"Launcher exceeds the pad rating ({MaximumDiameterM:0.#} m, {MaximumWetMassKg:N0} kg). "
                + "Power a hangar, fuel depot, trench, tower and launch control in this region.";
        return null;
    }
}

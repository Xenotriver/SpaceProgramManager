using Sim.Buildings;
using Sim.Hex;
using Sim.Site;

namespace Sim.Campaign;

public readonly record struct SolarReport(double Elevation, double Azimuth, double Horizon,
    double ClearSkyKw, double TerrainLossKw, double WeatherLossKw, double DamageLossKw, double OutputKw)
{
    public bool Night => Elevation <= 0;
    public bool Shaded => !Night && Elevation <= Horizon;
}

public sealed partial class CampaignState
{
    private sealed record SolarSite(double Latitude, double Longitude, double[] Horizon);
    private readonly Dictionary<ulong, SolarSite> _solarSites = [];

    public SolarReport? SolarAt(BuildingInstance panel)
    {
        if (Meta.Economy is not { Depot.Hex: not 0 } || !panel.DefId.StartsWith("solar_array_", StringComparison.Ordinal)
            || !_registry.TryGet(panel.DefId, out var def) || def == null) return null;
        return PanelOutput(panel, def, ActiveEnvironment(SurfaceRegion((ulong)panel.ParentHex)), Meta.GameTimeHours);
    }

    private (double Day, double Year) SolarCycle => _world.BodyKey switch
    {
        "moon" => (708.734, 8766.0),
        "mars" => (24.6597, 16488.0),
        _ => (24.0, 8766.0)
    };

    private SolarReport PanelOutput(BuildingInstance panel, BuildingDef def, EnvironmentalEvent? hazard, double t)
    {
        var hex = (ulong)panel.ParentHex;
        if (!_solarSites.TryGetValue(hex, out var site))
        {
            var (lat, lon) = HexGrid.ToLatLon(panel.ParentHex);
            _solarSites[hex] = site = new(lat, lon, TerrainHorizon.ForSite(_world, panel.ParentHex));
        }
        var (day, year) = SolarCycle;
        var (elevation, azimuth) = SolarExposure.Position(site.Latitude, _siteConfig.AxialTiltDeg,
            360 * t / year, 360 * t / day + site.Longitude);
        var horizon = Math.Max(0, site.Horizon[(int)(azimuth * site.Horizon.Length / 360)]);
        var clear = -def.PowerKw * Math.Max(0, Math.Sin(elevation * Math.PI / 180));
        var direct = elevation > horizon ? clear : 0;
        var weather = direct * WeatherFactor(hazard);
        var usable = weather * panel.Capacity;
        var output = panel.Status == BuildingStatus.Operational && !panel.Paused ? usable : 0;
        return new(elevation, azimuth, horizon, clear, clear - direct, direct - weather, weather - usable, output);
    }
}

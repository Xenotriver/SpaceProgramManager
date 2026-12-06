namespace Sim.Site;

/// <summary>Annual fraction of local time with the Sun above a chosen horizon.</summary>
public static class SolarExposure
{
    public static double AnnualDaylightFraction(double latitudeDeg, double axialTiltDeg,
        double horizonDeg = 0)
    {
        if (!double.IsFinite(latitudeDeg) || latitudeDeg is < -90 or > 90
            || !double.IsFinite(axialTiltDeg) || axialTiltDeg is < 0 or > 90
            || !double.IsFinite(horizonDeg) || horizonDeg is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(latitudeDeg), "Invalid solar geometry.");

        var latitude = latitudeDeg * Math.PI / 180;
        var tilt = axialTiltDeg * Math.PI / 180;
        var horizon = horizonDeg * Math.PI / 180;
        const int seasons = 96;
        double annual = 0;
        for (var season = 0; season < seasons; season++)
        {
            // Sample the centre of each equal-length orbital phase interval.
            var phase = 2 * Math.PI * (season + 0.5) / seasons;
            var declination = Math.Asin(Math.Sin(tilt) * Math.Sin(phase));
            var dailySwing = Math.Cos(latitude) * Math.Cos(declination);
            var noonOffset = Math.Sin(latitude) * Math.Sin(declination);
            if (dailySwing < 1e-12)
            {
                annual += noonOffset >= Math.Sin(horizon) ? 1 : 0;
                continue;
            }
            var crossing = (Math.Sin(horizon) - noonOffset) / dailySwing;
            annual += crossing <= -1 ? 1 : crossing >= 1 ? 0 : Math.Acos(crossing) / Math.PI;
        }
        return annual / seasons;
    }
}

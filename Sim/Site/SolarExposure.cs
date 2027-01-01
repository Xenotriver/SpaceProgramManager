namespace Sim.Site;

/// <summary>Geometric sunlight in a circular orbit with uniform seasonal phase.</summary>
public static class SolarExposure
{
    /// <summary>Elevation in degrees. Phase starts at northern spring, hour angle at local noon.</summary>
    public static double ElevationDeg(double latitudeDeg, double axialTiltDeg,
        double phaseDeg, double hourAngleDeg) =>
        Position(latitudeDeg, axialTiltDeg, phaseDeg, hourAngleDeg).Elevation;

    /// <summary>Azimuth runs clockwise from north. Positive hour angles are west of noon.</summary>
    public static (double Elevation, double Azimuth) Position(double latitudeDeg, double axialTiltDeg,
        double phaseDeg, double hourAngleDeg)
    {
        Validate(latitudeDeg, axialTiltDeg, 0);
        if (!double.IsFinite(phaseDeg)) throw new ArgumentOutOfRangeException(nameof(phaseDeg));
        if (!double.IsFinite(hourAngleDeg)) throw new ArgumentOutOfRangeException(nameof(hourAngleDeg));
        var (sinLat, cosLat) = Math.SinCos(latitudeDeg * Math.PI / 180);
        var (offset, swing, sinDec, cosDec) = DailyGeometry(sinLat, cosLat, Math.Sin(axialTiltDeg * Math.PI / 180),
            phaseDeg % 360 * Math.PI / 180);
        var (sinHour, cosHour) = Math.SinCos(hourAngleDeg % 360 * Math.PI / 180);
        var elevation = Math.Asin(Math.Clamp(offset + swing * cosHour, -1, 1)) * 180 / Math.PI;
        var north = cosLat * sinDec - sinLat * cosDec * cosHour;
        var azimuth = Math.Atan2(-cosDec * sinHour, north) * 180 / Math.PI;
        return (elevation, (azimuth + 360) % 360);
    }

    private static (double Offset, double Swing, double SinDec, double CosDec) DailyGeometry(
        double sinLat, double cosLat, double sinTilt, double phase)
    {
        var sinDec = sinTilt * Math.Sin(phase);
        var cosDec = Math.Sqrt(1 - sinDec * sinDec);
        return (sinLat * sinDec, cosLat * cosDec, sinDec, cosDec);
    }

    public static double AnnualDaylightFraction(double latitudeDeg, double axialTiltDeg,
        double horizonDeg = 0)
        => AnnualDaylightFraction(latitudeDeg, axialTiltDeg, horizonDeg, []);

    private static void Validate(double latitudeDeg, double axialTiltDeg, double horizonDeg)
    {
        if (!double.IsFinite(latitudeDeg) || latitudeDeg is < -90 or > 90
            || !double.IsFinite(axialTiltDeg) || axialTiltDeg is < 0 or > 90
            || !double.IsFinite(horizonDeg) || horizonDeg is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(latitudeDeg), "Invalid solar geometry.");
    }

    internal static double AnnualDaylightFraction(double latitudeDeg, double axialTiltDeg,
        double horizonDeg, double[] skylineDeg)
    {
        Validate(latitudeDeg, axialTiltDeg, horizonDeg);
        var (sinLat, cosLat) = Math.SinCos(latitudeDeg * Math.PI / 180);
        var sinTilt = Math.Sin(axialTiltDeg * Math.PI / 180);
        var minimum = Math.Sin(horizonDeg * Math.PI / 180);
        var maximum = minimum;
        var skyline = new double[skylineDeg.Length];
        for (int i = 0; i < skyline.Length; i++)
        {
            skyline[i] = Math.Sin(Math.Max(horizonDeg, skylineDeg[i]) * Math.PI / 180);
            maximum = Math.Max(maximum, skyline[i]);
        }
        const int seasons = 96;
        double annual = 0;
        for (var season = 0; season < seasons; season++)
        {
            // Sample the centre of each equal-length orbital phase interval.
            var phase = 2 * Math.PI * (season + 0.5) / seasons;
            var (offset, swing, sinDec, cosDec) = DailyGeometry(sinLat, cosLat, sinTilt, phase);
            var daylight = HalfDayAngle(minimum, offset, swing);
            if (maximum <= minimum || daylight == 0)
            {
                annual += daylight / Math.PI;
                continue;
            }

            // Integrate the unobstructed midday arc exactly. Only the two
            // remaining arcs can be shadowed, including during polar day.
            var clear = HalfDayAngle(maximum, offset, swing);
            const int steps = 24;
            var step = (daylight - clear) / steps;
            int visible = 0;
            for (int j = 0; j < steps; j++)
            {
                var (sinHour, cosHour) = Math.SinCos(clear + (j + 0.5) * step);
                var altitude = offset + swing * cosHour;
                var north = cosLat * sinDec - sinLat * cosDec * cosHour;
                var bearing = Math.Atan2(cosDec * sinHour, north);
                var morning = Math.Min((int)(bearing * skyline.Length / Math.Tau), skyline.Length - 1);
                if (altitude > skyline[morning]) visible++;
                if (altitude > skyline[skyline.Length - 1 - morning]) visible++;
            }
            annual += (clear + visible * step / 2) / Math.PI;
        }
        return annual / seasons;
    }

    // Positive hour angle from noon to the threshold crossing, in radians.
    private static double HalfDayAngle(double threshold, double offset, double swing)
    {
        if (swing < 1e-12) return offset > threshold ? Math.PI : 0;
        return Math.Acos(Math.Clamp((threshold - offset) / swing, -1, 1));
    }
}

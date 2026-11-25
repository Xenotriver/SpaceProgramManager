namespace Sim.Hardware;

/// <summary>
/// Deterministic Earth-standard atmosphere used by the hardware test stand.
/// Geometric altitude (km ASL) is converted to geopotential height, then ISA
/// layers are integrated through 86 km with an isothermal tail to 100 km.
/// </summary>
public static class StandardAtmosphere
{
    private const double SeaLevelPressurePa = 101325.0;
    private const double EarthRadiusM = 6_356_766.0;
    private const double GravityMps2 = 9.80665;
    private const double AirGasConstant = 287.05287;

    private static readonly double[] BaseHeightsM =
    {
        0, 11_000, 20_000, 32_000, 47_000, 51_000, 71_000, 86_000,
    };

    private static readonly double[] BaseTemperaturesK =
    {
        288.15, 216.65, 216.65, 228.65, 270.65, 270.65, 214.65, 186.87,
    };

    private static readonly double[] BasePressuresPa =
    {
        101_325.0, 22_632.06, 5_474.889, 868.0187, 110.9063, 66.93887, 3.956392, 0.3734,
    };

    private static readonly double[] LapseRatesKPerM =
    {
        -0.0065, 0.0, 0.001, 0.0028, 0.0, -0.0028, -0.002, 0.0,
    };

    public static double PressurePaAtAltitudeKm(double altitudeKm)
    {
        if (!double.IsFinite(altitudeKm))
            return SeaLevelPressurePa;

        var geometricM = Math.Clamp(altitudeKm, 0, 100) * 1000.0;
        var heightM = EarthRadiusM * geometricM / (EarthRadiusM + geometricM);

        if (heightM > BaseHeightsM[^1])
        {
            var tailDelta = heightM - BaseHeightsM[^1];
            return BasePressuresPa[^1] * Math.Exp(
                -GravityMps2 * tailDelta / (AirGasConstant * BaseTemperaturesK[^1]));
        }

        var layer = BaseHeightsM.Length - 2;
        for (var i = 0; i < BaseHeightsM.Length - 1; i++)
        {
            if (heightM <= BaseHeightsM[i + 1])
            {
                layer = i;
                break;
            }
        }

        var delta = heightM - BaseHeightsM[layer];
        var baseTemperature = BaseTemperaturesK[layer];
        var basePressure = BasePressuresPa[layer];
        var lapse = LapseRatesKPerM[layer];

        if (Math.Abs(lapse) < 1e-12)
            return basePressure * Math.Exp(-GravityMps2 * delta / (AirGasConstant * baseTemperature));

        var temperature = baseTemperature + lapse * delta;
        return basePressure * Math.Pow(temperature / baseTemperature, -GravityMps2 / (AirGasConstant * lapse));
    }

    public static double PressureBarAtAltitudeKm(double altitudeKm) =>
        PressurePaAtAltitudeKm(altitudeKm) / 1e5;
}

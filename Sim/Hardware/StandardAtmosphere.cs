namespace Sim.Hardware;

/// <summary>
/// Deterministic Earth-standard atmosphere used by the hardware test stand.
/// Geometric altitude (km ASL) is converted to geopotential height, then ISA
/// layers are integrated through 86 geopotential km with an isothermal tail to 100 km ASL.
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
        288.15, 216.65, 216.65, 228.65, 270.65, 270.65, 214.65, 184.65,
    };

    private static readonly double[] LapseRatesKPerM =
    {
        -0.0065, 0.0, 0.001, 0.0028, 0.0, -0.0028, -0.002, 0.0,
    };

    private static readonly double[] BasePressuresPa = BuildBasePressures();

    public static double PressurePaAtAltitudeKm(double altitudeKm)
    {
        if (!double.IsFinite(altitudeKm))
            return SeaLevelPressurePa;

        var geometricM = Math.Clamp(altitudeKm, 0, 100) * 1000.0;
        var heightM = EarthRadiusM * geometricM / (EarthRadiusM + geometricM);

        var layer = 0;
        while (layer + 1 < BaseHeightsM.Length && heightM >= BaseHeightsM[layer + 1])
            layer++;
        return PressureInLayer(layer, heightM - BaseHeightsM[layer], BasePressuresPa[layer]);
    }

    private static double[] BuildBasePressures()
    {
        var pressures = new double[BaseHeightsM.Length];
        pressures[0] = SeaLevelPressurePa;
        for (var layer = 0; layer + 1 < pressures.Length; layer++)
        {
            pressures[layer + 1] = PressureInLayer(layer,
                BaseHeightsM[layer + 1] - BaseHeightsM[layer], pressures[layer]);
        }
        return pressures;
    }

    private static double PressureInLayer(int layer, double delta, double basePressure)
    {
        var baseTemperature = BaseTemperaturesK[layer];
        var lapse = LapseRatesKPerM[layer];

        if (Math.Abs(lapse) < 1e-12)
            return basePressure * Math.Exp(-GravityMps2 * delta / (AirGasConstant * baseTemperature));

        var temperature = baseTemperature + lapse * delta;
        return basePressure * Math.Pow(temperature / baseTemperature, -GravityMps2 / (AirGasConstant * lapse));
    }

    public static double PressureBarAtAltitudeKm(double altitudeKm) =>
        PressurePaAtAltitudeKm(altitudeKm) / 1e5;
}

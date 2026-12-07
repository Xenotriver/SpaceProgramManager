namespace Sim.Hardware;

public sealed record EnginePreset(
    string Id, string Name, EngineDesign Design, int Credits, int Metals, int Hours,
    bool Stylized = false, string? RequiredTech = null);

/// <summary>Ready-made test-stand designs and separate gameplay production costs.</summary>
public static class EnginePresetCatalogue
{
    public static IReadOnlyList<EnginePreset> All { get; } = Array.AsReadOnly(new[]
    {
        new EnginePreset("xlr11_rmi6000c4", "XLR11 (RMI 6000C4)", new EngineDesign
        {
            PropellantId = "lox-ethanol75",
            ChamberCount = 4,
            ThroatDiameterMm = 64,
            ExitDiameterMm = 114,
            NozzleLengthMm = 95,
            ChamberDiameterMm = 130,
            ChamberLengthMm = 380,
            ChamberPressureBar = 15.5,
            InjectorPressureDropBar = 3.5,
        }, 120_000, 12, 12),
        new EnginePreset("aerojet_wac_corporal", "WAC Corporal Sustainer", new EngineDesign
        {
            // The test stand uses the existing RFNA/Aniline benchmark for this sounding rocket.
            PropellantId = "rfna-aniline",
            ThroatDiameterMm = 55,
            ExitDiameterMm = 104,
            NozzleLengthMm = 92,
            ChamberDiameterMm = 140,
            ChamberLengthMm = 350,
            ChamberPressureBar = 20.6,
            InjectorPressureDropBar = 4.5,
            TestPropellantMassKg = 165,
        }, 65_000, 6, 8),
        new EnginePreset("tiny_tim_booster", "Tiny Tim", EngineDesign.SolidDefault,
            85_000, 8, 10, Stylized: true),
        new EnginePreset("v2_a4_model39", "A-4 Model 39", EngineDesign.TurbopumpDefault with
        {
            PropellantId = "lox-ethanol75",
            ChamberDiameterMm = 940,
            ChamberLengthMm = 1150,
            ThroatDiameterMm = 402,
            ExitDiameterMm = 740,
            NozzleLengthMm = 630,
            ChamberPressureBar = 15.2,
            InjectorPressureDropBar = 3.8,
            TestPropellantMassKg = 9000,
        }, 280_000, 25, 24),
        new EnginePreset("glushko_rd100", "RD-100", EngineDesign.TurbopumpDefault with
        {
            PropellantId = "lox-ethanol75",
            ChamberDiameterMm = 940,
            ChamberLengthMm = 1150,
            ThroatDiameterMm = 402,
            ExitDiameterMm = 740,
            NozzleLengthMm = 630,
            ChamberPressureBar = 15.9,
            InjectorPressureDropBar = 4,
            TestPropellantMassKg = 9000,
        }, 310_000, 30, 28, Stylized: true),
        new EnginePreset("xlr10_rm2_viking", "XLR10-RM-2 Viking", EngineDesign.TurbopumpDefault with
        {
            PropellantId = "lox-ethanol",
            ThroatDiameterMm = 203,
            ExitDiameterMm = 405,
            NozzleLengthMm = 378,
            ChamberDiameterMm = 420,
            ChamberLengthMm = 750,
            ChamberPressureBar = 20.5,
            InjectorPressureDropBar = 4.5,
            TestPropellantMassKg = 4600,
        }, 220_000, 20, 20),
        new EnginePreset("ks50_liliput", "KS-50 Liliput", new EngineDesign
        {
            PropellantId = "lox-kerosene",
            ThroatDiameterMm = 83,
            ExitDiameterMm = 235,
            NozzleLengthMm = 284,
            ChamberDiameterMm = 160,
            ChamberLengthMm = 320,
            ChamberPressureBar = 60,
            InjectorPressureDropBar = 10,
        }, 100_000, 10, 12),
        new EnginePreset("rd107_1958", "RD-107 (1958)", EngineDesign.TurbopumpDefault with
        {
            PropellantId = "lox-kerosene",
            ChamberCount = 4,
            ChamberDiameterMm = 360,
            ChamberLengthMm = 700,
            ThroatDiameterMm = 180,
            ExitDiameterMm = 560,
            NozzleLengthMm = 1_100,
            ChamberPressureBar = 58.4,
            InjectorPressureDropBar = 12,
            TestPropellantMassKg = 35_000,
        }, 1_500_000, 110, 72, RequiredTech: "lunar_launchers"),
        new EnginePreset("rd108_1958", "RD-108 (1958)", EngineDesign.TurbopumpDefault with
        {
            PropellantId = "lox-kerosene",
            ChamberCount = 4,
            ChamberDiameterMm = 340,
            ChamberLengthMm = 690,
            ThroatDiameterMm = 190,
            ExitDiameterMm = 560,
            NozzleLengthMm = 1_050,
            ChamberPressureBar = 51,
            InjectorPressureDropBar = 10,
            TestPropellantMassKg = 75_000,
        }, 1_600_000, 120, 80, RequiredTech: "lunar_launchers"),
        new EnginePreset("rd0105_1958", "RD-0105 (1958)", EngineDesign.TurbopumpDefault with
        {
            PropellantId = "lox-kerosene",
            ChamberDiameterMm = 190,
            ChamberLengthMm = 360,
            ThroatDiameterMm = 89,
            ExitDiameterMm = 380,
            NozzleLengthMm = 900,
            ChamberPressureBar = 45,
            InjectorPressureDropBar = 9,
            TestPropellantMassKg = 2_500,
        }, 550_000, 40, 40, RequiredTech: "lunar_launchers"),
    });

    public static EnginePreset? Find(string? id) =>
        All.FirstOrDefault(preset => string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase));
}

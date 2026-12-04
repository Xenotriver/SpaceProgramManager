namespace Sim.Hardware;

/// <summary>
/// Pure parameter-to-outcome engine model. No Godot, wall-clock or randomness:
/// the same design always produces the same result, including the burn curve.
/// </summary>
public static class EngineEvaluator
{
    internal const double StandardGravity = 9.80665;
    private const double SteelDensityKgM3 = 7850;
    private const double SteelAllowableStressPa = 180e6;
    private const double SeparationPressureRatio = 0.40;

    private sealed record NozzleFlow(
        double ExitPressurePa,
        double ExitMach,
        double ThrustCoefficient,
        double SeparationMargin,
        bool UnderExpanded);

    public static EnginePerformance Evaluate(EngineDesign design)
    {
        ArgumentNullException.ThrowIfNull(design);
        var normalized = design.Normalized();
        var performance = normalized.Architecture == EngineArchitecture.SolidMotor
            ? EvaluateSolid(normalized)
            : EvaluateLiquid(normalized);
        var count = normalized.ChamberCount;
        if (count > 1)
        {
            // Geometry and local flow describe one chamber; output and hardware mass are totals.
            performance = performance with
            {
                MassFlowKgS = performance.MassFlowKgS * count,
                ThrustN = performance.ThrustN * count,
                VacuumThrustN = performance.VacuumThrustN * count,
                BurnTimeS = performance.BurnTimeS / count,
                DryMassKg = performance.DryMassKg * count,
                CostCredits = performance.CostCredits * count,
                BurnCurve = performance.BurnCurve.Select(sample => sample with
                {
                    TimeS = sample.TimeS / count,
                    ThrustN = sample.ThrustN * count,
                    MassFlowKgS = sample.MassFlowKgS * count,
                }).ToArray(),
            };
        }
        return EngineCurve.Apply(normalized, performance);
    }

    private static EnginePerformance EvaluateLiquid(EngineDesign design)
    {
        var pair = HardwareCatalogue.GetLiquid(design.PropellantId);
        var throatArea = ThroatArea(design.ThroatDiameterMm);
        var chamberArea = Math.PI * Math.Pow(design.ChamberDiameterMm / 2000.0, 2);
        var chamberVolume = design.ChamberMode == ChamberSizingMode.TargetLStar
            ? design.TargetLStarM * throatArea
            : chamberArea * (design.ChamberLengthMm / 1000.0);
        var chamberLengthM = chamberVolume / chamberArea;
        var lStar = chamberVolume / throatArea;
        var chamberPressurePa = design.ChamberPressureBar * 1e5;
        var ambientPa = StandardAtmosphere.PressurePaAtAltitudeKm(design.TestAltitudeKm);
        var injectorRatio = design.InjectorPressureDropBar / Math.Max(0.1, design.ChamberPressureBar);

        var contour = NozzleMath.Build(
            design,
            design.ThroatDiameterMm,
            design.ExitDiameterMm,
            design.NozzleLengthMm,
            design.Quality);

        var lStarRatio = lStar / pair.OptimalLStarM;
        var lStarPenalty = Math.Min(1.0, Math.Abs(Math.Log(Math.Max(0.01, lStarRatio))) / Math.Log(3.0));
        var injectorEfficiency = 0.97 + 0.03 * Clamp(injectorRatio / 0.20, 0, 1)
                                 - 0.04 * Math.Max(0, injectorRatio - 0.50);
        var cstar = pair.CharacteristicVelocityMps
                    * Clamp(0.99 - 0.12 * lStarPenalty, 0.75, 0.99)
                    * Clamp(injectorEfficiency, 0.85, 1.0);

        var flow = NozzleFlowAt(
            chamberPressurePa,
            ambientPa,
            pair.Gamma,
            contour);
        var nominalMassFlow = chamberPressurePa * throatArea / cstar;
        var canBurn = chamberPressurePa > ambientPa;
        var massFlow = canBurn ? nominalMassFlow : 0;
        var thrust = flow.ThrustCoefficient * chamberPressurePa * throatArea;
        var vacuumFlow = NozzleFlowAt(chamberPressurePa, 0, pair.Gamma, contour);
        var vacuumThrust = vacuumFlow.ThrustCoefficient * chamberPressurePa * throatArea;
        var burnTime = canBurn ? design.TestPropellantMassKg / nominalMassFlow : 0;
        var totalImpulse = thrust * burnTime;
        var isp = canBurn ? thrust / (nominalMassFlow * StandardGravity) : 0;
        var vacuumIsp = vacuumThrust / (nominalMassFlow * StandardGravity);

        var flags = new List<StabilityFlag>();
        if (!canBurn)
            flags.Add(BelowAmbientFlag(canBurn));

        var maxPressure = design.Architecture == EngineArchitecture.PressureFed
            ? pair.MaxPressureFedPcBar
            : pair.MaxPumpPcBar;
        AddBenchmarkWarning(flags, "FEED_LIMIT", "Feed pressure benchmark",
            (design.ChamberPressureBar - maxPressure) / maxPressure, maximumPenalty: 0.16, maximumInstability: 0.28);

        if (injectorRatio < 0.12)
        {
            flags.Add(new StabilityFlag(
                "LOW_INJECTOR_DP",
                "Injector pressure drop too low",
                $"Injector ΔP/Pc is {injectorRatio:P1}; below 12% the feed coupling drives chugging.",
                Clamp((0.12 - injectorRatio) / 0.12, 0.1, 1),
                0.14,
                0.42));
        }
        else if (injectorRatio > 0.50)
        {
            flags.Add(new StabilityFlag(
                "HIGH_INJECTOR_DP",
                "Injector pressure drop high",
                "Stable, but tank pressure and injector heat load are costly.",
                0.25,
                0.04,
                0.02));
        }

        if (lStar < pair.MinLStarM || lStar > pair.MaxLStarM)
        {
            var distance = lStar < pair.MinLStarM
                ? (pair.MinLStarM - lStar) / pair.MinLStarM
                : (lStar - pair.MaxLStarM) / pair.MaxLStarM;
            flags.Add(new StabilityFlag(
                lStar < pair.MinLStarM ? "LSTAR_SHORT" : "LSTAR_LONG",
                lStar < pair.MinLStarM ? "Chamber too short" : "Chamber too long",
                $"L* is {lStar:F2} m; this pair prefers {pair.MinLStarM:F2}-{pair.MaxLStarM:F2} m.",
                Clamp(distance, 0.1, 1),
                0.10,
                0.24));
        }

        AddNozzleFlags(flags, flow, design);

        if (design.Architecture == EngineArchitecture.TurbopumpOpenExhaust
            && design.PumpMarginPercent < 15)
        {
            flags.Add(new StabilityFlag(
                "LOW_PUMP_MARGIN",
                "Pump margin low",
                "Cavitation margin below 15% risks rough combustion and turbopumps starvation.",
                Clamp((15 - design.PumpMarginPercent) / 15, 0.1, 1),
                0.12,
                0.22));
        }

        AddDevelopmentFlag(flags, design.DevelopmentPace);

        var chamberWallM = Clamp(
            chamberArea > 0 ? Math.Sqrt(chamberArea) * chamberPressurePa / (2 * SteelAllowableStressPa) * 3 : 0.002,
            0.0015,
            0.02);
        var chamberMass = chamberArea * 2 * Math.PI * chamberLengthM * chamberWallM * SteelDensityKgM3 * 1.25;
        var nozzleSurface = Math.PI * (design.ThroatDiameterMm + design.ExitDiameterMm) / 2000.0
                            * Math.Sqrt(
                                Math.Pow(design.NozzleLengthMm / 1000.0, 2)
                                + Math.Pow((design.ExitDiameterMm - design.ThroatDiameterMm) / 2000.0, 2));
        var nozzleThickness = Clamp(0.0015 + chamberPressurePa / 1e7 * 0.0015, 0.0015, 0.006);
        var nozzleMass = nozzleSurface * nozzleThickness * SteelDensityKgM3;
        var injectorMass = chamberArea * 18;
        var pumpMass = design.Architecture == EngineArchitecture.TurbopumpOpenExhaust
            ? 8 + design.ChamberPressureBar * 0.35
            : 0;
        var dryMass = chamberMass + nozzleMass + injectorMass + pumpMass + 4;

        var complexity = Clamp(
            0.20 + pair.DevelopmentDifficulty * 0.35 + design.ChamberPressureBar / 160
            + contour.ExpansionRatio / 200 + (design.Architecture == EngineArchitecture.TurbopumpOpenExhaust ? 0.15 : 0),
            0,
            1);
        var (reliability, instability, rudRisk) = Reliability(0.975, flags, design.DevelopmentPace);
        var cost = (12000 + dryMass * 7500 + complexity * 40000 + design.ChamberPressureBar * 250
                    + (pair.Hypergolic ? 15000 : 0)) * (1 + 0.6 * design.DevelopmentPace);
        var developmentMonths = (8 + 24 * complexity) / (0.65 + 0.7 * design.DevelopmentPace);

        return new EnginePerformance(
            design,
            pair.Label,
            pair.Fidelity,
            design.ChamberPressureBar,
            chamberVolume,
            lStar,
            throatArea,
            contour.ExpansionRatio,
            cstar,
            massFlow,
            thrust,
            vacuumThrust,
            isp,
            vacuumIsp,
            burnTime,
            totalImpulse,
            design.TestPropellantMassKg,
            dryMass,
            complexity,
            developmentMonths,
            cost,
            reliability,
            instability,
            rudRisk,
            flow.ExitPressurePa / 1e5,
            flow.ExitMach,
            contour,
            flags,
            canBurn ? BuildLiquidBurnCurve(burnTime, chamberPressurePa, thrust, massFlow, 12) : Array.Empty<BurnSample>());
    }

    private static EnginePerformance EvaluateSolid(EngineDesign design)
    {
        var propellant = HardwareCatalogue.GetSolid(design.PropellantId);
        var curve = BurnAreaCatalogue.For(design.Grain);
        var throatArea = ThroatArea(design.ThroatDiameterMm);
        var ambientPa = StandardAtmosphere.PressurePaAtAltitudeKm(design.TestAltitudeKm);
        var contour = NozzleMath.Build(
            design,
            design.ThroatDiameterMm,
            design.ExitDiameterMm,
            design.NozzleLengthMm,
            design.Quality);

        var outerRadiusM = design.GrainOuterDiameterMm / 2000.0;
        var webM = design.GrainWebMm / 1000.0;
        var grainLengthM = design.GrainLengthMm / 1000.0;
        var innerRadiusM = Math.Max(outerRadiusM - webM, outerRadiusM * 0.08);
        var baseBurnArea = design.Grain == GrainGeometry.EndBurner
            ? Math.PI * outerRadiusM * outerRadiusM
            : curve.InitialAreaFactor * 2 * Math.PI * innerRadiusM * grainLengthM;
        var effectiveCstar = propellant.CharacteristicVelocityMps * 0.96;
        var steps = design.Quality == EngineQuality.Accurate ? 128 : 48;
        var regressionStepM = webM / steps;

        var burnSamples = new List<BurnSample>();
        var seconds = 0.0;
        var impulse = 0.0;
        var pressureTimeIntegral = 0.0;
        var propellantMass = 0.0;
        var minPressurePa = double.MaxValue;
        var maxPressurePa = 0.0;
        var minKn = double.MaxValue;
        var maxKn = 0.0;

        for (var i = 0; i < steps; i++)
        {
            var u = (i + 0.5) / steps;
            var burningArea = baseBurnArea * curve.At(u);
            var pressurePa = SolveSolidPressure(burningArea, throatArea, propellant, effectiveCstar);
            var kn = burningArea / throatArea;
            var burnRate = propellant.BurnRateCoefficientSi
                           * Math.Pow(pressurePa, propellant.BurnRateExponent);
            var stepSeconds = regressionStepM / Math.Max(1e-6, burnRate);
            var flow = NozzleFlowAt(pressurePa, ambientPa, propellant.Gamma, contour);
            var massFlow = pressurePa * throatArea / effectiveCstar;
            var thrust = flow.ThrustCoefficient * pressurePa * throatArea;

            seconds += stepSeconds;
            impulse += thrust * stepSeconds;
            pressureTimeIntegral += pressurePa * stepSeconds;
            propellantMass += propellant.DensityKgM3 * burningArea * regressionStepM;
            minPressurePa = Math.Min(minPressurePa, pressurePa);
            maxPressurePa = Math.Max(maxPressurePa, pressurePa);
            minKn = Math.Min(minKn, kn);
            maxKn = Math.Max(maxKn, kn);

            if (i % 8 == 0 || i == steps - 1)
            {
                burnSamples.Add(new BurnSample(seconds, pressurePa / 1e5, thrust, kn, massFlow));
            }
        }

        var averagePressurePa = pressureTimeIntegral / Math.Max(1e-6, seconds);
        var averageFlow = NozzleFlowAt(averagePressurePa, ambientPa, propellant.Gamma, contour);
        var vacuumFlow = NozzleFlowAt(averagePressurePa, 0, propellant.Gamma, contour);
        var averageThrust = impulse / Math.Max(1e-6, seconds);
        var canBurn = maxPressurePa > ambientPa;
        var nominalMassFlow = propellantMass / Math.Max(1e-6, seconds);
        var vacuumThrust = vacuumFlow.ThrustCoefficient * averagePressurePa * throatArea;
        var isp = impulse / (Math.Max(1e-6, propellantMass) * StandardGravity);
        var vacuumIsp = vacuumThrust / (Math.Max(1e-6, nominalMassFlow) * StandardGravity);

        var flags = new List<StabilityFlag>();
        if (minPressurePa <= ambientPa)
            flags.Add(BelowAmbientFlag(canBurn));

        if (maxKn > propellant.MaxKn)
        {
            flags.Add(new StabilityFlag(
                "HIGH_KN",
                "High Kn",
                $"Peak Kn {maxKn:F0} exceeds the {propellant.MaxKn:F0} band; pressure and erosion rise sharply.",
                Clamp((maxKn - propellant.MaxKn) / propellant.MaxKn, 0.1, 1),
                0.13,
                0.34));
        }

        if (minKn < propellant.MinKn)
        {
            flags.Add(new StabilityFlag(
                "LOW_KN",
                "Low Kn",
                $"Minimum Kn {minKn:F0} is below the {propellant.MinKn:F0} stable burning floor.",
                Clamp((propellant.MinKn - minKn) / propellant.MinKn, 0.1, 1),
                0.15,
                0.30));
        }

        if (maxPressurePa > propellant.MaxChamberPressureBar * 1e5)
        {
            flags.Add(new StabilityFlag(
                "MOTOR_OVERPRESSURE",
                "Motor overpressure",
                "Predicted chamber pressure exceeds the grain/case limit.",
                Clamp((maxPressurePa / 1e5 - propellant.MaxChamberPressureBar) / propellant.MaxChamberPressureBar, 0.1, 1),
                0.18,
                0.38));
        }

        var maxBurnRate = propellant.BurnRateCoefficientSi
                          * Math.Pow(maxPressurePa, propellant.BurnRateExponent);
        if (maxKn > propellant.MaxKn * 0.85 && maxBurnRate > 0.012)
        {
            flags.Add(new StabilityFlag(
                "EROSIVE_BURNING",
                "Erosive burning risk",
                "High port velocity and burn rate can increase burning area beyond the curve model.",
                0.6,
                0.10,
                0.26));
        }

        if (curve.At(0.95) < 0.3)
        {
            flags.Add(new StabilityFlag(
                "SLIVER_TAIL",
                "Long sliver tail",
                "The grain leaves a low-thrust tail rather than a clean burn-out.",
                0.35,
                0.05,
                0.12));
        }

        if (webM > outerRadiusM * 0.9)
        {
            flags.Add(new StabilityFlag(
                "DEEP_WEB",
                "Deep web",
                "The port leaves a thin grain wall; case insulation and web tolerance dominate.",
                0.5,
                0.08,
                0.10));
        }

        AddNozzleFlags(flags, averageFlow, design);
        AddDevelopmentFlag(flags, design.DevelopmentPace);

        var chamberVolumeM3 = propellantMass / propellant.DensityKgM3;
        var lStar = chamberVolumeM3 / throatArea;
        var caseWallM = Clamp(
            outerRadiusM * maxPressurePa / (2 * SteelAllowableStressPa) * 3,
            0.002,
            0.03);
        var caseMass = 2 * Math.PI * outerRadiusM * grainLengthM * caseWallM * SteelDensityKgM3 * 1.3;
        var nozzleSurface = Math.PI * (design.ThroatDiameterMm + design.ExitDiameterMm) / 2000.0
                            * Math.Sqrt(
                                Math.Pow(design.NozzleLengthMm / 1000.0, 2)
                                + Math.Pow((design.ExitDiameterMm - design.ThroatDiameterMm) / 2000.0, 2));
        var nozzleMass = nozzleSurface * 0.004 * SteelDensityKgM3;
        var dryMass = caseMass + nozzleMass + 3;
        var complexity = Clamp(
            0.18 + propellant.DevelopmentDifficulty * 0.35 + curve.Points.Count * 0.02
            + contour.ExpansionRatio / 250 + maxKn / 2500,
            0,
            1);
        var (reliability, instability, rudRisk) = Reliability(0.965, flags, design.DevelopmentPace);
        var cost = (9000 + dryMass * 6000 + complexity * 30000 + propellantMass * 14)
                   * (1 + 0.6 * design.DevelopmentPace);
        var developmentMonths = (7 + 22 * complexity) / (0.65 + 0.7 * design.DevelopmentPace);

        return new EnginePerformance(
            design,
            propellant.Label,
            propellant.Fidelity,
            maxPressurePa / 1e5,
            chamberVolumeM3,
            lStar,
            throatArea,
            contour.ExpansionRatio,
            effectiveCstar,
            canBurn ? nominalMassFlow : 0,
            averageThrust,
            vacuumThrust,
            isp,
            vacuumIsp,
            canBurn ? seconds : 0,
            impulse,
            propellantMass,
            dryMass,
            complexity,
            developmentMonths,
            cost,
            reliability,
            instability,
            rudRisk,
            averageFlow.ExitPressurePa / 1e5,
            averageFlow.ExitMach,
            contour,
            flags,
            canBurn ? burnSamples : Array.Empty<BurnSample>());
    }

    private static NozzleFlow NozzleFlowAt(
        double chamberPressurePa,
        double ambientPa,
        double gamma,
        NozzleContour contour)
    {
        if (chamberPressurePa <= ambientPa)
            return new NozzleFlow(0, 0, 0, -1, false);

        var pressure = Math.Max(1, chamberPressurePa);
        var mach = NozzleMath.SupersonicMachForAreaRatio(Math.Max(1.001, contour.ExpansionRatio), gamma);
        var pressureRatio = NozzleMath.StaticPressureRatio(mach, gamma);
        var exitPressure = pressure * pressureRatio;
        var separationPressure = SeparationPressureRatio * ambientPa;
        var separationMargin = separationPressure > 0 ? (separationPressure - exitPressure) / separationPressure : -1;
        var effectiveExitPressure = Math.Max(exitPressure, separationPressure);
        var momentum = NozzleMath.MomentumCoefficient(pressureRatio, gamma) * contour.DivergenceEfficiency;
        var pressureTerm = (effectiveExitPressure - ambientPa) / pressure * contour.ExpansionRatio;
        var cf = Math.Max(0.05, momentum + pressureTerm);
        return new NozzleFlow(exitPressure, mach, cf, separationMargin, exitPressure > 1.8 * Math.Max(1, ambientPa));
    }

    private static StabilityFlag BelowAmbientFlag(bool canBurn) => new(
        "PRESSURE_BELOW_AMBIENT",
        "Chamber pressure at or below ambient",
        canBurn
            ? "Thrust is zero wherever chamber pressure is at or below ambient; this part of the curve is outside the flow model."
            : "No sustained exhaust at this test altitude. TEST is unavailable.",
        canBurn ? 0.5 : 1, 0, 0);

    private static void AddNozzleFlags(
        List<StabilityFlag> flags,
        NozzleFlow flow,
        EngineDesign design)
    {
        AddBenchmarkWarning(flags, "FLOW_SEPARATION", "Possible nozzle flow separation",
            flow.SeparationMargin, maximumPenalty: 0.10, maximumInstability: 0.34);
        if (flow.UnderExpanded)
        {
            flags.Add(new StabilityFlag(
                "UNDEREXPANSION",
                "Underexpanded plume",
                "Exit pressure is well above ambient; available expansion is being left on the table.",
                0.25,
                0.02,
                0.04));
        }

        var coneHalfAngleDeg = Math.Atan(
                                   Math.Max(0, design.ExitDiameterMm - design.ThroatDiameterMm) / 2
                                   / Math.Max(1, design.NozzleLengthMm)) * 180 / Math.PI;
        if (design.Nozzle == NozzleType.Conical && coneHalfAngleDeg > 28)
        {
            flags.Add(new StabilityFlag(
                "STEEP_DIVERGENCE",
                "Steep nozzle divergence",
                "A short cone wastes thrust in radial flow; a bell or longer cone recovers it.",
                0.35,
                0.05,
                0.08));
        }
    }

    private static void AddBenchmarkWarning(
        List<StabilityFlag> flags, string code, string title, double margin,
        double maximumPenalty, double maximumInstability)
    {
        // Gameplay uncertainty around a benchmark, not a physical limit or a second TEST roll.
        const double uncertainty = 0.05;
        const double fullPenaltyMargin = 0.50;
        if (margin <= -uncertainty)
            return;

        static double Severity(double value) => Math.Clamp(value / fullPenaltyMargin, 0, 1);
        var severity = Severity(margin);
        var detail = margin <= uncertainty ? "Near model boundary" : "Beyond model boundary";
        flags.Add(new StabilityFlag(code, title, detail, severity, maximumPenalty * severity, maximumInstability * severity)
        {
            AnomalyRange = new AnomalyPenaltyRange(
                maximumPenalty * Severity(margin - uncertainty),
                maximumPenalty * Severity(margin + uncertainty)),
        });
    }

    private static void AddDevelopmentFlag(List<StabilityFlag> flags, double pace)
    {
        if (pace <= 0.75)
        {
            return;
        }

        flags.Add(new StabilityFlag(
            "RUSHED_DEVELOPMENT",
            "Rushed development",
            "Compressed R&D leaves less time for defect detection.",
            Clamp((pace - 0.75) / 0.25, 0.1, 1),
            0.08 * Clamp((pace - 0.75) / 0.25, 0.1, 1),
            0));
    }

    private static (double Reliability, double Instability, bool RudRisk) Reliability(
        double baseline,
        IReadOnlyList<StabilityFlag> flags,
        double developmentPace)
    {
        var penalty = flags.Sum(flag => flag.ReliabilityPenalty);
        var reliability = Clamp(baseline - penalty - developmentPace * 0.09, 0.05, 0.995);
        var instability = Clamp(flags.Sum(flag => flag.VisualInstability), 0, 1);
        return (reliability, instability, reliability < 0.65 || instability > 0.80);
    }

    private static IReadOnlyList<BurnSample> BuildLiquidBurnCurve(
        double burnTime,
        double chamberPressurePa,
        double thrust,
        double massFlow,
        int count)
    {
        var samples = new List<BurnSample>(count);
        for (var i = 0; i < count; i++)
        {
            var fraction = (i + 1) / (double)count;
            samples.Add(new BurnSample(
                burnTime * fraction,
                chamberPressurePa / 1e5,
                thrust,
                0,
                massFlow));
        }

        return samples;
    }

    private static double ThroatArea(double diameterMm) =>
        Math.PI * Math.Pow(diameterMm / 2000.0, 2);

    private static double SolveSolidPressure(
        double burningArea,
        double throatArea,
        SolidPropellant propellant,
        double effectiveCstar)
    {
        var low = 1.0;
        var high = Math.Max(1e6, propellant.MaxChamberPressureBar * 3e5);

        double Residual(double pressurePa)
        {
            var generated = propellant.DensityKgM3 * burningArea * propellant.BurnRateCoefficientSi
                            * Math.Pow(pressurePa, propellant.BurnRateExponent);
            var exhausted = pressurePa * throatArea / effectiveCstar;
            return generated - exhausted;
        }

        for (var i = 0; i < 60; i++)
        {
            var mid = (low + high) * 0.5;
            if (Residual(mid) > 0)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        return (low + high) * 0.5;
    }

    private static double Clamp(double value, double min, double max) =>
        Math.Min(max, Math.Max(min, double.IsFinite(value) ? value : min));
}

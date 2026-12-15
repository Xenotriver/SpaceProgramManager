using Sim.Hardware;

namespace Sim.Tests;

public class EngineDesignerTests
{
    [Fact]
    public void ReadyMadePresets_AreDistinctCatalogueItemsAndUseAccurateConicalDesigns()
    {
        Assert.Equal(EnginePresetCatalogue.All.Count,
            EnginePresetCatalogue.All.Select(preset => preset.Id).Distinct().Count());
        foreach (var preset in EnginePresetCatalogue.All)
        {
            Assert.Same(preset, EnginePresetCatalogue.Find(preset.Id.ToUpperInvariant()));
            Assert.Equal(EngineQuality.Accurate, preset.Design.Quality);
            Assert.Equal(NozzleType.Conical, preset.Design.Nozzle);
            Assert.Equal(preset.Design, preset.Design.Normalized());
            Assert.True(double.IsFinite(EngineEvaluator.Evaluate(preset.Design).ThrustN));
        }
    }

    [Fact]
    public void Xlr11_UsesFourChambersWithSharedTestPropellantMass()
    {
        var design = EnginePresetCatalogue.Find("xlr11_rmi6000c4")!.Design;
        Assert.Equal(4, design.ChamberCount);
        Assert.Equal(64, design.ThroatDiameterMm);
        var one = EngineEvaluator.Evaluate(design with { ChamberCount = 1 });
        var cluster = EngineEvaluator.Evaluate(design);
        Assert.Equal(one.ThrustN * 4, cluster.ThrustN, 8);
        Assert.Equal(one.MassFlowKgS * 4, cluster.MassFlowKgS, 8);
        Assert.Equal(one.BurnTimeS / 4, cluster.BurnTimeS, 8);
        Assert.Equal(one.TotalImpulseNs, cluster.TotalImpulseNs, 8);
        Assert.Equal(one.BurnCurve[^1].ThrustN * 4, cluster.BurnCurve[^1].ThrustN, 8);
        Assert.Equal(4, (design with { ChamberCount = 100 }).Normalized().ChamberCount);
    }

    [Fact]
    public void Catalogues_HaveUniqueIdsAndKnownDefaults()
    {
        Assert.Equal(HardwareCatalogue.LiquidPairs.Count, HardwareCatalogue.LiquidPairs.Select(p => p.Id).Distinct().Count());
        Assert.Equal(HardwareCatalogue.SolidPropellants.Count, HardwareCatalogue.SolidPropellants.Select(p => p.Id).Distinct().Count());
        Assert.True(HardwareCatalogue.TryGetLiquid(HardwareCatalogue.DefaultLiquidPairId, out var liquid));
        Assert.True(HardwareCatalogue.TryGetSolid(HardwareCatalogue.DefaultSolidPropellantId, out var solid));
        Assert.NotNull(liquid);
        Assert.NotNull(solid);
        Assert.Contains("rfna-aniline", HardwareCatalogue.LiquidPairIds);
        Assert.Contains("lox-kerosene", HardwareCatalogue.LiquidPairIds);
        Assert.Contains("galcit-61c", HardwareCatalogue.SolidPropellantIds);
        Assert.Contains("ballistite", HardwareCatalogue.SolidPropellantIds);
    }

    [Fact]
    public void BurnAreaCurves_AreFiniteAndEndAtASliver()
    {
        foreach (var geometry in BurnAreaCatalogue.All)
        {
            var curve = BurnAreaCatalogue.For(geometry);
            for (var i = 0; i <= 20; i++)
            {
                Assert.True(double.IsFinite(curve.At(i / 20.0)), $"{geometry} curve at {i}/20");
                Assert.True(curve.At(i / 20.0) > 0, $"{geometry} area at {i}/20");
            }

            Assert.Equal(1.0, curve.At(0), 6);
            Assert.True(curve.At(1) < 0.2, $"{geometry} should end in a sliver");
        }
    }

    [Fact]
    public void NozzleMath_AreaRatioAndMach_AreSupersonicAndMonotonic()
    {
        var gamma = 1.22;
        var mach4 = NozzleMath.SupersonicMachForAreaRatio(4, gamma);
        var mach10 = NozzleMath.SupersonicMachForAreaRatio(10, gamma);
        Assert.True(mach4 > 1);
        Assert.True(mach10 > mach4);
        Assert.Equal(4, NozzleMath.AreaRatioAtMach(mach4, gamma), 3);
        Assert.Equal(10, NozzleMath.AreaRatioAtMach(mach10, gamma), 3);
        Assert.InRange(NozzleMath.StaticPressureRatio(mach4, gamma), 0.01, 0.5);
    }

    [Fact]
    public void NozzleContour_HitsBothEndpointsAndKeepsDivergenceEfficiencyInRange()
    {
        var design = new EngineDesign();
        foreach (var type in new[] { NozzleType.Conical, NozzleType.Bell })
        {
            var contour = NozzleMath.Build(
                design with { Nozzle = type },
                design.ThroatDiameterMm,
                design.ExitDiameterMm,
                design.NozzleLengthMm,
                EngineQuality.Accurate);
            Assert.Equal(0, contour.Throat.AxialMm, 6);
            Assert.Equal(design.ThroatDiameterMm / 2, contour.Throat.RadiusMm, 6);
            Assert.Equal(design.NozzleLengthMm, contour.Exit.AxialMm, 6);
            Assert.Equal(design.ExitDiameterMm / 2, contour.Exit.RadiusMm, 6);
            Assert.InRange(contour.DivergenceEfficiency, 0.55, 1.0);
            Assert.Equal(Math.Pow(design.ExitDiameterMm / design.ThroatDiameterMm, 2), contour.ExpansionRatio, 2);
        }
    }

    [Fact]
    public void StandardAtmosphere_FollowsGeopotentialPressureProfile()
    {
        Assert.Equal(101_325.0, StandardAtmosphere.PressurePaAtAltitudeKm(0), 1);
        Assert.Equal(22_699.94, StandardAtmosphere.PressurePaAtAltitudeKm(11), 1);
        Assert.Equal(5_529.31, StandardAtmosphere.PressurePaAtAltitudeKm(20), 1);
        Assert.Equal(115.9, StandardAtmosphere.PressurePaAtAltitudeKm(47), 1);
    }

    [Fact]
    public void StandardAtmosphere_FallsMonotonicallyToNearVacuum()
    {
        var previous = double.MaxValue;
        for (var altitudeKm = 0; altitudeKm <= 100; altitudeKm += 5)
        {
            var pressure = StandardAtmosphere.PressurePaAtAltitudeKm(altitudeKm);
            Assert.True(pressure < previous, $"pressure at {altitudeKm} km");
            previous = pressure;
        }

        Assert.InRange(previous, 0.01, 0.1);
        Assert.Equal(1.01325, StandardAtmosphere.PressureBarAtAltitudeKm(0), 5);
    }

    [Fact]
    public void StandardAtmosphere_ClampsOutOfRangeAndNonFiniteAltitudes()
    {
        Assert.Equal(101_325.0, StandardAtmosphere.PressurePaAtAltitudeKm(-10), 1);
        Assert.Equal(101_325.0, StandardAtmosphere.PressurePaAtAltitudeKm(double.NaN), 1);
        Assert.Equal(
            StandardAtmosphere.PressurePaAtAltitudeKm(100),
            StandardAtmosphere.PressurePaAtAltitudeKm(250),
            1);
    }

    [Fact]
    public void StandardAtmosphere_IsContinuousAtEachLayerBoundary()
    {
        const double radiusKm = 6356.766;
        foreach (var geopotentialKm in new[] { 11, 20, 32, 47, 51, 71, 86 })
        {
            var altitudeKm = radiusKm * geopotentialKm / (radiusKm - geopotentialKm);
            var below = StandardAtmosphere.PressurePaAtAltitudeKm(altitudeKm - 0.001);
            var above = StandardAtmosphere.PressurePaAtAltitudeKm(altitudeKm + 0.001);
            Assert.InRange(above / below, 0.999, 1.0);
        }
    }

    [Fact]
    public void LiquidDesign_BelowAmbientHasNoSustainedLocalBurn()
    {
        var design = EngineDesign.PressureFedDefault with
        {
            ChamberPressureBar = 1,
            ThrustCurve = EngineCurve.Preset("boost"),
        };
        var seaLevel = EngineEvaluator.Evaluate(design);
        var altitude = EngineEvaluator.Evaluate(design with { TestAltitudeKm = 20 });

        Assert.False(seaLevel.CanRunTest);
        Assert.Equal(0, seaLevel.ThrustN);
        Assert.Equal(0, seaLevel.MassFlowKgS);
        Assert.Empty(seaLevel.BurnCurve);
        Assert.Contains(seaLevel.Flags, flag => flag.Code == "PRESSURE_BELOW_AMBIENT");
        Assert.True(seaLevel.VacuumThrustN > 0);
        Assert.True(altitude.CanRunTest);
        Assert.True(altitude.ThrustN > 0);
        Assert.DoesNotContain(altitude.Flags, flag => flag.Code == "PRESSURE_BELOW_AMBIENT");
    }

    [Fact]
    public void SolidDesign_DoesNotReportThrustForSamplesBelowAmbient()
    {
        var result = EngineEvaluator.Evaluate(EngineDesign.SolidDefault with { ThroatDiameterMm = 60 });
        var lowPressure = result.BurnCurve.Where(sample => sample.ChamberPressureBar <= 1.01325).ToArray();

        Assert.True(result.CanRunTest);
        Assert.NotEmpty(lowPressure);
        Assert.All(lowPressure, sample => Assert.Equal(0, sample.ThrustN));
        Assert.Contains(result.Flags, flag => flag.Code == "PRESSURE_BELOW_AMBIENT");
    }

    [Fact]
    public void PressureFedBaseline_ProducesPlausibleThrustAndIsp()
    {
        var result = EngineEvaluator.Evaluate(new EngineDesign());
        Assert.Equal("RFNA / Aniline", result.PropellantLabel);
        Assert.Equal("historical benchmark", result.PropellantFidelity);
        Assert.InRange(result.ThrustN, 8000, 60000);
        Assert.InRange(result.SpecificImpulseS, 170, 240);
        Assert.InRange(result.VacuumSpecificImpulseS, result.SpecificImpulseS, 280);
        Assert.InRange(result.BurnTimeS, 1, 60);
        Assert.True(result.TotalImpulseNs > 0);
        Assert.NotEmpty(result.BurnCurve);
    }

    [Fact]
    public void LiquidDesign_LargerThroatRaisesThrustAndMassFlow()
    {
        var small = EngineEvaluator.Evaluate(new EngineDesign { ThroatDiameterMm = 40 });
        var large = EngineEvaluator.Evaluate(new EngineDesign { ThroatDiameterMm = 55 });
        Assert.True(large.ThrustN > small.ThrustN);
        Assert.True(large.MassFlowKgS > small.MassFlowKgS);
        Assert.True(large.BurnTimeS < small.BurnTimeS);
    }

    [Fact]
    public void LiquidDesign_HigherChamberPressureRaisesThrust()
    {
        var low = EngineEvaluator.Evaluate(new EngineDesign { ChamberPressureBar = 8 });
        var high = EngineEvaluator.Evaluate(new EngineDesign { ChamberPressureBar = 16 });
        Assert.True(high.ThrustN > low.ThrustN);
        Assert.True(high.SpecificImpulseS >= low.SpecificImpulseS - 0.5);
    }

    [Fact]
    public void LiquidDesign_MoreExpansionRaisesVacuumIspButSeparatesAtSeaLevel()
    {
        var compact = EngineEvaluator.Evaluate(new EngineDesign
        {
            ExitDiameterMm = 110,
            NozzleLengthMm = 500,
            TestAltitudeKm = 100,
        });
        var large = EngineEvaluator.Evaluate(new EngineDesign
        {
            ExitDiameterMm = 260,
            NozzleLengthMm = 900,
            TestAltitudeKm = 100,
        });
        Assert.True(large.VacuumSpecificImpulseS > compact.VacuumSpecificImpulseS);

        var seaLevel = EngineEvaluator.Evaluate(new EngineDesign
        {
            ExitDiameterMm = 260,
            NozzleLengthMm = 900,
            TestAltitudeKm = 0,
        });
        Assert.Contains(seaLevel.Flags, f => f.Code == "FLOW_SEPARATION");
    }

    [Fact]
    public void LiquidDesign_LStarModesResolveToTheSameCharacteristicLength()
    {
        var dimensions = EngineEvaluator.Evaluate(new EngineDesign
        {
            ChamberMode = ChamberSizingMode.Dimensions,
            ChamberDiameterMm = 180,
            ChamberLengthMm = 320,
        });
        var lStar = EngineEvaluator.Evaluate(new EngineDesign
        {
            ChamberMode = ChamberSizingMode.TargetLStar,
            ChamberDiameterMm = 180,
            TargetLStarM = dimensions.CharacteristicLengthM,
        });
        Assert.Equal(dimensions.CharacteristicLengthM, lStar.CharacteristicLengthM, 6);
        Assert.Equal(dimensions.ThrustN, lStar.ThrustN, 3);
    }

    [Fact]
    public void LiquidDesign_LowInjectorDropAddsChuggingFlagAndLowersReliability()
    {
        var stable = EngineEvaluator.Evaluate(new EngineDesign { InjectorPressureDropBar = 4 });
        var unstable = EngineEvaluator.Evaluate(new EngineDesign { InjectorPressureDropBar = 0.5 });
        Assert.DoesNotContain(stable.Flags, f => f.Code == "LOW_INJECTOR_DP");
        Assert.Contains(unstable.Flags, f => f.Code == "LOW_INJECTOR_DP");
        Assert.True(unstable.Instability > stable.Instability);
        Assert.True(unstable.Reliability < stable.Reliability);
    }

    [Fact]
    public void FeedBenchmark_UsesAContinuousPenaltyAcrossItsBoundary()
    {
        var design = EngineDesign.PressureFedDefault;
        var limit = HardwareCatalogue.GetLiquid(design.PropellantId).MaxPressureFedPcBar;

        StabilityFlag FlagAt(double margin) => Assert.Single(
            EngineEvaluator.Evaluate(design with { ChamberPressureBar = limit * (1 + margin) }).Flags,
            flag => flag.Code == "FEED_LIMIT");

        var inside = FlagAt(-0.001);
        var outside = FlagAt(0.001);
        var farther = FlagAt(0.25);
        Assert.Equal(0, inside.ReliabilityPenalty);
        Assert.InRange(outside.ReliabilityPenalty, 0.00001, 0.001);
        Assert.True(outside.ReliabilityPenalty < farther.ReliabilityPenalty);
        Assert.InRange(inside.ReliabilityPenalty, inside.AnomalyRange!.Value.Low, inside.AnomalyRange.Value.High);
        Assert.True(inside.AnomalyRange.Value.High > 0);
        Assert.InRange(farther.ReliabilityPenalty, farther.AnomalyRange!.Value.Low, farther.AnomalyRange.Value.High);
    }

    [Fact]
    public void SeparationBenchmark_ShowsUncertaintyBeforeChargingAnomalyRisk()
    {
        var design = EngineDesign.PressureFedDefault;
        var reference = EngineEvaluator.Evaluate(design);
        var threshold = 0.40 * StandardAtmosphere.PressureBarAtAltitudeKm(design.TestAltitudeKm);

        StabilityFlag FlagAt(double margin) => Assert.Single(EngineEvaluator.Evaluate(design with
        {
            ChamberPressureBar = design.ChamberPressureBar * threshold * (1 - margin) / reference.ExitPressureBar,
        }).Flags, flag => flag.Code == "FLOW_SEPARATION");

        var inside = FlagAt(-0.001);
        var outside = FlagAt(0.001);
        var farther = FlagAt(0.25);
        Assert.Equal(0, inside.ReliabilityPenalty);
        Assert.InRange(outside.ReliabilityPenalty, 0.00001, 0.001);
        Assert.True(outside.ReliabilityPenalty < farther.ReliabilityPenalty);
        Assert.True(inside.AnomalyRange!.Value.High > 0);
        Assert.InRange(farther.ReliabilityPenalty, farther.AnomalyRange!.Value.Low, farther.AnomalyRange.Value.High);
    }

    [Fact]
    public void LiquidDesign_OverPressureFlagsTheFeedSystemLimit()
    {
        var result = EngineEvaluator.Evaluate(new EngineDesign
        {
            PropellantId = "rfna-aniline",
            Architecture = EngineArchitecture.PressureFed,
            ChamberPressureBar = 40,
        });
        Assert.Contains(result.Flags, f => f.Code == "FEED_LIMIT");
        Assert.True(result.Instability > 0);
    }

    [Fact]
    public void LiquidDesign_ShortChamberFlagsLStar()
    {
        var result = EngineEvaluator.Evaluate(new EngineDesign
        {
            ChamberMode = ChamberSizingMode.TargetLStar,
            TargetLStarM = 0.35,
            InjectorPressureDropBar = 3,
        });
        Assert.Contains(result.Flags, f => f.Code == "LSTAR_SHORT");
    }

    [Fact]
    public void DevelopmentPace_TradesTimeCostAndReliability()
    {
        var slow = EngineEvaluator.Evaluate(new EngineDesign { DevelopmentPace = 0 });
        var rushed = EngineEvaluator.Evaluate(new EngineDesign { DevelopmentPace = 1 });
        Assert.True(rushed.DevelopmentMonths < slow.DevelopmentMonths);
        Assert.True(rushed.CostCredits > slow.CostCredits);
        Assert.True(rushed.Reliability < slow.Reliability);
        Assert.Contains(rushed.Flags, f => f.Code == "RUSHED_DEVELOPMENT");
    }

    [Fact]
    public void SolidBaseline_IntegratesBurnIntoPositiveImpulseAndMass()
    {
        var result = EngineEvaluator.Evaluate(EngineDesign.SolidDefault);
        Assert.Equal("GALCIT 53", result.PropellantLabel);
        Assert.InRange(result.ChamberPressureBar, 5, 120);
        Assert.InRange(result.BurnTimeS, 0.5, 120);
        Assert.True(result.PropellantMassKg > 1);
        Assert.True(result.TotalImpulseNs > 1000);
        Assert.InRange(result.SpecificImpulseS, 150, 230);
        Assert.NotEmpty(result.BurnCurve);
    }

    [Fact]
    public void SolidDesign_LargerThroatLowersPressureAndExtendsBurn()
    {
        var small = EngineEvaluator.Evaluate(EngineDesign.SolidDefault with { ThroatDiameterMm = 28 });
        var large = EngineEvaluator.Evaluate(EngineDesign.SolidDefault);
        Assert.True(large.ChamberPressureBar < small.ChamberPressureBar);
        Assert.True(large.BurnTimeS > small.BurnTimeS);
        Assert.True(large.PropellantMassKg > 0);
    }

    [Fact]
    public void SolidGrainGeometry_ChangesBurnAreaShape()
    {
        var stand = EngineDesign.SolidDefault with { TestAltitudeKm = 100 };
        var endBurner = EngineEvaluator.Evaluate(stand with { Grain = GrainGeometry.EndBurner });
        var wagonWheel = EngineEvaluator.Evaluate(stand with { Grain = GrainGeometry.WagonWheel });
        var endKn = endBurner.BurnCurve.Select(s => s.Kn);
        var wagonKn = wagonWheel.BurnCurve.Select(s => s.Kn);
        Assert.True(wagonKn.Max() / wagonKn.Min() > endKn.Max() / endKn.Min());
    }

    [Fact]
    public void AccurateQuality_UsesMoreBurnSamplesThanInteractive()
    {
        var design = EngineDesign.SolidDefault;
        var interactive = EngineEvaluator.Evaluate(design with { Quality = EngineQuality.Interactive });
        var accurate = EngineEvaluator.Evaluate(design with { Quality = EngineQuality.Accurate });
        Assert.True(accurate.BurnCurve.Count > interactive.BurnCurve.Count);
        Assert.Equal(accurate.TotalImpulseNs, accurate.TotalImpulseNs, 6);
    }

    [Fact]
    public void Evaluate_IsDeterministicForTheSameDesign()
    {
        var design = EngineDesign.SolidDefault with
        {
            PropellantId = "ballistite",
            Grain = GrainGeometry.DogBone,
        };
        var first = EngineEvaluator.Evaluate(design);
        var second = EngineEvaluator.Evaluate(design);
        Assert.Equal(first.ThrustN, second.ThrustN, 9);
        Assert.Equal(first.BurnTimeS, second.BurnTimeS, 9);
        Assert.Equal(first.Reliability, second.Reliability, 9);
        Assert.Equal(first.BurnCurve.Count, second.BurnCurve.Count);
    }

    [Fact]
    public void Evaluate_UnknownPropellantThrows()
    {
        Assert.Throws<ArgumentException>(() => HardwareCatalogue.GetLiquid("nope"));
        Assert.Throws<ArgumentException>(() => HardwareCatalogue.GetSolid("nope"));
        Assert.False(HardwareCatalogue.TryGetLiquid("nope", out _));
        Assert.False(HardwareCatalogue.TryGetSolid("nope", out _));
    }

    [Fact]
    public void InputRanges_MapBothEndpointsAndRoundTripAcrossScales()
    {
        foreach (var range in new[] { DesignLimits.TestPropellantMassKg, DesignLimits.TargetLStarM,
                     DesignLimits.ExitFor(45.75), DesignLimits.ChamberLengthMm })
        {
            Assert.Equal(range.Min, range.FromFraction(0));
            Assert.Equal(range.Max, range.FromFraction(1));
            Assert.Equal(range.Min, range.Clamp(double.NaN));
            Assert.Equal(range.Min, range.Clamp(double.NegativeInfinity));
            Assert.Equal(range.Max, range.Clamp(double.MaxValue));
            foreach (var f in new[] { 0.01, 0.25, 0.5, 0.99 })
                Assert.Equal(f, range.Fraction(range.FromFraction(f)), 10);
        }
        Assert.Equal(0.6, DesignLimits.TestPropellantMassKg.Fraction(1000), 10);
    }

    [Theory]
    [InlineData(double.NaN, 6)]
    [InlineData(double.PositiveInfinity, 6)]
    [InlineData(double.MaxValue, 601)]
    [InlineData(-1, 6)]
    public void ExitLimitUsesNormalizedThroatAndIsIdempotent(double throat, double expected)
    {
        var design = new EngineDesign { ThroatDiameterMm = throat, ExitDiameterMm = double.NaN }.Normalized();
        Assert.Equal(expected, design.ExitDiameterMm);
        Assert.Equal(design, design.Normalized());
        Assert.True(double.IsFinite(EngineEvaluator.Evaluate(design).ThrustN));
    }

    [Fact]
    public void LargeInputsSurviveEditingAndProduceFiniteResults()
    {
        var large = new EngineDesign
        {
            ChamberLengthMm = 3000, ChamberDiameterMm = 1200, ChamberPressureBar = 120,
            InjectorPressureDropBar = 40, TestPropellantMassKg = 100000, TargetLStarM = 20,
            NozzleLengthMm = 4000, ExitDiameterMm = 3000, ThroatDiameterMm = 600
        };
        var solid = EngineDesign.SolidDefault with
        {
            GrainOuterDiameterMm = 2000, GrainLengthMm = 6000, GrainWebMm = 900
        };
        foreach (var design in new[] { large, large with { ChamberMode = ChamberSizingMode.TargetLStar }, solid })
        {
            Assert.Equal(design, design.Normalized());
            var result = EngineEvaluator.Evaluate(design);
            Assert.All(new[] { result.ThrustN, result.BurnTimeS, result.TotalImpulseNs,
                result.CostCredits, result.Reliability }, value => Assert.True(double.IsFinite(value)));
            Assert.All(result.Contour.Samples, p => Assert.True(double.IsFinite(p.RadiusMm)));
        }
    }

    [Fact]
    public void Evaluate_BadDesignClampsInputsInsteadOfProducingNaNs()
    {
        var result = EngineEvaluator.Evaluate(new EngineDesign
        {
            ThroatDiameterMm = -5,
            ChamberPressureBar = double.NaN,
            ExitDiameterMm = 0,
            TestAltitudeKm = -3,
        });
        Assert.True(double.IsFinite(result.ThrustN));
        Assert.Equal(0, result.ThrustN);
        Assert.True(result.VacuumThrustN > 0);
        Assert.True(double.IsFinite(result.Reliability));
    }
}

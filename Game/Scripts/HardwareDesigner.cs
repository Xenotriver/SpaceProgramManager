using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Sim.Hardware;

/// <summary>
/// Transient, in-memory hardware designer. It owns no campaign state and writes
/// nothing to disk: the engine model is deterministic, so every control change
/// simply re-evaluates the current <see cref="EngineDesign"/>.
/// </summary>
public sealed class HardwareDesigner
{
    private enum ControlKind
    {
        Choice,
        Slider,
    }

    private sealed record Control(
        string Key,
        string Label,
        string Unit,
        ControlKind Kind,
        DesignRange Range,
        double Step,
        Func<EngineDesign, bool> Visible,
        Func<EngineDesign, string> Display,
        Func<EngineDesign, double> Value,
        Func<EngineDesign, double, EngineDesign>? WithValue,
        Func<EngineDesign, int, EngineDesign>? Cycle);

    private sealed record ControlRect(Control Definition, Rect2 Row, Rect2 Value, Rect2 Hash);

    private static readonly Color PanelBg = new(0.035f, 0.045f, 0.065f, 0.96f);
    private static readonly Color RowBg = new(0.10f, 0.12f, 0.16f, 0.92f);
    private static readonly Color HoverBg = new(0.17f, 0.22f, 0.29f, 0.95f);
    private static readonly Color TextColor = new(0.96f, 0.97f, 0.99f);
    private static readonly Color MutedColor = new(0.66f, 0.71f, 0.78f);
    private static readonly Color AccentColor = new(0.55f, 0.85f, 1f);
    private static readonly Color WarmColor = new(0.98f, 0.72f, 0.35f);
    private static readonly Color ErrorColor = new(0.96f, 0.45f, 0.42f);
    private static readonly Color GoodColor = new(0.35f, 1f, 0.62f);

    private const float RowHeight = 27f;
    private const float RowGap = 4f;
    private const float TestPlaybackRate = 4f;

    private static readonly Control[] Controls =
    {
        new(
            "architecture", "Architecture", "", ControlKind.Choice, default, 0,
            _ => true,
            d => d.Architecture == EngineArchitecture.TurbopumpOpenExhaust ? "Turbopump / open" : d.Architecture.ToString(),
            _ => 0,
            null,
            CycleArchitecture),
        new(
            "propellant", "Propellant", "", ControlKind.Choice, default, 0,
            _ => true,
            d => d.Architecture == EngineArchitecture.SolidMotor
                ? HardwareCatalogue.GetSolid(d.PropellantId).Label
                : HardwareCatalogue.GetLiquid(d.PropellantId).Label,
            _ => 0,
            null,
            CyclePropellant),
        new(
            "chambers", "Chambers", "", ControlKind.Choice, default, 0,
            d => d.Architecture != EngineArchitecture.SolidMotor,
            d => d.ChamberCount.ToString(CultureInfo.InvariantCulture),
            _ => 0,
            null,
            (d, dir) => d with
            {
                ChamberCount = Step(Enumerable.Range(1, DesignLimits.MaxChambers).ToArray(), d.ChamberCount, dir),
            }),
        new(
            "chamber-mode", "Chamber sizing", "", ControlKind.Choice, default, 0,
            d => d.Architecture != EngineArchitecture.SolidMotor,
            d => d.ChamberMode == ChamberSizingMode.Dimensions ? "Dimensions" : "Target L*",
            _ => 0,
            null,
            (d, dir) => d with
            {
                ChamberMode = Step(Enum.GetValues<ChamberSizingMode>(), d.ChamberMode, dir),
            }),
        new(
            "chamber-diameter", "Chamber Ø", "mm", ControlKind.Slider, DesignLimits.ChamberDiameterMm, 5,
            d => d.Architecture != EngineArchitecture.SolidMotor && d.ChamberMode == ChamberSizingMode.Dimensions,
            d => Format(d.ChamberDiameterMm, "mm"),
            d => d.ChamberDiameterMm,
            (d, v) => d with { ChamberDiameterMm = v },
            null),
        new(
            "chamber-length", "Chamber length", "mm", ControlKind.Slider, DesignLimits.ChamberLengthMm, 10,
            d => d.Architecture != EngineArchitecture.SolidMotor && d.ChamberMode == ChamberSizingMode.Dimensions,
            d => Format(d.ChamberLengthMm, "mm"),
            d => d.ChamberLengthMm,
            (d, v) => d with { ChamberLengthMm = v },
            null),
        new(
            "target-lstar", "Target L*", "m", ControlKind.Slider, DesignLimits.TargetLStarM, 0.05,
            d => d.Architecture != EngineArchitecture.SolidMotor && d.ChamberMode == ChamberSizingMode.TargetLStar,
            d => Format(d.TargetLStarM, "m"),
            d => d.TargetLStarM,
            (d, v) => d with { TargetLStarM = v },
            null),
        new(
            "chamber-pressure", "Chamber pressure", "bar", ControlKind.Slider, DesignLimits.ChamberPressureBar, 1,
            d => d.Architecture != EngineArchitecture.SolidMotor,
            d => Format(d.ChamberPressureBar, "bar"),
            d => d.ChamberPressureBar,
            (d, v) => d with { ChamberPressureBar = v },
            null),
        new(
            "injector-drop", "Injector ΔP", "bar", ControlKind.Slider, DesignLimits.InjectorPressureDropBar, 0.1,
            d => d.Architecture != EngineArchitecture.SolidMotor,
            d => Format(d.InjectorPressureDropBar, "bar"),
            d => d.InjectorPressureDropBar,
            (d, v) => d with { InjectorPressureDropBar = v },
            null),
        new(
            "pump-margin", "Pump margin", "%", ControlKind.Slider, DesignLimits.PumpMarginPercent, 1,
            d => d.Architecture == EngineArchitecture.TurbopumpOpenExhaust,
            d => Format(d.PumpMarginPercent, "%"),
            d => d.PumpMarginPercent,
            (d, v) => d with { PumpMarginPercent = v },
            null),
        new(
            "altitude", "Test altitude", "km ASL", ControlKind.Slider, DesignLimits.TestAltitudeKm, 0.5,
            _ => true,
            d => Format(d.TestAltitudeKm, "km ASL"),
            d => d.TestAltitudeKm,
            (d, v) => d with { TestAltitudeKm = v },
            null),
        new(
            "throat", "Throat Ø", "mm", ControlKind.Slider, DesignLimits.ThroatDiameterMm, 1,
            _ => true,
            d => Format(d.ThroatDiameterMm, "mm"),
            d => d.ThroatDiameterMm,
            (d, v) => d with { ThroatDiameterMm = v },
            null),
        new(
            "nozzle-type", "Nozzle", "", ControlKind.Choice, default, 0,
            _ => true,
            d => d.Nozzle == NozzleType.Bell ? "Bell" : "Cone",
            _ => 0,
            null,
            (d, dir) => d with { Nozzle = Step(Enum.GetValues<NozzleType>(), d.Nozzle, dir) }),
        new(
            "nozzle-length", "Nozzle length", "mm", ControlKind.Slider, DesignLimits.NozzleLengthMm, 10,
            _ => true,
            d => Format(d.NozzleLengthMm, "mm"),
            d => d.NozzleLengthMm,
            (d, v) => d with { NozzleLengthMm = v },
            null),
        new(
            "exit-diameter", "Exit Ø", "mm", ControlKind.Slider, DesignLimits.ExitDiameterMm, 10,
            _ => true,
            d => Format(d.ExitDiameterMm, "mm"),
            d => d.ExitDiameterMm,
            (d, v) => d with { ExitDiameterMm = v },
            null),
        new(
            "test-mass", "Test propellant", "kg", ControlKind.Slider, DesignLimits.TestPropellantMassKg, 10,
            d => d.Architecture != EngineArchitecture.SolidMotor,
            d => Format(d.TestPropellantMassKg, "kg"),
            d => d.TestPropellantMassKg,
            (d, v) => d with { TestPropellantMassKg = v },
            null),
        new(
            "grain", "Grain", "", ControlKind.Choice, default, 0,
            d => d.Architecture == EngineArchitecture.SolidMotor,
            d => BurnAreaCatalogue.Label(d.Grain),
            _ => 0,
            null,
            (d, dir) => d with { Grain = Step(BurnAreaCatalogue.All, d.Grain, dir) }),
        new(
            "grain-outer", "Grain Ø", "mm", ControlKind.Slider, DesignLimits.GrainOuterDiameterMm, 10,
            d => d.Architecture == EngineArchitecture.SolidMotor,
            d => Format(d.GrainOuterDiameterMm, "mm"),
            d => d.GrainOuterDiameterMm,
            (d, v) => d with { GrainOuterDiameterMm = v },
            null),
        new(
            "grain-length", "Grain length", "mm", ControlKind.Slider, DesignLimits.GrainLengthMm, 50,
            d => d.Architecture == EngineArchitecture.SolidMotor,
            d => Format(d.GrainLengthMm, "mm"),
            d => d.GrainLengthMm,
            (d, v) => d with { GrainLengthMm = v },
            null),
        new(
            "grain-web", "Web", "mm", ControlKind.Slider, DesignLimits.GrainWebMm, 1,
            d => d.Architecture == EngineArchitecture.SolidMotor,
            d => Format(d.GrainWebMm, "mm"),
            d => d.GrainWebMm,
            (d, v) => d with { GrainWebMm = v },
            null),
        new(
            "development", "Development pace", "", ControlKind.Slider, DesignLimits.DevelopmentPace, 0.05,
            _ => true,
            d => $"{d.DevelopmentPace:P0}",
            d => d.DevelopmentPace,
            (d, v) => d with { DevelopmentPace = v },
            null),
        new(
            "quality", "Model passes", "", ControlKind.Choice, default, 0,
            _ => true,
            d => d.Quality == EngineQuality.Accurate ? "Accurate (default)" : "Interactive",
            _ => 0,
            null,
            (d, dir) => d with { Quality = Step(Enum.GetValues<EngineQuality>(), d.Quality, dir) }),
    };

    private readonly List<ControlRect> _controlRects = new();

    private string _preset = "pressure-fed";
    private int _selected;
    private Control? _editing;
    private string _editBuffer = string.Empty;
    private string _editMessage = string.Empty;
    private Control? _dragging;
    private float _time;
    private ulong _testAttempt;
    private EngineTestRunResult? _testRun;
    private float _testTimeS;
    private bool _testPlaying;

    private bool _curveOpen;
    private bool _curveEntry;
    private string _curveEntryBuffer = string.Empty;
    private string _curvePreset = "flat";
    private int _curveSelected;
    private int _curveDrag = -1;
    private Rect2 _curveGraph;
    private Rect2 _curveAddRect;
    private Rect2 _curveRemoveRect;
    private Rect2 _curveResetRect;
    private Rect2 _curveDoneRect;

    public EngineDesign Design { get; private set; } = EngineDesign.PressureFedDefault;

    public EnginePerformance Performance { get; private set; } = EngineEvaluator.Evaluate(EngineDesign.PressureFedDefault);

    /// <summary>Invoked when the player presses the on-screen Back button.</summary>
    public Action? CloseRequested { get; set; }
    public Action? PresetsRequested { get; set; }
    public Action? FactoriesRequested { get; set; }

    /// <summary>Invoked after a design change so the owning shell redraws.</summary>
    public Action? RedrawRequested { get; set; }

    /// <summary>Advances the cutaway animation and any running hardware test.</summary>
    public void Advance(float deltaSeconds)
    {
        var delta = Mathf.Clamp(deltaSeconds, 0f, 0.1f);
        _time += delta;
        if (_testRun is null || !_testPlaying)
            return;

        _testTimeS += delta * TestPlaybackRate;
        if (_testTimeS >= _testRun.DurationS)
        {
            _testTimeS = (float)_testRun.DurationS;
            _testPlaying = false;
        }
    }

    /// <summary>Applies a CLI preset without touching any save or preference.</summary>
    public void SetPreset(string? preset)
    {
        var historical = EnginePresetCatalogue.Find(preset?.Trim());
        _preset = historical?.Id ?? NormalizePreset(preset);
        Design = historical?.Design ?? (_preset switch
        {
            "solid" => EngineDesign.SolidDefault,
            "turbopump" => EngineDesign.TurbopumpDefault,
            _ => EngineDesign.PressureFedDefault,
        });
        _curvePreset = "flat";
        _curveOpen = false;
        _curveEntry = false;
        _editing = null;
        ReleaseDrag();
        Refresh();
    }

    public EnginePreset? HistoricalPreset => EnginePresetCatalogue.Find(_preset);

    /// <summary>Applies a transient curve preset for CLI automation.</summary>
    public void SetCurvePreset(string? preset)
    {
        var name = string.IsNullOrWhiteSpace(preset) ? "boost" : preset.ToLowerInvariant();
        var points = EngineCurve.Preset(name);
        if (points is null && name != "flat")
            name = "flat";

        Design = Design with { ThrustCurve = points };
        _curvePreset = name;
        _curveOpen = false;
        _curveEntry = false;
        Refresh();
    }

    private void OpenCurve()
    {
        _curveOpen = true;
        _curveSelected = 0;
        RedrawRequested?.Invoke();
    }

    /// <summary>Stable, culture-invariant line used by CLI smokes and CI.</summary>
    public string StatusLine() => string.Create(
        CultureInfo.InvariantCulture,
        $"hardware designer: architecture={Design.Architecture} propellant={Performance.PropellantLabel} " +
        $"thrust={Performance.ThrustN:F0}N isp={Performance.SpecificImpulseS:F1}s " +
        $"burn={Performance.BurnTimeS:F1}s reliability={Performance.Reliability:P1}");

    /// <summary>Stable, culture-invariant CLI line for a deterministic test run.</summary>
    public string TestStatusLine()
    {
        var run = _testRun ?? EngineTestRunner.Create(Design);
        var eventText = run.EventTimeS < 0
            ? "none"
            : $"{run.EventTimeS.ToString("F1", CultureInfo.InvariantCulture)}s";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"hardware test: outcome={run.Outcome} seed={run.Seed} event={eventText}");
    }

    public string TestOddsStatusLine() => EngineTestRunner.Odds(Performance) is { } odds
        ? string.Create(CultureInfo.InvariantCulture,
            $"hardware test odds: nominal={odds.Nominal:P1} anomaly={odds.Anomaly:P1} rud={odds.Rud:P1}")
        : "hardware test odds: unavailable";

    public IEnumerable<string> TestBenchmarkStatusLines()
    {
        if (!Performance.CanRunTest)
            yield break;

        foreach (var flag in Performance.Flags)
        {
            if (flag.AnomalyRange is { } range)
            {
                yield return string.Create(CultureInfo.InvariantCulture,
                    $"hardware test flag: code={flag.Code} anomaly={flag.ReliabilityPenalty * 100:F1}pp rud=0.0pp " +
                    $"range={range.Low * 100:F1}..{range.High * 100:F1}pp");
            }
        }
    }

    /// <summary>Stable, culture-invariant CLI line for the transient curve preset.</summary>
    public string CurveStatusLine()
    {
        var points = EngineCurve.Normalize(Design.ThrustCurve);
        var metrics = EngineCurve.Metrics(points);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"hardware curve: preset={_curvePreset} points={points?.Count ?? 0} " +
            $"mean={metrics.Mean:F3} risk={metrics.Severity:P0}");
    }

    public void Draw(Node2D canvas, Font font, Rect2 panel, Vector2 mouse)
    {
        _presetsRect = new Rect2(panel.End.X - 242f, panel.Position.Y + 26f, 104f, 28f);
        _factoriesRect = new Rect2(panel.End.X - 128f, panel.Position.Y + 26f, 104f, 28f);
        DrawButton(canvas, font, _presetsRect, "Presets (P)", mouse, AccentColor);
        DrawButton(canvas, font, _factoriesRect, "Factories (F)", mouse, WarmColor);
        var leftWidth = Mathf.Clamp(panel.Size.X * 0.50f, 320f, 610f);
        var controlsArea = new Rect2(panel.Position.X + 20f, panel.Position.Y + 88f, leftWidth, panel.Size.Y - 140f);
        var rightX = controlsArea.End.X + 18f;
        var rightWidth = Mathf.Max(220f, panel.End.X - 20f - rightX);

        _controlRects.Clear();
        var y = controlsArea.Position.Y;
        var rowPitch = Mathf.Clamp((controlsArea.Size.Y - 36f) / Controls.Count(c => c.Visible(Design)),
            RowHeight, RowHeight + RowGap);
        foreach (var control in Controls)
        {
            if (!control.Visible(Design))
                continue;

            var row = new Rect2(controlsArea.Position.X, y, controlsArea.Size.X, RowHeight);
            var value = new Rect2(row.End.X - 194f, row.Position.Y + 4f, 132f, RowHeight - 8f);
            var hash = new Rect2(row.End.X - 50f, row.Position.Y + 4f, 28f, RowHeight - 8f);
            _controlRects.Add(new ControlRect(control, row, value, hash));
            DrawControl(canvas, font, control, row, value, hash, mouse);
            y += rowPitch;
        }

        var buttonsY = y + 6f;
        var buttonGap = 8f;
        var buttonWidth = (controlsArea.Size.X - buttonGap * 3f) / 4f;
        var resetRect = new Rect2(controlsArea.Position.X, buttonsY, buttonWidth, 30f);
        var curveRect = new Rect2(controlsArea.Position.X + (buttonWidth + buttonGap), buttonsY, buttonWidth, 30f);
        var testRect = new Rect2(controlsArea.Position.X + (buttonWidth + buttonGap) * 2f, buttonsY, buttonWidth, 30f);
        var backRect = new Rect2(controlsArea.Position.X + (buttonWidth + buttonGap) * 3f, buttonsY, buttonWidth, 30f);
        DrawButton(canvas, font, resetRect, "Reset", mouse, AccentColor);
        DrawButton(canvas, font, curveRect, "Curve (C)", mouse, WarmColor);
        DrawButton(canvas, font, testRect, "Test (T)", mouse, GoodColor);
        DrawButton(canvas, font, backRect, "Back (Esc)", mouse, WarmColor);
        _resetRect = resetRect;
        _curveButtonRect = curveRect;
        _testRect = testRect;
        _backRect = backRect;

        var cutawayArea = new Rect2(rightX, controlsArea.Position.Y, rightWidth, Mathf.Clamp(panel.Size.Y * 0.36f, 180f, 260f));
        DrawCutaway(canvas, font, cutawayArea);

        var resultsArea = new Rect2(
            rightX,
            cutawayArea.End.Y + 10f,
            rightWidth,
            Mathf.Max(90f, panel.End.Y - 44f - cutawayArea.End.Y - 10f));
        DrawResults(canvas, font, resultsArea);

        if (_curveOpen)
            DrawCurveEditor(canvas, font, panel, mouse);
        else if (_editing is not null)
            DrawEditOverlay(canvas, font, panel);
    }

    public bool HandleKey(InputEventKey key)
    {
        if (_curveOpen)
            return HandleCurveKey(key);

        if (_editing is not null)
        {
            switch (key.Keycode)
            {
                case Key.Escape:
                    CancelEdit();
                    return true;

                case Key.Enter or Key.KpEnter:
                    CommitEdit();
                    return true;

                case Key.Backspace:
                    if (_editBuffer.Length > 0)
                        _editBuffer = _editBuffer[..^1];
                    _editMessage = string.Empty;
                    RedrawRequested?.Invoke();
                    return true;
            }

            var unicode = key.Unicode;
            if (!key.CtrlPressed && unicode > 0 && (char.IsDigit((char)unicode) || unicode is '-' or '+' or '.'))
            {
                _editBuffer += (char)unicode;
                _editMessage = string.Empty;
                RedrawRequested?.Invoke();
            }

            return true;
        }

        if (key.Keycode == Key.C)
        {
            OpenCurve();
            return true;
        }

        if (key.Keycode == Key.T)
        {
            StartTest();
            return true;
        }

        if (key.Keycode is Key.P or Key.F)
        {
            if (key.Keycode == Key.P)
                PresetsRequested?.Invoke();
            else
                FactoriesRequested?.Invoke();
            return true;
        }

        var controls = VisibleControls();
        if (controls.Count == 0)
            return false;

        _selected = Math.Clamp(_selected, 0, controls.Count - 1);

        switch (key.Keycode)
        {
            case Key.Up or Key.W:
                _selected = (_selected - 1 + controls.Count) % controls.Count;
                RedrawRequested?.Invoke();
                return true;

            case Key.Down or Key.S:
                _selected = (_selected + 1) % controls.Count;
                RedrawRequested?.Invoke();
                return true;

            case Key.Left or Key.A:
                Adjust(_selected, -1);
                return true;

            case Key.Right or Key.D:
                Adjust(_selected, 1);
                return true;

            case Key.Enter or Key.KpEnter or Key.Space:
                var control = controls[_selected];
                if (control.Kind == ControlKind.Slider)
                    BeginEdit(control);
                else
                    Cycle(control, 1);
                return true;
        }

        if (key.Unicode == '#')
        {
            BeginEdit(controls[_selected]);
            return true;
        }

        return false;
    }

    public bool HandleClick(Vector2 position, Rect2 panel)
    {
        if (_curveOpen)
            return HandleCurveClick(position, panel);

        if (_editing is not null)
        {
            if (_editCommitRect.HasPoint(position))
                CommitEdit();
            else if (_editCancelRect.HasPoint(position))
                CancelEdit();
            return true;
        }

        if (_backRect.HasPoint(position))
        {
            CloseRequested?.Invoke();
            return true;
        }

        if (_presetsRect.HasPoint(position) || _factoriesRect.HasPoint(position))
        {
            if (_presetsRect.HasPoint(position))
                PresetsRequested?.Invoke();
            else
                FactoriesRequested?.Invoke();
            return true;
        }

        if (_resetRect.HasPoint(position))
        {
            SetPreset(_preset);
            return true;
        }

        if (_curveButtonRect.HasPoint(position))
        {
            OpenCurve();
            return true;
        }

        if (_testRect.HasPoint(position))
        {
            StartTest();
            return true;
        }

        var controls = VisibleControls();
        for (var i = 0; i < _controlRects.Count && i < controls.Count; i++)
        {
            var rect = _controlRects[i];
            if (!rect.Row.HasPoint(position))
                continue;

            _selected = i;
            if (rect.Definition.Kind == ControlKind.Slider && rect.Hash.HasPoint(position))
            {
                BeginEdit(rect.Definition);
                return true;
            }

            if (rect.Definition.Kind == ControlKind.Choice)
            {
                Cycle(rect.Definition, position.X < Center(rect.Row).X ? -1 : 1);
            }
            else if (rect.Value.HasPoint(position))
            {
                ApplyFraction(rect.Definition, (position.X - rect.Value.Position.X) / rect.Value.Size.X);
                _dragging = rect.Definition;
            }

            RedrawRequested?.Invoke();
            return true;
        }

        return false;
    }

    public void HandleMotion(Vector2 position)
    {
        if (_curveOpen && _curveDrag >= 0)
        {
            MoveCurvePointTo(position);
            RedrawRequested?.Invoke();
            return;
        }

        if (_dragging is null)
            return;

        var rect = _controlRects.FirstOrDefault(candidate => ReferenceEquals(candidate.Definition, _dragging));
        if (rect is null)
            return;

        ApplyFraction(rect.Definition, (position.X - rect.Value.Position.X) / rect.Value.Size.X);
    }

    public void ReleaseDrag()
    {
        _dragging = null;
        _curveDrag = -1;
    }

    private Rect2 _resetRect;
    private Rect2 _presetsRect;
    private Rect2 _factoriesRect;
    private Rect2 _curveButtonRect;
    private Rect2 _testRect;
    private Rect2 _backRect;
    private Rect2 _editCommitRect;
    private Rect2 _editCancelRect;

    private List<Control> VisibleControls() => Controls.Where(control => control.Visible(Design)).ToList();

    private static string NormalizePreset(string? preset) => (preset ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "solid" or "solid-motor" or "srm" => "solid",
        "turbopump" or "pump" or "turbopump-open-exhaust" => "turbopump",
        _ => "pressure-fed",
    };

    private static string Format(double value, string unit) =>
        $"{value.ToString("0.####", CultureInfo.InvariantCulture)} {unit}";

    private static T Step<T>(IReadOnlyList<T> values, T current, int direction)
    {
        var index = 0;
        for (var i = 0; i < values.Count; i++)
        {
            if (EqualityComparer<T>.Default.Equals(values[i], current))
            {
                index = i;
                break;
            }
        }

        return values[(index + direction + values.Count) % values.Count];
    }

    private static EngineDesign CycleArchitecture(EngineDesign design, int direction)
    {
        var next = Step(Enum.GetValues<EngineArchitecture>(), design.Architecture, direction);

        return next switch
        {
            EngineArchitecture.SolidMotor => EngineDesign.SolidDefault with
            {
                Quality = design.Quality,
                DevelopmentPace = design.DevelopmentPace,
                TestAltitudeKm = design.TestAltitudeKm,
            },
            EngineArchitecture.TurbopumpOpenExhaust => EngineDesign.TurbopumpDefault with
            {
                Quality = design.Quality,
                DevelopmentPace = design.DevelopmentPace,
                TestAltitudeKm = design.TestAltitudeKm,
            },
            _ => EngineDesign.PressureFedDefault with
            {
                Quality = design.Quality,
                DevelopmentPace = design.DevelopmentPace,
                TestAltitudeKm = design.TestAltitudeKm,
            },
        };
    }

    private static EngineDesign CyclePropellant(EngineDesign design, int direction)
    {
        if (design.Architecture == EngineArchitecture.SolidMotor)
        {
            var ids = HardwareCatalogue.SolidPropellantIds;
            return design with { PropellantId = Step(ids, design.PropellantId, direction) };
        }

        var liquids = HardwareCatalogue.LiquidPairIds;
        return design with { PropellantId = Step(liquids, design.PropellantId, direction) };
    }

    private void Refresh()
    {
        Design = Design.Normalized();
        Performance = EngineEvaluator.Evaluate(Design);
        _testRun = null;
        _testTimeS = 0;
        _testPlaying = false;
        _selected = Math.Clamp(_selected, 0, Math.Max(0, VisibleControls().Count - 1));
        RedrawRequested?.Invoke();
    }

    private void StartTest()
    {
        _testAttempt++;
        _testRun = EngineTestRunner.Create(Design, _testAttempt);
        _testTimeS = 0;
        _testPlaying = _testRun.Performance.CanRunTest;
        RedrawRequested?.Invoke();
    }

    private string TestPlaybackLabel() => !Performance.CanRunTest
        ? "TEST unavailable"
        : _testRun is null
            ? "TEST ready · T to run"
            : $"TEST {_testTimeS:F1}/{_testRun.DurationS:F1}s · {_testRun.Outcome}";

    private static EngineTestSample? SampleAt(EngineTestRunResult? run, float timeS)
    {
        if (run is null || run.Samples.Count == 0)
            return null;

        foreach (var sample in run.Samples)
        {
            if (timeS <= sample.TimeS)
                return sample;
        }

        return run.Samples[^1];
    }

    private List<EngineCurvePoint> CurvePoints() =>
        (EngineCurve.Normalize(Design.ThrustCurve) ?? EngineCurve.Flat)
        .Select(point => new EngineCurvePoint(point.TimeFraction, point.ThrustMultiplier))
        .ToList();

    private void SetCurvePoints(IReadOnlyList<EngineCurvePoint> points)
    {
        var normalized = EngineCurve.Normalize(points);
        Design = Design with { ThrustCurve = normalized };
        _curvePreset = normalized is null ? "flat" : "custom";
        _curveSelected = Math.Clamp(
            _curveSelected,
            0,
            Math.Max(0, (normalized?.Count ?? EngineCurve.Flat.Count) - 1));
        Refresh();
    }

    private void ResetCurve()
    {
        Design = Design with { ThrustCurve = null };
        _curvePreset = "flat";
        _curveSelected = 0;
        Refresh();
    }

    private bool HandleCurveKey(InputEventKey key)
    {
        if (_curveEntry)
        {
            switch (key.Keycode)
            {
                case Key.Escape:
                    CancelCurveEntry();
                    return true;
                case Key.Enter or Key.KpEnter:
                    CommitCurveEntry();
                    return true;
                case Key.Backspace:
                    if (_curveEntryBuffer.Length > 0)
                        _curveEntryBuffer = _curveEntryBuffer[..^1];
                    RedrawRequested?.Invoke();
                    return true;
            }

            var unicode = key.Unicode;
            if (!key.CtrlPressed && unicode > 0 && (char.IsDigit((char)unicode) || unicode is '-' or '+' or '.'))
                _curveEntryBuffer += (char)unicode;
            RedrawRequested?.Invoke();
            return true;
        }

        switch (key.Keycode)
        {
            case Key.Escape or Key.C:
                _curveOpen = false;
                return true;
            case Key.Up or Key.W:
                AdjustCurvePoint(_curveSelected, multiplierDelta: 0.05);
                return true;
            case Key.Down or Key.S:
                AdjustCurvePoint(_curveSelected, multiplierDelta: -0.05);
                return true;
            case Key.Left or Key.A:
                AdjustCurvePoint(_curveSelected, fractionDelta: -0.01);
                return true;
            case Key.Right or Key.D:
                AdjustCurvePoint(_curveSelected, fractionDelta: 0.01);
                return true;
            case Key.Equal or Key.KpAdd:
                AddCurvePoint();
                return true;
            case Key.Minus or Key.KpSubtract or Key.Delete or Key.Backspace:
                RemoveCurvePoint();
                return true;
            case Key.R:
                ResetCurve();
                return true;
            case Key.T:
                StartTest();
                return true;
            case Key.Enter or Key.KpEnter:
                BeginCurveEntry();
                return true;
        }

        if (key.Unicode == '#')
        {
            BeginCurveEntry();
            return true;
        }

        return true;
    }

    private bool HandleCurveClick(Vector2 position, Rect2 panel)
    {
        if (_curveEntry)
        {
            CommitCurveEntry();
            return true;
        }

        if (_curveDoneRect.HasPoint(position))
        {
            _curveOpen = false;
            return true;
        }

        if (_curveAddRect.HasPoint(position))
        {
            AddCurvePoint();
            return true;
        }

        if (_curveRemoveRect.HasPoint(position))
        {
            RemoveCurvePoint();
            return true;
        }

        if (_curveResetRect.HasPoint(position))
        {
            ResetCurve();
            return true;
        }

        var points = CurvePoints();
        for (var i = 0; i < points.Count; i++)
        {
            if ((CurveScreenPoint(points[i]) - position).Length() <= 10f)
            {
                _curveSelected = i;
                _curveDrag = i;
                RedrawRequested?.Invoke();
                return true;
            }
        }

        if (TryCurveValue(position, out var fraction, out var multiplier))
            AdjustCurvePoint(_curveSelected, fraction, multiplier);
        return true;
    }

    private void MoveCurvePointTo(Vector2 position)
    {
        if (TryCurveValue(position, out var fraction, out var multiplier))
            AdjustCurvePoint(_curveSelected, fraction, multiplier);
    }

    private void AdjustCurvePoint(
        int index,
        double? fraction = null,
        double? multiplier = null,
        double fractionDelta = 0,
        double multiplierDelta = 0)
    {
        var points = CurvePoints();
        if (index < 0 || index >= points.Count)
            return;

        var current = points[index];
        var nextFraction = current.TimeFraction + fractionDelta;
        if (fraction.HasValue)
            nextFraction = fraction.Value;
        else if (index == 0 || index == points.Count - 1)
            nextFraction = current.TimeFraction;

        var minFraction = index == 0 ? 0 : points[index - 1].TimeFraction + 0.01;
        var maxFraction = index == points.Count - 1 ? 1 : points[index + 1].TimeFraction - 0.01;
        var nextMultiplier = current.ThrustMultiplier + multiplierDelta;
        if (multiplier.HasValue)
            nextMultiplier = multiplier.Value;

        points[index] = new EngineCurvePoint(
            Math.Clamp(nextFraction, Math.Min(minFraction, maxFraction), Math.Max(minFraction, maxFraction)),
            Math.Clamp(nextMultiplier, 0, EngineCurve.MaxMultiplier));
        SetCurvePoints(points);
    }

    private void AddCurvePoint()
    {
        var points = CurvePoints();
        if (points.Count >= 10)
            return;

        var gapStart = 0.0;
        var gapEnd = 1.0;
        for (var i = 1; i < points.Count; i++)
        {
            if (points[i].TimeFraction - points[i - 1].TimeFraction > gapEnd - gapStart)
            {
                gapStart = points[i - 1].TimeFraction;
                gapEnd = points[i].TimeFraction;
            }
        }

        var fraction = (gapStart + gapEnd) * 0.5;
        points.Add(new EngineCurvePoint(fraction, EngineCurve.FactorAt(points, fraction)));
        _curveSelected = points.Count - 1;
        SetCurvePoints(points);
    }

    private void RemoveCurvePoint()
    {
        var points = CurvePoints();
        if (points.Count <= 2)
            return;

        points.RemoveAt(_curveSelected);
        SetCurvePoints(points);
    }

    private void BeginCurveEntry()
    {
        var points = CurvePoints();
        if (points.Count == 0)
            return;

        _curveEntryBuffer = points[_curveSelected].ThrustMultiplier.ToString("0.####", CultureInfo.InvariantCulture);
        _curveEntry = true;
        RedrawRequested?.Invoke();
    }

    private void CommitCurveEntry()
    {
        if (double.TryParse(_curveEntryBuffer.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            AdjustCurvePoint(_curveSelected, multiplier: parsed);
        _curveEntry = false;
        RedrawRequested?.Invoke();
    }

    private void CancelCurveEntry()
    {
        _curveEntry = false;
        RedrawRequested?.Invoke();
    }

    private Vector2 CurveScreenPoint(EngineCurvePoint point) => new(
        _curveGraph.Position.X + (float)point.TimeFraction * _curveGraph.Size.X,
        _curveGraph.End.Y - (float)(point.ThrustMultiplier / EngineCurve.MaxMultiplier) * _curveGraph.Size.Y);

    private bool TryCurveValue(Vector2 mouse, out double fraction, out double multiplier)
    {
        fraction = 0;
        multiplier = 1;
        if (!_curveGraph.HasPoint(mouse) || _curveGraph.Size.X <= 0 || _curveGraph.Size.Y <= 0)
            return false;

        fraction = Math.Clamp((mouse.X - _curveGraph.Position.X) / _curveGraph.Size.X, 0, 1);
        multiplier = Math.Clamp(
            (_curveGraph.End.Y - mouse.Y) / _curveGraph.Size.Y * EngineCurve.MaxMultiplier,
            0,
            EngineCurve.MaxMultiplier);
        return true;
    }

    private void Adjust(int index, int direction)
    {
        var controls = VisibleControls();
        if (index < 0 || index >= controls.Count)
            return;

        var control = controls[index];
        if (control.Kind == ControlKind.Choice)
        {
            Cycle(control, direction);
            return;
        }

        var range = RangeFor(control);
        var steps = (control.Value(Design) - range.Min) / control.Step;
        var next = direction > 0 ? Math.Floor(steps + 1e-9) + 1 : Math.Ceiling(steps - 1e-9) - 1;
        ApplyValue(control, range.Min + next * control.Step);
    }

    private void Cycle(Control control, int direction)
    {
        if (control.Cycle is null)
            return;

        var architecture = Design.Architecture;
        Design = control.Cycle(Design, direction);
        if (control.Key == "architecture" && Design.Architecture != architecture)
        {
            _curvePreset = "flat";
            _curveSelected = 0;
        }

        Refresh();
    }

    private DesignRange RangeFor(Control control) => control.Key == "exit-diameter"
        ? DesignLimits.ExitFor(Design.ThroatDiameterMm) : control.Range;

    private void ApplyFraction(Control control, double fraction)
    {
        ApplyValue(control, RangeFor(control).FromFraction(fraction));
    }

    private void ApplyValue(Control control, double value, bool snap = true)
    {
        if (control.WithValue is null)
            return;

        var range = RangeFor(control);
        if (snap && value > range.Min && value < range.Max)
            value = range.Min + Math.Round((value - range.Min) / control.Step) * control.Step;
        value = range.Clamp(value);

        Design = control.WithValue(Design, value);
        Refresh();
    }

    private void BeginEdit(Control control)
    {
        if (control.Kind != ControlKind.Slider)
            return;

        _editing = control;
        _editBuffer = control.Value(Design).ToString("0.####", CultureInfo.InvariantCulture);
        var range = RangeFor(control);
        _editMessage = $"{control.Label} · {range.Min:0.####}–{range.Max:0.####} {control.Unit}";
        RedrawRequested?.Invoke();
    }

    private void CommitEdit()
    {
        if (_editing is null)
            return;

        if (double.TryParse(_editBuffer.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            && double.IsFinite(parsed))
        {
            var control = _editing;
            _editing = null;
            ApplyValue(control, parsed, snap: false);
            return;
        }

        _editMessage = "Invalid number — use digits and a decimal point";
        RedrawRequested?.Invoke();
    }

    private void CancelEdit()
    {
        _editing = null;
        _editMessage = string.Empty;
        RedrawRequested?.Invoke();
    }

    private void DrawControl(
        Node2D canvas,
        Font font,
        Control control,
        Rect2 row,
        Rect2 valueRect,
        Rect2 hashRect,
        Vector2 mouse)
    {
        var index = _controlRects.FindIndex(rect => ReferenceEquals(rect.Definition, control));
        var selected = index == _selected;
        var hovered = row.HasPoint(mouse);
        canvas.DrawRect(row, selected ? HoverBg : hovered ? new Color(0.14f, 0.18f, 0.24f, 0.95f) : RowBg);
        if (selected)
            canvas.DrawRect(new Rect2(row.Position, new Vector2(3f, row.Size.Y)), AccentColor);

        var labelY = row.Position.Y + 19f;
        canvas.DrawString(font, new Vector2(row.Position.X + 12f, labelY), control.Label,
            HorizontalAlignment.Left, -1, 14, TextColor);

        if (control.Kind == ControlKind.Choice)
        {
            canvas.DrawRect(valueRect, new Color(0.08f, 0.12f, 0.17f, 0.95f));
            canvas.DrawRect(valueRect, AccentColor, filled: false, width: 1f);
            canvas.DrawString(font, new Vector2(valueRect.Position.X + 8f, valueRect.Position.Y + 17f), "‹",
                HorizontalAlignment.Left, -1, 13, MutedColor);
            DrawCentered(canvas, font, Center(valueRect) + new Vector2(0f, 5f), control.Display(Design), 12, TextColor);
            canvas.DrawString(font, new Vector2(valueRect.End.X - 16f, valueRect.Position.Y + 17f), "›",
                HorizontalAlignment.Left, -1, 13, MutedColor);
            return;
        }

        var current = control.Value(Design);
        var fraction = (float)RangeFor(control).Fraction(current);
        canvas.DrawRect(valueRect, new Color(0.05f, 0.07f, 0.10f, 0.95f));
        canvas.DrawRect(new Rect2(valueRect.Position, new Vector2(valueRect.Size.X * fraction, valueRect.Size.Y)),
            new Color(0.12f, 0.34f, 0.46f, 0.95f));
        canvas.DrawRect(valueRect, MutedColor, filled: false, width: 1f);
        canvas.DrawRect(new Rect2(valueRect.Position.X + valueRect.Size.X * fraction - 2f, valueRect.Position.Y, 4f, valueRect.Size.Y),
            AccentColor);

        canvas.DrawString(font, new Vector2(row.Position.X + 190f, labelY), control.Display(Design),
            HorizontalAlignment.Left, -1, 13, AccentColor);
        DrawButton(canvas, font, hashRect, "#", mouse, WarmColor, size: 14);
    }

    private static Vector2 Center(Rect2 rect) => rect.Position + rect.Size * 0.5f;

    private static float ClampInside(float y, float centerY, float radius, float margin = 2f)
    {
        var limit = Mathf.Max(1f, radius - margin);
        return centerY + Mathf.Clamp(y - centerY, -limit, limit);
    }

    private static void DrawCentered(Node2D canvas, Font font, Vector2 center, string text, int size, Color color)
    {
        var width = font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        canvas.DrawString(font, new Vector2(center.X - width * 0.5f, center.Y), text,
            HorizontalAlignment.Left, -1, size, color);
    }

    private static void DrawButton(
        Node2D canvas,
        Font font,
        Rect2 rect,
        string label,
        Vector2 mouse,
        Color tint,
        int size = 12)
    {
        var hovered = rect.HasPoint(mouse);
        canvas.DrawRect(rect, hovered ? new Color(0.20f, 0.26f, 0.34f, 0.95f) : RowBg);
        canvas.DrawRect(rect, tint, filled: false, width: hovered ? 1.5f : 1f);
        DrawCentered(canvas, font, Center(rect) + new Vector2(0f, size * 0.36f), label, size, tint);
    }

    private void DrawCurveEditor(Node2D canvas, Font font, Rect2 panel, Vector2 mouse)
    {
        var area = new Rect2(
            panel.Position + new Vector2(18f, 18f),
            panel.Size - new Vector2(36f, 36f));
        canvas.DrawRect(area, new Color(0.02f, 0.03f, 0.05f, 0.99f));
        canvas.DrawRect(area, AccentColor, filled: false, width: 1f);
        canvas.DrawString(font, new Vector2(area.Position.X + 12f, area.Position.Y + 22f),
            "THRUST CURVE · transient multiplier vs. burn fraction", HorizontalAlignment.Left, -1, 13, AccentColor);
        canvas.DrawString(font, new Vector2(area.End.X - 12f, area.Position.Y + 22f),
            "C or Esc to close", HorizontalAlignment.Right, -1, 11, MutedColor);

        _curveGraph = new Rect2(
            area.Position.X + 24f,
            area.Position.Y + 54f,
            Mathf.Max(160f, area.Size.X * 0.62f),
            Mathf.Max(120f, area.Size.Y - 150f));
        canvas.DrawRect(_curveGraph, RowBg);
        canvas.DrawRect(_curveGraph, MutedColor, filled: false, width: 1f);

        for (var i = 0; i <= 4; i++)
        {
            var fraction = i / 4f;
            var x = _curveGraph.Position.X + fraction * _curveGraph.Size.X;
            canvas.DrawLine(new Vector2(x, _curveGraph.Position.Y), new Vector2(x, _curveGraph.End.Y),
                new Color(0.35f, 0.42f, 0.52f, 0.35f), 1f);
            var multiplier = i * EngineCurve.MaxMultiplier / 4f;
            var y = _curveGraph.End.Y - (float)(multiplier / EngineCurve.MaxMultiplier) * _curveGraph.Size.Y;
            canvas.DrawLine(new Vector2(_curveGraph.Position.X, y), new Vector2(_curveGraph.End.X, y),
                new Color(0.35f, 0.42f, 0.52f, 0.35f), 1f);
            canvas.DrawString(font, new Vector2(_curveGraph.Position.X - 4f, y + 4f),
                $"{multiplier:F1}x", HorizontalAlignment.Right, -1, 10, MutedColor);
        }

        var nominalY = CurveScreenPoint(new EngineCurvePoint(0, 1)).Y;
        canvas.DrawLine(new Vector2(_curveGraph.Position.X, nominalY), new Vector2(_curveGraph.End.X, nominalY),
            new Color(0.55f, 0.85f, 1f, 0.45f), 1f);

        if (_testRun is not null)
        {
            var fraction = Mathf.Clamp(_testTimeS / Mathf.Max(0.01f, (float)_testRun.DurationS), 0f, 1f);
            var x = _curveGraph.Position.X + fraction * _curveGraph.Size.X;
            var marker = CurveScreenPoint(new EngineCurvePoint(fraction, EngineCurve.FactorAt(Design.ThrustCurve, fraction)));
            canvas.DrawLine(new Vector2(x, _curveGraph.Position.Y), new Vector2(x, _curveGraph.End.Y),
                new Color(0.98f, 0.72f, 0.35f, 0.6f), 1f);
            canvas.DrawRect(new Rect2(marker - new Vector2(4f, 4f), new Vector2(8f, 8f)), GoodColor);
            canvas.DrawString(font, new Vector2(Mathf.Min(x + 6f, _curveGraph.End.X - 58f), _curveGraph.Position.Y + 12f),
                $"TEST {_testTimeS.ToString("F1", CultureInfo.InvariantCulture)}s",
                HorizontalAlignment.Left, -1, 10, WarmColor);
        }

        var points = CurvePoints();
        for (var i = 1; i < points.Count; i++)
            canvas.DrawLine(CurveScreenPoint(points[i - 1]), CurveScreenPoint(points[i]), AccentColor, 2f);

        for (var i = 0; i < points.Count; i++)
        {
            var point = CurveScreenPoint(points[i]);
            var color = i == _curveSelected ? GoodColor : WarmColor;
            canvas.DrawRect(new Rect2(point - new Vector2(5f, 5f), new Vector2(10f, 10f)), color);
        }

        var info = new Rect2(
            _curveGraph.End.X + 18f,
            _curveGraph.Position.Y,
            Mathf.Max(180f, area.End.X - 24f - _curveGraph.End.X - 18f),
            _curveGraph.Size.Y);
        var metrics = EngineCurve.Metrics(points);
        var lines = new[]
        {
            $"Preset      {_curvePreset}",
            $"Points      {points.Count}",
            $"Mean        {metrics.Mean:F3}x",
            $"Swing       {metrics.Swing:F2}x",
            $"Risk        {metrics.Severity:P0}",
            $"Burn        {Performance.BurnTimeS:F1} s",
            string.Empty,
            "Drag points or click graph",
            "# exact multiplier entry",
            "↑↓ multiplier · ←→ time",
            "+ add · - remove · R reset",
        };
        for (var i = 0; i < lines.Length; i++)
        {
            canvas.DrawString(font, new Vector2(info.Position.X, info.Position.Y + 12f + i * 17f), lines[i],
                HorizontalAlignment.Left, -1, 11, i < 6 ? TextColor : MutedColor);
        }

        if (_curveEntry)
        {
            var entry = new Rect2(info.Position, new Vector2(info.Size.X, 30f));
            canvas.DrawRect(entry, new Color(0.05f, 0.08f, 0.12f, 0.98f));
            canvas.DrawRect(entry, WarmColor, filled: false, width: 1f);
            canvas.DrawString(font, new Vector2(entry.Position.X + 8f, entry.Position.Y + 20f),
                $"Multiplier {_curveEntryBuffer}  ·  Enter commit · Esc cancel",
                HorizontalAlignment.Left, -1, 11, WarmColor);
        }

        var buttonY = area.End.Y - 40f;
        var buttonGap = 8f;
        var buttonWidth = Mathf.Max(80f, (area.Size.X - 48f - buttonGap * 3f) / 4f);
        _curveAddRect = new Rect2(area.Position.X + 24f, buttonY, buttonWidth, 30f);
        _curveRemoveRect = new Rect2(_curveAddRect.End.X + buttonGap, buttonY, buttonWidth, 30f);
        _curveResetRect = new Rect2(_curveRemoveRect.End.X + buttonGap, buttonY, buttonWidth, 30f);
        _curveDoneRect = new Rect2(_curveResetRect.End.X + buttonGap, buttonY, buttonWidth, 30f);
        DrawButton(canvas, font, _curveAddRect, "Add (+)", mouse, AccentColor);
        DrawButton(canvas, font, _curveRemoveRect, "Remove (-)", mouse, WarmColor);
        DrawButton(canvas, font, _curveResetRect, "Reset curve (R)", mouse, ErrorColor);
        DrawButton(canvas, font, _curveDoneRect, "Done (C)", mouse, GoodColor);
    }

    private void DrawCutaway(Node2D canvas, Font font, Rect2 area)
    {
        canvas.DrawRect(area, new Color(0.025f, 0.035f, 0.055f, 0.97f));
        canvas.DrawRect(area, new Color(0.38f, 0.52f, 0.68f, 0.5f), filled: false, width: 1f);

        var contour = Performance.Contour;
        var instability = (float)Performance.Instability;
        var testSample = SampleAt(_testRun, _testTimeS);
        var rud = _testRun?.Outcome == EngineTestOutcome.Rud && testSample?.Disturbed == true;
        var anomaly = _testRun?.Outcome == EngineTestOutcome.Anomaly && testSample?.Disturbed == true;
        var flowFraction = _testRun is null
            ? 1f
            : Mathf.Clamp((float)(testSample?.ThrustN ?? 0) / Mathf.Max(1f, (float)Performance.ThrustN), 0f, 1f);
        var flowAlpha = rud || !Performance.CanRunTest ? 0f : Mathf.Max(0.15f, flowFraction);
        var shake = rud ? 2.5f : anomaly ? 1.4f : 1f;
        var centerY = area.Position.Y + area.Size.Y * 0.44f;
        var startX = area.Position.X + 18f;
        // Reserve readable space at either end of this schematic across design scales.
        var solid = Design.Architecture == EngineArchitecture.SolidMotor;
        var bodyDiameter = solid ? Design.GrainOuterDiameterMm : Design.ChamberDiameterMm;
        var bodyLength = solid ? Design.GrainLengthMm
            : Performance.ChamberVolumeM3 * 1e9 / (Math.PI * bodyDiameter * bodyDiameter / 4);
        var bodyShare = Math.Clamp(bodyLength / (bodyLength + Design.NozzleLengthMm), 0.22, 0.68);
        var throatX = startX + (area.Size.X - 36f) * (float)bodyShare;
        var shoulderStartX = throatX - 18f;
        var nozzleEndX = area.End.X - 18f;
        var nozzleSpan = Mathf.Max(20f, nozzleEndX - throatX);
        var maxRadius = Mathf.Min(area.Size.Y * 0.24f, 58f);
        var exitRadius = maxRadius;
        var throatRadius = Mathf.Clamp(
            (float)(exitRadius * contour.Throat.RadiusMm / Mathf.Max(0.01, contour.Exit.RadiusMm)),
            3f,
            exitRadius * 0.85f);
        var chamberRadius = Mathf.Clamp(
            (float)(throatRadius * bodyDiameter / Mathf.Max(1f, Design.ThroatDiameterMm)),
            throatRadius + 5f,
            maxRadius * 1.25f);

        var top = new List<Vector2>
        {
            new(startX, centerY - chamberRadius),
            new(shoulderStartX, centerY - chamberRadius),
            new(throatX, centerY - throatRadius),
        };
        var exitRadiusMm = (float)Mathf.Max(0.01, contour.Exit.RadiusMm);
        var radiusScale = exitRadius / exitRadiusMm;
        foreach (var sample in contour.Samples)
        {
            var x = throatX + nozzleSpan * (float)sample.AxialMm / Mathf.Max(1f, (float)contour.Exit.AxialMm);
            top.Add(new Vector2(x, centerY - Mathf.Max(throatRadius, (float)sample.RadiusMm * radiusScale)));
        }

        var polygon = top.Concat(top.AsEnumerable().Reverse().Select(point =>
            new Vector2(point.X, centerY * 2f - point.Y))).ToArray();
        canvas.DrawColoredPolygon(polygon, new Color(0.16f, 0.20f, 0.26f, 0.98f));

        float InteriorRadius(float x)
        {
            if (x <= shoulderStartX)
                return chamberRadius;
            if (x < throatX)
                return Mathf.Lerp(
                    chamberRadius,
                    throatRadius,
                    (x - shoulderStartX) / Mathf.Max(1f, throatX - shoulderStartX));
            if (x <= nozzleEndX)
                return RadiusAtAxial(contour, x, throatX, nozzleSpan, throatRadius, exitRadius);
            return exitRadius;
        }

        var pulse = 0.5f + 0.5f * Mathf.Sin(_time * (4f + instability * 24f));
        var chamberGlow = rud
            ? new Color(1f, 0.24f, 0.18f, 0.16f + 0.14f * pulse)
            : anomaly
                ? new Color(1f, 0.52f, 0.22f, 0.12f + 0.18f * pulse)
                : new Color(1f, 0.62f, 0.24f, 0.10f + 0.18f * pulse * (0.3f + instability));
        var chamberTop = new[]
        {
            new Vector2(startX + 2f, centerY - chamberRadius + 3f),
            new Vector2(shoulderStartX, centerY - chamberRadius + 3f),
            new Vector2(throatX, centerY - throatRadius + 2f),
        };
        var chamberPolygon = chamberTop.Concat(chamberTop.Reverse().Select(point =>
            new Vector2(point.X, centerY * 2f - point.Y))).ToArray();
        if (Performance.CanRunTest)
            canvas.DrawColoredPolygon(chamberPolygon, chamberGlow);

        for (var i = 0; i < 14; i++)
        {
            var phase = (_time * (0.28f + instability * 0.20f) + i / 14f) % 1f;
            var x = Mathf.Lerp(startX + 5f, throatX - 4f, phase);
            var x2 = Mathf.Min(throatX, x + 10f + phase * 10f);
            var radius1 = InteriorRadius(x);
            var radius2 = InteriorRadius(x2);
            var wobble = Mathf.Sin(_time * (8f + i) + i * 1.3f) * instability * shake * Mathf.Min(5f, radius1 * 0.25f);
            var streakColor = new Color(1f, 0.74f, 0.36f, (0.16f + 0.20f * phase) * flowAlpha);
            canvas.DrawLine(
                new Vector2(x, ClampInside(centerY - radius1 * 0.55f + wobble, centerY, radius1, 2f)),
                new Vector2(x2, ClampInside(centerY - radius2 * 0.55f + wobble * 1.1f, centerY, radius2, 2f)),
                streakColor,
                2f);
            canvas.DrawLine(
                new Vector2(x, ClampInside(centerY + radius1 * 0.55f - wobble, centerY, radius1, 2f)),
                new Vector2(x2, ClampInside(centerY + radius2 * 0.55f - wobble * 1.1f, centerY, radius2, 2f)),
                streakColor,
                2f);
        }

        if (rud)
        {
            var crackColor = new Color(1f, 0.32f, 0.18f, 0.20f + 0.35f * pulse);
            for (var i = 0; i < 5; i++)
            {
                var phase = (i + 0.5f) / 5f;
                var x = Mathf.Lerp(startX + 10f, throatX - 6f, phase);
                var radius = InteriorRadius(x);
                var y1 = ClampInside(
                    centerY - radius * 0.28f + Mathf.Sin(_time * 18f + i) * radius * 0.18f,
                    centerY, radius, 3f);
                var y2 = ClampInside(
                    centerY + radius * 0.34f - Mathf.Sin(_time * 21f + i) * radius * 0.20f,
                    centerY, radius, 3f);
                canvas.DrawLine(new Vector2(x, y1), new Vector2(x + 9f, y2), crackColor, 2f);
            }
        }

        var innerTop = new List<Vector2> { new(throatX, centerY - throatRadius * 0.86f) };
        foreach (var sample in contour.Samples.Skip(1))
        {
            var x = throatX + nozzleSpan * (float)sample.AxialMm / Mathf.Max(1f, (float)contour.Exit.AxialMm);
            var radius = Mathf.Max(1f, (float)sample.RadiusMm * radiusScale * 0.86f);
            innerTop.Add(new Vector2(x, centerY - radius));
        }

        var innerPolygon = innerTop.Concat(innerTop.AsEnumerable().Reverse().Select(point =>
            new Vector2(point.X, centerY * 2f - point.Y))).ToArray();
        canvas.DrawColoredPolygon(innerPolygon,
            new Color(0.28f, 0.72f, 1f, (0.07f + 0.10f * pulse * (0.3f + instability)) * flowAlpha));

        for (var i = 0; i < 18; i++)
        {
            var phase = (_time * (0.42f + instability * 0.24f) + i / 18f) % 1f;
            var x = Mathf.Lerp(throatX, nozzleEndX, phase);
            var x2 = Mathf.Min(nozzleEndX, x + 10f + phase * 14f);
            var radius1 = InteriorRadius(x);
            var radius2 = InteriorRadius(x2);
            var wobble = Mathf.Sin(_time * (11f + i) + i * 1.7f) * instability * shake * Mathf.Min(4f, radius1 * 0.22f);
            var streakColor = new Color(0.38f, 0.82f, 1f, (0.18f + 0.18f * phase) * flowAlpha);
            canvas.DrawLine(
                new Vector2(x, ClampInside(centerY - radius1 * 0.68f + wobble, centerY, radius1, 2f)),
                new Vector2(x2, ClampInside(centerY - radius2 * 0.68f + wobble * 1.1f, centerY, radius2, 2f)),
                streakColor,
                Mathf.Clamp(2.5f - phase, 1f, 2.5f));
            canvas.DrawLine(
                new Vector2(x, ClampInside(centerY + radius1 * 0.68f - wobble, centerY, radius1, 2f)),
                new Vector2(x2, ClampInside(centerY + radius2 * 0.68f - wobble * 1.1f, centerY, radius2, 2f)),
                streakColor,
                Mathf.Clamp(2.5f - phase, 1f, 2.5f));
        }

        for (var i = 0; i < 14; i++)
        {
            var phase = (_time * (0.30f + instability * 0.25f) + i / 14f) % 1f;
            var x = Mathf.Lerp(nozzleEndX, area.End.X + 30f, phase);
            var radius = exitRadius + (x - nozzleEndX) * 0.20f;
            var wobble = Mathf.Sin(_time * (10f + i) + i * 1.7f) * instability * shake * 6f * phase;
            var segment = 9f + phase * 12f;
            var plumeColor = new Color(0.35f, 0.78f, 1f, 0.55f * (1f - phase * 0.6f) * flowAlpha);
            canvas.DrawLine(
                new Vector2(x, centerY - radius * 0.86f + wobble),
                new Vector2(x + segment, centerY - radius * 0.88f + wobble * 1.2f),
                plumeColor,
                Mathf.Clamp(3f - phase * 1.5f, 1f, 3f));
            canvas.DrawLine(
                new Vector2(x, centerY + radius * 0.86f + wobble),
                new Vector2(x + segment, centerY + radius * 0.88f + wobble * 1.2f),
                plumeColor,
                Mathf.Clamp(3f - phase * 1.5f, 1f, 3f));
        }

        canvas.DrawLine(new Vector2(startX, centerY), new Vector2(area.End.X - 8f, centerY),
            new Color(0.55f, 0.65f, 0.78f, 0.35f), 1f);
        canvas.DrawPolyline(polygon.Append(polygon[0]).ToArray(), AccentColor, 1.5f, true);

        canvas.DrawString(font, new Vector2(area.Position.X + 12f, area.Position.Y + 18f),
            "CUTAWAY · chamber → throat → nozzle", HorizontalAlignment.Left, -1, 12, MutedColor);
        var stabilityText = !Performance.CanRunTest
            ? "Outside the test flow model"
            : $"instability {Performance.Instability:P0}" + (Performance.RudRisk ? " · high risk flagged" : "");
        canvas.DrawString(font, new Vector2(area.Position.X + 12f, area.End.Y - 12f), stabilityText,
            HorizontalAlignment.Left, -1, 12, Performance.RudRisk ? ErrorColor : GoodColor);
        canvas.DrawString(font, new Vector2(area.End.X - 12f, area.End.Y - 12f),
            TestPlaybackLabel(), HorizontalAlignment.Right, -1, 10,
            !Performance.CanRunTest || _testRun?.Outcome == EngineTestOutcome.Rud ? ErrorColor : GoodColor);
    }

    private static float RadiusAtAxial(
        NozzleContour contour,
        float x,
        float throatX,
        float nozzleSpan,
        float throatRadius,
        float exitRadius)
    {
        if (x <= throatX)
            return throatRadius;

        var fraction = Mathf.Clamp((x - throatX) / nozzleSpan, 0f, 1f);
        var axial = fraction * (float)contour.Exit.AxialMm;
        var samples = contour.Samples;
        for (var i = 1; i < samples.Count; i++)
        {
            if (axial > samples[i].AxialMm && i < samples.Count - 1)
                continue;

            var previous = samples[i - 1];
            var current = samples[i];
            var t = (axial - (float)previous.AxialMm)
                    / Mathf.Max(1e-6f, (float)(current.AxialMm - previous.AxialMm));
            var radiusMm = previous.RadiusMm + (current.RadiusMm - previous.RadiusMm) * t;
            return Mathf.Max(throatRadius, (float)(exitRadius * radiusMm / contour.Exit.RadiusMm));
        }

        return exitRadius;
    }

    private void DrawResults(Node2D canvas, Font font, Rect2 area)
    {
        canvas.DrawRect(area, new Color(0.03f, 0.04f, 0.06f, 0.95f));
        canvas.DrawRect(area, MutedColor, filled: false, width: 1f);
        canvas.DrawString(font, new Vector2(area.Position.X + 12f, area.Position.Y + 18f),
            $"RESULTS · {Performance.PropellantFidelity}", HorizontalAlignment.Left, -1, 12, AccentColor);
        canvas.DrawString(font, new Vector2(area.End.X - 12f, area.Position.Y + 18f), TestPlaybackLabel(),
            HorizontalAlignment.Right, -1, 11,
            !Performance.CanRunTest || _testRun?.Outcome == EngineTestOutcome.Rud ? ErrorColor : GoodColor);

        var progress = _testRun is null
            ? 0f
            : Mathf.Clamp(_testTimeS / Mathf.Max(0.01f, (float)_testRun.DurationS), 0f, 1f);
        var bar = new Rect2(area.Position.X + 12f, area.Position.Y + 30f, area.Size.X - 24f, 4f);
        canvas.DrawRect(bar, RowBg);
        canvas.DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * progress, bar.Size.Y)),
            _testRun?.Outcome == EngineTestOutcome.Rud ? ErrorColor : AccentColor);

        var live = SampleAt(_testRun, _testTimeS);
        var liveThrust = live?.ThrustN ?? Performance.ThrustN;
        var liveIsp = live?.SpecificImpulseS ?? Performance.SpecificImpulseS;
        var livePressure = live?.ChamberPressureBar ?? Performance.ChamberPressureBar;
        var rudTime = _testRun?.Outcome == EngineTestOutcome.Rud
            ? $"{_testRun.EventTimeS:F1} s"
            : "none";
        var lines = new[]
        {
            $"Thrust        {liveThrust / 1000f:N2} kN",
            $"Vacuum        {Performance.VacuumThrustN / 1000f:N2} kN",
            $"Isp           {liveIsp:F1} s",
            $"Vac Isp       {Performance.VacuumSpecificImpulseS:F1} s",
            $"Nominal burn  {Performance.BurnTimeS:F1} s",
            $"Mass flow     {Performance.MassFlowKgS:F2} kg/s",
            $"Total impulse {Performance.TotalImpulseNs / 1000f:N0} kN·s",
            $"Propellant    {Performance.PropellantMassKg:F0} kg",
            $"Altitude      {Design.TestAltitudeKm:F1} km ASL",
        };
        var ambientBar = StandardAtmosphere.PressureBarAtAltitudeKm(Design.TestAltitudeKm);
        var pressureLabel = live is not null ? "Pc (live)"
            : Design.Architecture == EngineArchitecture.SolidMotor ? "Peak Pc" : "Pc";
        var rightLines = new[]
        {
            $"{pressureLabel,-13} {livePressure:F1} bar",
            $"L*            {Performance.CharacteristicLengthM:F2} m",
            $"Expansion     {Performance.ExpansionRatio:F1} : 1",
            $"Exit P        {Performance.ExitPressureBar:F2} bar",
            $"Dry mass      {Performance.DryMassKg:F0} kg",
            $"Cost          {Performance.CostCredits:N0} cr",
            $"Complexity    {Performance.ComplexityIndex:P0}",
            _testRun is null
                ? $"Development   {Performance.DevelopmentMonths:F1} mo"
                : $"RUD time      {rudTime}",
            $"Ambient       {ambientBar:F3} bar",
        };

        for (var i = 0; i < lines.Length; i++)
        {
            var y = area.Position.Y + 40f + i * 17f;
            canvas.DrawString(font, new Vector2(area.Position.X + 12f, y), lines[i],
                HorizontalAlignment.Left, -1, 12, TextColor);
            canvas.DrawString(font, new Vector2(Center(area).X + 8f, y), rightLines[i],
                HorizontalAlignment.Left, -1, 12, TextColor);
        }

        var oddsY = area.Position.Y + 40f + lines.Length * 17f + 6f;
        var odds = EngineTestRunner.Odds(Performance);
        var oddsText = odds is { } value
            ? $"TEST odds · nominal {value.Nominal:P1} · anomaly {value.Anomaly:P1} · RUD {value.Rud:P1}"
            : "TEST odds unavailable outside the flow model";
        canvas.DrawString(font, new Vector2(area.Position.X + 12f, oddsY), oddsText,
            HorizontalAlignment.Left, -1, 12, odds is { Nominal: >= 0.7 } ? GoodColor : WarmColor);

        var flagY = oddsY + 18f;
        if (Performance.Flags.Count == 0)
        {
            canvas.DrawString(font, new Vector2(area.Position.X + 12f, flagY),
                "No stability warnings from the model", HorizontalAlignment.Left, -1, 11, GoodColor);
            return;
        }

        var flags = Performance.Flags.OrderByDescending(flag => flag.Code == "PRESSURE_BELOW_AMBIENT")
            .ThenByDescending(flag => flag.AnomalyRange.HasValue).Take(3);
        foreach (var flag in flags)
        {
            var color = flag.Severity > 0.5 ? ErrorColor : WarmColor;
            canvas.DrawString(font, new Vector2(area.Position.X + 12f, flagY), $"! {flag.Title} · {flag.Detail}",
                HorizontalAlignment.Left, area.Size.X - 24f, 10, color);
            flagY += 14f;
            if (odds.HasValue && flag.AnomalyRange is { } range)
            {
                canvas.DrawString(font, new Vector2(area.Position.X + 22f, flagY),
                    $"Anomaly +{flag.ReliabilityPenalty * 100:F1} pp · range {range.Low * 100:F1}–{range.High * 100:F1} pp · RUD +0 pp",
                    HorizontalAlignment.Left, area.Size.X - 34f, 10, MutedColor);
                flagY += 14f;
            }
        }
    }

    private void DrawEditOverlay(Node2D canvas, Font font, Rect2 panel)
    {
        var size = new Vector2(430f, 150f);
        var position = panel.Position + (panel.Size - size) * 0.5f;
        var rect = new Rect2(position, size);
        canvas.DrawRect(new Rect2(Vector2.Zero, canvas.GetViewportRect().Size), new Color(0f, 0f, 0f, 0.45f));
        canvas.DrawRect(rect, PanelBg);
        canvas.DrawRect(rect, AccentColor, filled: false, width: 2f);
        canvas.DrawString(font, new Vector2(position.X + 16f, position.Y + 26f),
            _editMessage, HorizontalAlignment.Left, -1, 13, AccentColor);

        var field = new Rect2(position.X + 16f, position.Y + 42f, size.X - 32f, 38f);
        canvas.DrawRect(field, new Color(0.05f, 0.07f, 0.10f, 0.98f));
        canvas.DrawRect(field, MutedColor, filled: false, width: 1f);
        canvas.DrawString(font, new Vector2(field.Position.X + 10f, field.Position.Y + 25f),
            _editBuffer, HorizontalAlignment.Left, -1, 18, TextColor);
        var width = font.GetStringSize(_editBuffer, HorizontalAlignment.Left, -1, 18).X;
        canvas.DrawRect(new Rect2(field.Position.X + 12f + width, field.Position.Y + 8f, 2f, 22f), AccentColor);

        var buttonWidth = (size.X - 44f) * 0.5f;
        _editCommitRect = new Rect2(position.X + 16f, position.Y + 100f, buttonWidth, 32f);
        _editCancelRect = new Rect2(position.X + 28f + buttonWidth, position.Y + 100f, buttonWidth, 32f);
        DrawButton(canvas, font, _editCommitRect, "Commit (Enter)", Vector2.Zero, GoodColor);
        DrawButton(canvas, font, _editCancelRect, "Cancel (Esc)", Vector2.Zero, WarmColor);
    }
}

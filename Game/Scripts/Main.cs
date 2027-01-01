using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using H3;
using H3.Model;
using Sim.Biomes;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hardware;
using Sim.Hex;
using Sim.Movement;
using Sim.Mission;
using Sim.Time;
using Sim.Site;
using Sim.World;

/// <summary>
/// Phase 1 entry point: loads the Moon bake, shows the region overview and lets
/// the player zoom into a single region's fine hexes.
/// </summary>
public partial class Main : Node2D
{
    private const int LegendRowHeight = 20;
    private const int MaxColonyRows = 12;
    private const float PanelLeft = 18f;
    private const float PanelTop = 18f;
    private const float PanelWidth = 300f;
    private const double AutosaveSeconds = 5.0;

    private const int BenchmarkWarmupFrames = 12;
    private const int DefaultBenchmarkFrames = 180;
    private const int MinimumBenchmarkFrames = 30;
    private const int MaximumBenchmarkFrames = 3600;

    private const string GlobeStatus =
        "Drag to rotate · wheel zoom · click to lock focus · Enter/A open area · Tab surface/biome · / search · M map · Esc pause";
    private const string RegionStatus =
        "Wheel zoom · right-drag pan · B build · Tab overlay · LMB or Enter opens site · G colony · Backspace back · Esc menu";
    private const string ManagementStatus =
        "B build · wheel zoom · right-drag pan · Q/E rotate 60° · Tab overlay · [ ] relief · Enter site · Backspace back · Esc menu";
    private const string SiteStatus =
        "Wheel zoom · right-drag pan · click cell to place · , / . building · Tab overlay · Del remove · Backspace back · Esc menu";
    private const string AreaStatus =
        "Wheel zoom · right-drag pan · G isometric · Tab overlay · LMB opens region · RMB recentres · V move · Backspace back · Esc menu";
    private const string AreaIsoStatus =
        "Wheel zoom · right-drag pan · G flat · Q/E yaw · [ ] relief · Tab overlay · V move · Backspace back · Esc menu";
    private const string LodStatus =
        "LOD · wheel zoom · right-drag pan · click to lock focus · Enter/A open area · zoom out for globe";

    private const float GlobeLodEntryZoom = 4.5f;
    private const float GlobeLodExitZoom = 4.25f;
    private const float GlobeLodFadeSeconds = 0.22f;

    private static readonly Color PanelColor = new(0.04f, 0.05f, 0.07f, 0.86f);
    private static readonly Color MutedText = new(0.68f, 0.72f, 0.78f);
    private static readonly Color AccentText = new(0.96f, 0.97f, 0.99f);

    private enum Mode
    {
        Globe,
        Region,
        Management,
        Site,
        Area,
    }

    private BodyWorld _world = null!;
    private SurfaceImagery? _imagery;
    private CoastGeometry? _coast;
    private Texture2D? _orbitalMapTexture;
    private string? _orbitalMapBodyKey;
    private FluidOverlay? _fluid;
    private BuildingRegistry _registry = null!;
    private static bool FreeBuild => HasArgument("--free-build");
    private static bool NoSave => FreeBuild || HasArgument("--nosave");
    private static BuildingRegistry SessionRegistry(string body) => FreeBuild
        ? BuildingCatalogue.FreeBuildRegistry(body) : BuildingCatalogue.RegistryFor(body);
    private IReadOnlyDictionary<string, string> _buildingNames =
        new Dictionary<string, string>(StringComparer.Ordinal);
    private CampaignState _campaign = null!;
    private CampaignService _campaignService = null!;
    private MoonGlobe _globe = null!;
    private RegionView _regionView = null!;
    private AreaView _areaView = null!;
    private ManagementView _managementView = null!;
    private SiteView _siteView = null!;
    private LodProbe? _lodProbe;
    private ShellOverlay _shell = null!;
    private CanvasLayer _worldLayer = null!;
    private GameSettings _settings = null!;
    private AgencySlotStore _catalogue = null!;
    private IReadOnlyDictionary<string, BakeFingerprint> _fingerprints = null!;
    private AgencyCampaign? _agency;
    private AgencySimulation _simulation = null!;
    private readonly Dictionary<string, CampaignState> _states = new();
    private readonly List<CampaignService> _background = new();
    private readonly List<BodyWorld> _backgroundWorlds = new();
    private static AgencyCampaign? _unsavedAgency;
    private static Dictionary<string, CampaignState>? _unsavedStates;
    private AgencyCampaignStore? _agencyStore;
    private LunarWindow? _moonWindow;
    private TranslunarResult? _moonApproach;
    private OrbitTarget? _moonParking;
    private ulong? _moonLaunchRegion;
    private Task<(LunarWindow Window, TranslunarResult Approach)>? _moonCalculation;
    private OrbitTarget? _moonCalculationParking;
    private ulong? _moonCalculationLaunchRegion;
    private Guid _moonCalculationAgencyId;
    private Font _font = null!;

    private static string? _pendingSlot;
    private static string? _pendingBody;
    private static bool _forceMenu;
    private static bool _skipCliView;
    private static bool _bodySwitch;

    private bool _started;

    private Mode _mode = Mode.Globe;
    private RegionViewMode _activeOverlay = RegionViewMode.Biome;
    private int _yawSteps;
    private string _status = GlobeStatus;

    private ulong _hoverRegion;
    private int _areaRings = 2;
    private AdministrativeArea? _administrativeArea;
    private string _hoverBiome = string.Empty;
    private int _hoverHexes;

    private int _selectedHex = -1;
    private int _siteParentOrdinal = -1;
    private Mode _returnMode = Mode.Region;
    private ulong? _returnAreaRegion;
    private bool _globeLodActive;
    private bool _globeLodForced;
    private float _globeLodFade;
    private string _selectedBiome = string.Empty;
    private int _selectedElevation;
    private CraterKind _selectedCrater;

    private int _routeLegs;
    private double _routeKm;
    private double _routeHours;

    private bool _reportFps;
    private bool _benchRedraw;
    private int _frameCounter;
    private double _frameSeconds;

    private bool _frameBudgetEnabled;
    private double _frameBudgetMs;
    private int _frameBudgetFrames;
    private int _frameBudgetCounter;
    private readonly List<double> _frameSamples = new();

    private readonly SimulationClock _clock = new();
    private double _autosaveElapsed;

    private int GameDay => (int)Math.Floor(_campaign.Meta.GameTimeHours / 24.0) + 1;

    private string GameClockText
    {
        get
        {
            var hours = _campaign.Meta.GameTimeHours;
            var hour = (int)Math.Floor(hours % 24.0);
            var minute = (int)Math.Floor((hours - Math.Floor(hours)) * 60.0);
            return $"{hour:00}:{minute:00}";
        }
    }

    public override void _Ready()
    {
        _font = ThemeDB.FallbackFont;
        _settings = GameSettings.Load();
        _catalogue = new AgencySlotStore(_settings.SaveRoot);

        var explicitBody = _pendingBody ?? ArgumentValue("--body");
        var requestedBody = explicitBody ?? KnownBodies.Earth;
        var bodyKey = KnownBodies.TryNormalize(requestedBody);
        if (bodyKey is null)
        {
            GD.PushWarning($"unknown body '{requestedBody}'; loading {KnownBodies.Earth}");
            bodyKey = KnownBodies.Earth;
        }

        if (explicitBody is null && bodyKey == KnownBodies.Earth && !HasBodyBake(bodyKey))
        {
            GD.PushWarning("Earth bake is not available; falling back to Moon");
            bodyKey = KnownBodies.Moon;
        }

        _world = OpenBody(bodyKey);
        _fingerprints = AvailableFingerprints(_world);
        _imagery = SurfaceImagery.TryLoad(_world);
        _coast = CoastGeometry.TryLoad(_world);
        if (_imagery is not null)
        {
            GD.Print($"surface imagery: {_imagery.SourceName} " +
                     $"({(_imagery.Synthetic ? "synthetic CI fixture" : "public-data source")})");
        }

        _fluid = FluidOverlay.TryLoad(_world);
        if (_fluid is not null)
        {
            GD.Print($"fluid overlay: {_fluid.SourceName} " +
                     $"({(_fluid.Synthetic ? "synthetic CI fixture" : "public-data source")})");
        }

        // World view sits below the HUD so the panel is never covered.
        _worldLayer = new CanvasLayer { Layer = -1 };
        AddChild(_worldLayer);

        _globe = new MoonGlobe();
        _worldLayer.AddChild(_globe);
        _globe.Initialize(_world);
        _globe.SetImagery(_imagery, _imagery is not null);
        _globe.RegionHovered += OnRegionHovered;
        _globe.RegionSelected += OnRegionSelected;

        _regionView = new RegionView { Visible = false, Coast = _coast };
        _regionView.SetImagery(_imagery);
        _regionView.SetFluid(_fluid);
        _worldLayer.AddChild(_regionView);
        _regionView.BuildFeedback += OnMapBuild;
        _regionView.HexHovered += OnHexHovered;
        _regionView.HexSelected += OnHexSelected;
        _regionView.SiteOpened += OnRegionSiteOpened;
        _regionView.SiteEntryRejected += OnRegionSiteEntryRejected;
        _regionView.RouteComputed += OnRouteComputed;
        _regionView.RouteCleared += OnRouteCleared;
        _regionView.ViewModeChanged += OnViewModeChanged;
        _regionView.BaseSpeedKmh = FloatArgument("--speed", (float)CampaignDefaults.DefaultRoverSpeedKmh);

        _areaView = new AreaView { Visible = false, Coast = _coast };
        _areaView.SetImagery(_imagery);
        _areaView.SetFluid(_fluid);
        _worldLayer.AddChild(_areaView);
        _areaView.RegionOpened += OnAreaRegionOpened;
        _areaView.RegionRecentred += OnAreaRegionRecentred;
        _areaView.DispatchRequested += OnAreaDispatchRequested;
        _areaView.AreaHovered += OnAreaHovered;

        _registry = SessionRegistry(_world.BodyKey);
        _buildingNames = _registry.All.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.DisplayName,
            StringComparer.Ordinal);

        _managementView = new ManagementView { Visible = false, Coast = _coast };
        _managementView.SetImagery(_imagery);
        _managementView.SetFluid(_fluid);
        _worldLayer.AddChild(_managementView);
        _managementView.BuildFeedback += OnMapBuild;
        _managementView.HexHovered += OnHexHovered;
        _managementView.HexSelected += OnHexSelected;
        _managementView.ViewModeChanged += OnViewModeChanged;
        _managementView.ReliefScale = FloatArgument("--relief", _settings.ReliefScale);

        _siteView = new SiteView { Visible = false };
        _worldLayer.AddChild(_siteView);
        _siteView.HexHovered += OnSiteHexHovered;
        _siteView.HexSelected += OnSiteHexSelected;
        _siteView.ActiveBuildingChanged += OnActiveBuildingChanged;
        _siteView.BuildingsChanged += OnBuildingsChanged;
        _siteView.PlacementFeedback += OnPlacementFeedback;

        _shell = new ShellOverlay
        {
            SaveRootLabel = _settings.SaveRoot,
            BodyLabel = KnownBodies.DisplayName(_world.BodyKey),
            BodyKey = _world.BodyKey,
            VisualLodEnabled = _settings.EnableVisualLod,
        };
        AddChild(_shell);
        PerformanceOverlay.Attach(this);
        _shell.Command += OnShellCommand;
        _shell.TechViewProvider = CurrentTechView;
        _shell.FleetViewProvider = CurrentFleetView;
        _shell.MissionViewProvider = CurrentMissionsView;
        _shell.MaintenanceViewProvider = CurrentMaintenanceView;
        _shell.FactoryViewProvider = CurrentFactoryView;
        _shell.ReleaseDesign = design =>
        {
            var released = _campaign.ReleaseDesign(design.Normalized());
            if (released == null) _shell.PushToast("Resolve engine test errors before production.", error: true);
            else if (_campaignService.SaveSimulation()) _shell.PushToast($"{released.Name} selected for production.");
            else _shell.PushToast("Design selected in memory only. Check save status.", error: true);
            return released;
        };
        _shell.MissionControlProvider = CurrentMissionControlView;
        _shell.CargoProvider = CargoRoutes;
        _shell.OrbitalMapProvider = CurrentOrbitalMapView;
        _shell.OrbitalMapTextureProvider = OrbitalMapTexture;
        _shell.TestResourcesProvider = () =>
            new[] { new ShellOverlay.TestResourceRow("credits", _campaign.Meta.Credits),
                    new ShellOverlay.TestResourceRow("science", _campaign.Meta.SciencePoints) }
                .Concat(_campaign.TestResourceIds().Select(id =>
                    new ShellOverlay.TestResourceRow(id, _campaign.Meta.Stockpile.GetValueOrDefault(id))))
                .ToArray();

        GD.Print($"{KnownBodies.DisplayName(_world.BodyKey)} loaded: {_world.Regions.Count} regions, {_world.Biomes.Count} biomes.");

        _globe.Spin = HasArgument("--spin");
        _reportFps = HasArgument("--fps") || _settings.ShowFps;
        _benchRedraw = HasArgument("--redraw");

        var frameBudget = ArgumentValue("--frame-budget");
        if (frameBudget is not null)
        {
            if (double.TryParse(frameBudget, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var budgetMs)
                && budgetMs > 0.0)
            {
                _frameBudgetMs = budgetMs;
                _frameBudgetFrames = Math.Clamp(
                    IntArgument("--frames", DefaultBenchmarkFrames),
                    MinimumBenchmarkFrames,
                    MaximumBenchmarkFrames);
                _frameBudgetEnabled = true;
                _benchRedraw = true;
                _reportFps = false;
            }
            else
            {
                GD.PushWarning(
                    $"invalid --frame-budget='{frameBudget}'; expected a positive number of milliseconds");
            }
        }

        var reloadSlot = _pendingSlot;
        var forceMenu = _forceMenu;
        var skipCli = _skipCliView;
        var bodySwitch = _bodySwitch;
        _pendingSlot = null;
        _pendingBody = null;
        _forceMenu = false;
        _skipCliView = false;
        _bodySwitch = false;

        var autoStart = !forceMenu
                        && (reloadSlot is not null
                            || HasArgument("--continue")
                            || OS.GetCmdlineUserArgs().Length > 0)
                        && !HasArgument("--menu");

        if (!autoStart)
        {
            ShowMainMenu();

            var menuShot = FindShotPath();
            if (menuShot is not null)
                CaptureAndQuit(menuShot);

            return;
        }

        try
        {
            StartCampaign(
                reloadSlot ?? ResolveStartupSlot(),
                fresh: HasArgument("--fresh") && !bodySwitch,
                skipCliView: skipCli);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidDataException or ArgumentException)
        {
            GD.PushWarning($"agency campaign not loaded: {ex.Message}");
            ShowMainMenu();
            _shell.PushToast($"campaign not loaded: {ex.Message}", error: true);
            return;
        }

        if (!skipCli)
            ApplyCommandLine();

        // The setting is the normal user path; --lod remains an automation
        // override and deliberately does not change the persisted preference.
        ApplyStartupLod();

        if (!skipCli && ArgumentValue("--smoke-district") != null
            && (!HasArgument("--nosave") || !HasArgument("--fresh") || !_frameBudgetEnabled
                || !SmokeDistrict(IntArgument("--smoke-district", 0))))
        {
            GD.PushError("district smoke failed (requires --fresh --nosave --view=area --frame-budget)");
            GetTree().Quit(1);
            return;
        }

        if (!skipCli && HasArgument("--smoke-navigation"))
        {
            if (!HasArgument("--nosave") || !_frameBudgetEnabled || !SmokeNavigation())
            {
                GD.PushError("navigation smoke failed (requires --nosave and --frame-budget)");
                GetTree().Quit(1);
                return;
            }
        }

        if (!skipCli && HasArgument("--smoke-logistics"))
        {
            if (!PrepareTrafficSmoke())
            {
                GD.PushError("logistics smoke requires a fresh unsaved land site and frame budget");
                GetTree().Quit(1);
                return;
            }
            OpenSupply(smokeTraffic: true);
        }
        else if (HasArgument("--supply"))
            OpenSupply();

        if (!skipCli && HasArgument("--smoke-freight"))
        {
            if (!CheckFreightMap())
            {
                GD.PushError("Freight map must open a specific shipment without advancing the simulation.");
                GetTree().Quit(1);
                return;
            }
            GD.Print("freight map: reciprocal routes and stable flight");
        }
        if (HasArgument("--map"))
            _shell.ToggleSystemMap();

        if (HasArgument("--tech"))
            _shell.OpenTechTree();

        if (HasArgument("--fleet"))
            _shell.OpenFleet();

        if (HasArgument("--missions"))
        {
            _shell.OpenMissions();
            GD.Print($"missions: offers={string.Join(",", _campaign.AvailableContracts.Select(item => item.Id))}");
        }

        if (HasArgument("--flight-control"))
        {
            _shell.OpenMissionControlPage(ArgumentValue("--flight-control"));
            GD.Print($"flight control: body={_world.BodyKey} launchers={_agency?.Body(_world.BodyKey).Launchers.Count ?? 0}");
        }
        if (HasArgument("--orbit-map"))
        {
            _shell.OpenOrbitalMap();
            GD.Print($"orbit map: body={_world.BodyKey} satellites={_agency?.Satellites.Count(satellite => satellite.Slot.BodyKey == _world.BodyKey) ?? 0}");
        }
        if (HasArgument("--moon-window") && _world.BodyKey == KnownBodies.Earth)
        {
            HandleMissionCommand(ShellCommand.FindMoonWindow, null);
            if (_moonWindow is { } window)
                GD.Print($"moon window: launch={window.LaunchUtc:O} burn={window.BurnUtc:O} arrival={window.ArrivalUtc:O} risk={window.RiskScore:F2}");
            if (_moonApproach is { } approach)
                GD.Print($"moon approach: close={approach.CloseApproach} missKm={approach.ApproachMissKm:F1} closestKm={approach.MinimumMoonDistanceKm:F1} orbitAltitudeKm={approach.CaptureOrbitAltitudeKm:F1} injectionMps={approach.InjectionDeltaVMps:F0} captureMps={approach.CaptureDeltaVMps:F0}");
        }

        if (HasArgument("--maintenance"))
            _shell.OpenMaintenance();

        if (HasArgument("--test-resources"))
        {
            _shell.OpenTestResources();
            GD.Print($"test resources: {string.Join(",", _campaign.TestResourceIds())}");
        }
        if (ArgumentValue("--grant-test-launcher") is { } testLauncherId)
        {
            OnShellCommand(ShellCommand.GrantTestLauncher, testLauncherId);
            GD.Print($"test launcher: body={_world.BodyKey} preset={testLauncherId} "
                + $"launchers={_agency?.Body(_world.BodyKey).Launchers.Count ?? 0}");
        }

        if (!skipCli && HasArgument("--smoke-lunar-click"))
        {
            if (string.IsNullOrWhiteSpace(ArgumentValue("--save")) || _world.BodyKey != KnownBodies.Earth)
            {
                GD.PushError("lunar click smoke: supply a disposable Earth slot with --save.");
                GetTree().Quit(1);
                return;
            }
            var requested = ArgumentValue("--smoke-lunar-click");
            var goal = LunarMissionGoal.Orbit;
            if (requested is not null && (!Enum.TryParse(requested, true, out goal) || !Enum.IsDefined(goal)))
            {
                GD.PushError("lunar click smoke: choose Flyby, Orbit or Landing.");
                GetTree().Quit(1);
                return;
            }
            ulong? landingHex = null;
            if (goal == LunarMissionGoal.Landing)
            {
                var target = ArgumentValue("--smoke-lunar-hex");
                if (!ulong.TryParse(target, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex)
                    || !TryReadLunarLandingSite(hex, out _))
                {
                    GD.PushError("lunar click smoke: provide a Moon fine H3 index with --smoke-lunar-hex.");
                    GetTree().Quit(1);
                    return;
                }
                landingHex = hex;
            }
            var before = _agency?.LunarFlights.Count ?? 0;
            var beforeHour = _agency?.GameTimeHours;
            var expectWait = HasArgument("--smoke-lunar-wait");
            var altitude = DoubleArgument("--smoke-lunar-altitude", 10_000);
            PrepareLunarSmokeWindow(altitude, DoubleArgument("--smoke-lunar-coast", 0.8), expectWait);
            var clicked = _agencyStore is not null && _agency is not null
                && _shell.ClickLunarAuthorizationForSmoke(goal, altitude, landingHex);
            if (expectWait)
            {
                var blocked = clicked && _agency is not null && _campaign.Meta.PendingEvents.Count > 0
                    && _agency.LunarFlights.Count == before && _agency.GameTimeHours == beforeHour
                    && _agency.Body(KnownBodies.Earth).Launchers is [{ Launched: false }];
                if (blocked) GD.Print("lunar wait smoke: pending decision preserved clock and launcher");
                else GD.PushError("lunar wait smoke: expected a pending decision to block a future departure.");
                GetTree().Quit(blocked ? 0 : 1);
                return;
            }
            if (!clicked || _agencyStore is null || _agency is null
                || _agency.LunarFlights.Count != before + 1)
            {
                var view = CurrentMissionControlView();
                GD.PushError($"lunar click smoke: launch did not record an outcome (pad={view.HasPad}, window={_moonWindow is not null}).");
                GetTree().Quit(1);
                return;
            }
            var flight = _agency.LunarFlights[^1];
            var expected = goal switch
            {
                LunarMissionGoal.Flyby => LunarFlightOutcome.Flyby,
                LunarMissionGoal.Orbit => LunarFlightOutcome.Orbit,
                _ => LunarFlightOutcome.Landed,
            };
            var expectedArgument = ArgumentValue("--smoke-lunar-expected");
            if (expectedArgument is not null
                && (!Enum.TryParse(expectedArgument, true, out expected) || !Enum.IsDefined(expected)))
            {
                GD.PushError("lunar click smoke: invalid expected outcome.");
                GetTree().Quit(1);
                return;
            }
            if ((requested is not null || expectedArgument is not null) && flight.Outcome != expected)
            {
                GD.PushError($"lunar click smoke: expected {expected}, got {flight.Outcome} ({flight.Descent?.Outcome}).");
                GetTree().Quit(1);
                return;
            }
            var beforeReplay = File.ReadAllText(_agencyStore.MetaPath);
            if (!_shell.FinishLunarReplayForSmoke() || File.ReadAllText(_agencyStore.MetaPath) != beforeReplay)
            {
                GD.PushError("lunar click smoke: playing replay changed the saved campaign.");
                GetTree().Quit(1);
                return;
            }
            _shell.OpenLunarReplay(flight);
            _shell.SkipLunarReplayForSmoke();
            var saved = _agencyStore.Load(_fingerprints).LunarFlights.LastOrDefault();
            if (saved?.Id != flight.Id || saved.Outcome != flight.Outcome
                || saved.Insertion != flight.Insertion || saved.InjectionBurn != flight.InjectionBurn
                || saved.LandingTarget != flight.LandingTarget
                || !(saved.Descent?.Samples ?? []).SequenceEqual(flight.Descent?.Samples ?? []))
            {
                GD.PushError("lunar click smoke: last saved flight differs from the recorded flight.");
                GetTree().Quit(1);
                return;
            }
            if (File.ReadAllText(_agencyStore.MetaPath) != beforeReplay)
            {
                GD.PushError("lunar click smoke: skipping replay changed the saved campaign.");
                GetTree().Quit(1);
                return;
            }
            GD.Print($"lunar click smoke: {flight.Outcome} saved and reloaded");
        }

        if (HasArgument("--hardware"))
        {
            _shell.OpenHardware(ArgumentValue("--hardware-preset"));
            if (HasArgument("--hardware-curve"))
                _shell.SetHardwareCurvePreset(ArgumentValue("--hardware-curve"));
            GD.Print(_shell.HardwareStatusLine());
            if (_shell.HardwarePresetStatusLine() is { } presetStatus)
                GD.Print(presetStatus);
            if (HasArgument("--hardware-curve"))
                GD.Print(_shell.HardwareCurveStatusLine());
            if (HasArgument("--hardware-test"))
            {
                GD.Print(_shell.HardwareTestStatusLine());
                GD.Print(_shell.HardwareTestOddsStatusLine());
                foreach (var line in _shell.HardwareTestBenchmarkStatusLines())
                    GD.Print(line);
            }
        }

        if (!skipCli && (HasArgument("--factories") || HasArgument("--factory-tool") || HasArgument("--factory-queue")))
            ApplyFactoryAutomation();
        if (!skipCli && (HasArgument("--rockets") || HasArgument("--rocket-assemble") || HasArgument("--rocket-launch")))
            ApplyRocketAutomation();

        if (!skipCli && ArgumentValue("--smoke-launch-click") is { } launchSmoke
            && !VerifyLaunchButton(launchSmoke))
        {
            GetTree().Quit(1);
            return;
        }

        var shotPath = FindShotPath();
        if (shotPath is not null)
            CaptureAndQuit(shotPath);
    }

    private bool VerifyLaunchButton(string mode)
    {
        if (_agencyStore is null || _campaignService.Store is null || _agency is null
            || string.IsNullOrWhiteSpace(ArgumentValue("--save")))
        {
            GD.PushError("launch button smoke: use a disposable writable slot with --save.");
            return false;
        }
        if (mode == "orbital")
        {
            _shell.OpenMissionControlPage("flight");
            var before = _agency.Flights.Count;
            if (_shell.ClickLaunchForSmoke(ShellCommand.LaunchOrbitalMission)
                && _agency.Flights.Count == before + 1
                && _agency.Flights[^1] is { Result.OrbitAchieved: true } flight)
            {
                var saved = _agencyStore.Load(_fingerprints);
                if (saved.Flights.Count == before + 1 && saved.Flights[^1].Id == flight.Id
                    && saved.Flights[^1].Result.OrbitAchieved
                    && saved.Body(flight.BodyKey).Launchers.Any(item => item.Id == flight.LauncherId && item.Launched))
                {
                    GD.Print($"launch button smoke: orbital achieved and reloaded · periapsis {flight.Result.FinalPeriapsisKm:0.##} km");
                    return true;
                }
            }
        }
        else if (mode == "vertical")
        {
            _shell.OpenRockets();
            var before = _campaign.Rockets.Where(rocket => rocket.Flight is null).Select(rocket => rocket.Id).ToHashSet();
            if (_shell.ClickLaunchForSmoke(ShellCommand.LaunchRocket))
            {
                var flown = _campaign.Rockets.Where(rocket => before.Contains(rocket.Id) && rocket.Flight is not null).ToArray();
                if (flown is [{ Flight: { LiftedOff: true } result } rocket])
                {
                    var reloaded = new CampaignState(_world, _registry);
                    reloaded.RestoreMeta(_campaignService.Store.LoadMeta(_fingerprints[_world.BodyKey]));
                    var saved = reloaded.Rockets.SingleOrDefault(item => item.Id == rocket.Id);
                    if (saved?.Flight == result)
                    {
                        GD.Print($"launch button smoke: vertical flight and reloaded · apogee {result.ApogeeKm:0.##} km");
                        return true;
                    }
                }
            }
        }
        GD.PushError($"launch button smoke: {mode} did not record and reload a successful flight.");
        return false;
    }

    private string ResolveStartupSlot()
    {
        var explicitSlot = ArgumentValue("--slot");
        if (!string.IsNullOrWhiteSpace(explicitSlot))
            return explicitSlot;
        var saveOverride = ArgumentValue("--save");
        if (!string.IsNullOrWhiteSpace(saveOverride))
            return new DirectoryInfo(Path.GetFullPath(saveOverride)).Name;
        if (NoSave) return "volatile";
        var last = _settings.LastSlotFor(_world.BodyKey);
        if (last is not null && _catalogue.TryGet(last, _fingerprints)?.State == SlotState.Ok)
            return last;
        return _catalogue.Create(NextCampaignName(), _fingerprints, NewRiverDataset());
    }

    private string? NewRiverDataset()
    {
        if (!_fingerprints.ContainsKey("earth")) return null;
        if (_world.BodyKey == "earth") return _world.RiverData?.Id;
        using var earth = OpenBody("earth");
        return earth.RiverData?.Id;
    }

    private void StartCampaign(
        string slotId,
        bool fresh,
        bool skipCliView = false)
    {
        if (Path.GetFileName(slotId) != slotId || slotId is "." or "..")
            throw new ArgumentException("Invalid agency slot id.", nameof(slotId));
        string slotDirectory;
        string slotName;

        // An agency slot spans all baked bodies, including when --save points
        // to an explicit directory. A body switch keeps that same root.
        var saveOverride = ArgumentValue("--save");
        if (!string.IsNullOrWhiteSpace(saveOverride))
        {
            slotDirectory = Path.GetFullPath(saveOverride);
            slotId = new DirectoryInfo(slotDirectory).Name;
            slotName = _catalogue.TryGet(slotId, _fingerprints)?.Name
                       ?? CampaignSlotStore.DefaultName(slotId);
        }
        else
        {
            slotDirectory = Path.Combine(_settings.SaveRoot, slotId);
            slotName = _catalogue.TryGet(slotId, _fingerprints)?.Name
                       ?? CampaignSlotStore.DefaultName(slotId);
        }

        var saving = !NoSave;
        _agencyStore = saving ? new AgencyCampaignStore(slotDirectory) : null;
        _agency = _agencyStore is not null && File.Exists(_agencyStore.MetaPath) && !fresh
            ? _agencyStore.Load(_fingerprints)
            : AgencyCampaign.Create(_fingerprints);
        if (_agencyStore == null || fresh || !File.Exists(_agencyStore.MetaPath))
            _agency.RiverDataset = NewRiverDataset();
        if (_agency.RiverDataset is {} expected && NewRiverDataset() != expected)
            throw new InvalidDataException("Missing or incompatible Earth river dataset");
        if (_agencyStore is not null && (fresh || !File.Exists(_agencyStore.MetaPath)))
        {
            _agency.Name = slotName;
            if (HasArgument("--smoke-lunar-click") && UlongArgument("--smoke-lunar-seed") is var seed and > 0)
                _agency.RngState = _agency.RngSeed = seed;
            _agencyStore.Save(_agency);
        }
        if (!saving && _unsavedAgency is not null)
            _agency = _unsavedAgency;
        var bodyDirectory = Path.Combine(slotDirectory, "bodies",
            _agency.GenerationId.ToString("N"), _world.BodyKey);

        var siteConfig = SiteScorerConfig.ForBody(_world.BodyKey, _world.Manifest.Body.RadiusKm) with
        {
            NetworkCoverage = GroundStationCoverage,
            Satellites = _agency.Satellites,
            GameHour = () => _campaign.Meta.GameTimeHours,
        };
        _campaign = new CampaignState(_world, _registry, siteConfig);
        if (_world.BodyKey == "earth" && _agency.RiverDataset is {} id)
            _campaign.EnableHydrology(id);
        _campaignService = new CampaignService(
            _world,
            _campaign,
            bodyDirectory,
            slotId,
            slotName,
            enabled: saving,
            fresh: false);
        _campaignService.Notified += (message, error) => _shell.PushToast(message, error);
        _campaignService.StatusChanged += QueueRedraw;

        _globe.SetRivers(_campaign.Rivers);
        _regionView.SetCampaign(_campaign);
        _managementView.SetCampaign(_campaign);

        _campaignService.Load();
        if (_campaignService.Store is null && saving)
            throw new InvalidDataException("Body campaign is incompatible with its agency save.");
        _states.Clear();
        _background.Clear();
        foreach (var previous in _backgroundWorlds) previous.Dispose();
        _backgroundWorlds.Clear();
        foreach (var key in _agency.Bodies.Keys)
        {
            var world = _world;
            var state = _campaign;
            var service = _campaignService;
            if (key != _world.BodyKey)
            {
                world = OpenBody(key);
                _backgroundWorlds.Add(world);
                if (BakeFingerprint.From(world.Manifest) != _agency.Fingerprints[key])
                    throw new InvalidDataException($"Background bake mismatch: {key}");
                state = new CampaignState(world, SessionRegistry(key));
                if (key == "earth" && _agency.RiverDataset is {} backgroundId)
                    state.EnableHydrology(backgroundId);
                service = new CampaignService(world, state,
                    Path.Combine(slotDirectory, "bodies", _agency.GenerationId.ToString("N"), key),
                    slotId, slotName, saving, fresh: false);
                service.Notified += (message, error) => _shell.PushToast($"{key} · {message}", error);
                service.Load();
                if (saving && service.Store is null)
                    throw new InvalidDataException($"Incompatible body campaign: {key}");
                _background.Add(service);
            }
            if (!saving && _unsavedStates?.TryGetValue(key, out var previous) == true)
            {
                state.RestoreMeta(previous.Meta);
                foreach (var index in previous.LoadedRegions)
                    state.InstallRegion(new RegionLoadResult(index, previous.Buildings(index).ToArray(),
                        Array.Empty<string>()), world.GetRegion(index));
            }
            _agency.ApplyToBodyMeta(key, state.Meta);
            state.RestoreMeta(state.Meta);
            service.LoadDevelopedRegions();
            state.ValidateWaterways();
            state.RouteChanged += message => _shell.PushToast(message, true);
            if (key == KnownBodies.Moon)
                foreach (var payload in _agency.LunarSurfacePayloads())
                    state.DeployLandedRover(payload);
            _states.Add(key, state);
        }
        _unsavedAgency = null;
        _unsavedStates = null;
        _simulation = new AgencySimulation(_agency, _states);
        _agency.ActiveBodyKey = _world.BodyKey;
        _simulation.Notified += (key, message) => _shell.PushToast($"{KnownBodies.DisplayName(key)} · {message}");
        foreach (var service in _background.Append(_campaignService))
            service.Simulation = _simulation;
        _campaignService.MetaSaving += OnAgencyMetaSaving;
        if (saving)
            _campaignService.SaveSimulation();
        _started = true;
        _worldLayer.Visible = true;
        _shell.Close();
        _areaView.Refresh();

        if (FreeBuild)
        {
            GD.Print("Free build · instant construction · saving disabled");
            _shell.PushToast("Free build · instant construction · saving disabled");
        }
        else if (string.IsNullOrWhiteSpace(saveOverride))
        {
            foreach (var key in _fingerprints.Keys)
                _settings.SetLastSlot(key, _campaignService.SlotId);
        }

        var view = _campaignService.ViewState;
        _globe.SetView(view.GlobeYawDegrees, view.GlobePitchDegrees, view.GlobeZoom);

        var cliRegion = skipCliView ? 0UL : UlongArgument("--region");
        var region = cliRegion != 0 ? cliRegion : _campaign.Meta.ActiveRegionIndex ?? 0UL;

        var areaRegion = region != 0 ? region : _world.Regions[0].Index;
        _administrativeArea = null;
        _areaView.SetAdministration(null);
        _areaRings = skipCliView ? 2 : Math.Clamp(IntArgument("--area-rings", 2), 1, 3);
        _globe.SelectRegion(null);
        _areaView.Load(_world, _campaign, _world.Geography.Window(areaRegion, _areaRings));

        // Area is the default drill-in from the globe; region is one step smaller.
        if (region != 0)
            ShowArea(region);
        else
            ShowGlobe();

        if (cliRegion == 0 && string.Equals(view.Mode, "globe", StringComparison.OrdinalIgnoreCase))
        {
            ShowGlobe();
        }
        else if (string.Equals(view.Mode, "management", StringComparison.OrdinalIgnoreCase)
                 && region != 0)
        {
            ShowRegion(region);
            ShowManagement();
        }
        else if (string.Equals(view.Mode, "region", StringComparison.OrdinalIgnoreCase)
                 && region != 0)
        {
            ShowRegion(region);
        }
        else if (string.Equals(view.Mode, "area", StringComparison.OrdinalIgnoreCase)
                 && region != 0)
        {
            ShowArea(region);
        }
        else if (string.Equals(view.Mode, "site", StringComparison.OrdinalIgnoreCase)
                 && region != 0
                 && view.SelectedHexOrdinal is { } restoredHex)
        {
            ShowRegion(region);
            ShowSite(restoredHex);
        }

        _yawSteps = ((view.ColonyRotationSteps % 6) + 6) % 6;
        _managementView.SetRotation(_yawSteps);
        _areaView.SetRotation(_yawSteps);

        // With a valid sidecar, true colour is the default for every slot. An
        // explicit --overlay always wins; saved UI state is used only when the
        // sidecar is absent. No schema change is needed for this preference.
        var overlayArgument = ArgumentValue("--overlay");
        var requestedOverlay = overlayArgument is not null
            ? ParseOverlay(overlayArgument)
            : _imagery is not null
                ? RegionViewMode.Imagery
                : ParseOverlay(view.Overlay);
        SetOverlay(requestedOverlay);

        _clock.Reset(_campaign.Meta.GameTimeHours);
        _autosaveElapsed = 0.0;
        // A fresh session runs at 1×; automation can pin the clock with --time=0.
        ApplyTimeSpeed(DoubleArgument("--time", 1.0) switch
        {
            <= 0.0 => 0,
            < 2.0 => 1,
            < 4.0 => 2,
            < 8.0 => 4,
            _ => 8,
        });

        RefreshMarkers();
        QueueRedraw();
    }

    private void OnAgencyMetaSaving(CampaignMeta meta)
    {
        SyncAgencyFromActiveBody(meta);
        if (_agency is null || _agencyStore is null) return;
        foreach (var service in _background)
            if (!service.SaveSimulation())
                throw new IOException($"Could not save background state to {service.SaveRoot}.");
        _agencyStore.Save(_agency);
        new CampaignStore(_agencyStore.SlotDirectory).SaveSummary(new SlotSummary
        {
            Id = _campaignService.SlotId,
            Name = _agency.Name,
            Path = _agencyStore.SlotDirectory,
            CreatedUtc = _agency.CreatedUtc,
            UpdatedUtc = _agency.UpdatedUtc,
            LastPlayedUtc = DateTimeOffset.UtcNow,
            BodyKey = _world.BodyKey,
            Credits = _agency.Credits,
            View = _campaignService.ViewState,
        });
    }

    private void SyncAgencyFromActiveBody(CampaignMeta meta)
    {
        if (_agency is null) return;
        _agency.CaptureFromBodyMeta(_world.BodyKey, meta);
    }

    private void ShowMainMenu()
    {
        _started = false;
        _mode = Mode.Globe;
        _status = GlobeStatus;
        _worldLayer.Visible = false;
        _globeLodActive = false;
        _globeLodFade = 0f;
        _lodProbe?.SetActive(false);
        _globe.SetProcessUnhandledInput(true);
        _globe.Visible = true;
        _regionView.Visible = false;
        _areaView.Visible = false;
        _managementView.Visible = false;
        _siteView.Visible = false;

        _shell.OpenMenu(_catalogue.List(_fingerprints), _settings.LastSlotFor(_world.BodyKey));
        QueueRedraw();
    }

    private ShellOverlay.TechTreeView CurrentTechView()
        => !_started || _campaign is null
            ? new ShellOverlay.TechTreeView(
                0.0, new HashSet<string>(StringComparer.Ordinal), _buildingNames)
            : new ShellOverlay.TechTreeView(
                _campaign.Meta.SciencePoints, _campaign.Meta.UnlockedTechs, _buildingNames);

    private string AreaStatusText()
        => _areaView.UsesIsometric
            ? $"isometric area · {ModeName(_areaView.Overlay)} · {AreaIsoStatus}"
            : $"flat area · {ModeName(_areaView.Overlay)} · {AreaStatus}";

    private ulong CurrentRegionIndex()
        => _areaView.IsLoaded
            ? _areaView.CenterRegion
            : _campaign.Meta.ActiveRegionIndex ?? _world.Regions[0].Index;

    private ulong EquipmentHex => _mode == Mode.Site
        ? (ulong)_regionView.Tile.Cells[_siteParentOrdinal]
        : _agency?.Body(_world.BodyKey).Depot.Hex ?? 0;

    private IReadOnlyDictionary<string, long> LocalEngines =>
        _agency?.Body(_world.BodyKey).Counts(EquipmentKind.Engine, EquipmentHex) ?? _campaign.EngineInventory;

    private bool LocalBuilding(BuildingInstance building) =>
        _agency == null || (ulong)building.ParentHex == EquipmentHex;

    private ShellOverlay.FactoryView CurrentFactoryView()
    {
        var factories = _campaign.Meta.ActiveRegionIndex is { } region
            ? _campaign.Buildings(region).Where(building => LocalBuilding(building) && building.DefId == EngineFactoryState.BuildingId)
                .OrderBy(building => (ulong)building.ParentHex)
                .ThenBy(building => building.LocalCenter.Q)
                .ThenBy(building => building.LocalCenter.R)
                .Select(building => new ShellOverlay.FactoryRow(
                    building.Id,
                    $"Hex {(ulong)building.ParentHex} · {building.LocalCenter}",
                    building.Status switch
                    {
                        BuildingStatus.Planned or BuildingStatus.UnderConstruction => $"construction {building.Progress:P0}",
                        _ when building.Paused => "paused",
                        _ when building.StatusReason.Length > 0 => building.StatusReason,
                        _ when building.HasDamage => $"damaged · {building.Capacity:P0} capacity",
                        _ => building.Status.ToString(),
                    },
                    building.Status is BuildingStatus.Operational or BuildingStatus.Idle,
                    _campaign.Factory(building.Id)?.Queue ?? Array.Empty<EngineProductionOrder>(),
                    _campaign.Factory(building.Id)?.ToolingPresetId,
                    _campaign.Factory(building.Id)?.CompletedWithTooling ?? 0))
                .ToArray()
            : Array.Empty<ShellOverlay.FactoryRow>();
        var hasPad = _campaign.Meta.ActiveRegionIndex is { } active
            && HasOperationalLaunchPad(active);
        return new ShellOverlay.FactoryView(factories, LocalEngines,
            _campaign.Hangar.Where(r => _agency?.Body(_world.BodyKey).VehicleAt(r.Id, EquipmentHex) != false).ToArray(), hasPad,
            _agency?.Body(_world.BodyKey).Manager, preset => _agency?.DevelopmentUnits(preset) ?? 0,
            _campaign.ProductionDesigns, _campaign.FlightHistory);
    }

    private ShellOverlay.OrbitalMapView CurrentOrbitalMapView()
        => new(_world.BodyKey, _agency?.CurrentDateUtc ?? DateTimeOffset.UtcNow,
            _agency?.GameTimeHours ?? 0, _world.Manifest.Body.RadiusKm,
            _agency?.Satellites.Where(satellite => satellite.Slot.BodyKey == _world.BodyKey)
                .OrderBy(satellite => satellite.Name, StringComparer.Ordinal)
                .ToArray() ?? Array.Empty<SatelliteAsset>(),
            _imagery?.SourceCredit ?? "Baked biome colours");

    private Texture2D? OrbitalMapTexture()
    {
        if (_orbitalMapTexture is not null && _orbitalMapBodyKey == _world.BodyKey)
            return _orbitalMapTexture;
        const int width = 512;
        const int height = 256;
        var colors = new Dictionary<ulong, Color>(_world.Regions.Count);
        for (var index = 0; index < _world.Regions.Count; index++)
        {
            var region = _world.Regions[index];
            colors[region.Index] = _imagery?.RegionMeans[index]
                ?? BiomePalette.For(_world.Biomes[region.DominantBiomeCode].Id);
        }
        var pixels = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            var latitude = 90.0 - (y + 0.5) * 180.0 / height;
            for (var x = 0; x < width; x++)
            {
                var longitude = -180.0 + (x + 0.5) * 360.0 / width;
                var cell = (ulong)HexGrid.FromLatLon(latitude, longitude, _world.RegionResolution);
                var color = colors.GetValueOrDefault(cell, new Color(0.13f, 0.18f, 0.22f));
                var offset = (y * width + x) * 3;
                pixels[offset] = (byte)Math.Clamp((int)(color.R * 255), 0, 255);
                pixels[offset + 1] = (byte)Math.Clamp((int)(color.G * 255), 0, 255);
                pixels[offset + 2] = (byte)Math.Clamp((int)(color.B * 255), 0, 255);
            }
        }
        _orbitalMapTexture = ImageTexture.CreateFromImage(
            Image.CreateFromData(width, height, false, Image.Format.Rgb8, pixels));
        _orbitalMapBodyKey = _world.BodyKey;
        GD.Print($"orbit map texture: body={_world.BodyKey} pixels={width}x{height} source={(_imagery is null ? "biome" : "imagery")}");
        return _orbitalMapTexture;
    }

    private ShellOverlay.MissionControlView CurrentMissionControlView()
    {
        var region = _campaign.Meta.ActiveRegionIndex;
        var (lat, lon) = region is { } index
            ? HexGrid.ToLatLon(new H3Index(index)) : (0.0, 0.0);
        var buildings = region is { } active
            ? _campaign.Buildings(active).Where(LocalBuilding).ToArray() : Array.Empty<BuildingInstance>();
        var hasPad = HasOperationalLaunchPad(region);
        var hasFactory = buildings.Any(building => building.DefId == EngineFactoryState.BuildingId
            && building.Status == BuildingStatus.Operational && !building.Paused);
        var body = _agency?.Body(_world.BodyKey);
        return new ShellOverlay.MissionControlView(_world.BodyKey, lat, lon, region,
            hasFactory, hasPad,
            LocalEngines,
            body?.Counts(EquipmentKind.Tank, EquipmentHex) ?? new Dictionary<string, long>(),
            body?.Counts(EquipmentKind.Payload, EquipmentHex) ?? new Dictionary<string, long>(),
            body?.Launchers.Where(l => body.VehicleAt(l.Id, EquipmentHex)).ToArray() ?? [],
            _agency?.Flights.LastOrDefault(flight => flight.BodyKey == _world.BodyKey),
            _agency?.LunarFlights.LastOrDefault(),
            _moonWindow, _moonApproach, _moonParking, _moonLaunchRegion,
            _world.BodyKey == KnownBodies.Earth
                ? _agency?.Contracts.Where(contract => contract.Status == ContractStatus.Active
                    && contract.DefId == ContractCatalogue.EarthOrbitContractId)
                    .Select(contract => new ShellOverlay.MissionContractOption(contract.Id,
                        ContractCatalogue.EarthOrbitalPathfinder.DisplayName)).ToArray()
                    ?? Array.Empty<ShellOverlay.MissionContractOption>()
                : Array.Empty<ShellOverlay.MissionContractOption>(),
            _agency is null ? DateTimeOffset.UnixEpoch
                : ScenarioCalendar.AtGameHour(_agency.EpochUtc, _campaign.Meta.GameTimeHours),
            LaunchComplex.Inspect(buildings), region is null ? 0 : LocalNetworkCoverage(lat, lon),
            body?.Constellation);
    }

    private bool HasOperationalLaunchPad(ulong? region)
        => region is { } index && _campaign.Buildings(index).Where(LocalBuilding).Any(building =>
            building.DefId is "landing_pad" or "offshore_pad"
            && building.Status == BuildingStatus.Operational && !building.Paused);

    private double LocalNetworkCoverage(double latitude, double longitude)
    {
        if (_agency is null) return 0;
        return Math.Max(GroundStationCoverage(latitude, longitude),
            OrbitGeometry.RelayCoverage(_agency.Satellites, _world.BodyKey,
                _campaign.Meta.GameTimeHours, latitude, longitude));
    }

    private double GroundStationCoverage(double latitude, double longitude)
    {
        var quality = 0.0;
        foreach (var region in _campaign.LoadedRegions)
        foreach (var building in _campaign.Buildings(region))
        {
            if (building.DefId is not ("launch_tracking" or "comms_relay")
                || building.Status != BuildingStatus.Operational || building.Paused)
                continue;
            var (lat, lon) = HexGrid.ToLatLon(building.ParentHex);
            quality = Math.Max(quality, OrbitGeometry.SurfaceLineQuality(latitude, longitude, lat, lon,
                building.DefId == "launch_tracking" ? 0.1 : 0.035, _world.Manifest.Body.RadiusKm));
        }
        return quality;
    }

    private bool ValidateLaunchComplex(ShellOverlay.MissionControlView view, LauncherAsset launcher,
        double diameter)
    {
        var blocker = view.Complex.Blocker(VehicleAssembly.Manifest(launcher), diameter);
        if (blocker is null) return true;
        _shell.PushToast(blocker, error: true);
        return false;
    }

    private void ApplyRocketAutomation()
    {
        foreach (var presetId in ArgumentValues("--rocket-assemble"))
        {
            var preset = _campaign.ResolveEngine(presetId);
            if (preset is null)
            {
                GD.PushWarning($"Unknown engine preset: {presetId}");
                continue;
            }
            if (_campaign.TryAssembleRocket(preset.Id,
                DoubleArgument("--rocket-structure", CampaignState.DefaultRocketStructureKg(preset)),
                DoubleArgument("--rocket-propellant", CampaignState.DefaultRocketPropellantKg(preset)),
                DoubleArgument("--rocket-diameter", CampaignState.DefaultRocketDiameterM(preset)),
                out _, out var message, EquipmentHex))
                _campaignService.SaveSimulation();
            else
                GD.PushWarning(message);
        }

        if (HasArgument("--rocket-launch"))
        {
            var rocket = _campaign.Hangar.FirstOrDefault(item => _agency?.Body(_world.BodyKey).VehicleAt(item.Id, EquipmentHex) != false);
            if (rocket is null || _campaign.Meta.ActiveRegionIndex is not { } region)
                GD.PushWarning("An unflown rocket and active region are required.");
            else if (!_campaign.TryLaunchRocket(region, rocket.Id, out _, out var message))
                GD.PushWarning(message);
            else
                _campaignService.SaveSimulation();
        }
        _shell.OpenRockets();
        var launched = _campaign.Rockets.LastOrDefault(item => item.Flight is not null)?.Flight;
        GD.Print($"rockets: total={_campaign.Rockets.Count} ready={_campaign.Rockets.Count(item => item.Flight is null)} " +
                 $"last-apogee-km={(launched is null ? "none" : launched.ApogeeKm.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))}");
    }

    private void ApplyFactoryAutomation()
    {
        var index = IntArgument("--factory-index", 1) - 1;
        var view = CurrentFactoryView();
        foreach (var presetId in ArgumentValues("--factory-tool"))
        {
            if (_campaign.Meta.ActiveRegionIndex is not { } region
                || index < 0 || index >= view.Factories.Count)
            {
                GD.PushWarning("--factory-tool requires a factory in the open region");
                break;
            }

            if (_campaign.TryInstallEngineTooling(region, view.Factories[index].Id, presetId, out var message))
                _campaignService.SaveSimulation();
            else
                GD.PushWarning(message);
        }
        foreach (var presetId in ArgumentValues("--factory-queue"))
        {
            if (_campaign.Meta.ActiveRegionIndex is not { } region
                || index < 0 || index >= view.Factories.Count)
            {
                GD.PushWarning("--factory-queue requires a factory in the open region");
                break;
            }

            if (_campaign.TryQueueEngine(region, view.Factories[index].Id, presetId, out var message))
                _campaignService.SaveSimulation();
            else
                GD.PushWarning(message);
        }

        AdvanceFromCommandLine(DoubleArgument("--factory-work", 0.0));
        _shell.OpenFactories();
        view = CurrentFactoryView();
        var inventory = string.Join(",", view.Inventory.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => $"{pair.Key}:{pair.Value}"));
        GD.Print($"engine factories: count={view.Factories.Count} queued={view.Factories.Sum(factory => factory.Queue.Count)} " +
                 $"inventory={(inventory.Length == 0 ? "none" : inventory)}");
    }

    private ShellOverlay.RoverFleetView CurrentFleetView()
    {
        if (!_started || _campaign is null)
            return new ShellOverlay.RoverFleetView(
                0UL, false, 0, 0, false, 0, 0, Array.Empty<ShellOverlay.RoverFleetRow>());

        var regionIndex = _areaView.IsLoaded
            ? _areaView.CenterRegion
            : _campaign.Meta.ActiveRegionIndex ?? _world.Regions[0].Index;

        var garageReady = false;
        var garageCapacity = 0;
        var portReady = false;
        var portCapacity = 0;
        foreach (var building in _campaign.Buildings(regionIndex))
        {
            if (building.Paused
                || building.Status is not (BuildingStatus.Operational or BuildingStatus.Idle)
                || !_registry.TryGet(building.DefId, out var def)
                || def is null)
                continue;

            var slots = (int)def.StorageCapacity.GetValueOrDefault("rover_slots", 0.0);
            if (building.DefId == RoverCatalogue.GarageDefId)
            {
                garageReady = true;
                garageCapacity += slots;
            }
            else if (building.DefId == RoverCatalogue.PortDefId)
            {
                portReady = true;
                portCapacity += (int)def.StorageCapacity.GetValueOrDefault("barge_slots", 0.0);
            }
        }

        bool Waterborne(RoverState rover)
            => RoverCatalogue.TryGet(rover.DefId, out var model)
               && model is not null
               && model.TerrainMode == TerrainMode.Waterborne;

        var garageStationed = _campaign.Rovers.Count(
            rover => rover.LocationRegion == regionIndex && !Waterborne(rover));
        var portStationed = _campaign.Rovers.Count(
            rover => rover.LocationRegion == regionIndex && Waterborne(rover));

        var rows = _campaign.Rovers
            .OrderBy(rover => rover.Name, StringComparer.Ordinal)
            .Select(rover =>
            {
                var location = rover.LocationRegion is { } currentRegion
                               && rover.LocationHex is { } currentHex
                    ? $"region {currentRegion} · hex {currentHex}"
                    : "location unknown";
                var cargo = rover.Cargo.Count == 0
                    ? "empty hold"
                    : string.Join(", ", rover.Cargo.Select(pair => $"{pair.Key} {pair.Value:0.#}"));
                var available = rover.Status is RoverStatus.Idle or RoverStatus.Docked
                                && rover.Health > 0.0;
                var right = rover.Status == RoverStatus.Enroute
                            && rover.ArrivalGameHour is { } arrival
                    ? $"ETA {arrival:0.#} h"
                    : rover.Status.ToString();
                var terrain = RoverCatalogue.TryGet(rover.DefId, out var model) && model is not null
                    ? model.TerrainMode.ToString()
                    : TerrainMode.Land.ToString();

                return new ShellOverlay.RoverFleetRow(
                    rover.Id,
                    rover.Name,
                    rover.Status.ToString(),
                    $"{location} · {rover.SpeedKmh:0.#} km/h · {rover.Health:0.#}% · {cargo}",
                    right,
                    terrain,
                    available);
            })
            .ToArray();

        return new ShellOverlay.RoverFleetView(
            regionIndex,
            garageReady,
            garageCapacity,
            garageStationed,
            portReady,
            portCapacity,
            portStationed,
            rows, _campaign.Rivers != null);
    }

    private ShellOverlay.MissionView CurrentMissionsView()
    {
        if (!_started || _campaign is null)
            return new ShellOverlay.MissionView(
                0.0, 0.0,
                Array.Empty<ShellOverlay.MissionOfferRow>(),
                Array.Empty<ShellOverlay.MissionActiveRow>(),
                Array.Empty<ShellOverlay.MissionEventRow>());

        var meta = _campaign.Meta;
        var offers = _campaign.AvailableContracts
            .Select(def => new ShellOverlay.MissionOfferRow(
                def.Id,
                def.DisplayName,
                $"{def.Client} · {ContractGoals(def.Targets)} · {def.DurationHours:0.#} h",
                $"{def.CreditsReward:N0} cr · {def.ScienceReward:0.#} sci",
                true,
                null))
            .ToArray();

        // Completed contracts leave ActiveContracts, but must remain visible until claimed.
        var active = meta.Contracts
            .Where(item => !item.RewardClaimed && item.Status is ContractStatus.Active or ContractStatus.Completed)
            .OrderBy(item => item.DefId == ContractCatalogue.Xlr11OrderId ? 0 : 1)
            .ThenBy(item => item.Status == ContractStatus.Completed ? 0 : 1)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .Select(contract =>
            {
                if (!ContractCatalogue.TryGet(contract.DefId, out var def) || def is null)
                    return new ShellOverlay.MissionActiveRow(
                        contract.Id, contract.DefId, "unknown definition", "?", false, false);

                var fraction = ContractCatalogue.CompletionFraction(contract, def);
                var next = ContractCatalogue.NextCounter(contract, def);
                var presetId = next is null ? null : ContractCatalogue.EnginePresetId(next);
                var deliverable = contract.Status == ContractStatus.Active && next is not null
                    && !ContractCatalogue.IsFlightObjective(next) && (presetId is null
                    ? (_agency?.Body(_world.BodyKey).Local(EquipmentHex).Sum(s => s.Available(next))
                        ?? meta.Stockpile.GetValueOrDefault(next)) > 1e-9
                    : LocalEngines.GetValueOrDefault(presetId) > 0);
                var remaining = next is null ? "complete"
                    : $"{def.Targets[next] - contract.Progress.GetValueOrDefault(next):0.#} {CounterLabel(next)} left";
                return new ShellOverlay.MissionActiveRow(
                    contract.Id,
                    def.DisplayName,
                    $"{fraction:P0} delivered · {remaining} · due h{contract.DeadlineGameHour:0.#}",
                    $"{def.CreditsReward * fraction:N0} cr accrued",
                    deliverable,
                    !contract.RewardClaimed);
            })
            .ToArray();

        var events = meta.PendingEvents
            .Select(pending =>
            {
                if (!EventCatalogue.TryGet(pending.DefId, out var def) || def is null)
                    return new ShellOverlay.MissionEventRow(
                        pending.DefId, "Unknown event", Array.Empty<ShellOverlay.MissionChoiceRow>());

                var region = pending.TargetRegion is { } index
                    ? $" · H3 {new H3Index(index)}"
                    : string.Empty;
                var choices = def.Choices
                    .Select(choice => new ShellOverlay.MissionChoiceRow(
                        choice.Label, choice.Detail, $"{pending.Id}|{choice.Id}"))
                    .ToArray();
                return new ShellOverlay.MissionEventRow(
                    $"{pending.BodyKey} · {def.DisplayName}{region}", def.Description, choices);
            })
            .ToArray();

        return new ShellOverlay.MissionView(
            meta.Credits, meta.SciencePoints, offers, active, events);
    }

    private static string ContractGoals(IReadOnlyDictionary<string, double> targets)
        => string.Join(", ", targets
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => $"{item.Value:0.#} {CounterLabel(item.Key)}"));

    private static string CounterLabel(string counter)
        => ContractCatalogue.EnginePresetId(counter) is { } presetId
            ? $"{EnginePresetCatalogue.Find(presetId)?.Name ?? presetId} engine(s)"
            : counter switch
            {
                ContractCatalogue.TestFlightCounter => "vertical test above 1 km",
                ContractCatalogue.EarthOrbitCounter => "Earth orbital flight",
                "mission:lunar-orbit" => "lunar orbit",
                "mission:lunar-landing" => "lunar landing",
                "mission:earth-relay-launch" => "relay launch",
                _ => counter,
            };

    private ShellOverlay.MaintenanceView CurrentMaintenanceView()
    {
        if (!_started || _campaign is null)
            return new ShellOverlay.MaintenanceView(0.0, Array.Empty<ShellOverlay.MaintenanceRow>());

        var outages = _campaign.LoadedRegions.OrderBy(index => index)
            .SelectMany(index => _campaign.Buildings(index)
                .Where(b => !b.HasDamage && b.Operation == OperationState.OperationalFailure)
                .Select(b => new ShellOverlay.MaintenanceRow(
                    $"{index}|{b.Id}",
                    $"{(_registry.TryGet(b.DefId, out var def) ? def?.DisplayName : b.DefId)} · healthy · idle",
                    $"H3 {index} · {b.StatusReason}", "restore supply", false)));
        var rows = _campaign.DamagedInstallations
            .Select(item =>
            {
                var failure = item.Building.Failure!;
                var known = FailureCatalogue.TryGet(failure.Cause, out var cause) && cause is not null;
                var repairing = failure.RepairStartGameHour is not null;
                var operation = item.Building.Operation switch
                {
                    OperationState.OperationalFailure => item.Building.StatusReason,
                    OperationState.Reduced => $"{item.Building.Capacity:P0} output",
                    _ => item.Building.Operation.ToString(),
                };
                var detail = $"H3 {item.RegionIndex} · {(known ? $"{cause!.Kind} · {cause.DisplayName}" : failure.Cause)}";
                var right = repairing
                    ? "in progress"
                    : known
                        ? RepairCostText(FailureCatalogue.RepairCost(cause!, failure))
                        : "unknown cause";
                var def = _registry.TryGet(item.Building.DefId, out var found) ? found : null;

                return new ShellOverlay.MaintenanceRow(
                    $"{item.RegionIndex}|{item.Building.Id}",
                    $"{def?.DisplayName ?? item.Building.DefId} · {failure.Severity:P0} damage · {operation}",
                    detail,
                    right,
                    !repairing && known);
            })
            .Concat(outages)
            .ToArray();

        return new ShellOverlay.MaintenanceView(_campaign.Meta.Credits, rows);
    }

    private static string RepairCostText(IReadOnlyDictionary<string, double> cost)
        => string.Join(" · ", cost
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => item.Key == "credits"
                ? $"{item.Value:N0} cr"
                : $"{item.Value:0.#} {item.Key}"));

    private void OnShellCommand(ShellCommand command, string? payload)
    {
        switch (command)
        {
            case ShellCommand.QueueMissionPart:
            case ShellCommand.AssembleMissionLauncher:
            case ShellCommand.IntegrateMissionPayload:
            case ShellCommand.LaunchOrbitalMission:
            case ShellCommand.LaunchLunarMission:
            case ShellCommand.FindMoonWindow:
            case ShellCommand.ToggleConstellationProgram:
                HandleMissionCommand(command, payload);
                return;
            case ShellCommand.SetTestResource:
            {
                var resourceParts = payload?.Split('|', 2);
                if (_campaignService.Store is null || resourceParts is not { Length: 2 }
                    || !double.TryParse(resourceParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
                {
                    _shell.PushToast("A writable campaign and valid amount are required.", error: true);
                    return;
                }
                var changed = _campaign.TrySetTestResource(resourceParts[0], amount, out var message);
                var saved = !changed || _campaignService.SaveSimulation();
                if (!saved)
                    message = "Amount changed in memory, but saving failed; check the save status.";
                _shell.PushToast(message, error: !changed || !saved);
                QueueRedraw();
                return;
            }
            case ShellCommand.QualifyEngine:
            {
                if (_agency is null || payload is null
                    || !CurrentFactoryView().Factories.Any(factory => factory.CanQueue))
                {
                    _shell.PushToast("A completed local factory is required.", error: true);
                    return;
                }
                var qualified = QualifyLocalEngine(payload, out var reason);
                if (qualified) _campaignService.SaveSimulation();
                _shell.PushToast(reason, error: !qualified);
                return;
            }
            case ShellCommand.ToggleProductionManager:
            {
                if (_agency is null) return;
                var body = _agency.Body(_world.BodyKey);
                if (body.Manager is not null) body.Manager = null;
                else
                {
                    var fields = payload?.Split('|');
                    if (fields is not { Length: 2 } || !Guid.TryParse(fields[0], out var managerFactoryId)
                        || _campaign.Meta.ActiveRegionIndex is not { } region
                        || !CurrentFactoryView().Factories.Any(factory => factory.Id == managerFactoryId
                            && factory.CanQueue && factory.ToolingPresetId == fields[1]))
                        return;
                    body.Manager = new ProductionManager(region, managerFactoryId, fields[1]);
                    SyncAgencyFromActiveBody(_campaign.Meta);
                    _simulation.RunManager(_world.BodyKey);
                }
                _campaignService.SaveSimulation();
                _shell.QueueRedraw();
                return;
            }
            case ShellCommand.GrantTestLauncher:
            {
                if (_campaignService.Store is null || _agency is null)
                {
                    _shell.PushToast("A writable campaign is required for test launchers.", error: true);
                    return;
                }
                var granted = _agency.TryGrantTestLauncher(_world.BodyKey,
                    payload ?? string.Empty, out var launcher, out var reason, EquipmentHex);
                var saved = !granted || _campaignService.SaveSimulation();
                if (granted && saved && launcher is not null)
                    _shell.OpenMissionFlightForLauncher(launcher.Id);
                if (!saved)
                    reason = "Test launcher was added in memory, but saving failed; check the save status.";
                _shell.PushToast(reason, error: !granted || !saved);
                QueueRedraw();
                return;
            }
            case ShellCommand.AssembleRocket:
            {
                var preset = _campaign.ResolveEngine(payload);
                if (preset is null)
                    return;
                var assembled = _campaign.TryAssembleRocket(preset.Id,
                    CampaignState.DefaultRocketStructureKg(preset),
                    CampaignState.DefaultRocketPropellantKg(preset),
                    CampaignState.DefaultRocketDiameterM(preset), out _, out var message, EquipmentHex);
                if (assembled)
                    _campaignService.SaveSimulation();
                _shell.PushToast(message, error: !assembled);
                return;
            }
            case ShellCommand.DisassembleRocket:
                if (Guid.TryParse(payload, out var disassembledId))
                {
                    var disassembled = _campaign.TryDisassembleRocket(disassembledId, out var message, EquipmentHex);
                    if (disassembled)
                        _campaignService.SaveSimulation();
                    _shell.PushToast(message, error: !disassembled);
                }
                return;
            case ShellCommand.LaunchRocket:
                if (_campaign.Meta.ActiveRegionIndex is { } rocketRegion && Guid.TryParse(payload, out var rocketId))
                {
                    var launched = _campaign.TryLaunchRocket(rocketRegion, rocketId, out _, out var message);
                    if (launched)
                        _campaignService.SaveSimulation();
                    _shell.PushToast(message, error: !launched);
                }
                return;
            case ShellCommand.InstallEngineTooling:
            {
                var toolingParts = payload?.Split('|');
                if (_campaign.Meta.ActiveRegionIndex is not { } region
                    || toolingParts is not { Length: 2 } || !Guid.TryParse(toolingParts[0], out var factory))
                    return;

                var installed = _campaign.TryInstallEngineTooling(region, factory, toolingParts[1], out var message);
                if (installed)
                    _campaignService.SaveSimulation();
                _shell.PushToast(message, error: !installed);
                return;
            }
            case ShellCommand.QueueEngine:
            {
                var orderParts = payload?.Split('|');
                if (_campaign.Meta.ActiveRegionIndex is not { } region
                    || orderParts is not { Length: 2 } || !Guid.TryParse(orderParts[0], out var factory))
                    return;

                var queued = _campaign.TryQueueEngine(region, factory, orderParts[1], out var message);
                if (queued)
                    _campaignService.SaveSimulation();
                _shell.PushToast(message, error: !queued);
                return;
            }

            case ShellCommand.CancelEngineQueue:
                if (_campaign.Meta.ActiveRegionIndex is { } regionIndex && Guid.TryParse(payload, out var factoryId)
                    && _campaign.TryCancelEngineQueue(regionIndex, factoryId))
                {
                    _campaignService.SaveSimulation();
                    _shell.PushToast("Factory orders cancelled.");
                }
                return;

            case ShellCommand.Continue:
            case ShellCommand.PlaySlot:
                if (string.IsNullOrWhiteSpace(payload))
                {
                    _shell.PushToast("no campaign to open");
                    return;
                }

                foreach (var key in _fingerprints.Keys)
                    _settings.SetLastSlot(key, payload);
                ReloadInto(payload);
                return;

            case ShellCommand.NewCampaign:
                if (payload != StartingScenarios.FoundingId)
                {
                    _shell.PushToast("This starting scenario is unavailable.", error: true);
                    return;
                }
                var id = _catalogue.Create(NextCampaignName(), _fingerprints, NewRiverDataset());
                foreach (var key in _fingerprints.Keys)
                    _settings.SetLastSlot(key, id);
                ReloadInto(id);
                return;

            case ShellCommand.DeleteSlot:
                if (string.IsNullOrWhiteSpace(payload))
                    return;

                try
                {
                    _catalogue.Delete(payload);
                    _shell.PushToast("campaign deleted");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    _shell.PushToast($"delete failed: {ex.Message}", error: true);
                }

                foreach (var key in _fingerprints.Keys)
                    if (string.Equals(_settings.LastSlotFor(key), payload, StringComparison.Ordinal))
                        _settings.SetLastSlot(key, null);

                _shell.SetSlots(
                    _catalogue.List(_fingerprints),
                    _settings.LastSlotFor(_world.BodyKey));
                _shell.ShowSlots();
                return;

            case ShellCommand.SaveNow:
                SaveNowAndToast();
                return;

            case ShellCommand.ToggleVisualLod:
                // The row reflects the remembered setting, even when --lod
                // opened the view without changing that setting.
                SetGlobeLodEnabled(!_settings.EnableVisualLod);
                return;

            case ShellCommand.PauseTime:
                ApplyTimeSpeed(0);
                return;

            case ShellCommand.Speed1:
            case ShellCommand.Speed2:
            case ShellCommand.Speed4:
            case ShellCommand.Speed8:
                ApplyTimeSpeed(command switch
                {
                    ShellCommand.Speed2 => 2,
                    ShellCommand.Speed4 => 4,
                    ShellCommand.Speed8 => 8,
                    _ => 1,
                });
                return;

            case ShellCommand.Search:
                GoToRegion(payload);
                return;

            case ShellCommand.OpenCargo:
                if (Guid.TryParse(payload, out var flightId)) OpenCargo(flightId);
                return;

            case ShellCommand.SwitchBody:
                SwitchBody(payload ?? KnownBodies.Earth);
                return;

            case ShellCommand.UnlockTech:
                if (payload is null || _campaign is null)
                    return;

                var purchase = _campaign.TryPurchaseTech(payload);
                if (purchase.Success)
                {
                    _campaignService.SetViewState(CaptureView());
                    _campaignService.SaveSimulation();
                }

                _shell.PushToast(purchase.Message, error: !purchase.Success);
                return;

            case ShellCommand.PurchaseRover:
                _shell.Close();
                PurchaseRover(payload);
                return;

            case ShellCommand.SelectRover:
                if (payload is null)
                    return;

                _shell.Close();
                ShowArea(_areaView.IsLoaded
                    ? _areaView.CenterRegion
                    : _campaign.Meta.ActiveRegionIndex ?? _world.Regions[0].Index);
                _areaView.SelectRover(payload);
                _status = $"destination mode · {payload} · LMB a region to move · Backspace exits area";
                QueueRedraw();
                return;

            case ShellCommand.OpenArea:
                _shell.Close();
                OpenFocusedArea();
                return;

            case ShellCommand.AcceptContract:
                if (payload is null || _campaign is null)
                    return;

                var accepted = _campaign.TryAcceptContract(payload);
                if (accepted.Success)
                    SaveAfterMissionAction();
                _shell.PushToast(accepted.Message, error: !accepted.Success);
                return;

            case ShellCommand.DeliverContract:
                if (payload is null || _campaign is null)
                    return;

                var delivered = _campaign.TryDeliverContract(payload, hex: EquipmentHex);
                if (delivered.Success)
                    SaveAfterMissionAction();
                _shell.PushToast(delivered.Message, error: !delivered.Success);
                return;

            case ShellCommand.ClaimReward:
                if (payload is null || _campaign is null)
                    return;

                var claimed = _campaign.TryClaimReward(payload);
                if (claimed.Success)
                    SaveAfterMissionAction();
                _shell.PushToast(claimed.Message, error: !claimed.Success);
                return;

            case ShellCommand.ResolveEvent:
                var parts = (payload ?? string.Empty).Split('|', 2);
                if (parts.Length != 2 || _campaign is null)
                    return;

                var resolved = _simulation.ResolveEvent(parts[0], parts[1]);
                if (resolved.Success)
                    SaveAfterMissionAction();
                _shell.PushToast(resolved.Message, error: !resolved.Success);
                return;

            case ShellCommand.StartRepair:
                var repairParts = (payload ?? string.Empty).Split('|', 2);
                if (repairParts.Length != 2
                    || !ulong.TryParse(repairParts[0], out var repairRegion)
                    || !Guid.TryParse(repairParts[1], out var repairBuilding)
                    || _campaign is null)
                    return;

                var repair = _campaign.TryStartRepair(repairRegion, repairBuilding);
                if (repair.Success)
                    SaveAfterMissionAction();
                _shell.PushToast(repair.Message, error: !repair.Success);
                return;

            case ShellCommand.OpenSaveFolder:
                OS.ShellOpen(_settings.SaveRoot);
                return;

            case ShellCommand.MainMenu:
                if (_campaignService is not null)
                {
                    _campaignService.SetViewState(CaptureView());
                    _campaignService.SaveSimulation();
                }

                _forceMenu = true;
                _skipCliView = true;
                GetTree().ReloadCurrentScene();
                return;

            case ShellCommand.Quit:
                GetTree().Quit();
                return;
        }
    }

    private void HandleMissionCommand(ShellCommand command, string? payload)
    {
        if (_agency is null) return;
        SyncAgencyFromActiveBody(_campaign.Meta);
        var view = CurrentMissionControlView();
        switch (command)
        {
            case ShellCommand.ToggleConstellationProgram:
            {
                var body = _agency.Body(_world.BodyKey);
                if (body.Constellation is not null) body.Constellation = null;
                else
                {
                    var fields = payload?.Split('|');
                    if (fields is not { Length: 4 }
                        || !double.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var low)
                        || !double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var high)
                        || !double.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var inc)
                        || !double.TryParse(fields[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var separation)
                        || !double.IsFinite(low) || low <= 0 || !double.IsFinite(high) || high < low
                        || !double.IsFinite(inc) || inc is < 0 or > 180
                        || !double.IsFinite(separation) || separation is < 30 or > 180)
                        return;
                    var target = new OrbitTarget(_world.BodyKey, low, high, inc);
                    var count = (int)Math.Floor(360 / separation);
                    body.Constellation = new ConstellationProgram(Guid.NewGuid(), target, count, separation);
                }
                _campaignService.SaveSimulation();
                _shell.QueueRedraw();
                return;
            }
            case ShellCommand.QueueMissionPart:
            {
                var parts = payload?.Split('|', 2);
                if (parts is not { Length: 2 }) return;
                var kind = parts[0] == "tank" ? ProducedPartKind.Tank : ProducedPartKind.Payload;
                var queued = _agency.TryQueuePart(_world.BodyKey, kind, parts[1], 1,
                    view.HasFactory, out var reason, EquipmentHex);
                if (queued)
                {
                    _agency.ApplyToBodyMeta(_world.BodyKey, _campaign.Meta);
                    _campaign.RestoreMeta(_campaign.Meta);
                    _campaignService.SaveSimulation();
                }
                _shell.PushToast(reason, error: !queued);
                return;
            }
            case ShellCommand.AssembleMissionLauncher:
            {
                IReadOnlyList<VehicleStageAssembly> stages;
                if (payload == "template:luna")
                    stages = LunarLauncherTemplates.EarlyLuna;
                else if (payload == "template:freighter")
                    stages = LunarLauncherTemplates.Freighter;
                else if (payload == "template:orbiter")
                    stages = LunarLauncherTemplates.OrbiterLuna;
                else
                {
                    var parts = payload?.Split('|');
                    if (parts is not { Length: 5 }
                        || !int.TryParse(parts[2], out var stageCount)
                        || !int.TryParse(parts[3], out var engines)
                        || !int.TryParse(parts[4], out var tanks)) return;
                    var tank = MissionParts.Tank(parts[1]);
                    var structure = 100 + (tank?.PropellantCapacityKg ?? 0) * tanks * 0.1;
                    stages = Enumerable.Range(0, stageCount)
                        .Select(_ => new VehicleStageAssembly(parts[0], engines,
                            parts[1] == "none" ? null : parts[1], tanks, structure)).ToArray();
                }
                var assembled = _agency.TryAssembleLauncher(_world.BodyKey,
                    $"Launcher {_agency.Body(_world.BodyKey).Launchers.Count + 1}",
                    stages, out _, out var reason, EquipmentHex);
                if (assembled)
                {
                    _agency.ApplyToBodyMeta(_world.BodyKey, _campaign.Meta);
                    _campaign.RestoreMeta(_campaign.Meta);
                    _campaignService.SaveSimulation();
                }
                _shell.PushToast(reason, error: !assembled);
                return;
            }
            case ShellCommand.IntegrateMissionPayload:
            {
                var parts = payload?.Split('|');
                if (parts is not { Length: 4 } || !Guid.TryParse(parts[0], out var launcherId)
                    || !int.TryParse(parts[2], out var count)
                    || !double.TryParse(parts[3], out var phase)) return;
                var integrated = _agency.TryIntegratePayload(_world.BodyKey, launcherId,
                    parts[1], out var reason, count, phase, EquipmentHex);
                if (integrated) _campaignService.SaveSimulation();
                _shell.PushToast(reason, error: !integrated);
                return;
            }
            case ShellCommand.LaunchOrbitalMission:
            {
                var parts = payload?.Split('|');
                if (parts is not { Length: 7 or 8 } || !Guid.TryParse(parts[0], out var launcherId)
                    || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var periapsis)
                    || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var apoapsis)
                    || !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var inclination)
                    || !bool.TryParse(parts[4], out var overridePrediction)) return;
                ulong? targetArea = null;
                if (parts[5] != "none")
                {
                    if (!ulong.TryParse(parts[5], out var region)) return;
                    targetArea = region;
                }
                var contractId = parts[6] == "none" ? null : parts[6];
                var launcher = _agency.Body(_world.BodyKey).Launchers.FirstOrDefault(item => item.Id == launcherId);
                if (launcher is null) return;
                var tank = MissionParts.Tank(launcher.Stages[0].TankPartId);
                var diameter = tank?.DiameterM ??
                    CampaignState.DefaultRocketDiameterM(EnginePresetCatalogue.Find(launcher.Stages[0].EnginePresetId)!);
                var target = new OrbitTarget(_world.BodyKey, periapsis, apoapsis, inclination);
                if (!ValidateLaunchComplex(view, launcher, diameter)) return;
                var launched = _agency.TryLaunchOrbital(_world.BodyKey, launcherId, target,
                    view.LaunchLatitudeDeg, view.LaunchLongitudeDeg, diameter,
                    view.HasPad, overridePrediction, out var flight, out var reason,
                    contractId: contractId, targetAreaRegion: targetArea,
                    joinConstellation: parts.Length == 8 && parts[7] == "constellation", hex: EquipmentHex);
                if (launched && flight is not null)
                {
                    if (contractId is not null)
                    {
                        var credited = _campaign.TryRecordOrbitalFlight(contractId,
                            _world.BodyKey, flight.Result.FinalPeriapsisKm,
                            flight.Result.OrbitAchieved);
                        if (credited.Success) _shell.PushToast(credited.Message);
                    }
                    _clock.Reset(_campaign.Meta.GameTimeHours);
                    _campaignService.SaveSimulation();
                    QueueRedraw();
                    _shell.OpenMissionReplay(flight);
                }
                _shell.PushToast(reason, error: !launched || flight?.Result.OrbitAchieved != true);
                return;
            }
            case ShellCommand.LaunchLunarMission:
            {
                var parts = payload?.Split('|');
                if (parts is not { Length: 3 or 4 or 5 } || !Guid.TryParse(parts[0], out var launcherId)
                    || !Enum.TryParse<LunarMissionGoal>(parts[1], out var goal)
                    || !bool.TryParse(parts[2], out var overridePrediction)
                    || _world.BodyKey != KnownBodies.Earth
                    || _moonWindow is null || _moonApproach is null || _moonParking is null
                    || _moonLaunchRegion != view.LaunchRegion)
                {
                    _shell.PushToast("Refresh the lunar window before launch.", error: true);
                    return;
                }
                var launcher = _agency.Body(KnownBodies.Earth).Launchers
                    .FirstOrDefault(item => item.Id == launcherId);
                if (launcher is null) return;
                LunarLandingSite? landingSite = null;
                LunarOrbitAim? orbitAim = null;
                if (goal == LunarMissionGoal.Orbit && parts.Length == 5)
                {
                    if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var apoapsis)
                        || !double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var inclination))
                        return;
                    if (apoapsis != 0 || inclination != 181)
                        orbitAim = new LunarOrbitAim(apoapsis == 0 ? null : apoapsis,
                            inclination == 181 ? null : inclination);
                }
                if (goal == LunarMissionGoal.Landing)
                {
                    if (parts.Length != 4 || !ulong.TryParse(parts[3], out var hex)
                        || !TryReadLunarLandingSite(hex, out landingSite))
                    {
                        _shell.PushToast("Select a fine hex in the current Moon bake.", error: true);
                        return;
                    }
                }
                var tank = MissionParts.Tank(launcher.Stages[0].TankPartId);
                var diameter = tank?.DiameterM ??
                    CampaignState.DefaultRocketDiameterM(EnginePresetCatalogue.Find(launcher.Stages[0].EnginePresetId)!);
                if (!ValidateLaunchComplex(view, launcher, diameter)) return;
                var manifest = VehicleAssembly.Manifest(launcher);
                var launched = _agency.TryLaunchLunar(launcherId, goal, _moonParking,
                    _moonWindow, _moonApproach, view.LaunchLatitudeDeg,
                    view.LaunchLongitudeDeg, diameter, view.HasPad, overridePrediction,
                    out var lunarFlight, out var reason, launchUtc =>
                        WaitForLunarWindow(launchUtc, view.LaunchRegion, manifest, diameter),
                    landingTarget: landingSite, orbitAim: orbitAim, hex: EquipmentHex);
                if (launched && lunarFlight is not null)
                {
                    _clock.Reset(_campaign.Meta.GameTimeHours);
                    _moonWindow = null;
                    _moonApproach = null;
                    _moonParking = null;
                    _moonLaunchRegion = null;
                    _campaignService.SaveSimulation();
                    QueueRedraw();
                    _shell.OpenLunarReplay(lunarFlight);
                }
                _shell.PushToast(reason, error: !launched
                    || lunarFlight?.Outcome is not (LunarFlightOutcome.Flyby or LunarFlightOutcome.Orbit or LunarFlightOutcome.Landed));
                return;
            }
            case ShellCommand.FindMoonWindow:
            {
                if (_world.BodyKey != KnownBodies.Earth)
                {
                    _shell.PushToast("Lunar transfer starts from Earth.", error: true);
                    return;
                }
                try
                {
                    var parking = MissionProfiles.Target(KnownBodies.Earth, 0,
                        view.LaunchLatitudeDeg);
                    var approachAltitudeKm = 10_000.0;
                    double? plannedFlightHours = null;
                    var elements = payload?.Split('|');
                    if (elements is { Length: 4 or 5 }
                        && double.TryParse(elements[0], NumberStyles.Float,
                            CultureInfo.InvariantCulture, out var perigee)
                        && double.TryParse(elements[1], NumberStyles.Float,
                            CultureInfo.InvariantCulture, out var apogee)
                        && double.TryParse(elements[2], NumberStyles.Float,
                            CultureInfo.InvariantCulture, out var inclination)
                        && double.TryParse(elements[3], NumberStyles.Float,
                            CultureInfo.InvariantCulture, out approachAltitudeKm))
                        parking = new OrbitTarget(KnownBodies.Earth, perigee,
                            apogee, inclination);
                    if (elements is { Length: 5 } && double.TryParse(elements[4], NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var transferHours) && transferHours != 0)
                        plannedFlightHours = transferHours;
                    var latitude = view.LaunchLatitudeDeg;
                    var longitude = view.LaunchLongitudeDeg;
                    var startDate = _agency.CurrentDateUtc;
                    if (payload is not null)
                    {
                        if (_moonCalculation is { IsCompleted: false })
                        {
                            _shell.PushToast("Lunar computer is still working.");
                            return;
                        }
                        _moonCalculationParking = parking;
                        _moonCalculationLaunchRegion = view.LaunchRegion;
                        _moonCalculationAgencyId = _agency.GenerationId;
                        _moonCalculation = Task.Run(() =>
                        {
                            var window = MoonWindowFinder.Recommend(parking,
                                latitude, longitude, startDate, plannedFlightHours: plannedFlightHours);
                            return (window, TranslunarTrajectory.Solve(window, parking,
                                latitude, longitude, approachAltitudeKm));
                        });
                        _shell.PushToast("Computing lunar window and trajectory...");
                        return;
                    }
                    _moonWindow = MoonWindowFinder.Recommend(parking,
                        latitude, longitude, startDate);
                    _moonApproach = TranslunarTrajectory.Solve(_moonWindow, parking,
                        latitude, longitude, approachAltitudeKm);
                    _moonParking = parking;
                    _moonLaunchRegion = view.LaunchRegion;
                    _shell.PushToast($"Window: {_moonWindow.LaunchUtc:dd MMM yyyy HH:mm} UTC; "
                        + $"approach {_moonApproach.ApproachMissKm:N0} km from target");
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    _moonWindow = null;
                    _moonApproach = null;
                    _moonParking = null;
                    _moonLaunchRegion = null;
                    _shell.PushToast(ex.Message, error: true);
                }
                return;
            }
        }
    }

    private bool TryReadLunarLandingSite(ulong hex, out LunarLandingSite? site)
    {
        site = null;
        var cell = new H3Index(hex);
        if (!_fingerprints.TryGetValue(KnownBodies.Moon, out var fingerprint)
            || !cell.IsValidCell || cell.Resolution != fingerprint.FineResolution)
            return false;
        try
        {
            using var moon = OpenBody(KnownBodies.Moon);
            if (BakeFingerprint.From(moon.Manifest) != fingerprint
                || !moon.TryGetRegion((ulong)HexGrid.Region(cell, moon.RegionResolution), out var tile))
                return false;
            var ordinal = tile.Cells.ToList().IndexOf(cell);
            if (ordinal < 0) return false;
            site = new LunarLandingSite(hex, tile.ElevationM(ordinal));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            GD.PushWarning($"Moon landing site could not be read: {ex.Message}");
            return false;
        }
    }

    private bool QualifyLocalEngine(string preset, out string reason)
    {
        var agency = _agency!;
        SyncAgencyFromActiveBody(_campaign.Meta);
        if (!agency.TryQualifyEngine(_world.BodyKey, preset, out reason, EquipmentHex)) return false;
        agency.ApplyToBodyMeta(_world.BodyKey, _campaign.Meta);
        return true;
    }

    private void PrepareLunarSmokeWindow(double altitude, double coastHours, bool futureDeparture)
    {
        SyncAgencyFromActiveBody(_campaign.Meta);
        var view = CurrentMissionControlView();
        _moonParking = MissionProfiles.Target(KnownBodies.Earth, 0, view.LaunchLatitudeDeg);
        _moonWindow = MoonWindowFinder.Evaluate(_moonParking,
            view.LaunchLatitudeDeg, view.LaunchLongitudeDeg,
            futureDeparture ? view.CurrentUtc.AddHours(1) : view.CurrentUtc, coastHours);
        _moonApproach = TranslunarTrajectory.Solve(_moonWindow, _moonParking,
            view.LaunchLatitudeDeg, view.LaunchLongitudeDeg, altitude);
        _moonLaunchRegion = view.LaunchRegion;
    }

    private string? WaitForLunarWindow(DateTimeOffset launchUtc, ulong? region,
        VehicleManifest vehicle, double diameter)
    {
        var launchHour = (launchUtc - _agency!.EpochUtc).TotalHours;
        if (_campaign.Meta.GameTimeHours + 1e-8 >= launchHour)
            return null;
        if (_campaign.Meta.PendingEvents.Count > 0)
            return "Resolve the pending campaign event before waiting for launch.";

        var damaged = _campaign.DamagedInstallations.Select(item => item.Building.Id).ToHashSet();
        while (_campaign.Meta.GameTimeHours + 1e-8 < launchHour)
        {
            _simulation.Advance(Math.Min(CampaignState.MaxTickHours, launchHour - _campaign.Meta.GameTimeHours));
            SyncAgencyFromActiveBody(_campaign.Meta);
            if (_campaign.Meta.PendingEvents.Count > 0)
                return InterruptLunarWait("Launch wait stopped for a campaign decision.");
            if (_campaign.DamagedInstallations.Any(item => !damaged.Contains(item.Building.Id))
                || region is not { } index
                || LaunchComplex.Inspect(_campaign.Buildings(index).Where(LocalBuilding)).Blocker(vehicle, diameter) is not null)
                return InterruptLunarWait("Launch wait stopped for an installation failure or pad outage.");
        }
        return null;
    }

    private string InterruptLunarWait(string reason)
    {
        _clock.Reset(_campaign.Meta.GameTimeHours);
        ApplyTimeSpeed(0);
        RefreshMarkers();
        return reason;
    }

    private void SaveAfterMissionAction()
    {
        _campaignService.SetViewState(CaptureView());
        _campaignService.SaveSimulation();
    }

    private void ReloadInto(string slotId)
    {
        _pendingSlot = slotId;
        _skipCliView = true;
        GetTree().ReloadCurrentScene();
    }

    /// <summary>
    /// Saves the current campaign and reloads into a compatible slot for another
    /// body. A missing or incompatible slot is replaced by a fresh one; existing
    /// saves are never opened against the wrong fingerprint.
    /// </summary>
    private void SwitchBody(string bodyKey)
    {
        var target = KnownBodies.TryNormalize(bodyKey);
        if (target is null)
        {
            _shell.PushToast($"unknown body '{bodyKey}'", error: true);
            return;
        }

        if (string.Equals(target, _world.BodyKey, StringComparison.OrdinalIgnoreCase))
        {
            _shell.Close();
            return;
        }

        if (_campaignService is not null)
        {
            _campaignService.SetViewState(CaptureView());
            if (!NoSave && !_campaignService.SaveSimulation())
            {
                _shell.PushToast("Body switch cancelled because the campaign could not be saved.", error: true);
                return;
            }
        }

        try
        {
            using var targetWorld = OpenBody(target);
            var fingerprint = BakeFingerprint.From(targetWorld.Manifest);
            if (_agency is null || !_agency.Fingerprints.TryGetValue(target, out var saved)
                || fingerprint != saved)
                throw new InvalidDataException("The target body bake is not part of this agency campaign.");
            var slotId = _campaignService?.SlotId
                ?? throw new InvalidDataException("No agency slot is active.");
            _settings.SetLastSlot(target, slotId);
            _pendingBody = target;
            _pendingSlot = slotId;
            if (NoSave)
            {
                SyncAgencyFromActiveBody(_campaign.Meta);
                _unsavedAgency = _agency;
                _unsavedStates = _states;
            }
            _bodySwitch = true;
            _skipCliView = true;
            _forceMenu = false;
            GetTree().ReloadCurrentScene();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidDataException or ArgumentException)
        {
            _shell.PushToast($"could not switch to {KnownBodies.DisplayName(target)}: {ex.Message}", error: true);
        }
    }

    private string NextCampaignName()
        => $"Agency Campaign {_catalogue.List(_fingerprints).Count + 1}";

    private void ApplyCommandLine()
    {
        if (HasArgument("--yaw") || HasArgument("--pitch") || HasArgument("--zoom"))
        {
            _globe.SetView(
                FloatArgument("--yaw", _globe.YawDegrees),
                FloatArgument("--pitch", _globe.PitchDegrees),
                FloatArgument("--zoom", _globe.Zoom));
        }

        var view = ArgumentValue("--view");
        if (string.Equals(view, "site", StringComparison.OrdinalIgnoreCase))
        {
            var hex = IntArgument("--hex", 0);
            ShowRegion(CurrentRegionIndex());
            ShowSite(hex);
        }
        else if (string.Equals(view, "region", StringComparison.OrdinalIgnoreCase))
        {
            ShowRegion(CurrentRegionIndex());
        }
        else if (string.Equals(view, "area", StringComparison.OrdinalIgnoreCase))
        {
            if (_areaView.IsLoaded)
                ShowArea(_areaView.CenterRegion);
        }
        else if (string.Equals(view, "globe", StringComparison.OrdinalIgnoreCase))
        {
            ShowGlobe();
        }
        else if (HasArgument("--iso")
                 || string.Equals(view, "management", StringComparison.OrdinalIgnoreCase))
        {
            // The CLI view overrides the slot's restored mode, including site.
            ShowRegion(CurrentRegionIndex());
            ShowManagement();
        }

        var route = ArgumentValue("--route");
        if (route is not null)
        {
            var parts = route.Split(',');
            if (parts.Length == 2
                && int.TryParse(parts[0], out var from)
                && int.TryParse(parts[1], out var to))
            {
                if (_regionView.ShowRoute(from, to))
                    GD.Print($"route: {from} -> {to} · {_routeLegs} legs · {_routeKm:F3} km · {_routeHours:F4} h");
                else
                    GD.Print($"route: {from} -> {to} unreachable");
            }
        }

        // Automation hook for logistics: --dispatch=<rover-id>,<region>,<hex>.
        var dispatch = ArgumentValue("--dispatch");
        if (dispatch is not null)
        {
            var parts = dispatch.Split(',');
            if (parts.Length == 3
                && ulong.TryParse(parts[1], out var regionIndex)
                && ulong.TryParse(parts[2], out var hex))
            {
                DispatchRover(parts[0], regionIndex, hex);
            }
            else
            {
                GD.PushWarning($"Invalid --dispatch='{dispatch}' (expected rover-id,region,hex)");
            }
        }

        // Automation hooks for the mapped mouse actions. They call the same
        // handlers as the view signals, so CI can cover navigation without a
        // synthetic pointer.
        var drill = ArgumentValue("--drill");
        if (drill is not null && ulong.TryParse(drill, out var drillRegion))
            OnAreaRegionOpened(drillRegion);

        var recentre = ArgumentValue("--recenter");
        if (recentre is not null && ulong.TryParse(recentre, out var recentreRegion))
            OnAreaRegionRecentred(recentreRegion);

        var siteClick = ArgumentValue("--click-hex");
        if (siteClick is not null && int.TryParse(siteClick, out var clickedHex))
        {
            if (_regionView.CanEnterSite(clickedHex))
                OnRegionSiteOpened(clickedHex, _regionView.BiomeIdAt(clickedHex));
            else
                OnRegionSiteEntryRejected($"hex {clickedHex} · not buildable");
        }

        // Automation hook for the UI-driven move flow: open the mover picker.
        if (HasArgument("--move-screen"))
        {
            _shell.OpenMove();
            GD.Print("move screen: choose unit, then click a destination region");
        }

        var overlay = ArgumentValue("--overlay");
        if (overlay is not null)
            SetOverlay(ParseOverlay(overlay));

        // Automation path for the terrain overlay; Tab cycles all five overlays.
        if (HasArgument("--slope") && _mode == Mode.Area)
        {
            _areaView.ToggleSlope();
            _status = AreaStatusText();
        }

        var projection = ArgumentValue("--projection");
        if (projection is not null && _mode == Mode.Area)
        {
            var isometric = string.Equals(projection, "iso", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(projection, "isometric", StringComparison.OrdinalIgnoreCase);
            _areaView.SetProjection(isometric ? AreaProjectionMode.Isometric : AreaProjectionMode.Flat);
            _status = AreaStatusText();
        }

        if (HasArgument("--relief") && _mode == Mode.Area)
            _areaView.SetRelief(FloatArgument("--relief", _areaView.ReliefScale));

        var rot = ArgumentValue("--rot");
        if (rot is not null && int.TryParse(rot, out var rotDegrees))
            SetIsometricRotation((int)Math.Round(rotDegrees / 60.0));

        var active = ArgumentValue("--active");
        if (active is not null)
        {
            if (_mode != Mode.Site)
                GD.PushWarning("--active requires --view=site (region and colony views are inspectors)");
            else if (!_siteView.SetActiveBuilding(active))
                GD.PushWarning($"Unknown building id: {active}");
        }

        var places = ArgumentValues("--place").ToArray();
        if (_mode == Mode.Site)
        {
            // Site view uses axial coordinates: --place=q,r[,building-id[,layout]]. Repeating the flag
            // places several installations in the same site in order.
            foreach (var place in places)
            {
                var parts = place.Split(',');
                var size = ModelSize.Medium;
                if (parts.Length is 2 or 3 or 4
                    && (parts.Length != 4 || Enum.TryParse(parts[3], true, out size) && Enum.IsDefined(size))
                    && int.TryParse(parts[0], out var q)
                    && int.TryParse(parts[1], out var r))
                {
                    if (parts.Length == 2 || _siteView.SetActiveBuilding(parts[2], size))
                        _siteView.PlaceAt(q, r);
                    else
                        GD.PushWarning($"Unknown building id: {parts[2]}");
                }
                else
                {
                    GD.PushWarning($"Invalid site placement '--place={place}' (expected q,r[,building-id[,layout]])");
                }
            }
        }
        else if (places.Length > 0)
        {
            GD.PushWarning("--place requires --view=site (use --place=q,r)");
        }

        // Automation hook: advance all developed regions immediately, e.g.
        // --advance=24 to prove a 24 h construction finishes before a screenshot.
        AdvanceFromCommandLine(DoubleArgument("--advance", 0.0));
    }

    private void AdvanceFromCommandLine(double advance)
    {
        if (double.IsFinite(advance) && advance > 0.0)
        {
            var report = _simulation.Advance(advance);
            _clock.Reset(_campaign.Meta.GameTimeHours);
            _campaignService.SaveSimulation();
            _regionView.QueueRedraw();
            _areaView.Refresh();
            _managementView.QueueRedraw();
            _siteView.QueueRedraw();
            GD.Print($"time: advanced {report.Hours:F2} h · {report.Steps} step(s) · " +
                     $"{report.Completed} completed · {report.Idled} idled · " +
                     $"{report.Arrived} rover(s) arrived");
            QueueRedraw();
        }
    }

    private void ApplyTimeSpeed(int speed)
    {
        _clock.SetSpeed(speed);
        AfterTimeChanged();
    }

    private void AfterTimeChanged()
    {
        _shell.SetTimeSpeed(_clock.Speed);
        _autosaveElapsed = 0.0;

        // Pausing is a natural save point; it captures progress and treasury
        // without waiting for the periodic autosave.
        if (_started && _clock.IsPaused)
            _campaignService.SaveSimulation();

        GD.Print($"time: {_clock.Label} · day {GameDay:0} {GameClockText}" +
                 $" · {_campaign.Meta.Credits:N0} cr");
        QueueRedraw();
    }

    private void SaveNowAndToast()
    {
        if (_campaignService is null)
            return;

        _campaignService.SetViewState(CaptureView());
        var saved = _campaignService.SaveSimulation() && _campaignService.SaveNow();
        _shell.PushToast(saved ? "campaign saved" : "save failed", error: !saved);
    }

    private SlotViewState CaptureView() => new()
    {
        // Globe LOD is a setting, never a campaign view mode. The globe camera
        // below is authoritative even while the LOD window is on screen.
        Mode = ViewModeName(_mode),
        SelectedHexOrdinal = _mode == Mode.Site ? _siteParentOrdinal : null,
        GlobeYawDegrees = _globe.YawDegrees,
        GlobePitchDegrees = _globe.PitchDegrees,
        GlobeZoom = _globe.Zoom,
        ColonyRotationSteps = _yawSteps,
        Overlay = _mode switch
        {
            Mode.Management => OverlayName(_managementView.Overlay),
            Mode.Globe => OverlayName(_globe.UsesImagery ? RegionViewMode.Imagery : RegionViewMode.Biome),
            _ => OverlayName(_regionView.ViewMode),
        },
    };

    private void RefreshMarkers()
    {
        if (_campaign is null)
            return;

        _globe.SetMarkers(
            _campaign.Meta.VisitedRegions,
            _campaignService.BuiltRegions,
            _campaign.Meta.ActiveRegionIndex,
            _campaign.LoadedRegions.Where(region => _campaign.Buildings(region).Any(building =>
                building.DefId is "landing_pad" or "offshore_pad")));
    }

    private static string ViewModeName(Mode mode) => mode switch
    {
        Mode.Management => "management",
        Mode.Region => "region",
        Mode.Site => "site",
        Mode.Area => "area",
        _ => "globe",
    };

    private static string OverlayName(RegionViewMode mode) => mode switch
    {
        RegionViewMode.Terrain => "terrain",
        RegionViewMode.SiteScore => "siteScore",
        RegionViewMode.Buildings => "buildings",
        RegionViewMode.Hydrology => "hydrology",
        RegionViewMode.Imagery => "color",
        _ => "biome",
    };

    private void GoToRegion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        if (!ulong.TryParse(text, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            if (_world.BodyKey != KnownBodies.Earth)
                _shell.PushToast("not a decimal H3 index", error: true);
            else if (SettlementDirectory.ForResolution(_world.FineResolution).Find(text) is not { } city)
                _shell.PushToast("No match. Try a city name, e.g. Gdansk, POL, or a decimal H3 index.", error: true);
            else if (_campaign.SettlementSite(city) is not { } site)
                _shell.PushToast($"No land site near {city.Name} in this bake.", error: true);
            else
            {
                var location = _world.Geography.Resolve(new H3Index(site));
                ShowRegion(location.Region);
                ShowSite(location.Ordinal);
                _shell.PushToast($"{city.Name}, {city.Country}   ·   F4 for terminal access");
            }
            return;
        }

        var cell = new H3Index(value);
        if (!cell.IsValidCell)
        {
            _shell.PushToast("not a valid H3 cell", error: true);
            return;
        }

        if (cell.Resolution == _world.FineResolution)
            cell = HexGrid.Region(cell, _world.RegionResolution);

        if (cell.Resolution != _world.RegionResolution
            || !_world.TryGetRegionEntry((ulong)cell, out _))
        {
            _shell.PushToast("index is not a region in this bake", error: true);
            return;
        }

        ShowGlobe();
        _globe.FocusRegion((ulong)cell);
        _shell.PushToast($"region {(ulong)cell}");
    }

    public override void _Process(double delta)
    {
        if (!_started)
            return;

        if (_moonCalculation is { IsCompleted: true } completedMoonCalculation)
        {
            _moonCalculation = null;
            if (_world.BodyKey == KnownBodies.Earth
                && _agency?.GenerationId == _moonCalculationAgencyId)
            {
                try
                {
                    var (window, approach) = completedMoonCalculation.GetAwaiter().GetResult();
                    _moonWindow = window;
                    _moonApproach = approach;
                    _moonParking = _moonCalculationParking;
                    _moonLaunchRegion = _moonCalculationLaunchRegion;
                    _shell.PushToast($"Window: {window.LaunchUtc:dd MMM yyyy HH:mm} UTC; "
                        + $"closest approach {approach.CaptureOrbitAltitudeKm:N0} km high");
                }
                catch (Exception ex)
                {
                    _moonWindow = null;
                    _moonApproach = null;
                    _moonParking = null;
                    _moonLaunchRegion = null;
                    _shell.PushToast(ex.GetBaseException().Message, error: true);
                }
            }
        }

        UpdateGlobeLod((float)delta);

        if (_frameBudgetEnabled)
        {
            QueueActiveViewRedraw();

            // Warm up shaders/caches, then judge a fixed number of frames so the
            // gate is repeatable rather than dependent on how long a run lasts.
            if (++_frameBudgetCounter <= BenchmarkWarmupFrames)
                return;

            _frameSamples.Add(delta * 1000.0);
            if (_frameSamples.Count < _frameBudgetFrames)
                return;

            ReportFrameBudget();
            return;
        }

        if (!_shell.IsOpen && !_clock.IsPaused)
        {
            var steps = _clock.Advance(delta);
            if (steps > 0)
            {
                _simulation.Advance(steps * SimulationClock.FixedStepHours);

                if (_mode == Mode.Region)
                    _regionView.QueueRedraw();
                else if (_mode == Mode.Area)
                {
                    RefreshAdministration();
                    _areaView.Refresh();
                }
                else if (_mode == Mode.Management)
                    _managementView.QueueRedraw();
                else if (_mode == Mode.Site)
                    _siteView.QueueRedraw();

                QueueRedraw();
            }

            _autosaveElapsed += delta;
            if (_autosaveElapsed >= AutosaveSeconds)
            {
                _autosaveElapsed = 0.0;
                _campaignService.SaveSimulation();
            }
        }

        if (_benchRedraw)
            QueueActiveViewRedraw();

        if (!_reportFps)
            return;

        _frameSeconds += delta;
        if (++_frameCounter < 60)
            return;

        var draw = _mode switch
        {
            Mode.Region => $" · draw avg {_regionView.AverageDrawMs:F2} ms · last {_regionView.LastDrawMs:F2} ms",
            Mode.Management =>
                $" · draw avg {_managementView.AverageDrawMs:F2} ms · last {_managementView.LastDrawMs:F2} ms",
            Mode.Site =>
                $" · draw avg {_siteView.AverageDrawMs:F2} ms · last {_siteView.LastDrawMs:F2} ms",
            _ => string.Empty,
        };

        GD.Print($"fps: {Engine.GetFramesPerSecond():F1} · frame {_frameSeconds / _frameCounter * 1000.0:F2} ms{draw}");
        _frameCounter = 0;
        _frameSeconds = 0;
        _regionView.ResetDrawStats();
        _managementView.ResetDrawStats();
        _siteView.ResetDrawStats();
    }

    private void QueueActiveViewRedraw()
    {
        switch (_mode)
        {
            case Mode.Region:
                _regionView.QueueRedraw();
                break;
            case Mode.Management:
                _managementView.QueueRedraw();
                break;
            case Mode.Site:
                _siteView.QueueRedraw();
                break;
            case Mode.Area:
                _areaView.Refresh();
                break;
            case Mode.Globe when _globeLodActive:
                _lodProbe?.QueueRedraw();
                break;
            default:
                _globe.QueueRedraw();
                break;
        }
    }

    private void ReportFrameBudget()
    {
        _frameBudgetEnabled = false;

        var sorted = _frameSamples.OrderBy(sample => sample).ToArray();
        var average = _frameSamples.Average();
        var percentileIndex = Math.Clamp(
            (int)Math.Ceiling(sorted.Length * 0.95) - 1, 0, sorted.Length - 1);
        var p95 = sorted[percentileIndex];
        var passed = p95 <= _frameBudgetMs;

        GD.Print($"frame budget: {KnownBodies.DisplayName(_world.BodyKey)} " +
                 $"{(_globeLodActive ? "Lod" : _mode.ToString())} · " +
                 $"{sorted.Length} frames + {BenchmarkWarmupFrames} warmup · " +
                 $"avg {average:F2} ms · p95 {p95:F2} ms · " +
                 $"limit {_frameBudgetMs:F2} ms · {(passed ? "PASS" : "FAIL")}");
        GetTree().Quit(passed ? 0 : 1);
    }

    public override void _Draw()
    {
        if (!_started)
            return;

        DrawPanel();
        DrawStatus();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!_started)
            return;

        if (@event is not InputEventKey { Pressed: true, Echo: false } key)
            return;

        if (!key.CtrlPressed && !key.AltPressed && !key.ShiftPressed
            && ShellOverlay.TimeCommandFor(key.Keycode) is var timeCommand && timeCommand != ShellCommand.None)
        {
            OnShellCommand(timeCommand, null);
            GetViewport().SetInputAsHandled();
            return;
        }

        switch (key.Keycode)
        {
            case Key.F4 when !_shell.IsOpen:
                OpenSupply();
                break;

            case Key.F12:
                SaveScreenshot(DefaultScreenshotPath());
                break;

            case Key.F5:
                SaveNowAndToast();
                break;

            case Key.Space when !_shell.IsOpen:
                _clock.TogglePause();
                AfterTimeChanged();
                break;

            case Key.Slash when _mode == Mode.Globe:
                _shell.OpenSearch();
                break;

            case Key.Home when _mode == Mode.Globe && _campaign?.Meta.ActiveRegionIndex is { } home:
                ExitLodForView();
                _globe.FocusRegion(home);
                RefreshMarkers();
                break;

            case Key.Enter when _mode == Mode.Globe && !_shell.IsOpen:
            case Key.KpEnter when _mode == Mode.Globe && !_shell.IsOpen:
                OpenFocusedArea();
                break;

            case Key.Enter when _mode is Mode.Region or Mode.Management:
            case Key.KpEnter when _mode is Mode.Region or Mode.Management:
                ShowSite(_selectedHex >= 0 ? _selectedHex : 0);
                break;

            case Key.Enter when _mode == Mode.Area:
            case Key.KpEnter when _mode == Mode.Area:
                ShowRegion(CurrentRegionIndex());
                break;

            case Key.Tab when _mode == Mode.Globe && _imagery is not null:
                _globe.SetImageryOverlay(!_globe.UsesImagery);
                if (_globeLodActive) _lodProbe!.SyncOverlay();
                _activeOverlay = _globe.UsesImagery ? RegionViewMode.Imagery : RegionViewMode.Biome;
                _status = _globe.UsesImagery
                    ? $"surface imagery · {_imagery.SourceName} · Tab for biome"
                    : "biome map · Tab for surface imagery";
                QueueRedraw();
                break;

            case Key.Tab when _mode == Mode.Area:
                _areaView.CycleOverlay();
                _activeOverlay = _areaView.Overlay;
                _status = AreaStatusText();
                QueueRedraw();
                break;

            case Key.Tab when _mode == Mode.Region:
                _regionView.CycleViewMode();
                break;

            case Key.Tab when _mode == Mode.Management:
                _managementView.CycleOverlay();
                break;

            case Key.Tab when _mode == Mode.Site:
                _siteView.ToggleFootprintOverlay();
                _status = _siteView.ShowsFootprints ? "site · building footprints · Tab for surface" : SiteStatus;
                QueueRedraw();
                break;

            case Key.Q when _mode is Mode.Management or Mode.Area:
                SetIsometricRotation(_yawSteps - 1, updateAreaStatus: _mode == Mode.Area);
                break;

            case Key.E when _mode is Mode.Management or Mode.Area:
                SetIsometricRotation(_yawSteps + 1, updateAreaStatus: _mode == Mode.Area);
                break;

            case Key.Bracketleft when _mode == Mode.Area && _areaView.UsesIsometric:
                _areaView.SetRelief(_areaView.ReliefScale / 1.15f);
                _status = $"area relief {_areaView.ReliefScale:F2} · [ ] adjust · Q/E rotate";
                QueueRedraw();
                break;

            case Key.Bracketright when _mode == Mode.Area && _areaView.UsesIsometric:
                _areaView.SetRelief(_areaView.ReliefScale * 1.15f);
                _status = $"area relief {_areaView.ReliefScale:F2} · [ ] adjust · Q/E rotate";
                QueueRedraw();
                break;

            case Key.M:
                _shell.ToggleSystemMap();
                break;

            case Key.O when !_shell.IsOpen:
                _shell.OpenOrbitalMap();
                break;

            case Key.T when !_shell.IsOpen:
                _shell.OpenTechTree();
                break;

            case Key.C when !_shell.IsOpen && _mode != Mode.Site:
                _shell.OpenMissions();
                break;

            case Key.X when !_shell.IsOpen:
                _shell.OpenMaintenance();
                break;

            case Key.I when !_shell.IsOpen:
                _shell.OpenTestResources();
                break;

            case Key.G when _mode == Mode.Region:
                ShowManagement();
                break;

            case Key.G when _mode == Mode.Area:
                _areaView.ToggleProjection();
                _status = AreaStatusText();
                QueueRedraw();
                break;

            case Key.H when !_shell.IsOpen:
                _shell.OpenHardware();
                break;

            case Key.D or Key.L when _mode == Mode.Area && !_shell.IsOpen:
                SelectAdministration(key.Keycode == Key.L);
                break;

            case Key.A when !_shell.IsOpen:
                OpenFocusedArea();
                break;

            case Key.Comma or Key.Period when _mode == Mode.Area && !_shell.IsOpen:
                var rings = Math.Clamp(_areaRings + (key.Keycode == Key.Comma ? -1 : 1), 1, 3);
                if (rings != _areaRings || _administrativeArea != null)
                {
                    _areaRings = rings;
                    ShowArea(_areaView.CenterRegion);
                }
                break;

            case Key.R when !_shell.IsOpen:
                _shell.OpenFleet();
                break;

            case Key.V when !_shell.IsOpen:
                _shell.OpenMove();
                break;

            case Key.Comma when _mode == Mode.Site:
                _siteView.CycleActiveBuilding(-1);
                break;

            case Key.Period when _mode == Mode.Site:
                _siteView.CycleActiveBuilding(1);
                break;

            case Key.P when _mode == Mode.Site && !_shell.IsOpen && key.CtrlPressed == key.ShiftPressed
                && !key.AltPressed && !key.MetaPressed:
            case Key.F10 or Key.F6 or Key.F7 or Key.F8 or Key.F9 or Key.U or Key.J or Key.K or Key.B or Key.N or Key.L when _mode == Mode.Site && !_shell.IsOpen:
                _siteView.ManageHabitat(key.Keycode, key.ShiftPressed);
                break;

            case Key.Delete when _mode == Mode.Site:
                _siteView.RemoveSelected();
                break;

            case Key.Backspace when _mode == Mode.Site:
                if (_returnMode == Mode.Management)
                    ShowManagement();
                else
                    ShowRegion(_regionView.RegionIndex);
                break;

            case Key.Backspace when _mode == Mode.Management:
                ShowRegion(_regionView.RegionIndex);
                break;

            case Key.Backspace when _mode == Mode.Region:
                if (_returnAreaRegion is { } area) ShowArea(area, CurrentAdministrativeArea());
                else ShowGlobe();
                break;

            case Key.Backspace when _mode == Mode.Area:
                _areaView.ClearSelection();
                ShowGlobe();
                break;

            case Key.Escape:
                _shell.OpenPause();
                break;
        }
    }

    private void ShowRegion(ulong regionIndex)
    {
        if (!_world.TryGetRegionEntry(regionIndex, out _))
        {
            GD.PushWarning($"Region {regionIndex} is not in the {KnownBodies.DisplayName(_world.BodyKey)} bake.");
            return;
        }

        if (_mode is Mode.Globe or Mode.Area)
            _returnAreaRegion = _mode == Mode.Area ? _areaView.CenterRegion : null;
        ExitLodForView();

        // Stored buildings must be installed before the view reads the region.
        _campaignService.EnsureRegionLoaded(regionIndex);

        _regionView.Load(_world, regionIndex);
        _regionView.SetViewMode(_activeOverlay);
        _regionView.Visible = true;
        _areaView.Visible = false;
        _managementView.Visible = false;
        _siteView.Visible = false;
        _globe.Visible = false;
        _mode = Mode.Region;
        _status = RegionStatus;
        _selectedHex = -1;
        _selectedBiome = string.Empty;
        _campaignService.SetActiveRegion(regionIndex);
        RefreshMarkers();
        QueueRedraw();
    }

    // Exercise the same handlers as a pointer click and explicit keyboard entry.
    private bool SmokeNavigation()
    {
        var target = UlongArgument("--region");
        if (!_world.TryGetRegionEntry(target, out _) || _areaRings != 2)
            return false;
        var lod = _globeLodActive;
        if (!lod)
        {
            ShowGlobe();
            _globe.FocusRegion(target);
        }
        _globe.SelectRegion(null);
        var before = _campaign.Meta.ActiveRegionIndex;
        var center = GetViewportRect().Size * 0.5f;
        Node2D map = lod ? _lodProbe! : _globe;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        foreach (var pressed in new[] { true, false })
        {
            using var click = new InputEventMouseButton
                { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = center };
            map._UnhandledInput(click);
        }
        using var motion = new InputEventMouseMotion { Position = center + new Vector2(150, 0) };
        map._UnhandledInput(motion);
        if (_mode != Mode.Globe || _globe.SelectedRegion != target ||
            _campaign.Meta.ActiveRegionIndex != before || (lod && _lodProbe!.SelectedRegion != target))
            return false;
        var focusMs = timer.Elapsed.TotalMilliseconds;
        if (_imagery?.LodTexture is not null)
        {
            var original = _globe.UsesImagery;
            using var tab = new InputEventKey { Keycode = Key.Tab, Pressed = true };
            foreach (var expected in new[] { !original, original })
            {
                _UnhandledInput(tab);
                if (_globe.UsesImagery != expected || _globe.SelectedRegion != target ||
                    (lod && (_lodProbe!.UsesImagery != expected || _lodProbe.SelectedRegion != target)) ||
                    _campaign.Meta.ActiveRegionIndex != before)
                    return false;
            }
            GD.Print($"navigation smoke: {(lod ? "LOD" : "globe")} imagery toggle and selection · PASS");
        }
        timer.Restart();
        using var enter = new InputEventKey { Keycode = Key.Enter, Pressed = true };
        _UnhandledInput(enter);
        if (_mode != Mode.Area || _areaView.CenterRegion != target || _globeLodActive)
            return false;
        var openMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        foreach (var (key, rings) in new[] { (Key.Comma, 1), (Key.Period, 2), (Key.Period, 3) })
        {
            using var resize = new InputEventKey { Keycode = key, Pressed = true };
            _UnhandledInput(resize);
            if (!_areaView.RegionIndices.SequenceEqual(_world.Geography.Window(target, rings)))
                return false;
        }
        _areaView.SetProjection(AreaProjectionMode.Isometric);
        GD.Print($"navigation smoke: {(lod ? "LOD" : "globe")} · focus {focusMs:F2} ms · " +
                 $"open {openMs:F2} ms · resize 1/2/3 {timer.ElapsedMilliseconds} ms · " +
                 $"{_areaView.RegionCount} regions · PASS");
        return true;
    }

    // Build real overlapping SOM claims in an unsaved campaign. The final frames
    // use the ordinary area controls, district snapshot and renderer.
    private bool SmokeDistrict(int rings)
    {
        if (rings is < 2 or > 6 || _mode != Mode.Area) return false;
        var center = _areaView.CenterRegion;
        var target = _world.Geography.Window(center, rings);
        var hosts = _world.Geography.Window(center, rings - 1);
        var inner = _world.Geography.Window(center, 1).ToHashSet();
        // An optional narrow chain gives an irregular district with one failed
        // relay, one isolated office and one temporary delegate.
        var outage = HasArgument("--district-outage");
        if (outage)
        {
            if (rings != 5) return false;
            var chain = new ulong[rings];
            chain[^1] = hosts[^1];
            for (var i = rings - 2; i >= 0; i--)
            {
                var disk = _world.Geography.Window(center, i).ToHashSet();
                chain[i] = _world.Geography.Window(chain[i + 1], 1).First(disk.Contains);
            }
            hosts = chain;
            target = _world.Geography.Window(center, 2)
                .Concat(chain.Skip(2).SelectMany(r => _world.Geography.Window(r, 1))).Distinct().ToArray();
        }
        Guid? headquarters = null;
        foreach (var region in hosts)
        {
            if (region != center && inner.Contains(region)) continue;
            if (_campaign.BuildingCount(region) != 0) return false;
            var tile = _world.GetRegion(region);
            var host = new BuildingInstance
            {
                DefId = region == center ? CampaignState.LargeHabitat : CampaignState.SmallHabitat,
                ParentHex = tile.Cells[0], LocalCenter = LocalGrid.Center,
                LocalFootprint = Array.Empty<LocalCell>(), Progress = 1, Status = BuildingStatus.Operational
            };
            _campaign.InstallRegion(new RegionLoadResult(region, new[] { host }, Array.Empty<string>()), tile);
            if (!_campaign.TryUpgradeHabitat(region, host.Id, headquarters).Success
                || !_campaign.TryHireAdministrator(region, host.Id).Success) return false;
            headquarters ??= host.Id;
        }

        void Press(Key key)
        {
            using var input = new InputEventKey { Keycode = key, Pressed = true };
            _UnhandledInput(input);
        }

        Press(Key.D);
        if (_administrativeArea?.Focus.Id != headquarters) return false;
        if (rings > 2)
        {
            Press(Key.L);
            if (_administrativeArea?.Focus.IsHeadquarters != false) return false;
            Press(Key.D);
        }
        var loads = _areaView.GeometryLoads;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        if (!_campaign.TrySetPaused(_world.GetRegion(center), 0, LocalGrid.Center, true, out _)) return false;
        RefreshAdministration();
        if (_administrativeArea?.Focus.Status != AdministrationStatus.Suspended
            || _administrativeArea.Offices.Any(o => !o.IsHeadquarters && o.Status != AdministrationStatus.Degraded))
            return false;
        if (!_campaign.TrySetPaused(_world.GetRegion(center), 0, LocalGrid.Center, false, out _)) return false;
        RefreshAdministration();
        if (_areaView.GeometryLoads != loads || _administrativeArea.Focus.Status != AdministrationStatus.Operational
            || _areaView.RegionCount != target.Count || !target.ToHashSet().SetEquals(_areaView.RegionIndices))
            return false;
        if (outage)
        {
            var last = _administrativeArea.Offices.Single(o => o.Home == hosts[^1]);
            if (!_campaign.TrySetPaused(_world.GetRegion(hosts[2]), 0, LocalGrid.Center, true, out _)
                || !_campaign.SetTemporaryDelegate(last.Headquarters, last.Id, true).Success) return false;
            RefreshAdministration();
            if (_areaView.GeometryLoads != loads || !_administrativeArea.Offices.Any(o => o.Delegated)
                || !_administrativeArea.Offices.Any(o => o.Status == AdministrationStatus.Degraded && !o.Delegated))
                return false;
        }
        GD.Print($"district smoke: {target.Count} regions · {_administrativeArea.Offices.Count} offices · " +
            $"pause/resume {timer.Elapsed.TotalMilliseconds:F2} ms · no geometry reload · PASS");
        return true;
    }

    private void OpenFocusedArea()
    {
        var region = _mode == Mode.Globe
            ? _globe.SelectedRegion ?? (_globeLodActive ? LodFocusRegionIndex() : GlobeFocusRegionIndex())
            : _areaView.IsLoaded ? _areaView.CenterRegion : CurrentRegionIndex();
        ShowArea(region);
    }

    private AdministrativeArea? CurrentAdministrativeArea() =>
        _administrativeArea == null ? null : _campaign.AreaForOffice(_administrativeArea.Focus.Id);

    private void SelectAdministration(bool local)
    {
        var region = _areaView.HoveredRegion ?? _areaView.CenterRegion;
        var offices = _campaign.AreaOffices();
        var district = _administrativeArea?.Focus.Headquarters
            ?? offices.FirstOrDefault(o => o.Home == region)?.Headquarters
            ?? offices.FirstOrDefault(o => o.Claims.Contains(region))?.Headquarters;
        if (district == null)
        {
            _shell.PushToast("Hover over a SOM office or an assigned region.");
            return;
        }

        var target = district.Value;
        if (!local && _administrativeArea?.Focus.IsHeadquarters == true)
        {
            var choices = offices.Where(o => o.Home == region || o.Claims.Contains(region))
                .Select(o => o.Headquarters).Distinct().ToArray();
            if (choices.Length != 0)
                target = choices[(Array.IndexOf(choices, target) + 1) % choices.Length];
        }
        if (local)
        {
            var locals = offices.Where(o => o.Headquarters == district && !o.IsHeadquarters).ToArray();
            if (locals.Length == 0)
            {
                _shell.PushToast("This SOM has no local offices.");
                return;
            }
            var current = Array.FindIndex(locals, o => o.Id == _administrativeArea?.Focus.Id);
            var hovered = locals.FirstOrDefault(o => o.Home == region)
                ?? locals.FirstOrDefault(o => o.Claims.Contains(region));
            target = current >= 0 ? locals[(current + 1) % locals.Length].Id : (hovered ?? locals[0]).Id;
        }
        var map = _campaign.AreaForOffice(target);
        if (map != null) ShowArea(map.Focus.Home, map);
    }

    private void RefreshAdministration()
    {
        if (_administrativeArea == null) return;
        var map = CurrentAdministrativeArea();
        if (map == null || !_areaView.RegionIndices.SequenceEqual(map.Regions))
        {
            ShowArea(_areaView.CenterRegion, map);
            return;
        }
        _administrativeArea = map;
        _areaView.SetAdministration(map, PanelLeft + PanelWidth);
    }

    private void ShowArea(ulong regionIndex, AdministrativeArea? map = null)
    {
        regionIndex = map?.Focus.Home ?? regionIndex;
        if (!_world.TryGetRegionEntry(regionIndex, out _))
        {
            GD.PushWarning($"Region {regionIndex} is not in the {KnownBodies.DisplayName(_world.BodyKey)} bake.");
            return;
        }

        ExitLodForView();

        _administrativeArea = map;
        _areaView.SetAdministration(map, PanelLeft + PanelWidth);
        var window = map?.Regions ?? _world.Geography.Window(regionIndex, _areaRings);
        foreach (var index in window)
            _campaignService.EnsureRegionLoaded(index);

        if (!_areaView.IsLoaded || !_areaView.RegionIndices.SequenceEqual(window))
        {
            var relief = _areaView.ReliefScale;
            var mover = _areaView.SelectedRoverId;
            _areaView.Load(_world, _campaign, window);
            _areaView.SetRelief(relief);
            if (mover != null) _areaView.SelectRover(mover);
        }
        else
            _areaView.Refresh();

        _areaView.Visible = true;
        _regionView.Visible = false;
        _managementView.Visible = false;
        _siteView.Visible = false;
        _globe.Visible = false;
        _mode = Mode.Area;
        _status = AreaStatusText();
        _campaignService.SetActiveRegion(regionIndex);
        RefreshMarkers();
        QueueRedraw();
    }

    private void ShowManagement()
    {
        if (!_regionView.IsLoaded)
            return;

        ExitLodForView();

        _mode = Mode.Management;
        _managementView.Load(_world, _regionView.RegionIndex);
        _managementView.SetRotation(_yawSteps);
        _managementView.SetOverlay(_activeOverlay);
        _managementView.Visible = true;
        _regionView.Visible = false;
        _areaView.Visible = false;
        _siteView.Visible = false;
        _globe.Visible = false;
        _status = ManagementStatus;
        _selectedHex = -1;
        _selectedBiome = string.Empty;
        RefreshMarkers();
        GD.Print($"colony view: region {_regionView.RegionIndex} · overlay {_managementView.Overlay}");
        QueueRedraw();
    }

    private void ShowSite(int hexOrdinal)
    {
        ExitLodForView();

        if (!_regionView.IsLoaded)
        {
            GD.PushWarning("Open a region before opening a site.");
            return;
        }

        var tile = _regionView.Tile;
        if ((uint)hexOrdinal >= (uint)tile.HexCount)
        {
            GD.PushWarning($"Hex ordinal {hexOrdinal} is outside this region (0..{tile.HexCount - 1}).");
            return;
        }

        _campaignService.EnsureRegionLoaded(tile.Entry.Index);
        _returnMode = _mode == Mode.Management ? Mode.Management : Mode.Region;
        _siteParentOrdinal = hexOrdinal;

        _siteView.Load(_world, tile, hexOrdinal, _campaign, _registry);
        _siteView.Visible = true;
        _regionView.Visible = false;
        _areaView.Visible = false;
        _managementView.Visible = false;
        _globe.Visible = false;
        _mode = Mode.Site;
        _status = SiteStatus;
        _selectedHex = -1;
        RefreshMarkers();
        QueueRedraw();
    }

    private void ShowGlobe()
    {
        ExitLodForView();

        _regionView.Visible = false;
        _areaView.Visible = false;
        _managementView.Visible = false;
        _siteView.Visible = false;
        _globe.Visible = true;
        _globe.SetImageryOverlay(_activeOverlay == RegionViewMode.Imagery);
        _mode = Mode.Globe;
        _status = GlobeStatus;
        _campaignService.SetActiveRegion(null);
        RefreshMarkers();
        QueueRedraw();
    }

    private void EnsureLodProbe()
    {
        if (_lodProbe is not null)
            return;

        _lodProbe = new LodProbe
        {
            Rivers = _campaign.Rivers,
            Coast = _coast,
            SurfaceMap = _imagery?.LodTexture,
            Visible = false,
            ProcessMode = ProcessModeEnum.Disabled,
        };
        _worldLayer.AddChild(_lodProbe);
        _lodProbe.RegionHovered += OnRegionHovered;
        _lodProbe.RegionSelected += OnRegionSelected;
    }

    private float LodStartZoom()
    {
        if (ArgumentValue("--lod-zoom") is not null)
            return FloatArgument("--lod-zoom", 1f);

        // Automation keeps the deterministic zoom-1 start; normal play carries
        // the globe camera's current zoom into the LOD view.
        return _globeLodForced ? 1f : _globe.Zoom;
    }

    private ulong ForcedLodRegionIndex()
    {
        var cliRegion = UlongArgument("--region");
        if (cliRegion != 0 && _world.TryGetRegionEntry(cliRegion, out _))
            return cliRegion;
        return GlobeFocusRegionIndex();
    }

    private ulong GlobeFocusRegionIndex()
    {
        var unit = _globe.CameraFocusUnit;
        var latitude = (float)Math.Asin(Math.Clamp(unit.Y, -1f, 1f));
        var longitude = (float)Math.Atan2(unit.Z, unit.X);
        var index = (ulong)H3Index.FromLatLng(new LatLng(latitude, longitude), _world.RegionResolution);
        return _world.TryGetRegionEntry(index, out _) ? index : CurrentRegionIndex();
    }

    private ulong LodFocusRegionIndex()
    {
        if (_lodProbe is null)
            return CurrentRegionIndex();

        var unit = _lodProbe.FocusUnit;
        var latitude = (float)Math.Asin(Math.Clamp(unit.Y, -1f, 1f));
        var longitude = (float)Math.Atan2(unit.Z, unit.X);
        return (ulong)H3Index.FromLatLng(new LatLng(latitude, longitude), _world.RegionResolution);
    }

    private void ApplyStartupLod()
    {
        _globeLodForced = HasArgument("--lod");
        if (!_settings.EnableVisualLod && !_globeLodForced)
            return;

        // Automation may start in Area because --region was supplied. LOD now
        // belongs to the globe, so bring that view back before taking over.
        if (_globeLodForced && _mode != Mode.Globe)
            ShowGlobe();

        SetGlobeLodEnabled(true, persist: false);
    }

    private void SetGlobeLodEnabled(bool enabled, bool persist = true)
    {
        if (persist)
        {
            _settings.EnableVisualLod = enabled;
            _settings.Save();
        }
        _shell.SetVisualLod(_settings.EnableVisualLod);

        // Prepare the optional map when the setting is enabled, before zooming.
        if (enabled) _ = _imagery?.LodTexture;
        if (!_started || _mode != Mode.Globe)
            return;

        if (enabled)
        {
            if (_globe.Zoom >= GlobeLodEntryZoom || _globeLodForced)
                EnterGlobeLod(instant: _globeLodForced);
        }
        else if (_globeLodActive)
        {
            ExitGlobeLod();
        }
    }

    private void UpdateGlobeLod(float delta)
    {
        if (!_started || _mode != Mode.Globe)
            return;

        UpdateGlobeLodFade(delta);

        if (!_globeLodActive)
        {
            if ((_settings.EnableVisualLod || _globeLodForced)
                && _globe.Zoom >= GlobeLodEntryZoom)
            {
                EnterGlobeLod(instant: _globeLodForced);
            }
            return;
        }

        if (!_globeLodForced && _lodProbe is not null
            && _lodProbe.Zoom < GlobeLodExitZoom)
        {
            ExitGlobeLod();
        }
    }

    private void EnterGlobeLod(bool instant)
    {
        if (_globeLodActive)
            return;

        EnsureLodProbe();
        _globeLodActive = true;
        _globe.Visible = true;
        _globe.SetProcessUnhandledInput(false);

        _lodProbe!.Modulate = new Color(1f, 1f, 1f, instant ? 1f : 0f);
        _lodProbe.SetActive(true);
        _lodProbe.SelectedRegion = _globe.SelectedRegion;
        _lodProbe.Initialize(
            _world,
            _globe,
            _globeLodForced ? null : _globe.CameraFocusUnit,
            _globeLodForced ? ForcedLodRegionIndex() : GlobeFocusRegionIndex(),
            LodStartZoom(),
            FloatArgument("--lod-sweep", 0f),
            FloatArgument("--lod-fade", -1f),
            FloatArgument("--lod-stress", 0f),
            FloatArgument("--lod-pan-x", 0f),
            FloatArgument("--lod-pan-y", 0f));

        _globeLodFade = instant ? 1f : 0f;
        if (instant)
            _globe.Visible = false;

        _status = LodStatus;
        QueueRedraw();
    }

    private void ExitGlobeLod(bool instant = false)
    {
        if (!_globeLodActive)
            return;

        if (_lodProbe is not null)
        {
            var unit = _lodProbe.FocusUnit;
            var yaw = Mathf.Atan2(-unit.X, unit.Z);
            var pitch = Mathf.Clamp(
                Mathf.Asin(Math.Clamp(unit.Y, -1f, 1f)),
                -_globe.MaxPitchRadians,
                _globe.MaxPitchRadians);
            _globe.SetView(
                Mathf.RadToDeg(yaw),
                Mathf.RadToDeg(pitch),
                _lodProbe.Zoom);
        }

        _globeLodActive = false;
        _globe.Visible = true;
        _globe.SetProcessUnhandledInput(true);
        // The probe keeps drawing during the return fade but must not share
        // input with the globe that is taking over.
        _lodProbe?.SetProcessUnhandledInput(false);

        if (instant || _lodProbe is null)
        {
            _globeLodFade = 0f;
            _lodProbe?.SetActive(false);
        }

        _status = GlobeStatus;
        _shell.SetVisualLod(_settings.EnableVisualLod);
        QueueRedraw();
    }

    private void UpdateGlobeLodFade(float delta)
    {
        if (_lodProbe is null)
            return;

        var target = _globeLodActive ? 1f : 0f;
        if (Mathf.IsEqualApprox(_globeLodFade, target))
            return;

        var direction = target > _globeLodFade ? 1f : -1f;
        _globeLodFade = Mathf.Clamp(
            _globeLodFade + direction * ((float)delta / GlobeLodFadeSeconds), 0f, 1f);
        _lodProbe.Modulate = new Color(1f, 1f, 1f, _globeLodFade);

        if (_globeLodActive)
        {
            if (_globeLodFade >= 1f)
                _globe.Visible = false;
        }
        else if (_globeLodFade <= 0f)
        {
            _lodProbe.SetActive(false);
        }

        QueueRedraw();
    }

    private void ExitLodForView()
    {
        if (_globeLodActive)
            ExitGlobeLod(instant: true);
    }

    public override void _ExitTree()
    {
        if (_campaignService?.Simulation is not null)
        {
            _campaignService.SetViewState(CaptureView());
            _campaignService.SaveSimulation();
            _campaignService.Flush();
        }

        foreach (var world in _backgroundWorlds) world.Dispose();
        _settings?.Save();
    }

    private void OnRegionHovered(ulong regionIndex, string biomeId, int hexCount)
    {
        _hoverRegion = regionIndex;
        _hoverBiome = biomeId;
        _hoverHexes = hexCount;

        var idleStatus = _globeLodActive ? LodStatus : GlobeStatus;
        _status = regionIndex == 0 || string.IsNullOrEmpty(biomeId)
            ? idleStatus
            : $"{DisplayName(biomeId)} · {hexCount} hexes · click to lock focus · Enter/A opens area";

        QueueRedraw();
    }

    private void OnRegionSelected(ulong regionIndex, string biomeId, int hexCount)
    {
        _globe.SelectRegion(regionIndex);
        if (_globeLodActive && _lodProbe is not null)
            _lodProbe.SelectedRegion = regionIndex;
        _status = $"Focus locked · {DisplayName(biomeId)} · {hexCount} hexes · Enter/A opens area";
        GD.Print($"globe focus locked: {regionIndex}");
        QueueRedraw();
    }

    private void OnAreaRegionOpened(ulong regionIndex)
    {
        GD.Print($"area region left-click: {regionIndex} → region view");
        ShowRegion(regionIndex);
    }

    private void OnAreaRegionRecentred(ulong regionIndex)
    {
        GD.Print($"area region right-click: {regionIndex} → recentre window");
        ShowArea(regionIndex);
    }

    private void OnRegionSiteOpened(int ordinal, string biomeId)
    {
        GD.Print($"region hex left-click: {ordinal} ({biomeId}) → site");
        ShowSite(ordinal);
    }

    private void OnRegionSiteEntryRejected(string reason)
    {
        _status = reason;
        _shell.PushToast(reason, error: true);
        QueueRedraw();
    }

    private void OnAreaHovered(string detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            _status = AreaStatusText();
            QueueRedraw();
            return;
        }

        _status = detail;
        QueueRedraw();
    }

    private void OnAreaDispatchRequested(string roverId, ulong regionIndex, ulong hex)
    {
        DispatchRover(roverId, regionIndex, hex);
    }

    private void DispatchRover(string roverId, ulong regionIndex, ulong hex)
    {
        if (!_started || _campaign is null)
            return;

        var result = _campaign.DispatchRover(roverId, regionIndex, hex, _areaView.TargetPart);
        if (result.Success)
        {
            _campaignService.SetViewState(CaptureView());
            _campaignService.SaveSimulation();
            _areaView.Refresh();
        }

        _shell.PushToast(result.Message, error: !result.Success);
    }

    private void PurchaseRover(string? roverDefId = null)
    {
        if (!_started || _campaign is null)
            return;

        var regionIndex = _areaView.IsLoaded
            ? _areaView.CenterRegion
            : _campaign.Meta.ActiveRegionIndex ?? _world.Regions[0].Index;
        var result = _campaign.TryPurchaseRover(regionIndex, out _, roverDefId: roverDefId);
        if (result.Success)
        {
            _campaignService.SetViewState(CaptureView());
            _campaignService.SaveSimulation();
            _areaView.Refresh();
        }

        _shell.PushToast(result.Message, error: !result.Success);
    }

    private void OnMapBuild(bool ok, string message)
    {
        if (ok) RefreshMarkers();
        OnPlacementFeedback(ok, message);
    }

    private void OnHexHovered(int ordinal, string biomeId, int elevationM, int craterKind)
    {
        if (ordinal < 0)
        {
            _status = _mode == Mode.Management ? ManagementStatus : RegionStatus;
            QueueRedraw();
            return;
        }

        if (_mode is Mode.Region or Mode.Management && _regionView.Tile is { } tile
            && _campaign.TryGetAt(tile, ordinal, LocalGrid.Center, out var building) && building != null)
        {
            var hex = (ulong)building.ParentHex;
            var links = _campaign.Connections.Where(c => c.A == hex || c.B == hex).ToArray();
            _status = $"{_registry[building.DefId].DisplayName} · {building.Status} · {building.Progress:P0} · "
                + $"links {links.Count(c => c.Active)}/{links.Length} active · {building.StatusReason}";
            QueueRedraw();
            return;
        }
        var water = WaterSuffix(biomeId);
        _status = $"hex {ordinal} · {DisplayName(biomeId)}{water} · {elevationM:N0} m · {CraterName((CraterKind)craterKind)}";
        QueueRedraw();
    }

    private void OnHexSelected(int ordinal, string biomeId, int elevationM, int craterKind)
    {
        _selectedHex = ordinal;
        _selectedBiome = biomeId;
        _selectedElevation = elevationM;
        _selectedCrater = (CraterKind)craterKind;
        QueueRedraw();
    }

    private void OnSiteHexHovered(int q, int r)
    {
        _status = q == -1 && r == -1
            ? SiteStatus
            : $"site cell ({q},{r}) · click to place · Del remove · , / . cycle";
        QueueRedraw();
    }

    private void OnSiteHexSelected(int q, int r)
    {
        _status = $"site cell ({q},{r})";
        QueueRedraw();
    }

    private void OnRouteComputed(int legs, double distanceKm, double hours)
    {
        _routeLegs = legs;
        _routeKm = distanceKm;
        _routeHours = hours;
        QueueRedraw();
    }

    private void OnRouteCleared()
    {
        _routeLegs = 0;
        _routeKm = 0;
        _routeHours = 0;
        QueueRedraw();
    }

    private void OnViewModeChanged(int mode)
    {
        var overlay = (RegionViewMode)mode;
        _activeOverlay = overlay;

        _status = _mode == Mode.Management
            ? overlay switch
            {
                RegionViewMode.Terrain => "colony · terrain relief · Q/E rotate · [ ] exaggeration · Tab cycle",
                RegionViewMode.SiteScore => "colony · site-score relief · Q/E rotate · Tab cycle",
                RegionViewMode.Buildings => "colony · sites overlay · Q/E rotate · Enter opens site",
                RegionViewMode.Imagery => $"colony · {_imagery?.SourceName ?? "surface imagery"} · Q/E rotate · [ ] relief",
                _ => ManagementStatus,
            }
            : overlay switch
            {
                RegionViewMode.Terrain => "terrain overlay · Tab to cycle",
                RegionViewMode.SiteScore => "site-score heatmap (7-hex footprint) · Tab to cycle",
                RegionViewMode.Buildings => "sites overlay · Enter opens selected site · Tab to cycle",
                RegionViewMode.Imagery => $"surface imagery · {_imagery?.SourceName ?? "unavailable"} · Tab to cycle",
                _ => RegionStatus,
            };

        QueueRedraw();
    }

    private void OnActiveBuildingChanged(string defId)
    {
        if (_mode != Mode.Site)
            return;

        var def = _siteView.ActiveBuilding;
        _status = def is not null
            ? $"active: {def.DisplayName} · click cell · , / . cycle · Del remove"
            : $"active: {defId}";

        QueueRedraw();
    }

    private void OnBuildingsChanged(int count)
    {
        RefreshMarkers();
        QueueRedraw();
    }

    private void SetOverlay(RegionViewMode mode)
    {
        // If the optional sidecar is absent, an imagery request is an explicit
        // request for the analytical biome view rather than a blank overlay.
        if (mode == RegionViewMode.Hydrology && _campaign.Rivers == null) mode = RegionViewMode.Biome;
        if (mode == RegionViewMode.Imagery && _imagery is null)
            mode = RegionViewMode.Biome;

        _activeOverlay = mode;

        if (_mode == Mode.Globe)
        {
            _globe.SetImageryOverlay(mode == RegionViewMode.Imagery);
            if (_globeLodActive) _lodProbe!.SyncOverlay();
        }
        else if (_mode == Mode.Management)
        {
            _managementView.SetOverlay(mode);
        }
        else if (_mode == Mode.Area)
        {
            _areaView.SetOverlay(mode);
            _status = AreaStatusText();
        }
        else
        {
            _regionView.SetViewMode(mode);
        }
    }

    /// <summary>
    /// Applies one persistent yaw to the isometric area and colony views. Flat
    /// views keep the value for their next isometric transition but do not draw it.
    /// </summary>
    private void SetIsometricRotation(int steps, bool updateAreaStatus = false)
    {
        _yawSteps = ((steps % 6) + 6) % 6;
        _managementView.SetRotation(_yawSteps);
        _areaView.SetRotation(_yawSteps);

        _status = updateAreaStatus
            ? $"area camera {_yawSteps * 60}° · Q/E rotate · [ ] relief · Backspace back"
            : $"camera {_yawSteps * 60}° · Q/E rotate · [ ] relief · Backspace back";
        QueueRedraw();
    }

    private void OnPlacementFeedback(bool success, string message)
    {
        _status = message;
        GD.Print($"placement: {(success ? "ok" : "failed")} · {message}");
        QueueRedraw();
    }

    private void DrawPanel()
    {
        switch (_mode)
        {
            case Mode.Globe when _globeLodActive:
                DrawLodPanel();
                break;

            case Mode.Globe:
                DrawGlobePanel();
                break;

            case Mode.Management:
                DrawManagementPanel();
                break;

            case Mode.Site:
                DrawSitePanel();
                break;

            case Mode.Area:
                DrawAreaPanel();
                break;

            default:
                DrawRegionPanel();
                break;
        }
    }

    private void DrawLodPanel()
    {
        var panel = new Rect2(PanelLeft, PanelTop, PanelWidth, 138f);

        DrawRect(panel, PanelColor);
        DrawRect(new Rect2(panel.Position, new Vector2(3, panel.Size.Y)), new Color(0.55f, 0.68f, 0.85f, 0.9f));

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 30),
            $"{KnownBodies.DisplayName(_world.BodyKey).ToUpperInvariant()} · VISUAL LOD",
            HorizontalAlignment.Left, -1, 17, AccentText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 54),
            $"focus {new H3Index(LodFocusRegionIndex())} · Res {_lodProbe?.CurrentResolution ?? _world.RegionResolution} · zoom {_lodProbe?.Zoom ?? 1f:F1}",
            HorizontalAlignment.Left, -1, 12, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 78),
            _lodProbe?.UsesImagery == true
                ? (_world.BodyKey == KnownBodies.Earth ? "True Color · NASA Blue Marble" : "Surface imagery") + " · Tab"
                : _imagery?.LodTexture is not null ? "Biomes · Tab for surface imagery" : "Biomes",
            HorizontalAlignment.Left, -1, 12, AccentText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 100),
            _globe.SelectedRegion is ulong locked ? $"Locked {new H3Index(locked)} · Enter/A" : "Click to lock · Enter/A opens area",
            HorizontalAlignment.Left, -1, 12, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 124),
            "Zoom out or Settings to return · F12 screenshot", HorizontalAlignment.Left, -1, 11, MutedText);
    }

    private void DrawGlobePanel()
    {
        var biomes = _world.Biomes.All;
        var useImagery = _globe.UsesImagery && _imagery is not null;
        var legendRows = useImagery ? 3 : biomes.Count;
        var height = 56f + legendRows * LegendRowHeight;
        var panel = new Rect2(PanelLeft, PanelTop, PanelWidth, height);

        DrawRect(panel, PanelColor);
        DrawRect(new Rect2(panel.Position, new Vector2(3, panel.Size.Y)), new Color(0.55f, 0.68f, 0.85f, 0.9f));

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 30), $"{KnownBodies.DisplayName(_world.BodyKey).ToUpperInvariant()} · REGIONS",
            HorizontalAlignment.Left, -1, 17, AccentText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 48),
            $"{_world.Regions.Count:N0} regions · res {_world.RegionResolution} · {_world.Biomes.Count} biomes",
            HorizontalAlignment.Left, -1, 12, MutedText);

        if (useImagery)
        {
            DrawImageryLegend(PanelTop + 66);
        }
        else
        {
            for (var i = 0; i < biomes.Count; i++)
            {
                var biome = biomes[i];
                var y = PanelTop + 66 + i * LegendRowHeight;
                var color = BiomePalette.For(biome.Id);

                DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), color);
                DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), new Color(0, 0, 0, 0.35f), filled: false, width: 1f);
                DrawString(_font, new Vector2(PanelLeft + 38, y + 11), biome.DisplayName,
                    HorizontalAlignment.Left, -1, 13, AccentText);
            }
        }

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + height + 18),
            "F12 screenshot · F5 save · / search · Esc pause", HorizontalAlignment.Left, -1, 11, MutedText);
    }

    private void DrawRiverKey(float y)
    {
        if (_campaign.Rivers is not {} rivers) return;
        for (int level = 1; level <= 5; level++, y += LegendRowHeight)
        {
            DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), CoastWindow.ChannelColor(level));
            string access = level == 1 ? "ford 50%" : level == 2 ? "ford 25%" : "bridge";
            DrawString(_font, new Vector2(PanelLeft + 38, y + 11),
                $"{level} · {rivers.Width(level)} m × {rivers.Depth(level)} m · {access}" +
                (rivers.Navigable(level) ? " · barge" : ""), HorizontalAlignment.Left, -1, 12, AccentText);
        }
    }

    private void DrawRegionPanel()
    {
        var mode = _regionView.ViewMode;
        var biomes = _regionView.BiomesPresent;
        var legendRows = mode switch
        {
            RegionViewMode.Biome => Math.Max(1, biomes.Count),
            RegionViewMode.Buildings => 3,
            RegionViewMode.Hydrology => 5,
            RegionViewMode.Imagery => 3,
            _ => 1,
        };

        var height = 202f + legendRows * LegendRowHeight + 18f;
        var panel = new Rect2(PanelLeft, PanelTop, PanelWidth, height);

        DrawRect(panel, PanelColor);
        DrawRect(new Rect2(panel.Position, new Vector2(3, panel.Size.Y)), new Color(0.55f, 0.68f, 0.85f, 0.9f));

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 30), $"{KnownBodies.DisplayName(_world.BodyKey).ToUpperInvariant()} · REGION",
            HorizontalAlignment.Left, -1, 17, AccentText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 48),
            $"{DisplayName(_regionView.RegionBiomeId)} · {_regionView.HexCount} hexes · res {_world.FineResolution}",
            HorizontalAlignment.Left, -1, 12, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 70),
            $"H3 {new H3Index(_regionView.RegionIndex)}", HorizontalAlignment.Left, -1, 11, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 92),
            $"overlay: {ModeName(mode)} · Tab", HorizontalAlignment.Left, -1, 12,
            new Color(0.55f, 0.85f, 1f));

        if (_selectedHex >= 0)
        {
            var buildable = _world.Biomes.TryGetById(_selectedBiome, out var selectedBiome) && selectedBiome.Buildable;
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 116),
                $"hex {_selectedHex} · {DisplayName(_selectedBiome)} · {(buildable ? "buildable" : "no build")}",
                HorizontalAlignment.Left, -1, 13, AccentText);

            var score = _regionView.SiteScoreAt(_selectedHex);
            var scoreText = score is null ? "score —" : $"score {score.Value:P0}";
            var detail = _regionView.ViewMode == RegionViewMode.SiteScore
                && _regionView.SunlightAt(_selectedHex) is double sunlight
                ? $"annual usable sun {sunlight:P1}"
                : $"{_selectedElevation:N0} m · {ShortCrater(_selectedCrater)}";
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 134),
                $"{detail} · {scoreText}",
                HorizontalAlignment.Left, -1, 12, MutedText);
        }
        else
        {
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 116),
                "B build · click a hex to inspect it", HorizontalAlignment.Left, -1, 12, MutedText);
        }

        if (_routeLegs > 0)
        {
            var kmh = _routeKm / _routeHours;
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 158),
                $"route {_routeLegs} legs · {_routeKm:N1} km · {_routeHours:N2} h · {kmh:N1} km/h",
                HorizontalAlignment.Left, -1, 12, new Color(0.45f, 0.85f, 1f));
        }
        else
        {
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 158),
                mode == RegionViewMode.Buildings
                    ? "Enter opens the selected site"
                    : "B build · click to inspect site",
                HorizontalAlignment.Left, -1, 12, MutedText);
        }

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 182), LegendTitle(mode),
            HorizontalAlignment.Left, -1, 11, MutedText);

        var y = PanelTop + 202f;
        switch (mode)
        {
            case RegionViewMode.Hydrology:
                DrawRiverKey(y);
                break;
            case RegionViewMode.Biome:
                if (biomes.Count == 0)
                {
                    DrawString(_font, new Vector2(PanelLeft + 18, y + 11), "none",
                        HorizontalAlignment.Left, -1, 12, MutedText);
                    break;
                }

                foreach (var biomeId in biomes)
                {
                    var color = BiomePalette.For(biomeId);
                    DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), color);
                    DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), new Color(0, 0, 0, 0.35f), filled: false, width: 1f);
                    DrawString(_font, new Vector2(PanelLeft + 38, y + 11), DisplayName(biomeId),
                        HorizontalAlignment.Left, -1, 13, AccentText);
                    y += LegendRowHeight;
                }

                break;

            case RegionViewMode.Terrain:
                DrawRamp(t => TerrainPalette.For(t, _world.BodyKey), y);
                break;

            case RegionViewMode.SiteScore:
                DrawRamp(t => SiteScorePalette.For(t, true), y);
                break;

            case RegionViewMode.Buildings:
                DrawSiteLegend(y);
                break;

            case RegionViewMode.Imagery:
                DrawImageryLegend(y);
                break;
        }

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + height - 10),
            "Backspace back · F12 screenshot", HorizontalAlignment.Left, -1, 11, MutedText);
    }

    private void DrawAreaPanel()
    {
        var mode = _areaView.Overlay;
        var biomes = _areaView.BiomesPresent;
        var legendRows = mode switch
        {
            RegionViewMode.Biome => Math.Max(1, biomes.Count),
            RegionViewMode.Buildings => 3,
            RegionViewMode.Hydrology => 5,
            RegionViewMode.Imagery => 3,
            _ => 1,
        };

        var height = 228f + legendRows * LegendRowHeight + 18f + (_administrativeArea == null ? 0 : 42);
        DrawRect(new Rect2(PanelLeft, PanelTop, PanelWidth, height), PanelColor);
        DrawRect(new Rect2(PanelLeft, PanelTop, 3f, height), new Color(0.55f, 0.78f, 0.85f, 0.9f));

        var projection = _areaView.UsesIsometric ? "ISOMETRIC" : "FLAT";
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 30),
            $"{KnownBodies.DisplayName(_world.BodyKey)} · AREA · {projection}",
            HorizontalAlignment.Left, -1, 17, AccentText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 50),
            $"{_areaView.RegionCount} regions · {_areaView.HexCount} hexes · res {_world.FineResolution}",
            HorizontalAlignment.Left, -1, 12, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 70),
            _administrativeArea is { } map
                ? $"{(map.Focus.IsHeadquarters ? "SOM district" : $"Local L{map.LocalNumber}")} {map.Focus.Id.ToString("N")[..6]} · {map.Owners.Count} claims"
                : $"H3 {new H3Index(_areaView.CenterRegion)} · radius {_areaRings} · , / . resize",
            HorizontalAlignment.Left, -1, 11, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 92),
            $"overlay: {ModeName(mode)} · Tab", HorizontalAlignment.Left, -1, 12,
            new Color(0.55f, 0.85f, 1f));

        if (_areaView.UsesIsometric)
        {
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 116),
                $"camera {_areaView.CameraDegrees}° · Q/E rotate · [ ] relief {_areaView.ReliefScale:F2}",
                HorizontalAlignment.Left, -1, 12, AccentText);
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 136),
                "LMB opens region · RMB recentres · G returns to flat",
                HorizontalAlignment.Left, -1, 11, MutedText);
        }
        else
        {
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 116),
                "tangent-plane map · G opens isometric diorama", HorizontalAlignment.Left, -1, 12, AccentText);
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 136),
                "LMB opens region · RMB recentres · Enter opens centre", HorizontalAlignment.Left, -1, 11, MutedText);
        }

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 160),
            mode == RegionViewMode.Terrain
                ? $"elev {_areaView.TerrainMinM}..{_areaView.TerrainMaxM} m · area-wide ramp"
                : mode == RegionViewMode.SiteScore
                    ? $"score {_areaView.SiteScoreMin:P0}..{_areaView.SiteScoreMax:P0} · {_areaView.SiteScoreMs:F0} ms"
                    : mode == RegionViewMode.Buildings
                        ? $"{_areaView.BuildingCount} installation(s) across the area"
                        : mode == RegionViewMode.Imagery && _areaView.HasImagery
                            ? FitText(_imagery?.SourceName ?? "surface imagery", 40)
                            : "area-wide legend",
            HorizontalAlignment.Left, -1, 11, MutedText);

        var legend = mode switch
        {
            RegionViewMode.Terrain => "Elevation · low to high",
            RegionViewMode.SiteScore => "Site score · low to high",
            RegionViewMode.Buildings => "Installation status",
            RegionViewMode.Hydrology => "River class · width × depth · access",
            RegionViewMode.Biome => "Biomes in this area",
            _ => "Surface imagery"
        };
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 184), legend,
            HorizontalAlignment.Left, -1, 11, MutedText);

        var y = PanelTop + 204f;
        switch (mode)
        {
            case RegionViewMode.Hydrology:
                DrawRiverKey(y);
                break;
            case RegionViewMode.Biome:
                if (biomes.Count == 0)
                {
                    DrawString(_font, new Vector2(PanelLeft + 18, y + 11), "none",
                        HorizontalAlignment.Left, -1, 12, MutedText);
                    break;
                }

                foreach (var biomeId in biomes)
                {
                    var color = BiomePalette.For(biomeId);
                    DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), color);
                    DrawRect(new Rect2(PanelLeft + 18, y, 12, 12),
                        new Color(0, 0, 0, 0.35f), filled: false, width: 1f);
                    DrawString(_font, new Vector2(PanelLeft + 38, y + 11), DisplayName(biomeId),
                        HorizontalAlignment.Left, -1, 13, AccentText);
                    y += LegendRowHeight;
                }

                break;

            case RegionViewMode.Terrain:
                DrawRamp(t => TerrainPalette.For(t, _world.BodyKey), y);
                break;

            case RegionViewMode.SiteScore:
                DrawRamp(t => SiteScorePalette.For(t, true), y);
                break;

            case RegionViewMode.Buildings:
                DrawSiteLegend(y);
                break;

            case RegionViewMode.Imagery:
                DrawImageryLegend(y);
                break;
        }

        if (_administrativeArea is { } district)
        {
            var offices = district.Offices;
            var isolated = offices.Count(o => o.Status == AdministrationStatus.Degraded && !o.Delegated);
            void KeyItem(float x, float y, Color color, string label)
            {
                var point = new Vector2(PanelLeft + x, PanelTop + height - y);
                DrawCircle(point, 4, color);
                DrawString(_font, point + new Vector2(10, 4), label, HorizontalAlignment.Left, -1, 12, AccentText);
            }
            KeyItem(22, 56, AreaView.Online, $"Active {offices.Count(o => o.Status == AdministrationStatus.Operational)}");
            KeyItem(152, 56, AreaView.Isolated, $"Isolated {isolated}");
            KeyItem(22, 36, AreaView.Temporary, $"Delegated {offices.Count(o => o.Delegated)}");
            KeyItem(152, 36, AreaView.Suspended, $"Suspended {offices.Count(o => o.Status == AdministrationStatus.Suspended)}");
        }
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + height - 10),
            "D SOM · L local / next · A geography", HorizontalAlignment.Left, -1, 11, MutedText);
    }

    private void DrawSitePanel()
    {
        var tile = _siteView.IsLoaded ? _regionView.Tile : null;
        var parentHex = tile is not null && (uint)_siteParentOrdinal < (uint)tile.HexCount
            ? tile.Cells[_siteParentOrdinal]
            : new H3Index(0);
        var biomeId = tile is not null && (uint)_siteParentOrdinal < (uint)tile.HexCount
            ? _world.Biomes[tile[_siteParentOrdinal].BiomeCode].Id
            : string.Empty;
        var installations = _siteView.Installations;
        var active = _siteView.ActiveBuilding;

        var rows = installations.Count == 0 ? 1 : Math.Min(installations.Count, MaxColonyRows);
        var personnel = _siteView.PersonnelDetails();
        var personnelHeight = 16f * personnel.Length;
        var height = 226f + rows * LegendRowHeight + 18f + personnelHeight;
        var panel = new Rect2(PanelLeft, PanelTop, PanelWidth, height);

        DrawRect(panel, PanelColor);
        DrawRect(new Rect2(panel.Position, new Vector2(3, panel.Size.Y)), new Color(0.55f, 0.9f, 0.75f, 0.9f));

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 30), $"{KnownBodies.DisplayName(_world.BodyKey).ToUpperInvariant()} · SITE",
            HorizontalAlignment.Left, -1, 17, AccentText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 48),
            $"{DisplayName(biomeId)} · hex {_siteParentOrdinal}", HorizontalAlignment.Left, -1, 12, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 70),
            $"H3 {parentHex}", HorizontalAlignment.Left, -1, 11, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 94),
            _world.BodyKey == KnownBodies.Moon && _siteParentOrdinal >= 0
                ? LunarSiteStatus((ulong)_regionView.Tile.Cells[_siteParentOrdinal])
                : $"{_siteView.InstallationCount} installation(s) · 37 local cells", HorizontalAlignment.Left, -1, 12,
            new Color(0.55f, 0.95f, 0.75f));

        if (active is not null)
        {
            var color = string.IsNullOrWhiteSpace(active.FootprintColor)
                ? new Color(0.85f, 0.85f, 0.92f)
                : Color.FromHtml(active.FootprintColor);
            DrawRect(new Rect2(PanelLeft + 18, PanelTop + 112, 12, 12), color);
            var title = BuildingAssets.HasSizes(active.Id) ? $"{active.DisplayName} · {active.ModelSize}" : active.DisplayName;
            DrawString(_font, new Vector2(PanelLeft + 38, PanelTop + 123), title,
                HorizontalAlignment.Left, -1, 13, AccentText);
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 146),
                $"{FootprintHexes(active)} local cell(s) · , / . cycle ({_siteView.BuildingChoiceCount})",
                HorizontalAlignment.Left, -1, 11, MutedText);
        }
        else
        {
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 123), "no building definitions",
                HorizontalAlignment.Left, -1, 12, MutedText);
        }

        if (_siteView.HabitatHint() is string hint)
        {
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 166), hint,
                HorizontalAlignment.Left, -1, 11, AccentText);
        }
        else if (!_siteView.GhostValid && _siteView.GhostError.Length > 0)
        {
            var error = _siteView.GhostError.Length > 42 ? _siteView.GhostError[..39] + "..." : _siteView.GhostError;
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 166), error,
                HorizontalAlignment.Left, -1, 11, new Color(1f, 0.62f, 0.55f));
        }
        else
        {
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 166),
                "click cell · Del remove and refund", HorizontalAlignment.Left, -1, 11, MutedText);
        }

        for (var i = 0; i < personnel.Length; i++)
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 182 + i * 16),
                personnel[i], HorizontalAlignment.Left, -1, 11, AccentText);

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 190 + personnelHeight), "installations",
            HorizontalAlignment.Left, -1, 11, MutedText);

        var y = PanelTop + 210f + personnelHeight;
        if (installations.Count == 0)
        {
            DrawString(_font, new Vector2(PanelLeft + 18, y + 11), "empty site",
                HorizontalAlignment.Left, -1, 12, MutedText);
        }
        else
        {
            var hidden = Math.Max(0, installations.Count - MaxColonyRows);
            if (hidden > 0)
                DrawString(_font, new Vector2(PanelLeft + 18, y + 11), $"+{hidden} more",
                    HorizontalAlignment.Left, -1, 10, MutedText);

            foreach (var building in installations.Take(MaxColonyRows))
            {
                var def = _registry.TryGet(building.DefId, out var found) ? found : null;
                var name = building.Office != null ? CampaignState.OfficeName(building.DefId)
                    : def?.DisplayName ?? building.DefId;
                var color = BuildingStatusColor(building.MapStatus);

                DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), color);
                DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), new Color(0, 0, 0, 0.35f), false, 1f);
                DrawString(_font, new Vector2(PanelLeft + 38, y + 11),
                    $"{name} · {building.LocalCenter}", HorizontalAlignment.Left, -1, 11, AccentText);
                y += LegendRowHeight;
            }
        }

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + height - 10),
            "Tab overlay · Backspace back · F12 screenshot", HorizontalAlignment.Left, -1, 11, MutedText);
    }

    private string LunarSiteStatus(ulong hex)
    {
        var landed = _agency?.LunarSurfacePayloads().Count(payload => payload.Hex == hex) ?? 0;
        return landed == 0 ? $"H3 {hex:x}" : $"H3 {hex:x} · {landed} landed payload(s)";
    }

    private void DrawManagementPanel()
    {
        var overlay = _managementView.Overlay;
        var biomes = _managementView.BiomesPresent;
        var colony = overlay == RegionViewMode.Buildings
                     && _campaign is not null
                     && _managementView.Tile is not null
            ? _campaign.Buildings(_managementView.Tile.Entry.Index)
            : null;

        var legendRows = overlay switch
        {
            RegionViewMode.Biome => Math.Max(1, biomes.Count),
            RegionViewMode.Buildings => colony is null || colony.Count == 0
                ? 1
                : Math.Min(colony.Count, MaxColonyRows) + 1,
            RegionViewMode.Hydrology => 5,
            RegionViewMode.Imagery => 3,
            _ => 1,
        };

        var height = 202f + legendRows * LegendRowHeight + 18f;
        var panel = new Rect2(PanelLeft, PanelTop, PanelWidth, height);

        DrawRect(panel, PanelColor);
        DrawRect(new Rect2(panel.Position, new Vector2(3, panel.Size.Y)), new Color(0.9f, 0.72f, 0.45f, 0.9f));

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 30), $"{KnownBodies.DisplayName(_world.BodyKey).ToUpperInvariant()} · COLONY",
            HorizontalAlignment.Left, -1, 17, AccentText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 48),
            $"{DisplayName(_managementView.RegionBiomeId)} · {_managementView.HexCount} hexes · res {_world.FineResolution}",
            HorizontalAlignment.Left, -1, 12, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 70),
            $"H3 {new H3Index(_managementView.RegionIndex)}", HorizontalAlignment.Left, -1, 11, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 92),
            $"overlay: {ModeName(overlay)} · Tab", HorizontalAlignment.Left, -1, 12,
            new Color(0.95f, 0.8f, 0.55f));

        if (_selectedHex >= 0)
        {
            var buildable = _world.Biomes.TryGetById(_selectedBiome, out var selectedBiome) && selectedBiome.Buildable;
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 116),
                $"hex {_selectedHex} · {DisplayName(_selectedBiome)} · {(buildable ? "buildable" : "no build")}",
                HorizontalAlignment.Left, -1, 13, AccentText);
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 134),
                $"{_selectedElevation:N0} m · {ShortCrater(_selectedCrater)}",
                HorizontalAlignment.Left, -1, 12, MutedText);
        }
        else
        {
            DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 116),
                "B build · click a hex to inspect it", HorizontalAlignment.Left, -1, 12, MutedText);
        }

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 158),
            $"relief ×{_managementView.ReliefScale:F2} · camera {_managementView.CameraDegrees}° · Q/E / [ ]",
            HorizontalAlignment.Left, -1, 12, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + 182), ManagementLegendTitle(),
            HorizontalAlignment.Left, -1, 11, MutedText);

        var y = PanelTop + 202f;
        switch (overlay)
        {
            case RegionViewMode.Hydrology:
                DrawRiverKey(y);
                break;
            case RegionViewMode.Biome:
                if (biomes.Count == 0)
                {
                    DrawString(_font, new Vector2(PanelLeft + 18, y + 11), "none",
                        HorizontalAlignment.Left, -1, 12, MutedText);
                    break;
                }

                foreach (var biomeId in biomes)
                {
                    var color = BiomePalette.For(biomeId);
                    DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), color);
                    DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), new Color(0, 0, 0, 0.35f), filled: false, width: 1f);
                    DrawString(_font, new Vector2(PanelLeft + 38, y + 11), DisplayName(biomeId),
                        HorizontalAlignment.Left, -1, 13, AccentText);
                    y += LegendRowHeight;
                }

                break;

            case RegionViewMode.Terrain:
                DrawRamp(t => TerrainPalette.For(t, _world.BodyKey), y);
                break;

            case RegionViewMode.SiteScore:
                DrawRamp(t => SiteScorePalette.For(t, true), y);
                break;

            case RegionViewMode.Imagery:
                DrawImageryLegend(y);
                break;

            default:
                if (_campaign is not null && _managementView.Tile is not null)
                    DrawColonyPanel(y, _managementView.Tile.Entry.Index, PanelTop + height - 26f);
                else
                    DrawString(_font, new Vector2(PanelLeft + 18, y + 11),
                        $"{_managementView.BuildingCount} building(s) in this region",
                        HorizontalAlignment.Left, -1, 12, MutedText);
                break;
        }

        DrawString(_font, new Vector2(PanelLeft + 18, PanelTop + height - 10),
            "Backspace back · Q/E rotate · F12 screenshot", HorizontalAlignment.Left, -1, 11, MutedText);
    }

    private string ManagementLegendTitle()
    {
        var overlay = _managementView.Overlay;
        return overlay switch
        {
            RegionViewMode.Biome => "biomes in this region",
            RegionViewMode.Terrain =>
                $"elevation · {_managementView.TerrainMinM:N0} – {_managementView.TerrainMaxM:N0} m",
            RegionViewMode.SiteScore =>
                $"site score · {_managementView.SiteScoreMin:P0} – {_managementView.SiteScoreMax:P0} · {_managementView.SiteScoreMs:F1} ms",
        RegionViewMode.Hydrology => "river class · width × depth · access",
            RegionViewMode.Imagery => "surface imagery · per-hex colour",
            _ => $"sites · {_managementView.SiteCount} occupied hexes",
        };
    }

    private string LegendTitle(RegionViewMode mode) => mode switch
    {
        RegionViewMode.Biome => "biomes in this region",
        RegionViewMode.Terrain =>
            $"elevation · {_regionView.TerrainMinM:N0} – {_regionView.TerrainMaxM:N0} m",
        RegionViewMode.SiteScore =>
            $"site score · {_regionView.SiteScoreMin:P0} – {_regionView.SiteScoreMax:P0} · {_regionView.SiteScoreMs:F1} ms",
        RegionViewMode.Hydrology => "river class · width × depth · access",
        RegionViewMode.Imagery => "surface imagery · per-hex colour",
        _ => $"sites · {_regionView.SiteCount} occupied hexes",
    };

    private void DrawImageryLegend(float y)
    {
        if (_imagery is null)
        {
            DrawString(_font, new Vector2(PanelLeft + 18, y + 11), "imagery unavailable",
                HorizontalAlignment.Left, -1, 12, MutedText);
            return;
        }

        DrawString(_font, new Vector2(PanelLeft + 18, y + 11), FitText(_imagery.SourceName, 46),
            HorizontalAlignment.Left, -1, 12, AccentText);
        DrawString(_font, new Vector2(PanelLeft + 18, y + 31), FitText(_imagery.SourceCredit, 46),
            HorizontalAlignment.Left, -1, 10, MutedText);
        DrawString(_font, new Vector2(PanelLeft + 18, y + 51),
            _imagery.Synthetic ? "synthetic CI colour fixture" : FitText(_imagery.SourceLicense, 46),
            HorizontalAlignment.Left, -1, 10, MutedText);
    }

    private static string FitText(string text, int maxChars)
        => text.Length <= maxChars ? text : text[..(maxChars - 1)] + "…";

    private void DrawSiteLegend(float y)
    {
        var buildings = _regionView.Buildings;
        var sites = _regionView.SiteCount;
        var status = sites == 0
            ? BuildingStatus.Planned
            : buildings.Select(building => building.MapStatus).DefaultIfEmpty(BuildingStatus.Planned).Max();

        DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), BuildingStatusColor(status));
        DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), new Color(0, 0, 0, 0.35f), filled: false, width: 1f);
        DrawString(_font, new Vector2(PanelLeft + 38, y + 11),
            $"{sites} site(s) · {buildings.Count} installation(s)",
            HorizontalAlignment.Left, -1, 13, AccentText);

        y += LegendRowHeight;
        DrawString(_font, new Vector2(PanelLeft + 18, y + 11),
            "one marker per occupied hex · count shown when > 1",
            HorizontalAlignment.Left, -1, 11, MutedText);

        y += LegendRowHeight;
        DrawString(_font, new Vector2(PanelLeft + 18, y + 11),
            "Enter opens a site · M switches to colony",
            HorizontalAlignment.Left, -1, 11, MutedText);
    }

    private void DrawColonyPanel(float y, ulong regionIndex, float bottom)
    {
        var buildings = _campaign.Buildings(regionIndex);
        if (buildings.Count == 0)
        {
            DrawString(_font, new Vector2(PanelLeft + 18, y + 11),
                "no installations · open a site from region/colony view",
                HorizontalAlignment.Left, -1, 12, MutedText);
            return;
        }

        var sites = _campaign.Sites(regionIndex).Count;
        var hidden = Math.Max(0, buildings.Count - MaxColonyRows);
        var header = hidden == 0
            ? $"colony · {sites} site(s) · {buildings.Count} installation(s)"
            : $"colony · {sites} site(s) · {buildings.Count} installation(s) (+{hidden} more)";
        DrawString(_font, new Vector2(PanelLeft + 18, y + 11),
            header, HorizontalAlignment.Left, -1, 12, new Color(0.95f, 0.8f, 0.55f));
        y += LegendRowHeight;

        var shown = 0;
        foreach (var building in buildings)
        {
            var def = _registry.TryGet(building.DefId, out var d) ? d : null;
            var name = def?.DisplayName ?? building.DefId;
            var statusColor = BuildingStatusColor(building.MapStatus);
            var statusText = building.Operation == OperationState.Reduced
                ? $"{building.Capacity:P0} output" : building.Status.ToString();

            if (def is not null && def.FootprintRadius > 0)
            {
                DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), statusColor);
                DrawRect(new Rect2(PanelLeft + 18, y, 12, 12), new Color(0, 0, 0, 0.35f), filled: false, width: 1f);
            }

            DrawString(_font, new Vector2(PanelLeft + 38, y + 11),
                $"{name} · {statusText}", HorizontalAlignment.Left, -1, 12, AccentText);

            var detail = building.StatusReason.Length > 0
                ? building.StatusReason
                : building.Progress < 1.0 && building.Status == BuildingStatus.UnderConstruction
                    ? $"{building.Progress:P0} built"
                    : building.Health < 100.0
                        ? $"hp {building.Health:F0}%"
                        : string.Empty;

            if (detail.Length > 0)
            {
                if (detail.Length > 28)
                    detail = detail[..25] + "...";

                DrawString(_font, new Vector2(PanelLeft + 180, y + 11),
                    detail, HorizontalAlignment.Left, -1, 10, statusColor);
            }

            y += LegendRowHeight;
            if (++shown >= MaxColonyRows || y + LegendRowHeight > bottom)
                break;
        }
    }

    private static Color BuildingStatusColor(BuildingStatus status) => status switch
    {
        BuildingStatus.Planned => new Color(0.6f, 0.6f, 0.7f),
        BuildingStatus.UnderConstruction => new Color(0.9f, 0.75f, 0.3f),
        BuildingStatus.Operational => new Color(0.35f, 0.9f, 0.55f),
        BuildingStatus.Idle => new Color(0.5f, 0.7f, 0.9f),
        BuildingStatus.Damaged => new Color(0.9f, 0.5f, 0.3f),
        BuildingStatus.Destroyed => new Color(0.3f, 0.3f, 0.35f),
        _ => new Color(0.85f, 0.85f, 0.92f),
    };

    private void DrawRamp(Func<double, Color> palette, float y)
    {
        const int steps = 14;
        const float width = 240f;
        var x = PanelLeft + 18f;
        var stepWidth = width / steps;

        for (var i = 0; i < steps; i++)
        {
            var t = i / (double)(steps - 1);
            DrawRect(new Rect2(x + i * stepWidth, y, stepWidth + 0.5f, 12f), palette(t));
        }

        DrawRect(new Rect2(x, y, width, 12f), new Color(0, 0, 0, 0.35f), filled: false, width: 1f);
    }


    private void DrawStatus()
    {
        var size = GetViewportRect().Size;
        var background = new Rect2(0, size.Y - 52, size.X, 52);
        DrawRect(background, new Color(0.03f, 0.04f, 0.05f, 0.8f));

        DrawString(_font, new Vector2(24, size.Y - 32), _status, HorizontalAlignment.Left, -1, 15, AccentText);
        DrawString(_font, new Vector2(24, size.Y - 14), SimulationLine(),
            HorizontalAlignment.Left, -1, 12, MutedText);

        var right = _mode switch
        {
            Mode.Globe when _globeLodActive => $"VISUAL LOD · RES {_lodProbe?.CurrentResolution ?? _world.RegionResolution}",
            Mode.Globe when _hoverRegion != 0 => $"{_hoverBiome} · {_hoverHexes} hexes",
            Mode.Globe => "SPACE PROGRAM MANAGER · M1",
            Mode.Management =>
                $"{ModeName(_managementView.Overlay)} · {_managementView.SiteCount} sites",
            Mode.Site => $"SITE · {_siteView.InstallationCount} installations",
            _ => $"{ModeName(_regionView.ViewMode)} · {_regionView.SiteCount} sites",
        };

        DrawString(_font, new Vector2(size.X - 340, size.Y - 32), right,
            HorizontalAlignment.Left, -1, 12, MutedText);
        DrawString(_font, new Vector2(size.X - 340, size.Y - 14), _campaignService.Status,
            HorizontalAlignment.Left, -1, 11, MutedText);
    }

    /// <summary>Clock, money and (when in a region) the power situation.</summary>
    private string SimulationLine()
    {
        var date = ScenarioCalendar.AtGameHour(
            StartingScenarios.Founding.EpochUtc!.Value, _campaign.Meta.GameTimeHours);
        var line = $"{date:dd MMM yyyy} · {GameClockText} · {_clock.Label} · {_campaign.Meta.Credits:N0} cr";
        var regionIndex = _mode switch
        {
            Mode.Region when _regionView.IsLoaded => (ulong?)_regionView.RegionIndex,
            Mode.Management when _managementView.IsLoaded => (ulong?)_managementView.RegionIndex,
            Mode.Site when _siteView.IsLoaded => (ulong?)_regionView.RegionIndex,
            _ => null,
        };

        if (regionIndex is not { } index)
            return line;

        var economy = _campaign.GetEconomy(index);
        if (_campaign.ActiveEnvironment(index) is { } hazard)
            line += $" · {hazard.Name}";
        if (!_campaign.HasSurfaceLink(index))
            line += " · surface link offline";
        line += $" · power {economy.SupplyKw:F0}/{economy.DemandKw:F0} kW · {economy.IdleCount} idle";

        // A consumer's power deficit can be a symptom of a failed generator.
        // Prefer the actionable failure over the first installation's reason.
        var failedGenerator = _campaign.Buildings(index)
            .FirstOrDefault(building => building.HasDamage
                && _registry.TryGet(building.DefId, out var def)
                && def is not null && def.PowerKw < 0);
        var reason = failedGenerator is not null
            ? $"{(_registry.TryGet(failedGenerator.DefId, out var generator) ? generator?.DisplayName : failedGenerator.DefId)} {failedGenerator.MapStatus.ToString().ToLowerInvariant()} · X to repair"
            : _campaign.Buildings(index)
                .Select(building => building.StatusReason)
                .FirstOrDefault(text => !string.IsNullOrEmpty(text));

        if (!string.IsNullOrEmpty(reason))
        {
            if (reason.Length > 48)
                reason = reason[..45] + "...";
            line += $" · {reason}";
        }

        return line;
    }

    private string DisplayName(string biomeId)
        => _world.Biomes.TryGetById(biomeId, out Biome? biome) ? biome.DisplayName : biomeId;

    private string WaterSuffix(string biomeId)
        => _world.Biomes.TryGetById(biomeId, out Biome? biome) && biome.IsWater
            ? $" · {biome.WaterKind.ToString().ToLowerInvariant()} water"
            : string.Empty;

    private static string CraterName(CraterKind crater) => crater switch
    {
        CraterKind.SingleCell => "crater rim",
        CraterKind.MultiCell => "crater rim (multi-cell)",
        _ => "no crater",
    };

    private static string ShortCrater(CraterKind crater) => crater switch
    {
        CraterKind.SingleCell => "crater rim",
        CraterKind.MultiCell => "multi-crater",
        _ => "no crater",
    };

    private static string ModeName(RegionViewMode mode) => mode switch
    {
        RegionViewMode.Terrain => "TERRAIN",
        RegionViewMode.SiteScore => "SITE SCORE",
        RegionViewMode.Buildings => "SITES",
        RegionViewMode.Hydrology => "HYDROLOGY",
        RegionViewMode.Imagery => "COLOR",
        _ => "BIOME",
    };

    private static RegionViewMode ParseOverlay(string overlay) => overlay.ToLowerInvariant() switch
    {
        "hydrology" => RegionViewMode.Hydrology,
        "terrain" => RegionViewMode.Terrain,
        "score" or "sitescore" => RegionViewMode.SiteScore,
        "buildings" or "building" or "sites" or "site" => RegionViewMode.Buildings,
        "color" or "colour" or "imagery" or "surface" => RegionViewMode.Imagery,
        _ => RegionViewMode.Biome,
    };

    private static int FootprintHexes(BuildingDef def)
        => 3 * def.FootprintRadius * (def.FootprintRadius + 1) + 1;

    private static bool HasBodyBake(string bodyKey)
    {
        var key = KnownBodies.TryNormalize(bodyKey);
        if (key is null)
            return false;

        try
        {
            if (File.Exists(Path.Combine(BodyWorld.FindDataRoot(bodyKey: key), key, "manifest.json")))
                return true;
        }
        catch (DirectoryNotFoundException)
        {
            // Try the Godot-project fallback below.
        }

        try
        {
            var fallback = ProjectSettings.GlobalizePath("res://../data");
            return File.Exists(Path.Combine(fallback, key, "manifest.json"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static IReadOnlyDictionary<string, BakeFingerprint> AvailableFingerprints(BodyWorld active)
    {
        var result = new Dictionary<string, BakeFingerprint>(StringComparer.Ordinal)
        {
            [active.BodyKey] = BakeFingerprint.From(active.Manifest),
        };
        foreach (var key in KnownBodies.ReadyKeys)
        {
            if (result.ContainsKey(key) || !HasBodyBake(key)) continue;
            using var world = OpenBody(key);
            result[key] = BakeFingerprint.From(world.Manifest);
        }
        return result;
    }

    private static BodyWorld OpenBody(string bodyKey)
    {
        var key = KnownBodies.TryNormalize(bodyKey) ?? KnownBodies.Earth;

        try
        {
            return BodyWorld.Open(key);
        }
        catch (DirectoryNotFoundException)
        {
            // Running from the Godot project folder: data lives one level up.
            var fallback = ProjectSettings.GlobalizePath("res://../data");
            return BodyWorld.Open(key, fallback);
        }
    }

    private static bool HasArgument(string name)
        => Array.Exists(OS.GetCmdlineUserArgs(), argument =>
            argument == name || argument.StartsWith(name + "=", StringComparison.Ordinal));

    private static float FloatArgument(string name, float fallback)
    {
        var value = ArgumentValue(name);
        return value is not null
               && float.TryParse(value, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static double DoubleArgument(string name, double fallback)
    {
        var value = ArgumentValue(name);
        return value is not null
               && double.TryParse(value, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static ulong UlongArgument(string name)
        => ulong.TryParse(ArgumentValue(name), out var value) ? value : 0UL;

    private static IEnumerable<string> ArgumentValues(string name)
    {
        var prefix = name + "=";
        foreach (var argument in OS.GetCmdlineUserArgs())
        {
            if (argument.StartsWith(prefix, StringComparison.Ordinal))
                yield return argument[prefix.Length..];
        }
    }

    private static string? ArgumentValue(string name) => ArgumentValues(name).FirstOrDefault();

    private static int IntArgument(string name, int fallback)
        => int.TryParse(ArgumentValue(name), System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static string? FindShotPath() => ArgumentValue("--shot");

    private async void CaptureAndQuit(string path)
    {
        // Let the first frames render before grabbing the viewport.
        for (var i = 0; i < 4; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        SaveScreenshot(path);
        GetTree().Quit();
    }

    private void SaveScreenshot(string path)
    {
        var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(path);

        if (error != Error.Ok)
        {
            GD.PushError($"Screenshot failed ({error}): {path}");
            return;
        }

        GD.Print($"Screenshot: {path}");
    }

    private string DefaultScreenshotPath()
        => ProjectSettings.GlobalizePath($"user://{_world.BodyKey}_overview.png");
}

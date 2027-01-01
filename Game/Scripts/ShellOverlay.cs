using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Sim.Campaign;
using Sim.Hardware;
using Sim.Movement;
using Sim.Mission;
using Sim.Time;
using Sim.World;

/// <summary>Actions the shell asks <see cref="Main"/> to perform.</summary>
public enum ShellCommand
{
    None,
    Continue,
    NewCampaign,
    PlaySlot,
    DeleteSlot,
    SaveNow,
    Search,
    OpenSaveFolder,
    MainMenu,
    Quit,
    PauseTime,
    Speed1,
    Speed2,
    Speed4,
    Speed8,
    SwitchBody,
    OpenCargo,
    FreightMap,
    UnlockTech,
    PurchaseRover,
    SelectRover,
    OpenArea,
    AcceptContract,
    DeliverContract,
    ClaimReward,
    ResolveEvent,
    StartRepair,
    ToggleVisualLod,
    QueueEngine,
    QualifyEngine,
    ToggleProductionManager,
    CancelEngineQueue,
    InstallEngineTooling,
    AssembleRocket,
    DisassembleRocket,
    LaunchRocket,
    SetTestResource,
    GrantTestLauncher,
    QueueMissionPart,
    AssembleMissionLauncher,
    IntegrateMissionPayload,
    LaunchOrbitalMission,
    LaunchLunarMission,
    FindMoonWindow,
    ToggleConstellationProgram,
}

/// <summary>
/// Immediate-mode front end: main menu, slot list, pause, settings and toasts.
/// Draws over the world and takes exclusive input while open; it owns no game
/// state and asks <see cref="Main"/> to perform every action.
/// </summary>
public partial class ShellOverlay : Node2D
{
    private enum Screen
    {
        Closed,
        Main,
        Scenarios,
        Slots,
        Settings,
        Pause,
        ConfirmDelete,
        Search,
        SystemMap,
        OrbitalMap,
        TechTree,
        Fleet,
        Move,
        Missions,
        Maintenance,
        Hardware,
        EnginePresets,
        Factories,
        Rockets,
        MissionControl,
        MissionManufacturing,
        MissionAssembly,
        MissionFlight,
        MissionOrbit,
        MissionOrbitElement,
        MissionReplay,
        TestResources,
        TestLaunchers,
        ResourceAmount,
    }

    private const float RowHeight = 46f;
    private const float FooterHeight = 58f;
    private const float ToastLifetime = 4.5f;

    private static readonly int[] TimeSpeeds = { 0, 1, 2, 4, 8 };
    private static readonly ShellCommand[] TimeCommands =
    {
        ShellCommand.PauseTime, ShellCommand.Speed1, ShellCommand.Speed2, ShellCommand.Speed4, ShellCommand.Speed8,
    };

    internal static ShellCommand TimeCommandFor(Key key) => key switch
    {
        Key.Key1 => ShellCommand.PauseTime,
        Key.Key2 => ShellCommand.Speed1,
        Key.Key3 => ShellCommand.Speed2,
        Key.Key4 => ShellCommand.Speed4,
        Key.Key5 => ShellCommand.Speed8,
        _ => ShellCommand.None,
    };

    private static readonly Color PanelColor = new(0.045f, 0.055f, 0.075f, 0.97f);
    private static readonly Color RowColor = new(0.10f, 0.12f, 0.16f, 0.9f);
    private static readonly Color HoverColor = new(0.20f, 0.26f, 0.34f, 0.95f);
    private static readonly Color AccentText = new(0.96f, 0.97f, 0.99f);
    private static readonly Color MutedText = new(0.66f, 0.71f, 0.78f);
    private static readonly Color DisabledText = new(0.42f, 0.46f, 0.52f);
    private static readonly Color ErrorColor = new(0.96f, 0.45f, 0.42f);
    private static readonly Color InfoColor = new(0.55f, 0.85f, 1f);
    private static readonly Color WarmColor = new(0.98f, 0.72f, 0.35f);
    private static readonly Color ReadyColor = new(0.35f, 1f, 0.62f);

    /// <summary>
    /// Schematic map: one entry per visible body. Orbits and angles are fixed for
    /// readability rather than astronomical accuracy; only ready bodies are openable.
    /// </summary>
    private static readonly MapBody[] MapBodies =
    {
        new("mercury", "Mercury", new Color(0.62f, 0.60f, 0.57f), 0.08f, 210f, 4f, Vector2.Zero),
        new("venus", "Venus", new Color(0.92f, 0.76f, 0.42f), 0.14f, 135f, 6f, Vector2.Zero),
        new("earth", "Earth", new Color(0.32f, 0.62f, 1f), 0.20f, 80f, 7f, Vector2.Zero),
        new("moon", "Moon", new Color(0.82f, 0.84f, 0.86f), 0.20f, 80f, 3f, new Vector2(34f, -48f)),
        new("mars", "Mars", new Color(0.94f, 0.38f, 0.24f), 0.26f, 25f, 6f, Vector2.Zero),
        new("phobos", "Phobos", new Color(0.58f, 0.50f, 0.44f), 0.26f, 25f, 2f, new Vector2(14f, -10f)),
        new("deimos", "Deimos", new Color(0.60f, 0.54f, 0.48f), 0.26f, 25f, 2f, new Vector2(20f, 8f)),
        new("jupiter", "Jupiter", new Color(0.86f, 0.70f, 0.52f), 0.33f, 330f, 14f, Vector2.Zero),
        new("io", "Io", new Color(0.96f, 0.86f, 0.38f), 0.33f, 330f, 3f, new Vector2(-18f, -16f)),
        new("europa", "Europa", new Color(0.86f, 0.88f, 0.92f), 0.33f, 330f, 3f, new Vector2(-4f, -20f)),
        new("ganymede", "Ganymede", new Color(0.70f, 0.62f, 0.52f), 0.33f, 330f, 4f, new Vector2(14f, -19f)),
        new("callisto", "Callisto", new Color(0.52f, 0.46f, 0.42f), 0.33f, 330f, 3.5f, new Vector2(28f, -14f)),
        new("saturn", "Saturn", new Color(0.90f, 0.80f, 0.55f), 0.39f, 285f, 12f, Vector2.Zero),
        new("titan", "Titan", new Color(0.90f, 0.66f, 0.30f), 0.39f, 285f, 3f, new Vector2(16f, -15f)),
        new("enceladus", "Enceladus", new Color(0.92f, 0.94f, 0.96f), 0.39f, 285f, 2.5f, new Vector2(-16f, -14f)),
        new("uranus", "Uranus", new Color(0.48f, 0.88f, 0.92f), 0.44f, 235f, 9f, Vector2.Zero),
        new("titania", "Titania", new Color(0.68f, 0.78f, 0.80f), 0.44f, 235f, 3f, new Vector2(16f, -11f)),
        new("neptune", "Neptune", new Color(0.30f, 0.44f, 0.96f), 0.47f, 190f, 9f, Vector2.Zero),
        new("triton", "Triton", new Color(0.70f, 0.80f, 0.94f), 0.47f, 190f, 3f, new Vector2(16f, -10f)),
        new("pluto", "Pluto", new Color(0.76f, 0.70f, 0.64f), 0.49f, 160f, 3.5f, Vector2.Zero),
        new("charon", "Charon", new Color(0.66f, 0.64f, 0.62f), 0.49f, 160f, 2f, new Vector2(12f, 8f)),
    };

    private static readonly float[] MapOrbits = { 0.08f, 0.14f, 0.20f, 0.26f, 0.33f, 0.39f, 0.44f, 0.47f, 0.49f };

    private readonly List<Toast> _toasts = new();
    private readonly HardwareDesigner _designer = new();
    private int _factoryIndex;
    private int _factoryPresetIndex;
    private int _rocketIndex;
    private int _missionEngineIndex;
    private int _missionTankIndex;
    private int _missionPayloadIndex;
    private int _missionPayloadCount = 1;
    private int _missionPhaseSeparationDeg = 60;
    private int _missionLauncherIndex;
    private int _missionStageCount = 1;
    private int _missionEngineCount = 1;
    private int _missionTankCount = 1;
    private int _missionOrbitProfile;
    private int _missionContractIndex;
    private int _orbitalMapSelected;
    private readonly Dictionary<string, OrbitTarget> _missionOrbitOverrides = new(StringComparer.Ordinal);
    private string _missionOrbitEditBody = string.Empty;
    private string _missionOrbitEditField = string.Empty;
    private string _missionOrbitEditInput = string.Empty;
    private double _missionLunarApproachAltitudeKm = 10_000;
    private ulong? _missionLandingHex;
    private double _missionTransferHours;
    private double _missionLunarApoapsisKm;
    private double _missionLunarInclinationDeg = 181;
    private ulong? _missionTargetAreaRegion;
    private string? _missionTargetAreaBodyKey;
    private bool _missionOverride;
    private MissionFlightRecord? _missionReplay;
    private double _missionReplaySeconds;
    private LunarFlightRecord? _lunarReplay;
    private int _resourcePage;
    private string _resourceId = string.Empty;
    private string _resourceInput = string.Empty;
    private Guid? _confirmQueueCancellation;

    private Screen _screen = Screen.Closed;
    private Screen _returnScreen = Screen.Main;
    private IReadOnlyList<SlotSummary> _slots = Array.Empty<SlotSummary>();
    private string? _lastSlotId;
    private SlotSummary? _pendingDelete;
    private string _search = string.Empty;
    private int _selected;
    private Vector2 _mouse;
    private Font _font = null!;
    private bool _fontReady;

    /// <summary>Raised when the player chooses an action.</summary>
    public event Action<ShellCommand, string?>? Command;

    public sealed record FactoryRow(Guid Id, string Site, string Status, bool CanQueue,
        IReadOnlyList<EngineProductionOrder> Queue, string? ToolingPresetId, int CompletedWithTooling);
    public sealed record FactoryView(IReadOnlyList<FactoryRow> Factories,
        IReadOnlyDictionary<string, long> Inventory, IReadOnlyList<RocketState> Rockets, bool HasLaunchPad,
        ProductionManager? Manager, Func<string, int> DevelopmentUnits,
        IReadOnlyList<EnginePreset> Designs, IReadOnlyList<RocketState> History);
    public sealed record TestResourceRow(string Id, double Amount);
    public sealed record MissionContractOption(string Id, string Name);
    public sealed record MissionControlView(string BodyKey, double LaunchLatitudeDeg,
        double LaunchLongitudeDeg, ulong? LaunchRegion, bool HasFactory, bool HasPad,
        IReadOnlyDictionary<string, long> Engines,
        IReadOnlyDictionary<string, long> Tanks,
        IReadOnlyDictionary<string, long> Payloads,
        IReadOnlyList<LauncherAsset> Launchers,
        MissionFlightRecord? LastFlight, LunarFlightRecord? LastLunarFlight,
        LunarWindow? Window,
        TranslunarResult? MoonApproach, OrbitTarget? WindowParking,
        ulong? WindowLaunchRegion,
        IReadOnlyList<MissionContractOption> Contracts, DateTimeOffset CurrentUtc, LaunchComplex Complex,
        double NetworkCoverage, ConstellationProgram? Constellation);
    public sealed record OrbitalMapView(string BodyKey, DateTimeOffset Utc, double GameHour,
        double RadiusKm, IReadOnlyList<SatelliteAsset> Satellites, string SourceCredit);
    public Func<IReadOnlyList<TestResourceRow>>? TestResourcesProvider { get; set; }
    public Func<EngineDesign, EnginePreset?>? ReleaseDesign { get; set; }
    private int _historyIndex;
    public Func<FactoryView>? FactoryViewProvider { get; set; }
    public Func<MissionControlView>? MissionControlProvider { get; set; }
    public Func<OrbitalMapView>? OrbitalMapProvider { get; set; }
    public Func<Texture2D?>? OrbitalMapTextureProvider { get; set; }

    /// <summary>Save root shown in settings.</summary>
    public string SaveRootLabel { get; set; } = "user://saves";

    /// <summary>Active body shown in the menu subtitle.</summary>
    public string BodyLabel { get; set; } = "Moon";

    /// <summary>Canonical key of the active body, highlighted on the system map.</summary>
    public string BodyKey { get; set; } = KnownBodies.Moon;

    /// <summary>True while a menu/pause screen is open.</summary>
    public bool IsOpen => _screen != Screen.Closed;

    /// <summary>True while the slot list is showing (used to refresh it).</summary>
    public bool IsShowingSlots => _screen == Screen.Slots;

    /// <summary>Whether the opt-in visual LOD preview is active.</summary>
    public bool VisualLodEnabled { get; set; }

    /// <summary>Updates the settings row without closing the menu.</summary>
    public void SetVisualLod(bool enabled)
    {
        VisualLodEnabled = enabled;
        QueueRedraw();
    }

    /// <summary>Live campaign values rendered by the tech screen.</summary>
    public sealed record TechTreeView(
        double SciencePoints,
        IReadOnlySet<string> UnlockedTechs,
        IReadOnlyDictionary<string, string> BuildingNames);

    /// <summary>Supplies tech state on every draw; the shell owns no game state.</summary>
    public Func<TechTreeView>? TechViewProvider { get; set; }

    /// <summary>One rover row in the fleet screen.</summary>
    public sealed record RoverFleetRow(
        string Id,
        string Name,
        string Status,
        string Detail,
        string Right,
        string Terrain,
        bool Available);

    /// <summary>Live garage, port and fleet values rendered by the fleet screen.</summary>
    public sealed record RoverFleetView(
        ulong RegionIndex,
        bool GarageReady,
        int Capacity,
        int Stationed,
        bool PortReady,
        int PortCapacity,
        int PortStationed,
        IReadOnlyList<RoverFleetRow> Rovers, bool Hydrology = false);

    /// <summary>Supplies rover state on every draw; the shell owns no game state.</summary>
    public Func<RoverFleetView>? FleetViewProvider { get; set; }

    private RoverFleetView CurrentFleetView() => FleetViewProvider?.Invoke()
        ?? new RoverFleetView(0UL, false, 0, 0, false, 0, 0, Array.Empty<RoverFleetRow>());

    private TechTreeView CurrentTechView() => TechViewProvider?.Invoke()
        ?? new TechTreeView(
            0.0,
            new HashSet<string>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>One unaccepted contract offer in the missions screen.</summary>
    public sealed record MissionOfferRow(
        string DefId,
        string DisplayName,
        string Detail,
        string Right,
        bool Available,
        string? DisabledReason);

    /// <summary>One accepted contract in the missions screen.</summary>
    public sealed record MissionActiveRow(
        string Id,
        string DisplayName,
        string Detail,
        string Right,
        bool Deliverable,
        bool Claimable);

    /// <summary>One event option; the payload encodes "eventId|choiceId".</summary>
    public sealed record MissionChoiceRow(string Label, string Detail, string Payload);

    /// <summary>One pending event with its presented choices.</summary>
    public sealed record MissionEventRow(
        string DisplayName,
        string Description,
        IReadOnlyList<MissionChoiceRow> Choices);

    /// <summary>Live contract and event values rendered by the missions screen.</summary>
    public sealed record MissionView(
        double Credits,
        double Science,
        IReadOnlyList<MissionOfferRow> Offers,
        IReadOnlyList<MissionActiveRow> Active,
        IReadOnlyList<MissionEventRow> Events);

    /// <summary>Supplies missions state on every draw; the shell owns no game state.</summary>
    public Func<MissionView>? MissionViewProvider { get; set; }

    private MissionView CurrentMissionsView() => MissionViewProvider?.Invoke()
        ?? new MissionView(
            0.0,
            0.0,
            Array.Empty<MissionOfferRow>(),
            Array.Empty<MissionActiveRow>(),
            Array.Empty<MissionEventRow>());

    /// <summary>One open failure; the payload encodes "regionIndex|buildingId".</summary>
    public sealed record MaintenanceRow(
        string Payload,
        string DisplayName,
        string Detail,
        string Right,
        bool Repairable);

    /// <summary>Live maintenance values rendered by the repair screen.</summary>
    public sealed record MaintenanceView(double Credits, IReadOnlyList<MaintenanceRow> Rows);

    /// <summary>Supplies maintenance state on every draw; the shell owns no game state.</summary>
    public Func<MaintenanceView>? MaintenanceViewProvider { get; set; }

    private MaintenanceView CurrentMaintenanceView() => MaintenanceViewProvider?.Invoke()
        ?? new MaintenanceView(0.0, Array.Empty<MaintenanceRow>());

    /// <summary>Current simulation multiplier shown by the pause-screen buttons.</summary>
    public int TimeSpeed { get; private set; }

    /// <summary>Updates the highlighted time button.</summary>
    public void SetTimeSpeed(int speed)
    {
        TimeSpeed = SimulationClock.Speeds.Contains(speed) ? speed : 0;
        QueueRedraw();
    }

    public override void _Ready()
    {
        _font = ThemeDB.FallbackFont;
        _fontReady = true;
        SetProcess(true);
        _designer.CloseRequested = Back;
        _designer.RedrawRequested = QueueRedraw;
        _designer.PresetsRequested = () =>
        {
            _screen = Screen.EnginePresets;
            _selected = 0;
            QueueRedraw();
        };
        _designer.FactoriesRequested = OpenFactories;
    }

    /// <summary>Opens the main menu.</summary>
    public void OpenMenu(IReadOnlyList<SlotSummary> slots, string? lastSlotId)
    {
        _slots = slots;
        _lastSlotId = lastSlotId;
        _screen = Screen.Main;
        _returnScreen = Screen.Main;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the in-game pause menu.</summary>
    public void OpenPause()
    {
        _returnScreen = Screen.Pause;
        _screen = Screen.Pause;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the region search box (bound to <c>/</c>).</summary>
    public void OpenSearch()
    {
        _returnScreen = Screen.Closed;
        _screen = Screen.Search;
        _search = string.Empty;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the schematic Solar System Map, or closes it if already open.</summary>
    public void ToggleSystemMap()
    {
        if (_screen == Screen.SystemMap)
        {
            Close();
            return;
        }

        _returnScreen = Screen.Closed;
        RefreshFreight();
        _screen = Screen.SystemMap;
        var current = Array.FindIndex(MapBodies, body => body.Key == BodyKey);
        _selected = current >= 0 ? current : 0;
        QueueRedraw();
    }

    /// <summary>Shows the active body's equirectangular ground-track map.</summary>
    public void OpenOrbitalMap()
    {
        if (_screen == Screen.OrbitalMap) { Back(); return; }
        _returnScreen = _screen == Screen.MissionControl ? Screen.MissionControl : Screen.Closed;
        _screen = Screen.OrbitalMap;
        _orbitalMapSelected = 0;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the tech tree from gameplay or the <c>--tech</c> flag.</summary>
    public void OpenTechTree()
    {
        if (_screen == Screen.TechTree)
        {
            Close();
            return;
        }

        _returnScreen = Screen.Closed;
        _screen = Screen.TechTree;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the rover fleet and garage screen from gameplay.</summary>
    public void OpenFleet()
    {
        if (_screen == Screen.Fleet)
        {
            Close();
            return;
        }

        _returnScreen = Screen.Closed;
        _screen = Screen.Fleet;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the dedicated move picker from gameplay or <c>--move-screen</c>.</summary>
    public void OpenMove()
    {
        if (_screen == Screen.Move)
        {
            Close();
            return;
        }

        _returnScreen = Screen.Closed;
        _screen = Screen.Move;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the contracts and events screen from gameplay or <c>--missions</c>.</summary>
    public void OpenMissions()
    {
        if (_screen == Screen.Missions)
        {
            Close();
            return;
        }

        _returnScreen = Screen.Closed;
        _screen = Screen.Missions;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the failure/repair screen from gameplay or <c>--maintenance</c>.</summary>
    public void OpenMaintenance()
    {
        if (_screen == Screen.Maintenance)
        {
            Close();
            return;
        }

        _returnScreen = Screen.Closed;
        _screen = Screen.Maintenance;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Opens the transient hardware designer from gameplay, pause or <c>--hardware</c>.</summary>
    public void OpenHardware(string? preset = null)
    {
        if (_screen == Screen.Hardware && preset is null)
        {
            Close();
            return;
        }

        if (preset is not null)
            _designer.SetPreset(preset);

        _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
        _screen = Screen.Hardware;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Stable CLI status line for the current designer design.</summary>
    public string HardwareStatusLine() => _designer.StatusLine();

    public string? HardwarePresetStatusLine() => _designer.HistoricalPreset is { } preset
        ? $"hardware preset: id={preset.Id} chambers={preset.Design.ChamberCount} stylized={preset.Stylized.ToString().ToLowerInvariant()}"
        : null;

    public void OpenFactories()
    {
        if (_screen != Screen.Hardware)
            OpenHardware();

        _screen = Screen.Factories;
        _factoryIndex = 0;
        _confirmQueueCancellation = null;
        _selected = 0;
        if (_designer.HistoricalPreset is { } preset)
            _factoryPresetIndex = EnginePresetCatalogue.All.ToList().IndexOf(preset);
        QueueRedraw();
    }

    /// <summary>Opens the explicit campaign resource sandbox (never a normal economy action).</summary>
    public void OpenTestResources()
    {
        if (_screen is Screen.TestResources or Screen.ResourceAmount)
        {
            Close();
            return;
        }

        _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
        _screen = Screen.TestResources;
        _resourcePage = 0;
        _selected = 0;
        QueueRedraw();
    }

    public void OpenRockets()
    {
        OpenFactories();
        _screen = Screen.Rockets;
        _rocketIndex = 0;
        _selected = 0;
        QueueRedraw();
    }

    public void OpenMissionControl()
    {
        if (_screen == Screen.MissionControl) { Close(); return; }
        _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
        _screen = Screen.MissionControl;
        _selected = 0;
        QueueRedraw();
    }

    public void OpenMissionControlPage(string? page)
    {
        OpenMissionControl();
        _screen = page?.ToLowerInvariant() switch
        {
            "manufacturing" => Screen.MissionManufacturing,
            "assembly" => Screen.MissionAssembly,
            "flight" => Screen.MissionFlight,
            _ => Screen.MissionControl,
        };
        QueueRedraw();
    }

    public void OpenMissionFlightForLauncher(Guid launcherId)
    {
        OpenMissionControlPage("flight");
        var launchers = MissionControlProvider?.Invoke().Launchers;
        var index = launchers is null ? -1 : launchers.ToList()
            .FindIndex(item => item.Id == launcherId);
        if (index >= 0) _missionLauncherIndex = index;
        QueueRedraw();
    }

    internal bool ClickLunarAuthorizationForSmoke(LunarMissionGoal goal, double altitude, ulong? landingHex)
    {
        _missionLunarApproachAltitudeKm = altitude;
        _missionLandingHex = landingHex;
        // The headless display backend exposes a 64 × 64 viewport.
        var viewport = new Vector2(
            (int)ProjectSettings.GetSetting("display/window/size/viewport_width"),
            (int)ProjectSettings.GetSetting("display/window/size/viewport_height"));
        var layout = BuildLayout(viewport);
        var overrideRow = layout.Rows.FirstOrDefault(candidate => candidate.Payload == "mission:override");
        if (!_missionOverride && overrideRow is not null)
        {
            HandleClick(overrideRow.Rect.GetCenter(), layout);
            layout = BuildLayout(viewport);
        }
        var row = layout.Rows.FirstOrDefault(candidate =>
            candidate.Command == ShellCommand.LaunchLunarMission
            && candidate.Payload?.Split('|') is { Length: >= 3 } fields
            && fields[1] == goal.ToString());
        if (row is null || !row.Enabled || !new Rect2(Vector2.Zero, viewport).HasPoint(row.Rect.GetCenter()))
        {
            GD.Print($"lunar authorization row: present={row is not null}, enabled={row?.Enabled}, rect={row?.Rect}");
            return false;
        }
        HandleClick(row.Rect.GetCenter(), layout);
        return true;
    }

    internal bool ClickLaunchForSmoke(ShellCommand command)
    {
        // Use the configured viewport because the headless backend reports 64 × 64.
        var viewport = new Vector2(
            (int)ProjectSettings.GetSetting("display/window/size/viewport_width"),
            (int)ProjectSettings.GetSetting("display/window/size/viewport_height"));
        var layout = BuildLayout(viewport);
        var row = layout.Rows.FirstOrDefault(candidate => candidate.Command == command);
        if (row is null || !row.Enabled || !new Rect2(Vector2.Zero, viewport).HasPoint(row.Rect.GetCenter()))
            return false;
        HandleClick(row.Rect.GetCenter(), layout);
        return true;
    }

    public void OpenMissionReplay(MissionFlightRecord flight)
    {
        ArgumentNullException.ThrowIfNull(flight);
        _missionReplay = flight;
        _lunarReplay = null;
        _missionReplaySeconds = 0;
        _screen = Screen.MissionReplay;
        _selected = 0;
        QueueRedraw();
    }

    public void OpenLunarReplay(LunarFlightRecord flight)
    {
        _missionReplay = null;
        _lunarReplay = flight;
        _missionReplaySeconds = 0;
        _screen = Screen.MissionReplay;
        _selected = 0;
        QueueRedraw();
    }

    private double LunarReplayDuration => _lunarReplay?.Descent is { Samples.Count: > 0 } ? 22
        : _lunarReplay?.InjectionBurn is not null ? 16 : 6;

    internal bool FinishLunarReplayForSmoke()
    {
        if (_screen != Screen.MissionReplay || _lunarReplay is null) return false;
        var duration = LunarReplayDuration;
        for (var frame = 0; frame < Math.Ceiling(duration * 4); frame++)
            _Process(0.25);
        return _missionReplaySeconds >= duration;
    }

    internal void SkipLunarReplayForSmoke()
    {
        var viewport = new Vector2(1600, 900);
        var layout = BuildLayout(viewport);
        var skip = layout.Rows.Single(row => row.Payload == "mission:skip-replay");
        HandleClick(skip.Rect.GetCenter(), layout);
    }

    /// <summary>Applies a transient thrust-curve preset for CLI automation.</summary>
    public void SetHardwareCurvePreset(string? preset) => _designer.SetCurvePreset(preset);

    /// <summary>Stable CLI status line for the transient thrust curve.</summary>
    public string HardwareCurveStatusLine() => _designer.CurveStatusLine();

    /// <summary>Stable CLI status line for a deterministic hardware test run.</summary>
    public string HardwareTestStatusLine() => _designer.TestStatusLine();

    public string HardwareTestOddsStatusLine() => _designer.TestOddsStatusLine();

    public IEnumerable<string> HardwareTestBenchmarkStatusLines() => _designer.TestBenchmarkStatusLines();

    /// <summary>Replaces the slot list, e.g. after a delete.</summary>
    public void SetSlots(IReadOnlyList<SlotSummary> slots, string? lastSlotId)
    {
        _slots = slots;
        _lastSlotId = lastSlotId;
        _selected = Math.Clamp(_selected, 0, Math.Max(0, slots.Count - 1));
        QueueRedraw();
    }

    /// <summary>Returns to the slot list (after a delete or refresh).</summary>
    public void ShowSlots()
    {
        _pendingDelete = null;
        _screen = Screen.Slots;
        _returnScreen = Screen.Main;
        _selected = 0;
        QueueRedraw();
    }

    /// <summary>Closes the open screen; toasts keep drawing.</summary>
    public void Close()
    {
        _screen = Screen.Closed;
        _pendingDelete = null;
        _search = string.Empty;
        _designer.ReleaseDrag();
        QueueRedraw();
    }

    /// <summary>Shows a transient message above the status bar.</summary>
    public void PushToast(string message, bool error = false)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        _toasts.Add(new Toast(message, error, Now() + ToastLifetime));
        if (_toasts.Count > 12)
            _toasts.RemoveRange(0, _toasts.Count - 12);

        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_screen == Screen.MissionReplay && _lunarReplay is not null
            && _missionReplaySeconds < LunarReplayDuration)
        {
            _missionReplaySeconds = Math.Min(LunarReplayDuration, _missionReplaySeconds + delta);
            QueueRedraw();
        }
        if (_screen == Screen.MissionReplay && _missionReplay is { } replay
            && _missionReplaySeconds < replay.Result.DurationSeconds)
        {
            _missionReplaySeconds = Math.Min(replay.Result.DurationSeconds,
                _missionReplaySeconds + delta * 60);
            QueueRedraw();
        }
        if (_screen == Screen.Hardware)
        {
            _designer.Advance((float)delta);
            QueueRedraw();
        }

        if (_toasts.Count == 0)
            return;

        var now = Now();
        var removed = _toasts.RemoveAll(toast => toast.Expires <= now);
        if (removed > 0)
            QueueRedraw();
    }

    public override void _Draw()
    {
        if (!_fontReady)
        {
            _font = ThemeDB.FallbackFont;
            _fontReady = true;
        }

        DrawToasts();

        if (!IsOpen)
            return;

        var layout = BuildLayout();
        var size = GetViewportRect().Size;

        DrawRect(new Rect2(Vector2.Zero, size), new Color(0f, 0f, 0f, 0.58f));
        DrawRect(layout.Panel, PanelColor);
        DrawRect(new Rect2(layout.Panel.Position, new Vector2(3f, layout.Panel.Size.Y)), InfoColor);

        DrawString(_font, new Vector2(layout.Panel.Position.X + 28f, layout.Panel.Position.Y + 44f), layout.Title,
            HorizontalAlignment.Left, -1, 25, AccentText);

        if (!string.IsNullOrEmpty(layout.Subtitle))
            DrawString(_font, new Vector2(layout.Panel.Position.X + 28f, layout.Panel.Position.Y + 68f), layout.Subtitle!,
                HorizontalAlignment.Left, -1, 12, MutedText);

        if (_screen == Screen.Hardware)
        {
            _designer.Draw(this, _font, layout.Panel, _mouse);
        }
        else if (_screen == Screen.SystemMap)
        {
            DrawSystemMap(layout.Panel, layout.Rows);
        }
        else if (_screen == Screen.OrbitalMap)
        {
            DrawOrbitalMap(layout.Panel);
        }
        else
        {
            for (var i = 0; i < layout.Rows.Count; i++)
            {
                var row = layout.Rows[i];
                var hovered = row.Enabled && row.Rect.HasPoint(_mouse);
                var active = i == _selected && row.Enabled;

                if (hovered || active)
                    DrawRect(row.Rect, HoverColor);
                else if (row.Enabled)
                    DrawRect(row.Rect, RowColor);

                if (row.Accent is { } accent)
                    DrawRect(new Rect2(row.Rect.Position, new Vector2(3f, row.Rect.Size.Y)), accent);

                var textX = row.Rect.Position.X + 16f;
                var labelY = row.Detail is null ? row.Rect.Position.Y + 27f : row.Rect.Position.Y + 21f;
                var labelColor = row.Enabled ? AccentText : DisabledText;

                DrawString(_font, new Vector2(textX, labelY), row.Label,
                    HorizontalAlignment.Left, -1, 16, labelColor);

                if (row.Detail is not null)
                    DrawString(_font, new Vector2(textX, row.Rect.Position.Y + 37f), row.Detail,
                        HorizontalAlignment.Left, -1, 12, row.Enabled ? MutedText : DisabledText);

                if (row.Right is not null)
                    DrawRight(row.Right, row.Rect.End.X - 18f, row.Rect.Position.Y + 27f, 12,
                        row.Enabled ? MutedText : DisabledText);

                if (row.DeleteRect is { } delete)
                {
                    DrawRect(delete, new Color(0.55f, 0.16f, 0.16f, 0.75f));
                    DrawString(_font, new Vector2(delete.Position.X + 7f, delete.Position.Y + 19f), "×",
                        HorizontalAlignment.Left, -1, 16, AccentText);
                }
            }

            if (_screen == Screen.Pause)
                DrawTimeControls(layout.Panel);

            if (_screen == Screen.Search)
                DrawSearchBox(layout.Panel);
        }

        DrawString(_font, new Vector2(layout.Panel.Position.X + 28f, layout.Panel.End.Y - 22f), layout.Hint,
            HorizontalAlignment.Left, -1, 12, MutedText);

        DrawRight("M1 · simulation", layout.Panel.End.X - 28f, layout.Panel.End.Y - 22f, 11, DisabledText);
    }

    private void DrawRight(string text, float rightX, float y, int size, Color color)
    {
        var width = _font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        DrawString(_font, new Vector2(rightX - width, y), text, HorizontalAlignment.Left, -1, size, color);
    }

    private void DrawCentered(string text, float centerX, float y, int size, Color color)
    {
        var width = _font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        DrawString(_font, new Vector2(centerX - width * 0.5f, y), text, HorizontalAlignment.Left, -1, size, color);
    }

    public sealed record CargoRoute(Guid Id, string From, string To, string Status, string Detail, bool Risk, bool Completed);
    public Func<CargoRoute[]>? CargoProvider { get; set; }
    private CargoRoute[] _routes = [];

    public void RefreshFreight(Guid? focus = null)
    {
        _routes = CargoProvider?.Invoke() ?? [];
        if (focus != null && Array.FindIndex(_routes, r => r.Id == focus) is >= 0 and var index)
            _selected = MapBodies.Length + index;
        _selected = Math.Min(_selected, MapBodies.Length + _routes.Length - 1);
        QueueRedraw();
    }

    private float FreightHeight(Rect2 panel) =>
        51 * Math.Min(_routes.Length, Math.Clamp((int)(panel.Size.Y - 340) / 51, 1, 4));

    private Rect2 SystemMapArea(Rect2 panel)
        => new(
            panel.Position.X + 24f,
            panel.Position.Y + 92f,
            Mathf.Max(80f, panel.Size.X - 48f),
            Mathf.Max(80f, panel.Size.Y - 160f - FreightHeight(panel)));

    private static Vector2 SystemMapCenter(Rect2 area)
        => new(area.Position.X + area.Size.X * 0.5f, area.Position.Y + area.Size.Y * 0.56f);

    private static float MapScale(Rect2 area)
        => Mathf.Clamp(area.Size.X / 720f, 0.75f, 1.1f);

    private static Vector2 MapBodyPosition(MapBody body, Rect2 area)
    {
        var angle = Mathf.DegToRad(body.AngleDegrees);
        var orbit = new Vector2(
            Mathf.Cos(angle) * area.Size.X * body.Orbit,
            Mathf.Sin(angle) * area.Size.Y * body.Orbit * 0.55f);
        return SystemMapCenter(area) + orbit + body.Offset * MapScale(area);
    }

    private static Rect2 MapBodyRect(MapBody body, Rect2 area)
    {
        var position = MapBodyPosition(body, area);
        var size = Mathf.Max(body.Radius * 2f + 12f, 20f) * MapScale(area);
        return new Rect2(position.X - size * 0.5f, position.Y - size * 0.5f, size, size);
    }

    private void DrawSystemMap(Rect2 panel, IReadOnlyList<Row> rows)
    {
        var area = SystemMapArea(panel);
        DrawRect(area, new Color(0.025f, 0.035f, 0.055f, 0.95f));
        DrawRect(area, new Color(0.38f, 0.52f, 0.68f, 0.5f), filled: false, width: 1f);

        var center = SystemMapCenter(area);
        var scale = MapScale(area);
        var ringColor = new Color(0.52f, 0.66f, 0.82f, 0.14f);

        foreach (var orbit in MapOrbits)
        {
            var points = new Vector2[97];
            for (var i = 0; i < points.Length; i++)
            {
                var angle = i / (float)(points.Length - 1) * Mathf.Tau;
                points[i] = center + new Vector2(
                    Mathf.Cos(angle) * area.Size.X * orbit,
                    Mathf.Sin(angle) * area.Size.Y * orbit * 0.55f);
            }
            DrawPolyline(points, ringColor, 1f, true);
        }

        DrawCircle(center, 18f * scale, new Color(1f, 0.72f, 0.25f, 0.16f));
        DrawCircle(center, 12f * scale, WarmColor);
        DrawCentered("Sun", center.X, center.Y - 28f * scale, 12, WarmColor);

        DrawFreight(area, rows);
        for (var i = 0; i < Math.Min(rows.Count, MapBodies.Length); i++)
        {
            var body = MapBodies[i];
            var row = rows[i];
            var position = MapBodyPosition(body, area);
            var radius = body.Radius * scale;
            var fill = body.Ready
                ? body.Tint
                : new Color(body.Tint.R, body.Tint.G, body.Tint.B, 0.28f);

            if (row.Enabled && i == _selected)
                DrawCircle(position, radius + 6f * scale, InfoColor);
            else if (row.Enabled && row.Rect.HasPoint(_mouse))
                DrawCircle(position, radius + 4f * scale, WarmColor);

            DrawCircle(position, radius + 1.5f * scale, new Color(0f, 0f, 0f, 0.8f));
            DrawCircle(position, radius, fill);

            var isCurrent = string.Equals(body.Key, BodyKey, StringComparison.OrdinalIgnoreCase);
            var label = isCurrent && body.Ready ? $"{body.Name} · current" : body.Name;
            var labelColor = !body.Ready ? DisabledText : isCurrent ? WarmColor : AccentText;
            DrawCentered(label, position.X, position.Y - radius - 14f * scale,
                body.Ready ? 11 : 10, labelColor);

            if (body.Ready)
                DrawCentered("READY", position.X, position.Y + radius + 13f * scale, 9, ReadyColor);
        }
    }

    private void DrawFreight(Rect2 area, IReadOnlyList<Row> rows)
    {
        // Draw reciprocal traffic on opposite sides of the centre line.
        Vector2 At(string key) => MapBodyPosition(MapBodies.First(b => b.Key == key), area);
        for (var i = 0; i < _routes.Length; i++)
        {
            var route = _routes[i];
            var row = rows[MapBodies.Length + i];
            if (row.Rect.Size.Y == 0) continue;
            var active = _selected == MapBodies.Length + i || row.Rect.HasPoint(_mouse);
            var tint = route.Risk ? WarmColor : route.Completed ? MutedText :
                route.From is "mars" || route.From == "moon" && route.To == "earth" ? ReadyColor : InfoColor;
            var direction = (At(route.To) - At(route.From)).Normalized();
            var offset = direction.Orthogonal() * 5;
            var a = At(route.From) + direction * 11 + offset;
            var b = At(route.To) - direction * 11 + offset;
            var ink = active ? AccentText : tint;
            if (route.Completed) DrawDashedLine(a, b, ink, 1.5f, 4);
            else DrawLine(a, b, ink, active ? 3 : 1.5f, true);
            DrawLine(b, b - direction * 7 + offset, ink, 2);
            DrawLine(b, b - direction * 7 - offset, ink, 2);
            DrawRect(row.Rect, active ? HoverColor : RowColor);
            DrawRect(new Rect2(row.Rect.Position, new Vector2(3, row.Rect.Size.Y)), tint);
            DrawString(_font, row.Rect.Position + new Vector2(12, 19),
                $"{i + 1}/{_routes.Length}    {route.From.ToUpperInvariant()} → {route.To.ToUpperInvariant()}    {route.Status}",
                HorizontalAlignment.Left, row.Rect.Size.X - 24, 14, ink);
            DrawString(_font, row.Rect.Position + new Vector2(12, 38), route.Detail,
                HorizontalAlignment.Left, row.Rect.Size.X - 24, 12, AccentText);
        }
    }

    private Rect2 FreightRow(Rect2 panel, int index)
    {
        var visible = (int)FreightHeight(panel) / 51;
        var start = Math.Clamp(_selected - MapBodies.Length - visible + 1, 0, _routes.Length - visible);
        if (index < start || index >= start + visible) return default;
        var area = SystemMapArea(panel);
        return new Rect2(area.Position.X, area.End.Y + 6 + (index - start) * 51, area.Size.X, 47);
    }

    private static Rect2 OrbitalMapArea(Rect2 panel)
    {
        var width = Mathf.Min(panel.Size.X - 48f, (panel.Size.Y - 206f) * 2f);
        return new Rect2(panel.Position.X + (panel.Size.X - width) * 0.5f,
            panel.Position.Y + 92f, width, width * 0.5f);
    }

    private static Vector2 GroundPoint(Rect2 area, double latitudeDeg, double longitudeDeg)
        => new(area.Position.X + (float)((longitudeDeg + 180) / 360) * area.Size.X,
            area.Position.Y + (float)((90 - latitudeDeg) / 180) * area.Size.Y);

    private void DrawGroundSegment(Rect2 area, (double LatitudeDeg, double LongitudeDeg) first,
        (double LatitudeDeg, double LongitudeDeg) second, Color color, float width)
    {
        var a = GroundPoint(area, first.LatitudeDeg, first.LongitudeDeg);
        var b = GroundPoint(area, second.LatitudeDeg, second.LongitudeDeg);
        if (Mathf.Abs(a.X - b.X) < area.Size.X * 0.5f)
            DrawLine(a, b, color, width, true);
    }

    private void DrawOrbitalMap(Rect2 panel)
    {
        var area = OrbitalMapArea(panel);
        DrawRect(area, new Color(0.06f, 0.10f, 0.15f));
        if (OrbitalMapTextureProvider?.Invoke() is { } texture)
            DrawTextureRect(texture, area, false, new Color(0.68f, 0.72f, 0.76f));
        DrawRect(area, new Color(0.02f, 0.04f, 0.07f, 0.25f));
        var grid = new Color(0.75f, 0.86f, 0.98f, 0.24f);
        for (var longitude = -150; longitude <= 150; longitude += 30)
        {
            var x = GroundPoint(area, 0, longitude).X;
            DrawLine(new Vector2(x, area.Position.Y), new Vector2(x, area.End.Y), grid, 1f);
        }
        for (var latitude = -60; latitude <= 60; latitude += 30)
        {
            var y = GroundPoint(area, latitude, 0).Y;
            DrawLine(new Vector2(area.Position.X, y), new Vector2(area.End.X, y), grid, 1f);
            if (latitude != 0)
                DrawString(_font, new Vector2(area.Position.X + 5f, y - 3f),
                    $"{latitude:+#;-#}°", HorizontalAlignment.Left, -1, 10, AccentText);
        }
        DrawRect(area, new Color(0.7f, 0.8f, 0.9f, 0.65f), filled: false, width: 1f);

        var view = OrbitalMapProvider?.Invoke();
        if (view is null) return;
        var satellites = view.Satellites;
        var colors = new[] { InfoColor, ReadyColor, WarmColor,
            new Color(0.98f, 0.48f, 0.58f), new Color(0.80f, 0.70f, 1f) };
        var selected = satellites.Count == 0 ? -1 : _orbitalMapSelected % satellites.Count;
        // Keep the overview legible when a large constellation is deployed.
        var visible = Enumerable.Range(0, Math.Min(satellites.Count, 24)).ToList();
        if (selected >= 24) visible.Add(selected);
        foreach (var index in visible)
        {
            var satellite = satellites[index];
            var elapsed = view.GameHour - satellite.DeploymentGameHour;
            if (elapsed < 0) continue;
            var period = OrbitGeometry.PeriodHours(view.BodyKey, satellite.Slot.AltitudeKm);
            var tint = colors[index % colors.Length];
            var active = satellite.IsOperational(view.GameHour);
            var lineColor = new Color(tint.R, tint.G, tint.B,
                active ? index == selected ? 0.96f : 0.54f : 0.22f);
            var start = Math.Max(0, elapsed - period * 0.5);
            (double LatitudeDeg, double LongitudeDeg)? previous = null;
            for (var sample = 0; sample <= 180; sample++)
            {
                var at = start + sample * period * 2 / 180;
                var point = OrbitGeometry.SubSatellitePoint(satellite.Slot, at);
                if (previous is { } prior)
                    DrawGroundSegment(area, prior, point, lineColor,
                        index == selected ? 2.5f : 1.5f);
                previous = point;
            }
            var current = OrbitGeometry.SubSatellitePoint(satellite.Slot, elapsed);
            var marker = GroundPoint(area, current.LatitudeDeg, current.LongitudeDeg);
            DrawCircle(marker, index == selected ? 7f : 4f, new Color(0f, 0f, 0f, 0.85f));
            DrawCircle(marker, index == selected ? 5f : 3f, tint);
        }
        if (selected >= 0)
        {
            var satellite = satellites[selected];
            var elapsed = Math.Max(0, view.GameHour - satellite.DeploymentGameHour);
            var centre = OrbitGeometry.SubSatellitePoint(satellite.Slot, elapsed);
            var angularRadius = Math.Acos(Math.Clamp(view.RadiusKm /
                (view.RadiusKm + satellite.Slot.AltitudeKm), -1, 1));
            (double LatitudeDeg, double LongitudeDeg)? previous = null;
            for (var sample = 0; sample <= 96; sample++)
            {
                var bearing = sample * Math.Tau / 96;
                var latitude = centre.LatitudeDeg * Math.PI / 180;
                var longitude = centre.LongitudeDeg * Math.PI / 180;
                var targetLatitude = Math.Asin(Math.Sin(latitude) * Math.Cos(angularRadius)
                    + Math.Cos(latitude) * Math.Sin(angularRadius) * Math.Cos(bearing));
                var targetLongitude = longitude + Math.Atan2(
                    Math.Sin(bearing) * Math.Sin(angularRadius) * Math.Cos(latitude),
                    Math.Cos(angularRadius) - Math.Sin(latitude) * Math.Sin(targetLatitude));
                var point = (LatitudeDeg: targetLatitude * 180 / Math.PI,
                    LongitudeDeg: ((targetLongitude * 180 / Math.PI + 540) % 360) - 180);
                if (previous is { } prior)
                    DrawGroundSegment(area, prior, point, new Color(1f, 0.84f, 0.35f, 0.85f), 1.5f);
                previous = point;
            }
            var status = satellite.IsOperational(view.GameHour) ? "operational" : "inactive";
            DrawString(_font, new Vector2(area.Position.X, area.End.Y + 25f),
                $"{satellite.Name} · {status} · {satellite.Slot.AltitudeKm:0} km · " +
                $"inc {satellite.Slot.InclinationDeg:0.#}° · lat {centre.LatitudeDeg:0.#}° lon {centre.LongitudeDeg:0.#}°",
                HorizontalAlignment.Left, -1, 14, AccentText);
            DrawString(_font, new Vector2(area.Position.X, area.End.Y + 45f),
                $"{selected + 1}/{satellites.Count} · arrows select · coloured line: ground track · yellow: horizon footprint",
                HorizontalAlignment.Left, -1, 12, MutedText);
        }
        else
        {
            DrawString(_font, new Vector2(area.Position.X, area.End.Y + 25f),
                "No satellites deployed around this body yet.",
                HorizontalAlignment.Left, -1, 14, AccentText);
        }
        DrawRight($"{view.SourceCredit} · {view.Utc:yyyy-MM-dd HH:mm} UTC",
            area.End.X, area.End.Y + 65f, 11, MutedText);
    }

    public override void _Input(InputEvent @event)
    {
        if (!IsOpen)
            return;

        switch (@event)
        {
            case InputEventKey { Pressed: true, Echo: false } key:
                HandleKey(key);
                GetViewport().SetInputAsHandled();
                break;

            case InputEventKey { Pressed: false }:
                GetViewport().SetInputAsHandled();
                break;

            case InputEventMouseMotion motion:
                _mouse = motion.Position;
                if (_screen == Screen.Hardware)
                    _designer.HandleMotion(motion.Position);
                QueueRedraw();
                GetViewport().SetInputAsHandled();
                break;

            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } button:
                _mouse = button.Position;
                HandleClick(button.Position);
                GetViewport().SetInputAsHandled();
                break;

            case InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left }:
                if (_screen == Screen.Hardware)
                    _designer.ReleaseDrag();
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    private void HandleKey(InputEventKey key)
    {
        if (_screen == Screen.Pause && !key.CtrlPressed && !key.AltPressed && !key.ShiftPressed
            && TimeCommandFor(key.Keycode) is var timeCommand && timeCommand != ShellCommand.None)
        {
            Command?.Invoke(timeCommand, null);
            return;
        }
        if (_screen is Screen.ResourceAmount or Screen.MissionOrbitElement)
        {
            var missionElement = _screen == Screen.MissionOrbitElement;
            switch (key.Keycode)
            {
                case Key.Escape:
                    Back();
                    return;
                case Key.Enter or Key.KpEnter:
                    _selected = 1;
                    ActivateSelected();
                    return;
                case Key.Backspace:
                    if (missionElement && _missionOrbitEditInput.Length > 0)
                        _missionOrbitEditInput = _missionOrbitEditInput[..^1];
                    else if (!missionElement && _resourceInput.Length > 0)
                        _resourceInput = _resourceInput[..^1];
                    QueueRedraw();
                    return;
                case Key.V when key.CtrlPressed && missionElement && _missionOrbitEditField == "landing-hex":
                    var pasted = DisplayServer.ClipboardGet().Trim();
                    if (TryParseLandingHex(pasted, out _)) _missionOrbitEditInput = pasted;
                    QueueRedraw();
                    return;
            }

            var typed = (char)key.Unicode;
            var input = missionElement ? _missionOrbitEditInput : _resourceInput;
            if (!key.CtrlPressed && input.Length < 20
                && (char.IsAsciiDigit(typed) || typed is '.' or ','
                    || missionElement && _missionOrbitEditField == "landing-hex" && Uri.IsHexDigit(typed)))
            {
                if (missionElement) _missionOrbitEditInput += typed == ',' ? '.' : typed;
                else _resourceInput += typed == ',' ? '.' : typed;
                QueueRedraw();
            }
            return;
        }

        if (_screen == Screen.Search)
        {
            switch (key.Keycode)
            {
                case Key.Escape:
                    Back();
                    return;

                case Key.Enter or Key.KpEnter:
                    var text = _search.Trim();
                    if (text.Length == 0)
                        return;

                    var payload = text;
                    Close();
                    Command?.Invoke(ShellCommand.Search, payload);
                    return;

                case Key.Backspace:
                    if (_search.Length > 0)
                        _search = _search[..^1];
                    QueueRedraw();
                    return;
            }

            var unicode = key.Unicode;
            if (unicode is >= 32 and <= char.MaxValue && !char.IsControl((char)unicode)
                && !key.CtrlPressed && _search.Length < 48)
            {
                _search += (char)unicode;
                QueueRedraw();
            }

            return;
        }

        if (_screen == Screen.Hardware && _designer.HandleKey(key))
            return;

        switch (key.Keycode)
        {
            case Key.Escape:
                Back();
                return;

            case Key.Left or Key.Up when _screen == Screen.OrbitalMap:
                _orbitalMapSelected = Math.Max(0, _orbitalMapSelected - 1);
                QueueRedraw();
                return;

            case Key.Right or Key.Down when _screen == Screen.OrbitalMap:
                _orbitalMapSelected = Math.Min(
                    Math.Max(0, (OrbitalMapProvider?.Invoke().Satellites.Count ?? 1) - 1),
                    _orbitalMapSelected + 1);
                QueueRedraw();
                return;

            case Key.Up or Key.W or Key.Left:
                MoveSelection(-1);
                return;

            case Key.Down or Key.S or Key.Right:
                MoveSelection(1);
                return;

            case Key.M when _screen == Screen.SystemMap:
                Close();
                return;

            case Key.T when _screen == Screen.TechTree:
                Back();
                return;

            case Key.R when _screen == Screen.Fleet:
                Back();
                return;

            case Key.V when _screen == Screen.Move:
                Close();
                return;

            case Key.C when _screen == Screen.Missions:
                Back();
                return;

            case Key.X when _screen == Screen.Maintenance:
                Back();
                return;

            case Key.Enter or Key.KpEnter or Key.Space:
                ActivateSelected();
                return;

            case Key.F5 when _screen == Screen.Pause:
                Command?.Invoke(ShellCommand.SaveNow, null);
                return;

        }
    }

    private void HandleClick(Vector2 position, Layout? preparedLayout = null)
    {
        var layout = preparedLayout ?? BuildLayout();

        if (_screen == Screen.OrbitalMap && OrbitalMapProvider?.Invoke() is { } orbital)
        {
            var area = OrbitalMapArea(layout.Panel);
            var nearest = -1;
            var distance = 14f;
            for (var index = 0; index < orbital.Satellites.Count; index++)
            {
                var satellite = orbital.Satellites[index];
                var elapsed = orbital.GameHour - satellite.DeploymentGameHour;
                if (elapsed < 0) continue;
                var point = OrbitGeometry.SubSatellitePoint(satellite.Slot, elapsed);
                var marker = GroundPoint(area, point.LatitudeDeg, point.LongitudeDeg);
                var current = marker.DistanceTo(position);
                if (current >= distance) continue;
                distance = current;
                nearest = index;
            }
            if (nearest >= 0) _orbitalMapSelected = nearest;
            QueueRedraw();
            return;
        }

        if (_screen == Screen.Hardware && _designer.HandleClick(position, layout.Panel))
            return;

        for (var i = 0; i < layout.Rows.Count; i++)
        {
            var row = layout.Rows[i];

            if (row.DeleteRect is { } delete && delete.HasPoint(position))
            {
                if (row.Payload is not null)
                {
                    var slot = _slots.FirstOrDefault(s => s.Id == row.Payload);
                    if (slot is not null)
                    {
                        _pendingDelete = slot;
                        _screen = Screen.ConfirmDelete;
                        _selected = 0;
                        QueueRedraw();
                    }
                }

                return;
            }

            if (!row.Rect.HasPoint(position))
                continue;

            _selected = i;
            Activate(row);
            return;
        }

        var timeRects = TimeButtonRects(layout.Panel).ToList();
        var timeIndex = timeRects.FindIndex(rect => rect.HasPoint(position));

        if (_screen == Screen.Pause && timeIndex >= 0)
        {
            Command?.Invoke(TimeCommands[timeIndex], null);
            return;
        }
    }

    private void ActivateSelected()
    {
        var layout = BuildLayout();

        if (_selected < 0 || _selected >= layout.Rows.Count)
            return;

        Activate(layout.Rows[_selected]);
    }

    private void Activate(Row row)
    {
        if (row.DeleteRect is not null)
            return;

        if (!row.Enabled)
        {
            PushToast(row.DisabledReason ?? "not available yet");
            return;
        }

        switch (row.Command)
        {
            case ShellCommand.Continue:
            case ShellCommand.PlaySlot:
            case ShellCommand.DeleteSlot:
            case ShellCommand.SaveNow:
            case ShellCommand.OpenSaveFolder:
            case ShellCommand.MainMenu:
            case ShellCommand.Quit:
            case ShellCommand.FreightMap:
                ToggleSystemMap();
                return;
            case ShellCommand.OpenCargo:
            case ShellCommand.SwitchBody:
            case ShellCommand.UnlockTech:
            case ShellCommand.PurchaseRover:
            case ShellCommand.SelectRover:
            case ShellCommand.OpenArea:
            case ShellCommand.AcceptContract:
            case ShellCommand.DeliverContract:
            case ShellCommand.ClaimReward:
            case ShellCommand.ResolveEvent:
            case ShellCommand.StartRepair:
            case ShellCommand.ToggleVisualLod:
            case ShellCommand.AssembleRocket:
            case ShellCommand.DisassembleRocket:
            case ShellCommand.LaunchRocket:
            case ShellCommand.QueueMissionPart:
            case ShellCommand.AssembleMissionLauncher:
            case ShellCommand.IntegrateMissionPayload:
            case ShellCommand.LaunchOrbitalMission:
            case ShellCommand.LaunchLunarMission:
            case ShellCommand.FindMoonWindow:
            case ShellCommand.ToggleConstellationProgram:
                Command?.Invoke(row.Command, row.Payload);
                QueueRedraw();
                return;

            case ShellCommand.SetTestResource:
            case ShellCommand.GrantTestLauncher:
            case ShellCommand.QualifyEngine:
            case ShellCommand.ToggleProductionManager:
                Command?.Invoke(row.Command, row.Payload);
                if (row.Command == ShellCommand.SetTestResource) Back();
                return;

            case ShellCommand.InstallEngineTooling:
            case ShellCommand.QueueEngine:
                _confirmQueueCancellation = null;
                Command?.Invoke(row.Command, row.Payload);
                QueueRedraw();
                return;

            case ShellCommand.CancelEngineQueue:
                if (!Guid.TryParse(row.Payload, out var factoryId))
                    return;
                if (_confirmQueueCancellation == factoryId)
                {
                    _confirmQueueCancellation = null;
                    Command?.Invoke(row.Command, row.Payload);
                }
                else
                {
                    _confirmQueueCancellation = factoryId;
                }
                QueueRedraw();
                return;

            case ShellCommand.NewCampaign:
                if (_screen == Screen.Main)
                {
                    _screen = Screen.Scenarios;
                    _selected = 0;
                    QueueRedraw();
                    return;
                }
                Command?.Invoke(ShellCommand.NewCampaign, row.Payload);
                return;

            case ShellCommand.Search:
                _returnScreen = _screen;
                _screen = Screen.Search;
                _search = string.Empty;
                _selected = 0;
                QueueRedraw();
                return;
        }

        // Internal navigation is encoded with payload keywords.
        if (_screen == Screen.EnginePresets && row.Payload is { } preset && preset.StartsWith("preset:", StringComparison.Ordinal))
        {
            _designer.SetPreset(preset["preset:".Length..]);
            Back();
            return;
        }
        if (_screen == Screen.TestResources && row.Payload is { } resource
            && resource.StartsWith("resource:", StringComparison.Ordinal))
        {
            _resourceId = resource["resource:".Length..];
            _resourceInput = string.Empty;
            _screen = Screen.ResourceAmount;
            _selected = 1;
            QueueRedraw();
            return;
        }

        switch (row.Payload)
        {
            case "next-resource-page":
                _resourcePage++;
                _selected = 0;
                QueueRedraw();
                break;

            case "previous-resource-page":
                _resourcePage = Math.Max(0, _resourcePage - 1);
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:test-resources":
                _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
                _screen = Screen.TestResources;
                _resourcePage = 0;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:test-launchers":
                _screen = Screen.TestLaunchers;
                _selected = 0;
                QueueRedraw();
                break;

            case "next-factory":
                _factoryIndex = (_factoryIndex + 1) % Math.Max(1, FactoryViewProvider?.Invoke().Factories.Count ?? 0);
                _confirmQueueCancellation = null;
                QueueRedraw();
                break;

            case "release-design":
                var released = ReleaseDesign?.Invoke(_designer.Design);
                if (released != null && FactoryViewProvider?.Invoke() is { } factoryView)
                    _factoryPresetIndex = factoryView.Designs.ToList().IndexOf(released);
                QueueRedraw();
                return;
            case "next-flight":
                _historyIndex = (_historyIndex + 1) % Math.Max(1, FactoryViewProvider?.Invoke().History.Count ?? 0);
                QueueRedraw();
                return;
            case "next-factory-preset":
                _factoryPresetIndex = (_factoryPresetIndex + 1) % (FactoryViewProvider?.Invoke().Designs.Count ?? EnginePresetCatalogue.All.Count);
                _confirmQueueCancellation = null;
                QueueRedraw();
                break;

            case "next-rocket":
                _rocketIndex = (_rocketIndex + 1) % Math.Max(1, FactoryViewProvider?.Invoke().Rockets.Count ?? 0);
                QueueRedraw();
                break;

            case "screen:rockets":
                _screen = Screen.Rockets;
                _rocketIndex = 0;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:mission-control":
                OpenMissionControl();
                break;

            case "screen:orbit-map":
                OpenOrbitalMap();
                break;

            case "screen:mission-manufacturing":
                _screen = Screen.MissionManufacturing;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:mission-assembly":
                _screen = Screen.MissionAssembly;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:mission-flight":
                _screen = Screen.MissionFlight;
                _selected = 0;
                QueueRedraw();
                break;

            case "mission:engine":
                _missionEngineIndex = (_missionEngineIndex + 1) % EnginePresetCatalogue.All.Count;
                QueueRedraw();
                break;

            case "mission:tank":
                _missionTankIndex = (_missionTankIndex + 1) % MissionParts.Tanks.Count;
                QueueRedraw();
                break;

            case "mission:payload":
                _missionPayloadIndex = (_missionPayloadIndex + 1) % MissionParts.Payloads.Count;
                if (MissionParts.Payloads[_missionPayloadIndex].Kind != PayloadKind.Satellite)
                    _missionPayloadCount = 1;
                QueueRedraw();
                break;

            case "mission:payload-count":
                _missionPayloadCount = _missionPayloadCount switch
                {
                    1 => 2,
                    2 => 3,
                    3 => 4,
                    4 => 6,
                    6 => 8,
                    _ => 1,
                };
                QueueRedraw();
                break;

            case "mission:phase":
                _missionPhaseSeparationDeg = _missionPhaseSeparationDeg switch
                {
                    30 => 45,
                    45 => 60,
                    60 => 90,
                    90 => 120,
                    120 => 180,
                    _ => 30,
                };
                QueueRedraw();
                break;

            case "mission:stages":
                _missionStageCount = _missionStageCount % 3 + 1;
                QueueRedraw();
                break;

            case "mission:engines-per-stage":
                _missionEngineCount = _missionEngineCount == 8 ? 1 : _missionEngineCount * 2;
                QueueRedraw();
                break;

            case "mission:tanks-per-stage":
                _missionTankCount = _missionTankCount == 4 ? 1 : _missionTankCount * 2;
                QueueRedraw();
                break;

            case "mission:launcher":
                _missionLauncherIndex = (_missionLauncherIndex + 1) % Math.Max(1,
                    MissionControlProvider?.Invoke().Launchers.Count ?? 0);
                QueueRedraw();
                break;

            case "mission:contract":
                _missionContractIndex = (_missionContractIndex + 1) %
                    ((MissionControlProvider?.Invoke().Contracts.Count ?? 0) + 1);
                QueueRedraw();
                break;

            case "mission:orbit":
                _screen = Screen.MissionOrbit;
                _selected = 0;
                QueueRedraw();
                break;

            case "mission:orbit-preset":
                _missionOrbitProfile = (_missionOrbitProfile + 1) % 3;
                if (MissionControlProvider?.Invoke() is { } orbitView)
                    _missionOrbitOverrides.Remove(orbitView.BodyKey);
                QueueRedraw();
                break;

            case "mission:periapsis":
            case "mission:apoapsis":
            case "mission:inclination":
            case "mission:lunar-approach":
            case "mission:landing-hex":
            case "mission:transfer-hours":
            case "mission:lunar-apoapsis":
            case "mission:lunar-inclination":
                if (MissionControlProvider?.Invoke() is { } editView)
                {
                    var editTarget = CurrentMissionOrbit(editView);
                    _missionOrbitEditBody = editView.BodyKey;
                    _missionOrbitEditField = row.Payload!["mission:".Length..];
                    _missionOrbitEditInput = (_missionOrbitEditField switch
                    {
                        "periapsis" => editTarget.PeriapsisKm,
                        "apoapsis" => editTarget.ApoapsisKm,
                        "lunar-approach" => _missionLunarApproachAltitudeKm,
                        "transfer-hours" => _missionTransferHours,
                        "lunar-apoapsis" => _missionLunarApoapsisKm,
                        "lunar-inclination" => _missionLunarInclinationDeg,
                        _ => editTarget.InclinationDeg,
                    }).ToString("0.###", CultureInfo.InvariantCulture);
                    if (_missionOrbitEditField == "landing-hex")
                        _missionOrbitEditInput = _missionLandingHex?.ToString("x", CultureInfo.InvariantCulture) ?? "";
                    _screen = Screen.MissionOrbitElement;
                    _selected = 1;
                    QueueRedraw();
                }
                break;

            case "mission:apply-element":
                if (_missionOrbitEditField == "landing-hex")
                {
                    if (TryParseLandingHex(_missionOrbitEditInput, out var hex))
                    {
                        _missionLandingHex = hex;
                        _screen = Screen.MissionFlight;
                        QueueRedraw();
                    }
                    break;
                }
                if (double.TryParse(_missionOrbitEditInput, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var element)
                    && MissionControlProvider?.Invoke() is { } currentView
                    && currentView.BodyKey == _missionOrbitEditBody)
                {
                    if (_missionOrbitEditField == "lunar-approach")
                    {
                        if (currentView.BodyKey == KnownBodies.Earth && element is >= 10 and <= 60_000)
                        {
                            _missionLunarApproachAltitudeKm = element;
                            _screen = Screen.MissionFlight;
                            QueueRedraw();
                        }
                        break;
                    }
                    if (_missionOrbitEditField == "transfer-hours")
                    {
                        if (element == 0 || element is >= 24 and <= 240)
                        {
                            _missionTransferHours = element;
                            _screen = Screen.MissionFlight;
                            QueueRedraw();
                        }
                        break;
                    }
                    if (_missionOrbitEditField == "lunar-apoapsis")
                    {
                        _missionLunarApoapsisKm = element;
                        _screen = Screen.MissionOrbit;
                        QueueRedraw();
                        break;
                    }
                    if (_missionOrbitEditField == "lunar-inclination")
                    {
                        _missionLunarInclinationDeg = element;
                        _screen = Screen.MissionOrbit;
                        QueueRedraw();
                        break;
                    }
                    var current = CurrentMissionOrbit(currentView);
                    var updated = _missionOrbitEditField switch
                    {
                        "periapsis" => current with { PeriapsisKm = element },
                        "apoapsis" => current with { ApoapsisKm = element },
                        _ => current with { InclinationDeg = element },
                    };
                    if (updated.PeriapsisKm >= 0 && updated.ApoapsisKm >= updated.PeriapsisKm
                        && updated.InclinationDeg is >= 0 and <= 180)
                    {
                        _missionOrbitOverrides[currentView.BodyKey] = updated;
                        _screen = Screen.MissionOrbit;
                        QueueRedraw();
                    }
                }
                break;

            case "mission:target-area":
                var areaView = MissionControlProvider?.Invoke();
                _missionTargetAreaRegion = areaView?.LaunchRegion;
                _missionTargetAreaBodyKey = areaView?.BodyKey;
                QueueRedraw();
                break;

            case "mission:override":
                _missionOverride = !_missionOverride;
                QueueRedraw();
                break;

            case "mission:skip-replay":
                if (_lunarReplay is not null)
                    _missionReplaySeconds = LunarReplayDuration;
                else if (_missionReplay is { } replay)
                    _missionReplaySeconds = replay.Result.DurationSeconds;
                QueueRedraw();
                break;

            case "screen:slots":
                _returnScreen = _screen;
                _screen = Screen.Slots;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:settings":
                _returnScreen = _screen;
                _screen = Screen.Settings;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:tech":
                _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
                _screen = Screen.TechTree;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:fleet":
                _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
                _screen = Screen.Fleet;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:move":
                _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
                _screen = Screen.Move;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:missions":
                _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
                _screen = Screen.Missions;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:maintenance":
                _returnScreen = _screen == Screen.Pause ? Screen.Pause : Screen.Closed;
                _screen = Screen.Maintenance;
                _selected = 0;
                QueueRedraw();
                break;

            case "screen:hardware":
                OpenHardware();
                break;

            case "screen:main":
                _screen = Screen.Main;
                _selected = 0;
                QueueRedraw();
                break;

            case "close":
                Close();
                break;

            case "back":
                Back();
                break;
        }
    }

    private void Back()
    {
        switch (_screen)
        {
            case Screen.ConfirmDelete:
                _pendingDelete = null;
                _screen = Screen.Slots;
                break;

            case Screen.Slots:
            case Screen.Settings:
                _screen = _returnScreen;
                break;

            case Screen.Scenarios:
                _screen = Screen.Main;
                break;

            case Screen.Search:
                _search = string.Empty;
                _screen = _returnScreen;
                break;

            case Screen.TechTree:
            case Screen.Fleet:
            case Screen.Move:
            case Screen.Missions:
            case Screen.MissionControl:
            case Screen.OrbitalMap:
            case Screen.Maintenance:
            case Screen.Hardware:
            case Screen.TestResources:
                _screen = _returnScreen;
                break;

            case Screen.MissionManufacturing:
            case Screen.MissionAssembly:
            case Screen.MissionFlight:
                _screen = Screen.MissionControl;
                break;

            case Screen.MissionReplay:
                _screen = Screen.MissionFlight;
                break;

            case Screen.MissionOrbit:
                _screen = Screen.MissionFlight;
                break;

            case Screen.MissionOrbitElement:
                _screen = _missionOrbitEditField is "lunar-approach" or "landing-hex" or "transfer-hours"
                    ? Screen.MissionFlight : Screen.MissionOrbit;
                _missionOrbitEditInput = string.Empty;
                break;

            case Screen.ResourceAmount:
                _screen = Screen.TestResources;
                _resourceInput = string.Empty;
                break;

            case Screen.TestLaunchers:
                _screen = Screen.TestResources;
                break;

            case Screen.EnginePresets:
            case Screen.Factories:
                _screen = Screen.Hardware;
                _confirmQueueCancellation = null;
                break;

            case Screen.Rockets:
                _screen = Screen.Factories;
                break;

            case Screen.Pause:
                Close();
                return;

            case Screen.Main:
                return;

            default:
                Close();
                return;
        }

        _selected = 0;
        QueueRedraw();
    }

    private void MoveSelection(int direction)
    {
        var rows = BuildLayout().Rows;
        if (rows.Count == 0)
            return;

        var index = Math.Clamp(_selected, 0, rows.Count - 1);
        for (var step = 0; step < rows.Count; step++)
        {
            index = (index + direction + rows.Count) % rows.Count;
            if (rows[index].Enabled)
                break;
        }

        _selected = index;
        QueueRedraw();
    }

    private Layout BuildLayout(Vector2? viewportSize = null)
    {
        var size = viewportSize ?? GetViewportRect().Size;
        var width = _screen is Screen.Hardware or Screen.OrbitalMap or Screen.Maintenance
            ? Mathf.Min(1180f, size.X - 32f)
            : Mathf.Min(780f, size.X - 80f);

        var specs = new List<RowSpec>();
        string title;
        string? subtitle;
        string hint;
        var extraHeight = 0f;
        float? fixedHeight = null;

        switch (_screen)
        {
            case Screen.Main:
                title = "SPACE PROGRAM MANAGER";
                subtitle = $"{BodyLabel} campaign · construction shell";
                hint = "↑↓ select · Enter choose · Esc close";
                var last = FindLastSlot();
                var canContinue = last is { State: SlotState.Ok };
                specs.Add(new RowSpec(
                    last is null ? "Continue" : $"Continue · {last.Name}",
                    last is null ? "No campaign to continue yet" : Detail(last),
                    null,
                    canContinue,
                    ShellCommand.Continue,
                    last?.Id,
                    false,
                    last?.Problem ?? "Start a new campaign first"));
                specs.Add(new RowSpec("New campaign", "Choose a starting scenario", null,
                    true, ShellCommand.NewCampaign, null));
                specs.Add(new RowSpec("Load campaign", _slots.Count == 0 ? "No slots yet" : $"{_slots.Count} slot(s)",
                    null, true, ShellCommand.None, "screen:slots"));
                specs.Add(new RowSpec("Settings", "Save root and keybinds", null,
                    true, ShellCommand.None, "screen:settings"));
                specs.Add(new RowSpec("Quit", null, null, true, ShellCommand.Quit, null));
                break;

            case Screen.Scenarios:
                title = "STARTING SCENARIO";
                subtitle = "The scenario sets the campaign calendar and initial conditions";
                hint = "Choose 1946 · Esc back";
                foreach (var scenario in StartingScenarios.All)
                    specs.Add(new RowSpec(scenario.Name,
                        scenario.Available ? "1 January 1946 · founding campaign" : "Coming later",
                        scenario.Available ? "ready" : "locked", scenario.Available,
                        ShellCommand.NewCampaign, scenario.Id, false,
                        "This starting scenario is not available yet"));
                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.Slots:
                title = "LOAD CAMPAIGN";
                subtitle = _slots.Count == 0 ? "No campaigns yet" : "Newest first";
                hint = "Click a slot to play · × deletes · Esc back";
                if (_slots.Count == 0)
                {
                    specs.Add(new RowSpec("No campaigns yet", "Use New campaign on the main menu", null,
                        false, ShellCommand.None, null));
                }
                else
                {
                    foreach (var slot in _slots.Take(8))
                    {
                        specs.Add(new RowSpec(slot.Name, Detail(slot), Badge(slot),
                            slot.State == SlotState.Ok, ShellCommand.PlaySlot, slot.Id,
                            true, slot.Problem));
                    }
                }

                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.Settings:
                title = "SETTINGS";
                subtitle = "Preferences live outside any campaign";
                hint = "Esc back";
                specs.Add(new RowSpec("Save root", SaveRootLine(), null, false, ShellCommand.None, null));
                specs.Add(new RowSpec("Open save folder", "Reveal slots on disk", null,
                    true, ShellCommand.OpenSaveFolder, null));
                specs.Add(new RowSpec("Relief exaggeration", "Change in the colony view with [ and ]", null,
                    false, ShellCommand.None, null));
                specs.Add(new RowSpec(
                    "Visual LOD preview",
                    VisualLodEnabled
                        ? "Explore baked biomes · click to lock focus · Enter opens area"
                        : "Keeps the normal globe, area and region views unchanged",
                    VisualLodEnabled ? "ON" : "OFF",
                    true, ShellCommand.ToggleVisualLod, null));
                specs.Add(new RowSpec("Keybinds",
                    "1–5 time · Tab overlays · Esc menu · Backspace previous view · Del remove · F5 save", null,
                    false, ShellCommand.None, null));
                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.Pause:
                title = "PAUSED";
                subtitle = "Choose a time speed for when you resume";
                hint = "Esc resume · F5 save";
                specs.Add(new RowSpec("Resume", null, "Esc", true, ShellCommand.None, "close"));
                specs.Add(new RowSpec("Save now", "Campaign is also autosaved on every change", "F5",
                    true, ShellCommand.SaveNow, null));
                specs.Add(new RowSpec("Test resources", "Sandbox override · directly changes this campaign save", "I",
                    true, ShellCommand.None, "screen:test-resources"));
                specs.Add(new RowSpec("Tech tree", "Spend science points on new technology", "T",
                    true, ShellCommand.None, "screen:tech"));
                specs.Add(new RowSpec("Rover fleet", "Buy rovers and inspect cross-region trips", "R",
                    true, ShellCommand.None, "screen:fleet"));
                specs.Add(new RowSpec("Move unit", "Choose a rover/barge, then click its destination", "V",
                    true, ShellCommand.None, "screen:move"));
                specs.Add(new RowSpec("Missions", "Accept contracts, deliver cargo and answer events", "C",
                    true, ShellCommand.None, "screen:missions"));
                specs.Add(new RowSpec("Flight control", "Manufacture parts, assemble launchers and plan orbital missions", null,
                    true, ShellCommand.None, "screen:mission-control"));
                specs.Add(new RowSpec("Maintenance", "Repair damaged installations", "X",
                    true, ShellCommand.None, "screen:maintenance"));
                specs.Add(new RowSpec("Hardware designer", "Design engines and solid motors on the test stand", "H",
                    true, ShellCommand.None, "screen:hardware"));
                specs.Add(new RowSpec("Load campaign", "Switch slot and reload the scene", null,
                    true, ShellCommand.None, "screen:slots"));
                specs.Add(new RowSpec("Settings", null, null, true, ShellCommand.None, "screen:settings"));
                specs.Add(new RowSpec("Main menu", "Return to the front end", null,
                    true, ShellCommand.MainMenu, null));
                specs.Add(new RowSpec("Quit", null, null, true, ShellCommand.Quit, null));
                extraHeight = 54f;
                break;

            case Screen.ConfirmDelete:
                title = "DELETE CAMPAIGN";
                subtitle = _pendingDelete is null
                    ? null
                    : $"{_pendingDelete.Name} · {Detail(_pendingDelete)}";
                hint = "This removes the slot directory; it cannot be undone";
                specs.Add(new RowSpec("Delete permanently", null, null, true,
                    ShellCommand.DeleteSlot, _pendingDelete?.Id));
                specs.Add(new RowSpec("Cancel", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.Search:
                title = BodyKey == "earth" ? "FIND CITY OR REGION" : "GO TO REGION";
                subtitle = BodyKey == "earth" ? "City name or decimal H3 index" : "Region or fine-hex H3 index (decimal)";
                hint = "Enter jump · Esc cancel";
                break;

            case Screen.SystemMap:
                title = "SOLAR SYSTEM MAP";
                subtitle = $"Current: {BodyLabel} · ready bakes: {string.Join(", ", MapBodies.Where(b => b.Ready).Select(b => b.Name))}";
                hint = "←→ select body or flight · Enter open · M/Esc close · amber indicates a delay or shortage";
                fixedHeight = 680f;
                foreach (var body in MapBodies)
                {
                    specs.Add(new RowSpec(
                        body.Name,
                        null,
                        body.Ready ? "ready" : "not baked",
                        body.Ready,
                        ShellCommand.SwitchBody,
                        body.Key,
                        false,
                        $"{body.Name} has no baked terrain yet"));
                }
                foreach (var route in _routes)
                    specs.Add(new RowSpec(route.Status, route.Detail, null, true, ShellCommand.OpenCargo, route.Id.ToString()));
                break;

            case Screen.OrbitalMap:
                title = $"{BodyLabel.ToUpperInvariant()} · ORBIT MAP";
                subtitle = "Surface map · live satellite ground tracks and horizon footprint";
                hint = "←→ select satellite · click marker · Esc back";
                fixedHeight = 760f;
                break;

            case Screen.TechTree:
                var techView = CurrentTechView();
                title = "TECH TREE";
                subtitle = $"Science available: {techView.SciencePoints:0.#} · research is immediate";
                hint = "↑↓ select · Enter research · T/Esc close";
                foreach (var tech in TechCatalogue.All)
                {
                    var unlocked = techView.UnlockedTechs.Contains(tech.Id);
                    var missing = tech.Prerequisites
                        .Where(id => !techView.UnlockedTechs.Contains(id))
                        .ToList();
                    var ready = techView.SciencePoints + 1e-9 >= tech.ScienceCost;

                    string right;
                    string? reason;
                    if (unlocked)
                    {
                        right = "researched";
                        reason = $"{tech.DisplayName} is already researched";
                    }
                    else if (missing.Count > 0)
                    {
                        right = $"needs {string.Join(", ", MissingTechNames(missing))}";
                        reason = right;
                    }
                    else
                    {
                        right = $"{tech.ScienceCost:0.#} science";
                        reason = $"need {tech.ScienceCost:0.#} science";
                    }

                    specs.Add(new RowSpec(
                        tech.DisplayName,
                        TechDetail(tech, techView),
                        right,
                        !unlocked && missing.Count == 0 && ready,
                        ShellCommand.UnlockTech,
                        tech.Id,
                        false,
                        reason));
                }
                break;

            case Screen.Fleet:
                var fleet = CurrentFleetView();
                var garage = fleet.GarageReady
                    ? $"garage {fleet.Stationed}/{fleet.Capacity}"
                    : "no garage";
                var port = fleet.PortReady
                    ? $"port {fleet.PortStationed}/{fleet.PortCapacity}"
                    : "no port";
                title = "FLEET";
                subtitle = $"Region {fleet.RegionIndex} · {garage} · {port} · {fleet.Rovers.Count} unit(s)";
                hint = "R/Esc close · use Move unit (V) to dispatch";
                specs.Add(new RowSpec("Open area operations",
                    "Show tracks and inspect destinations", "A",
                    true, ShellCommand.OpenArea, null));
                specs.Add(new RowSpec("Move unit",
                    "Choose a rover/barge, then click a destination region", "V",
                    true, ShellCommand.None, "screen:move"));

                foreach (var model in RoverCatalogue.All)
                {
                    if (model == RoverCatalogue.Amphibian && !fleet.Hydrology) continue;
                    var waterborne = model.TerrainMode == TerrainMode.Waterborne;
                    var ready = waterborne ? fleet.PortReady : fleet.GarageReady;
                    var capacity = waterborne ? fleet.PortCapacity : fleet.Capacity;
                    var stationed = waterborne ? fleet.PortStationed : fleet.Stationed;
                    var facility = waterborne ? "port" : "garage";
                    var building = waterborne ? "Barge Port" : "Rover Garage";
                    specs.Add(new RowSpec(
                        $"Purchase {model.DisplayName}",
                        $"{model.Cost.GetValueOrDefault("credits"):N0} cr · " +
                        $"{model.Cost.GetValueOrDefault("metals"):0.#} metals · " +
                        $"{model.Cost.GetValueOrDefault("electronics"):0.#} electronics · {model.TerrainMode.ToString().ToLowerInvariant()}",
                        ready && stationed < capacity ? facility : "unavailable",
                        ready && stationed < capacity,
                        ShellCommand.PurchaseRover,
                        model.Id,
                        false,
                        ready
                            ? $"{facility} is full"
                            : $"build and finish a {building} in this region first"));
                }

                foreach (var rover in fleet.Rovers.Take(8))
                {
                    specs.Add(new RowSpec(
                        rover.Name,
                        $"{rover.Detail} · {rover.Terrain.ToLowerInvariant()}",
                        rover.Right,
                        rover.Available,
                        ShellCommand.SelectRover,
                        rover.Id,
                        false,
                        $"{rover.Name} is unavailable ({rover.Status})"));
                }

                if (fleet.Rovers.Count > 8)
                {
                    specs.Add(new RowSpec(
                        $"+ {fleet.Rovers.Count - 8} more unit(s)",
                        "Fleets above eight need a wider display",
                        null,
                        false,
                        ShellCommand.None,
                        null));
                }

                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "close"));
                break;

            case Screen.Move:
                var movable = CurrentFleetView();
                title = "MOVE UNIT";
                subtitle = $"Region {movable.RegionIndex} · {movable.Rovers.Count} unit(s) · " +
                           $"{movable.Rovers.Count(rover => rover.Available)} ready";
                hint = "Click a ready unit, then LMB a region in area view · V/Esc close";

                if (movable.Rovers.Count == 0)
                {
                    specs.Add(new RowSpec("No units yet", "Buy a rover or barge in the fleet screen", null,
                        false, ShellCommand.None, null));
                }

                foreach (var rover in movable.Rovers.Take(12))
                {
                    specs.Add(new RowSpec(
                        rover.Name,
                        $"{rover.Detail} · {rover.Terrain.ToLowerInvariant()}",
                        rover.Right,
                        rover.Available,
                        ShellCommand.SelectRover,
                        rover.Id,
                        false,
                        $"{rover.Name} is unavailable ({rover.Status})"));
                }

                if (movable.Rovers.Count > 12)
                {
                    specs.Add(new RowSpec(
                        $"+ {movable.Rovers.Count - 12} more unit(s)",
                        "Fleets above twelve need a wider display",
                        null, false, ShellCommand.None, null));
                }

                specs.Add(new RowSpec("Open area operations",
                    "Inspect tracks and destination regions without arming a unit", "A",
                    true, ShellCommand.OpenArea, null));
                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "close"));
                break;

            case Screen.Missions:
                var missions = CurrentMissionsView();
                title = "MISSIONS";
                subtitle = $"{missions.Credits:N0} cr · {missions.Science:0.#} science · partial delivery pays proportionally";
                hint = "↑↓ select · Enter act · C/Esc close";

                if (missions.Events.Count == 0)
                {
                    specs.Add(new RowSpec("No pending events", "Telemetry is quiet", null,
                        false, ShellCommand.None, null));
                }

                foreach (var item in missions.Events.Take(1))
                {
                    specs.Add(new RowSpec(item.DisplayName, item.Description, "event",
                        false, ShellCommand.None, null));
                    foreach (var choice in item.Choices)
                    {
                        specs.Add(new RowSpec(choice.Label, choice.Detail, null,
                            true, ShellCommand.ResolveEvent, choice.Payload));
                    }
                }

                if (missions.Events.Count > 1)
                {
                    specs.Add(new RowSpec($"+ {missions.Events.Count - 1} more event(s)",
                        "Resolve the first one to see the next", null,
                        false, ShellCommand.None, null));
                }

                specs.Add(new RowSpec("CONTRACTS — OFFERS", null, null, false, ShellCommand.None, null));
                if (missions.Offers.Count == 0)
                {
                    specs.Add(new RowSpec("No new offers", "Every contract is already on the books", null,
                        false, ShellCommand.None, null));
                }

                foreach (var offer in missions.Offers.Take(2))
                {
                    specs.Add(new RowSpec(offer.DisplayName, offer.Detail, offer.Right,
                        offer.Available, ShellCommand.AcceptContract, offer.DefId,
                        false, offer.DisabledReason));
                }

                if (missions.Offers.Count > 2)
                {
                    specs.Add(new RowSpec($"+ {missions.Offers.Count - 2} more offer(s)",
                        "Accept current work to see the next", null,
                        false, ShellCommand.None, null));
                }

                specs.Add(new RowSpec("CONTRACTS — ACTIVE", null, null, false, ShellCommand.None, null));
                if (missions.Active.Count == 0)
                {
                    specs.Add(new RowSpec("No active contracts", "Accept an offer above", null,
                        false, ShellCommand.None, null));
                }

                foreach (var active in missions.Active.Take(2))
                {
                    specs.Add(new RowSpec(active.DisplayName, active.Detail, active.Right,
                        active.Deliverable, ShellCommand.DeliverContract, active.Id,
                        false, "nothing left to deliver or no stock available"));
                    if (active.Claimable)
                    {
                        specs.Add(new RowSpec("Settle and claim",
                            "Claim completed order or settle early; partial delivery reduces payout", null,
                            true, ShellCommand.ClaimReward, active.Id));
                    }
                }

                if (missions.Active.Count > 2)
                {
                    specs.Add(new RowSpec($"+ {missions.Active.Count - 2} more contract(s)",
                        "More space is needed for the full list", null,
                        false, ShellCommand.None, null));
                }

                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "close"));
                break;

            case Screen.Maintenance:
                var maintenance = CurrentMaintenanceView();
                title = "MAINTENANCE";
                subtitle = $"{maintenance.Credits:N0} cr · repairs finish in game time";
                hint = "↑↓ select · Enter start repair · X/Esc close";

                if (maintenance.Rows.Count == 0)
                {
                    specs.Add(new RowSpec("No open failures", "All installations are healthy", null,
                        false, ShellCommand.None, null));
                }

                foreach (var row in maintenance.Rows.Take(8))
                {
                    specs.Add(new RowSpec(row.DisplayName, row.Detail, row.Right,
                        row.Repairable, ShellCommand.StartRepair, row.Payload,
                        false, row.Repairable ? null : row.Detail));
                }

                if (maintenance.Rows.Count > 8)
                {
                    specs.Add(new RowSpec($"+ {maintenance.Rows.Count - 8} more issue(s)",
                        "Resolve the first issues to see the rest", null,
                        false, ShellCommand.None, null));
                }

                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "close"));
                break;

            case Screen.Hardware:
                title = "HARDWARE DESIGNER · TEST STAND";
                subtitle = _designer.HistoricalPreset is { } preset
                    ? $"Base preset: {preset.Name} · {_designer.Design.ChamberCount} chamber(s)" +
                      (preset.Stylized ? " · stylized game model" : " · transient test stand")
                    : "Transient design and TEST runs · catalogue production under Factories";
                hint = "↑↓ select · ←/→ adjust · # exact entry · C curve · T test · Enter edit/cycle · Esc back";
                fixedHeight = Mathf.Min(840f, size.Y - 20f);
                break;

            case Screen.EnginePresets:
                title = "1940s ENGINE PRESETS";
                subtitle = "Load a ready-made design into the transient test stand";
                hint = "↑↓ select · Enter load · Esc back";
                foreach (var engine in EnginePresetCatalogue.All)
                    specs.Add(new RowSpec(engine.Name, engine.Stylized ? "Stylized game model" : engine.Design.Architecture.ToString(),
                        null, true, ShellCommand.None, $"preset:{engine.Id}"));
                specs.Add(new RowSpec("Sandbox defaults", null, null, true, ShellCommand.None, "preset:pressure-fed"));
                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.Factories:
                title = "ENGINE FACTORIES";
                subtitle = "Current region · production runs after you return to the map and unpause time";
                hint = "↑↓ select · Enter choose · Esc back";
                BuildFactoryRows(specs);
                break;

            case Screen.Rockets:
                title = "TEST ROCKETS";
                subtitle = "Single-stage vertical flights · mass and drag are simplified";
                hint = "↑↓ select · Enter choose · Esc back";
                BuildRocketRows(specs);
                break;

            case Screen.MissionControl:
                title = "FLIGHT CONTROL";
                subtitle = $"{BodyLabel} · agency mission operations";
                hint = "Choose an operation · Esc back";
                var mission = MissionControlProvider?.Invoke();
                specs.Add(new RowSpec("Manufacturing", "Produce tanks and uncrewed payloads at a local factory",
                    mission?.HasFactory == true ? "factory ready  ›" : "factory required  ›",
                    true, ShellCommand.None, "screen:mission-manufacturing"));
                specs.Add(new RowSpec("Vehicle assembly", "Use finished engines and tanks; integrate payload later",
                    $"{mission?.Launchers.Count ?? 0} in hangar  ›", true,
                    ShellCommand.None, "screen:mission-assembly"));
                specs.Add(new RowSpec("Plan orbital flight", "Select a target orbit and operational launch region",
                    mission?.HasPad == true ? "pad ready  ›" : "pad required  ›",
                    true, ShellCommand.None, "screen:mission-flight"));
                specs.Add(new RowSpec("Space freight", "Follow cargo, inspect shortages and recover flights",
                    "system map  ›", true, ShellCommand.FreightMap, null));
                specs.Add(new RowSpec("Orbital map", "Ground tracks and coverage over this body's surface",
                    "view map  ›", true, ShellCommand.None, "screen:orbit-map"));
                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.MissionManufacturing:
                title = "MISSION PARTS";
                subtitle = "Paid local FIFO production · active factory required";
                hint = "Choose part · Enter queue · Esc back";
                BuildMissionManufacturingRows(specs);
                break;

            case Screen.MissionAssembly:
                title = "LAUNCHER ASSEMBLY";
                subtitle = "Finished engines and tanks are consumed on assembly";
                hint = "Cycle parts and stage counts · Esc back";
                BuildMissionAssemblyRows(specs);
                break;

            case Screen.MissionFlight:
                title = "ORBITAL FLIGHT PLAN";
                subtitle = $"{BodyLabel} · automated flight from the active launch region";
                hint = "Inspect budget · launch · Esc back";
                BuildMissionFlightRows(specs);
                break;

            case Screen.MissionOrbit:
                title = "TARGET ORBIT";
                subtitle = $"{BodyLabel} · kilometres above mean surface";
                hint = "Choose a preset or edit each element · Esc back";
                BuildMissionOrbitRows(specs);
                break;

            case Screen.MissionOrbitElement:
                title = $"SET {_missionOrbitEditField.ToUpperInvariant()}";
                subtitle = _missionOrbitEditField == "lunar-approach"
                    ? "Closest lunar approach · kilometres above surface"
                    : $"{BodyLabel} target orbit";
                hint = "Type a number · Backspace erase · Enter save · Esc cancel";
                var elementValid = double.TryParse(_missionOrbitEditInput,
                    NumberStyles.Float, CultureInfo.InvariantCulture, out var elementValue)
                    && double.IsFinite(elementValue) && elementValue >= 0
                    && elementValue <= (_missionOrbitEditField == "inclination" ? 180 : 100_000)
                    && (_missionOrbitEditField != "lunar-approach" || elementValue is >= 10 and <= 60_000);
                if (_missionOrbitEditField == "landing-hex")
                {
                    subtitle = "Copy the fine H3 index shown in a Moon site view";
                    elementValid = TryParseLandingHex(_missionOrbitEditInput, out _);
                }
                if (_missionOrbitEditField == "transfer-hours")
                {
                    subtitle = "Time from TLI to planned lunar arrival";
                    elementValid &= elementValue == 0 || elementValue is >= 24 and <= 240;
                }
                if (_missionOrbitEditField == "lunar-apoapsis")
                {
                    subtitle = "Lunar apoapsis in kilometres · 0 for circular capture";
                    elementValid &= elementValue == 0 || elementValue is >= 10 and <= 60_000
                        && elementValue >= _missionLunarApproachAltitudeKm;
                }
                if (_missionOrbitEditField == "lunar-inclination")
                {
                    subtitle = "Lunar inclination in degrees · 181 to keep the encounter plane";
                    elementValid &= elementValue is >= 0 and <= 180 or 181;
                }
                if (elementValid && MissionControlProvider?.Invoke() is { } elementView)
                {
                    var elementTarget = CurrentMissionOrbit(elementView);
                    elementValid = _missionOrbitEditField switch
                    {
                        "periapsis" => elementValue <= elementTarget.ApoapsisKm,
                        "apoapsis" => elementValue >= elementTarget.PeriapsisKm,
                        _ => true,
                    };
                }
                specs.Add(new RowSpec("New value", _missionOrbitEditField switch
                    { "inclination" or "lunar-inclination" => "degrees", "landing-hex" => "H3 hexadecimal", "transfer-hours" => "hours", _ => "kilometres" },
                    _missionOrbitEditInput.Length == 0 ? "_" : _missionOrbitEditInput,
                    false, ShellCommand.None, null));
                specs.Add(new RowSpec("Apply element", _missionOrbitEditField switch
                    { "lunar-approach" => "Approach altitude must be 10–60,000 km",
                      "landing-hex" => "Enter a valid Moon fine hex",
                      "transfer-hours" => "24–240 hours, or 0 for automatic", _ => "Periapsis must not exceed apoapsis" },
                    null, elementValid, ShellCommand.None, "mission:apply-element",
                    false, "Enter a valid value; periapsis must not exceed apoapsis"));
                specs.Add(new RowSpec("Cancel", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.MissionReplay:
                title = "FLIGHT TELEMETRY";
                subtitle = "Recorded trajectory · playback does not change the result";
                hint = "Watch or skip · Esc returns to flight control";
                BuildMissionReplayRows(specs);
                break;

            case Screen.TestResources:
                title = "TEST RESOURCES";
                subtitle = "Sandbox override · saved immediately · not earned through gameplay";
                hint = "↑↓ choose · Enter edit · Esc back";
                var resources = TestResourcesProvider?.Invoke() ?? Array.Empty<TestResourceRow>();
                const int pageSize = 7;
                var pages = Math.Max(1, (resources.Count + pageSize - 1) / pageSize);
                _resourcePage = Math.Clamp(_resourcePage, 0, pages - 1);
                foreach (var resource in resources.Skip(_resourcePage * pageSize).Take(pageSize))
                    specs.Add(new RowSpec(resource.Id, null, $"{resource.Amount:N2}  ›",
                        true, ShellCommand.None, $"resource:{resource.Id}"));
                if (_resourcePage > 0)
                    specs.Add(new RowSpec("Previous page", null, null, true, ShellCommand.None, "previous-resource-page"));
                if (_resourcePage + 1 < pages)
                    specs.Add(new RowSpec("Next page", null, $"{_resourcePage + 1}/{pages}  ›",
                        true, ShellCommand.None, "next-resource-page"));
                specs.Add(new RowSpec("Ready test launchers", "Add a complete rocket and payload to this body",
                    "Open  ›", true, ShellCommand.None, "screen:test-launchers"));
                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.TestLaunchers:
                title = "TEST LAUNCHERS";
                subtitle = "Sandbox vehicles · no parts or credits consumed · saved immediately";
                hint = "Choose a launcher · Flight Control opens with it selected";
                foreach (var testPreset in TestLauncherCatalogue.ForBody(BodyKey))
                    specs.Add(new RowSpec(testPreset.Name, testPreset.Description,
                        $"{testPreset.Stages.Count} stages  ›", true,
                        ShellCommand.GrantTestLauncher, testPreset.Id));
                specs.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
                break;

            case Screen.ResourceAmount:
                title = $"SET {_resourceId.ToUpperInvariant()}";
                subtitle = $"Current: {(TestResourcesProvider?.Invoke().FirstOrDefault(item => item.Id == _resourceId)?.Amount ?? 0):N2}";
                hint = "Type a non-negative number · Backspace erase · Enter save · Esc cancel";
                var valid = double.TryParse(_resourceInput, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    && double.IsFinite(value) && value >= 0 && value <= CampaignState.MaxTestResourceAmount;
                specs.Add(new RowSpec("New amount", "Use a decimal point or comma; 0 is allowed",
                    _resourceInput.Length == 0 ? "_" : _resourceInput, false, ShellCommand.None, null));
                specs.Add(new RowSpec("Apply test override", "Persist immediately in this campaign slot", null,
                    valid, ShellCommand.SetTestResource, $"{_resourceId}|{_resourceInput}",
                    false, "Enter a number between 0 and 1,000,000,000,000"));
                specs.Add(new RowSpec("Cancel", null, null, true, ShellCommand.None, "back"));
                break;

            default:
                title = string.Empty;
                subtitle = null;
                hint = string.Empty;
                break;
        }

        var height = fixedHeight ?? 92f + specs.Count * RowHeight + FooterHeight + extraHeight;
        height = Mathf.Min(height, size.Y - 60f);
        var panel = new Rect2(
            Mathf.Round((size.X - width) * 0.5f),
            Mathf.Round((size.Y - height) * 0.5f),
            width,
            height);

        var rows = new List<Row>(specs.Count);
        var y = panel.Position.Y + 86f;

        for (var i = 0; i < specs.Count; i++)
        {
            var spec = specs[i];
            var rect = _screen == Screen.SystemMap
                ? i < MapBodies.Length ? MapBodyRect(MapBodies[i], SystemMapArea(panel))
                    : FreightRow(panel, i - MapBodies.Length)
                : new Rect2(panel.Position.X + 24f, y, panel.Size.X - 48f, RowHeight - 6f);
            Rect2? delete = null;

            if (spec.ShowDelete)
                delete = new Rect2(rect.End.X - 34f, rect.Position.Y + 8f, 26f, 26f);

            rows.Add(new Row
            {
                Label = spec.Label,
                Detail = spec.Detail,
                Right = spec.Right,
                Rect = rect,
                Enabled = spec.Enabled,
                Command = spec.Command,
                Payload = spec.Payload,
                DeleteRect = delete,
                DisabledReason = spec.DisabledReason,
                Accent = spec.Enabled ? null : DisabledText,
            });

            y += RowHeight;
        }

        return new Layout(panel, title, subtitle, hint, rows);
    }

    private void BuildFactoryRows(List<RowSpec> rows)
    {
        var view = FactoryViewProvider?.Invoke();
        var designs = view?.Designs ?? EnginePresetCatalogue.All;
        var preset = designs[_factoryPresetIndex % designs.Count];
        var factory = view is { Factories.Count: > 0 } ? view.Factories[_factoryIndex % view.Factories.Count] : null;

        rows.Add(new RowSpec(factory is null ? "No engine factory at this site" : "Engine Factory",
            factory is null ? "Place one from the Production catalogue in a site." : $"{factory.Site} · {factory.Status}",
            factory is null ? null : $"{_factoryIndex % view!.Factories.Count + 1}/{view.Factories.Count}  ›",
            view is { Factories.Count: > 1 }, ShellCommand.None, "next-factory"));

        rows.Add(new RowSpec($"Design: {preset.Name}", $"{preset.Credits:N0} cr · {preset.Metals} metals · {preset.Hours} h",
            "Change  ›", true, ShellCommand.None, "next-factory-preset"));
        rows.Add(new RowSpec("Release designer snapshot", "Select an immutable revision of the current engine for production.",
            null, true, ShellCommand.None, "release-design"));
        var toolingCost = CampaignState.ToolingCost(preset);
        var matchingTooling = factory?.ToolingPresetId == preset.Id;
        rows.Add(new RowSpec(matchingTooling ? "Tooling installed" : "Install tooling",
            matchingTooling
                ? $"{factory!.CompletedWithTooling}/{EngineFactoryState.LearningUnits} units learned · next {CampaignState.ProductionHours(preset, factory.CompletedWithTooling):0.##} h"
                : $"{toolingCost.Credits:N0} cr · {toolingCost.Metals} metals · retains half of experience (rounded down)",
            null, factory is { CanQueue: true, Queue.Count: 0 } && !matchingTooling,
            ShellCommand.InstallEngineTooling, $"{factory?.Id:D}|{preset.Id}"));
        rows.Add(new RowSpec("Queue one engine", "Prepaid · duration locks when work starts.",
            null, factory is { CanQueue: true, Queue.Count: < EngineFactoryState.QueueCapacity } && matchingTooling, ShellCommand.QueueEngine,
            $"{factory?.Id:D}|{preset.Id}"));

        var queued = factory?.Queue.Count ?? 0;
        var progress = "No pending work";
        var refundable = factory?.Queue.Count(order => order.Reservation != null) ?? 0;
        if (factory != null && queued > 0)
        {
            var head = factory.Queue[0];
            var design = designs.First(p => p.Id == head.PresetId);
            progress = head.Reservation == null
                ? $"{design.Name} · {head.RemainingHours:0.##} h left"
                : $"{design.Name} · waiting · {CampaignState.ProductionHours(design, factory.CompletedWithTooling):0.##} h at current efficiency";
        }
        rows.Add(new RowSpec($"Production queue · {queued}/{EngineFactoryState.QueueCapacity}", progress,
            null, false, ShellCommand.None, null));
        rows.Add(new RowSpec("Local hangar", $"Finished {preset.Name} units",
            (view?.Inventory.GetValueOrDefault(preset.Id) ?? 0).ToString("N0"), false, ShellCommand.None, null));
        rows.Add(new RowSpec("Qualification test",
            $"{AgencyCampaign.EngineFamily(preset.Id)} · {view?.DevelopmentUnits(preset.Id) ?? 0} development units · 25,000 cr",
            null, EnginePresetCatalogue.Find(preset.Id) != null && factory is { CanQueue: true } && view?.Inventory.GetValueOrDefault(preset.Id) > 0,
            ShellCommand.QualifyEngine, preset.Id));
        rows.Add(new RowSpec(view?.Manager is null ? "Delegate production" : "Stop production manager",
            view?.Manager is null ? "Keep two engines in stock and qualify the first finished engine"
                : EnginePresetCatalogue.Find(view.Manager.PresetId)?.Name,
            null, view?.Manager is not null || EnginePresetCatalogue.Find(preset.Id) != null && factory is { CanQueue: true } && matchingTooling,
            ShellCommand.ToggleProductionManager, $"{factory?.Id:D}|{preset.Id}"));
        rows.Add(new RowSpec("Test rockets", "Assemble an engine, then launch it from an operational pad.",
            $"{view?.Rockets.Count ?? 0}  ›", true, ShellCommand.None, "screen:rockets"));
        rows.Add(new RowSpec(queued > 0 && _confirmQueueCancellation == factory?.Id ? "Confirm cancellation" : "Cancel all orders",
            $"{refundable} unstarted orders refunded in full. Committed work is lost.", null, queued > 0,
            ShellCommand.CancelEngineQueue, factory?.Id.ToString("D")));
        rows.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
    }

    private void BuildRocketRows(List<RowSpec> rows)
    {
        var view = FactoryViewProvider?.Invoke();
        var designs = view?.Designs ?? EnginePresetCatalogue.All;
        var preset = designs[_factoryPresetIndex % designs.Count];
        var rocket = view is { Rockets.Count: > 0 } ? view.Rockets[_rocketIndex % view.Rockets.Count] : null;
        var propellant = CampaignState.DefaultRocketPropellantKg(preset);
        var structure = CampaignState.DefaultRocketStructureKg(preset);
        var diameter = CampaignState.DefaultRocketDiameterM(preset);

        rows.Add(new RowSpec($"Engine: {preset.Name}", "Choose a finished engine from the local hangar.",
            "Change  ›", true, ShellCommand.None, "next-factory-preset"));
        var bill = CampaignState.AssemblyCost(structure, propellant);
        rows.Add(new RowSpec($"Assemble test rocket · {bill.Metals} metals + {bill.Chemicals} chemicals",
            $"Engine + {structure:0} kg structure + {propellant:0} kg propellant · {diameter:0.##} m wide",
            $"{view?.Inventory.GetValueOrDefault(preset.Id) ?? 0} in stock",
            view is not null && view.Inventory.GetValueOrDefault(preset.Id) > 0 && view.Rockets.Count < CampaignState.MaxRockets,
            ShellCommand.AssembleRocket, preset.Id));
        rows.Add(new RowSpec(rocket is null ? "No rockets assembled" : $"Rocket: {designs.FirstOrDefault(p => p.Id == rocket.PresetId)?.Name}",
            rocket?.Flight is { } flight
                ? (flight.LiftedOff ? $"Flight · apogee {flight.ApogeeKm:0.##} km · TWR {flight.InitialTwr:0.##}"
                    : $"No lift-off · TWR {flight.InitialTwr:0.##}")
                : rocket is null ? "Build an engine in a factory first." :
                    $"{rocket.StructureMassKg:0} kg structure · {rocket.PropellantMassKg:0} kg propellant · {rocket.DiameterM:0.##} m",
            rocket is null ? null : $"{_rocketIndex % view!.Rockets.Count + 1}/{view.Rockets.Count}  ›",
            view is { Rockets.Count: > 1 }, ShellCommand.None, "next-rocket"));
        rows.Add(new RowSpec("Launch vertical test",
            view?.HasLaunchPad == true
                ? "Consumes this rocket; saves its apogee and flight summary."
                : "Requires a finished landing/offshore pad at this site.",
            null, rocket is { Flight: null } && view?.HasLaunchPad == true,
            ShellCommand.LaunchRocket, rocket?.Id.ToString("D")));
        rows.Add(new RowSpec("Disassemble rocket", "Only before flight · returns one engine to inventory.",
            null, rocket is { Flight: null }, ShellCommand.DisassembleRocket, rocket?.Id.ToString("D")));
        if (view is { History.Count: > 0 })
        {
            var past = view.History[_historyIndex % view.History.Count];
            var name = designs.First(p => p.Id == past.PresetId).Name;
            rows.Add(new RowSpec($"History · {name}", past.Flight!.LiftedOff
                    ? $"Apogee {past.Flight.ApogeeKm:0.##} km · {past.Flight.FlightSeconds:0.#} s"
                    : "No lift-off",
                $"{_historyIndex % view.History.Count + 1}/{view.History.Count}  ›",
                view.History.Count > 1, ShellCommand.None, "next-flight"));
            rows.Add(new RowSpec("Program record", $"Highest apogee {view.History.Max(r => r.Flight!.ApogeeKm):0.##} km",
                null, false, ShellCommand.None, null));
        }
        rows.Add(new RowSpec("Back to factories", null, null, true, ShellCommand.None, "back"));
    }

    private void BuildMissionManufacturingRows(List<RowSpec> rows)
    {
        var view = MissionControlProvider?.Invoke();
        var tank = MissionParts.Tanks[_missionTankIndex % MissionParts.Tanks.Count];
        var payload = MissionParts.Payloads[_missionPayloadIndex % MissionParts.Payloads.Count];
        rows.Add(new RowSpec($"Tank: {tank.Name}",
            $"{tank.PropellantCapacityKg:N0} kg propellant · {tank.MetalsCost} metals · {tank.CreditsCost:N0} cr",
            $"{view?.Tanks.GetValueOrDefault(tank.Id) ?? 0} ready  ›", true,
            ShellCommand.None, "mission:tank"));
        rows.Add(new RowSpec("Produce one tank", "24 h local factory work · paid on queue",
            null, view?.HasFactory == true, ShellCommand.QueueMissionPart,
            $"tank|{tank.Id}", false, "Build and power an engine factory at this site"));
        rows.Add(new RowSpec($"Payload: {payload.Name}",
            $"{payload.MassKg:N0} kg · {payload.MetalsCost} metals · {payload.ElectronicsCost} electronics",
            $"{view?.Payloads.GetValueOrDefault(payload.Id) ?? 0} ready  ›", true,
            ShellCommand.None, "mission:payload"));
        rows.Add(new RowSpec("Produce one payload", "48 h local factory work · paid on queue",
            null, view?.HasFactory == true, ShellCommand.QueueMissionPart,
            $"payload|{payload.Id}", false, "Build and power an engine factory at this site"));
        rows.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
    }

    private void BuildMissionAssemblyRows(List<RowSpec> rows)
    {
        var view = MissionControlProvider?.Invoke();
        var engine = EnginePresetCatalogue.All[_missionEngineIndex % EnginePresetCatalogue.All.Count];
        var tank = MissionParts.Tanks[_missionTankIndex % MissionParts.Tanks.Count];
        var payload = MissionParts.Payloads[_missionPayloadIndex % MissionParts.Payloads.Count];
        var solid = engine.Design.Architecture == EngineArchitecture.SolidMotor;
        var launcher = view is { Launchers.Count: > 0 }
            ? view.Launchers[_missionLauncherIndex % view.Launchers.Count] : null;
        rows.Add(new RowSpec($"Engine: {engine.Name}",
            $"{view?.Engines.GetValueOrDefault(engine.Id) ?? 0} finished locally",
            "Change  ›", true, ShellCommand.None, "mission:engine"));
        rows.Add(new RowSpec(solid ? "Solid motor includes propellant" : $"Tank: {tank.Name}",
            solid ? "No external tank" : $"{view?.Tanks.GetValueOrDefault(tank.Id) ?? 0} finished locally",
            solid ? null : "Change  ›", !solid, ShellCommand.None, "mission:tank"));
        rows.Add(new RowSpec("Stages", "Bottom to top · identical selected parts for now",
            $"{_missionStageCount}  ›", true, ShellCommand.None, "mission:stages"));
        rows.Add(new RowSpec("Engines per stage", "Cluster finished engines",
            $"{_missionEngineCount}  ›", true, ShellCommand.None, "mission:engines-per-stage"));
        rows.Add(new RowSpec("Tanks per stage", solid ? "Integrated motor" : "Set propellant capacity",
            solid ? "0" : $"{_missionTankCount}  ›", !solid,
            ShellCommand.None, "mission:tanks-per-stage"));
        var needEngines = _missionStageCount * _missionEngineCount;
        var needTanks = solid ? 0 : _missionStageCount * _missionTankCount;
        var canAssemble = view is not null
            && view.Engines.GetValueOrDefault(engine.Id) >= needEngines
            && (solid || view.Tanks.GetValueOrDefault(tank.Id) >= needTanks);
        rows.Add(new RowSpec("Assemble launcher", "Finished vehicle waits for payload integration",
            $"{needEngines} engine(s) · {needTanks} tank(s)", canAssemble,
            ShellCommand.AssembleMissionLauncher,
            $"{engine.Id}|{(solid ? "none" : tank.Id)}|{_missionStageCount}|{_missionEngineCount}|{(solid ? 0 : _missionTankCount)}",
            false, "Produce the required engines and tanks first"));
        if (view?.BodyKey == KnownBodies.Earth)
        {
            var lunaEngines = LunarLauncherTemplates.EarlyLuna
                .GroupBy(stage => stage.EnginePresetId)
                .All(group => view.Engines.GetValueOrDefault(group.Key)
                    >= group.Sum(stage => stage.EngineCount));
            var lunaTanks = LunarLauncherTemplates.EarlyLuna
                .GroupBy(stage => stage.TankPartId!)
                .All(group => view.Tanks.GetValueOrDefault(group.Key)
                    >= group.Sum(stage => stage.TankCount));
            rows.Add(new RowSpec("Assemble early Luna launcher",
                "Parallel RD-107 boosters, RD-108 core and RD-0105 transfer stage",
                "R-7 lineage", lunaEngines && lunaTanks,
                ShellCommand.AssembleMissionLauncher, "template:luna",
                false, "Produce 4 RD-107, 1 RD-108, 2 RD-0105, 9 large and 2 medium tanks"));
            var orbiterEngines = LunarLauncherTemplates.OrbiterLuna
                .GroupBy(stage => stage.EnginePresetId)
                .All(group => view.Engines.GetValueOrDefault(group.Key)
                    >= group.Sum(stage => stage.EngineCount));
            var orbiterTanks = LunarLauncherTemplates.OrbiterLuna
                .GroupBy(stage => stage.TankPartId!)
                .All(group => view.Tanks.GetValueOrDefault(group.Key)
                    >= group.Sum(stage => stage.TankCount));
            rows.Add(new RowSpec("Assemble lunar orbiter launcher",
                "Extended R-7 lineage with a dedicated transfer stage",
                "4 stages", orbiterEngines && orbiterTanks,
                ShellCommand.AssembleMissionLauncher, "template:orbiter",
                false, "Produce 4 RD-107, 1 RD-108, 4 RD-0105, 8 large and 4 medium tanks"));
        }
        var freighter = LunarLauncherTemplates.Freighter;
        var canBuildFreighter = view != null && freighter.GroupBy(s => s.EnginePresetId)
            .All(g => view.Engines.GetValueOrDefault(g.Key) >= g.Sum(s => s.EngineCount))
            && freighter.GroupBy(s => s.TankPartId!)
                .All(g => view.Tanks.GetValueOrDefault(g.Key) >= g.Sum(s => s.TankCount));
        rows.Add(new RowSpec("Assemble cargo launcher", "Keep the bay empty and book from F4 Freight at the destination",
            "5 stages", canBuildFreighter, ShellCommand.AssembleMissionLauncher, "template:freighter",
            false, "Produce 4 RD-107, 1 RD-108, 5 RD-0105, 8 large, 4 medium and 2 small tanks"));
        rows.Add(new RowSpec(launcher is null ? "No launcher in hangar" : $"Launcher: {launcher.Name}",
            launcher is null ? "Assemble one above" : launcher.Launched ? "Already flown" :
                launcher.PayloadPartId is null ? "Awaiting payload" : $"Payload: {launcher.PayloadPartId}",
            launcher is null ? null : $"{_missionLauncherIndex % view!.Launchers.Count + 1}/{view.Launchers.Count}  ›",
            view is { Launchers.Count: > 1 }, ShellCommand.None, "mission:launcher"));
        rows.Add(new RowSpec($"Payload: {payload.Name}",
            $"{view?.Payloads.GetValueOrDefault(payload.Id) ?? 0} finished locally",
            "Change  ›", true, ShellCommand.None, "mission:payload"));
        if (payload.Kind == PayloadKind.Satellite)
        {
            rows.Add(new RowSpec("Satellites on launcher", $"{_missionPayloadCount} unit(s) from local inventory",
                "Change  ›", true, ShellCommand.None, "mission:payload-count"));
            rows.Add(new RowSpec("Orbital separation", $"{_missionPhaseSeparationDeg}° between deployed satellites",
                "Change  ›", true, ShellCommand.None, "mission:phase"));
        }
        rows.Add(new RowSpec("Integrate payload", $"Commit {_missionPayloadCount} finished payload(s) to this vehicle",
            null, launcher is { Launched: false, PayloadPartId: null }
                  && view!.Payloads.GetValueOrDefault(payload.Id) >= _missionPayloadCount
                  && OrbitGeometry.HasUniquePhases(_missionPayloadCount, _missionPhaseSeparationDeg),
            ShellCommand.IntegrateMissionPayload,
            $"{launcher?.Id:D}|{payload.Id}|{_missionPayloadCount}|{_missionPhaseSeparationDeg}"));
        rows.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
    }

    private OrbitTarget CurrentMissionOrbit(MissionControlView view)
        => _missionOrbitOverrides.TryGetValue(view.BodyKey, out var target)
            ? target : MissionProfiles.Target(view.BodyKey, _missionOrbitProfile,
                view.LaunchLatitudeDeg);

    private void BuildMissionOrbitRows(List<RowSpec> rows)
    {
        var view = MissionControlProvider?.Invoke();
        if (view is null) return;
        var target = CurrentMissionOrbit(view);
        rows.Add(new RowSpec("Suggested profile", "Low · polar · synchronous/high",
            $"{_missionOrbitProfile + 1}/3  ›", true, ShellCommand.None,
            "mission:orbit-preset"));
        rows.Add(new RowSpec("Periapsis", $"{target.PeriapsisKm:0.###} km",
            "Edit  ›", true, ShellCommand.None, "mission:periapsis"));
        rows.Add(new RowSpec("Apoapsis", $"{target.ApoapsisKm:0.###} km",
            "Edit  ›", true, ShellCommand.None, "mission:apoapsis"));
        rows.Add(new RowSpec("Inclination", $"{target.InclinationDeg:0.###}°",
            "Edit  ›", true, ShellCommand.None, "mission:inclination"));
        rows.Add(new RowSpec("Constellation spacing", $"{_missionPhaseSeparationDeg}°",
            "Change  ›", true, ShellCommand.None, "mission:phase"));
        rows.Add(new RowSpec(view.Constellation is { } plan ? "Close constellation plan" : "Start constellation plan",
            view.Constellation is { } current
                ? $"{current.DeployedCount}/{current.SatelliteCount} deployed · {current.SeparationDeg:0}° spacing"
                : "Use this orbit for satellites from multiple launches",
            null, target.PeriapsisKm > 0 || view.Constellation is not null,
            ShellCommand.ToggleConstellationProgram,
            FormattableString.Invariant($"{target.PeriapsisKm:R}|{target.ApoapsisKm:R}|{target.InclinationDeg:R}|{_missionPhaseSeparationDeg}")));
        if (view.BodyKey == KnownBodies.Earth)
        {
            rows.Add(new RowSpec("Lunar apoapsis", _missionLunarApoapsisKm == 0
                ? "Circular capture" : $"{_missionLunarApoapsisKm:0.###} km",
                "Edit  ›", true, ShellCommand.None, "mission:lunar-apoapsis"));
            rows.Add(new RowSpec("Lunar inclination", _missionLunarInclinationDeg == 181
                ? "Encounter plane" : $"{_missionLunarInclinationDeg:0.###}°",
                "Edit  ›", true, ShellCommand.None, "mission:lunar-inclination"));
        }
        rows.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
    }

    private static bool TryParseLandingHex(string input, out ulong hex)
        => ulong.TryParse(input, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out hex)
            && new H3.H3Index(hex).IsValidCell;

    private void BuildMissionFlightRows(List<RowSpec> rows)
    {
        var view = MissionControlProvider?.Invoke();
        var launcher = view is { Launchers.Count: > 0 }
            ? view.Launchers[_missionLauncherIndex % view.Launchers.Count] : null;
        var landingVehicle = MissionParts.Payload(launcher?.PayloadPartId)?.DescentThrustN > 0;
        rows.Add(new RowSpec("Launch region", view?.LaunchRegion is { } region
            ? $"Region {region} · {view.LaunchLatitudeDeg:0.##}°, {view.LaunchLongitudeDeg:0.##}° · network {view.NetworkCoverage:P0}"
            : "Open a region and build an operational pad", view?.HasPad == true
                ? $"pad · {view.Complex.MaximumWetMassKg / 1000:N0} t" : "no pad",
            false, ShellCommand.None, null));
        rows.Add(new RowSpec(launcher is null ? "No assembled launcher" : $"Launcher: {launcher.Name}",
            launcher is null ? "Assemble and integrate a payload first" :
                launcher.PayloadPartId is null ? "Awaiting payload" : $"Payload: {launcher.PayloadPartId}",
            launcher is null ? null : $"{_missionLauncherIndex % view!.Launchers.Count + 1}/{view.Launchers.Count}  ›",
            view is { Launchers.Count: > 1 }, ShellCommand.None, "mission:launcher"));
        var target = view is null ? null : CurrentMissionOrbit(view);
        rows.Add(new RowSpec("Target orbit", target is null ? "Select a body" :
            $"{target.PeriapsisKm:0} × {target.ApoapsisKm:0} km · {target.InclinationDeg:0.#}°",
            "Edit  ›", true, ShellCommand.None, "mission:orbit"));
        var contract = view is { Contracts.Count: > 0 } && _missionContractIndex > 0
            ? view.Contracts[(_missionContractIndex - 1) % view.Contracts.Count] : null;
        rows.Add(new RowSpec("Flight contract", contract?.Name ?? "Independent mission",
            view is { Contracts.Count: > 0 } ? "Change  ›" : null,
            view is { Contracts.Count: > 0 }, ShellCommand.None, "mission:contract"));
        if (view?.BodyKey == KnownBodies.Earth && landingVehicle)
            rows.Add(new RowSpec("Landing hex", _missionLandingHex is { } hex
                ? $"H3 {hex:x}" : "Enter a fine H3 index from the Moon site view",
                "Edit  ›", true, ShellCommand.None, "mission:landing-hex"));
        else if (view?.BodyKey == KnownBodies.Earth)
            rows.Add(new RowSpec("Satellite target area",
                _missionTargetAreaBodyKey == view.BodyKey && _missionTargetAreaRegion is { } area
                    ? $"Region {area} · select another on the globe to change"
                    : "Open a region on the globe, then select it here",
                view.LaunchRegion is null ? null : "Set current  ›",
                view.LaunchRegion is not null, ShellCommand.None, "mission:target-area"));
        MissionBudget? budget = null;
        if (launcher is { Launched: false, PayloadPartId: not null } && target is not null)
        {
            try { budget = MissionPlanner.Evaluate(VehicleAssembly.Manifest(launcher),
                target, view!.LaunchLatitudeDeg); }
            catch (ArgumentException) { /* The launch action returns the precise validation error. */ }
        }
        rows.Add(new RowSpec("Flight computer", budget is null ? "Complete the vehicle to preview" :
            $"needs {budget.RequiredMps:N0} m/s · ideal {budget.VehicleIdealMps:N0} m/s · TWR {budget.VehicleLiftOffTwr:0.##}",
            budget?.Feasible == true ? "GO" : "NO GO", false, ShellCommand.None, null));
        rows.Add(new RowSpec("Prediction override", "Allows a risky flight; cannot replace hardware or pad",
            _missionOverride ? "ON  ›" : "OFF  ›", true, ShellCommand.None, "mission:override"));
        var joinConstellation = view?.Constellation is { } constellation && constellation.Target == target
            && constellation.DeployedCount < constellation.SatelliteCount
            && MissionParts.Payload(launcher?.PayloadPartId)?.Kind == PayloadKind.Satellite;
        rows.Add(new RowSpec(joinConstellation ? "Authorize constellation launch" : "Authorize orbital launch",
            joinConstellation && view?.Constellation is { } plan
                ? $"{plan.DeployedCount}/{plan.SatelliteCount} slots filled"
                : "Autopilot computes the trajectory and advances game time",
            null, launcher is { Launched: false, PayloadPartId: not null }
                  && view?.HasPad == true && (budget?.Feasible == true || _missionOverride),
            ShellCommand.LaunchOrbitalMission,
            $"{launcher?.Id:D}|{target?.PeriapsisKm.ToString("R", CultureInfo.InvariantCulture)}|{target?.ApoapsisKm.ToString("R", CultureInfo.InvariantCulture)}|{target?.InclinationDeg.ToString("R", CultureInfo.InvariantCulture)}|{_missionOverride}|{(_missionTargetAreaBodyKey == view?.BodyKey ? _missionTargetAreaRegion?.ToString() : null) ?? "none"}|{contract?.Id ?? "none"}"
            + (joinConstellation ? "|constellation" : "")));
        if (view?.BodyKey == KnownBodies.Earth)
        {
            rows.Add(new RowSpec("Lunar approach target",
                $"{_missionLunarApproachAltitudeKm:0} km above the Moon",
                "Edit  ›", true, ShellCommand.None, "mission:lunar-approach"));
            var matchesWindow = target == view.WindowParking
                && view.LaunchRegion == view.WindowLaunchRegion
                && view.Window?.RequestedFlightHours == (_missionTransferHours == 0 ? (double?)null : _missionTransferHours)
                && view.MoonApproach?.TargetApproachAltitudeKm == _missionLunarApproachAltitudeKm;
            var currentWindow = matchesWindow ? view.Window : null;
            var currentApproach = matchesWindow ? view.MoonApproach : null;
            rows.Add(new RowSpec("Find lunar transfer window", "Search the next 30 days using JPL DE440",
                null, target?.PeriapsisKm >= 100, ShellCommand.FindMoonWindow,
                target is null ? null :
                    FormattableString.Invariant($"{target.PeriapsisKm:R}|{target.ApoapsisKm:R}|{target.InclinationDeg:R}|{_missionLunarApproachAltitudeKm:R}|{_missionTransferHours:R}")));
            rows.Add(new RowSpec("Moon approach / transfer time", currentWindow is null
                ? (_missionTransferHours == 0 ? "Automatic · find a window" : $"{_missionTransferHours:0.#} h · find a window") :
                $"Launch {currentWindow.LaunchUtc:dd MMM HH:mm} UTC · burn {currentWindow.BurnUtc:dd MMM HH:mm} · arrival {currentWindow.ArrivalUtc:dd MMM HH:mm}",
                currentApproach is null ? null :
                    $"error {currentApproach.ApproachMissKm:0} km · risk {currentWindow!.RiskScore:0.#}",
                true, ShellCommand.None, "mission:transfer-hours"));
            if (currentApproach is { } approach)
            {
                var aim = !landingVehicle && (_missionLunarApoapsisKm != 0 || _missionLunarInclinationDeg != 181)
                    ? new LunarOrbitAim(_missionLunarApoapsisKm == 0 ? null : _missionLunarApoapsisKm,
                        _missionLunarInclinationDeg == 181 ? null : _missionLunarInclinationDeg) : null;
                var captureNeeded = AgencyCampaign.CaptureImpulse(approach, aim);
                rows.Add(new RowSpec("Transfer estimate",
                    $"TLI {approach.InjectionDeltaVMps:0} m/s · capture "
                    + (double.IsFinite(captureNeeded) ? $"{captureNeeded:0} m/s at {approach.CaptureOrbitAltitudeKm:0} km"
                        : "orbit cannot be reached at this approach"),
                    approach.CloseApproach ? "encounter" : "miss", false,
                    ShellCommand.None, null));
                if (budget is { } lunarBudget)
                {
                    var flybyNeed = lunarBudget.LaunchToParkingMps
                        + lunarBudget.PlaneChangeMps + approach.InjectionDeltaVMps;
                    var captureCapacity = MissionParts.Payload(launcher?.PayloadPartId)?.LunarCaptureDeltaVCapacityMps ?? 0;
                    var transferMargin = lunarBudget.VehicleIdealMps - flybyNeed;
                    var captureMargin = captureCapacity - captureNeeded;
                    rows.Add(new RowSpec("Lunar vehicle budget",
                        $"Estimated launcher margin {transferMargin:+0;-0;0} m/s · payload capture margin {captureMargin:+0;-0;0} m/s",
                        null, false, ShellCommand.None, null));
                }
                var hasTransferBudget = budget is { Feasible: true } estimate
                    && estimate.VehicleIdealMps >= estimate.LaunchToParkingMps
                        + estimate.PlaneChangeMps + approach.InjectionDeltaVMps;
                var ready = launcher is { Launched: false, PayloadPartId: not null }
                    && view.HasPad && currentWindow is not null
                    && (approach.CloseApproach || _missionOverride)
                    && (hasTransferBudget || _missionOverride);
                var lunarBlocker = !view.HasPad ? "An operational local pad is required"
                    : launcher is not { Launched: false, PayloadPartId: not null, PayloadCount: 1 }
                        ? "Select an unlaunched vehicle with one payload"
                        : currentWindow!.LaunchUtc < view.CurrentUtc ? "The departure window has passed"
                        : !approach.CloseApproach ? "The preview misses the Moon"
                        : "The launcher lacks the predicted delta-v and reserve";
                ready &= currentWindow!.LaunchUtc >= view.CurrentUtc && launcher?.PayloadCount == 1;
                rows.Add(new RowSpec("Authorize lunar flyby",
                    "Launch, transfer and record the closest lunar passage",
                    null, ready, ShellCommand.LaunchLunarMission,
                    $"{launcher?.Id:D}|Flyby|{_missionOverride}", false, lunarBlocker));
                if (landingVehicle)
                    rows.Add(new RowSpec("Authorize lunar landing", "Transfer, enter lunar orbit and attempt descent",
                        null, ready && _missionLandingHex is not null,
                        ShellCommand.LaunchLunarMission, $"{launcher?.Id:D}|Landing|{_missionOverride}|{_missionLandingHex}",
                        false, !ready ? lunarBlocker : "Enter a Moon landing hex"));
                else rows.Add(new RowSpec("Authorize lunar orbit",
                    "Launch, transfer and fire the orbiter's capture motor",
                    null, ready && MissionParts.Payload(launcher?.PayloadPartId)
                        is { } orbitalPayload
                        && orbitalPayload.CaptureMotor is not null
                        && (_missionOverride || orbitalPayload.LunarCaptureDeltaVCapacityMps >= captureNeeded),
                    ShellCommand.LaunchLunarMission,
                    FormattableString.Invariant($"{launcher?.Id:D}|Orbit|{_missionOverride}|{_missionLunarApoapsisKm:R}|{_missionLunarInclinationDeg:R}"), false,
                    !ready ? lunarBlocker : !double.IsFinite(captureNeeded) ? "Change the lunar orbit or the approach"
                        : "Integrate a lunar orbiter with enough capture propulsion"));
            }
            if (view.LastLunarFlight is { } lunarFlight)
                rows.Add(new RowSpec("Last lunar mission",
                    lunarFlight.ActualApproachAltitudeKm is { } altitude
                        ? $"{lunarFlight.Outcome} · closest {altitude:0} km · TLI {lunarFlight.InjectionDeltaVMps:0} m/s"
                          + (lunarFlight.Insertion is { } orbit
                              ? $" · {orbit.PeriapsisKm:0} × {orbit.ApoapsisKm:0} km · {orbit.InclinationDeg:0.#}°"
                              : lunarFlight.InjectionBurn is { } burn
                                  ? $" · TLI fuel {burn.ConsumedPropellantKg:0} kg" : string.Empty)
                        : $"{lunarFlight.Outcome} · no lunar passage",
                    null, false, ShellCommand.None, null));
        }
        rows.Add(new RowSpec("Back", null, null, true, ShellCommand.None, "back"));
    }

    private void BuildMissionReplayRows(List<RowSpec> rows)
    {
        if (_lunarReplay is { } lunar)
        {
            BuildLunarReplayRows(rows, lunar);
            return;
        }
        if (_missionReplay is not { } flight) return;
        var result = flight.Result;
        var sample = result.Samples.LastOrDefault(item => item.TimeSeconds <= _missionReplaySeconds)
            ?? result.Samples.FirstOrDefault();
        rows.Add(new RowSpec("Mission clock",
            $"{_missionReplaySeconds:0} / {result.DurationSeconds:0} seconds · stage {(sample?.ActiveStage ?? 0) + 1}",
            _missionReplaySeconds >= result.DurationSeconds ? "complete" : "playing",
            false, ShellCommand.None, null));
        rows.Add(new RowSpec("Vehicle telemetry",
            sample is null ? "No samples" :
                $"Altitude {sample.AltitudeKm:0.##} km · speed {sample.SpeedMps:0} m/s · propellant {sample.RemainingPropellantKg:0} kg",
            null, false, ShellCommand.None, null));
        rows.Add(new RowSpec("Stage events",
            result.Separations.Count == 0 ? "No stage separation" :
                string.Join(" · ", result.Separations.Select(item =>
                    $"S{item.StageIndex + 1} at {item.TimeSeconds:0}s")),
            null, false, ShellCommand.None, null));
        rows.Add(new RowSpec("Flight outcome",
            result.OrbitAchieved
                ? $"Orbit achieved · {result.FinalPeriapsisKm:0} × {result.FinalApoapsisKm:0} km"
                : $"Target missed · maximum altitude {result.MaximumAltitudeKm:0} km",
            result.OrbitAchieved ? "success" : "miss", false, ShellCommand.None, null));
        if (flight.Recovery is { } recovery)
            rows.Add(new RowSpec("Earth recovery", recovery.Outcome == RecoveryOutcome.Recovered
                ? $"Capsule recovered · entry at {recovery.LatitudeDeg:0.##}°, {recovery.LongitudeDeg:0.##}°"
                : recovery.Outcome == RecoveryOutcome.NoDeorbitFuel ? "Deorbit fuel insufficient" : "Entry limits exceeded",
                null, false, ShellCommand.None, null));
        rows.Add(new RowSpec("Skip to outcome", "Jump to the end of recorded telemetry",
            null, _missionReplaySeconds < result.DurationSeconds,
            ShellCommand.None, "mission:skip-replay"));
        rows.Add(new RowSpec("Return to flight plan", null, null, true, ShellCommand.None, "back"));
    }

    private void BuildLunarReplayRows(List<RowSpec> rows, LunarFlightRecord flight)
    {
        var ended = _missionReplaySeconds >= LunarReplayDuration;
        var phase = ended ? "Flight outcome" : "Earth ascent";
        var ascentTime = flight.Ascent.DurationSeconds * Math.Min(1, _missionReplaySeconds / 6);
        var ascent = flight.Ascent.Samples.LastOrDefault(sample => sample.TimeSeconds <= ascentTime);
        var detail = ascent is null ? "Launch" : $"Altitude {ascent.AltitudeKm:0} km · speed {ascent.SpeedMps:0} m/s";
        if (!ended && _missionReplaySeconds >= 6 && flight.TransferTelemetry is { Count: > 0 } path)
        {
            phase = "Translunar coast";
            var elapsed = path[^1].HoursAfterBurn * (_missionReplaySeconds - 6) / 10;
            var sample = path.LastOrDefault(item => item.HoursAfterBurn <= elapsed) ?? path[0];
            detail = $"TLI +{elapsed:0.#} h · Moon distance {sample.MoonDistanceKm:N0} km";
        }
        if (!ended && _missionReplaySeconds >= 16 && flight.Descent is { Samples.Count: > 0 } descent)
        {
            phase = "Powered descent";
            var elapsed = descent.DurationSeconds * (_missionReplaySeconds - 16) / 6;
            var sample = descent.Samples.LastOrDefault(item => item.Seconds <= elapsed) ?? descent.Samples[0];
            detail = $"Height {sample.HeightM:N0} m · speed {sample.SpeedMps:N0} m/s · fuel {sample.PropellantKg:0.0} kg";
        }
        if (ended)
            detail = flight.Outcome == LunarFlightOutcome.Landed && flight.LandingTarget is { } site
                ? $"Landed · H3 {site.Hex:x}"
                : flight.Outcome == LunarFlightOutcome.DescentAborted && flight.Descent is { } aborted
                ? $"Descent aborted · {aborted.Outcome}"
                : flight.Insertion is { } orbit
                ? $"Orbit · {orbit.PeriapsisKm:0} × {orbit.ApoapsisKm:0} km · LOI fuel {orbit.ConsumedPropellantKg:0.0} kg"
                : flight.Outcome.ToString();
        rows.Add(new RowSpec(phase, detail, ended ? "complete" : "playing", false, ShellCommand.None, null));
        rows.Add(new RowSpec("Skip to outcome", null, null, !ended, ShellCommand.None, "mission:skip-replay"));
        rows.Add(new RowSpec("Return to flight plan", null, null, true, ShellCommand.None, "back"));
    }

    private IEnumerable<Rect2> TimeButtonRects(Rect2 panel)
    {
        const float buttonWidth = 74f;
        const float gap = 10f;
        var startX = panel.Position.X + 28f;
        var y = panel.End.Y - FooterHeight - 42f;

        for (var i = 0; i < TimeSpeeds.Length; i++)
            yield return new Rect2(startX + i * (buttonWidth + gap), y, buttonWidth, 30f);
    }

    private void DrawTimeControls(Rect2 panel)
    {
        var index = 0;

        foreach (var rect in TimeButtonRects(panel))
        {
            var active = TimeSpeeds[index] == TimeSpeed;
            var fill = active ? new Color(0.16f, 0.30f, 0.23f, 0.95f) : new Color(0.12f, 0.13f, 0.16f, 0.9f);
            DrawRect(rect, fill);
            DrawRect(rect, active ? new Color(0.35f, 1f, 0.6f, 0.9f) : InfoColor,
                filled: false, width: active ? 1.5f : 1f);
            var label = TimeSpeeds[index] == 0 ? "Pause" : $"{TimeSpeeds[index]}×";
            DrawString(_font, new Vector2(rect.Position.X + 10f, rect.Position.Y + 20f), $"{index + 1} · {label}",
                HorizontalAlignment.Left, -1, 13, active ? new Color(0.7f, 1f, 0.8f) : AccentText);
            index++;
        }

        var detail = TimeSpeed == 0
            ? "time paused · space resumes at 1×"
            : $"1 real s = {TimeSpeed} game h · build times advance";
        DrawString(_font, new Vector2(panel.Position.X + 28f + TimeSpeeds.Length * 84f + 12f, panel.End.Y - FooterHeight - 20f),
            detail, HorizontalAlignment.Left, -1, 11, WarmColor);
    }

    private void DrawSearchBox(Rect2 panel)
    {
        var rect = new Rect2(panel.Position.X + 24f, panel.Position.Y + 96f, panel.Size.X - 48f, 46f);
        DrawRect(rect, RowColor);
        DrawRect(rect, InfoColor, filled: false, width: 1f);

        var text = _search.Length == 0 ? (BodyKey == "earth" ? "e.g. Warsaw or London, CAN" : "type an H3 index…") : _search;
        DrawString(_font, new Vector2(rect.Position.X + 14f, rect.Position.Y + 29f), text,
            HorizontalAlignment.Left, -1, 16, _search.Length == 0 ? DisabledText : AccentText);

        if (_search.Length > 0)
        {
            var width = _font.GetStringSize(_search, HorizontalAlignment.Left, -1, 16).X;
            DrawRect(new Rect2(rect.Position.X + 16f + width, rect.Position.Y + 12f, 2f, 22f), InfoColor);
        }
    }

    private void DrawToasts()
    {
        if (_toasts.Count == 0)
            return;

        var size = GetViewportRect().Size;
        var now = Now();
        var visible = _toasts.Where(toast => toast.Expires > now).TakeLast(5).ToList();
        var y = size.Y - 176f;

        foreach (var toast in visible)
        {
            var width = Mathf.Min(640f, size.X - 120f);
            var rect = new Rect2(24f, y, width, 26f);
            DrawRect(rect, new Color(0.03f, 0.04f, 0.06f, 0.92f));
            DrawRect(new Rect2(rect.Position, new Vector2(3f, rect.Size.Y)),
                toast.Error ? ErrorColor : InfoColor);
            DrawString(_font, new Vector2(rect.Position.X + 12f, rect.Position.Y + 18f), toast.Message,
                HorizontalAlignment.Left, -1, 13, toast.Error ? ErrorColor : AccentText);
            y -= 30f;
        }
    }

    private static string TechDetail(TechDefinition tech, TechTreeView view)
    {
        var buildings = tech.UnlockedBuildingIds
            .Select(id => view.BuildingNames.TryGetValue(id, out var name) ? name : id)
            .ToList();
        var unlocks = buildings.Count == 0
            ? "no direct unlocks"
            : $"unlocks {string.Join(", ", buildings)}";
        return $"tier {tech.Tier} · {tech.Description} · {unlocks}";
    }

    private static IEnumerable<string> MissingTechNames(IEnumerable<string> ids)
        => ids.Select(id => TechCatalogue.TryGet(id, out var def) && def is not null
            ? def.DisplayName
            : id);

    private string SaveRootLine()
        => ProjectSettings.GlobalizePath(SaveRootLabel);

    private SlotSummary? FindLastSlot()
    {
        if (_lastSlotId is not null)
            return _slots.FirstOrDefault(slot => slot.Id == _lastSlotId);

        return _slots.FirstOrDefault();
    }

    private static string Detail(SlotSummary slot)
    {
        var parts = new List<string>
        {
            $"{slot.BuildingCount} building(s)",
            $"{slot.VisitedRegionCount} region(s)",
            RelativeTime(slot.LastPlayedUtc),
        };

        if (slot.State != SlotState.Ok)
            parts.Add(slot.Problem ?? slot.State.ToString());

        return string.Join(" · ", parts);
    }

    private static string Badge(SlotSummary slot) => slot.State switch
    {
        SlotState.Incompatible => "incompatible bake",
        SlotState.Unreadable => "unreadable",
        _ => slot.Credits > 0 ? $"{slot.Credits:N0} cr" : string.Empty,
    };

    private static string RelativeTime(DateTimeOffset when)
    {
        if (when == default)
            return "never played";

        var span = DateTimeOffset.UtcNow - when;
        if (span.TotalMinutes < 1)
            return "just now";
        if (span.TotalHours < 1)
            return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalDays < 1)
            return $"{(int)span.TotalHours} h ago";
        if (span.TotalDays < 30)
            return $"{(int)span.TotalDays} d ago";

        return when.ToLocalTime().ToString("yyyy-MM-dd");
    }

    private static double Now() => Time.GetTicksMsec() / 1000.0;

    private sealed record Toast(string Message, bool Error, double Expires);

    private sealed record MapBody(
        string Key,
        string Name,
        Color Tint,
        float Orbit,
        float AngleDegrees,
        float Radius,
        Vector2 Offset)
    {
        public bool Ready => KnownBodies.IsReady(Key);
    }

    private sealed record Layout(Rect2 Panel, string Title, string? Subtitle, string Hint, List<Row> Rows);

    private sealed record RowSpec(
        string Label,
        string? Detail,
        string? Right,
        bool Enabled,
        ShellCommand Command,
        string? Payload,
        bool ShowDelete = false,
        string? DisabledReason = null);

    private sealed class Row
    {
        public required string Label { get; init; }
        public string? Detail { get; init; }
        public string? Right { get; init; }
        public required Rect2 Rect { get; init; }
        public bool Enabled { get; init; }
        public ShellCommand Command { get; init; }
        public string? Payload { get; init; }
        public Rect2? DeleteRect { get; init; }
        public string? DisabledReason { get; init; }
        public Color? Accent { get; init; }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Sim.Biomes;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;
using Sim.World;

/// <summary>
/// One fine hex opened as a building site: a radius-3 axial grid of 37 local
/// cells rendered as a small isometric diorama. The parent hex is the container;
/// every installation inside it lives at a <see cref="LocalCell"/>.
///
/// State stays in <see cref="CampaignState"/>. This view only projects cells,
/// picks the nearest centre, previews placements and draws the resulting state.
/// </summary>
public partial class SiteView : Node2D
{
    /// <summary>Hovered local cell in axial coordinates.</summary>
    [Signal]
    public delegate void HexHoveredEventHandler(int q, int r);

    /// <summary>Clicked local cell in axial coordinates.</summary>
    [Signal]
    public delegate void HexSelectedEventHandler(int q, int r);

    /// <summary>Active building definition changed.</summary>
    [Signal]
    public delegate void ActiveBuildingChangedEventHandler(string defId);

    /// <summary>Result of a placement/removal attempt.</summary>
    [Signal]
    public delegate void PlacementFeedbackEventHandler(bool success, string message);

    /// <summary>Installation count in this site changed.</summary>
    [Signal]
    public delegate void BuildingsChangedEventHandler(int count);

    /// <summary>Plane-space radius of one local hex top.</summary>
    private const float CellRadius = 0.5f;

    /// <summary>Visual thickness of every local hex tile, in projected units.</summary>
    private const float SlabDepth = 0.16f;

    private const float MinZoom = 0.5f;
    private const float MaxZoom = 10f;
    private const float DragThresholdPixels = 4f;

    private static readonly Color BorderColor = new(0f, 0f, 0f, 0.28f);
    private static readonly Color HoverColor = new(1f, 1f, 1f, 0.95f);
    private static readonly Color SelectionColor = new(0.55f, 0.85f, 1f, 0.9f);
    private static readonly Vector2 LightDirection = new Vector2(-0.45f, 0.55f).Normalized();

    private BodyWorld _world = null!;
    private RegionTile _tile = null!;
    private int _hexOrdinal = -1;
    private CampaignState? _campaign;
    private MapModels _models = null!;
    private Guid? _transferId;

    private Bank? _bridgeStart;
    private string? _bridgeType;
    private string? _bridgeQuote;
    private BuildingDef? _activeBuilding;
    private readonly List<BuildingDef> _buildingChoices = new();
    private IReadOnlyList<BuildingInstance> _installations = Array.Empty<BuildingInstance>();

    private LocalCell[] _cells = Array.Empty<LocalCell>();
    private readonly Dictionary<LocalCell, int> _indexByCell = new();
    private Vector2[] _planeCenters = Array.Empty<Vector2>();
    private Vector2[][] _planeCorners = Array.Empty<Vector2[]>();
    private Vector2[] _isoCenters = Array.Empty<Vector2>();
    private Vector2[][] _isoCorners = Array.Empty<Vector2[]>();
    private Color[] _fills = Array.Empty<Color>();
    private int[] _order = Array.Empty<int>();

    private ArrayMesh? _mesh;
    private bool _meshDirty = true;
    private Vector2[] _outlinePoints = Array.Empty<Vector2>();
    private readonly Dictionary<int, Vector2[]> _drawBuffers = new();
    private readonly Dictionary<int, Vector2[]> _closedBuffers = new();
    private ImageTexture _whiteTexture = null!;
    private Font _font = null!;

    private Vector2 _center;
    private Vector2 _pan;
    private float _pixelsPerUnit = 1f;
    private float _zoom = 1f;
    private float _cellRadiusIso;

    private int _hovered = -1;
    private int _selected = -1;
    private IReadOnlyList<LocalCell> _ghostFootprint = Array.Empty<LocalCell>();
    private bool _ghostValid;
    private string _ghostError = string.Empty;

    private bool _panning;
    private bool _dragging;
    private Vector2 _lastMouse;
    private Vector2 _dragStart;

    private double _drawTotalMs;
    private int _drawCount;

    /// <summary>True once a tile has been loaded.</summary>
    public bool IsLoaded => _tile is not null;

    /// <summary>Ordinal of the fine hex whose site is open.</summary>
    public int HexOrdinal => _hexOrdinal;

    /// <summary>Installations in the open site.</summary>
    public IReadOnlyList<BuildingInstance> Installations => _installations;

    /// <summary>Installations in the open site.</summary>
    public int InstallationCount => _installations.Count;

    /// <summary>Building selected for placement, or null before a registry is set.</summary>
    public BuildingDef? ActiveBuilding => _activeBuilding;

    /// <summary>Number of building definitions available for cycling.</summary>
    public int BuildingChoiceCount => _buildingChoices.Count;

    /// <summary>Validation error for the hovered preview, or empty.</summary>
    public string GhostError => _ghostError;

    /// <summary>Whether the hovered preview is valid.</summary>
    public bool GhostValid => _ghostValid;

    /// <summary>CPU time spent in the most recent <c>_Draw</c> call (ms).</summary>
    public double LastDrawMs { get; private set; }

    /// <summary>Average CPU time per <c>_Draw</c> since the last reset (ms).</summary>
    public double AverageDrawMs => _drawCount > 0 ? _drawTotalMs / _drawCount : 0.0;

    /// <summary>Clears the draw-time accumulator used by the performance HUD.</summary>
    public void ResetDrawStats()
    {
        _drawTotalMs = 0.0;
        _drawCount = 0;
    }

    /// <summary>Opens the site on one fine hex of a loaded region tile.</summary>
    public void Load(BodyWorld world, RegionTile tile, int hexOrdinal, CampaignState campaign, BuildingRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(tile);
        ArgumentNullException.ThrowIfNull(campaign);
        ArgumentNullException.ThrowIfNull(registry);

        if ((uint)hexOrdinal >= (uint)tile.HexCount)
            throw new ArgumentOutOfRangeException(nameof(hexOrdinal));

        _world = world;
        _tile = tile;
        _hexOrdinal = hexOrdinal;
        if (_campaign != campaign) { _transferId = null; _bridgeStart = null; }
        _campaign = campaign;
        campaign.MarkVisited(tile.Entry.Index);

        _buildingChoices.Clear();
        _buildingChoices.AddRange(registry.All.Values
            .Where(d => campaign.Rivers != null || !EarthBuildings.RequiresRivers(d.Id))
            .OrderBy(def => def.Category)
            .ThenBy(def => def.Id, StringComparer.Ordinal));
        _activeBuilding = _buildingChoices.FirstOrDefault(d => _bridgeStart != null && d.Id == _bridgeType) ?? _buildingChoices.FirstOrDefault();

        BuildGeometry();
        RefreshInstallations();
        UpdateGhost();

        _hovered = -1;
        _selected = -1;
        Visible = true;
        EmitSignal(SignalName.BuildingsChanged, _installations.Count);
        if (_activeBuilding is not null)
            EmitSignal(SignalName.ActiveBuildingChanged, _activeBuilding.Id);

        GD.Print($"site view: hex {hexOrdinal} · H3 {tile.Cells[hexOrdinal]} · {_cells.Length} local cells");
        QueueRedraw();
    }

    public override void _Ready()
    {
        _models = new(this);
        _font = ThemeDB.FallbackFont;

        var white = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        white.Fill(Colors.White);
        _whiteTexture = ImageTexture.CreateFromImage(white);

        GetViewport().SizeChanged += OnViewportResized;
        SetProcessUnhandledInput(true);
    }

    public override void _Draw()
    {
        if (!IsLoaded)
            return;

        var drawStart = Stopwatch.GetTimestamp();
        var scale = _pixelsPerUnit * _zoom;

        if (_meshDirty || _mesh is null)
            BuildMesh();

        DrawMesh(_mesh!, _whiteTexture,
            new Transform2D(new Vector2(scale, 0f), new Vector2(0f, scale), _center + _pan));
        DrawGridOutlines(scale);
        DrawInstallations(scale);
        DrawGhost(scale);

        if (_hovered >= 0)
            DrawCellOutline(_cells[_hovered], HoverColor, 2f, scale);

        if (_selected >= 0 && _selected != _hovered)
            DrawCellOutline(_cells[_selected], SelectionColor, 2f, scale);

        if (_hovered >= 0 && _ghostFootprint.Count > 0 && _activeBuilding is not null)
            DrawGhostLabel(scale);

        LastDrawMs = (Stopwatch.GetTimestamp() - drawStart) * 1000.0 / Stopwatch.Frequency;
        _drawTotalMs += LastDrawMs;
        _drawCount++;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !IsLoaded)
            return;

        switch (@event)
        {
            case InputEventMouseButton button:
                HandleMouseButton(button);
                break;

            case InputEventMouseMotion motion:
                HandleMouseMotion(motion);
                break;
        }
    }

    /// <summary>Places the active building at a local grid cell.</summary>
    public bool PlaceAt(int q, int r)
    {
        var cell = new LocalCell(q, r);
        if (_campaign is null || _tile is null || _activeBuilding is null || !LocalGrid.IsInside(cell))
        {
            var reason = _activeBuilding is null ? "no active building" : $"cell {cell} is outside the site grid";
            EmitSignal(SignalName.PlacementFeedback, false, reason);
            return false;
        }

        var bank = new Bank((ulong)_tile.Cells[_hexOrdinal], cell);
        bool bridge = EarthBuildings.IsBridge(_activeBuilding.Id);
        if (bridge && (_bridgeStart == null || _bridgeType != _activeBuilding.Id || _bridgeStart == bank))
        {
            var check = _campaign.Preview(_activeBuilding, _tile, _hexOrdinal, cell);
            if (!check.Success) { EmitSignal(SignalName.PlacementFeedback, false, check.Error); return false; }
            _bridgeType = _activeBuilding.Id;
            _bridgeStart = _bridgeStart == bank ? null : bank;
            EmitSignal(SignalName.PlacementFeedback, true, _bridgeStart == null ? "Bridge cancelled"
                : "Select opposite bank here or in a neighbouring site · click anchor to cancel");
            QueueRedraw();
            return true;
        }
        var result = bridge ? _campaign.TryBridge(_activeBuilding, _bridgeStart!.Value, bank)
            : _campaign.TryPlace(_activeBuilding, _tile, _hexOrdinal, cell);
        if (result.Success) _bridgeStart = null;
        if (!result.Success)
        {
            _ghostValid = false;
            _ghostError = result.Error;
            EmitSignal(SignalName.PlacementFeedback, false, result.Error);
            QueueRedraw();
            return false;
        }

        RefreshInstallations();
        UpdateGhost();

        var message = $"Placed {_activeBuilding.DisplayName} at {cell}";
        if (result.Warnings.Count > 0)
            message += $" · {string.Join(" · ", result.Warnings)}";

        EmitSignal(SignalName.BuildingsChanged, _installations.Count);
        EmitSignal(SignalName.PlacementFeedback, true, message);
        QueueRedraw();
        return true;
    }

    /// <summary>Removes the installation occupying a local grid cell.</summary>
    public bool RemoveAt(int q, int r)
    {
        var cell = new LocalCell(q, r);
        if (_campaign is null || _tile is null)
            return false;

        _campaign.TryGetAt(_tile, _hexOrdinal, cell, out var selected);
        if (selected?.Office != null && _campaign.HasLocalOffices(_tile.Entry.Index, selected.Id))
        {
            EmitSignal(SignalName.PlacementFeedback, false, "Remove subordinate local offices first.");
            return false;
        }
        if (selected?.DefId == EngineFactoryState.BuildingId
            && _campaign.Factory(selected.Id) is { Queue.Count: > 0 })
        {
            EmitSignal(SignalName.PlacementFeedback, false, "Cancel this factory's orders in Hardware → Factories before removing it.");
            return false;
        }

        if (!_campaign.TryRemove(_tile, _hexOrdinal, cell, out var building) || building is null)
        {
            EmitSignal(SignalName.PlacementFeedback, false, $"No installation at {cell}");
            return false;
        }

        RefreshInstallations();
        UpdateGhost();
        EmitSignal(SignalName.BuildingsChanged, _installations.Count);
        EmitSignal(SignalName.PlacementFeedback, true, $"Removed {building.DefId} at {cell} · construction cost refunded");
        QueueRedraw();
        return true;
    }

    /// <summary>Removes the installation under the current selection (or cursor).</summary>
    public bool RemoveSelected()
    {
        var index = _selected >= 0 ? _selected : _hovered;
        return index >= 0 && index < _cells.Length && RemoveAt(_cells[index].Q, _cells[index].R);
    }

    private BuildingInstance? HoveredInstallation => _hovered >= 0 && _campaign != null
        && _campaign.TryGetAt(_tile, _hexOrdinal, _cells[_hovered], out var building) ? building : null;

    public void ManageHabitat(Key key, bool shift)
    {
        if (_campaign == null || HoveredInstallation is not { } host)
        {
            EmitSignal(SignalName.PlacementFeedback, false, "Hover over a habitat first.");
            return;
        }
        var region = _tile.Entry.Index;
        (bool Success, string Message) result;
        if (key is Key.F6 or Key.F7 or Key.F8 or Key.F9)
        {
            var policy = _campaign.BudgetFor(host.Id);
            if (shift)
                result = _campaign.TryService(region, host.Id, key switch
                {
                    Key.F6 => ServiceKind.Preventive, Key.F7 => ServiceKind.Upgrade,
                    Key.F8 => ServiceKind.Rebuild, _ => ServiceKind.Restock
                });
            else if (policy == null)
                result = (false, "Hover over an office, or hold Shift to service this installation.");
            else
                result = _campaign.SetServicePolicy(host.Id, policy.Preventive ^ (key == Key.F6),
                    policy.Upgrades ^ (key == Key.F7), policy.Rebuilds ^ (key == Key.F8),
                    policy.Restock ^ (key == Key.F9));
        }
        else if (key == Key.F10)
        {
            result = host.Office?.HeadquartersId is Guid parent
                ? _campaign.SetTemporaryDelegate(parent, host.Id, host.Office.DelegateId == null)
                : (false, "Hover over an isolated local office.");
        }
        else if (key == Key.L)
        {
            result = _campaign.TryReassignRegion(region, host.Id);
        }
        else if (key is Key.B or Key.P or Key.N)
        {
            var budget = _campaign.BudgetFor(host.Id);
            result = budget == null ? (false, "Hover over an administrative office.") : key switch
            {
                Key.B => _campaign.SetDistrictPolicy(host.Id, Math.Max(0, budget.MonthlyLimit + (shift ? -10000 : 10000)),
                    budget.TechnicalRepairs, budget.EnvironmentalRepairs),
                Key.P => _campaign.SetDistrictPolicy(host.Id, budget.MonthlyLimit,
                    shift ? budget.TechnicalRepairs : !budget.TechnicalRepairs,
                    shift ? !budget.EnvironmentalRepairs : budget.EnvironmentalRepairs),
                _ => shift ? _campaign.DeclineRequest(host.Id)
                    : _campaign.GrantSupplement(host.Id, budget.Request?.Shortfall ?? 10000)
            };
        }
        else if (key == Key.K && host.Office?.Staff is { } person)
        {
            _transferId = _transferId == person.Id ? null : person.Id;
            result = (true, _transferId == null ? "Transfer cancelled."
                : "Hover a matching vacancy on this body and press K. Press K here to cancel.");
        }
        else if (key == Key.K)
        {
            result = _transferId is Guid id ? _campaign.TryTransferSpecialist(id, region, host.Id)
                : (false, "Press K over a staffed office first.");
            if (result.Success) _transferId = null;
        }
        else if (key == Key.J && shift)
        {
            if (host.Office?.SpecialistId == _transferId) _transferId = null;
            result = _campaign.TryDismissSpecialist(region, host.Id);
        }
        else
        {
            result = key == Key.J ? _campaign.TryHireAdministrator(region, host.Id)
                : _campaign.TryUpgradeHabitat(region, host.Id);
        }
        EmitSignal(SignalName.PlacementFeedback, result.Success, result.Message);
        QueueRedraw();
    }

    public string? HabitatHint()
    {
        if (_campaign == null || HoveredInstallation is not { } host
            || CampaignState.OfficeName(host.DefId) is not string name
            || !_campaign.Registry.TryGet(host.DefId, out var def) || def == null)
            return null;
        if (host.Office == null) return $"U · {name} (−30% housing)";
        var status = _campaign.OfficeStatus(_tile.Entry.Index, host.Id);
        return $"{name} · {host.CrewCapacity(def):0.#} crew · {status}";
    }

    public string[] PersonnelDetails()
    {
        if (_campaign == null || HoveredInstallation is not { } host)
            return Array.Empty<string>();
        var lines = new List<string>();
        if (host.Service.Upgraded) lines.Add("Reliability upgraded");
        if (host.Service.ProtectedUntil > _campaign.Meta.GameTimeHours)
            lines.Add($"Preventive service · {host.Service.ProtectedUntil - _campaign.Meta.GameTimeHours:0.#} h left");
        if (host.Service.Pending is { } job)
            lines.Add($"{job.Kind} · {job.Blocked ?? job.Progress.ToString("P0")}");
        if (host.Office is not { } office) return lines.ToArray();
        var status = _campaign.OfficeStatus(_tile.Entry.Index, host.Id);
        if (status == AdministrationStatus.Suspended)
            lines.Add(host.Paused ? "Resume the habitat" : host.Status != BuildingStatus.Operational || host.Capacity <= 0
                ? "Restore habitat operation" : office.Staff == null ? "Vacant position" : "Unpaid · restore payroll");
        if (status == AdministrationStatus.Degraded && office.HeadquartersId is Guid parent)
        {
            if (!_campaign.IsOfficeActive(office.HeadquartersRegion ?? _tile.Entry.Index, parent))
                lines.Add("SOM offline · repair, resume or staff HQ");
            else
            {
                lines.Add("Broken coverage · restore relay offices");
                lines.Add(office.DelegateId == null ? "F10 appoint temporary delegate" : "F10 end temporary delegation");
            }
            lines.Add(office.DelegateId == null ? "Isolated · 50% AC · last policy" : "Temporary SOM link · full AC");
        }
        if (office.Staff is { } person)
        {
            var efficiency = _campaign.ManagementEfficiency(_tile.Entry.Index, host.Id);
            lines.Add($"{person.Id.ToString("N")[..8]} · {person.ExperienceHours:0.##} h · {person.HourlySalary:0.##} cr/h");
            lines.Add($"Skill {person.Competence:P1} · efficiency {efficiency:P1}");
            lines.Add((_transferId == person.Id ? "K cancel transfer" : "K transfer") + " · Shift+J dismiss");
        }
        else
            lines.Add($"J hire · {Specialist.Salary(office.Role):0} cr/h"
                + (_transferId.HasValue ? " · K transfer here" : ""));

        if (_campaign.Workload(host.Id) is { } work && _campaign.BudgetFor(host.Id) is { } budget)
        {
            lines.Add($"AC {work.Load:0.##} / {work.Capacity:0.##} · coordination {work.Coordination:0.#}");
            lines.Add(work.ResponseHours is not double delay ? "Response suspended"
                : $"{(work.Load > work.Capacity ? "Overloaded" : "Normal")} · response {delay:0.##} game h");
            if (status == AdministrationStatus.Operational)
                lines.Add("L assign this region to this office");
            else if (status == AdministrationStatus.Degraded)
                lines.Add("Existing claims only");
            lines.Add($"SOM {(office.HeadquartersId ?? host.Id).ToString("N")[..8]} · {budget.Spent:N0} cr spent");
            lines.Add($"{budget.Expenses.Count(e => e.CompletedGameHour != null)} completed operations");
            if (budget.Expenses.LastOrDefault() is { } last)
                lines.Add($"Last {last.Cause} {last.Credits:N0} cr · hour {last.GameHour:N1}");
            if (office.Isolation != null)
            {
                lines.Add($"Local authority · {budget.Remaining:N0} cr left");
                lines.Add($"Technical {budget.TechnicalRepairs} · hazards {budget.EnvironmentalRepairs}");
                lines.Add($"Upkeep {budget.Preventive} · upgrade {budget.Upgrades}");
                lines.Add($"Rebuild {budget.Rebuilds} · restock {budget.Restock}");
                return lines.ToArray();
            }
            lines.Add($"B / Shift+B limit ±10k · {budget.MonthlyLimit:N0} cr/mo");
            lines.Add($"Available {budget.Remaining:N0} · extra {budget.Supplement:N0} cr");
            lines.Add($"P technical {(budget.TechnicalRepairs ? "on" : "off")} · Ctrl+Shift+P hazards {(budget.EnvironmentalRepairs ? "on" : "off")}");
            lines.Add($"F6 upkeep {budget.Preventive} · F7 upgrade {budget.Upgrades}");
            lines.Add($"F8 rebuild {budget.Rebuilds} · F9 restock {budget.Restock}");
            lines.Add("Shift + F6–F9 to perform once");
            var jobs = _campaign.DistrictJobs(host.Id);
            lines.Add($"{jobs.Count(j => j.Blocked == null)} waiting · {jobs.Count(j => j.Blocked != null)} blocked");
            if (jobs.FirstOrDefault(j => j.Blocked != null) is { } blocked)
                lines.Add($"{blocked.Kind} · {blocked.Blocked}");
            if (budget.Request is { } request)
            {
                lines.Add($"{request.Repairs} operations · estimate {request.EstimatedCost:N0} cr");
                lines.Add($"N grant {request.Shortfall:N0} cr · Shift+N decline");
            }
            else lines.Add(budget.Declined ? "Requests muted · N add 10k once" : "N add 10k this month");
        }
        return lines.ToArray();
    }

    public bool ShowsFootprints { get; private set; }

    public void ToggleFootprintOverlay()
    {
        ShowsFootprints = !ShowsFootprints;
        QueueRedraw();
    }

    /// <summary>Selects the previous/next building definition.</summary>
    public void CycleActiveBuilding(int direction)
    {
        if (_buildingChoices.Count == 0)
            return;

        var index = _activeBuilding is null
            ? 0
            : _buildingChoices.FindIndex(def => def.Id == _activeBuilding.Id);
        if (index < 0)
            index = 0;

        index = ((index + direction) % _buildingChoices.Count + _buildingChoices.Count) % _buildingChoices.Count;
        SetActiveBuilding(_buildingChoices[index].Id);
    }

    /// <summary>Selects a building definition by id.</summary>
    public bool SetActiveBuilding(string defId)
    {
        var def = _buildingChoices.FirstOrDefault(candidate => candidate.Id == defId);
        if (def is null)
            return false;

        _activeBuilding = def;
        EmitSignal(SignalName.ActiveBuildingChanged, def.Id);
        UpdateGhost();
        QueueRedraw();
        return true;
    }

    private void HandleMouseButton(InputEventMouseButton button)
    {
        switch (button.ButtonIndex)
        {
            case MouseButton.WheelUp when button.Pressed:
                ZoomBy(1.12f, button.Position);
                break;

            case MouseButton.WheelDown when button.Pressed:
                ZoomBy(1f / 1.12f, button.Position);
                break;

            case MouseButton.Left:
                if (button.Pressed)
                {
                    _dragging = true;
                    _dragStart = button.Position;
                    _lastMouse = button.Position;
                }
                else if (_dragging)
                {
                    _dragging = false;
                    if (button.Position.DistanceTo(_dragStart) <= DragThresholdPixels)
                        SelectHovered();
                }

                break;

            case MouseButton.Right:
                _panning = button.Pressed;
                _lastMouse = button.Position;
                break;
        }
    }

    private void HandleMouseMotion(InputEventMouseMotion motion)
    {
        if (_panning || _dragging)
        {
            _pan += motion.Position - _lastMouse;
            _lastMouse = motion.Position;
            if (_dragging)
                _hovered = -1;

            UpdateGhost();
            QueueRedraw();
            return;
        }

        UpdateHover(motion.Position);
    }

    private void ZoomBy(float factor, Vector2 anchor)
    {
        var before = _zoom;
        _zoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
        if (Mathf.IsEqualApprox(before, _zoom))
            return;

        var origin = _center + _pan;
        _pan += (anchor - origin) * (1f - _zoom / before);
        QueueRedraw();
    }

    private void UpdateHover(Vector2 mouse)
    {
        var hit = Pick(mouse);
        if (hit == _hovered)
            return;

        _hovered = hit;
        UpdateGhost();
        QueueRedraw();

        if (hit < 0)
        {
            EmitSignal(SignalName.HexHovered, -1, -1);
            return;
        }

        var cell = _cells[hit];
        EmitSignal(SignalName.HexHovered, cell.Q, cell.R);
    }

    private void SelectHovered()
    {
        if (_hovered < 0)
        {
            _selected = -1;
            QueueRedraw();
            return;
        }

        var cell = _cells[_hovered];
        _selected = _hovered;
        EmitSignal(SignalName.HexSelected, cell.Q, cell.R);
        PlaceAt(cell.Q, cell.R);
    }

    private int Pick(Vector2 mouse)
    {
        if (_isoCenters.Length == 0)
            return -1;

        var scale = _pixelsPerUnit * _zoom;
        var maxDistance = Mathf.Max(8f, _cellRadiusIso * scale * 1.05f);
        var maxDistanceSquared = maxDistance * maxDistance;

        var best = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < _isoCenters.Length; i++)
        {
            var distance = ToScreen(_isoCenters[i], scale).DistanceSquaredTo(mouse);
            if (distance < bestDistance && distance <= maxDistanceSquared)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }

    private void RefreshInstallations()
    {
        if (_campaign is null || _tile is null)
        {
            _installations = Array.Empty<BuildingInstance>();
            return;
        }

        var parent = (ulong)_tile.Cells[_hexOrdinal];
        _installations = _campaign.Buildings(_tile.Entry.Index)
            .Where(building => (ulong)building.ParentHex == parent)
            .ToArray();
    }

    private void UpdateGhost()
    {
        _ghostFootprint = Array.Empty<LocalCell>();
        _ghostValid = false;
        _ghostError = string.Empty;

        if (_campaign is null || _tile is null || _activeBuilding is null || _hovered < 0)
            return;

        var cell = _cells[_hovered];
        var result = _bridgeStart is {} start && _bridgeType == _activeBuilding.Id
            ? _campaign.TryBridge(_activeBuilding, start, new Bank((ulong)_tile.Cells[_hexOrdinal], cell), true)
            : _campaign.Preview(_activeBuilding, _tile, _hexOrdinal, cell);
        _bridgeQuote = EarthBuildings.IsBridge(_activeBuilding.Id) ? result.Warnings.FirstOrDefault() : null;
        _ghostFootprint = result.LocalFootprint;
        _ghostValid = result.Success;
        _ghostError = result.Success ? string.Empty : result.Error;
    }

    private void BuildGeometry()
    {
        _cells = LocalGrid.Cells.ToArray();
        _indexByCell.Clear();
        _planeCenters = new Vector2[_cells.Length];
        _planeCorners = new Vector2[_cells.Length][];
        _isoCenters = new Vector2[_cells.Length];
        _isoCorners = new Vector2[_cells.Length][];
        _fills = new Color[_cells.Length];

        var biome = _world.Biomes[_tile[_hexOrdinal].BiomeCode];

        for (var i = 0; i < _cells.Length; i++)
        {
            var cell = _cells[i];
            _indexByCell[cell] = i;

            var center = AxialToPlane(cell);
            var corners = new Vector2[6];
            for (var v = 0; v < corners.Length; v++)
            {
                var angle = (v * 60f - 30f) * Mathf.Pi / 180f;
                corners[v] = center + new Vector2(
                    Mathf.Cos(angle) * CellRadius,
                    Mathf.Sin(angle) * CellRadius);
            }

            _planeCenters[i] = center;
            _planeCorners[i] = corners;
            _isoCenters[i] = IsoProjection.Project(center, 0f);
            _isoCorners[i] = corners.Select(corner => IsoProjection.Project(corner, 0f)).ToArray();

            // Deterministic subtle variation keeps the tray readable without
            // pretending the parent hex has sub-cell elevation data.
            var shade = 0.84f + 0.04f * ((cell.Q - cell.R + 9) % 3);
            var parentFill = BiomePalette.For(biome.Id);
            if (_campaign?.Rivers is {} rivers)
            {
                var ground = rivers.At(_tile.Cells[_hexOrdinal], biome, cell);
                parentFill = ground.Bank ? new Color("a5b382") : ground.Water >= 0 ? new Color("268ad1")
                    : BiomePalette.For(biome.WaterKind == WaterKind.River ? "earth.plains" : biome.Id);
            }
            _fills[i] = new Color(
                parentFill.R * shade,
                parentFill.G * shade,
                parentFill.B * shade,
                1f);
        }

        _order = Enumerable.Range(0, _cells.Length)
            .OrderByDescending(i => IsoProjection.Depth(_planeCenters[i]))
            .ToArray();

        _cellRadiusIso = EstimateCellRadius();
        BuildOutlines();
        _meshDirty = true;
        FitView();
    }

    // Clip the geographic channel to the playable 37-cell disk. This keeps
    // narrow streams visible even where no local cell is completely wet.
    private List<Vector2> ChannelMesh()
    {
        var result = new List<Vector2>();
        var hex = _tile.Cells[_hexOrdinal];
        if (_campaign?.Rivers?.Get(hex) is not {} parts ||
            _tile.Biome(_hexOrdinal, _world.Biomes).WaterKind is WaterKind.Lake or WaterKind.Ocean)
            return result;
        var origin = RiverNetwork.Footprint(hex, default).Centroid.Coordinate;
        var next = RiverNetwork.Footprint(hex, new LocalCell(1, 0)).Centroid.Coordinate;
        double scaleX = CellRadius * Math.Sqrt(3) / (next.X - origin.X);
        double scaleY = scaleX / Math.Cos(origin.Y * Math.PI / 180);
        foreach (var part in parts.Where(p => p.Wet))
        foreach (var triangle in part.Triangles.Chunk(3))
        {
            var points = triangle.Select(p => new Vector2((float)((p.X - origin.X) * scaleX),
                (float)((origin.Y - p.Y) * scaleY))).ToArray();
            foreach (var hexagon in _planeCorners)
            foreach (var polygon in Geometry2D.IntersectPolygons(points, hexagon))
            {
                for (int i = 2; i < polygon.Length; i++)
                {
                    result.Add(IsoProjection.Project(polygon[0], 0));
                    result.Add(IsoProjection.Project(polygon[i-1], 0));
                    result.Add(IsoProjection.Project(polygon[i], 0));
                }
            }
        }
        return result;
    }

    private void BuildMesh()
    {
        const int perCell = 18 + 36; // top fan (6 triangles) + six wall quads
        var channel = ChannelMesh();
        var vertices = new Vector2[_cells.Length * perCell + channel.Count];
        var colors = new Color[vertices.Length];
        var index = 0;

        foreach (var i in _order)
        {
            var iso = _isoCorners[i];
            var plane = _planeCorners[i];
            var fill = _fills[i];
            var n = iso.Length;

            for (var v = 0; v < n; v++)
            {
                var next = (v + 1) % n;
                var topA = iso[v];
                var topB = iso[next];
                var bottomA = topA + new Vector2(0f, SlabDepth);
                var bottomB = topB + new Vector2(0f, SlabDepth);

                var edge = plane[next] - plane[v];
                var normal = new Vector2(edge.Y, -edge.X).Normalized();
                var shade = 0.42f + 0.20f * Mathf.Max(0f, normal.Dot(LightDirection));
                var wall = new Color(fill.R * shade, fill.G * shade, fill.B * shade, 1f);

                vertices[index] = topA;
                colors[index++] = wall;
                vertices[index] = topB;
                colors[index++] = wall;
                vertices[index] = bottomB;
                colors[index++] = wall;

                vertices[index] = topA;
                colors[index++] = wall;
                vertices[index] = bottomB;
                colors[index++] = wall;
                vertices[index] = bottomA;
                colors[index++] = wall;
            }

            var top = new Color(
                Mathf.Min(1f, fill.R * 1.04f),
                Mathf.Min(1f, fill.G * 1.04f),
                Mathf.Min(1f, fill.B * 1.04f),
                1f);
            var center = _isoCenters[i];

            for (var v = 0; v < n; v++)
            {
                vertices[index] = center;
                colors[index++] = top;
                vertices[index] = iso[v];
                colors[index++] = top;
                vertices[index] = iso[(v + 1) % n];
                colors[index++] = top;
            }
        }

        foreach (var point in channel)
        {
            vertices[index] = point;
            colors[index++] = new Color("268ad1");
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Color] = colors;

        _mesh = new ArrayMesh();
        _mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _meshDirty = false;
    }

    private void BuildOutlines()
    {
        var count = 0;
        foreach (var corners in _isoCorners)
            count += corners.Length * 2;

        _outlinePoints = new Vector2[count];
        var index = 0;
        foreach (var corners in _isoCorners)
        {
            for (var v = 0; v < corners.Length; v++)
            {
                _outlinePoints[index++] = corners[v];
                _outlinePoints[index++] = corners[(v + 1) % corners.Length];
            }
        }
    }

    private void DrawGridOutlines(float scale)
    {
        var screen = ScreenBuffer(_outlinePoints.Length);
        for (var i = 0; i < _outlinePoints.Length; i++)
            screen[i] = ToScreen(_outlinePoints[i], scale);

        DrawMultiline(screen, BorderColor, 1f, false);
    }

    private void DrawInstallations(float scale)
    {
        Vector2 PositionFor(LocalCell cell) => ToScreen(IsoProjection.Project(AxialToPlane(cell), 0), scale);
        var cellRadius = CellRadius * scale;
        if (_bridgeStart is {} anchor && anchor.Hex == (ulong)_tile.Cells[_hexOrdinal])
            DrawCellOutline(anchor.Cell, Colors.Gold, 3f, scale);
        foreach (var building in _installations)
        {
            var color = BuildingColor(building.DefId);
            var footprint = new Color(color.R, color.G, color.B, 0.45f);

            foreach (var cell in building.LocalFootprint)
                DrawCellOutline(cell, footprint, 1.5f, scale,
                    ShowsFootprints ? new Color(color.R, color.G, color.B, 0.32f) : null);
        }

        // A site may contain several copies of the same model at different stages.
        // Their parent hex is shared, so the regional connection graph does not apply.
        var bridges = _installations.Where(b => b.Span?.End.Hex == (ulong)b.ParentHex)
            .Select(b => new MapModels.Crossing(b, PositionFor(b.LocalCenter), PositionFor(b.Span!.End.Cell)));
        _models.Draw(_campaign!, _installations.Select(b => (b, PositionFor(b.LocalCenter))),
            [], cellRadius, 0, localSite: true, crossings: bridges);
        foreach (var building in _installations)
        {
            var screen = PositionFor(building.LocalCenter);
            var radius = Mathf.Max(5f, _cellRadiusIso * scale * 0.42f);
            if (_models.Shown(building))
            {
                radius = Mathf.Clamp(cellRadius * .12f, 3, 7);
                screen += new Vector2(.48f, .34f) * cellRadius;
            }
            var status = BuildingStatusColor(building.MapStatus);
            if (building.Span is {} span && span.End.Hex == (ulong)building.ParentHex)
            {
                var end = PositionFor(span.End.Cell);
                if (!_models.Shown(building) || building.HasDamage)
                {
                    var start = PositionFor(building.LocalCenter);
                    DrawLine(start, end, Colors.Black, 10, true);
                    DrawLine(start, end, building.HasDamage ? Colors.Red : Colors.Gold, 6, true);
                }
                DrawCircle(end, radius, status);
            }

            DrawCircle(screen, radius + 2f, new Color(0f, 0f, 0f, 0.75f));
            DrawCircle(screen, radius, status);

            if (building.Status == BuildingStatus.UnderConstruction)
                DrawArc(screen, radius + 4f, 0f, Mathf.Tau * (float)building.Progress, 20,
                    new Color(1f, 0.85f, 0.4f, 0.95f), 2f, true);
        }
    }

    private void DrawGhost(float scale)
    {
        if (_ghostFootprint.Count == 0)
            return;

        var color = _ghostValid
            ? new Color(0.35f, 1f, 0.55f)
            : new Color(1f, 0.35f, 0.3f);
        var fill = new Color(color.R, color.G, color.B, 0.32f);

        foreach (var cell in _ghostFootprint)
            DrawCellOutline(cell, fill, 2f, scale, fill);
    }

    private void DrawGhostLabel(float scale)
    {
        var cell = _cells[_hovered];
        var anchor = ToScreen(IsoProjection.Project(AxialToPlane(cell), 0f), scale)
                     + new Vector2(14f, -10f);
        var hint = HabitatHint();
        var text = _bridgeQuote ?? hint ?? (_ghostValid
            ? $"{_activeBuilding!.DisplayName} · place"
            : _ghostError);

        if (_bridgeQuote == null && text.Length > 64)
            text = text[..61] + "...";

        DrawString(_font, anchor, text, HorizontalAlignment.Left, -1, 11,
            hint != null || _ghostValid ? new Color(0.65f, 1f, 0.72f) : new Color(1f, 0.68f, 0.62f));
    }

    private void DrawCellOutline(LocalCell cell, Color color, float width, float scale, Color? fill = null)
    {
        var planeCenter = AxialToPlane(cell);
        var screen = ScreenBuffer(6);

        for (var v = 0; v < 6; v++)
        {
            var angle = (v * 60f - 30f) * Mathf.Pi / 180f;
            var corner = planeCenter + new Vector2(
                Mathf.Cos(angle) * CellRadius,
                Mathf.Sin(angle) * CellRadius);
            screen[v] = ToScreen(IsoProjection.Project(corner, 0f), scale);
        }

        if (fill is not null)
            DrawColoredPolygon(screen, fill.Value);

        DrawPolyline(Close(screen), color, width, true);
    }

    private void DrawCellOutline(int index, Color color, float width, float scale)
        => DrawCellOutline(_cells[index], color, width, scale);

    private Color BuildingColor(string defId)
    {
        if (_activeBuilding is not null && _activeBuilding.Id == defId
            && !string.IsNullOrWhiteSpace(_activeBuilding.FootprintColor))
            return Color.FromHtml(_activeBuilding.FootprintColor);

        if (_campaign is not null
            && _campaign.Registry.TryGet(defId, out var def)
            && def is not null
            && !string.IsNullOrWhiteSpace(def.FootprintColor))
            return Color.FromHtml(def.FootprintColor);

        return new Color(0.85f, 0.85f, 0.92f, 0.85f);
    }

    private static Color BuildingStatusColor(BuildingStatus status) => status switch
    {
        BuildingStatus.Planned => new Color(0.65f, 0.65f, 0.75f),
        BuildingStatus.UnderConstruction => new Color(1f, 0.78f, 0.32f),
        BuildingStatus.Operational => new Color(0.32f, 0.95f, 0.55f),
        BuildingStatus.Idle => new Color(0.45f, 0.72f, 1f),
        BuildingStatus.Damaged => new Color(0.95f, 0.5f, 0.3f),
        BuildingStatus.Destroyed => new Color(0.35f, 0.35f, 0.4f),
        _ => new Color(0.9f, 0.9f, 0.95f),
    };

    private void FitView()
    {
        if (_isoCorners.Length == 0)
            return;

        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var corners in _isoCorners)
        {
            foreach (var corner in corners)
            {
                min = new Vector2(Mathf.Min(min.X, corner.X), Mathf.Min(min.Y, corner.Y));
                max = new Vector2(Mathf.Max(max.X, corner.X), Mathf.Max(max.Y, corner.Y + SlabDepth));
            }
        }

        var size = GetViewportRect().Size;
        var span = new Vector2(Mathf.Max(max.X - min.X, 1e-6f), Mathf.Max(max.Y - min.Y, 1e-6f));
        var fit = Mathf.Min(size.X * 0.72f / span.X, size.Y * 0.74f / span.Y);

        _center = size * 0.5f + new Vector2(70f, 0f);
        _zoom = 1f;
        _pixelsPerUnit = fit;
        _pan = -((min + max) * 0.5f) * fit + new Vector2(-70f, 0f);
    }

    private float EstimateCellRadius()
    {
        var sum = 0f;
        var count = 0;
        for (var i = 0; i < _isoCenters.Length; i++)
        {
            foreach (var corner in _isoCorners[i])
            {
                sum += _isoCenters[i].DistanceTo(corner);
                count++;
            }
        }

        return count > 0 ? sum / count : 0.001f;
    }

    private Vector2 ToScreen(Vector2 iso, float scale) => _center + _pan + iso * scale;

    private Vector2[] ScreenBuffer(int length)
    {
        if (!_drawBuffers.TryGetValue(length, out var buffer))
        {
            buffer = new Vector2[length];
            _drawBuffers[length] = buffer;
        }

        return buffer;
    }

    private Vector2[] Close(Vector2[] polygon)
    {
        if (!_closedBuffers.TryGetValue(polygon.Length, out var closed))
        {
            closed = new Vector2[polygon.Length + 1];
            _closedBuffers[polygon.Length] = closed;
        }

        polygon.CopyTo(closed, 0);
        closed[^1] = polygon[0];
        return closed;
    }

    /// <summary>Pointy-top axial layout matching LocalGrid's distance metric.</summary>
    private static Vector2 AxialToPlane(LocalCell cell)
        => new(
            Mathf.Sqrt(3f) * (cell.Q + cell.R * 0.5f) * CellRadius,
            1.5f * cell.R * CellRadius);

    private void OnViewportResized()
    {
        if (IsLoaded)
            FitView();

        QueueRedraw();
    }
}

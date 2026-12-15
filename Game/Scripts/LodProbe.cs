using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using H3;
using H3.Extensions;
using H3.Model;
using Sim.Hex;
using Sim.World;

/// <summary>
/// Opt-in visual LOD preview for the H3 region window (D49–D53).
///
/// One zoom tier covers the viewport and an overscan margin. The globe mesh
/// remains underneath while budgeted builds prepare the next zoom tier.
/// All parent meshes share a gnomonic basis and a single pan/zoom transform.
///
/// Nothing here is authoritative simulation state: no Sim, save, manifest or
/// fingerprint changes are involved.
/// </summary>
public partial class LodProbe : Node2D
{
    /// <summary>Hovered region under the cursor, or 0 on a miss.</summary>
    [Signal]
    public delegate void RegionHoveredEventHandler(ulong regionIndex, string biomeId, int hexCount);

    /// <summary>Region clicked by the player while the globe LOD is engaged.</summary>
    [Signal]
    public delegate void RegionSelectedEventHandler(ulong regionIndex, string biomeId, int hexCount);

    private const float CrossfadeSeconds = 0.22f;
    private const float MinZoom = 1f;
    private const float MaxZoom = 128f;
    private const float Hysteresis = 0.95f;
    private const float LoadBudgetMs = 8f;
    private const int SpareParents = 96;
    private const float Overscan = 0.16f;
    // Conservative unit-sphere chord bound including the jagged footprint
    // of Res3 descendants (a parent edge is roughly 0.011 radians).
    private const float ParentReach = 0.018f;

    private static readonly int[] TierResolutions = { 3, 4, 5, 6, 7 };

    private static readonly float[] UpThresholds = BuildUpThresholds();
    private static readonly float[] DownThresholds =
        UpThresholds.Select(threshold => threshold * Hysteresis).ToArray();

    private readonly record struct TierBuild(ParentTile Tile, int Tier);

    private sealed class TierMesh
    {
        public required ArrayMesh Mesh { get; init; }
        public required MeshInstance2D Node { get; init; }
        public required int Cells { get; init; }
        public required long BuildMs { get; init; }
    }

    private sealed class ParentTile
    {
        public required H3Index Index { get; init; }
        public required Color BaseColor { get; init; }
        public TierMesh?[] Tiers { get; } = new TierMesh?[TierResolutions.Length];
        public int CurrentTier { get; set; } = -1;
        public int DesiredTier { get; set; } = -1;
        public int FromTier { get; set; } = -1;
        public float FadeElapsed { get; set; } = CrossfadeSeconds;
        public ulong LastUsed { get; set; }
        public bool Wanted { get; set; }
    }

    private BodyWorld _world = null!;
    public RiverNetwork? Rivers { get; init; }
    public CoastGeometry? Coast { get; init; }
    private H3Index _anchor;
    private Vector3 _center;
    private Vector3 _east;
    private Vector3 _north;
    private ImageTexture _white = null!;

    private readonly Dictionary<H3Index, ParentTile> _tiles = new();
    private readonly PriorityQueue<TierBuild, float> _buildQueue = new();
    private readonly HashSet<(H3Index, int)> _queued = new();
    private ShaderMaterial? _backdrop;
    public ImageTexture? SurfaceMap { get; init; }
    public bool UsesImagery { get; private set; }

    public void SyncOverlay()
    {
        UsesImagery = SurfaceMap is not null && _globe.UsesImagery;
        _backdrop!.SetShaderParameter("show_imagery", UsesImagery);
        _terrain.Visible = !UsesImagery;
        UpdateSelection();
    }
    private MoonGlobe _globe = null!;
    private Node2D _terrain = null!;
    private Node2D _riverLayer = null!;
    private const int TerrainZ = 10;
    private Rect2 _loadedPlane;
    private int _displayTier = -1;
    private ulong _clock;
    private H3Index _focus;
    private int _focusTier;

    private float _zoom = MinZoom;
    private float _sweepSeconds;
    private float _sweepTime;
    private float _stressSeconds;
    private float _stressTime;
    private float _logTime;
    private int _coverageMisses;

    private bool _dragging;
    private Vector2 _lastMouse;
    private Vector2 _pan;
    private Vector2 _pressPosition;
    private bool _pressActive;
    private bool _pressMoved;
    private ulong _hoverRegion;
    private Line2D? _selection;
    private ulong? _selectedRegion;
    public ulong? SelectedRegion
    {
        get => _selectedRegion;
        set
        {
            _selectedRegion = value;
            if (_tiles.Count > 0) UpdateSelection();
        }
    }
    private bool _holdFade;

    private int _loads;
    private int _evictions;
    private int _focusChanges;
    private long _lastLoadMs;
    private long _maxLoadMs;
    private long _maxWorkingSetMb;

    /// <summary>Current focus tier: 0 = Res 3 … 4 = Res 7.</summary>
    public int CurrentTier => _focusTier;

    /// <summary>H3 resolution drawn at the focus.</summary>
    public int CurrentResolution => ResolutionFor(_focusTier);

    // Both closest bands use the same Res6 mesh when coast geometry is present.
    private int MeshTier => CurrentResolution - TierResolutions[0];

    private int ResolutionFor(int tier) => Coast is null
        ? TierResolutions[tier] : Math.Min(TierResolutions[tier], _world.FineResolution);

    /// <summary>Current logarithmic camera zoom.</summary>
    public float Zoom => _zoom;

    /// <summary>Cells in the focus parent's currently selected tier.</summary>
    public int CellCount(int tier) => _tiles[_focus].Tiers[tier]?.Cells ?? 0;

    /// <summary>Queued tier builds not yet submitted to the GPU.</summary>
    public int PendingBuilds => _buildQueue.Count;

    /// <summary>Unit vector of the current focus, for handover to the globe camera.</summary>
    public Vector3 FocusUnit => CameraGround();

    /// <summary>Shows or hides the preview and toggles its input/process work.</summary>
    public void SetActive(bool active)
    {
        Visible = active;
        ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        SetProcess(active);
        SetProcessUnhandledInput(active);
    }

    /// <summary>Binds the probe to one region and builds the initial focus neighbourhood.</summary>
    public void Initialize(
        BodyWorld world,
        MoonGlobe globe,
        Vector3? cameraCenter,
        ulong parentIndex,
        float zoom,
        float sweepSeconds,
        float holdFadeFraction = -1f,
        float stressSeconds = 0f,
        float panX = 0f,
        float panY = 0f)
    {
        ClearTiles();
        _world = world;
        _globe = globe;
        _anchor = parentIndex != 0 ? new H3Index(parentIndex) : new H3Index(world.Regions[0].Index);
        _zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
        _sweepSeconds = Mathf.Max(0f, sweepSeconds);
        _stressSeconds = Mathf.Max(0f, stressSeconds);
        _coverageMisses = 0;
        _pan = new Vector2(panX, panY);
        _dragging = false;
        _hoverRegion = 0;
        _pressActive = false;
        _pressMoved = false;

        BuildBasis(_anchor);
        if (cameraCenter is { } unit)
        {
            var point = Project(unit);
            var size = GetViewportRect().Size;
            _pan -= new Vector2(point.X, -point.Y) * (Mathf.Min(size.X, size.Y) * 0.42f * _zoom);
        }
        _focus = CellFor(CameraGround());
        _focusTier = TierForZoom(_zoom, -1);
        BuildWhiteTexture();
        if (_backdrop is null)
        {
            _backdrop = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/GlobeCells.gdshader") };
            _backdrop.SetShaderParameter("local_map", true);
            if (SurfaceMap is not null)
                _backdrop.SetShaderParameter("surface_map", SurfaceMap);
            AddChild(new MeshInstance2D { Mesh = globe.BiomeMesh, Material = _backdrop, ZIndex = 8 });
            _terrain = new Node2D();
            AddChild(_terrain);
            // Keep the overview above coarse biomes and imagery. Fine terrain
            // fades over it with its own classified channel triangles.
            _riverLayer = new Node2D { ZIndex = TerrainZ + _world.FineResolution - TierResolutions[0] };
            _riverLayer.Draw += DrawRiverLines;
            AddChild(_riverLayer);
            GetViewport().SizeChanged += OnViewportChanged;
        }
        SyncOverlay();
        RefreshTiles(immediate: holdFadeFraction >= 0f || (cameraCenter is null && !UsesImagery));
        ApplyTransforms();
        TrackMemory();

        GD.Print($"lod probe: anchor={_anchor} focus={_focus} zoom={_zoom:F2} " +
                 $"tiers={TierChain()} focusTier={_focusTier} " +
                 $"overscan={Overscan:P0} tiles={_tiles.Count} pan={_pan} imagery={UsesImagery}");
        GD.Print($"lod memory: working set {WorkingSetMegabytes()} MB after initial build; " +
                 $"loads={_loads} maxLoad={_maxLoadMs} ms");

        if (holdFadeFraction >= 0f)
            HoldFocusCrossfade(holdFadeFraction);
    }

    public override void _Process(double delta)
    {
        if (_holdFade)
            return;

        var step = (float)delta;

        if (_sweepSeconds > 0f)
        {
            _sweepTime += step;
            var progress = (_sweepTime % _sweepSeconds) / _sweepSeconds;
            SetZoom(MinZoom * Mathf.Pow(MaxZoom / MinZoom, progress));
        }

        if (_stressSeconds > 0f)
        {
            _stressTime += step;
            var progress = (_stressTime % _stressSeconds) / _stressSeconds;
            var angle = progress * Mathf.Tau;
            var radius = Mathf.Min(GetViewportRect().Size.X, GetViewportRect().Size.Y) * 0.42f;
            var amplitude = radius * 0.8f;
            _pan = new Vector2(
                Mathf.Sin(angle) * amplitude,
                Mathf.Sin(angle * 1.3f + 0.7f) * amplitude * 0.7f);
            UpdateFocus();
            ApplyTransforms();

            _logTime += step;
            if (_logTime >= 1f)
            {
                _logTime = 0f;
                TrackMemory();
                if (_sweepSeconds == 0f && _focusTier > 0)
                    CheckCoverage();
                GD.Print($"lod stress: t={_stressTime:F1}s focus={_focus} tier={_focusTier} " +
                         $"overscan={Overscan:P0} tiles={_tiles.Count} " +
                         $"coverageMisses={_coverageMisses} " +
                         $"queue={_buildQueue.Count} loads={_loads} evictions={_evictions} " +
                         $"focusChanges={_focusChanges} maxLoad={_maxLoadMs}ms " +
                         $"workingSet={WorkingSetMegabytes()}MB");
            }
        }

        if (ProcessBuildQueue())
        {
            ApplyTransforms();
            QueueRedraw();
        }

        var fading = false;
        foreach (var tile in _tiles.Values)
        {
            if (tile.FromTier == tile.CurrentTier || tile.FadeElapsed >= CrossfadeSeconds)
                continue;
            tile.FadeElapsed += step;
            if (tile.FadeElapsed >= CrossfadeSeconds)
                tile.FromTier = tile.CurrentTier;
            ApplyTileAppearance(tile);
            fading = true;
        }

        if (fading)
            QueueRedraw();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton button:
                if (button.ButtonIndex == MouseButton.WheelUp && button.Pressed)
                    SetZoom(_zoom * 1.25f);
                else if (button.ButtonIndex == MouseButton.WheelDown && button.Pressed)
                    SetZoom(_zoom / 1.25f);
                else if (button.ButtonIndex == MouseButton.Right)
                {
                    _dragging = button.Pressed;
                    _lastMouse = button.Position;
                }
                else if (button.ButtonIndex == MouseButton.Left && button.Pressed)
                {
                    _pressPosition = button.Position;
                    _pressActive = true;
                    _pressMoved = false;
                }
                else if (button.ButtonIndex == MouseButton.Left && !button.Pressed)
                {
                    var wasClick = _pressActive && !_pressMoved;
                    _pressActive = false;
                    if (wasClick
                        && TryRegionAt(button.Position, out var selected, out var biomeId, out var hexCount))
                    {
                        EmitSignal(SignalName.RegionSelected, selected, biomeId, hexCount);
                    }
                }
                break;

            case InputEventMouseMotion motion when _dragging:
                if (_pressActive && _pressPosition.DistanceTo(motion.Position) > 5f)
                    _pressMoved = true;
                _pan += motion.Position - _lastMouse;
                _lastMouse = motion.Position;
                UpdateFocus();
                ApplyTransforms();
                QueueRedraw();
                break;

            case InputEventMouseMotion motion:
                if (_pressPosition.DistanceTo(motion.Position) > 5f)
                    _pressMoved = true;
                UpdateHover(motion.Position);
                break;
        }
    }

    // Sample actual H3 descendants independently of the frustum bounds,
    // including points 5% beyond each edge during automated drag runs.
    private void CheckCoverage()
    {
        var plane = ViewPlane(0.05f);
        for (var y = 0; y <= 4; y++)
        for (var x = 0; x <= 8; x++)
        {
            var p = plane.Position + plane.Size * new Vector2(x / 8f, y / 4f);
            var unit = (_center + _east * p.X - _north * p.Y).Normalized();
            var parent = HexGrid.Region(CellFor(unit, CurrentResolution), _world.RegionResolution);
            if (!_tiles.TryGetValue(parent, out var tile) || !tile.Wanted ||
                tile.CurrentTier < 0 || ResolutionFor(VisibleTier(tile)) != CurrentResolution)
                _coverageMisses++;
        }
    }

    private void UpdateHover(Vector2 screen)
    {
        var hit = TryRegionAt(screen, out var regionIndex, out var biomeId, out var hexCount)
            ? regionIndex
            : 0UL;
        if (hit == _hoverRegion)
            return;

        _hoverRegion = hit;
        if (UsesImagery) UpdateSelection();
        EmitSignal(SignalName.RegionHovered, hit, biomeId, hexCount);
    }

    /// <summary>Inverse of the shared gnomonic projection, mapped to a baked region parent.</summary>
    private bool TryRegionAt(
        Vector2 screen,
        out ulong regionIndex,
        out string biomeId,
        out int hexCount)
    {
        regionIndex = 0;
        biomeId = string.Empty;
        hexCount = 0;

        var size = GetViewportRect().Size;
        var radius = Mathf.Min(size.X, size.Y) * 0.42f;
        var origin = size * 0.5f + _pan;
        var projected = (screen - origin) / new Vector2(radius * _zoom, -radius * _zoom);
        var unit = (_center + _east * projected.X + _north * projected.Y).Normalized();
        var cell = CellFor(unit, _world.RegionResolution);
        // The imagery outline follows the exact Res3 polygon, including where
        // child footprints straddle the mathematical parent boundary.
        if (!UsesImagery && _tiles.TryGetValue(cell, out var tile) && tile.Wanted && tile.CurrentTier >= 0)
        {
            var hit = CellFor(unit, ResolutionFor(VisibleTier(tile)));
            cell = HexGrid.Region(hit, _world.RegionResolution);
        }

        if (!_world.TryGetRegionEntry((ulong)cell, out var entry))
            return false;

        regionIndex = entry.Index;
        hexCount = entry.HexCount;
        biomeId = _world.Biomes[entry.DominantBiomeCode].Id;
        return true;
    }

    private void SetZoom(float value)
    {
        var next = Mathf.Clamp(value, MinZoom, MaxZoom);
        if (Mathf.IsEqualApprox(next, _zoom))
            return;

        var tier = TierForZoom(next, _focusTier);
        _pan *= next / _zoom;
        _zoom = next;
        if (tier != _focusTier)
            GD.Print($"lod tier: {_focusTier}->{tier} at zoom {_zoom:F2} · " +
                     $"working set {WorkingSetMegabytes()} MB");
        UpdateFocus();
        ApplyTransforms();
        QueueRedraw();
    }

    private static int TierForZoom(float zoom, int currentTier)
    {
        if (currentTier < 0)
        {
            var tier = 0;
            while (tier < UpThresholds.Length && zoom >= UpThresholds[tier])
                tier++;
            return tier;
        }

        var next = Mathf.Clamp(currentTier, 0, TierResolutions.Length - 1);
        while (next < UpThresholds.Length && zoom >= UpThresholds[next])
            next++;
        while (next > 0 && zoom < DownThresholds[next - 1])
            next--;
        return next;
    }

    private static float[] BuildUpThresholds()
    {
        var thresholds = new float[TierResolutions.Length - 1];
        for (var i = 0; i < thresholds.Length; i++)
            thresholds[i] = MinZoom * Mathf.Pow(MaxZoom / MinZoom, (i + 1f) / TierResolutions.Length);
        return thresholds;
    }

    private string TierChain()
        => string.Join("/", Enumerable.Range(0, TierResolutions.Length).Select(ResolutionFor));

    private void UpdateFocus()
    {
        var cell = CellFor(CameraGround());
        var tier = TierForZoom(_zoom, _focusTier);
        var changedTier = tier != _focusTier;
        if (cell == _focus && !changedTier && HasMargin())
            return;

        if (cell != _focus)
        {
            _focus = cell;
            _focusChanges++;
            if (_focusChanges % 10 == 0)
                GD.Print($"lod focus: now {cell} (#{_focusChanges})");
        }

        _focusTier = tier;

        // Gnomonic projection is only trustworthy near its anchor. Once pans or
        // zooms carry the focus several parent cells away, re-anchor on the
        // focus and rebuild the window instead of stretching the old basis.
        if (ShouldRebase(cell))
        {
            Rebase(cell);
            return;
        }

        if (changedTier || !HasMargin() || !_tiles.TryGetValue(cell, out var tile) || !tile.Wanted)
            RefreshTiles();
    }

    private bool ShouldRebase(H3Index cell)
    {
        var anchorUnit = ToUnitVector(_anchor.ToLatLng());
        var cellUnit = ToUnitVector(cell.ToLatLng());
        return anchorUnit.DistanceTo(cellUnit) > 1.2f;
    }

    private void Rebase(H3Index cell)
    {
        if (cell == _anchor)
            return;

        var ground = CameraGround();
        ClearTiles();
        _anchor = cell;
        _focus = cell;
        BuildBasis(_anchor);
        var size = GetViewportRect().Size;
        _pan = Project(ground) * new Vector2(-1, 1) * (Mathf.Min(size.X, size.Y) * 0.42f * _zoom);
        // Queue the rebuild: a rebase is rare and must not put a full window
        // build into one 20 ms frame.
        RefreshTiles();
        ApplyTransforms();
        GD.Print($"lod rebase: anchor={_anchor} focus={_focus} " +
                 $"tier={_focusTier} zoom={_zoom:F2} tiles={_tiles.Count}");
    }

    private void ClearTiles()
    {
        foreach (var tile in _tiles.Values)
        {
            foreach (var tier in tile.Tiers)
            {
                if (tier is null)
                    continue;
                tier.Node.Mesh = null;
                tier.Node.QueueFree();
                tier.Mesh.Dispose();
            }
        }

        _tiles.Clear();
        _buildQueue.Clear();
        _queued.Clear();

        _displayTier = -1;
    }

    private void OnViewportChanged()
    {
        if (!Visible) return;
        UpdateFocus();
        ApplyTransforms();
    }

    // Same plane as Project, with Y pointing down. Refresh before the visible
    // rectangle consumes the last half of the prefetched margin.
    private Rect2 ViewPlane(float margin)
    {
        var size = GetViewportRect().Size;
        var scale = Mathf.Min(size.X, size.Y) * 0.42f * _zoom;
        return new Rect2((-size * (0.5f + margin) - _pan) / scale,
            size * (1f + 2f * margin) / scale);
    }

    private bool HasMargin()
    {
        var required = ViewPlane(Overscan * 0.5f);
        return _loadedPlane.Encloses(required) &&
               _loadedPlane.Size.X <= required.Size.X * 1.6f &&
               _loadedPlane.Size.Y <= required.Size.Y * 1.6f;
    }

    private IEnumerable<(H3Index Cell, float Priority)> WindowParents()
    {
        yield return (_focus, -1f);
        if (_focusTier == 0) yield break; // The globe mesh already covers Res3.

        // Test the sphere against four side planes, including parents whose
        // centres are outside the rectangle but whose children can overlap it.
        var left = (_east - _center * _loadedPlane.Position.X).Normalized();
        var right = (_center * _loadedPlane.End.X - _east).Normalized();
        var top = (-_north - _center * _loadedPlane.Position.Y).Normalized();
        var bottom = (_center * _loadedPlane.End.Y + _north).Normalized();
        var view = ViewPlane(0f);
        for (var i = 0; i < _world.Regions.Count; i++)
        {
            var unit = _globe.RegionCentroid(i);
            if (unit.Dot(_center) <= 0f || unit.Dot(left) < -ParentReach ||
                unit.Dot(right) < -ParentReach || unit.Dot(top) < -ParentReach ||
                unit.Dot(bottom) < -ParentReach)
                continue;
            var id = _world.Regions[i].Index;
            if (id == (ulong)_focus) continue;
            var point = Project(unit) * new Vector2(1f, -1f);
            var delta = (point - view.GetCenter()).Abs() * 2f / view.Size;
            yield return (new H3Index(id), Mathf.Max(delta.X, delta.Y));
        }
    }

    private void RefreshTiles(bool immediate = false)
    {
        _loadedPlane = ViewPlane(Overscan);
        _riverLayer.QueueRedraw();
        _buildQueue.Clear();
        _queued.Clear();
        foreach (var tile in _tiles.Values)
            tile.Wanted = false;

        var wanted = 0;
        // On cold entry there is no previous detailed tier to preserve.
        // Show the centre first instead of holding it behind offscreen work.
        if (_displayTier < 0) _displayTier = MeshTier;
        foreach (var (cell, priority) in WindowParents())
        {
            if (!_tiles.TryGetValue(cell, out var tile))
            {
                tile = new ParentTile { Index = cell, BaseColor = ColorFor(cell) };
                _tiles.Add(cell, tile);
            }

            wanted++;
            tile.Wanted = true;
            tile.LastUsed = ++_clock;
            tile.DesiredTier = MeshTier;
            if (tile.Tiers[MeshTier] is null)
                QueueTierBuild(tile, MeshTier, priority);
        }

        // Evict only off-screen history. Even a very wide window keeps all
        // of its parents, regardless of the size of the spare cache.
        foreach (var victim in _tiles.Values.Where(t => !t.Wanted)
                     .OrderBy(t => t.LastUsed).Take(_tiles.Count - wanted - SpareParents).ToArray())
            Evict(victim);

        foreach (var tile in _tiles.Values)
        {
            if (tile.Wanted && (MeshTier == _displayTier || tile.CurrentTier < 0))
                MaybeStartFade(tile);
            ApplyTileAppearance(tile);
        }
        if (immediate)
            ProcessBuildQueue(unlimited: true);
        PublishReadyTier();
    }

    // Start the zoom crossfade together so a partially built tier never
    // advances across the screen in manifest order.
    private void PublishReadyTier()
    {
        if (_buildQueue.Count != 0 || _displayTier == MeshTier) return;
        _displayTier = MeshTier;
        foreach (var tile in _tiles.Values)
            if (tile.Wanted) MaybeStartFade(tile);
    }

    private void QueueTierBuild(ParentTile tile, int tier, float priority = -1f)
    {
        if (tier < 0 || tier >= TierResolutions.Length)
            return;
        if (tile.Tiers[tier] is not null)
            return;
        if (!_queued.Add((tile.Index, tier)))
            return;
        _buildQueue.Enqueue(new TierBuild(tile, tier), priority);
    }

    private bool ProcessBuildQueue(bool unlimited = false)
    {
        if (_buildQueue.Count == 0)
            return false;

        var built = false;
        var stopwatch = Stopwatch.StartNew();
        while (_buildQueue.Count > 0)
        {
            var request = _buildQueue.Dequeue();
            _queued.Remove((request.Tile.Index, request.Tier));

            if (!request.Tile.Wanted || !_tiles.TryGetValue(request.Tile.Index, out var current)
                || !ReferenceEquals(current, request.Tile))
                continue;
            if (request.Tier != request.Tile.DesiredTier && request.Tier != request.Tile.CurrentTier)
                continue;

            EnsureTier(request.Tile, request.Tier);
            built = true;
            if (_displayTier == MeshTier || request.Tile.CurrentTier < 0)
                MaybeStartFade(request.Tile);

            if (!unlimited && stopwatch.Elapsed.TotalMilliseconds >= LoadBudgetMs)
                break;
        }
        PublishReadyTier();
        return built;
    }

    private void MaybeStartFade(ParentTile tile)
    {
        var target = tile.DesiredTier;
        if (target < 0 || tile.Tiers[target] is null)
            return;

        if (tile.CurrentTier < 0)
        {
            tile.CurrentTier = target;
            tile.FromTier = target;
            tile.FadeElapsed = CrossfadeSeconds;
            ApplyTileAppearance(tile);
            return;
        }

        if (tile.CurrentTier == target)
        {
            if (tile.FromTier != tile.CurrentTier && tile.FadeElapsed >= CrossfadeSeconds)
            {
                tile.FromTier = tile.CurrentTier;
                ApplyTileAppearance(tile);
            }
            return;
        }

        // A zoom sweep can interrupt a fade. Continue from the visually dominant
        // tier instead of restarting from a mesh that is almost transparent.
        var from = VisibleTier(tile);
        if (tile.Tiers[from] is null)
        {
            QueueTierBuild(tile, from);
            return;
        }
        if (from == target)
        {
            tile.CurrentTier = target;
            tile.FromTier = target;
            tile.FadeElapsed = CrossfadeSeconds;
            ApplyTileAppearance(tile);
            return;
        }

        tile.FromTier = from;
        tile.CurrentTier = target;
        tile.FadeElapsed = 0f;
        ApplyTileAppearance(tile);
        if (tile.Index == _focus)
            GD.Print($"lod crossfade: focus {from}->{target} " +
                     $"cells={tile.Tiers[target]?.Cells ?? 0} res={ResolutionFor(target)}");
    }

    private static int VisibleTier(ParentTile tile)
    {
        if (tile.FromTier == tile.CurrentTier || tile.FadeElapsed >= CrossfadeSeconds)
            return tile.CurrentTier;

        var t = Mathf.Clamp(tile.FadeElapsed / CrossfadeSeconds, 0f, 1f);
        var eased = t * t * (3f - 2f * t);
        var overAlpha = tile.FromTier < tile.CurrentTier ? eased : 1f - eased;
        return overAlpha >= 0.5f
            ? Math.Max(tile.FromTier, tile.CurrentTier)
            : Math.Min(tile.FromTier, tile.CurrentTier);
    }

    private void EnsureTier(ParentTile tile, int tier)
    {
        if (tile.Tiers[tier] is not null)
            return;

        var stopwatch = Stopwatch.StartNew();
        // A finer H3 boundary would cut across the Res6 coastline triangles.
        // Keep their exact footprint while the camera continues to zoom.
        var resolution = ResolutionFor(tier);
        var cells = tier == 0
            ? new[] { tile.Index }
            : tile.Index.GetChildrenForResolution(resolution).ToArray();
        var mesh = BuildMesh(cells, tile, resolution);
        var node = new MeshInstance2D
        {
            Mesh = mesh,
            Texture = _white,
            ZIndex = TerrainZ + tier + (resolution >= _world.FineResolution ? 1 : 0),
        };
        node.Visible = false;
        _terrain.AddChild(node);

        stopwatch.Stop();
        tile.Tiers[tier] = new TierMesh
        {
            Mesh = mesh,
            Node = node,
            Cells = cells.Length,
            BuildMs = stopwatch.ElapsedMilliseconds,
        };
        _loads++;
        _lastLoadMs = stopwatch.ElapsedMilliseconds;
        _maxLoadMs = Math.Max(_maxLoadMs, _lastLoadMs);
        if (_lastLoadMs >= 5 || _loads <= 7)
            GD.Print($"lod load: parent={tile.Index} tier={tier} res={resolution} " +
                     $"cells={cells.Length} ms={_lastLoadMs}");
    }

    private void Evict(ParentTile tile)
    {
        foreach (var tier in tile.Tiers)
        {
            if (tier is null)
                continue;
            tier.Node.Mesh = null;
            tier.Node.QueueFree();
            tier.Mesh.Dispose();
        }

        _tiles.Remove(tile.Index);
        _evictions++;
        if (_evictions % 10 == 0)
            GD.Print($"lod evict: parent={tile.Index} (#{_evictions}) tiles={_tiles.Count}");
    }

    private ArrayMesh BuildMesh(H3Index[] cells, ParentTile tile, int resolution)
    {
        var vertices = new List<Vector3>(cells.Length * 18);
        var colors = new List<Color>(cells.Length * 18);
        Func<Vector3, Vector2> project = Project;
        var codes = resolution > _world.RegionResolution &&
                    _world.TryGetRegionEntry((ulong)tile.Index, out _)
            ? _world.Geography.Biomes((ulong)tile.Index, resolution)
            : null;

        for (var i = 0; i < cells.Length; i++)
        {
            var boundary = cells[i].GetCellBoundaryVertices().ToList();
            var sum = Vector3.Zero;
            foreach (var vertex in boundary)
                sum += ToUnitVector(vertex);

            var origin = Project(sum.Normalized());
            var key = resolution > _world.FineResolution
                ? HexGrid.Region(cells[i], _world.FineResolution)
                : cells[i];
            var biome = codes is null ? null : _world.Biomes[codes[(ulong)key]];
            if (Rivers != null && biome?.WaterKind == Sim.Biomes.WaterKind.River
                && _world.Biomes.TryGetById("earth.plains", out var plains)) biome = plains;
            var land = resolution == _world.FineResolution && biome is not null
                ? Coast?.Project((ulong)key, biome.WaterKind, project) : null;
            var fill = land is not null ? CoastWindow.Sea :
                biome is null ? tile.BaseColor : BiomePalette.For(biome.Id);

            for (var v = 0; v < boundary.Count; v++)
            {
                WriteVertex(origin, fill, vertices, colors);
                WriteVertex(Project(ToUnitVector(boundary[v])), fill, vertices, colors);
                WriteVertex(Project(ToUnitVector(boundary[(v + 1) % boundary.Count])), fill, vertices, colors);
            }
            if (resolution == _world.FineResolution && Rivers?.Get((ulong)key) is {} parts && biome?.IsWater == false)
                foreach (var part in parts.Where(p => p.Wet))
                    foreach (var point in part.Triangles)
                        WriteVertex(Project(ToUnitVector(new LatLng(point.Y * Math.PI / 180, point.X * Math.PI / 180))),
                            CoastWindow.ChannelColor(part.Level), vertices, colors);
            if (land is not null)
                foreach (var vertex in land)
                    WriteVertex(vertex, CoastWindow.Land, vertices, colors);
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();

        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private Color ColorFor(H3Index cell) =>
        _world.TryGetRegionEntry((ulong)cell, out var entry)
            ? BiomePalette.For(_world.Biomes[entry.DominantBiomeCode].Id)
            : Colors.Gray;

    private void UpdateSelection()
    {
        if (_selection is null)
        {
            _selection = new Line2D { Closed = true, Width = 2f, DefaultColor = Colors.White, ZIndex = 20 };
            AddChild(_selection);
        }
        var outlined = UsesImagery ? _hoverRegion : _selectedRegion;
        if (outlined is not ulong id || id == 0 || ToUnitVector(new H3Index(id).ToLatLng()).Dot(_center) <= 0.2f)
        {
            _selection.Visible = false;
            return;
        }
        var size = GetViewportRect().Size;
        var radius = Mathf.Min(size.X, size.Y) * 0.42f * _zoom;
        var scale = new Vector2(radius, -radius);
        _selection.Points = new H3Index(id).GetCellBoundaryVertices()
            .Select(v => size * 0.5f + _pan + Project(ToUnitVector(v)) * scale).ToArray();
        _selection.Visible = true;
    }

    private void BuildBasis(H3Index anchor)
    {
        var boundary = anchor.GetCellBoundaryVertices().ToList();
        var sum = Vector3.Zero;
        foreach (var vertex in boundary)
            sum += ToUnitVector(vertex);

        _center = sum.Normalized();
        _east = _center.Cross(Vector3.Up);
        if (_east.LengthSquared() < 1e-6f)
            _east = Vector3.Right;
        _east = _east.Normalized();
        _north = _east.Cross(_center).Normalized();
    }

    private void BuildWhiteTexture()
    {
        if (_white is not null)
            _white.Dispose();

        var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.Fill(Colors.White);
        _white = ImageTexture.CreateFromImage(image);
    }

    // One fixed gnomonic basis for every parent: H3 child vertices on a shared
    // parent edge are the same points for both sides, so they project to the
    // same screen positions and there is no seam between differing tiers.
    private Vector2 Project(Vector3 unit)
    {
        var denominator = Mathf.Max(0.2f, unit.Dot(_center));
        return new Vector2(unit.Dot(_east), unit.Dot(_north)) / denominator;
    }

    private Vector3 CameraGround()
    {
        var size = GetViewportRect().Size;
        var radius = Mathf.Min(size.X, size.Y) * 0.42f;
        var x = -_pan.X / (radius * _zoom);
        var y = _pan.Y / (radius * _zoom);
        return (_center + _east * x + _north * y).Normalized();
    }

    private static H3Index CellFor(Vector3 unit, int resolution = 3)
    {
        var latitude = (float)Math.Asin(Math.Clamp(unit.Y, -1f, 1f));
        var longitude = (float)Math.Atan2(unit.Z, unit.X);
        return H3Index.FromLatLng(new LatLng(latitude, longitude), resolution);
    }

    private static void WriteVertex(
        Vector2 point,
        Color color,
        List<Vector3> vertices,
        List<Color> colors)
    {
        vertices.Add(new Vector3(point.X, point.Y, 0f));
        colors.Add(color);
    }

    private static Vector3 ToUnitVector(LatLng latLng)
    {
        var cosLat = Math.Cos(latLng.Latitude);
        return new Vector3(
            (float)(cosLat * Math.Cos(latLng.Longitude)),
            (float)Math.Sin(latLng.Latitude),
            (float)(cosLat * Math.Sin(latLng.Longitude)));
    }

    private void DrawRiverLines()
    {
        if (_globe.RiverLines.Count == 0) return;

        // Cache the overscan window in local pixels so panning only moves the node.
        var segments = new List<Vector2>();
        var scale = _terrain.Scale.X;
        foreach (var line in _globe.RiverLines)
        {
            Vector2? previous = null;
            foreach (var unit in line)
            {
                if (unit.Dot(_center) <= 0f) { previous = null; continue; }
                var point = Project(unit) * new Vector2(1f, -1f);
                if (previous is { } start &&
                    _loadedPlane.Intersects(new Rect2(start, point - start).Abs(), true))
                {
                    segments.Add(start * scale);
                    segments.Add(point * scale);
                }
                previous = point;
            }
        }
        if (segments.Count > 0)
            _riverLayer.DrawMultiline(segments.ToArray(), MoonGlobe.RiverColor, MoonGlobe.RiverWidth(_zoom), true);
    }

    private void ApplyTransforms()
    {
        if (UsesImagery && IsVisibleInTree()) UpdateHover(GetViewport().GetMousePosition());
        UpdateSelection();
        var size = GetViewportRect().Size;
        var radius = Mathf.Min(size.X, size.Y) * 0.42f;
        var scale = new Vector2(radius * _zoom, -radius * _zoom);
        var origin = size * 0.5f + _pan;
        _backdrop?.SetShaderParameter("map_center", _center);
        _backdrop?.SetShaderParameter("map_east", _east);
        _backdrop?.SetShaderParameter("map_north", _north);
        _backdrop?.SetShaderParameter("globe_center", origin);
        _backdrop?.SetShaderParameter("globe_scale", scale.X);

        _riverLayer.Position = origin;
        if (_terrain.Scale != scale) _riverLayer.QueueRedraw();
        _terrain.Position = origin;
        _terrain.Scale = scale;
    }

    private static void ApplyTileAppearance(ParentTile tile)
    {
        var fading = tile.FromTier != tile.CurrentTier && tile.FadeElapsed < CrossfadeSeconds;
        var t = fading ? Mathf.Clamp(tile.FadeElapsed / CrossfadeSeconds, 0f, 1f) : 1f;
        var eased = t * t * (3f - 2f * t);
        var under = Math.Min(tile.FromTier, tile.CurrentTier);
        var over = Math.Max(tile.FromTier, tile.CurrentTier);
        var overAlpha = fading
            ? tile.FromTier < tile.CurrentTier ? eased : 1f - eased
            : 0f;

        for (var i = 0; i < tile.Tiers.Length; i++)
        {
            var tier = tile.Tiers[i];
            if (tier is null)
                continue;

            float alpha;
            if (!fading)
                alpha = i == tile.CurrentTier ? 1f : 0f;
            else if (i == under)
                alpha = 1f;
            else if (i == over)
                alpha = overAlpha;
            else
                alpha = 0f;

            tier.Node.Visible = tile.Wanted && alpha > 0.001f;
            tier.Node.Modulate = new Color(1f, 1f, 1f, alpha);
        }
    }

    private void HoldFocusCrossfade(float fraction)
    {
        var tile = _tiles[_focus];
        var to = VisibleTier(tile);
        var from = Math.Max(0, to - 1);

        // This is a deterministic inspection hook, not a tier transition: build
        // the two meshes directly so the queue's desired-tier filter cannot
        // discard the outgoing tier.
        EnsureTier(tile, from);
        EnsureTier(tile, to);
        ApplyTransforms();

        tile.FromTier = from;
        tile.CurrentTier = to;
        tile.FadeElapsed = CrossfadeSeconds * Mathf.Clamp(fraction, 0f, 1f);
        _holdFade = true;
        ApplyTileAppearance(tile);
        GD.Print($"lod hold crossfade: parent={tile.Index} {from}->{to} " +
                 $"res={ResolutionFor(from)}->{ResolutionFor(to)} at {fraction:F2}");
    }

    private void TrackMemory()
    {
        _maxWorkingSetMb = Math.Max(_maxWorkingSetMb, WorkingSetMegabytes());
    }

    private static long WorkingSetMegabytes()
        => Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);
}

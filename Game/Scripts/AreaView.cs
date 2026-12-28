using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Godot;
using H3;
using H3.Extensions;
using Sim.Biomes;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Hex;
using Sim.Site;
using Sim.World;

/// <summary>Projection used to present the multi-tile area mosaic.</summary>
public enum AreaProjectionMode
{
    /// <summary>Original flat tangent-plane map.</summary>
    Flat,

    /// <summary>Isometric faceted diorama, like the colony view but area-wide.</summary>
    Isometric,
}

/// <summary>
/// Multi-region operations view. It shows administrative regions or one to three rings of H3
/// neighbours, with rover tracks and location markers. The same tiles can be
/// presented as a flat tangent-plane map or as one isometric faceted diorama,
/// and both projections share the five region overlays.
///
/// Cross-region logistics needs a scale between the globe and one region; the
/// two-ring window is large enough to read cross-region movement without
/// loading the whole body. Hovering draws a subdued shade around the whole region
/// without hiding the terrain grid.
/// </summary>
public partial class AreaView : Node2D
{
    private readonly CityMarkers _cities = new();
    /// <summary>A region was left-clicked with no mover awaiting a destination.</summary>
    [Signal]
    public delegate void RegionOpenedEventHandler(ulong regionIndex);

    /// <summary>A region was right-clicked and should become the window centre.</summary>
    [Signal]
    public delegate void RegionRecentredEventHandler(ulong regionIndex);

    /// <summary>A mover was armed and a destination region was clicked.</summary>
    [Signal]
    public delegate void DispatchRequestedEventHandler(string roverId, ulong regionIndex, ulong hex);

    /// <summary>Hover text for the selected rover or region.</summary>
    [Signal]
    public delegate void AreaHoveredEventHandler(string detail);

    private const float MinZoom = 0.5f;
    private const float MaxZoom = 8f;
    private const float DragThresholdPixels = 4f;

    /// <summary>Fraction of the area span the full elevation range should rise.</summary>
    private const float ReliefFraction = 0.18f;

    /// <summary>
    /// Presentation-only vertical contrast curve. Smoothstep keeps the endpoints
    /// and ordering of the baked elevations while making broad, nearly planar
    /// ramps readable as slope facets at area scale.
    /// </summary>
    internal static float ReliefCurve(float normalizedElevation)
    {
        var t = Mathf.Clamp(normalizedElevation, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static readonly Color BorderColor = new(0f, 0f, 0f, 0.28f);
    private static readonly Color HoverShade = new(0.06f, 0.08f, 0.12f, 0.42f);
    private static readonly Color RouteColor = new(0.35f, 0.85f, 1f, 0.95f);
    private static readonly Color RoverColor = new(1f, 0.62f, 0.28f, 1f);
    private static readonly Color SelectedColor = new(0.35f, 1f, 0.62f, 1f);
    private static readonly Vector2 LightDirection = new Vector2(-0.45f, 0.55f).Normalized();

    private static string CornerKey(Vector2 plane)
        => $"{plane.X.ToString("F6", CultureInfo.InvariantCulture)}:" +
           $"{plane.Y.ToString("F6", CultureInfo.InvariantCulture)}";

    /// <summary>Flat-shades one facet from its plane normal and the fixed light.</summary>
    internal static Color FacetShade(
        Color fill, Vector2 center, Vector2 a, Vector2 b,
        float centerHeight, float aHeight, float bHeight)
    {
        var ab = new Vector3(a.X - center.X, a.Y - center.Y, aHeight - centerHeight);
        var ac = new Vector3(b.X - center.X, b.Y - center.Y, bHeight - centerHeight);
        var normal = ab.Cross(ac);
        if (normal.Z < 0f)
            normal = -normal;

        if (normal.LengthSquared() < 1e-12f)
            return fill;

        var light = new Vector3(LightDirection.X, LightDirection.Y, 1.6f).Normalized();
        var diffuse = Mathf.Clamp(normal.Normalized().Dot(light), 0f, 1f);
        var factor = 0.70f + 0.34f * diffuse;
        return new Color(
            Mathf.Min(1f, fill.R * factor),
            Mathf.Min(1f, fill.G * factor),
            Mathf.Min(1f, fill.B * factor),
            fill.A);
    }

    private sealed class RegionArea
    {
        public required ulong Index { get; init; }

        public required Vector2 Center { get; init; }

        public required IReadOnlyList<int> Cells { get; init; }

        public required int CenterHex { get; init; }

        /// <summary>Global cell index of <see cref="CenterHex"/> in the mosaic.</summary>
        public required int CenterCell { get; init; }
    }

    private BodyWorld _world = null!;
    private CampaignState _campaign = null!;
    private SurfaceImagery? _imagery;
    private FluidOverlay? _fluid;
    private SiteScorerConfig _siteConfig = new() { BodyRadiusKm = 1737.4 };
    private double _radiusKm = 1737.4;

    private readonly List<RegionArea> _areas = new();
    private ulong[] _regionIndices = Array.Empty<ulong>();
    private readonly Dictionary<ulong, RegionArea> _areaByIndex = new();
    private readonly Dictionary<(ulong Region, ulong Hex), int> _cellByKey = new();
    private readonly Dictionary<ulong, Dictionary<ulong, int>> _centerIndexByCellByRegion = new();
    private readonly Dictionary<ulong, Vector2[]> _regionBorders = new();
    private readonly Dictionary<ulong, Vector2[]> _screenRegionBorders = new();
    private readonly Dictionary<ulong, Vector2[]> _isoScreenRegionBorders = new();

    private Vector2[] _centers = Array.Empty<Vector2>();
    private Vector2[][] _corners = Array.Empty<Vector2[]>();
    private float[] _heights = Array.Empty<float>();
    private string[][] _cornerKeys = Array.Empty<string[]>();
    private float[][] _cornerHeights = Array.Empty<float[]>();
    private RegionTile[] _tiles = Array.Empty<RegionTile>();
    private int[] _ordinals = Array.Empty<int>();
    private readonly List<string> _biomesPresent = new();

    private Color[] _biomeFills = Array.Empty<Color>();
    private Color[] _terrainFills = Array.Empty<Color>();
    private Color[] _siteFills = Array.Empty<Color>();
    private Color[] _buildingFills = Array.Empty<Color>();
    private Color[] _imageryFills = Array.Empty<Color>();
    private Color[] _fills = Array.Empty<Color>();
    private double _siteScoreMs;
    private double _siteScoreMin;
    private double _siteScoreMax = 1.0;

    private Vector2[] _borders = Array.Empty<Vector2>();
    private Vector2[] _screenBorders = Array.Empty<Vector2>();
    private Vector2[] _isoScreenBorders = Array.Empty<Vector2>();

    private ArrayMesh? _fillMesh;
    private ArrayMesh? _gridMesh;
    private readonly List<FluidOverlay.FluidStroke> _riverStrokes = new();
    private readonly Dictionary<ulong, int[]> _rimIndices = new();
    private AreaDiorama? _diorama;
    private ImageTexture _whiteTexture = null!;
    private Font _font = null!;

    // Flat camera.
    private Vector2 _origin;
    private Vector2 _span = Vector2.One;
    private float _unitsPerRadian = 1f;
    private float _flatCellRadius = 0.01f;
    private float _flatZoom = 1f;
    private Vector2 _flatPan;

    // Isometric camera, kept separate so toggling G never loses either view.
    private float _isoPixelsPerRadian = 1f;
    private float _isoZoom = 1f;
    private Vector2 _isoCenter;
    private Vector2 _isoPan;

    private Vector2 _dragStart;
    private bool _screenDirty = true;

    private ulong _centerRegion;
    private AdministrativeArea? _administration;
    private readonly Dictionary<ulong, Vector2[]> _outlines = new();
    public ulong? HoveredRegion => _hoverRegionIndex < 0 ? null : _areas[_hoverRegionIndex].Index;
    public int GeometryLoads { get; private set; }

    private float _panelWidth;

    public void SetAdministration(AdministrativeArea? area, float panelWidth = 0)
    {
        var changed = _administration?.Focus.Id != area?.Focus.Id;
        var previous = _administration;
        _administration = area;
        _panelWidth = area == null ? 0 : panelWidth;
        if (changed && IsLoaded)
        {
            FitFlat();
            FitIso();
            _screenDirty = true;
            _hoverRegionIndex = -1;
        }
        else if (area != null && previous != null && HoveredRegion is ulong region && _hoverRoverId == null)
        {
            var hovered = _areaByIndex[region];
            if (OfficeDetail(area, region) != OfficeDetail(previous, region))
                EmitSignal(SignalName.AreaHovered, HoverDetail(hovered, null));
        }
        QueueRedraw();
    }

    private int _hoverRegionIndex = -1;
    private string? _hoverRoverId;
    private int _yawSteps;
    private RegionViewMode _overlay = RegionViewMode.Biome;
    private AreaProjectionMode _projection = AreaProjectionMode.Flat;

    private float Zoom
    {
        get => UsesIsometric ? _isoZoom : _flatZoom;
        set
        {
            if (UsesIsometric) _isoZoom = value;
            else _flatZoom = value;
        }
    }

    private Vector2 Pan
    {
        get => UsesIsometric ? _isoPan : _flatPan;
        set
        {
            if (UsesIsometric) _isoPan = value;
            else _flatPan = value;
        }
    }

    private float CurrentScale => UsesIsometric
        ? _isoPixelsPerRadian * _isoZoom
        : _unitsPerRadian * _flatZoom;

    /// <summary>Currently centred region.</summary>
    public ulong CenterRegion => _centerRegion;

    /// <summary>Current zoom factor for the active projection.</summary>
    public float CurrentZoom => Zoom;

    /// <summary>Current colour/relief overlay.</summary>
    public RegionViewMode Overlay => _overlay;

    /// <summary>Current flat or isometric presentation.</summary>
    public AreaProjectionMode Projection => _projection;

    /// <summary>True when the window's tiles are drawn as an isometric diorama.</summary>
    public bool UsesIsometric => _projection == AreaProjectionMode.Isometric;

    /// <summary>True when faceted terrain-slope shading is active.</summary>
    public bool UsesSlope => _overlay == RegionViewMode.Terrain;

    /// <summary>Number of loaded region tiles (normally nineteen).</summary>
    public int RegionCount => _areas.Count;

    /// <summary>Region indices in the current window, centre first.</summary>
    public IReadOnlyList<ulong> RegionIndices => _regionIndices;

    /// <summary>Number of fine hexes across all loaded tiles.</summary>
    public int HexCount => _centers.Length;

    /// <summary>Distinct biome ids present in the area, in first-seen order.</summary>
    public IReadOnlyList<string> BiomesPresent => _biomesPresent;

    public short TerrainMinM { get; private set; }

    public short TerrainMaxM { get; private set; }

    public double SiteScoreMin => _siteScoreMin;

    public double SiteScoreMax => _siteScoreMax;

    public double SiteScoreMs => _siteScoreMs;

    /// <summary>True when every cell has a true-colour sidecar sample.</summary>
    public bool HasImagery => _imagery is not null && _imageryFills.Length == _centers.Length && _centers.Length > 0;

    /// <summary>Installations across all visible regions.</summary>
    public int BuildingCount => _areas.Sum(area => _campaign.BuildingCount(area.Index));

    /// <summary>Shared isometric orbit step (0–5, each 60°).</summary>
    public int RotationSteps => _yawSteps;

    /// <summary>Shared isometric orbit angle (0, 60, … 300).</summary>
    public int CameraDegrees => _yawSteps * 60;

    /// <summary>Current diorama relief multiplier, or 1 in the flat projection.</summary>
    public float ReliefScale => _diorama?.ReliefScale ?? 1f;

    /// <summary>Binds the optional surface-colour sidecar before an area is loaded.</summary>
    public void SetImagery(SurfaceImagery? imagery) => _imagery = imagery;

    /// <summary>Binds the optional presentation-only fluid sidecar.</summary>
    public void SetFluid(FluidOverlay? fluid) => _fluid = fluid;
    public CoastGeometry? Coast { get; init; }
    private CoastWindow _coast = new();

    /// <summary>True when fluid strokes are available for this body.</summary>
    public bool HasFluid => _fluid is not null;

    /// <summary>Rover chosen as the source of the next destination click.</summary>
    public string? SelectedRoverId { get; private set; }

    /// <summary>True once a body/region has been loaded.</summary>
    public bool IsLoaded => _areas.Count > 0;

    private MapModels _models = null!;
    private CampaignState? _siteGroupsCampaign;
    private List<(int Cell, BuildingInstance Representative, List<BuildingInstance> Installations)>? _siteGroups;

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

    public override void _ExitTree()
    {
        if (_siteGroupsCampaign is not null)
        {
            _siteGroupsCampaign.RegionChanged -= OnRegionBuildingsChanged;
            _siteGroupsCampaign = null;
        }
        _siteGroups = null;
    }

    /// <summary>Render the same geography window that the campaign installed.</summary>
    public void Load(BodyWorld world, CampaignState campaign, IReadOnlyList<ulong> regionIndices)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(campaign);

        if (regionIndices.Count == 0)
        {
            _regionIndices = Array.Empty<ulong>();
            return;
        }

        GeometryLoads++;
        var timer = Stopwatch.StartNew();
        var centerRegion = regionIndices[0];
        _world = world;
        _campaign = campaign;
        if (!ReferenceEquals(_siteGroupsCampaign, campaign))
        {
            if (_siteGroupsCampaign is not null)
                _siteGroupsCampaign.RegionChanged -= OnRegionBuildingsChanged;
            _siteGroupsCampaign = campaign;
            campaign.RegionChanged += OnRegionBuildingsChanged;
        }
        _siteGroups = null;
        _centerRegion = centerRegion;
        _radiusKm = world.Manifest.Body.RadiusKm;
        _siteConfig = campaign.SiteConfig with { BodyRadiusKm = _radiusKm };

        _areas.Clear();
        _rimIndices.Clear();
        _areaByIndex.Clear();
        _cellByKey.Clear();
        _centerIndexByCellByRegion.Clear();
        _regionBorders.Clear();
        _screenRegionBorders.Clear();
        _isoScreenRegionBorders.Clear();
        _biomesPresent.Clear();
        _siteScoreMs = 0;
        _regionIndices = regionIndices.ToArray();

        var center = new H3Index(centerRegion).ToLatLng();
        var regionCenter = ToUnitVector(center);
        var (east, north) = TangentBasis(regionCenter);

        var window = regionIndices.Select(world.GetRegion).ToArray();
        var totalCells = window.Sum(tile => tile.HexCount);
        var centers = new List<Vector2>(totalCells);
        var corners = new List<Vector2[]>(totalCells);
        var biomeFills = new List<Color>(totalCells);
        var elevations = new List<float>(totalCells);
        var water = new List<bool>(totalCells);
        var cornerKeys = new List<string[]>(totalCells);
        var tiles = new List<RegionTile>(totalCells);
        var ordinals = new List<int>(totalCells);
        var imageryFills = new Color[totalCells];
        var imageryComplete = _imagery is not null;
        var borderPoints = new List<Vector2>();
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        var surface = new ReliefMath.SurfaceRange();
        _coast = new CoastWindow();
        Func<Vector3, Vector2> project = unit => Project(unit, east, north);

        foreach (var tile in window)
        {
            var regionIndex = tile.Entry.Index;
            var regionUnit = ToUnitVector(new H3Index(regionIndex).ToLatLng());
            var cells = new List<int>();
            var regionBorder = new List<Vector2>();
            var centerHex = 0;
            var centerCell = 0;
            var bestDot = -2f;
            var centerIndexByCell = new Dictionary<ulong, int>(tile.HexCount);
            var regionImagery = new Color[tile.HexCount];
            if (_imagery is null || !_imagery.TryCopyRegion(regionIndex, tile.HexCount, regionImagery))
                imageryComplete = false;

            for (var ordinal = 0; ordinal < tile.HexCount; ordinal++)
            {
                var cell = tile.Cells[ordinal];
                var cellCenter = ToUnitVector(cell.ToLatLng());

                var dot = cellCenter.Dot(regionUnit);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    centerHex = ordinal;
                    centerCell = centers.Count;
                }

                var boundary = cell.GetCellBoundaryVertices().ToList();
                var polygon = new Vector2[boundary.Count];
                var keys = new string[boundary.Count];
                for (var v = 0; v < boundary.Count; v++)
                {
                    polygon[v] = Project(ToUnitVector(boundary[v]), east, north);
                    keys[v] = CornerKey(polygon[v]);
                    min = new Vector2(Mathf.Min(min.X, polygon[v].X), Mathf.Min(min.Y, polygon[v].Y));
                    max = new Vector2(Mathf.Max(max.X, polygon[v].X), Mathf.Max(max.Y, polygon[v].Y));
                }

                var globalIndex = centers.Count;
                centers.Add(Project(cellCenter, east, north));
                corners.Add(polygon);
                cornerKeys.Add(keys);
                _cellByKey[(regionIndex, (ulong)cell)] = globalIndex;
                centerIndexByCell[(ulong)cell] = globalIndex;
                cells.Add(globalIndex);
                tiles.Add(tile);
                ordinals.Add(ordinal);
                imageryFills[globalIndex] = regionImagery[ordinal];

                var biome = world.Biomes[tile.BiomeCode(ordinal)];
                if (_campaign?.Rivers != null && biome.WaterKind == WaterKind.River
                    && world.Biomes.TryGetById("earth.plains", out var plains)) biome = plains;
                var color = BiomePalette.For(biome.Id);
                if (regionIndex != centerRegion)
                    color = new Color(color.R * 0.72f, color.G * 0.72f, color.B * 0.72f, 1f);
                biomeFills.Add(color);
                if (!_biomesPresent.Contains(biome.Id))
                    _biomesPresent.Add(biome.Id);

                var elevation = tile.ElevationM(ordinal);
                elevations.Add(elevation);
                var river = _coast.AddChannel(globalIndex, _campaign?.Rivers, (ulong)cell, biome.WaterKind,
                    project);
                var mixed = !river && _coast.Add(globalIndex, Coast?.Project((ulong)cell, biome.WaterKind, project));
                water.Add(biome.IsWater || mixed);
                surface.Include(elevation, mixed ? WaterKind.Ocean : biome.WaterKind);

                for (var v = 0; v < polygon.Length; v++)
                {
                    regionBorder.Add(polygon[v]);
                    regionBorder.Add(polygon[(v + 1) % polygon.Length]);
                    borderPoints.Add(polygon[v]);
                    borderPoints.Add(polygon[(v + 1) % polygon.Length]);
                }
            }

            var area = new RegionArea
            {
                Index = regionIndex,
                Center = Project(regionUnit, east, north),
                Cells = cells,
                CenterHex = centerHex,
                CenterCell = centerCell,
            };
            _areaByIndex[regionIndex] = area;
            _areas.Add(area);
            _centerIndexByCellByRegion[regionIndex] = centerIndexByCell;
            _regionBorders[regionIndex] = regionBorder.ToArray();
        }

        _cities.Load(this, _world, _campaign, _centerIndexByCellByRegion.Values);
        _centers = centers.ToArray();
        _corners = corners.ToArray();
        _flatCellRadius = _corners.Length == 0 || _corners[0].Length == 0
            ? 0.01f
            : (float)_corners[0].Average(corner => corner.DistanceTo(_centers[0]));
        _biomeFills = biomeFills.ToArray();
        _imageryFills = imageryComplete ? imageryFills : Array.Empty<Color>();
        _cornerKeys = cornerKeys.ToArray();
        _borders = borderPoints.ToArray();
        _tiles = tiles.ToArray();
        _ordinals = ordinals.ToArray();

        TerrainMinM = surface.Min;
        TerrainMaxM = surface.Max;
        var elevationSpan = (float)ReliefMath.EffectiveSpan(
            TerrainMaxM - TerrainMinM, world.Manifest.Body.Key);
        _terrainFills = elevations
            .Select((elevation, i) => water[i]
                ? _biomeFills[i]
                : TerrainPalette.For(surface.HeightAboveBase(elevation, false) / elevationSpan, world.BodyKey))
            .ToArray();
        _siteFills = Array.Empty<Color>();
        _siteScoreMin = 0.0;
        _siteScoreMax = 1.0;
        _buildingFills = _biomeFills
            .Select(fill => new Color(fill.R * 0.32f, fill.G * 0.32f, fill.B * 0.32f, 1f))
            .ToArray();

        var radiusMetres = Math.Max(1.0, world.Manifest.Body.RadiusKm * 1000.0);
        var spanPlane = Mathf.Max(max.X - min.X, max.Y - min.Y);
        var elevationSpanPlane = elevationSpan / radiusMetres;
        var relief = elevationSpanPlane > 1e-9
            ? ReliefFraction * spanPlane / elevationSpanPlane
            : 0f;

        _heights = new float[elevations.Count];
        var cornerSums = new Dictionary<string, ReliefMath.Corner>(StringComparer.Ordinal);
        var heightScale = (float)(elevationSpan / radiusMetres * relief);
        for (var i = 0; i < elevations.Count; i++)
        {
            var normalized = surface.HeightAboveBase(elevations[i], water[i]) / elevationSpan;
            _heights[i] = ReliefCurve(normalized) * heightScale;
            foreach (var vertex in _cornerKeys[i])
            {
                cornerSums.TryGetValue(vertex, out var entry);
                entry.Include(_heights[i], water[i]);
                cornerSums[vertex] = entry;
            }
        }

        _cornerHeights = new float[_centers.Length][];
        for (var i = 0; i < _centers.Length; i++)
        {
            var heights = new float[_cornerKeys[i].Length];
            for (var v = 0; v < heights.Length; v++)
            {
                heights[v] = cornerSums[_cornerKeys[i][v]].Height;
            }

            _cornerHeights[i] = heights;
        }

        GD.Print($"area: {_areas.Count} regions · {_centers.Length} hexes · " +
                 $"surface {TerrainMinM}..{TerrainMaxM} m · relief {relief:F2} · coast triangles {_coast.VertexCount / 3}");

        _origin = -((min + max) * 0.5f);
        _span = max - min;
        FitFlat();

        if (_overlay == RegionViewMode.Imagery && !HasImagery)
            _overlay = RegionViewMode.Biome;
        if (_overlay == RegionViewMode.SiteScore)
            RefreshSiteScores();
        UpdateFills();

        _diorama = new AreaDiorama(_centers, _corners, _cornerKeys, _heights,
            _cornerHeights, _fills, CoastWindow.Show(_overlay) ? _coast : null);
        _diorama.Rotate(_yawSteps);
        FitIso();

        _hoverRegionIndex = -1;
        _hoverRoverId = null;
        SelectedRoverId = null;

        BuildFillMesh();
        _screenDirty = true;
        Visible = true;
        GD.Print($"area projection: {_projection} · overlay {_overlay}");
        GD.Print($"area geometry: {_areas.Count} regions · {timer.Elapsed.TotalMilliseconds:F2} ms");
        QueueRedraw();
    }

    private void FitFlat()
    {
        var size = GetViewportRect().Size;
        var inset = Mathf.Min(_panelWidth, size.X * 0.4f);
        _unitsPerRadian = Mathf.Max(
            1f,
            Mathf.Min((size.X - inset) / Mathf.Max(0.0001f, _span.X), size.Y / Mathf.Max(0.0001f, _span.Y)) * 0.86f);
        _flatZoom = 1f;
        _flatPan = new Vector2(inset * 0.5f, 0);
    }

    private void FitIso()
    {
        if (_diorama is null)
            return;

        var bounds = _diorama.Bounds;
        var size = GetViewportRect().Size;
        var inset = Mathf.Min(_panelWidth, size.X * 0.4f);
        var fit = Mathf.Min(
            (size.X - inset) * 0.88f / Mathf.Max(1e-6f, bounds.Size.X),
            size.Y * 0.78f / Mathf.Max(1e-6f, bounds.Size.Y));
        _isoPixelsPerRadian = Mathf.Max(1f, fit);
        _isoCenter = size * 0.5f;
        _isoZoom = 1f;
        _isoPan = new Vector2(inset * 0.5f, 0) - (bounds.Position + bounds.Size * 0.5f) * _isoPixelsPerRadian;
    }

    /// <summary>Refreshes rover markers after a tick or an action.</summary>
    public void Refresh()
    {
        // InstallRegion mutates building lists without raising RegionChanged.
        _siteGroups = null;
        QueueRedraw();
    }

    private void OnRegionBuildingsChanged(ulong _) => _siteGroups = null;

    /// <summary>
    /// Switches the area overlay. Site scores are measured area-wide on first
    /// use; imagery falls back to biome when the sidecar has no area coverage.
    /// </summary>
    public void SetOverlay(RegionViewMode mode)
    {
        if (mode == RegionViewMode.Imagery && !HasImagery)
            mode = RegionViewMode.Biome;

        if (mode == _overlay)
            return;

        _overlay = mode;
        if (!IsLoaded)
            return;

        if (mode == RegionViewMode.SiteScore)
            RefreshSiteScores();

        UpdateFills();
        BuildFillMesh();
        GD.Print($"area overlay: {_overlay}");
        QueueRedraw();
    }

    /// <summary>Advances to the next available overlay (wraps).</summary>
    public void CycleOverlay()
    {
        var next = (int)_overlay + 1;
        for (var attempt = 0; attempt < 6; attempt++, next++)
        {
            var mode = (RegionViewMode)(next % 6);
            if (mode == RegionViewMode.Hydrology && _campaign?.Rivers == null) continue;
            if (mode == RegionViewMode.Imagery && !HasImagery)
                continue;

            SetOverlay(mode);
            return;
        }
    }

    /// <summary>Toggles the area-scale terrain-slope presentation (automation hook).</summary>
    public void ToggleSlope()
        => SetOverlay(_overlay == RegionViewMode.Terrain ? RegionViewMode.Biome : RegionViewMode.Terrain);

    /// <summary>Switches between the flat map and the isometric diorama.</summary>
    public void ToggleProjection()
        => SetProjection(_projection == AreaProjectionMode.Flat
            ? AreaProjectionMode.Isometric
            : AreaProjectionMode.Flat);

    public void SetProjection(AreaProjectionMode projection)
    {
        if (projection == _projection)
            return;

        _projection = projection;
        _screenDirty = true;
        GD.Print($"area projection: {_projection}");
        QueueRedraw();
    }

    /// <summary>Sets the shared isometric orbit step (0–5, each 60°).</summary>
    public void SetRotation(int steps)
    {
        var normalized = ((steps % 6) + 6) % 6;
        if (normalized == _yawSteps && _diorama is not null)
            return;

        _yawSteps = normalized;
        if (_diorama is null)
            return;

        _diorama.Rotate(_yawSteps);
        if (_administration != null) FitIso();
        _screenDirty = true;
        GD.Print($"area camera: {CameraDegrees}°");
        QueueRedraw();
    }

    /// <summary>Orbits the isometric diorama by whole 60° steps.</summary>
    public void Rotate(int steps) => SetRotation(_yawSteps + steps);

    /// <summary>Changes the isometric relief exaggeration.</summary>
    public void SetRelief(float scale)
    {
        if (_diorama is null)
            return;

        var before = _diorama.ReliefScale;
        _diorama.SetRelief(scale);
        if (Mathf.IsEqualApprox(before, _diorama.ReliefScale))
            return;

        if (_administration != null) FitIso();
        _screenDirty = true;
        QueueRedraw();
    }

    private void UpdateFills()
    {
        _coast.Hydrology = _overlay == RegionViewMode.Hydrology;
        _fills = _overlay switch
        {
            RegionViewMode.Terrain => _terrainFills,
            RegionViewMode.SiteScore => _siteFills.Length == _centers.Length ? _siteFills : _biomeFills,
            RegionViewMode.Buildings => _buildingFills,
            RegionViewMode.Imagery when HasImagery => _imageryFills,
            _ => _biomeFills,
        };
        _diorama?.SetFills(_fills, CoastWindow.Show(_overlay) ? _coast : null);
    }

    /// <summary>Snapshot the current network when entering the score overlay.</summary>
    private void RefreshSiteScores()
    {
        var count = _centers.Length;
        var scores = new double[count];
        var buildable = new bool[count];
        var stopwatch = Stopwatch.StartNew();
        var batch = new RegionTileScoring.Batch(_world, _siteConfig);
        for (var i = 0; i < count; i++)
        {
            var score = batch.Score(_tiles[i], _ordinals[i]);
            scores[i] = score.CompositeWith(_siteConfig.Weights);
            buildable[i] = score.Factors.Buildable;
        }

        stopwatch.Stop();
        _siteScoreMs = stopwatch.Elapsed.TotalMilliseconds;

        var min = double.MaxValue;
        var max = double.MinValue;
        for (var i = 0; i < count; i++)
        {
            if (!buildable[i])
                continue;

            min = Math.Min(min, scores[i]);
            max = Math.Max(max, scores[i]);
        }

        if (min > max)
        {
            min = 0.0;
            max = 1.0;
        }
        else if (max - min < 1e-6)
        {
            min = Math.Max(0.0, min - 0.05);
            max = Math.Min(1.0, max + 0.05);
        }

        _siteScoreMin = min;
        _siteScoreMax = max;

        var span = Math.Max(1e-6, max - min);
        var fills = new Color[count];
        for (var i = 0; i < count; i++)
        {
            var t = Math.Clamp((scores[i] - min) / span, 0.0, 1.0);
            fills[i] = SiteScorePalette.For(t, buildable[i]);
        }

        _siteFills = fills;
        UpdateFills();
        GD.Print($"area site scores: {count} hexes in {_siteScoreMs:F1} ms " +
                 $"(range {_siteScoreMin:P0} – {_siteScoreMax:P0})");
    }

    /// <summary>Clears a selected rover so the next click opens a region again.</summary>
    public void ClearSelection()
    {
        SelectedRoverId = null;
        QueueRedraw();
    }

    /// <summary>Chooses the rover whose next region click becomes a dispatch order.</summary>
    public void SelectRover(string roverId)
    {
        if (_campaign is null || !_campaign.Rovers.Any(rover => rover.Id == roverId))
            return;

        SelectedRoverId = roverId;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!IsLoaded)
            return;

        if (_screenDirty)
            RebuildScreenCache();

        var borders = UsesIsometric ? _isoScreenRegionBorders : _screenRegionBorders;

        if (UsesIsometric && _diorama is not null)
        {
            var isoScale = _isoPixelsPerRadian * _isoZoom;
            DrawMesh(_diorama.Mesh, _whiteTexture,
                new Transform2D(new Vector2(isoScale, 0f), new Vector2(0f, isoScale), _isoCenter + _isoPan));
        }
        else if (_fillMesh is not null)
        {
            var scale = _unitsPerRadian * _flatZoom;
            var origin = GetViewportRect().Size * 0.5f + _flatPan
                         + new Vector2(_origin.X * scale, -_origin.Y * scale);
            DrawMesh(_fillMesh, _whiteTexture,
                new Transform2D(new Vector2(scale, 0f), new Vector2(0f, -scale), origin));
        }

        if (_gridMesh != null) DrawMesh(_gridMesh, _whiteTexture, Transform2D.Identity, BorderColor);
        foreach (var stroke in _riverStrokes)
            DrawLine(stroke.From, stroke.To, stroke.Color, stroke.Width, true);
        if (_administration is { } map) DrawAdministration(map);

        if (_hoverRegionIndex >= 0 && _hoverRegionIndex < _areas.Count)
        {
            var hovered = _areas[_hoverRegionIndex];
            if (borders.TryGetValue(hovered.Index, out var hoverBorder))
                DrawMultiline(hoverBorder, HoverShade, 1.5f, false);
        }

        _cities.Draw(this, (UsesIsometric ? _diorama!.CellRadius : _flatCellRadius) * CurrentScale,
            i => ScreenForCell(i, CurrentScale, _centers[i]));
        DrawBuildingMarkers();
        DrawRoverTracks();
        DrawRoverMarkers();
    }

    internal static readonly Color Online = new("58f3ae");
    internal static readonly Color Temporary = new("69caff");
    internal static readonly Color Isolated = new("ffc24b");
    internal static readonly Color Suspended = new("ff737b");

    private static Color StatusColor(AreaOffice office) => office.Status switch
    {
        AdministrationStatus.Operational => Online,
        AdministrationStatus.Degraded when office.Delegated => Temporary,
        AdministrationStatus.Degraded => Isolated,
        _ => Suspended
    };

    private static string OfficeLabel(AreaOffice office) =>
        $"{(office.IsHeadquarters ? "SOM" : "Local")} {office.Id.ToString("N")[..6]} · " +
        (office.Delegated ? "temporary link" : office.Status == AdministrationStatus.Degraded
            ? "isolated" : office.Status.ToString());

    private void DrawAdministration(AdministrativeArea map)
    {
        foreach (var (region, owner) in map.Owners)
            DrawMultiline(_outlines[region], StatusColor(owner), 1.6f);

        // Numbers tie every claim to its host, even if several offices share a habitat region.
        var number = map.Focus.IsHeadquarters ? 0 : map.LocalNumber - 1;
        var offsets = new Dictionary<ulong, int>();
        foreach (var office in map.Offices)
        {
            var label = office.IsHeadquarters ? "HQ" : $"L{++number}";
            var color = StatusColor(office);
            foreach (var region in office.Claims)
            {
                if (region == office.Home) continue;
                var area = _areaByIndex[region];
                var pos = ScreenForCell(area.CenterCell, CurrentScale, area.Center);
                DrawRect(new Rect2(pos - new Vector2(15, 8), 30, 16), new Color("101a26e6"));
                DrawString(_font, pos + new Vector2(-15, 4), label, HorizontalAlignment.Center, 30, 11, color);
            }
            var home = _areaByIndex[office.Home];
            var slot = offsets.GetValueOrDefault(office.Home);
            offsets[office.Home] = slot + 1;
            var center = ScreenForCell(home.CenterCell, CurrentScale, home.Center) + new Vector2(0, -20 * (slot + 1));
            DrawRect(new Rect2(center - new Vector2(18, 9), 36, 18), color);
            DrawString(_font, center + new Vector2(-18, 4), label, HorizontalAlignment.Center, 36, 12, Colors.Black);
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !IsLoaded)
            return;

        switch (@event)
        {
            case InputEventMouseButton button:
                GetViewport().SetInputAsHandled();
                HandleMouseButton(button);
                break;

            case InputEventMouseMotion motion:
                GetViewport().SetInputAsHandled();
                HandleMouseMotion(motion);
                break;

        }
    }

    private void HandleMouseButton(InputEventMouseButton button)
    {
        switch (button.ButtonIndex)
        {
            case MouseButton.WheelUp when button.Pressed:
                ZoomAt(1.12f, button.Position);
                break;

            case MouseButton.WheelDown when button.Pressed:
                ZoomAt(1f / 1.12f, button.Position);
                break;

            case MouseButton.Right:
                if (button.Pressed)
                    _dragStart = button.Position;
                else if (button.Position.DistanceTo(_dragStart) <= DragThresholdPixels)
                {
                    // A right-click (as opposed to a right-drag pan) recentres
                    // the two-ring window on the region under the cursor.
                    var area = PickRegion(button.Position);
                    if (area is not null)
                        EmitSignal(SignalName.RegionRecentred, area.Index);
                }
                break;

            case MouseButton.Left:
                if (button.Pressed)
                    _dragStart = button.Position;
                else if (button.Position.DistanceTo(_dragStart) <= DragThresholdPixels)
                    HandleClick(button.Position);
                break;
        }
    }

    private void HandleMouseMotion(InputEventMouseMotion motion)
    {
        if (motion.ButtonMask.HasFlag(MouseButtonMask.Right))
        {
            Pan += motion.Relative;
            _screenDirty = true;
            QueueRedraw();
            return;
        }

        var rover = PickRover(motion.Position);
        _hoverRoverId = rover?.Id;
        var hovered = PickRegion(motion.Position);
        var next = hovered is null ? -1 : _areas.IndexOf(hovered);
        if (next == _hoverRegionIndex && rover is null)
            return;

        _hoverRegionIndex = next;
        EmitSignal(SignalName.AreaHovered, HoverDetail(hovered, rover));
        QueueRedraw();
    }

    public int? TargetPart { get; private set; }

    private void HandleClick(Vector2 position)
    {
        var rover = PickRover(position);
        if (rover is not null)
        {
            SelectedRoverId = SelectedRoverId == rover.Id ? null : rover.Id;
            EmitSignal(SignalName.AreaHovered, RoverDetail(rover));
            QueueRedraw();
            return;
        }

        var area = PickRegion(position);
        if (area is null)
            return;

        if (SelectedRoverId is not null)
        {
            var roverId = SelectedRoverId;
            SelectedRoverId = null;
            var hex = CenterHexValue(area);
            TargetPart = null;
            if (_campaign.Rivers is {} rivers)
            {
                var i = area.Cells.MinBy(k => ScreenForCell(k, CurrentScale, _centers[k]).DistanceSquaredTo(position));
                hex = (ulong)_tiles[i].Cells[_ordinals[i]];
                if (rivers.Get(hex) is {} parts && _tiles[i].Biome(_ordinals[i], _world.Biomes).WaterKind != WaterKind.Lake
                    && _tiles[i].Biome(_ordinals[i], _world.Biomes).WaterKind != WaterKind.Ocean)
                {
                    var model = _campaign.Rovers.First(r => r.Id == roverId).DefId;
                    bool barge = model == RoverCatalogue.BargeId;
                    var delta = position - ScreenForCell(i, CurrentScale, _centers[i]);
                    if (UsesIsometric && _diorama != null)
                    {
                        var plane = IsoProjection.Rotate(IsoProjection.Unproject(delta, 0), Vector2.Zero,
                            -Mathf.DegToRad(_diorama.CameraDegrees));
                        delta = new(plane.X, -plane.Y);
                    }
                    var (lat, lon) = HexGrid.ToLatLon(new H3Index(hex));
                    var point = new NetTopologySuite.Geometries.Point(lon + delta.X / CurrentScale * 180 / Math.PI
                        / Math.Cos(lat * Math.PI / 180), lat - delta.Y / CurrentScale * 180 / Math.PI);
                    TargetPart = Enumerable.Range(0, parts.Length).Where(p => model == RoverCatalogue.Amphibian.Id || parts[p].Wet == barge)
                        .OrderBy(p => parts[p].Shape.Distance(point)).Cast<int?>().FirstOrDefault();
                }
            }
            EmitSignal(SignalName.DispatchRequested, roverId, area.Index, hex);
            TargetPart = null;
        }
        else
        {
            EmitSignal(SignalName.RegionOpened, area.Index);
        }

        QueueRedraw();
    }

    private RegionArea? PickRegion(Vector2 position)
    {
        if (_administration != null)
        {
            if (_screenDirty) RebuildScreenCache();
            // The nearest centre can lie across a gap in an irregular district.
            foreach (var area in _areas)
            {
                var outline = _outlines[area.Index];
                var inside = false;
                for (int i = 0; i < outline.Length; i += 2)
                {
                    var a = outline[i];
                    var b = outline[i + 1];
                    if ((a.Y > position.Y) != (b.Y > position.Y)
                        && position.X < a.X + (position.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                        inside = !inside;
                }
                if (inside) return area;
            }
            return null;
        }
        RegionArea? best = null;
        var bestDistance = float.MaxValue;
        var scale = CurrentScale;

        foreach (var area in _areas)
        {
            var screen = ScreenForCell(area.CenterCell, scale, area.Center);
            var distance = screen.DistanceSquaredTo(position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = area;
            }
        }

        return best;
    }

    private RoverState? PickRover(Vector2 position)
    {
        var scale = CurrentScale;
        foreach (var rover in _campaign.Rovers)
        {
            if (CellFor(rover.LocationRegion, rover.LocationHex) is not { } cell)
                continue;

            if (ScreenForCell(cell, scale, _centers[cell]).DistanceTo(position) <= 14f)
                return rover;
        }

        return null;
    }

    /// <summary>Screen position of one cell in the active projection.</summary>
    private Vector2 ScreenForCell(int cell, float scale, Vector2 planeFallback)
        => UsesIsometric && _diorama is not null
            ? IsoToScreen(_diorama.IsoCenters[cell], scale)
            : ToScreen(planeFallback, scale);

    private void ZoomAt(float factor, Vector2 position)
    {
        var before = Zoom;
        Zoom = Mathf.Clamp(before * factor, MinZoom, MaxZoom);
        if (Mathf.IsEqualApprox(before, Zoom))
            return;

        // Keep the world point under the cursor stable in either projection.
        var viewport = GetViewportRect().Size * 0.5f;
        var world = (position - viewport - Pan) / before;
        Pan += world * (before - Zoom);
        _screenDirty = true;
        QueueRedraw();
    }

    private void OnViewportResized()
    {
        if (!IsLoaded)
            return;

        if (_administration != null)
        {
            FitFlat();
            FitIso();
        }
        else if (UsesIsometric)
        {
            FitIso();
        }
        else
        {
            var size = GetViewportRect().Size;
            _unitsPerRadian = Mathf.Max(
                1f,
                Mathf.Min(size.X / Mathf.Max(0.0001f, _span.X), size.Y / Mathf.Max(0.0001f, _span.Y)) * 0.86f);
        }

        _screenDirty = true;
        QueueRedraw();
    }

    private void RebuildScreenCache()
    {
        if (UsesIsometric && _diorama is not null)
        {
            var scale = _isoPixelsPerRadian * _isoZoom;
            _isoScreenBorders = IsoScreenEdges(Enumerable.Range(0, _corners.Length));
            _isoScreenRegionBorders.Clear();
            foreach (var area in _areas)
                _isoScreenRegionBorders[area.Index] = IsoScreenEdges(area.Cells);

            Vector2[] IsoScreenEdges(IEnumerable<int> cells)
            {
                var edges = new List<Vector2>();
                foreach (var cell in cells)
                {
                    var polygon = _diorama.IsoCorners[cell];
                    for (var v = 0; v < polygon.Length; v++)
                    {
                        edges.Add(IsoToScreen(polygon[v], scale));
                        edges.Add(IsoToScreen(polygon[(v + 1) % polygon.Length], scale));
                    }
                }

                return edges.ToArray();
            }
        }
        else
        {
            var scale = _unitsPerRadian * _flatZoom;
            _screenBorders = ToScreen(_borders, scale);
            _screenRegionBorders.Clear();
            foreach (var (region, points) in _regionBorders)
                _screenRegionBorders[region] = ToScreen(points, scale);
        }

        // A single retained line mesh avoids resubmitting every hex edge on
        // each simulation redraw. Only a change of screen transform invalidates it.
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = UsesIsometric ? _isoScreenBorders : _screenBorders;
        _gridMesh?.Dispose();
        _gridMesh = new ArrayMesh();
        _gridMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);
        CacheFluid();
        _outlines.Clear();
        if (_administration != null)
        {
            var borders = UsesIsometric ? _isoScreenRegionBorders : _screenRegionBorders;
            foreach (var area in _areas)
            {
                if (!_rimIndices.TryGetValue(area.Index, out var indices))
                    _rimIndices[area.Index] = indices = RimIndices(area);
                var points = borders[area.Index];
                _outlines[area.Index] = indices.Select(i => points[i]).ToArray();
            }
        }
        _screenDirty = false;
    }

    // Match the diorama's shared corner identities before projecting.
    // The flat and isometric edge arrays have identical cell/vertex order.
    private int[] RimIndices(RegionArea area)
    {
        var rim = new Dictionary<(string, string), int>();
        var index = 0;
        foreach (var cell in area.Cells)
        {
            var keys = _cornerKeys[cell];
            for (var v = 0; v < keys.Length; v++, index += 2)
            {
                var a = keys[v];
                var b = keys[(v + 1) % keys.Length];
                var edge = string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);
                if (!rim.Remove(edge)) rim.Add(edge, index);
            }
        }
        var indices = new int[rim.Count * 2];
        var n = 0;
        foreach (var start in rim.Values)
        {
            indices[n++] = start;
            indices[n++] = start + 1;
        }
        return indices;
    }

    private Vector2[] ToScreen(Vector2[] points, float scale)
    {
        var screen = new Vector2[points.Length];
        var origin = GetViewportRect().Size * 0.5f + _flatPan;
        for (var i = 0; i < points.Length; i++)
            screen[i] = origin + (points[i] + _origin) * new Vector2(scale, -scale);

        return screen;
    }

    private Vector2 ToScreen(Vector2 point, float scale)
    {
        var viewport = GetViewportRect().Size * 0.5f;
        return viewport + _flatPan + new Vector2(
            (point.X + _origin.X) * scale,
            -(point.Y + _origin.Y) * scale);
    }

    private Vector2 IsoToScreen(Vector2 iso, float scale)
        => _isoCenter + _isoPan + iso * scale;

    private void BuildFillMesh()
    {
        var coast = CoastWindow.Show(_overlay) ? _coast : null;
        var vertexCount = coast?.VertexCount ?? 0;
        foreach (var polygon in _corners)
            vertexCount += polygon.Length * 3;

        var vertices = new Vector2[vertexCount];
        var colors = new Color[vertexCount];
        var index = 0;

        var terrain = UsesSlope;
        var minShade = float.MaxValue;
        var maxShade = float.MinValue;
        for (var i = 0; i < _corners.Length; i++)
        {
            var center = _centers[i];
            var polygon = _corners[i];
            var color = terrain ? _terrainFills[i] : _fills[i];
            color = coast?.Base(i, color) ?? color;
            var baseLuma = Mathf.Max(1e-4f, color.R + color.G + color.B);

            for (var v = 0; v < polygon.Length; v++)
            {
                var next = (v + 1) % polygon.Length;
                var facetColor = terrain
                    ? FacetShade(color, center, polygon[v], polygon[next],
                        _heights[i], _cornerHeights[i][v], _cornerHeights[i][next])
                    : color;

                if (terrain)
                {
                    var shade = (facetColor.R + facetColor.G + facetColor.B) / baseLuma;
                    minShade = Mathf.Min(minShade, shade);
                    maxShade = Mathf.Max(maxShade, shade);
                }

                vertices[index] = center;
                colors[index++] = facetColor;
                vertices[index] = polygon[v];
                colors[index++] = facetColor;
                vertices[index] = polygon[next];
                colors[index++] = facetColor;
            }
            coast?.Append(i, vertices, colors, ref index);
        }

        if (terrain)
            GD.Print($"area slope facets: shade x{minShade:F2}..{maxShade:F2}");

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Color] = colors;

        _fillMesh = new ArrayMesh();
        _fillMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
    }

    private void CacheFluid()
    {
        _riverStrokes.Clear();
        if (_campaign?.Rivers != null) return;
        if (_fluid is null || _areas.Count == 0)
            return;

        var isometric = UsesIsometric && _diorama is not null;
        var centers = isometric ? _diorama!.IsoCenters : _centers;
        if (centers.Count != _centers.Length)
            return;

        var scale = CurrentScale;
        Func<Vector2, Vector2> toScreen = isometric
            ? point => IsoToScreen(point, scale)
            : point => ToScreen(point, scale);
        var radius = isometric ? _diorama!.CellRadius : _flatCellRadius;

        foreach (var area in _areas)
        {
            if (area.Cells.Count == 0
                || !_centerIndexByCellByRegion.TryGetValue(area.Index, out var centerIndexByCell))
                continue;

            var tile = _tiles[area.Cells[0]];
            var strokes = _fluid.StrokesForRegion(
                area.Index, tile, centerIndexByCell, centers, toScreen, radius, scale);
            _riverStrokes.AddRange(strokes);
        }
    }

    private void DrawRoverTracks()
    {
        var scale = CurrentScale;
        foreach (var rover in _campaign.Rovers)
        {
            var plan = _campaign.RouteForRover(rover.Id);
            if (plan is null || plan.LegCount == 0)
                continue;

            var points = new List<Vector2>(plan.LegCount + 1);
            if (CellFor(plan.StartRegion, plan.StartHex) is { } start)
                points.Add(ScreenForCell(start, scale, _centers[start]));

            foreach (var leg in plan.Legs)
            {
                if (CellFor(leg.ToRegion, leg.ToHex) is { } cell)
                    points.Add(ScreenForCell(cell, scale, _centers[cell]));
            }

            if (points.Count > 1)
                DrawPolyline(points.ToArray(), RouteColor, 3f, true);
        }
    }

    private void DrawRoverMarkers()
    {
        var scale = CurrentScale;

        foreach (var rover in _campaign.Rovers)
        {
            if (CellFor(rover.LocationRegion, rover.LocationHex) is not { } cell)
                continue;

            var position = ScreenForCell(cell, scale, _centers[cell]);
            var selected = rover.Id == SelectedRoverId;
            var color = rover.Status == RoverStatus.Enroute ? RouteColor : RoverColor;
            DrawCircle(position, selected ? 8f : 6f, selected ? SelectedColor : color);
            DrawCircle(position, selected ? 4f : 3f, Colors.Black);

            if (rover.DestinationRegion is { } destinationRegion
                && rover.DestinationHex is { } destinationHex
                && CellFor(destinationRegion, destinationHex) is { } destination)
            {
                DrawCircle(ScreenForCell(destination, scale, _centers[destination]), 7f, color, false, 2f);
            }

            DrawString(
                _font,
                position + new Vector2(10f, -10f),
                rover.Name,
                HorizontalAlignment.Left,
                -1,
                13,
                Colors.White);
        }
    }

    /// <summary>One aggregate pin per occupied hex across the two-ring window.</summary>
    private void DrawBuildingMarkers()
    {
        var groups = SiteGroups();
        var scale = CurrentScale;
        float cellRadius = (UsesIsometric && _diorama != null ? _diorama.CellRadius : _flatCellRadius) * scale;
        _models.Draw(_campaign, groups.Select(p => (p.Representative,
            ScreenForCell(p.Cell, scale, _centers[p.Cell]))), cellRadius,
            UsesIsometric ? _diorama?.CameraDegrees : null);
        foreach (var (cell, representative, installations) in groups)
        {
            float radius = Mathf.Clamp(cellRadius * .25f, 3, 7);
            var center = ScreenForCell(cell, scale, _centers[cell]);
            if (_models.Shown((ulong)representative.ParentHex))
            {
                center += new Vector2(.54f, .48f) * cellRadius;
                radius = Mathf.Clamp(cellRadius * .12f, 1.5f, 5);
            }
            if (_campaign.Rivers != null)
            foreach (var building in installations)
            {
                if (building.Span is not {} span) continue;
                Vector2 Anchor(int index, LocalCell local)
                {
                    var offset = new Vector2(Mathf.Sqrt(3) * (local.Q + .5f * local.R), -1.5f * local.R)
                        * (_flatCellRadius * .13f * scale);
                    offset = UsesIsometric && _diorama != null
                        ? IsoProjection.Project(IsoProjection.Rotate(offset, Vector2.Zero, Mathf.DegToRad(_diorama.CameraDegrees)), 0)
                        : new Vector2(offset.X, -offset.Y);
                    return ScreenForCell(index, scale, _centers[index]) + offset;
                }
                var endRegion = (ulong)HexGrid.Region(new H3Index(span.End.Hex), _world.RegionResolution);
                if (CellFor(endRegion, span.End.Hex) is not {} last) continue;
                var firstPoint = Anchor(cell, building.LocalCenter);
                var lastPoint = Anchor(last, span.End.Cell);
                DrawLine(firstPoint, lastPoint, Colors.Black, 5, true);
                DrawLine(firstPoint, lastPoint, building.HasDamage ? Colors.Red : Colors.Gold, 3, true);
            }
            var color = BuildingStatusColor(AggregateStatus(installations));
            DrawCircle(center, radius + 2f, new Color(0f, 0f, 0f, 0.75f));
            DrawCircle(center, radius, color);

            if (installations.Count > 1)
            {
                DrawString(_font, center + new Vector2(radius + 4f, -radius - 6f),
                    installations.Count.ToString(), HorizontalAlignment.Left, -1, 11,
                    new Color(0.98f, 0.98f, 1f));
            }
        }
    }

    private List<(int Cell, BuildingInstance Representative, List<BuildingInstance> Installations)> SiteGroups()
    {
        if (_siteGroups is not null)
            return _siteGroups;

        var byCell = new Dictionary<int, List<BuildingInstance>>();
        foreach (var area in _areas)
        {
            foreach (var building in _campaign.Buildings(area.Index))
            {
                if (!_cellByKey.TryGetValue((area.Index, (ulong)building.ParentHex), out var cell))
                    continue;

                if (!byCell.TryGetValue(cell, out var list))
                {
                    list = new List<BuildingInstance>();
                    byCell[cell] = list;
                }

                list.Add(building);
            }
        }

        _siteGroups = new List<(int, BuildingInstance, List<BuildingInstance>)>(byCell.Count);
        foreach (var (cell, installations) in byCell)
            _siteGroups.Add((cell, MapModels.Representative(installations), installations));
        return _siteGroups;
    }

    private static BuildingStatus AggregateStatus(IReadOnlyList<BuildingInstance> installations)
    {
        var statuses = installations.Select(building => building.MapStatus).ToList();
        if (statuses.Contains(BuildingStatus.Destroyed)) return BuildingStatus.Destroyed;
        if (statuses.Contains(BuildingStatus.Damaged)) return BuildingStatus.Damaged;
        if (statuses.Contains(BuildingStatus.UnderConstruction)) return BuildingStatus.UnderConstruction;
        if (statuses.Contains(BuildingStatus.Idle)) return BuildingStatus.Idle;
        if (statuses.Contains(BuildingStatus.Operational)) return BuildingStatus.Operational;
        return BuildingStatus.Planned;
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

    private int? CellFor(ulong? region, ulong? hex)
        => region is { } foundRegion
           && hex is { } foundHex
           && _cellByKey.TryGetValue((foundRegion, foundHex), out var cell)
            ? cell
            : null;

    private ulong CenterHexValue(RegionArea area)
    {
        var regionIndex = area.Index;
        var tile = _world.GetRegion(regionIndex);
        return (ulong)tile.Cells[area.CenterHex];
    }

    private static string OfficeDetail(AdministrativeArea map, ulong region) =>
        string.Join(" / ", map.Offices.Where(o => o.Home == region || o.Claims.Contains(region)).Select(OfficeLabel));

    private string HoverDetail(RegionArea? area, RoverState? rover)
    {
        if (rover is not null)
            return RoverDetail(rover);

        if (area is null)
            return string.Empty;

        var tile = _world.GetRegion(area.Index);
        var biome = _world.Biomes[tile.DominantBiomeCode];
        var water = biome.IsWater
            ? $" · {biome.WaterKind.ToString().ToLowerInvariant()} water"
            : string.Empty;
        if (_administration is { } map)
            return $"region {area.Index} · {biome.DisplayName}{water} · {OfficeDetail(map, area.Index)}";
        var marker = SelectedRoverId is null
            ? "LMB opens region · RMB recentres window · click a rover to dispatch"
            : "LMB dispatches selected rover · Backspace exits area";
        return $"region {area.Index} · {biome.DisplayName}{water} · {tile.HexCount} hexes · {marker}";
    }

    private static string RoverDetail(RoverState rover)
    {
        var eta = rover.ArrivalGameHour is { } arrival
            ? $" · ETA hour {arrival:0.#}"
            : string.Empty;
        var terrain = RoverCatalogue.TryGet(rover.DefId, out var def) && def is not null
            ? def.TerrainMode.ToString()
            : "surface";
        return $"{rover.Name} · {terrain} · {rover.Status} · {rover.Health:0.#}% health{eta}";
    }

    private static Vector2 Project(Vector3 unit, Vector3 east, Vector3 north)
        => new(unit.Dot(east), unit.Dot(north));

    private static (Vector3 East, Vector3 North) TangentBasis(Vector3 center)
    {
        var east = new Vector3(-center.Z, 0f, center.X);
        if (east.LengthSquared() < 1e-8f)
            east = new Vector3(1f, 0f, 0f);

        east = east.Normalized();
        return (east, east.Cross(center).Normalized());
    }

    private static Vector3 ToUnitVector(H3.Model.LatLng latLng)
    {
        var cosLat = Math.Cos(latLng.Latitude);
        return new Vector3(
            (float)(cosLat * Math.Cos(latLng.Longitude)),
            (float)Math.Sin(latLng.Latitude),
            (float)(cosLat * Math.Sin(latLng.Longitude)));
    }
}

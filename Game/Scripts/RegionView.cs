using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using H3;
using H3.Extensions;
using Sim.Biomes;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Movement;
using Sim.Site;
using Sim.World;

/// <summary>Colour overlay shown on top of the region hex grid.</summary>
public enum RegionViewMode
{
    /// <summary>Biome colours (the default).</summary>
    Biome = 0,

    /// <summary>Elevation shading, normalised to this region's min/max.</summary>
    Terrain = 1,

    /// <summary>Composite site-score heatmap over a 7-hex footprint.</summary>
    SiteScore = 2,

    /// <summary>Dimmed base map with one aggregate marker per site (inspector overlay).</summary>
    Buildings = 3,

    /// <summary>Optional true-colour imagery from the body's sidecar.</summary>
    Imagery = 4,
    Hydrology = 5,
}

/// <summary>
/// One region, zoomed in: every fine hex of the region as a flat polygon on a
/// local tangent plane (gnomonic projection about the region centre).
///
/// The globe is the navigation view; this is the "look at the terrain" view
/// (design doc §2.6). Hexes are filled with their biome colour, outlined so the
/// grid reads, and craters are marked with a dot because they are an overlay,
/// not a biome. A plain left-click on a buildable hex opens its site; route
/// preview remains available as the <c>--route</c> automation hook.
/// </summary>
public partial class RegionView : Node2D
{
    /// <summary>Hovered hex, or -1 when the cursor is off the region.</summary>
    [Signal]
    public delegate void HexHoveredEventHandler(int ordinal, string biomeId, int elevationM, int craterKind);

    /// <summary>Clicked hex.</summary>
    [Signal]
    public delegate void HexSelectedEventHandler(int ordinal, string biomeId, int elevationM, int craterKind);

    /// <summary>Route preview computed: legs, kilometres, hours.</summary>
    [Signal]
    public delegate void RouteComputedEventHandler(int legs, double distanceKm, double hours);

    /// <summary>Route preview cleared (new start picked, or nothing selected).</summary>
    [Signal]
    public delegate void RouteClearedEventHandler();

    /// <summary>A buildable hex was left-clicked and should open as a site.</summary>
    [Signal]
    public delegate void SiteOpenedEventHandler(int ordinal, string biomeId);

    /// <summary>A non-buildable hex was left-clicked.</summary>
    [Signal]
    public delegate void SiteEntryRejectedEventHandler(string reason);

    /// <summary>Overlay mode changed.</summary>
    [Signal]
    public delegate void ViewModeChangedEventHandler(int mode);

    private const float MinZoom = 0.6f;
    private const float MaxZoom = 12f;
    private const float DragThresholdPixels = 4f;

    private static readonly Color BorderColor = new(0f, 0f, 0f, 0.22f);
    private static readonly Color HoverColor = new(1f, 1f, 1f, 0.95f);
    private static readonly Color SingleCraterColor = new(0.91f, 0.69f, 0.29f, 0.9f);
    private static readonly Color MultiCraterColor = new(0.89f, 0.41f, 0.29f, 0.9f);

    private BodyWorld _world = null!;
    private RegionTile _tile = null!;
    private SurfaceImagery? _imagery;
    private FluidOverlay? _fluid;

    private Vector2[] _centers = Array.Empty<Vector2>();
    private Vector3[] _unitCenters = Array.Empty<Vector3>();
    private Vector2[][] _corners = Array.Empty<Vector2[]>();
    private Color[] _biomeFills = Array.Empty<Color>();
    private Color[] _terrainFills = Array.Empty<Color>();
    private Color[] _imageryFills = Array.Empty<Color>();
    private Color[] _siteFills = Array.Empty<Color>();
    private Color[] _buildingFills = Array.Empty<Color>();
    private Color[] _activeFills = Array.Empty<Color>();
    private double[]? _siteScores;
    private double[] _sunlight = [];
    private double _siteScoreMs;
    private double _siteScoreMin;
    private double _siteScoreMax = 1.0;
    private short _terrainMin;
    private short _terrainMax;
    private string[] _biomeIds = Array.Empty<string>();
    private short[] _elevations = Array.Empty<short>();
    private CraterKind[] _craters = Array.Empty<CraterKind>();
    private bool[] _water = Array.Empty<bool>();
    private bool[] _buildable = Array.Empty<bool>();
    private readonly Dictionary<ulong, int> _ordinalByIndex = new();
    private float _cellRadius;
    private double _radiusKm = 1737.4;

    private CampaignState? _campaign;

    /// <summary>Read-only snapshot of installations, used only for site markers.</summary>
    private IReadOnlyList<BuildingInstance> _buildings = Array.Empty<BuildingInstance>();

    private Font _font = null!;

    private RoutePlan? _route;
    private int _routeFrom = -1;

    /// <summary>Route preview for the current pair of clicks, or null.</summary>
    public RoutePlan? Route => _route;

    /// <summary>Ordinal of the route start hex, or -1.</summary>
    public int RouteFrom => _routeFrom;

    /// <summary>Rover cruise speed used by the movement preview (km/h).</summary>
    public double BaseSpeedKmh { get; set; } = CampaignDefaults.DefaultRoverSpeedKmh;

    private readonly Dictionary<int, Vector2[]> _drawBuffers = new();
    private readonly Dictionary<int, Vector2[]> _closedBuffers = new();
    private Vector2[] _borderPoints = Array.Empty<Vector2>();
    private ArrayMesh? _fillMesh;
    private bool _fillMeshDirty = true;
    private ImageTexture _whiteTexture = null!;
    private double _drawTotalMs;
    private int _drawCount;

    private Vector2 _center;
    private Vector2 _pan;
    private float _pixelsPerRadian = 8000f;
    private float _zoom = 1f;

    private int _hovered = -1;
    private MapModels _models = null!;
    private readonly Button _build = new() { Text = "Build (B)", ToggleMode = true, FocusMode = Control.FocusModeEnum.None };
    private readonly OptionButton _picker = new() { FocusMode = Control.FocusModeEnum.None };
    private readonly Label _price = new();
    private BuildingDef[] _choices = [];
    private bool _canPlace;
    public event Action<bool, string>? BuildFeedback;

    private void InitConstruction()
    {
        _models = new(this);
        var panel = new PanelContainer { Position = new Vector2(335, 18) };
        AddChild(panel);
        var column = new VBoxContainer();
        panel.AddChild(column);
        var row = new HBoxContainer();
        column.AddChild(row);
        row.AddChild(_build);
        row.AddChild(_picker);
        column.AddChild(_price);
        _picker.ItemSelected += _ => UpdateBuildPreview();
        _build.Toggled += active =>
        {
            _build.Text = active ? "Done (B)" : "Build (B)";
            _picker.Visible = _price.Visible = active;
            panel.ResetSize();
            UpdateBuildPreview();
        };
        _picker.Visible = _price.Visible = false;
    }

    private void UpdateBuildPreview()
    {
        QueueRedraw();
        if (!_build.ButtonPressed || _campaign == null || _tile == null || _picker.Selected < 0) return;
        var def = _choices[_picker.Selected];
        var price = string.Join(" · ", def.Cost.Select(p => $"{p.Value:#,0.##} {p.Key}"));
        _price.Text = $"  {price} · {def.BuildTimeHours} h  ";
        if (_hovered < 0)
        {
            _price.Text += "\n  Click to build · Del removes hovered building";
            return;
        }
        var result = _campaign.RegionPlacement(def, _tile, _hovered, preview: true);
        _canPlace = result.Success;
        _price.Text += "\n  " + (result.Success ? "Click to place" : result.Error);
    }

    private void FinishBuild(bool success, string message)
    {
        RefreshBuildings();
        UpdateBuildPreview();
        BuildFeedback?.Invoke(success, message);
    }

    private void RemoveHovered()
    {
        if (_tile == null || _campaign == null || _hovered < 0) return;
        var site = _buildings.Where(b => (ulong)b.ParentHex == (ulong)_tile.Cells[_hovered]).ToArray();
        if (site.Length != 1 || site[0].LocalCenter != LocalGrid.Center || site[0].Span != null)
        {
            FinishBuild(false, "Use Site View to remove individual installations");
            return;
        }
        bool ok = _campaign.TryRemove(_tile, _hovered, LocalGrid.Center, out _);
        FinishBuild(ok, ok ? $"Removed {site[0].DefId}" : "Removal blocked by active orders or offices");
    }
    private int _selected = -1;

    private bool _dragging;
    private bool _panning;
    private Vector2 _dragStart;
    private Vector2 _lastMouse;

    /// <summary>Region shown by this view, or 0 before the first <see cref="Load"/>.</summary>
    public ulong RegionIndex => _tile?.Entry.Index ?? 0;

    public string RegionBiomeId { get; private set; } = string.Empty;

    /// <summary>Distinct biome ids present in this region, in first-seen order.</summary>
    public IReadOnlyList<string> BiomesPresent { get; private set; } = Array.Empty<string>();

    public int HexCount => _tile?.HexCount ?? 0;

    public bool IsLoaded => _tile is not null;

    /// <summary>The region tile displayed by this view.</summary>
    public RegionTile Tile => _tile!;

    /// <summary>Current colour overlay.</summary>
    public RegionViewMode ViewMode { get; private set; } = RegionViewMode.Biome;

    /// <summary>True when the loaded region has valid imagery colours.</summary>
    public bool HasImagery => _imagery is not null && _imageryFills.Length == _corners.Length;

    /// <summary>Binds the optional surface-colour sidecar before a region is loaded.</summary>
    public void SetImagery(SurfaceImagery? imagery) => _imagery = imagery;

    /// <summary>Binds the optional presentation-only fluid sidecar.</summary>
    public void SetFluid(FluidOverlay? fluid) => _fluid = fluid;
    public CoastGeometry? Coast { get; init; }
    private CoastWindow _coast = new();

    /// <summary>True when fluid strokes are available for this body.</summary>
    public bool HasFluid => _fluid is not null;

    /// <summary>Site-scoring configuration used by the heatmap and placement validation.</summary>
    public SiteScorerConfig SiteConfig { get; set; } = new() { BodyRadiusKm = 1737.4 };

    /// <summary>Installations in the current region (read-only inspector snapshot).</summary>
    public IReadOnlyList<BuildingInstance> Buildings => _buildings;

    /// <summary>Number of fine hexes that contain at least one installation.</summary>
    public int SiteCount => _buildings.Select(building => (ulong)building.ParentHex).Distinct().Count();

    /// <summary>Lowest elevation in the current region (metres).</summary>
    public short TerrainMinM => _terrainMin;

    /// <summary>Highest elevation in the current region (metres).</summary>
    public short TerrainMaxM => _terrainMax;

    /// <summary>Lowest composite site score in the current region.</summary>
    public double SiteScoreMin => _siteScoreMin;

    /// <summary>Highest composite site score in the current region.</summary>
    public double SiteScoreMax => _siteScoreMax;

    /// <summary>Time spent computing the site-score heatmap for the current region (ms).</summary>
    public double SiteScoreMs => _siteScoreMs;

    /// <summary>True when a fine hex's biome permits construction.</summary>
    public bool CanEnterSite(int ordinal)
        => (uint)ordinal < (uint)_buildable.Length && _buildable[ordinal];

    /// <summary>Stable biome id of a fine hex, or an empty string when out of range.</summary>
    public string BiomeIdAt(int ordinal)
        => (uint)ordinal < (uint)_biomeIds.Length ? _biomeIds[ordinal] : string.Empty;

    /// <summary>Composite site score at a hex ordinal, or null before scores are computed.</summary>
    public double? SiteScoreAt(int ordinal)
        => _siteScores is not null && (uint)ordinal < (uint)_siteScores.Length
            ? _siteScores[ordinal]
            : null;

    public double? SunlightAt(int ordinal)
        => (uint)ordinal < (uint)_sunlight.Length ? _sunlight[ordinal] : null;

    /// <summary>CPU time spent in the most recent <c>_Draw</c> call (ms).</summary>
    public double LastDrawMs { get; private set; }

    /// <summary>Average CPU time per <c>_Draw</c> since <see cref="ResetDrawStats"/> (ms).</summary>
    public double AverageDrawMs => _drawCount > 0 ? _drawTotalMs / _drawCount : 0.0;

    /// <summary>Clears the draw-time accumulator used by the performance HUD.</summary>
    public void ResetDrawStats()
    {
        _drawTotalMs = 0.0;
        _drawCount = 0;
    }

    public void Load(BodyWorld world, ulong regionIndex)
    {
        _world = world;
        _tile = world.GetRegion(regionIndex);
        RegionBiomeId = world.Biomes[_tile.DominantBiomeCode].Id;

        var cells = _tile.Cells;
        var count = cells.Count;

        _centers = new Vector2[count];
        _unitCenters = new Vector3[count];
        _corners = new Vector2[count][];
        _biomeFills = new Color[count];
        _terrainFills = new Color[count];
        _imageryFills = Array.Empty<Color>();
        if (_imagery is not null)
        {
            var imageryFills = new Color[count];
            if (_imagery.TryCopyRegion(regionIndex, count, imageryFills))
                _imageryFills = imageryFills;
        }

        _buildingFills = new Color[count];
        _siteFills = Array.Empty<Color>();
        _siteScores = null;
        _sunlight = [];
        _siteScoreMs = 0;
        _biomeIds = new string[count];
        _elevations = new short[count];
        _craters = new CraterKind[count];
        _water = new bool[count];
        _buildable = new bool[count];
        _radiusKm = world.Manifest.Body.RadiusKm;
        SiteConfig = (_campaign?.SiteConfig ?? SiteConfig) with { BodyRadiusKm = _radiusKm };

        var regionCenter = ToUnitVector(_tile.Region.ToLatLng());
        var (east, north) = TangentBasis(regionCenter);
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        var biomesPresent = new List<string>();
        var borderPointCount = 0;
        var surface = new ReliefMath.SurfaceRange();
        _coast = new CoastWindow();
        Func<Vector3, Vector2> project = p => Project(p, regionCenter, east, north);

        for (var i = 0; i < count; i++)
        {
            var record = _tile[i];
            var biome = world.Biomes[record.BiomeCode];
            if (_campaign?.Rivers != null && biome.WaterKind == WaterKind.River
                && world.Biomes.TryGetById("earth.plains", out var plains)) biome = plains;

            _biomeFills[i] = BiomePalette.For(biome.Id);
            _biomeIds[i] = biome.Id;
            _elevations[i] = record.ElevationM;
            _craters[i] = record.Crater;
            _water[i] = biome.IsWater;
            var river = _coast.AddChannel(i, _campaign?.Rivers, (ulong)cells[i], biome.WaterKind,
                project);
            var mixed = !river && _coast.Add(i, Coast?.Project((ulong)cells[i], biome.WaterKind, project));
            surface.Include(record.ElevationM, mixed ? WaterKind.Ocean : biome.WaterKind);
            _buildable[i] = biome.Buildable;

            if (!biomesPresent.Contains(biome.Id))
                biomesPresent.Add(biome.Id);

            var boundary = cells[i].GetCellBoundaryVertices().ToList();
            var corners = new Vector2[boundary.Count];

            for (var v = 0; v < boundary.Count; v++)
            {
                corners[v] = Project(ToUnitVector(boundary[v]), regionCenter, east, north);
                min = new Vector2(Mathf.Min(min.X, corners[v].X), Mathf.Min(min.Y, corners[v].Y));
                max = new Vector2(Mathf.Max(max.X, corners[v].X), Mathf.Max(max.Y, corners[v].Y));
            }

            _corners[i] = corners;
            _unitCenters[i] = ToUnitVector(cells[i].ToLatLng());
            _centers[i] = Project(_unitCenters[i], regionCenter, east, north);
            borderPointCount += corners.Length * 2;
        }

        _borderPoints = new Vector2[borderPointCount];
        _fillMeshDirty = true;

        _terrainMin = surface.Min;
        _terrainMax = surface.Max;

        BiomesPresent = biomesPresent;

        var elevationSpan = ReliefMath.EffectiveSpan(
            _terrainMax - _terrainMin, _world.Manifest.Body.Key);
        for (var i = 0; i < count; i++)
        {
            _terrainFills[i] = _water[i]
                ? _biomeFills[i]
                : TerrainPalette.For(surface.HeightAboveBase(_elevations[i], false) / elevationSpan, world.BodyKey);

            var biomeFill = _biomeFills[i];
            _buildingFills[i] = new Color(biomeFill.R * 0.32f, biomeFill.G * 0.32f, biomeFill.B * 0.32f, 1f);
        }

        _ordinalByIndex.Clear();
        for (var i = 0; i < cells.Count; i++)
            _ordinalByIndex[(ulong)cells[i]] = i;
        ClearRoute();
        _cellRadius = EstimateCellRadius();

        if (_campaign is not null)
        {
            _campaign.MarkVisited(regionIndex);
            _buildings = _campaign.Buildings(regionIndex);
        }
        else
        {
            _buildings = Array.Empty<BuildingInstance>();
        }

        _hovered = -1;
        _selected = -1;
        _build.ButtonPressed = false;
        _choices = _campaign?.Registry.All.Values.Where(d => !EarthBuildings.IsBridge(d.Id)
                && (_campaign.Rivers != null || !EarthBuildings.RequiresRivers(d.Id)))
            .OrderBy(d => d.Category).ThenBy(d => d.DisplayName, StringComparer.Ordinal).ToArray() ?? [];
        _picker.Clear();
        foreach (var def in _choices) _picker.AddItem(def.DisplayName);
        _build.Disabled = _choices.Length == 0;

        if (ViewMode == RegionViewMode.SiteScore)
            RefreshSiteScores();

        UpdateActiveFills();

        var size = GetViewportRect().Size;
        var span = new Vector2(Mathf.Max(max.X - min.X, 1e-6f), Mathf.Max(max.Y - min.Y, 1e-6f));
        var fit = Mathf.Min(size.X * 0.92f / span.X, size.Y * 0.84f / span.Y);

        _center = size * 0.5f;
        _zoom = 1f;
        _pixelsPerRadian = fit;
        _pan = -((min + max) * 0.5f) * fit;

        Visible = true;
        QueueRedraw();
    }

    public override void _Ready()
    {
        InitConstruction();
        _font = ThemeDB.FallbackFont;

        var white = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        white.Fill(Colors.White);
        _whiteTexture = ImageTexture.CreateFromImage(white);

        GetViewport().SizeChanged += OnViewportResized;
        SetProcessUnhandledInput(true);
    }

    public override void _Draw()
    {
        if (_tile is null)
            return;

        var drawStart = Stopwatch.GetTimestamp();
        var scale = _pixelsPerRadian * _zoom;
        var fills = _activeFills.Length == _corners.Length ? _activeFills : _biomeFills;

        var borderIndex = 0;
        for (var i = 0; i < _corners.Length; i++)
        {
            var corners = _corners[i];
            var screen = ScreenBuffer(corners.Length);

            for (var v = 0; v < corners.Length; v++)
                screen[v] = ToScreen(corners[v], scale);

            for (var v = 0; v < corners.Length; v++)
            {
                _borderPoints[borderIndex++] = screen[v];
                _borderPoints[borderIndex++] = screen[(v + 1) % corners.Length];
            }
        }

        if (_fillMeshDirty || _fillMesh is null)
            BuildFillMesh(fills);

        var meshTransform = new Transform2D(
            new Vector2(scale, 0f),
            new Vector2(0f, -scale),
            _center + _pan);

        DrawMesh(_fillMesh, _whiteTexture, meshTransform);
        DrawMultiline(_borderPoints, BorderColor, 1f, false);
        DrawFluid(scale);

        // The heatmap already encodes crater clearance; dots would fight it.
        if (ViewMode != RegionViewMode.SiteScore)
        {
            for (var i = 0; i < _corners.Length; i++)
            {
                if (_craters[i] == CraterKind.None)
                    continue;

                var position = ToScreen(_centers[i], scale);
                var radius = Mathf.Max(1.5f, _cellRadius * scale * 0.28f);
                var color = _craters[i] == CraterKind.MultiCell ? MultiCraterColor : SingleCraterColor;
                DrawCircle(position, radius, color);
            }
        }

        DrawSiteMarkers(scale);

        if (_routeFrom >= 0 && _route is null)
            DrawMarker(_routeFrom, scale, new Color(0.55f, 0.85f, 1f, 0.95f));

        if (_route is not null && _route.LegCount > 0)
            DrawRoute(_route, scale);

        if (_hovered >= 0)
        {
            var screen = ScreenBuffer(_corners[_hovered].Length);
            for (var v = 0; v < screen.Length; v++)
                screen[v] = ToScreen(_corners[_hovered][v], scale);

            DrawPolyline(Close(screen), !_build.ButtonPressed ? HoverColor :
                _canPlace ? Colors.LightGreen : Colors.Salmon, _build.ButtonPressed ? 4f : 2f, true);
        }

        if (_selected >= 0 && _selected != _hovered)
        {
            var screen = ScreenBuffer(_corners[_selected].Length);
            for (var v = 0; v < screen.Length; v++)
                screen[v] = ToScreen(_corners[_selected][v], scale);

            DrawPolyline(Close(screen), new Color(0.55f, 0.85f, 1f, 0.95f), 2f, true);
        }

        LastDrawMs = (Stopwatch.GetTimestamp() - drawStart) * 1000.0 / Stopwatch.Frequency;
        _drawTotalMs += LastDrawMs;
        _drawCount++;
    }

    private void BuildFillMesh(Color[] fills)
    {
        var coast = CoastWindow.Show(ViewMode) ? _coast : null;
        var vertexCount = coast?.VertexCount ?? 0;
        for (var i = 0; i < _corners.Length; i++)
            vertexCount += _corners[i].Length * 3;

        var vertices = new Vector2[vertexCount];
        var colors = new Color[vertexCount];
        var index = 0;

        for (var i = 0; i < _corners.Length; i++)
        {
            var center = _centers[i];
            var corners = _corners[i];
            var color = coast?.Base(i, fills[i]) ?? fills[i];

            for (var v = 0; v < corners.Length; v++)
            {
                vertices[index] = center;
                colors[index++] = color;

                vertices[index] = corners[v];
                colors[index++] = color;

                vertices[index] = corners[(v + 1) % corners.Length];
                colors[index++] = color;
            }
            coast?.Append(i, vertices, colors, ref index);
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Color] = colors;

        _fillMesh = new ArrayMesh();
        _fillMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _fillMeshDirty = false;
    }

    /// <summary>
    /// One marker per parent fine hex. Region and colony views are inspectors:
    /// the site holds many installations, so only the aggregate count and the
    /// most urgent status are shown here. Open the site to place or remove.
    /// </summary>
    private void DrawSiteMarkers(float scale)
    {
        var groups = _buildings.GroupBy(b => (ulong)b.ParentHex).Where(g => _ordinalByIndex.ContainsKey(g.Key)).ToArray();
        if (_campaign != null)
            _models.Draw(_campaign, groups.Select(g => (MapModels.Representative(g),
                ToScreen(_centers[_ordinalByIndex[g.Key]], scale))), _cellRadius * scale);
        foreach (var group in groups)
        {
            if (!_ordinalByIndex.TryGetValue(group.Key, out var ordinal))
                continue;

            var installations = group.ToArray();
            var color = BuildingStatusColor(AggregateStatus(installations));
            var center = ToScreen(_centers[ordinal], scale);
            var radius = Mathf.Max(3.5f, _cellRadius * scale * 0.28f);

            if (_models.Shown(group.Key))
            {
                center += new Vector2(.53f, .52f) * _cellRadius * scale;
                radius = Mathf.Clamp(radius * .46f, 2, 6);
            }
            DrawCircle(center, radius + 1.5f, new Color(0f, 0f, 0f, 0.7f));
            DrawCircle(center, radius, color);

            if (ViewMode == RegionViewMode.Hydrology)
            {
                var labels = installations.Where(b => b.Span != null || b.DefId is "barge_port" or "river_water_intake")
                    .Select(b => b.Span == null ? (b.DefId == "barge_port" ? "Port" : "Intake")
                        : b.Status == BuildingStatus.Destroyed ? "Blocked" : b.HasDamage ? "Road closed"
                        : b.Status != BuildingStatus.Operational || b.Paused ? "Offline"
                        : b.DefId == "bridge_low" ? "1 m · no barges" : "12 m · open");
                DrawString(_font, center + new Vector2(radius + 3, 0), string.Join(" · ", labels),
                    HorizontalAlignment.Left, -1, 12, Colors.White);
            }
            else if (installations.Length > 1)
            {
                DrawString(_font, center + new Vector2(radius + 4f, -radius - 6f),
                    installations.Length.ToString(), HorizontalAlignment.Left, -1, 11,
                    new Color(0.95f, 0.97f, 1f));
            }
        }
    }

    private static BuildingStatus AggregateStatus(IReadOnlyList<BuildingInstance> installations)
    {
        // Worst-first so a damaged or unfinished installation is never hidden
        // by a healthy neighbour in the same site.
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

    private void DrawMarker(int ordinal, float scale, Color color)
    {
        var screen = ScreenBuffer(_corners[ordinal].Length);
        for (var v = 0; v < screen.Length; v++)
            screen[v] = ToScreen(_corners[ordinal][v], scale);

        DrawPolyline(Close(screen), color, 2.5f, true);
    }

    private void DrawFluid(float scale)
    {
        if (_campaign?.Rivers != null) return;
        if (_fluid is null || _tile is null)
            return;

        var strokes = _fluid.StrokesForRegion(
            RegionIndex,
            _tile,
            _ordinalByIndex,
            _centers,
            center => ToScreen(center, scale),
            _cellRadius,
            scale);

        foreach (var stroke in strokes)
            DrawLine(stroke.From, stroke.To, stroke.Color, stroke.Width, true);
    }

    private void DrawRoute(RoutePlan route, float scale)
    {
        var points = new Vector2[route.LegCount + 1];
        points[0] = ToScreen(_centers[route.Start], scale);

        for (var i = 0; i < route.LegCount; i++)
            points[i + 1] = ToScreen(_centers[route.Legs[i].To], scale);

        DrawPolyline(points, new Color(0.35f, 0.85f, 1f, 0.95f), 3f, true);
        DrawCircle(points[0], 5f, new Color(0.55f, 0.85f, 1f));
        DrawCircle(points[^1], 5f, new Color(1f, 0.6f, 0.35f));
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible)
            return;

        switch (@event)
        {
            case InputEventKey { Pressed: true, Echo: false } key when !_build.Disabled:
                if (key.Keycode == Key.B) _build.ButtonPressed = !_build.ButtonPressed;
                else if (_build.ButtonPressed && key.Keycode == Key.Delete) RemoveHovered();
                else if (_build.ButtonPressed && key.Keycode is Key.Comma or Key.Period)
                {
                    _picker.Select((_picker.Selected + (key.Keycode == Key.Comma ? -1 : 1) + _choices.Length) % _choices.Length);
                    UpdateBuildPreview();
                }
                else return;
                GetViewport().SetInputAsHandled();
                break;
            case InputEventMouseButton button:
                HandleMouseButton(button);
                break;

            case InputEventMouseMotion motion:
                HandleMouseMotion(motion);
                break;
        }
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
                    {
                        UpdateHover(button.Position);
                        SelectHovered();
                    }
                }

                break;

            case MouseButton.Right:
                _panning = button.Pressed;
                if (!_panning) UpdateHover(button.Position);
                _lastMouse = button.Position;
                break;
        }
    }

    private void HandleMouseMotion(InputEventMouseMotion motion)
    {
        if (_panning)
        {
            _pan += motion.Position - _lastMouse;
            _lastMouse = motion.Position;
            QueueRedraw();
            return;
        }

        if (_dragging)
        {
            _pan += motion.Position - _lastMouse;
            _lastMouse = motion.Position;
            _hovered = -1;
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
        UpdateHover(anchor);
        QueueRedraw();
    }

    private void UpdateHover(Vector2 mouse)
    {
        var hit = Pick(mouse);
        if (hit == _hovered)
            return;

        _hovered = hit;
        UpdateBuildPreview();

        if (hit < 0)
        {
            EmitSignal(SignalName.HexHovered, -1, string.Empty, 0, 0);
            return;
        }

        EmitSignal(SignalName.HexHovered, hit, _biomeIds[hit], (int)_elevations[hit], (int)_craters[hit]);
    }

    private void SelectHovered()
    {
        if (_hovered < 0)
        {
            _selected = -1;
            ClearRoute();
            QueueRedraw();
            return;
        }

        _selected = _hovered;
        EmitSignal(SignalName.HexSelected, _selected, _biomeIds[_selected],
            (int)_elevations[_selected], (int)_craters[_selected]);

        if (_build.ButtonPressed && _campaign != null && _tile != null)
        {
            var def = _choices[_picker.Selected];
            var result = _campaign.RegionPlacement(def, _tile, _selected);
            FinishBuild(result.Success, result.Success ? $"Placed {def.DisplayName}" : result.Error);
            return;
        }

        // A plain click drills into the hex; route preview is an automation-only
        // hook (--route), so clicking no longer arms or advances a two-hex pair.
        var biomeId = _biomeIds[_selected];
        var biomeName = _world.Biomes.TryGetById(biomeId, out var biome)
            ? biome.DisplayName
            : biomeId;
        if (_buildable[_selected])
            EmitSignal(SignalName.SiteOpened, _selected, biomeId);
        else
            EmitSignal(SignalName.SiteEntryRejected,
                $"hex {_selected} · {biomeName} is not buildable");

        QueueRedraw();
    }

    private void ClearRoute()
    {
        if (_route is null)
            return;

        _route = null;
        EmitSignal(SignalName.RouteCleared);
    }

    /// <summary>Binds the campaign that owns site state for every region.</summary>
    public void SetCampaign(CampaignState campaign)
    {
        ArgumentNullException.ThrowIfNull(campaign);

        _campaign = campaign;
        SiteConfig = campaign.SiteConfig;
        RefreshBuildings();
        QueueRedraw();
    }

    private void RefreshBuildings()
    {
        _buildings = _campaign is not null && _tile is not null
            ? _campaign.Buildings(_tile.Entry.Index)
            : Array.Empty<BuildingInstance>();
    }

    /// <summary>Refreshes site scores when switching to the score overlay.</summary>
    public void SetViewMode(RegionViewMode mode)
    {
        // Never show a labelled imagery overlay over biome fallback colours.
        if (mode == RegionViewMode.Imagery && !HasImagery)
            mode = RegionViewMode.Biome;

        if (ViewMode == mode)
            return;

        ViewMode = mode;

        if (mode == RegionViewMode.SiteScore)
            RefreshSiteScores();

        UpdateActiveFills();
        EmitSignal(SignalName.ViewModeChanged, (int)mode);
        QueueRedraw();
    }

    /// <summary>Advances to the next available overlay mode (wraps).</summary>
    public void CycleViewMode()
    {
        var next = (int)ViewMode + 1;
        for (var attempt = 0; attempt < 6; attempt++, next++)
        {
            var mode = (RegionViewMode)(next % 6);
            if (mode == RegionViewMode.Hydrology && _campaign?.Rivers == null) continue;
            if (mode == RegionViewMode.Imagery && !HasImagery)
                continue;

            SetViewMode(mode);
            return;
        }
    }

    private void RefreshSiteScores()
    {
        if (_tile is null)
            return;

        var count = _tile.HexCount;
        var scores = new double[count];
        _sunlight = new double[count];
        var buildable = new bool[count];

        var stopwatch = Stopwatch.StartNew();
        var batch = new RegionTileScoring.Batch(_world, SiteConfig);
        for (var i = 0; i < count; i++)
        {
            var score = batch.Score(_tile, i);
            scores[i] = score.CompositeWith(SiteConfig.Weights);
            _sunlight[i] = score.Factors.Sunlight;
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

            if (scores[i] < min) min = scores[i];
            if (scores[i] > max) max = scores[i];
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

        _siteScores = scores;
        _siteFills = fills;

        GD.Print($"site scores: {count} hexes in {_siteScoreMs:F1} ms " +
                 $"(range {_siteScoreMin:P0} – {_siteScoreMax:P0})");
    }

    private void UpdateActiveFills()
    {
        _coast.Hydrology = ViewMode == RegionViewMode.Hydrology;
        _activeFills = ViewMode switch
        {
            RegionViewMode.Terrain => _terrainFills,
            RegionViewMode.Imagery when HasImagery => _imageryFills,
            RegionViewMode.SiteScore => _siteFills,
            RegionViewMode.Buildings => _buildingFills,
            _ => _biomeFills,
        };

        _fillMeshDirty = true;
    }

    /// <summary>Dev/demo: plans a route between two hex ordinals without clicking.</summary>
    public bool ShowRoute(int from, int to)
    {
        if (_tile is null || (uint)from >= (uint)_tile.HexCount || (uint)to >= (uint)_tile.HexCount)
            return false;

        _routeFrom = from;
        _selected = to;

        var plan = _campaign == null ? RegionalRoutePlanner.PlanLocal(_world, _tile, from, to, BaseSpeedKmh)
            : _campaign.PreviewLandRoute(_tile, from, to, BaseSpeedKmh);
        if (plan is null)
        {
            ClearRoute();
            QueueRedraw();
            return false;
        }

        _route = plan;
        EmitSignal(SignalName.RouteComputed, plan.LegCount, plan.TotalDistanceKm, plan.TotalHours);
        QueueRedraw();
        return true;
    }

    private int Pick(Vector2 mouse)
    {
        if (_centers.Length == 0)
            return -1;

        var scale = _pixelsPerRadian * _zoom;
        var maxDistance = Mathf.Max(6f, _cellRadius * scale * 1.1f);
        var maxDistanceSquared = maxDistance * maxDistance;

        var best = -1;
        var bestDistance = float.MaxValue;

        for (var i = 0; i < _centers.Length; i++)
        {
            var distance = ToScreen(_centers[i], scale).DistanceSquaredTo(mouse);
            if (distance < bestDistance && distance <= maxDistanceSquared)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
    }

    private Vector2 ToScreen(Vector2 plane, float scale)
        => _center + _pan + new Vector2(plane.X * scale, -plane.Y * scale);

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

    private float EstimateCellRadius()
    {
        var sum = 0f;
        var count = 0;

        for (var i = 0; i < _centers.Length; i++)
        {
            foreach (var corner in _corners[i])
            {
                sum += _centers[i].DistanceTo(corner);
                count++;
            }
        }

        return count > 0 ? sum / count : 0.001f;
    }

    private void OnViewportResized()
    {
        _center = GetViewportRect().Size * 0.5f;
        QueueRedraw();
    }

    private static Vector2 Project(Vector3 v, Vector3 center, Vector3 east, Vector3 north)
    {
        // Gnomonic: divide by the cosine of the angle from the region centre.
        var cos = v.Dot(center);
        if (cos < 0.2f)
            cos = 0.2f;

        return new Vector2(v.Dot(east) / cos, v.Dot(north) / cos);
    }

    private static (Vector3 East, Vector3 North) TangentBasis(Vector3 center)
    {
        // East = normalise(cross(polarAxis, center)); north completes the frame.
        var east = new Vector3(-center.Z, 0f, center.X);
        if (east.LengthSquared() < 1e-8f)
            east = new Vector3(1f, 0f, 0f);

        east = east.Normalized();
        var north = east.Cross(center).Normalized();
        return (east, north);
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

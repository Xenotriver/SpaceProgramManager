using System;
using System.Collections.Generic;
using Godot;
using Sim.Buildings;
using Sim.Campaign;
using Sim.Site;

/// <summary>
/// Transparent orthographic 3D pass aligned to the map's projected hex centres.
/// Instances are batched by model and LOD tier with MultiMesh, culled against
/// the active map view, and the rendered texture is reused until the camera or
/// draw state changes.
/// </summary>
internal sealed class MapModels(Node2D map)
{
    private const float FlatPitchDegrees = 70f;
    private const float IsoPitchDegrees = 35.26439f;
    private const float CameraDistance = 15000f;
    private const float CameraFar = 30000f;
    private const float CullPaddingPixels = 8f;
    // Preserve the old city marker's 12 px minimum over its 34-unit camera span.
    private const float MinCityUnit = 12f / 34f;

    public readonly record struct Crossing(BuildingInstance Building, Vector2 Start, Vector2 End);

    public static IEnumerable<Crossing> Crossings(IEnumerable<BuildingInstance> buildings,
        Func<ulong, Vector2?> center, float radius, int? isoDegrees = null)
    {
        Vector2 Offset(LocalCell cell)
        {
            var p = new Vector2(Mathf.Sqrt(3) * (cell.Q + .5f * cell.R), -1.5f * cell.R) * (.13f * radius);
            return isoDegrees is int yaw
                ? IsoProjection.Project(IsoProjection.Rotate(p, Vector2.Zero, Mathf.DegToRad(yaw)), 0)
                : new Vector2(p.X, -p.Y);
        }

        foreach (var b in buildings)
            if (b.Span is { } span && center((ulong)b.ParentHex) is { } a && center(span.End.Hex) is { } z)
                yield return new Crossing(b, a + Offset(b.LocalCenter), z + Offset(span.End.Cell));
    }

    private readonly struct ModelView
    {
        public ColonyModel? Model { get; init; }
        public int Tier { get; init; }
        public ModelScreenBounds Bounds { get; init; }
        public float CullRadius { get; init; }
    }

    private struct SiteDraw
    {
        public ColonyModel Model;
        public int Tier;
        public int Stage;
        public Vector3 Origin;
        public float Yaw;
        public Transform3D Transform;
    }

    private readonly struct LinkDraw(int from, int to, int startPort, int endPort)
    {
        public int From { get; } = from;
        public int To { get; } = to;
        public int StartPort { get; } = startPort;
        public int EndPort { get; } = endPort;
    }

    private sealed class Batch
    {
        public required MultiMesh Instances { get; init; }
        public required MultiMeshInstance3D Node { get; init; }
    }

    private readonly ColonyModelCatalog _catalog = ColonyModelCatalog.Shared;
    private readonly ModelLodPolicy _lod = new();
    private readonly HashSet<ulong> _shown = [];
    private readonly HashSet<Guid> _drawn = [];
    private readonly Dictionary<string, ModelView> _views = new(StringComparer.Ordinal);
    private readonly List<SiteDraw> _sites = [];
    private readonly List<Rect2> _cityBounds = [];
    private readonly Dictionary<ulong, int> _siteIndex = [];
    private readonly List<LinkDraw> _links = [];
    private readonly Dictionary<ColonyModelTier, Batch> _batches = [];
    private Dictionary<ColonyModelTier, List<Transform3D>> _previous = [];
    private Dictionary<ColonyModelTier, List<Transform3D>> _scratch = [];
    private readonly Stack<List<Transform3D>> _listPool = [];
    private SubViewport? _viewport;
    private Camera3D _camera = null!;
    private Vector2I _renderedSize;
    private float _renderedPitch;
    private bool _hasCached;

    /// <summary>True while a 3D model is actually drawn on the current map frame.</summary>
    public bool Shown(ulong hex) => _shown.Contains(hex);
    public bool Shown(BuildingInstance building) => _drawn.Contains(building.Id);

    // Status pins are drawn on top of the 3D pass. Keep them on their own module
    // when the usual lower-right corner would label a foreground tower instead.
    public Vector2 PinPosition(Vector2 center, Vector2 offset, float radius)
    {
        var pin = center + offset;
        foreach (var bounds in _cityBounds)
            if (bounds.Grow(radius).HasPoint(pin))
                return center;
        return pin;
    }

    public void Draw(CampaignState campaign, IEnumerable<(BuildingInstance Building, Vector2 Center)> sites,
        IEnumerable<(ulong Hex, Vector2 Center)> cities, float radius, int? isoDegrees = null,
        bool localSite = false, IEnumerable<Crossing>? crossings = null)
    {
        _shown.Clear();
        _drawn.Clear();
        _cityBounds.Clear();
        _sites.Clear();
        _siteIndex.Clear();
        _links.Clear();
        _views.Clear();

        var size = (Vector2I)map.GetViewportRect().Size;
        if (size.X < 2 || size.Y < 2 || radius <= 0f)
        {
            HideBatches();
            _hasCached = false;
            return;
        }

        var iso = isoDegrees is not null;
        var pitchDegrees = iso ? IsoPitchDegrees : FlatPitchDegrees;
        var pitch = Mathf.DegToRad(pitchDegrees);
        var baseYaw = Mathf.DegToRad(iso ? isoDegrees!.Value + 45f : 0f);
        var unit = radius * Mathf.Sqrt(3f) / 32f * (iso ? Mathf.Sqrt(1.5f) : 1f);
        var sinPitch = Mathf.Sin(pitch);
        var sizeF = new Vector2(size.X, size.Y);
        var halfSize = sizeF * 0.5f;
        var cullRect = new Rect2(Vector2.Zero, sizeF).Grow(CullPaddingPixels);

        Vector3 Ground(Vector2 center)
        {
            var offset = center - halfSize;
            return new Vector3(offset.X, 0f, offset.Y / sinPitch);
        }

        foreach (var (building, center) in sites)
        {
            if (building.Span != null)
                continue;

            var hex = (ulong)building.ParentHex;
            if (!localSite && _siteIndex.ContainsKey(hex))
                continue;

            var modelId = BuildingAssets.ModelId(building.DefId, building.ModelSize);
            if (!_views.TryGetValue(modelId, out var view))
            {
                var model = _catalog.Resolve(modelId);
                if (model is null)
                {
                    view = new ModelView { Tier = -1 };
                }
                else
                {
                    var bounds = ModelProjection.Project(model.Bounds, unit, pitch, baseYaw);
                    var desired = _lod.Select(model.Id, bounds.Extent);
                    var tier = desired == ModelLodPolicy.Pin ? -1 : model.ResolveTier(desired);
                    view = new ModelView
                    {
                        Model = tier >= 0 ? model : null,
                        Tier = tier,
                        Bounds = bounds,
                        CullRadius = BoundsRadius(model.Bounds, unit),
                    };
                }

                _views[modelId] = view;
            }

            if (view.Model is null || view.Tier < 0)
                continue;

            var projected = view.Bounds.ToScreenRect(center);
            // Linked modules can rotate to any socket facing; a projected sphere covers every yaw.
            var padded = projected.Grow(Mathf.Max(CullPaddingPixels, view.CullRadius));
            if (!cullRect.Intersects(padded))
                continue;

            var origin = Ground(center);
            var site = new SiteDraw
            {
                Model = view.Model,
                Tier = view.Tier,
                Stage = ConstructionStage.For(building.Status, building.Progress),
                Origin = origin,
                Yaw = baseYaw,
                Transform = MakeTransform(origin, baseYaw, unit),
            };

            if (!localSite) _siteIndex[hex] = _sites.Count;
            _sites.Add(site);
            _shown.Add(hex);
            _drawn.Add(building.Id);
        }

        if (crossings != null)
            foreach (var crossing in crossings)
                if (cullRect.Intersects(new Rect2(crossing.Start, crossing.End - crossing.Start).Abs().Grow(radius)))
                    DrawBridge(crossing.Building, Ground(crossing.Start), Ground(crossing.End), pitch);

        // Share the depth buffer with modules and links, without treating cities
        // as connectable buildings. A placed model takes priority on its own hex.
        var cityUnit = Mathf.Max(unit, MinCityUnit);
        ColonyModel? city = null;
        int cityTier = -1;
        ModelScreenBounds cityBounds = default;
        foreach (var (hex, center) in cities)
        {
            if (_shown.Contains(hex))
                continue;
            if (city is null)
            {
                city = _catalog.Resolve("City");
                if (city is null)
                    break;
                cityBounds = ModelProjection.Project(city.Bounds, cityUnit, pitch, baseYaw);
                cityTier = city.ResolveTier(Math.Min(ModelLodPolicy.Lod3, _lod.Select(city.Id, cityBounds.Extent)));
            }
            var rect = cityBounds.ToScreenRect(center);
            if (!cullRect.Intersects(rect))
                continue;
            _cityBounds.Add(rect);
            AddInstance(city.Tiers[cityTier]!, MakeTransform(Ground(center), baseYaw, cityUnit));
        }

        if (!localSite && _sites.Count > 0)
            AlignConnections(campaign, baseYaw);

        for (var i = 0; i < _sites.Count; i++)
        {
            var site = _sites[i];
            site.Transform = MakeTransform(site.Origin, site.Yaw, unit);
            _sites[i] = site;
            AddInstance(_catalog.Variant(site.Model, site.Stage, site.Tier), site.Transform);
        }

        if (_links.Count > 0)
        {
            var connector = _catalog.Resolve("connector");
            var connectorTier = connector?.ResolveTier(Math.Min(ModelLodPolicy.Lod3,
                _lod.Select(connector.Id, unit * 4.72f))) ?? -1;
            if (connector is not null && connectorTier >= 0)
            {
                var key = connector.Tiers[connectorTier]!;
                foreach (var link in _links)
                {
                    var from = _sites[link.From];
                    var to = _sites[link.To];
                    if (!from.Model.TryPort(link.StartPort, out var startLocal)
                        || !to.Model.TryPort(link.EndPort, out var endLocal))
                        continue;

                    var p = from.Transform * startLocal;
                    var q = to.Transform * endLocal;
                    // Each kit connector is four metres long along +X. Meet halfway even on distorted H3 cells.
                    if (p.DistanceSquaredTo(q) < .001f)
                        continue;

                    var x = (q - p) / 8f;
                    var side = x.Cross(Vector3.Up);
                    if (side.LengthSquared() < 1e-8f)
                        continue;

                    var z = side.Normalized() * unit;
                    AddInstance(key, new Transform3D(new Basis(x, Vector3.Up * unit, z), p));
                    AddInstance(key, new Transform3D(new Basis(-x, Vector3.Up * unit, -z), q));
                }
            }
        }

        if (_scratch.Count == 0)
        {
            HideBatches();
            _hasCached = false;
            ClearScratch();
            return;
        }

        var changed = !_hasCached
            || size != _renderedSize
            || !Mathf.IsEqualApprox(pitchDegrees, _renderedPitch)
            || _scratch.Count != _previous.Count;
        if (!changed)
        {
            foreach (var (key, transforms) in _scratch)
            {
                if (!_previous.TryGetValue(key, out var previous)
                    || !SameTransforms(previous, transforms))
                {
                    changed = true;
                    break;
                }
            }
        }

        if (!changed)
        {
            ClearScratch();
            map.DrawTexture(_viewport!.GetTexture(), Vector2.Zero);
            return;
        }

        EnsureViewport();
        (_previous, _scratch) = (_scratch, _previous);
        ClearScratch();
        UploadBatches(_previous, unit);

        _viewport!.Size = size;
        _camera.Size = size.Y;
        _camera.RotationDegrees = new Vector3(-pitchDegrees, 0f, 0f);
        _camera.Position = _camera.Basis.Z * CameraDistance;
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;

        _renderedSize = size;
        _renderedPitch = pitchDegrees;
        _hasCached = true;
        map.DrawTexture(_viewport.GetTexture(), Vector2.Zero);
    }

    private void DrawBridge(BuildingInstance building, Vector3 start, Vector3 end, float pitch)
    {
        // The GLBs meet at Deck_N/S, 16 m from each pivot. Fit two facing ramps and
        // one central span exactly between the two projected bank anchors.
        var delta = end - start;
        var length = delta.Length();
        var pixels = new Vector2(delta.X, delta.Z * Mathf.Sin(pitch)).Length();
        if (pixels < 10) return;
        var ramp = _catalog.Resolve(building.DefId + "_end");
        var middle = _catalog.Resolve(building.DefId + "_mid");
        if (ramp == null || middle == null) return;
        var stage = ConstructionStage.For(building.Status, building.Progress);
        var tier = Math.Min(ModelLodPolicy.Lod3, ModelLodPolicy.RawTier(pixels / 3));
        var ends = _catalog.Variant(ramp, stage, ramp.ResolveTier(tier));
        var deck = _catalog.Variant(middle, stage, middle.ResolveTier(tier));
        var yaw = Mathf.Atan2(-delta.X, -delta.Z);
        AddInstance(ends, MakeTransform(start + delta / 6, yaw, length / 96));
        AddInstance(deck, MakeTransform(start + delta / 2, yaw, length / 96));
        AddInstance(ends, MakeTransform(end - delta / 6, yaw + Mathf.Pi, length / 96));
        _drawn.Add(building.Id);
        _shown.Add((ulong)building.ParentHex);
    }

    private void AlignConnections(CampaignState campaign, float baseYaw)
    {
        foreach (var connection in campaign.Connections)
        {
            if (!_siteIndex.TryGetValue(connection.A, out var fromIndex)
                || !_siteIndex.TryGetValue(connection.B, out var toIndex))
                continue;

            var from = _sites[fromIndex];
            var to = _sites[toIndex];
            if (!from.Model.TryPort(connection.Start.Index, out _)
                || !to.Model.TryPort(connection.End.Index, out _))
                continue;

            // All sockets of one module share its north-relative yaw, so repeated links agree.
            from.Yaw = baseYaw + (float)connection.Start.Yaw;
            to.Yaw = baseYaw + (float)connection.End.Yaw;
            _sites[fromIndex] = from;
            _sites[toIndex] = to;
            _links.Add(new LinkDraw(fromIndex, toIndex, connection.Start.Index, connection.End.Index));
        }
    }

    private void EnsureViewport()
    {
        if (_viewport is not null)
            return;

        _viewport = new SubViewport
        {
            OwnWorld3D = true,
            TransparentBg = true,
            HandleInputLocally = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            Msaa3D = Viewport.Msaa.Disabled,
            ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled,
        };
        map.AddChild(_viewport);
        _camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Near = 1f,
            Far = CameraFar,
            Environment = new Godot.Environment
            {
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(.8f, .9f, 1f),
                AmbientLightEnergy = .55f,
            },
        };
        _viewport.AddChild(_camera);
        _viewport.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-55f, -35f, 0f),
            LightEnergy = .95f,
        });
    }

    private void AddInstance(ColonyModelTier key, Transform3D transform)
    {
        if (!_scratch.TryGetValue(key, out var transforms))
        {
            transforms = _listPool.Count > 0 ? _listPool.Pop() : [];
            _scratch[key] = transforms;
        }

        transforms.Add(transform);
    }

    private Batch CreateBatch(ColonyModelTier key)
    {
        var instances = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            Mesh = key.Mesh,
        };
        var node = new MultiMeshInstance3D
        {
            Multimesh = instances,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        _viewport!.AddChild(node);
        var batch = new Batch { Instances = instances, Node = node };
        _batches[key] = batch;
        return batch;
    }

    private void UploadBatches(Dictionary<ColonyModelTier, List<Transform3D>> plan, float unit)
    {
        foreach (var (key, transforms) in plan)
        {
            if (transforms.Count == 0)
                continue;

            if (!_batches.TryGetValue(key, out var batch))
                batch = CreateBatch(key);

            var instances = batch.Instances;
            if (instances.InstanceCount != transforms.Count)
                instances.InstanceCount = transforms.Count;

            var bounds = key.Bounds;
            var center = bounds.GetCenter();
            var half = bounds.Size * 0.5f;
            var epsilon = Mathf.Max(unit * 0.01f, 0.0001f);
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (var i = 0; i < transforms.Count; i++)
            {
                var transform = transforms[i];
                instances.SetInstanceTransform(i, transform);

                // Transform the local box into the world; connector bases may be sheared.
                var basis = transform.Basis;
                var worldCenter = transform * center;
                var halfExtent = new Vector3(
                    Mathf.Abs(basis.X.X) * half.X + Mathf.Abs(basis.Y.X) * half.Y + Mathf.Abs(basis.Z.X) * half.Z,
                    Mathf.Abs(basis.X.Y) * half.X + Mathf.Abs(basis.Y.Y) * half.Y + Mathf.Abs(basis.Z.Y) * half.Z,
                    Mathf.Abs(basis.X.Z) * half.X + Mathf.Abs(basis.Y.Z) * half.Y + Mathf.Abs(basis.Z.Z) * half.Z);
                min = min.Min(worldCenter - halfExtent - Vector3.One * epsilon);
                max = max.Max(worldCenter + halfExtent + Vector3.One * epsilon);
            }

            instances.CustomAabb = new Aabb(min, max - min);
            batch.Node.Visible = true;
        }

        foreach (var (key, batch) in _batches)
        {
            if (!plan.ContainsKey(key) && batch.Node.Visible)
                batch.Node.Visible = false;
        }
    }

    private void HideBatches()
    {
        foreach (var batch in _batches.Values)
            if (batch.Node.Visible)
                batch.Node.Visible = false;
    }

    private void ClearScratch()
    {
        foreach (var transforms in _scratch.Values)
        {
            transforms.Clear();
            _listPool.Push(transforms);
        }

        _scratch.Clear();
    }

    private static Transform3D MakeTransform(Vector3 origin, float yaw, float unit)
        => new(new Basis(Vector3.Up, yaw).Scaled(Vector3.One * unit), origin);

    private static float BoundsRadius(Aabb bounds, float unit)
    {
        var max = new Vector3(
            Mathf.Max(Mathf.Abs(bounds.Position.X), Mathf.Abs(bounds.End.X)),
            Mathf.Max(Mathf.Abs(bounds.Position.Y), Mathf.Abs(bounds.End.Y)),
            Mathf.Max(Mathf.Abs(bounds.Position.Z), Mathf.Abs(bounds.End.Z)));
        return max.Length() * unit;
    }

    private static bool SameTransforms(List<Transform3D> a, List<Transform3D> b)
    {
        if (a.Count != b.Count)
            return false;

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i].Origin != b[i].Origin || a[i].Basis != b[i].Basis)
                return false;
        }

        return true;
    }

    public static BuildingInstance Representative(IEnumerable<BuildingInstance> group)
        => group.FirstOrDefault(b => b.LocalCenter == LocalGrid.Center && b.Span == null) ?? group.First();
}

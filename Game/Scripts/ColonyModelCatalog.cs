using System;
using System.Collections.Generic;
using System.IO;
using Godot;

/// <summary>One merged, material-preserving mesh for a model LOD tier.</summary>
internal sealed class ColonyModelTier
{
    public required Mesh Mesh { get; init; }
    public required Aabb Bounds { get; init; }
}

/// <summary>A building model with its available tiers and cached connector markers.</summary>
internal sealed class ColonyModel
{
    public const int TierCount = 4;
    public const int PortCount = 6;

    private readonly Vector3?[] _ports = new Vector3?[PortCount];

    public required string Id { get; init; }
    public ColonyModelTier?[] Tiers { get; } = new ColonyModelTier?[TierCount];
    public Aabb Bounds { get; set; }

    public void SetPort(int index, Vector3 position)
    {
        if ((uint)index < PortCount && _ports[index] is null)
            _ports[index] = position;
    }

    public bool TryPort(int index, out Vector3 position)
    {
        if ((uint)index < PortCount && _ports[index] is { } found)
        {
            position = found;
            return true;
        }

        position = default;
        return false;
    }

    /// <summary>Uses the requested tier or the nearest finer available tier.</summary>
    public int ResolveTier(int desired)
    {
        for (var tier = Math.Clamp(desired, 0, TierCount - 1); tier >= 0; tier--)
            if (Tiers[tier] is not null)
                return tier;
        for (var tier = Math.Max(0, desired) + 1; tier < TierCount; tier++)
            if (Tiers[tier] is not null)
                return tier;
        return -1;
    }

    public int FinestTier
    {
        get
        {
            for (var tier = 0; tier < TierCount; tier++)
                if (Tiers[tier] is not null)
                    return tier;
            return -1;
        }
    }
}

/// <summary>
/// Process-wide cache of colony GLBs and their LOD tiers. Geometry is merged from
/// scene nodes once into an ArrayMesh, grouped by material, so every map view and
/// MultiMesh batch can share it without duplicating node trees or parsing files.
/// Models in <c>res://Models</c> win over the optional external colony kit.
/// </summary>
internal sealed class ColonyModelCatalog
{
    public const int SourceTier = 0;
    public const int Lod1Tier = 1;
    public const int Lod2Tier = 2;
    public const int Lod3Tier = 3;

    public static readonly string[] Ports = ["N", "NE", "SE", "S", "SW", "NW"];

    // Building IDs that historically map to a differently named kit model.
    private static readonly Dictionary<string, string[]> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["habitat_module_large"] = ["living-quarters"],
        [Sim.Buildings.BuildingCatalogue.Co2Collector] = ["air_reclaimer"],
    };

    private static readonly string ExternalKitRoot = ProjectSettings.GlobalizePath(
        "res://../Solar System Colonies/assets/colony");

    public static ColonyModelCatalog Shared { get; } = new();

    private readonly Dictionary<string, string> _externalFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _modelResources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _modelFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ColonyModel?> _byStem = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ColonyModel?> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(ColonyModel, int, int), ColonyModelTier> _stages = [];
    private bool _scanned;

    private sealed class SurfaceGroup
    {
        public required Material? Material { get; init; }
        public required SurfaceTool Tool { get; init; }
    }

    /// <summary>Resolves a building or connector id to its model, or null when no file exists.</summary>
    public ColonyModel? Resolve(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        if (_byId.TryGetValue(id, out var cached))
            return cached;

        ColonyModel? model = null;
        try
        {
            EnsureScanned();
            string? stem = null;
            foreach (var candidate in CandidateStems(id))
            {
                if (HasAnyTier(candidate))
                {
                    stem = candidate;
                    break;
                }
            }

            if (stem is not null && !_byStem.TryGetValue(stem, out model))
            {
                model = Load(stem);
                _byStem[stem] = model;
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"Model '{id}' could not be loaded: {ex.Message}");
            model = null;
        }

        _byId[id] = model;
        return model;
    }

    private static IEnumerable<string> CandidateStems(string id)
    {
        yield return id;
        if (Sim.Campaign.Recipe.IsPlant(id))
        {
            var visual = Sim.Buildings.MoonBuildings.All.Single(b => b.Id == id).VisualKey;
            if (visual != id) yield return visual;
        }
        if (!Aliases.TryGetValue(id, out var aliases))
            yield break;
        foreach (var alias in aliases)
            if (!string.Equals(alias, id, StringComparison.OrdinalIgnoreCase))
                yield return alias;
    }

    private bool HasAnyTier(string stem)
    {
        if (BuildingAssets.Contains(stem)) return true;
        for (int tier = 0; tier < ColonyModel.TierCount; tier++)
        {
            if (FindTierSource(BuildingAssets.Variant(stem, BuildingAssets.Ready, tier), out _, out _))
                return true;
        }

        return false;
    }

    private bool FindTierSource(string name, out string? resourcePath, out string? diskPath)
    {
        resourcePath = null;
        diskPath = null;
        var candidate = $"res://Models/{name}.glb";

        // Imported resources in res://Models are the supported location. Try
        // the requested casing directly, then the directory listing so models
        // such as Models/City.glb also resolve on case-sensitive filesystems.
        if (ResourceLoader.Exists(candidate))
            resourcePath = candidate;
        else if (_modelResources.TryGetValue(name, out var mapped)
                 && ResourceLoader.Exists(mapped))
            resourcePath = mapped;

        // A raw model copied into Models still works before the editor imports it
        // and doubles as a fallback when an import cache is missing.
        var rawModels = ProjectSettings.GlobalizePath(candidate);
        if (File.Exists(rawModels))
            diskPath = rawModels;
        else if (_modelFiles.TryGetValue(name, out var mappedDisk) && File.Exists(mappedDisk))
            diskPath = mappedDisk;

        // Temporary fallback for the experimental external colony kit.
        if (resourcePath is null && diskPath is null
            && _externalFiles.TryGetValue(name, out var external))
            diskPath = external;

        return resourcePath is not null || diskPath is not null;
    }

    private void EnsureScanned()
    {
        if (_scanned)
            return;

        _scanned = true;
        ScanModelsDirectory();
        if (!Directory.Exists(ExternalKitRoot))
            return;

        try
        {
            foreach (var path in Directory.EnumerateFiles(ExternalKitRoot, "*.glb", SearchOption.AllDirectories)
                         .Order(StringComparer.Ordinal))
            {
                var stem = Path.GetFileNameWithoutExtension(path);
                if (!_externalFiles.ContainsKey(stem))
                    _externalFiles[stem] = path;
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"Optional colony kit skipped: {ex.Message}");
        }
    }

    private void ScanModelsDirectory()
    {
        if (!DirAccess.DirExistsAbsolute("res://Models"))
            return;

        try
        {
            foreach (var file in DirAccess.GetFilesAt("res://Models"))
            {
                if (!file.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
                    continue;

                var stem = Path.GetFileNameWithoutExtension(file);
                var resourcePath = $"res://Models/{file}";
                if (ResourceLoader.Exists(resourcePath))
                    _modelResources.TryAdd(stem, resourcePath);

                var diskPath = ProjectSettings.GlobalizePath(resourcePath);
                if (File.Exists(diskPath))
                    _modelFiles.TryAdd(stem, diskPath);
            }
        }
        catch (Exception ex)
        {
            GD.PushWarning($"Model directory scan skipped: {ex.Message}");
        }
    }

    private ColonyModel? Load(string stem)
    {
        var model = new ColonyModel { Id = stem };
        var hasBounds = false;
        for (var tier = 0; tier < ColonyModel.TierCount; tier++)
        {
            var data = LoadTier(model, BuildingAssets.Ready, tier);
            if (data is null)
                continue;

            model.Tiers[tier] = data;
            if (!hasBounds)
            {
                model.Bounds = data.Bounds;
                hasBounds = true;
            }
            else
            {
                model.Bounds = model.Bounds.Merge(data.Bounds);
            }
        }

        return model.FinestTier < 0 ? null : model;
    }

    /// <summary>Keep LOD selection and port alignment anchored to the finished model.</summary>
    public ColonyModelTier Variant(ColonyModel model, int stage, int tier)
    {
        var ready = model.Tiers[tier]!;
        if (stage == BuildingAssets.Ready) return ready;
        var key = (model, stage, tier);
        if (!_stages.TryGetValue(key, out var variant))
            _stages[key] = variant = LoadTier(model, stage, tier) ?? ready;
        return variant;
    }

    private ColonyModelTier? LoadTier(ColonyModel model, int stage, int tier)
    {
        var label = BuildingAssets.Variant(model.Id, stage, tier);
        FindTierSource(label, out var resourcePath, out var diskPath);
        if (resourcePath is not null)
        {
            Node3D? resourceRoot = null;
            try
            {
                var instance = GD.Load<PackedScene>(resourcePath)?.Instantiate();
                if (instance is Node3D node)
                    resourceRoot = node;
                else
                    instance?.Free();
            }
            catch (Exception ex)
            {
                GD.PushWarning($"Model '{label}' failed to load from '{resourcePath}': {ex.Message}");
            }

            if (resourceRoot is not null)
            {
                var extracted = TryExtract(resourceRoot, model, label);
                if (extracted is not null)
                    return extracted;
            }
        }

        // The raw GLB doubles as a fallback when an imported resource is stale or broken.
        Node3D? root = null;
        try
        {
            var bytes = diskPath is null ? BuildingAssets.Read(model.Id, stage, tier) : null;
            if (diskPath is null && bytes is null) return null;
            using var document = new GltfDocument();
            using var state = new GltfState();
            var error = bytes != null ? document.AppendFromBuffer(bytes, "", state)
                : document.AppendFromFile(diskPath!, state);
            if (error != Error.Ok)
            {
                GD.PushWarning($"Model '{label}' failed to load ({error}).");
                return null;
            }

            var generated = document.GenerateScene(state);
            if (generated is Node3D node)
                root = node;
            else
                generated?.Free();
        }
        catch (Exception ex)
        {
            GD.PushWarning($"Model '{label}' failed to load: {ex.Message}");
            return null;
        }

        return root is null ? null : TryExtract(root, model, label);
    }

    private static ColonyModelTier? TryExtract(Node3D root, ColonyModel model, string label)
    {
        try
        {
            return Extract(root, model);
        }
        catch (Exception ex)
        {
            GD.PushWarning($"Model '{label}' failed to extract: {ex.Message}");
            return null;
        }
        finally
        {
            root.Free();
        }
    }

    private static ColonyModelTier? Extract(Node3D root, ColonyModel model)
    {
        var groups = new List<SurfaceGroup>();
        var ports = new Vector3?[ColonyModel.PortCount];

        void AppendSurface(MeshInstance3D instance, Mesh mesh, int surface, Transform3D transform)
        {
            var material = instance.GetActiveMaterial(surface) ?? mesh.SurfaceGetMaterial(surface);
            SurfaceGroup? group = null;
            for (var i = 0; i < groups.Count; i++)
            {
                if (ReferenceEquals(groups[i].Material, material))
                {
                    group = groups[i];
                    break;
                }
            }

            if (group is null)
            {
                var tool = new SurfaceTool();
                tool.SetMaterial(material);
                group = new SurfaceGroup { Material = material, Tool = tool };
                groups.Add(group);
            }

            group.Tool.AppendFrom(mesh, surface, transform);
        }

        void Visit(Node3D node, Transform3D transform)
        {
            var name = node.Name.ToString();
            if (name.StartsWith("Marker_", StringComparison.Ordinal))
            {
                var port = Array.IndexOf(Ports, name["Marker_".Length..]);
                if (port >= 0 && ports[port] is null)
                    ports[port] = transform.Origin;
            }

            if (node is MeshInstance3D { Mesh: { } mesh } instance)
            {
                var surfaces = mesh.GetSurfaceCount();
                for (var surface = 0; surface < surfaces; surface++)
                    AppendSurface(instance, mesh, surface, transform);
            }

            foreach (var child in node.GetChildren())
                if (child is Node3D child3D)
                    Visit(child3D, transform * child3D.Transform);
        }

        Visit(root, root.Transform);
        if (groups.Count == 0)
        {
            foreach (var group in groups)
                group.Tool.Dispose();
            return null;
        }

        var merged = new ArrayMesh();
        foreach (var group in groups)
        {
            group.Tool.Commit(merged);
            group.Tool.Dispose();
        }

        for (var port = 0; port < ports.Length; port++)
            if (ports[port] is { } position)
                model.SetPort(port, position);

        return new ColonyModelTier
        {
            Mesh = merged,
            Bounds = merged.GetAabb(),
        };
    }
}

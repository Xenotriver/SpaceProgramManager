using System;
using System.Collections.Generic;
using Godot;

/// <summary>Projected screen-space bounds of a model anchored at its map centre.</summary>
internal readonly record struct ModelScreenBounds(float MinX, float MaxX, float MinY, float MaxY)
{
    public float Width => MaxX - MinX;
    public float Height => MaxY - MinY;

    /// <summary>Largest projected dimension, used for screen-space LOD selection.</summary>
    public float Extent => Mathf.Max(Width, Height);

    public Rect2 ToScreenRect(Vector2 anchor)
        => new(anchor.X + MinX, anchor.Y + MinY, Width, Height);
}

/// <summary>Maps an orthographic model AABB to pixels for the active map camera.</summary>
internal static class ModelProjection
{
    public static ModelScreenBounds Project(Aabb bounds, float unit, float pitch, float yaw)
    {
        var model = new Basis(Vector3.Up, yaw);
        var camera = Basis.FromEuler(new Vector3(-pitch, 0f, 0f));
        var minX = float.MaxValue;
        var maxX = float.MinValue;
        var minY = float.MaxValue;
        var maxY = float.MinValue;
        var min = bounds.Position;
        var max = bounds.End;

        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3(
                (i & 1) == 0 ? min.X : max.X,
                (i & 2) == 0 ? min.Y : max.Y,
                (i & 4) == 0 ? min.Z : max.Z);
            var world = model * (corner * unit);
            var x = world.Dot(camera.X);
            var y = -world.Dot(camera.Y);
            minX = Mathf.Min(minX, x);
            maxX = Mathf.Max(maxX, x);
            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
        }

        return new ModelScreenBounds(minX, maxX, minY, maxY);
    }
}

/// <summary>
/// Chooses LOD0–LOD3 or the 2D marker fallback from projected model size.
/// Thresholds have an asymmetric downgrade band so zooming does not flicker.
/// </summary>
internal sealed class ModelLodPolicy
{
    public const int Source = 0;
    public const int Lod1 = 1;
    public const int Lod2 = 2;
    public const int Lod3 = 3;
    public const int Pin = 4;

    private const float Hysteresis = 0.8f;

    // Minimum projected pixels for LOD0, LOD1, LOD2 and LOD3 respectively.
    private static readonly float[] Thresholds = [160f, 64f, 24f, 10f];

    private readonly Dictionary<string, int> _current = new(StringComparer.Ordinal);

    /// <summary>Selects a tier for a model type, retaining hysteresis between draws.</summary>
    public int Select(string key, float projectedPixels)
    {
        var raw = RawTier(projectedPixels);
        if (!_current.TryGetValue(key, out var current))
        {
            _current[key] = raw;
            return raw;
        }

        while (current > Source && projectedPixels >= Thresholds[current - 1])
            current--;
        while (current < Pin && projectedPixels < Thresholds[current] * Hysteresis)
            current++;

        _current[key] = current;
        return current;
    }

    public void Reset() => _current.Clear();

    private static int RawTier(float projectedPixels)
    {
        for (var tier = 0; tier < Thresholds.Length; tier++)
            if (projectedPixels >= Thresholds[tier])
                return tier;
        return Pin;
    }
}

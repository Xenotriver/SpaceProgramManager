using System;
using Sim.Biomes;
using Sim.World;

/// <summary>
/// Presentation-only elevation scaling shared by the terrain views.
///
/// The dioramas normalise each view's observed elevation span to a fixed share
/// of the screen. That is correct for bodies with large local relief, but it can
/// turn a nearly flat synthetic region into a field of spikes: a 100 m jitter
/// would still become 18% of the view width. A body-aware span floor keeps flat
/// terrain flat without changing the real Moon/Mars behaviour.
/// </summary>
public static class ReliefMath
{
    /// <summary>Visual datum for one window. Inland water has no reliable surface
    /// elevation in the bake, so it follows the lowest visible land or sea level.</summary>
    public struct SurfaceRange
    {
        private bool _hasLand;
        private bool _hasOcean;
        private short _low;
        private short _high;

        public readonly short Min => _hasOcean ? (short)0 : _low;
        public readonly short Max => _hasOcean && _high < 0 ? (short)0 : _high;

        public void Include(short elevation, WaterKind water)
        {
            if (water == WaterKind.Ocean)
                _hasOcean = true;
            if (water != WaterKind.None)
                return;

            if (!_hasLand || elevation < _low) _low = elevation;
            if (!_hasLand || elevation > _high) _high = elevation;
            _hasLand = true;
        }

        public readonly float HeightAboveBase(float elevation, bool water) =>
            water ? 0f : Math.Max(0f, elevation - Min);
    }

    /// <summary>Every face incident to a wet vertex shares the flat water edge.</summary>
    public struct Corner
    {
        private double _sum;
        private int _count;
        private bool _wet;

        public void Include(float height, bool water)
        {
            _wet |= water;
            _sum += height;
            _count++;
        }

        public readonly float Height => _wet || _count == 0 ? 0f : (float)(_sum / _count);
    }

    /// <summary>Minimum span used for Earth's broad, gently rolling surface.</summary>
    private const double EarthMinSpanM = 2500.0;

    /// <summary>Effective elevation span for palette and geometry scaling.</summary>
    public static double EffectiveSpan(double observedSpan, string? bodyKey)
    {
        var floor = string.Equals(bodyKey, KnownBodies.Earth, StringComparison.OrdinalIgnoreCase)
            ? EarthMinSpanM
            : 1.0;
        return Math.Max(floor, Math.Max(1.0, observedSpan));
    }
}

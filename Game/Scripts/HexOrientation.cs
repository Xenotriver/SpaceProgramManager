using System;

/// <summary>Fits a flat-topped model to cell edges in the east/north map plane.</summary>
internal struct HexOrientation
{
    private const double Step = Math.PI / 3;
    private double _x, _y, _length;

    public void AddEdge(double east, double north)
    {
        // All six edge directions coincide at six times their angle. Weight by
        // length so an extra H3 face-boundary vertex doesn't count as a full edge.
        var length = Math.Sqrt(east * east + north * north);
        var (sin, cos) = Math.SinCos(6 * Math.Atan2(north, east));
        _x += length * cos;
        _y += length * sin;
        _length += length;
    }

    // A regular pentagon has no preferred sixfold orientation.
    public readonly float Yaw => _x * _x + _y * _y < .0001 * _length * _length
        ? 0f : (float)(Math.Atan2(_y, _x) / 6);

    public static float FaceSocket(float yaw, int port, float dx, float dz)
    {
        // Pick the equivalent 60-degree rotation that aims this port at its
        // neighbour. World -Z is north and socket indices increase clockwise.
        var target = Math.Atan2(-dx, -dz) + port * Step;
        var turns = Math.Round((target - yaw) / Step);
        return yaw + (float)(turns * Step);
    }
}

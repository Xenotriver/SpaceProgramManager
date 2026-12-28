namespace Sim.Tests;

public class HexOrientationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(-17)]
    [InlineData(83)]
    public void FitsEdgesRegardlessOfWindingAndSplitVertices(double degrees)
    {
        var angle = degrees * Math.PI / 180;
        var fit = new HexOrientation();
        for (int i = 0; i < 6; i++)
        {
            var (y, x) = Math.SinCos(angle - i * Math.PI / 3);
            var parts = i == 2 ? 2 : 1;
            for (int part = 0; part < parts; part++)
                fit.AddEdge(x / parts, y / parts);
        }
        Assert.Equal(1, Math.Cos(6 * (fit.Yaw - angle)), 6);
    }

    [Fact]
    public void DistortedOppositeEdgesBalanceAndPentagonHasStableFallback()
    {
        var hex = new HexOrientation();
        var pentagon = new HexOrientation();
        for (int i = 0; i < 6; i++)
        {
            var (y, x) = Math.SinCos(.2 + i * Math.PI / 3 + (i % 2 == 0 ? .05 : -.05));
            hex.AddEdge(x, y);
            if (i < 5) pentagon.AddEdge(Math.Cos(i * Math.Tau / 5), Math.Sin(i * Math.Tau / 5));
        }
        Assert.Equal(.2, hex.Yaw, 6);
        Assert.Equal(0f, pentagon.Yaw);
    }

    [Fact]
    public void SocketFacingPreservesCellAlignmentInFlatAndAllIsoRotations()
    {
        for (int camera = -1; camera < 6; camera++)
        for (int port = 0; port < 6; port++)
        {
            var yaw = .37f + (camera < 0 ? 0 : MathF.PI / 4 + camera * MathF.PI / 3);
            var expected = yaw - MathF.PI / 3;
            var bearing = expected - port * MathF.PI / 3 + .04f;
            var result = HexOrientation.FaceSocket(yaw, port, -MathF.Sin(bearing), -MathF.Cos(bearing));
            Assert.Equal(1, Math.Cos(result - expected), 6);
        }
    }
}

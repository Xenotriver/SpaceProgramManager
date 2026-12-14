using Sim.World;

namespace Sim.Tests;

internal static class TestBakes
{
    // An explicit root must never silently pick up a different local bake.
    public static string? Find(string body = KnownBodies.Moon)
    {
        var root = Environment.GetEnvironmentVariable(BodyWorld.DataEnvironmentVariable);
        try
        {
            return BodyWorld.FindDataRoot(root, body);
        }
        catch (DirectoryNotFoundException) when (Environment.GetEnvironmentVariable("SPM_REQUIRE_DATA") != "1")
        {
            return null;
        }
    }
}

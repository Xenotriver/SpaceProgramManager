using Sim.World;

namespace Sim.Mission;

/// <summary>Ready targets for the first mission-control UI; exact-element editing follows.</summary>
public static class MissionProfiles
{
    public static OrbitTarget Target(string bodyKey, int profile, double launchLatitudeDeg)
    {
        if (!KnownBodies.IsReady(bodyKey) || profile is < 0 or > 2
            || !double.IsFinite(launchLatitudeDeg) || launchLatitudeDeg is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(profile));
        return profile switch
        {
            0 => new OrbitTarget(bodyKey, bodyKey == KnownBodies.Earth ? 200 : 100,
                bodyKey == KnownBodies.Earth ? 200 : 100,
                Math.Max(Math.Abs(launchLatitudeDeg), bodyKey == KnownBodies.Earth ? 28.5 : 0)),
            1 => new OrbitTarget(bodyKey, 500, 500, 90),
            _ when bodyKey is KnownBodies.Earth or KnownBodies.Mars => new OrbitTarget(
                bodyKey, OrbitGeometry.SynchronousAltitudeKm(bodyKey),
                OrbitGeometry.SynchronousAltitudeKm(bodyKey),
                Math.Abs(launchLatitudeDeg)),
            _ => new OrbitTarget(bodyKey, 1000, 1000, 90),
        };
    }
}

using System.Text;

namespace Sim.Mission;

public sealed record MoonState(Vector3d PositionKm, Vector3d VelocityKmPerSecond);

/// <summary>
/// Date-indexed geocentric Moon state sampled from JPL DE440. The embedded
/// daily series covers 1946-01-01 through 2200-12-31. Cubic Hermite
/// interpolation makes position and velocity continuous between samples.
/// </summary>
public sealed class MoonEphemeris
{
    private const string ResourceName = "Sim.Mission.EphemerisAssets.moon_de440_daily.bin";
    private readonly MoonState[] _samples;

    private MoonEphemeris(DateTimeOffset firstDayUtc, MoonState[] samples)
    {
        FirstDayUtc = firstDayUtc;
        _samples = samples;
        LastDayUtc = firstDayUtc.AddDays(samples.Length - 1);
    }

    public DateTimeOffset FirstDayUtc { get; }
    public DateTimeOffset LastDayUtc { get; }
    public static MoonEphemeris Default { get; } = LoadEmbedded();

    public MoonState At(DateTimeOffset utc)
    {
        if (utc.Offset != TimeSpan.Zero || utc < FirstDayUtc || utc >= LastDayUtc)
            throw new ArgumentOutOfRangeException(nameof(utc),
                "Moon ephemeris is available only within its UTC date range.");
        var days = (utc - FirstDayUtc).TotalDays;
        var index = (int)Math.Floor(days);
        if (index >= _samples.Length - 1)
            throw new ArgumentOutOfRangeException(nameof(utc));
        var t = days - index;
        var a = _samples[index];
        var b = _samples[index + 1];
        const double seconds = 86_400;
        var t2 = t * t;
        var t3 = t2 * t;
        var h00 = 2 * t3 - 3 * t2 + 1;
        var h10 = t3 - 2 * t2 + t;
        var h01 = -2 * t3 + 3 * t2;
        var h11 = t3 - t2;
        var position = a.PositionKm * h00 + a.VelocityKmPerSecond * (h10 * seconds)
            + b.PositionKm * h01 + b.VelocityKmPerSecond * (h11 * seconds);
        var dh00 = 6 * t2 - 6 * t;
        var dh10 = 3 * t2 - 4 * t + 1;
        var dh01 = -6 * t2 + 6 * t;
        var dh11 = 3 * t2 - 2 * t;
        var velocity = a.PositionKm * (dh00 / seconds) + a.VelocityKmPerSecond * dh10
            + b.PositionKm * (dh01 / seconds) + b.VelocityKmPerSecond * dh11;
        return new MoonState(position, velocity);
    }

    private static MoonEphemeris LoadEmbedded()
    {
        using var stream = typeof(MoonEphemeris).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("Embedded JPL DE440 Moon series is missing.");
        using var reader = new BinaryReader(stream, Encoding.ASCII);
        if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "SPMEPH1\0")
            throw new InvalidDataException("Invalid Moon ephemeris header.");
        var ordinal = reader.ReadInt32();
        var count = reader.ReadInt32();
        var stepSeconds = reader.ReadInt32();
        if (ordinal != new DateOnly(1946, 1, 1).DayNumber + 1
            || count != (new DateTime(2201, 1, 2) - new DateTime(1946, 1, 1)).Days
            || stepSeconds != 86_400 || stream.Length != 20L + count * 48L)
            throw new InvalidDataException("Moon ephemeris shape or date range changed.");
        var samples = new MoonState[count];
        for (var index = 0; index < count; index++)
        {
            var position = new Vector3d(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
            var velocity = new Vector3d(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble());
            if (!double.IsFinite(position.Length) || position.Length is < 300_000 or > 450_000
                || !double.IsFinite(velocity.Length) || velocity.Length is < 0.1 or > 2)
                throw new InvalidDataException("Invalid Moon ephemeris sample.");
            samples[index] = new MoonState(position, velocity);
        }
        return new MoonEphemeris(new DateTimeOffset(1946, 1, 1, 0, 0, 0, TimeSpan.Zero), samples);
    }
}

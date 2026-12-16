namespace Sim.Mission;

/// <summary>Strategic freight estimate. Mars transfers target opposition after a half ellipse.</summary>
public sealed record CargoWindow(DateTimeOffset Departure, DateTimeOffset Arrival, double DeltaV)
{
    private static readonly DateTimeOffset Epoch = new(1946, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Lazy<Vector3d[]> Positions = new(() =>
    {
        using var stream = typeof(CargoWindow).Assembly.GetManifestResourceStream(
            "Sim.Mission.EphemerisAssets.cargo_de440_daily.bin")!;
        var count = (new DateTime(2201, 1, 2) - Epoch.Date).Days * 2;
        if (stream.Length != count * 12) throw new InvalidDataException("Invalid freight ephemeris.");
        using var reader = new BinaryReader(stream);
        var samples = new Vector3d[count];
        for (int i = 0; i < count; i++)
            samples[i] = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        return samples;
    });

    private static Vector3d Position(string body, DateTimeOffset day)
    {
        var index = (day - Epoch).Days * 2;
        if (body == "mars") return Positions.Value[index + 1];
        var earth = Positions.Value[index];
        return body == "earth" ? earth : earth + MoonEphemeris.Default.At(day).PositionKm;
    }

    public static CargoWindow? Find(string from, string to, DateTimeOffset now)
    {
        if (from == to || now < Epoch || now.Offset != TimeSpan.Zero) return null;
        var dv = (from, to) switch
        {
            ("earth", "moon") => 15.2, ("moon", "earth") => 3.1,
            ("earth", "mars") => 14.5, ("mars", "earth") => 6.4,
            ("moon", "mars") => 5.2, ("mars", "moon") => 9.5, _ => 0
        };
        if (dv == 0) return null;
        var first = new DateTimeOffset(now.Date.AddDays(1), TimeSpan.Zero);
        if (from != "mars" && to != "mars")
        {
            if (first.AddDays(5) >= MoonEphemeris.Default.LastDayUtc) return null;
            var hours = 72 * Math.Pow(MoonEphemeris.Default.At(first).PositionKm.Length / 384400, 1.5);
            return new(first, first.AddHours(hours), dv);
        }
        for (int i = 0; i < 850; i++)
        {
            var departure = first.AddDays(i);
            var arrival = departure.AddDays(259);
            if (arrival >= MoonEphemeris.Default.LastDayUtc) return null;
            if (Vector3d.Dot(Position(from, departure).Normalized, Position(to, arrival).Normalized)
                <= -Math.Cos(4 * Math.PI / 180)) return new(departure, arrival, dv);
        }
        return null;
    }
}

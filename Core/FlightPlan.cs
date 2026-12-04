using System.Text.RegularExpressions;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using System.Buffers.Binary;

namespace SkyControl;

public sealed record RouteFix(string Ident, double Latitude, double Longitude);

public sealed class FlightPlan
{
    public string Departure { get; }
    public string Arrival { get; }
    public string Callsign { get; }
    public string Route { get; }
    public int? CruiseAltitudeFeet { get; }
    public string? DepartureRunway { get; }
    public string? ArrivalRunway { get; }
    public IReadOnlyList<RouteFix> Fixes { get; }

    public FlightPlan(string departure, string arrival, string callsign, string route,
        string? departureRunway = null, string? arrivalRunway = null, IReadOnlyList<RouteFix>? fixes = null, int? cruiseAltitudeFeet = null)
    {
        Departure = NormalizeAirport(departure);
        Arrival = NormalizeAirport(arrival);
        Callsign = callsign.Trim().ToUpperInvariant();
        if (!Regex.IsMatch(Callsign, "^[A-Z0-9-]{2,12}$"))
            throw new FormatException("Das Rufzeichen muss 2 bis 12 Buchstaben, Ziffern oder Bindestriche enthalten.");
        Route = route.Trim();
        CruiseAltitudeFeet = cruiseAltitudeFeet is >= 1000 and <= 60000 ? cruiseAltitudeFeet : null;
        Fixes = fixes?.ToArray() ?? [];
        DepartureRunway = NormalizeRunway(departureRunway) ?? RunwayInRoute(Route, Departure);
        ArrivalRunway = NormalizeRunway(arrivalRunway) ?? RunwayInRoute(Route, Arrival, useLast: true);
    }

    internal static string? RunwayInRoute(string route, string airport, bool useLast = false)
    {
        var options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (useLast) options |= RegexOptions.RightToLeft;
        var match = Regex.Match(route, $@"(?<!\S){Regex.Escape(airport)}/(?:RWY)?(\d{{1,2}}[LCR]?)(?!\S)", options);
        return match.Success ? NormalizeRunway(match.Groups[1].Value) : null;
    }

    private static string? NormalizeRunway(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var runway = value.Trim().ToUpperInvariant();
        runway = Regex.Replace(runway, @"^(?:RWY|RW)\s*", "");
        runway = Regex.Replace(runway, @"^(\d)([LCR]?)$", "0$1$2");
        if (!Regex.IsMatch(runway, @"\A(?:0[1-9]|[12][0-9]|3[0-6])[LCR]?\z"))
            throw new FormatException($"Ungültige Piste: {value}");
        return runway;
    }

    private static string NormalizeAirport(string value)
    {
        string airport = value.Trim().ToUpperInvariant();
        if (!Regex.IsMatch(airport, "^[A-Z][A-Z0-9]{3}$"))
            throw new FormatException("Bitte einen vierstelligen Flughafencode eingeben.");
        return airport;
    }
}

public static class SimBrief
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static async Task<FlightPlan> FetchAsync(string alias, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(alias))
            throw new ArgumentException("Bitte den Navigraph-Alias eingeben.");
        var endpoint = new Uri("https://www.simbrief.com/api/xml.fetcher.php?client=SkyControlAI&username=" +
            Uri.EscapeDataString(alias.Trim()));
        using var response = await Client.GetAsync(endpoint, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new InvalidDataException("Für diesen Alias wurde kein aktueller SimBrief-Flugplan gefunden.");
        response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return Parse(stream);
    }

    public static FlightPlan Parse(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 16 * 1024 * 1024
        });
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException("Leerer SimBrief-Flugplan.");
        string Field(string section, string name) => root.Element(section)?.Element(name)?.Value ?? "";
        var callsign = Field("atc", "callsign");
        if (string.IsNullOrWhiteSpace(callsign))
            callsign = Field("general", "icao_airline") + Field("general", "flight_number");
string departure = Field("origin", "icao_code").Trim().ToUpperInvariant();
        string arrival = Field("destination", "icao_code").Trim().ToUpperInvariant();
        string route = Field("general", "route");
        string ifps = Field("general", "route_ifps");
        string? PlannedRunway(string section, string airport, bool last)
        {
            string explicitRunway = Field(section, "plan_rwy");
            return !string.IsNullOrWhiteSpace(explicitRunway) ? explicitRunway
                : FlightPlan.RunwayInRoute(route, airport, last) ?? FlightPlan.RunwayInRoute(ifps, airport, last);
        }
        var fixes = new List<RouteFix>();
        foreach (var fix in root.Element("navlog")?.Elements("fix") ?? [])
        {
            string ident = fix.Element("ident")?.Value.Trim() ?? "";
            if (ident.Length == 0 ||
                !double.TryParse(fix.Element("pos_lat")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
                !double.TryParse(fix.Element("pos_long")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
                !double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180) continue;
            fixes.Add(new RouteFix(ident, lat, lon));
        }
        return new FlightPlan(departure, arrival, callsign, string.IsNullOrWhiteSpace(route) ? ifps : route,
            PlannedRunway("origin", departure, false), PlannedRunway("destination", arrival, true), fixes,
            int.TryParse(Field("general", "initial_altitude"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cruise) ? cruise : null);
    }
}

public sealed record AircraftMotion(bool OnGround, double GroundSpeedKt, double HeadingTrue, double WindFrom, double WindKt, double? PressureAltitudeFeet = null,
    double? VerticalSpeedFpm = null, double? HeightAboveGroundFeet = null, double? IndicatedAirspeedKt = null);

public sealed record AircraftPosition(double Latitude, double Longitude, double AltitudeFeet, AircraftMotion? Motion = null)
{
    public string RadioLevel => AltitudeFeet >= 18000
        ? $"flight level {Math.Round((Motion?.PressureAltitudeFeet ?? AltitudeFeet) / 100):000}"
        : $"altitude {Math.Round(AltitudeFeet / 100) * 100:0} feet";

    public const int PacketSize = 64;
    private const int MotionPacketSize = 104;
    public static AircraftPosition? FromSimConnect(ReadOnlySpan<byte> packet)
    {
        const int simObjectData = 8, request = 1, definition = 1;
        if (packet.Length < PacketSize || BinaryPrimitives.ReadUInt32LittleEndian(packet) < PacketSize ||
            BinaryPrimitives.ReadUInt32LittleEndian(packet) > packet.Length ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[8..]) != simObjectData ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[12..]) != request ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[20..]) != definition ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[24..]) != 0 ||
            BinaryPrimitives.ReadInt32LittleEndian(packet[36..]) is not (3 or 8 or 9 or 11 or 12))
            return null;
        double latitude = BinaryPrimitives.ReadDoubleLittleEndian(packet[40..]);
        double longitude = BinaryPrimitives.ReadDoubleLittleEndian(packet[48..]);
        double altitude = BinaryPrimitives.ReadDoubleLittleEndian(packet[56..]);
        AircraftMotion? motion = null;
        int count = BinaryPrimitives.ReadInt32LittleEndian(packet[36..]);
        if (count >= 8)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(packet) < MotionPacketSize) return null;
            double onGround = BinaryPrimitives.ReadDoubleLittleEndian(packet[64..]);
            double speed = BinaryPrimitives.ReadDoubleLittleEndian(packet[72..]);
            double heading = BinaryPrimitives.ReadDoubleLittleEndian(packet[80..]);
            double windFrom = BinaryPrimitives.ReadDoubleLittleEndian(packet[88..]);
            double windKt = BinaryPrimitives.ReadDoubleLittleEndian(packet[96..]);
            if (!double.IsFinite(onGround) || !double.IsFinite(speed) || !double.IsFinite(heading) ||
                !double.IsFinite(windFrom) || !double.IsFinite(windKt)) return null;
            double? pressureAltitude = null;
            if (count >= 9)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(packet) < 112) return null;
                double meters = BinaryPrimitives.ReadDoubleLittleEndian(packet[104..]);
                if (double.IsFinite(meters)) pressureAltitude = meters / 0.3048;
            }
            double? verticalSpeed = null, height = null, indicatedSpeed = null;
            if (count >= 11)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(packet) < 128) return null;
                double fps = BinaryPrimitives.ReadDoubleLittleEndian(packet[112..]);
                double agl = BinaryPrimitives.ReadDoubleLittleEndian(packet[120..]);
                if (double.IsFinite(fps) && Math.Abs(fps) < 1000) verticalSpeed = fps * 60;
                if (double.IsFinite(agl) && agl >= 0) height = agl;
                if (count == 12)
                {
                    if (BinaryPrimitives.ReadUInt32LittleEndian(packet) < 136) return null;
                    double ias = BinaryPrimitives.ReadDoubleLittleEndian(packet[128..]);
                    if (double.IsFinite(ias) && ias >= 0) indicatedSpeed = ias;
                }
            }
            motion = new AircraftMotion(onGround != 0, Math.Abs(speed), NormalizeHeading(heading),
                NormalizeHeading(windFrom), Math.Abs(windKt), pressureAltitude, verticalSpeed, height, indicatedSpeed);
        }
        return double.IsFinite(latitude) && double.IsFinite(longitude) && double.IsFinite(altitude) &&
            Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180
            ? new AircraftPosition(latitude, longitude, altitude, motion) : null;
    }
    private static double NormalizeHeading(double value) => (value % 360 + 360) % 360;
}
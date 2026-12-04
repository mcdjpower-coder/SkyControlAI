using System.Globalization;
using Microsoft.VisualBasic.FileIO;

namespace SkyControl;

public sealed record Airport(string Code, string Name, double Latitude, double Longitude, double ElevationFeet = 0, string Type = "");
public sealed record RunwayEnd(string Designator, double Latitude, double Longitude, double Heading, int LengthFeet);

public sealed class AirportDirectory
{
    private readonly Dictionary<string, Airport> airports = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<RunwayEnd>> runways = new(StringComparer.OrdinalIgnoreCase);

    public AirportDirectory(string directory)
    {
        using var airportFile = Parser(Path.Combine(directory, "airports.csv"));
        var airportColumns = Columns(airportFile);
        while (airportFile.ReadFields() is { } row)
        {
            if (Value(row, airportColumns, "type") == "closed") continue;
            var code = Value(row, airportColumns, "icao_code");
            if (code.Length != 4) code = Value(row, airportColumns, "ident");
            if (code.Length != 4 ||
                !Number(row, airportColumns, "latitude_deg", out double lat) ||
                !Number(row, airportColumns, "longitude_deg", out double lon)) continue;
            Number(row, airportColumns, "elevation_ft", out double elevation);
            airports[code] = new Airport(code, Value(row, airportColumns, "name"), lat, lon, elevation, Value(row, airportColumns, "type"));
        }

        using var runwayFile = Parser(Path.Combine(directory, "runways.csv"));
        var runwayColumns = Columns(runwayFile);
        while (runwayFile.ReadFields() is { } row)
        {
            if (Value(row, runwayColumns, "closed") == "1" ||
                !int.TryParse(Value(row, runwayColumns, "length_ft"), out int length) || length < 1000) continue;
            var code = Value(row, runwayColumns, "airport_ident");
            if (!airports.ContainsKey(code)) continue;
            AddEnd("le_");
            AddEnd("he_");

            void AddEnd(string prefix)
            {
                string id = Value(row, runwayColumns, prefix + "ident");
                if (!System.Text.RegularExpressions.Regex.IsMatch(id, @"^(?:0[1-9]|[12][0-9]|3[0-6])[LCR]?$") ||
                    !Number(row, runwayColumns, prefix + "latitude_deg", out double lat) ||
                    !Number(row, runwayColumns, prefix + "longitude_deg", out double lon) ||
                    !Number(row, runwayColumns, prefix + "heading_degT", out double heading)) return;
                if (!runways.TryGetValue(code, out var ends)) runways[code] = ends = [];
                ends.Add(new RunwayEnd(id, lat, lon, heading, length));
            }
        }
    }

    public IEnumerable<Airport> MapAirports => airports.Values;
    public Airport? Find(string code) => airports.GetValueOrDefault(code);
    public IReadOnlyList<RunwayEnd> Runways(string code) =>
        runways.TryGetValue(code, out var ends) ? ends : [];

    public RunwayEnd? ResolveMappedRunway(string airport, string designator)
    {
        var ends = Runways(airport);
        var exact = ends.FirstOrDefault(end => end.Designator == designator);
        if (exact is not null || designator.Length != 2) return exact;

        // A runway number without a side can only be drawn when the data has one matching end.
        var matches = ends.Where(end => end.Designator.StartsWith(designator, StringComparison.Ordinal)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public RunwayEnd? Recommend(string code, double windFrom, double windKt) => Runways(code)
        .OrderByDescending(end => windKt < 3 ? 0 : Math.Round(windKt * Math.Cos((windFrom - end.Heading) * Math.PI / 180), 1))
        .ThenByDescending(end => end.LengthFeet)
        .ThenBy(end => end.Designator, StringComparer.Ordinal).FirstOrDefault();

    public static double DistanceNm(double latitude, double longitude, double destinationLatitude, double destinationLongitude)
    {
        const double toRadians = Math.PI / 180;
        double dLat = (destinationLatitude - latitude) * toRadians;
        double dLon = (destinationLongitude - longitude) * toRadians;
        double h = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(latitude * toRadians) *
            Math.Cos(destinationLatitude * toRadians) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 3440.065 * 2 * Math.Asin(Math.Sqrt(Math.Clamp(h, 0, 1)));
    }

    private static TextFieldParser Parser(string file)
    {
        var parser = new TextFieldParser(file) { HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(",");
        return parser;
    }

    private static Dictionary<string, int> Columns(TextFieldParser parser) =>
        (parser.ReadFields() ?? []).Select((name, index) => (name, index)).ToDictionary(x => x.name, x => x.index);

    private static string Value(string[] row, Dictionary<string, int> columns, string key) =>
        columns.TryGetValue(key, out int column) && column < row.Length ? row[column] : "";

    private static bool Number(string[] row, Dictionary<string, int> columns, string key, out double result) =>
        double.TryParse(Value(row, columns, key), NumberStyles.Float, CultureInfo.InvariantCulture, out result) && double.IsFinite(result);
}


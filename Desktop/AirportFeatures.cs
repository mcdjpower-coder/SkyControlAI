using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using SkyControl;

internal sealed record AirportFeature(string Kind, (double Latitude, double Longitude)[] Points, string? Label = null);

internal static class AirportFeatures
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(14) };
    private static readonly HashSet<string> DisplayTypes = ["taxiway", "taxilane", "apron", "terminal", "hangar", "parking_position"];

    static AirportFeatures() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("SkyControlAI/0.1 (airport map for MSFS)");

    public static Task<AirportFeature[]> LoadAsync(Airport airport, CancellationToken token) =>
        LoadAsync(airport.Latitude, airport.Longitude, token);

    public static async Task<AirportFeature[]> LoadAsync(double latitude, double longitude, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(14));
        token = deadline.Token;
        string bounds = FormattableString.Invariant($"{longitude - .016:F5},{latitude - .0125:F5},{longitude + .016:F5},{latitude + .0125:F5}");
        using var response = await Client.GetAsync($"https://api.openstreetmap.org/api/0.6/map?bbox={bounds}",
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            Async = true, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 32 * 1024 * 1024
        });
        var xml = await XDocument.LoadAsync(reader, LoadOptions.None, token).ConfigureAwait(false);
        var nodes = new Dictionary<long, (double, double)>();
        var features = new List<AirportFeature>();
        foreach (var node in xml.Root?.Elements("node") ?? [])
        {
            if ((long?)node.Attribute("id") is { } id &&
                double.TryParse((string?)node.Attribute("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                double.TryParse((string?)node.Attribute("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
            {
                nodes[id] = (lat, lon);
                if (Tag(node, "aeroway") == "parking_position") features.Add(new("parking_position", [(lat, lon)], Name(node)));
            }
        }

        foreach (var way in xml.Root?.Elements("way") ?? [])
        {
            var kind = Tag(way, "aeroway");
            if (kind is null || !DisplayTypes.Contains(kind)) continue;
            var points = new List<(double, double)>();
            foreach (var link in way.Elements("nd"))
                if ((long?)link.Attribute("ref") is { } id && nodes.TryGetValue(id, out var point))
                    points.Add(point);
            bool linear = kind is "taxiway" or "taxilane";
            if (linear && points.Count != way.Elements("nd").Count()) continue;
            if (kind == "parking_position" && points.Count > 0)
            {
                features.Add(new(kind, [points[0]], Name(way)));
            }
            else if (points.Count >= (linear ? 2 : 4) && (linear || points[0] == points[^1]))
                features.Add(new(kind, points.ToArray(), Name(way)));
        }
        return features.ToArray();

        static string? Tag(XElement element, string key) =>
            (string?)element.Elements("tag").FirstOrDefault(tag => (string?)tag.Attribute("k") == key)?.Attribute("v");
        static string? Name(XElement element) => Tag(element, "ref") ?? Tag(element, "name");
    }
}

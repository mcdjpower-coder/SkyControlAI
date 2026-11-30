using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using SkyControl;

internal sealed record AirportFeature(string Kind, (double Latitude, double Longitude)[] Points);

internal static class AirportFeatures
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(14) };
    private static readonly HashSet<string> DisplayTypes = ["taxiway", "apron", "terminal", "hangar"];

    static AirportFeatures() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("SkyControlAI/0.1 (airport map for MSFS)");

    public static async Task<AirportFeature[]> LoadAsync(Airport airport, CancellationToken token)
    {
        string bounds = FormattableString.Invariant($"{airport.Longitude - .016:F5},{airport.Latitude - .0125:F5},{airport.Longitude + .016:F5},{airport.Latitude + .0125:F5}");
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
        foreach (var node in xml.Root?.Elements("node") ?? [])
        {
            if ((long?)node.Attribute("id") is { } id &&
                double.TryParse((string?)node.Attribute("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                double.TryParse((string?)node.Attribute("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
                nodes[id] = (lat, lon);
        }

        var features = new List<AirportFeature>();
        foreach (var way in xml.Root?.Elements("way") ?? [])
        {
            var kind = (string?)way.Elements("tag").FirstOrDefault(tag => (string?)tag.Attribute("k") == "aeroway")?.Attribute("v");
            if (kind is null || !DisplayTypes.Contains(kind)) continue;
            var points = new List<(double, double)>();
            foreach (var link in way.Elements("nd"))
                if ((long?)link.Attribute("ref") is { } id && nodes.TryGetValue(id, out var point))
                    points.Add(point);
            if (points.Count >= (kind == "taxiway" ? 2 : 4) && (kind == "taxiway" || points[0] == points[^1]))
                features.Add(new(kind, points.ToArray()));
        }
        return features.ToArray();
    }
}

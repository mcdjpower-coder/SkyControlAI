using System.Text.Json;
using System.Text.RegularExpressions;

namespace SkyControl;

public sealed class WeatherClient
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(9) };
    private readonly Dictionary<(string Airport, string Product), (DateTimeOffset Fetched, string Weather)> cache = new();
    private readonly SemaphoreSlim requests = new(1, 1);

    public Task<string> GetMetarAsync(string airport, CancellationToken cancellation) =>
        GetAsync(airport, "metar", "rawOb", "Kein METAR verfügbar.", cancellation);

    public Task<string> GetTafAsync(string airport, CancellationToken cancellation) =>
        GetAsync(airport, "taf", "rawTAF", "Kein TAF verfügbar.", cancellation);

    private async Task<string> GetAsync(string airport, string product, string rawField, string unavailable, CancellationToken cancellation)
    {
        if (!Regex.IsMatch(airport, @"\A[A-Z][A-Z0-9]{3}\z")) throw new ArgumentException("Ungültiger ICAO-Code.");
        await requests.WaitAsync(cancellation);
        try
        {
            if (cache.TryGetValue((airport, product), out var previous) &&
                DateTimeOffset.UtcNow - previous.Fetched < TimeSpan.FromMinutes(5))
                return previous.Weather;
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://aviationweather.gov/api/data/{product}?ids={airport}&format=json");
            request.Headers.UserAgent.ParseAdd("SkyControlAI/0.1 (MSFS2024)");
            using var response = await Client.SendAsync(request, cancellation);
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
                return unavailable;
            response.EnsureSuccessStatusCode();
            using var stream = await response.Content.ReadAsStreamAsync(cancellation);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation);
            foreach (var station in document.RootElement.EnumerateArray())
            {
                if (!station.TryGetProperty("icaoId", out var id) || id.GetString() != airport ||
                    !station.TryGetProperty(rawField, out var raw) || string.IsNullOrWhiteSpace(raw.GetString()))
                    continue;
                string metar = raw.GetString()!;
                cache[(airport, product)] = (DateTimeOffset.UtcNow, metar);
                return metar;
            }
            return unavailable;
        }
        finally { requests.Release(); }
    }
}


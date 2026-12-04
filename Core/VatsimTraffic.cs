using System.Text.Json;

namespace SkyControl;

public sealed record NetworkPilot(string Callsign, double Latitude, double Longitude, int AltitudeFeet);

public static class VatsimTraffic
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };

    static VatsimTraffic() => Client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "SkyControlAI/0.1 (+https://github.com/mcdjpower-coder/SkyControlAI)");

    public static async Task<IReadOnlyList<NetworkPilot>> FetchAsync(CancellationToken token)
    {
        using var stream = await Client.GetStreamAsync("https://data.vatsim.net/v3/vatsim-data.json", token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("pilots", out var pilots) || pilots.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("VATSIM-Pilotendaten fehlen.");
        return ReadPilots(pilots);
    }

    public static IReadOnlyList<NetworkPilot> ReadPilots(JsonElement pilots)
    {
        var result = new List<NetworkPilot>();
        foreach (var pilot in pilots.EnumerateArray())
        {
            if (pilot.ValueKind != JsonValueKind.Object || !pilot.TryGetProperty("callsign", out var id) || id.ValueKind != JsonValueKind.String ||
                id.GetString() is not { Length: > 0 and <= 16 } callsign ||
                callsign.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-') ||
                !Number(pilot, "latitude", out double lat) || lat is < -90 or > 90 ||
                !Number(pilot, "longitude", out double lon) || lon is < -180 or > 180 ||
                !Number(pilot, "altitude", out double altitude) || altitude is < -2000 or > 100000) continue;
            result.Add(new(callsign, lat, lon, (int)Math.Round(altitude)));
        }
        return result;
    }

    private static bool Number(JsonElement item, string name, out double value)
    {
        value = 0;
        return item.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number &&
            property.TryGetDouble(out value) && double.IsFinite(value);
    }
}

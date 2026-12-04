using System.Globalization;
using System.Text.RegularExpressions;

namespace SkyControl;

public static class AtisReport
{
    private static readonly string[] Alphabet = ["Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf",
        "Hotel", "India", "Juliet", "Kilo", "Lima", "Mike", "November", "Oscar", "Papa", "Quebec", "Romeo",
        "Sierra", "Tango", "Uniform", "Victor", "Whiskey", "X-ray", "Yankee", "Zulu"];

    public static string? Compose(string airport, string metar)
    {
        string[] fields = metar.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int station = Array.IndexOf(fields, airport);
        if (station < 0 || station > 1 || fields.Length <= station + 1) return null;
        string time = fields[station + 1];
        if (!Regex.IsMatch(time, @"^(?:0[1-9]|[12][0-9]|3[01])(?:[01][0-9]|2[0-3])[0-5][0-9]Z$")) return null;
        var remarks = fields.Skip(station + 2).TakeWhile(field => field is not ("RMK" or "TEMPO" or "BECMG" or "NOSIG"));
        var report = new List<string> { $"{string.Join(" ", airport.ToCharArray())} simulated information {Alphabet[int.Parse(time[2..4], CultureInfo.InvariantCulture)]}",
            $"Observation at {time[2..4]} {time[4..6]} Zulu" };
        foreach (string field in remarks)
        {
            var wind = Regex.Match(field, @"^(?<dir>[0-9]{3}|VRB)(?<speed>[0-9]{2,3})(?:G(?<gust>[0-9]{2,3}))?(?<unit>KT|MPS)$");
            if (wind.Success)
            {
                string direction = wind.Groups["dir"].Value;
                string speed = wind.Groups["speed"].Value.TrimStart('0');
                string unit = wind.Groups["unit"].Value == "KT" ? "knots" : "meters per second";
                string gust = wind.Groups["gust"].Success ? $", gusting {wind.Groups["gust"].Value}" : "";
                report.Add(speed.Length == 0 ? "Wind calm" :
                    $"Wind {(direction == "VRB" ? "variable" : string.Join(" ", direction.ToCharArray()))} at {speed}{gust} {unit}");
            }
            else if (field == "CAVOK") report.Add("Ceiling and visibility okay");
            else if (Regex.IsMatch(field, @"^[0-9]{4}$"))
                report.Add(field == "9999" ? "Visibility 10 kilometers or more" : $"Visibility {int.Parse(field, CultureInfo.InvariantCulture)} meters");
            else if (Regex.IsMatch(field, @"^[MP]?[0-9]+(?:/[0-9]+)?SM$"))
                report.Add($"Visibility {field[..^2]} statute miles");
            else if (Regex.IsMatch(field, @"^Q[0-9]{4}$"))
                report.Add($"Q N H {string.Join(" ", field[1..].ToCharArray())}");
            else if (Regex.IsMatch(field, @"^A[0-9]{4}$"))
                report.Add($"Altimeter {field[1..3]} point {field[3..]}");
            else if (Regex.IsMatch(field, @"^(?:M?[0-9]{2})/(?:M?[0-9]{2})$"))
                report.Add($"Temperature {Degrees(field.Split('/')[0])}, dew point {Degrees(field.Split('/')[1])}");
            else if (Regex.IsMatch(field, @"^(?:FEW|SCT|BKN|OVC)[0-9]{3}(?:CB|TCU)?$"))
            {
                string coverage = field[..3] switch { "FEW" => "Few clouds", "SCT" => "Scattered clouds",
                    "BKN" => "Broken clouds", _ => "Overcast" };
                report.Add($"{coverage} at {int.Parse(field.AsSpan(3, 3), CultureInfo.InvariantCulture) * 100} feet");
            }
            else if (field == "BR") report.Add("Mist");
            else if (field == "FG") report.Add("Fog");
        }
        return string.Join(". ", report) + ".";

        static string Degrees(string value) => value.StartsWith('M')
            ? "minus " + int.Parse(value[1..], CultureInfo.InvariantCulture)
            : int.Parse(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
    }
}

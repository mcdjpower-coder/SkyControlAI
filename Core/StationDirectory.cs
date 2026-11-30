using Microsoft.VisualBasic.FileIO;

namespace SkyControl;

public sealed record StationChannel(string Airport, string Type, string Name, uint Hertz)
{
    public override string ToString() => $"{Airport} · {Type} · {AircraftRadios.Display(Hertz)} · {Name}";
}

public sealed class StationDirectory
{
    private readonly ILookup<string, StationChannel> stations;
    public StationDirectory(string csv)
    {
        var entries = new List<StationChannel>();
        if (File.Exists(csv))
        {
            using var parser = new TextFieldParser(csv);
            parser.SetDelimiters(",");
            var header = parser.ReadFields() ?? [];
            int airport = Array.IndexOf(header, "airport_ident"), type = Array.IndexOf(header, "type"),
                name = Array.IndexOf(header, "description"), frequency = Array.IndexOf(header, "frequency_mhz");
            int last = Math.Max(Math.Max(airport, type), Math.Max(name, frequency));
            if (Math.Min(Math.Min(airport, type), Math.Min(name, frequency)) >= 0)
                while (parser.ReadFields() is { } row)
                    if (row.Length > last && AircraftRadios.TryParseChannel(row[frequency], out uint hz))
                        entries.Add(new StationChannel(row[airport], row[type], row[name], hz));
        }
        stations = entries.ToLookup(entry => entry.Airport, StringComparer.OrdinalIgnoreCase);
    }

    public IEnumerable<StationChannel> Find(string airport) => stations[airport];

    public uint? UniqueChannel(string airport, string type)
    {
        var channels = Find(airport).Where(station => station.Type == type)
            .Select(station => station.Hertz).Distinct().Take(2).ToArray();
        return channels.Length == 1 ? channels[0] : null;
    }
}

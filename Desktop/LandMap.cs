using System.Text.Json;

internal static class LandMap
{
    private static readonly Lazy<IReadOnlyList<(double Lat, double Lon)[]>> coastline = new(() => ReadPolygons("land"));
    private static readonly Lazy<IReadOnlyList<(double Lat, double Lon)[]>> lakes = new(() => ReadPolygons("lakes"));
    private static readonly Lazy<IReadOnlyList<(string Name, double Lat, double Lon)>> cities = new(ReadCities);

    private static readonly Lazy<IReadOnlyList<(double Lat, double Lon)[]>> borders = new(ReadBorders);

    public static void Draw(Graphics graphics, Func<double, double, PointF> projection, double reference)
    {
        using var land = new SolidBrush(Color.FromArgb(29, 49, 55));
        using var coast = new Pen(Color.FromArgb(72, 115, 123));
        DrawPolygons(coastline.Value, land, coast);
        using var water = new SolidBrush(Color.FromArgb(12, 28, 43));
        DrawPolygons(lakes.Value, water, coast);

        void DrawPolygons(IReadOnlyList<(double Lat, double Lon)[]> polygons, Brush fill, Pen outline)
        {
        foreach (var ring in polygons)
        {
            double anchor = Wrap(ring[0].Lon - reference);
            foreach (int shift in new[] { -360, 0, 360 })
            {
                var points = ring.Select(point => projection(point.Lat, anchor + Wrap(point.Lon - ring[0].Lon) + shift)).ToArray();
                if (points.All(point => point.X < 0) || points.All(point => point.X > graphics.VisibleClipBounds.Right) ||
                    points.All(point => point.Y < 0) || points.All(point => point.Y > graphics.VisibleClipBounds.Bottom)) continue;
                graphics.FillPolygon(fill, points);
                graphics.DrawPolygon(outline, points);
            }
        }
        }
        using var boundary = new Pen(Color.FromArgb(32, 76, 110));
        foreach (var line in borders.Value)
        {
            double anchor = Wrap(line[0].Lon - reference);
            foreach (int shift in new[] { -360, 0, 360 })
            {
                var points = line.Select(point => projection(point.Lat, anchor + Wrap(point.Lon - line[0].Lon) + shift)).ToArray();
                if (points.All(point => point.X < 0) || points.All(point => point.X > graphics.VisibleClipBounds.Right) ||
                    points.All(point => point.Y < 0) || points.All(point => point.Y > graphics.VisibleClipBounds.Bottom)) continue;
                graphics.DrawLines(boundary, points);
            }
        }
    }

    private static IReadOnlyList<(double Lat, double Lon)[]> ReadBorders()
    {
        var lines = new List<(double Lat, double Lon)[]>();
        try
        {
            using var file = File.OpenRead(MapFile("admin_0_boundary_lines_land"));
            using var json = JsonDocument.Parse(file);
            foreach (var feature in json.RootElement.GetProperty("features").EnumerateArray())
            {
                var geometry = feature.GetProperty("geometry");
                var coordinates = geometry.GetProperty("coordinates");
                if (geometry.GetProperty("type").GetString() == "LineString") Add(coordinates);
                else if (geometry.GetProperty("type").GetString() == "MultiLineString")
                    foreach (var line in coordinates.EnumerateArray()) Add(line);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return lines;

        void Add(JsonElement line)
        {
            var points = line.EnumerateArray().Select(point => (Lat: point[1].GetDouble(), Lon: point[0].GetDouble())).ToArray();
            if (points.Length >= 2) lines.Add(points);
        }
    }

    public static double Wrap(double value) => (value % 360 + 540) % 360 - 180;

    private static string MapFile(string layer)
    {
        string data = Path.Combine(AppContext.BaseDirectory, "Data");
        string detailed = Path.Combine(data, $"ne_50m_{layer}.geojson");
        return File.Exists(detailed) ? detailed : Path.Combine(data, $"ne_110m_{layer}.geojson");
    }

    public static IEnumerable<(string Name, double Lat, double Lon)> Cities => cities.Value;

    private static IReadOnlyList<(string Name, double Lat, double Lon)> ReadCities()
    {
        var places = new List<(string, double, double)>();
        try
        {
            using var file = File.OpenRead(MapFile("populated_places_simple"));
            using var json = JsonDocument.Parse(file);
            foreach (var feature in json.RootElement.GetProperty("features").EnumerateArray())
            {
                var properties = feature.GetProperty("properties");
                if (!properties.TryGetProperty("name", out var name) || name.GetString() is not { Length: > 0 } city) continue;
                var coordinates = feature.GetProperty("geometry").GetProperty("coordinates");
                if (coordinates.GetArrayLength() == 2) places.Add((city, coordinates[1].GetDouble(), coordinates[0].GetDouble()));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return places;
    }

    private static IReadOnlyList<(double Lat, double Lon)[]> ReadPolygons(string layer)
    {
        var rings = new List<(double Lat, double Lon)[]>();
        try
        {
            using var file = File.OpenRead(MapFile(layer));
            using var json = JsonDocument.Parse(file);
            foreach (var feature in json.RootElement.GetProperty("features").EnumerateArray())
            {
                var geometry = feature.GetProperty("geometry");
                var coordinates = geometry.GetProperty("coordinates");
                if (geometry.GetProperty("type").GetString() == "Polygon") AddPolygon(coordinates);
                else if (geometry.GetProperty("type").GetString() == "MultiPolygon")
                    foreach (var polygon in coordinates.EnumerateArray()) AddPolygon(polygon);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return rings;

        void AddPolygon(JsonElement polygon)
        {
            if (polygon.GetArrayLength() == 0) return;
            var ring = polygon[0].EnumerateArray().Select(point => (Lat: point[1].GetDouble(), Lon: point[0].GetDouble())).ToArray();
            if (ring.Length > 2) rings.Add(ring);
        }
    }
}


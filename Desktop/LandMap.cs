using System.Text.Json;

internal static class LandMap
{
    private static readonly Lazy<IReadOnlyList<(double Lat, double Lon)[]>> coastline = new(Read);

    private static readonly Lazy<IReadOnlyList<(double Lat, double Lon)[]>> borders = new(ReadBorders);

    public static void Draw(Graphics graphics, Func<double, double, PointF> projection, double reference)
    {
        using var land = new SolidBrush(Color.FromArgb(8, 32, 56));
        using var coast = new Pen(Color.FromArgb(0, 168, 196));
        foreach (var ring in coastline.Value)
        {
            double anchor = Wrap(ring[0].Lon - reference);
            foreach (int shift in new[] { -360, 0, 360 })
            {
                var points = ring.Select(point => projection(point.Lat, anchor + Wrap(point.Lon - ring[0].Lon) + shift)).ToArray();
                if (points.All(point => point.X < 0) || points.All(point => point.X > graphics.VisibleClipBounds.Right) ||
                    points.All(point => point.Y < 0) || points.All(point => point.Y > graphics.VisibleClipBounds.Bottom)) continue;
                graphics.FillPolygon(land, points);
                graphics.DrawPolygon(coast, points);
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
            using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "ne_110m_admin_0_boundary_lines_land.geojson"));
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

    private static IReadOnlyList<(double Lat, double Lon)[]> Read()
    {
        var rings = new List<(double Lat, double Lon)[]>();
        try
        {
            using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "ne_110m_land.geojson"));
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


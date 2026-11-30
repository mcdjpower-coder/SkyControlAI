using System.Drawing.Drawing2D;
using SkyControl;

internal sealed class TerrainMap : Control
{
    private const int Zoom = 11, SamplesPerTile = 16, Grid = SamplesPerTile * 3 + 1, WorldTiles = 1 << Zoom;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly AirportDirectory? airports;
    private CancellationTokenSource? request;
    private Airport? airport;
    private float[,]? elevation;
    private int leftTile, topTile;
    private string status = "";
    private double angle = -0.25;
    private Point? drag;
    private AircraftPosition? own;

    public TerrainMap(AirportDirectory? airports)
    {
        this.airports = airports;
        DoubleBuffered = true;
        ResizeRedraw = true;
        AccessibleName = "3D-Geländekarte";
        BackColor = DeskTheme.Terminal;
    }

    public void UpdateAircraft(AircraftPosition? aircraft)
    {
        if (own == aircraft) return;
        own = aircraft;
        if (Visible) Invalidate();
    }

    public async Task ShowAirportAsync(Airport selected)
    {
        if (airport == selected && (elevation is not null || request is not null)) return;
        request?.Cancel();
        using var load = new CancellationTokenSource();
        request = load;
        airport = selected;
        elevation = null;
        status = "Geländehöhen werden geladen …";
        Invalidate();
        var center = Tile(selected.Latitude, selected.Longitude);
        int left = (int)Math.Floor(center.X) - 1;
        int top = Math.Clamp((int)Math.Floor(center.Y) - 1, 0, WorldTiles - 3);
        try
        {
            var tasks = from row in Enumerable.Range(0, 3) from column in Enumerable.Range(0, 3)
                select LoadTileAsync(left + column, top + row, load.Token);
            byte[][] images = await Task.WhenAll(tasks);
            if (IsDisposed || load.IsCancellationRequested) return;
            var heights = new float[Grid, Grid];
            for (int tile = 0; tile < images.Length; tile++)
            {
                using var stream = new MemoryStream(images[tile]);
                using var bitmap = new Bitmap(stream);
                if (bitmap.Width != 256 || bitmap.Height != 256) throw new InvalidDataException("Unerwartete Geländekachel.");
                for (int y = 0; y <= SamplesPerTile; y++)
                for (int x = 0; x <= SamplesPerTile; x++)
                {
                    if ((x == SamplesPerTile && tile % 3 < 2) || (y == SamplesPerTile && tile / 3 < 2)) continue;
                    var color = bitmap.GetPixel(Math.Min(255, x * 16), Math.Min(255, y * 16));
                    heights[tile % 3 * SamplesPerTile + x, tile / 3 * SamplesPerTile + y] =
                        color.R * 256 + color.G + color.B / 256f - 32768;
                }
            }
            (leftTile, topTile, elevation) = (left, top, heights);
            status = "";
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or ArgumentException or InvalidDataException)
        {
            if (!IsDisposed && !load.IsCancellationRequested) status = "Geländehöhen derzeit nicht verfügbar.";
        }
        finally
        {
            if (ReferenceEquals(request, load)) request = null;
            if (!IsDisposed && !load.IsCancellationRequested) Invalidate();
        }
    }

    private static Task<byte[]> LoadTileAsync(int x, int y, CancellationToken token)
    {
        int wrapped = (x + WorldTiles) % WorldTiles;
        return Client.GetByteArrayAsync($"https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{Zoom}/{wrapped}/{y}.png", token);
    }

    private static (double X, double Y) Tile(double latitude, double longitude)
    {
        double radians = Math.Clamp(latitude, -85.05, 85.05) * Math.PI / 180;
        return ((longitude + 180) / 360 * WorldTiles, (1 - Math.Asinh(Math.Tan(radians)) / Math.PI) / 2 * WorldTiles);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) { drag = e.Location; Capture = true; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (drag is not { } last) return;
        angle += (e.X - last.X) / 130d;
        drag = e.Location;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        drag = null;
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var text = new SolidBrush(DeskTheme.Text);
        using var muted = new SolidBrush(DeskTheme.Muted);
        using var font = new Font("Segoe UI", 10);
        if (elevation is not { } heights || airport is not { } selected)
        {
            g.DrawString(airport is null ? "Flughafen in der 2D-Karte auswählen oder Flugplan laden." : status, font, text, 22, 25);
            return;
        }
        double cosine = Math.Cos(angle), sine = Math.Sin(angle);
        double scale = Math.Max(1, Math.Min(Width * .83, Height * 1.20)) / (Grid - 1.0);
        double baseHeight = selected.ElevationFeet * 0.3048;
        double metersPerCell = 40075016.7 * Math.Cos(selected.Latitude * Math.PI / 180) / (WorldTiles * SamplesPerTile);
        double heightScale = 1.65 * scale / metersPerCell;
        PointF Project(double x, double y, double meters)
        {
            x -= (Grid - 1) / 2.0;
            y -= (Grid - 1) / 2.0;
            double rotatedX = x * cosine - y * sine;
            double depth = x * sine + y * cosine;
            return new PointF((float)(Width / 2d + rotatedX * scale),
                (float)(Height * .52 + depth * scale * .52 - (meters - baseHeight) * heightScale));
        }

        var points = new PointF[Grid, Grid];
        for (int y = 0; y < Grid; y++)
        for (int x = 0; x < Grid; x++) points[x, y] = Project(x, y, heights[x, y]);

        var cells = from y in Enumerable.Range(0, Grid - 1) from x in Enumerable.Range(0, Grid - 1)
            orderby x * sine + y * cosine select (X: x, Y: y);
        using var fill = new SolidBrush(Color.Black);
        var polygon = new PointF[4];
        foreach (var (x, y) in cells)
        {
            var h = heights[x, y];
            int shade = (int)Math.Clamp((heights[x + 1, y] - h) * .32 - (heights[x, y + 1] - h) * .18, -28, 35);
            int mountain = (int)Math.Clamp((h - 200) / 22, 0, 82);
            fill.Color = h < 0 ? Color.FromArgb(16, 48, 69) :
                Color.FromArgb(58 + mountain + shade, 94 + mountain / 2 + shade, 72 + mountain / 2 + shade);
            polygon[0] = points[x, y]; polygon[1] = points[x + 1, y];
            polygon[2] = points[x + 1, y + 1]; polygon[3] = points[x, y + 1];
            g.FillPolygon(fill, polygon);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var runway = new Pen(Color.FromArgb(243, 230, 200), 3);
        using var runwayEdge = new Pen(Color.FromArgb(44, 45, 48), 7);
        var ends = airports?.Runways(selected.Code) ?? [];
        foreach (var start in ends)
        {
            int reverse = (int.Parse(start.Designator[..2]) + 17) % 36 + 1;
            string opposite = reverse.ToString("00") + (start.Designator.EndsWith('L') ? "R" :
                start.Designator.EndsWith('R') ? "L" : start.Designator.EndsWith('C') ? "C" : "");
            if (string.CompareOrdinal(start.Designator, opposite) >= 0) continue;
            var end = ends.FirstOrDefault(candidate => candidate.Designator == opposite);
            if (end is null) continue;
            var a = Geographic(start.Latitude, start.Longitude, baseHeight + 3);
            var b = Geographic(end.Latitude, end.Longitude, baseHeight + 3);
            if (a is not { } from || b is not { } to) continue;
            g.DrawLine(runwayEdge, from, to);
            g.DrawLine(runway, from, to);
            g.DrawString(start.Designator, font, text, from.X + 3, from.Y - 16);
            g.DrawString(end.Designator, font, text, to.X + 3, to.Y - 16);
        }
        if (own is { } live && Geographic(live.Latitude, live.Longitude, live.AltitudeFeet * 0.3048) is { } position)
        {
            using var ownBrush = new SolidBrush(DeskTheme.Signal);
            g.FillEllipse(ownBrush, position.X - 4, position.Y - 4, 8, 8);
            g.DrawString($"{live.AltitudeFeet:0} ft", font, ownBrush, position.X + 7, position.Y - 7);
        }
        g.DrawString($"{selected.Code} · {selected.Name}", font, text, 18, 14);
        g.DrawString("3D-Gelände · Mapzen / AWS   |   Ziehen zum Drehen", font, muted, 18, Height - 27);

        PointF? Geographic(double lat, double lon, double meters)
        {
            var tile = Tile(lat, lon);
            double offset = tile.X - leftTile;
            if (offset > WorldTiles - 3) offset -= WorldTiles;
            if (offset < -WorldTiles + 3) offset += WorldTiles;
            double y = tile.Y - topTile;
            return offset is >= 0 and <= 3 && y is >= 0 and <= 3
                ? Project(offset * SamplesPerTile, y * SamplesPerTile, meters) : null;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) request?.Cancel();
        base.Dispose(disposing);
    }
}

using System.Drawing.Imaging;

internal sealed class StreetMapTiles(Control owner) : IDisposable
{
    private const double Limit = 85.05112878;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly SemaphoreSlim ConcurrentDownloads = new(4);
    private readonly CancellationTokenSource lifetime = new();
    private readonly Dictionary<(int Z, int X, int Y), Bitmap> images = new();
    private readonly HashSet<(int Z, int X, int Y)> pending = [];
    private readonly Dictionary<(int Z, int X, int Y), DateTimeOffset> retry = new();
    private readonly ImageAttributes palette = new();
    private bool disposed;

    static StreetMapTiles() => Client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "SkyControlAI/0.1 (+https://github.com/mcdjpower-coder/SkyControlAI)");

    public bool Draw(Graphics graphics, Rectangle viewport, Func<double, double, PointF> project,
        double west, double east, double south, double north, double pixelsPerLonDegree)
    {
        if (disposed || north < -Limit || south > Limit || west >= east) return false;
        int zoom = Math.Clamp((int)Math.Round(Math.Log2(pixelsPerLonDegree * 360 / 256)), 1, 19);
        var extent = Extent(zoom, west, east, south, north);
        while (zoom > 1 && (extent.Right - extent.Left + 1) * (extent.Bottom - extent.Top + 1) > 20)
            extent = Extent(--zoom, west, east, south, north);

        int count = 1 << zoom;
        bool drawn = false;
        foreach (var tile in from y in Enumerable.Range(extent.Top, extent.Bottom - extent.Top + 1)
                             from x in Enumerable.Range(extent.Left, extent.Right - extent.Left + 1)
                             orderby Math.Abs(x - (extent.Left + extent.Right) / 2d) + Math.Abs(y - (extent.Top + extent.Bottom) / 2d)
                             select (X: x, Y: y))
        {
            var key = (zoom, ((tile.X % count) + count) % count, tile.Y);
            if (GetTile(key) is not { } image) continue;

            PointF topLeft = project(Latitude(tile.Y, count), tile.X / (double)count * 360 - 180);
            PointF bottomRight = project(Latitude(tile.Y + 1, count), (tile.X + 1d) / count * 360 - 180);
            if (!viewport.IntersectsWith(Rectangle.FromLTRB((int)Math.Floor(topLeft.X), (int)Math.Floor(topLeft.Y),
                (int)Math.Ceiling(bottomRight.X), (int)Math.Ceiling(bottomRight.Y)))) continue;
            graphics.DrawImage(image,
                [topLeft, new PointF(bottomRight.X + .3f, topLeft.Y), new PointF(topLeft.X, bottomRight.Y + .3f)],
                new RectangleF(0, 0, image.Width, image.Height), GraphicsUnit.Pixel, palette);
            drawn = true;
        }
        return drawn;
    }

    private Bitmap? GetTile((int Z, int X, int Y) key)
    {
        if (disposed) return null;
        if (images.TryGetValue(key, out var image)) return image;
        if (pending.Count < 12 && (!retry.TryGetValue(key, out var after) || DateTimeOffset.UtcNow >= after) && pending.Add(key))
            _ = LoadAsync(key);
        return null;
    }

    public bool DrawTerrainTile(Graphics graphics, int zoom, int tileX, int tileY, Func<int, int, PointF> project)
    {
        int n = 1 << zoom;
        if (GetTile((zoom, ((tileX % n) + n) % n, tileY)) is not { } image) return false;
        const int parts = 4, pixels = 256 / parts;
        for (int y = 0; y < parts; y++)
        for (int x = 0; x < parts; x++)
        {
            PointF[] shape = [project(x, y), project(x + 1, y), project(x, y + 1)];
            graphics.DrawImage(image, shape, new RectangleF(x * pixels, y * pixels, pixels, pixels), GraphicsUnit.Pixel, palette);
        }
        return true;
    }

    private static (int Left, int Top, int Right, int Bottom) Extent(int zoom, double west, double east, double south, double north)
    {
        int n = 1 << zoom;
        int Y(double lat)
        {
            double radians = Math.Clamp(lat, -Limit, Limit) * Math.PI / 180;
            return Math.Clamp((int)Math.Floor((1 - Math.Asinh(Math.Tan(radians)) / Math.PI) / 2 * n), 0, n - 1);
        }
        west = Math.Max(west, east - 360);
        return ((int)Math.Floor((west + 180) / 360 * n), Y(north),
            (int)Math.Floor((east + 180) / 360 * n), Y(south));
    }

    private static double Latitude(int y, int n) => Math.Atan(Math.Sinh(Math.PI * (1 - 2d * y / n))) * 180 / Math.PI;

    private async Task LoadAsync((int Z, int X, int Y) key)
    {
        CancellationToken token = lifetime.Token;
        try
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "MapCache", "OpenStreetMap");
            string cache = Path.Combine(directory, $"{key.Z}-{key.X}-{key.Y}.png");
            byte[]? bytes = null;
            if (File.Exists(cache) && File.GetLastWriteTimeUtc(cache) > DateTime.UtcNow)
                bytes = await File.ReadAllBytesAsync(cache, token);
            if (bytes is null)
            {
                await ConcurrentDownloads.WaitAsync(token);
                try
                {
                    using var response = await Client.GetAsync($"https://tile.openstreetmap.org/{key.Z}/{key.X}/{key.Y}.png", token);
                    response.EnsureSuccessStatusCode();
                    bytes = await response.Content.ReadAsByteArrayAsync(token);
                    Directory.CreateDirectory(directory);
                    await File.WriteAllBytesAsync(cache, bytes, token);
                    DateTime expires = response.Headers.CacheControl?.MaxAge is { } age ? DateTime.UtcNow.Add(age) :
                        response.Content.Headers.Expires?.UtcDateTime ?? DateTime.UtcNow.AddDays(7);
                    File.SetLastWriteTimeUtc(cache, expires);
                }
                finally { ConcurrentDownloads.Release(); }
            }
            if (disposed || token.IsCancellationRequested) return;
            using var stream = new MemoryStream(bytes);
            using var original = new Bitmap(stream);
            if (images.Count >= 100)
            {
                var first = images.First();
                first.Value.Dispose();
                images.Remove(first.Key);
            }
            images[key] = new Bitmap(original);
            retry.Remove(key);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            retry[key] = DateTimeOffset.UtcNow.AddMinutes(2);
        }
        finally
        {
            pending.Remove(key);
            if (!disposed && !owner.IsDisposed) owner.Invalidate();
        }
    }

    public void SetDarkColors()
    {
        palette.SetColorMatrix(new ColorMatrix([
            [-.24f, -.24f, -.24f, 0, 0],
            [-.40f, -.40f, -.40f, 0, 0],
            [-.08f, -.08f, -.08f, 0, 0],
            [0, 0, 0, 1, 0],
            [.72f, .80f, .85f, 0, 1]
        ]));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        foreach (var image in images.Values) image.Dispose();
        palette.Dispose();
    }
}

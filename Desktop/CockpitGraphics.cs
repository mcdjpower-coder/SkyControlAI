using System.Drawing.Drawing2D;

namespace SkyControl;

internal sealed class NavigationButton(string glyph) : Button
{
    private bool current;
    public bool Current
    {
        get => current;
        set { current = value; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        if (current)
        {
            var wash = new Rectangle(0, 0, Width, Height);
            using var sweep = new LinearGradientBrush(wash, Color.FromArgb(46, DeskTheme.Accent), Color.FromArgb(0, DeskTheme.Accent), LinearGradientMode.Horizontal);
            g.FillRectangle(sweep, wash);
        }
        using var symbol = new Font("Segoe MDL2 Assets", 11);
        TextRenderer.DrawText(g, glyph, symbol, new Rectangle(13, 0, 23, Height),
            current ? DeskTheme.Accent : DeskTheme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        if (current)
        {
            using var halo = new SolidBrush(Color.FromArgb(60, DeskTheme.Accent));
            using var line = new SolidBrush(DeskTheme.Accent);
            g.FillRectangle(halo, 0, 6, 7, Height - 12);
            g.FillRectangle(line, 0, 8, 3, Height - 16);
        }
    }
}

/// <summary>Logo mit rotierendem Radar-Sweep.</summary>
internal sealed class CockpitMark : Control
{
    private readonly System.Windows.Forms.Timer sweep = new() { Interval = 60 };
    private float angle;

    public CockpitMark()
    {
        Height = 62;
        Width = 160;
        AccessibleName = "SkyControl AI";
        DoubleBuffered = true;
        sweep.Tick += (_, _) =>
        {
            angle = (angle + 6) % 360;
            if (Visible && IsHandleCreated) Invalidate();
        };
        sweep.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) sweep.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var radar = new Rectangle(4, 10, 42, 42);
        using (var disc = new SolidBrush(Color.FromArgb(18, DeskTheme.Accent))) g.FillEllipse(disc, radar);
        using (var fan = new SolidBrush(Color.FromArgb(80, DeskTheme.Accent))) g.FillPie(fan, radar, angle - 42, 42);
        using (var ring = new Pen(DeskTheme.Accent, 1.4f))
        using (var inner = new Pen(Color.FromArgb(110, DeskTheme.Accent), 1f))
        using (var cross = new Pen(Color.FromArgb(70, DeskTheme.Accent), 1f))
        {
            g.DrawEllipse(ring, radar);
            g.DrawEllipse(inner, 14, 20, 22, 22);
            g.DrawLine(cross, 4, 31, 46, 31);
            g.DrawLine(cross, 25, 10, 25, 52);
            double radians = angle * Math.PI / 180;
            g.DrawLine(ring, 25, 31, (float)(25 + Math.Cos(radians) * 21), (float)(31 + Math.Sin(radians) * 21));
        }
        using (var blip = new SolidBrush(DeskTheme.Signal))
        {
            g.FillEllipse(blip, 33, 19, 4, 4);
            g.FillEllipse(blip, 15, 38, 3, 3);
        }
        using var title = DeskTheme.Ui(12, FontStyle.Bold);
        using var subtitle = DeskTheme.Ui(7.5f);
        TextRenderer.DrawText(g, "SKYCONTROL", title, new Point(54, 16), DeskTheme.Text, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "AI  ·  FLIGHT DECK", subtitle, new Point(55, 36), DeskTheme.Accent, TextFormatFlags.NoPadding);
    }
}

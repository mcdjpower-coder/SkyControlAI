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
        using var symbol = new Font("Segoe MDL2 Assets", 11);
        TextRenderer.DrawText(g, glyph, symbol, new Rectangle(13, 0, 23, Height),
            current ? DeskTheme.Signal : DeskTheme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        if (current)
        {
            using var line = new SolidBrush(DeskTheme.Signal);
            g.FillRectangle(line, 0, 8, 3, Height - 16);
        }
    }
}

internal sealed class CockpitMark : Control
{
    public CockpitMark()
    {
        Height = 58;
        Width = 151;
        AccessibleName = "SkyControl AI";
        DoubleBuffered = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var orbit = new Pen(DeskTheme.Signal, 1.5f);
        using var center = new SolidBrush(DeskTheme.Accent);
        g.DrawEllipse(orbit, 4, 13, 28, 28);
        g.DrawArc(orbit, 1, 10, 34, 34, -38, 128);
        g.DrawLine(orbit, 18, 21, 18, 34);
        g.DrawLine(orbit, 12, 27, 24, 27);
        g.FillEllipse(center, 26, 13, 5, 5);
        using var title = new Font("Segoe UI", 12, FontStyle.Bold);
        TextRenderer.DrawText(g, "SkyControl AI", title, new Point(41, 18), DeskTheme.Text, TextFormatFlags.NoPadding);
    }
}

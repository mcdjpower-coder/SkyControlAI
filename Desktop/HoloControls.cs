using System.Drawing.Drawing2D;

namespace SkyControl;

/// <summary>Seitenleiste mit leuchtender Außenkante.</summary>
internal sealed class HoloRail : FlowLayoutPanel
{
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var halo = new SolidBrush(Color.FromArgb(34, DeskTheme.Accent));
        using var edge = new SolidBrush(Color.FromArgb(160, DeskTheme.Accent));
        e.Graphics.FillRectangle(halo, Width - 4, 0, 4, Height);
        e.Graphics.FillRectangle(edge, Width - 1, 0, 1, Height);
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        Invalidate();
    }
}

/// <summary>Kopfleiste mit einem Lichtimpuls, der über die Unterkante läuft.</summary>
internal sealed class HoloStrip : Panel
{
    private readonly System.Windows.Forms.Timer pulse = new() { Interval = 40 };
    private float phase;

    public HoloStrip()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        pulse.Tick += (_, _) =>
        {
            phase = (phase + 0.012f) % 1f;
            if (Visible && IsHandleCreated) Invalidate(new Rectangle(0, Math.Max(0, Height - 6), Width, 6));
        };
        pulse.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) pulse.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using (var baseLine = new Pen(DeskTheme.Edge)) g.DrawLine(baseLine, 0, Height - 2, Width, Height - 2);
        float center = phase * (Width + 280) - 140;
        var beam = new RectangleF(center - 140, Height - 4, 280, 3);
        using var brush = new LinearGradientBrush(beam, Color.Transparent, Color.Transparent, LinearGradientMode.Horizontal)
        {
            InterpolationColors = new ColorBlend
            {
                Positions = new[] { 0f, 0.5f, 1f },
                Colors = new[] { Color.FromArgb(0, DeskTheme.Accent), DeskTheme.Accent, Color.FromArgb(0, DeskTheme.Accent) }
            }
        };
        g.FillRectangle(brush, beam);
    }
}

/// <summary>Fortschrittsbalken im Cockpit-Stil (Wert 0 bis 1).</summary>
internal sealed class HoloProgress : Control
{
    private double fill;

    public HoloProgress()
    {
        Height = 16;
        DoubleBuffered = true;
        AccessibleName = "Fortschritt";
    }

    public double Value
    {
        get => fill;
        set
        {
            double clamped = Math.Clamp(value, 0, 1);
            if (Math.Abs(clamped - fill) < 0.001) return;
            fill = clamped;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var frame = new Rectangle(0, 2, Width - 1, Height - 5);
        using (var edge = new Pen(DeskTheme.Edge)) g.DrawRectangle(edge, frame);
        int filled = (int)((frame.Width - 3) * fill);
        if (filled > 1)
        {
            var bar = new Rectangle(frame.Left + 2, frame.Top + 2, filled, frame.Height - 3);
            using var gradient = new LinearGradientBrush(bar, DeskTheme.Accent, DeskTheme.Signal, LinearGradientMode.Horizontal);
            g.FillRectangle(gradient, bar);
        }
        using var tick = new Pen(Color.FromArgb(90, DeskTheme.Canvas));
        for (int i = 1; i < 10; i++) g.DrawLine(tick, frame.Left + frame.Width * i / 10, frame.Top + 1, frame.Left + frame.Width * i / 10, frame.Bottom - 1);
    }
}

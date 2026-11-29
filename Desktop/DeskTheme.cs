using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SkyControl;

/// <summary>Science-Fiction-Cockpitgestaltung: tiefes Raumschiff-Blau, Neon-Cyan, Violett als Signalfarbe.</summary>
internal static class DeskTheme
{
    public static readonly Color Canvas = Color.FromArgb(3, 6, 16);
    public static readonly Color Surface = Color.FromArgb(8, 14, 30);
    public static readonly Color Field = Color.FromArgb(12, 22, 44);
    public static readonly Color Text = Color.FromArgb(224, 244, 255);
    public static readonly Color Muted = Color.FromArgb(120, 156, 192);
    public static readonly Color Accent = Color.FromArgb(0, 229, 255);
    public static readonly Color Rail = Color.FromArgb(5, 9, 22);
    public static readonly Color Signal = Color.FromArgb(214, 84, 255);
    public static readonly Color Terminal = Color.FromArgb(2, 8, 18);
    public static readonly Color Edge = Color.FromArgb(20, 78, 112);
    public static readonly Color Good = Color.FromArgb(64, 255, 178);
    public static readonly Color Warn = Color.FromArgb(255, 184, 48);

    private static readonly Lazy<string> uiFamily = new(() =>
        FontFamily.Families.Any(family => family.Name == "Bahnschrift") ? "Bahnschrift" : "Segoe UI");
    private static readonly ConditionalWeakTable<Button, object> decorated = new();

    /// <summary>Technische Oberflächenschrift (Bahnschrift, sonst Segoe UI).</summary>
    public static Font Ui(float size, FontStyle style = FontStyle.Regular) => new(uiFamily.Value, size, style);

    public static Label Label(string text, float size, bool bold = false, Color? color = null) => new()
    {
        Text = text, AutoSize = true, ForeColor = color ?? Text,
        Font = Ui(size, bold ? FontStyle.Bold : FontStyle.Regular),
        Margin = new Padding(0, 4, 0, 6)
    };

    /// <summary>Knopf mit Neon-Kontur und abgeschrägten Ecken (oben links, unten rechts).</summary>
    public static void Button(Button button, bool primary = false)
    {
        StyleButton(button, primary);
        if (button is NavigationButton || decorated.TryGetValue(button, out _)) return;
        decorated.Add(button, new object());
        button.Paint += PaintButton;
    }

    public static void Navigation(Button button, bool selected)
    {
        StyleButton(button, false);
        button.BackColor = selected ? Color.FromArgb(10, 34, 60) : Rail;
        button.ForeColor = selected ? Color.White : Muted;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(10, 28, 52);
        if (button is NavigationButton navigation) navigation.Current = selected;
    }

    public static void StyleFields(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is TextBoxBase box and not RichTextBox)
            {
                box.BackColor = Field;
                box.ForeColor = Text;
                box.BorderStyle = BorderStyle.FixedSingle;
            }
            if (child is NumericUpDown number)
            {
                number.BackColor = Field;
                number.ForeColor = Text;
                number.BorderStyle = BorderStyle.FixedSingle;
            }
            if (child is ComboBox combo)
            {
                combo.BackColor = Field;
                combo.ForeColor = Text;
                combo.FlatStyle = FlatStyle.Flat;
            }
            if (child is Button button) Button(button);
            StyleFields(child);
        }
    }

    /// <summary>Vier Eck-Klammern im Stil eines Head-up-Displays.</summary>
    public static void Brackets(Graphics g, Rectangle area, Color color, int length = 14, float width = 1.6f)
    {
        using var pen = new Pen(color, width);
        int l = area.Left, t = area.Top, r = area.Right, b = area.Bottom;
        g.DrawLines(pen, new[] { new Point(l, t + length), new Point(l, t), new Point(l + length, t) });
        g.DrawLines(pen, new[] { new Point(r - length, t), new Point(r, t), new Point(r, t + length) });
        g.DrawLines(pen, new[] { new Point(l, b - length), new Point(l, b), new Point(l + length, b) });
        g.DrawLines(pen, new[] { new Point(r - length, b), new Point(r, b), new Point(r, b - length) });
    }

    /// <summary>Dunkle Titelleiste unter Windows 10/11 (wirkt auf anderen Systemen nicht, schadet aber nicht).</summary>
    public static void DarkTitleBar(IntPtr handle)
    {
        try
        {
            int on = 1;
            if (DwmSetWindowAttribute(handle, 20, ref on, sizeof(int)) != 0) DwmSetWindowAttribute(handle, 19, ref on, sizeof(int));
            int caption = Canvas.B << 16 | Canvas.G << 8 | Canvas.R;
            DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
            int border = Edge.B << 16 | Edge.G << 8 | Edge.R;
            DwmSetWindowAttribute(handle, 34, ref border, sizeof(int));
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private static void StyleButton(Button button, bool primary)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.BorderColor = primary ? Accent : Edge;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(120, 242, 255) : Color.FromArgb(14, 42, 74);
        button.BackColor = primary ? Accent : Field;
        button.ForeColor = primary ? Canvas : Text;
        button.UseVisualStyleBackColor = false;
        button.Cursor = Cursors.Hand;
        button.Padding = new Padding(10, 0, 10, 0);
        button.MinimumSize = new Size(0, 36);
    }

    private static void PaintButton(object? sender, PaintEventArgs e)
    {
        if (sender is not Button button || button.Width < 24 || button.Height < 18) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int cut = Math.Min(10, button.Height / 3), w = button.Width - 1, h = button.Height - 1;
        bool primary = button.BackColor == Accent;
        bool hot = button.Enabled && button.ClientRectangle.Contains(button.PointToClient(Control.MousePosition));
        var line = !button.Enabled ? Color.FromArgb(38, 58, 82) : primary || hot || button.Focused ? Accent : Edge;
        using var shape = new GraphicsPath();
        shape.AddPolygon(new[] { new Point(cut, 0), new Point(w, 0), new Point(w, h - cut), new Point(w - cut, h), new Point(0, h), new Point(0, cut) });
        using var outside = new Region(new Rectangle(0, 0, button.Width, button.Height));
        outside.Exclude(shape);
        using (var backdrop = new SolidBrush(button.Parent?.BackColor ?? Canvas)) g.FillRegion(backdrop, outside);
        if (hot || button.Focused)
        {
            using var glow = new Pen(Color.FromArgb(70, Accent), 5f);
            g.DrawPath(glow, shape);
        }
        using var outline = new Pen(line, 1.4f);
        g.DrawPath(outline, shape);
    }
}

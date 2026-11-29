namespace SkyControl;

internal static class DeskTheme
{
    public static readonly Color Canvas = Color.FromArgb(12, 14, 27);
    public static readonly Color Surface = Color.FromArgb(23, 26, 46);
    public static readonly Color Field = Color.FromArgb(30, 34, 58);
    public static readonly Color Text = Color.FromArgb(235, 239, 255);
    public static readonly Color Muted = Color.FromArgb(169, 181, 213);
    public static readonly Color Accent = Color.FromArgb(157, 208, 255);
    public static readonly Color Rail = Color.FromArgb(15, 17, 34);
    public static readonly Color Signal = Color.FromArgb(179, 164, 255);
    public static readonly Color Terminal = Color.FromArgb(10, 14, 27);
    public static readonly Color Edge = Color.FromArgb(60, 67, 104);

    public static Label Label(string text, float size, bool bold = false, Color? color = null) => new()
    {
        Text = text, AutoSize = true, ForeColor = color ?? Text,
        Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
        Margin = new Padding(0, 4, 0, 6)
    };

    public static void Button(Button button, bool primary = false)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = primary ? Signal : Edge;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(200, 190, 255) : Color.FromArgb(43, 49, 80);
        button.BackColor = primary ? Signal : Field;
        button.ForeColor = primary ? Canvas : Text;
        button.UseVisualStyleBackColor = false;
        button.Cursor = Cursors.Hand;
        button.Padding = new Padding(10, 0, 10, 0);
        button.MinimumSize = new Size(0, 36);
    }

    public static void Navigation(Button button, bool selected)
    {
        Button(button);
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = selected ? Color.FromArgb(53, 46, 87) : Rail;
        button.ForeColor = selected ? Color.White : Muted;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(43, 42, 73);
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
}


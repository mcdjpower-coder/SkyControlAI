using SkyControl;

internal sealed class DeskDrawer : Panel
{
    private readonly Label com1 = DeskTheme.Label("COM1  —", 11, true, DeskTheme.Accent);
    private readonly Label com2 = DeskTheme.Label("COM2  —", 11, true, DeskTheme.Accent);
    private readonly Label feedback = DeskTheme.Label("", 9, false, DeskTheme.Muted);

    public DeskDrawer(PreferencesStore preferences, Action close, params (string Label, Action Open)[] shortcuts)
    {
        Width = 330;
        BackColor = DeskTheme.Surface;
        BorderStyle = BorderStyle.FixedSingle;
        AccessibleName = "Bedienfeld";
        var stack = new FlowLayoutPanel {
            Dock = DockStyle.Fill, Padding = new Padding(15, 11, 12, 12),
            WrapContents = false, FlowDirection = FlowDirection.TopDown, AutoScroll = true
        };
        var header = new FlowLayoutPanel { Width = 280, Height = 42, WrapContents = false };
        var title = DeskTheme.Label("Bedienfeld", 17, true);
        title.Width = 232;
        title.AutoSize = false;
        title.Height = 34;
        var dismiss = new Button { Text = "×", AccessibleName = "Bedienfeld schließen", Width = 38, Height = 36 };
        dismiss.Click += (_, _) => close();
        header.Controls.AddRange([title, dismiss]);
        stack.Controls.AddRange([header, com1, com2, DeskTheme.Label("Lautstärke", 13, true)]);
        AddVolume("Lotse", preferences.Current.ControllerVolume, (p, value) => p with { ControllerVolume = value });
        AddVolume("Copilot", preferences.Current.CopilotVolume, (p, value) => p with { CopilotVolume = value });
        AddVolume("Tourguide", preferences.Current.TourVolume, (p, value) => p with { TourVolume = value });
        feedback.Visible = false;
        stack.Controls.Add(feedback);
        stack.Controls.Add(DeskTheme.Label("Direkt öffnen", 13, true));
        foreach (var shortcut in shortcuts)
        {
            var button = new Button { Text = shortcut.Label, Height = 36, Width = 272, TextAlign = ContentAlignment.MiddleLeft };
            button.Click += (_, _) => shortcut.Open();
            stack.Controls.Add(button);
        }
        Controls.Add(stack);
        DeskTheme.StyleFields(this);
        void AddVolume(string label, int value, Func<UserPreferences, int, UserPreferences> set)
        {
            var line = new FlowLayoutPanel { Width = 280, Height = 42, WrapContents = false, Margin = Padding.Empty };
            var name = DeskTheme.Label(label, 10);
            name.AutoSize = false;
            name.Width = 82;
            name.Height = 28;
            var slider = new TrackBar {
                Width = 138, Height = 32, AutoSize = false, Minimum = 0, Maximum = 100, TickStyle = TickStyle.None,
                SmallChange = 5, LargeChange = 10, Value = Math.Clamp(value, 0, 100), AccessibleName = label + " Lautstärke"
            };
            var readout = DeskTheme.Label($"{slider.Value} %", 9, false, DeskTheme.Muted);
            slider.ValueChanged += (_, _) =>
            {
                readout.Text = $"{slider.Value} %";
                feedback.Visible = !preferences.Update(p => set(p, slider.Value));
                feedback.Text = preferences.Error ?? "";
            };
            line.Controls.AddRange([name, slider, readout]);
            stack.Controls.Add(line);
        }
    }

    public void UpdateRadios(AircraftRadios? radios)
    {
        Set(com1, 1, radios?.Com1);
        Set(com2, 2, radios?.Com2);
        static void Set(Label label, int number, RadioPair? pair)
        {
            string text = $"COM{number}  {AircraftRadios.Display(pair?.ActiveHz ?? 0)}   STBY {AircraftRadios.Display(pair?.StandbyHz ?? 0)}";
            if (label.Text != text) label.Text = text;
        }
    }
}


using SkyControl;

internal sealed class ChecklistDesk : UserControl
{
    private static readonly (string Name, string[] Items)[] Lists =
    [
        ("Vor dem Start", ["Flight controls checked", "Takeoff briefing reviewed", "Takeoff configuration checked", "Runway verified"]),
        ("Vor der Landung", ["Approach briefing reviewed", "Landing gear checked", "Landing configuration checked", "Landing clearance verified"]),
        ("Nach der Landung", ["Runway vacated", "Landing configuration reset", "Taxi route reviewed"])
    ];

    private readonly Label item = DeskTheme.Label("Checkliste auswählen", 16, true);
    private readonly Label lastCall = DeskTheme.Label("", 10, false, DeskTheme.Muted);
    private readonly ComboBox choice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, AccessibleName = "Checkliste" };
    private readonly Button checkedItem = new() { Text = "Checked · weiter", AutoSize = true, Enabled = false };
    private readonly CheckBox calloutAudio = new() { Text = "Cockpit-Callouts und Sinkratenhinweise", AutoSize = true, Checked = true };
    private readonly NumericUpDown v1 = new() { Maximum = 250, Width = 66, AccessibleName = "V1 in Knoten" };
    private readonly NumericUpDown rotate = new() { Maximum = 250, Width = 66, AccessibleName = "VR in Knoten" };
    private readonly PilotCallouts callouts = new();
    private readonly ApproachMonitor approach = new();
    private readonly Func<string, bool, bool, CancellationToken, Task> speak;
    private readonly CancellationToken lifetime;
    private int index = -1;

    public ChecklistDesk(Func<string, bool, bool, CancellationToken, Task> speak, CancellationToken lifetime, PreferencesStore preferences)
    {
        this.speak = speak;
        this.lifetime = lifetime;
        calloutAudio.Checked = preferences.Current.CockpitCallouts;
        calloutAudio.CheckedChanged += (_, _) =>
        {
            if (!preferences.Update(current => current with { CockpitCallouts = calloutAudio.Checked }))
                lastCall.Text = preferences.Error;
        };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(22, 18, 20, 18) };
        choice.Items.AddRange(Lists.Select(list => list.Name).ToArray());
        choice.SelectedIndex = 0;
        var start = new Button { Text = "Checkliste vorlesen", AutoSize = true };
        start.Click += async (_, _) => { index = 0; await PresentAsync(); };
        checkedItem.Click += async (_, _) => { index++; await PresentAsync(); };
        choice.SelectedIndexChanged += (_, _) => { index = -1; checkedItem.Enabled = false; item.Text = "Checkliste bereit"; };
        var speeds = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        speeds.Controls.AddRange([DeskTheme.Label("V1", 10), v1, DeskTheme.Label("VR", 10), rotate]);
        stack.Controls.AddRange([DeskTheme.Label("Checklisten und Callouts", 24, true),
            DeskTheme.Label("Allgemeine Simulations-Checklisten. Flugzeugspezifische Checklisten separat verwenden.", 10),
            choice, start, item, checkedItem, calloutAudio, speeds,
            DeskTheme.Label("V1 und VR aus dem Flugzeug übernehmen. 0 schaltet den jeweiligen Ruf aus.", 10), lastCall]);
        Controls.Add(stack);
        DeskTheme.StyleFields(stack);
        DeskTheme.Button(start, primary: true);
    }

    public void UpdateAircraft(AircraftPosition? aircraft, FlightStage stage, bool takeoffCleared)
    {
        foreach (var text in callouts.Observe(aircraft, stage, takeoffCleared ? (int)v1.Value : 0, takeoffCleared ? (int)rotate.Value : 0)
            .Concat(approach.Observe(aircraft, stage)))
        {
            if (!calloutAudio.Checked) continue;
            lastCall.Text = text;
            _ = SpeakAsync(text);
        }
    }

    private async Task PresentAsync()
    {
        string[] steps = Lists[choice.SelectedIndex].Items;
        checkedItem.Enabled = index < steps.Length;
        item.Text = checkedItem.Enabled ? steps[index] : "Checklist complete";
        await SpeakAsync(item.Text);
    }

    private async Task SpeakAsync(string text)
    {
        try { await speak(text, true, false, lifetime); }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!IsDisposed) lastCall.Text = "Sprachausgabe · " + error.Message; }
    }
}

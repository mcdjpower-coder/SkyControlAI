using SkyControl;

/// <summary>Seite "Kabine und Crew": Boarding starten, Ansagen mitlesen und per lokaler Stimme sprechen lassen.</summary>
internal sealed class CrewDesk : Panel
{
    private readonly CrewSession crew;
    private readonly Func<string, bool, bool, CancellationToken, Task> speak;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Queue<CrewAnnouncement> queue = new();
    private readonly NumericUpDown passengers = new() { Minimum = 0, Maximum = 600, Value = 0, Width = 90, AccessibleName = "Passagiere" };
    private readonly NumericUpDown minutes = new() { Minimum = 1, Maximum = 45, Value = 10, Width = 70, AccessibleName = "Boarding-Dauer in Minuten" };
    private readonly CheckBox spoken = new() { Text = "Ansagen sprechen", Checked = true, AutoSize = true, AccessibleName = "Ansagen sprechen" };
    private readonly Button start = new() { Text = "Boarding starten", AutoSize = true, AccessibleName = "Boarding starten" };
    private readonly Button reset = new() { Text = "Crew zurücksetzen", AutoSize = true, AccessibleName = "Crew zurücksetzen" };
    private readonly Label state = DeskTheme.Label("Warte auf Flugplan", 11, true, DeskTheme.Accent);
    private readonly HoloProgress progress = new() { Width = 420, Margin = new Padding(0, 0, 0, 10) };
    private readonly RichTextBox log = new() {
        ReadOnly = true, DetectUrls = false, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle,
        BackColor = DeskTheme.Terminal, ForeColor = DeskTheme.Text, AccessibleName = "Crew-Ansagen"
    };
    private FlightSituation situation = new(FlightStage.Unavailable, null, null, null, null);
    private bool hasPlan, speaking;
    private FlightPlan? activePlan;
    private readonly Dictionary<Button, DateTimeOffset> groundServices = new();
    private readonly List<Button> groundServiceButtons = [];
    private readonly Label groundStatus = DeskTheme.Label("", 10, false, DeskTheme.Muted);
    private static readonly (string Name, int Minutes, string English)[] Services =
    [
        ("Catering", 3, "Catering"),
        ("Betankung", 5, "Refueling"),
        ("Gepäck", 4, "Baggage loading")
    ];
    private bool crewEnabled = true;
    private CancellationTokenSource? currentSpeech;

    /// <summary>Kurzstatus von Boarding und Bodenservice für den zweiten Bildschirm.</summary>
    public string BoardingSummary => state.Text;

    /// <summary>false, solange das Boarding läuft. Ohne aktive Crew oder ohne gestartetes Boarding ist der Copilot sofort bereit.</summary>
    public bool ReadyForPushback => groundServices.Count == 0 && (!crewEnabled || crew.Boarding != BoardingState.Boarding);

    public void ApplySettings(UserPreferences settings)
    {
        crewEnabled = settings.CrewEnabled;
        crew.Language = settings.CrewEnglish ? CrewLanguage.English : CrewLanguage.German;
        if (!crewEnabled)
        {
            queue.Clear();
            currentSpeech?.Cancel();
            crew.Reset();
        }
        RefreshState(DateTimeOffset.UtcNow);
    }

    public CrewDesk(AirportDirectory? airports, Func<string, bool, bool, CancellationToken, Task> speak)
    {
        crew = new CrewSession(airports);
        this.speak = speak;
        start.Enabled = false;
        start.Click += (_, _) => StartBoarding();
        reset.Click += (_, _) =>
        {
            crew.Reset();
            groundServices.Clear();
            queue.Clear();
            log.Clear();
            RefreshState(DateTimeOffset.UtcNow);
        };

        var title = DeskTheme.Label("Kabine und Crew", 17, true);
        var hint = DeskTheme.Label("Boarding im Stand am Abflughafen starten. Danach sprechen Purserin und Erster Offizier\nselbstständig: Türen, Sicherheit, Reiseflug, Anflug und Ankunft.", 10, false, DeskTheme.Muted);
        var options = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 10) };
        options.Controls.AddRange([
            DeskTheme.Label("Passagiere", 10), passengers,
            DeskTheme.Label("Boarding (Min.)", 10), minutes, spoken]);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        buttons.Controls.AddRange([start, reset]);
        var top = new FlowLayoutPanel {
            Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(22, 18, 20, 0)
        };
        var serviceRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        foreach (var service in Services)
        {
            var button = new Button { Text = service.Name, AutoSize = true, Tag = service };
            button.Click += (_, _) =>
            {
                if (!CanStartGroundService() || groundServices.ContainsKey(button)) return;
                var now = DateTimeOffset.UtcNow;
                groundServices.Add(button, now.AddMinutes(service.Minutes));
                GroundAnnouncement(service.Name, service.English, complete: false);
                RefreshState(now);
            };
            groundServiceButtons.Add(button);
            serviceRow.Controls.Add(button);
        }
        top.Controls.AddRange([title, hint, options, buttons, state, progress,
            DeskTheme.Label("Bodenservice · Simulation", 12, true), serviceRow, groundStatus]);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        log.Margin = new Padding(22, 0, 20, 18);
        grid.Controls.Add(top, 0, 0);
        grid.Controls.Add(log, 0, 1);
        Controls.Add(grid);
        DeskTheme.StyleFields(grid);
        DeskTheme.Button(start, primary: true);
        AccessibleName = "Kabine und Crew";
    }

    public void SetPlan(FlightPlan plan)
    {
        if (activePlan is null || activePlan.Callsign != plan.Callsign || activePlan.Departure != plan.Departure ||
            activePlan.Arrival != plan.Arrival) groundServices.Clear();
        activePlan = plan;
        crew.SetPlan(plan);
        hasPlan = true;
        RefreshState(DateTimeOffset.UtcNow);
    }

    public void UpdateAircraft(AircraftPosition? aircraft, FlightSituation current)
    {
        situation = current;
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in groundServices.Where(service => now >= service.Value).ToArray())
        {
            groundServices.Remove(entry.Key);
            var service = ((string Name, int Minutes, string English))entry.Key.Tag!;
            GroundAnnouncement(service.Name, service.English, complete: true);
        }
        if (!crewEnabled)
        {
            RefreshState(now);
            return;
        }
        foreach (var announcement in crew.Update(now, current, aircraft))
        {
            Append(announcement);
            queue.Enqueue(announcement);
        }
        if (queue.Count > 0 && !speaking) _ = SpeakQueueAsync();
        RefreshState(now);
    }

    private void StartBoarding()
    {
        crew.Passengers = passengers.Value > 0 ? (int)passengers.Value : null;
        crew.BoardingDuration = TimeSpan.FromMinutes((double)minutes.Value);
        if (!crew.StartBoarding(DateTimeOffset.UtcNow, situation))
            Notice("Boarding geht nur im Stand am Abflughafen und mit geladenem Flugplan.");
        else UpdateAircraftOnce();
    }

    private void UpdateAircraftOnce()
    {
        foreach (var announcement in crew.Update(DateTimeOffset.UtcNow, situation, null))
        {
            Append(announcement);
            queue.Enqueue(announcement);
        }
        if (queue.Count > 0 && !speaking) _ = SpeakQueueAsync();
        RefreshState(DateTimeOffset.UtcNow);
    }

    private void RefreshState(DateTimeOffset now)
    {
        start.Enabled = crewEnabled && CanStartGroundService() && groundServices.Count == 0 &&
            crew.Boarding == BoardingState.NotStarted;
        foreach (var button in groundServiceButtons)
            button.Enabled = CanStartGroundService() && !groundServices.ContainsKey(button);
        groundStatus.Text = groundServices.Count == 0 ? "Kein Bodenservice aktiv" :
            string.Join(" · ", groundServices.Select(service => $"{service.Key.Text} {(service.Value - now).TotalMinutes:0.0} Min."));
        progress.Value = crew.BoardingProgress(now);
        string text = !crewEnabled ? "Kabinencrew ausgeschaltet" : !hasPlan ? "Warte auf Flugplan"
            : crew.Boarding switch
            {
                BoardingState.Boarding => $"Boarding läuft · {crew.BoardingProgress(now) * 100:0} %",
                BoardingState.Complete => "Boarding abgeschlossen",
                _ => "Boarding bereit"
            };
        if (state.Text != text) state.Text = text;
    }

    private bool CanStartGroundService() => activePlan is { } plan && situation.Stage == FlightStage.Parked &&
        situation.AirportCode == plan.Departure && crew.Boarding == BoardingState.NotStarted;

    private void GroundAnnouncement(string name, string english, bool complete)
    {
        bool german = crew.Language == CrewLanguage.German;
        string message = german ? $"{name} {(complete ? "abgeschlossen" : "gestartet")}." :
            $"{english} {(complete ? "complete" : "started")}.";
        Write($"{DateTime.Now:HH:mm}  Bodencrew", message, DeskTheme.Signal);
        if (!crewEnabled) return;
        queue.Enqueue(new(CrewVoice.Purser, message));
        if (!speaking) _ = SpeakQueueAsync();
    }

    private async Task SpeakQueueAsync()
    {
        speaking = true;
        try
        {
            while (queue.Count > 0 && !IsDisposed)
            {
                var next = queue.Dequeue();
                if (!spoken.Checked) continue;
                using var speech = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                currentSpeech = speech;
                try { await speak(next.Text, next.Speaker == CrewVoice.FirstOfficer, crew.Language == CrewLanguage.German, speech.Token); }
                catch (OperationCanceledException) { return; }
                catch (Exception error)
                {
                    spoken.Checked = false;
                    queue.Clear();
                    Notice("Sprachausgabe nicht möglich: " + error.Message);
                    return;
                }
            }
        }
        finally { currentSpeech = null; speaking = false; }
    }

    private void Append(CrewAnnouncement announcement)
    {
        string speaker = announcement.Speaker == CrewVoice.FirstOfficer
            ? announcement.CabinAddress ? "Erster Offizier · Durchsage" : "Erster Offizier"
            : "Kabine";
        Write($"{DateTime.Now:HH:mm}  {speaker}", announcement.Text,
            announcement.Speaker == CrewVoice.FirstOfficer ? DeskTheme.Accent : DeskTheme.Signal);
    }

    private void Notice(string message) => Write("System", message, DeskTheme.Warn);

    private void Write(string label, string message, Color color)
    {
        log.SelectionStart = log.TextLength;
        log.SelectionColor = color;
        log.AppendText(label + "\n");
        log.SelectionColor = DeskTheme.Text;
        log.AppendText(message + "\n\n");
        log.SelectionStart = log.TextLength;
        log.ScrollToCaret();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lifetime.Cancel();
            lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}

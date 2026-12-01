using SkyControl;

internal sealed class RadioDesk : UserControl
{
    private readonly RadioSession session;
    private readonly PreferencesStore preferences;
    private readonly CopilotAutomation automation = new();
    private readonly TableLayoutPanel grid;
    private readonly Label title = DeskTheme.Label("Funkzentrale", 24, true);
    private readonly FlowLayoutPanel copilotPanel;
    private readonly Label requestLabel = DeskTheme.Label("Anfrage auswählen", 10, false, DeskTheme.Muted);
    private readonly WeatherClient weather = new();
    private readonly ControllerVoice voice = new();
    private readonly CheckBox voiceEnabled = new() { Text = "Funkaudio", AutoSize = true, Checked = true };
    private readonly Label voiceStatus = new() { AutoSize = true };
    private CancellationTokenSource voiceInterrupt = new();
    private CancellationTokenSource tourInterrupt = new();
    public Func<int>? OutputDevice { get; set; }
    public Func<string, bool, uint?>? GroundHandoff { get; set; }

    /// <summary>false, solange z. B. das Boarding läuft: Der Copilot ruft dann den Pushback noch nicht.</summary>
    public Func<bool>? ReadyToDepart { get; set; }
    private readonly CancellationToken cancellation;
    private readonly Label active = new() { AutoSize = true, Text = "Kein aktiver Flugplan" };
    private readonly Label phase = new() { AutoSize = true };
    private readonly Label comReadout = DeskTheme.Label("", 10, true, DeskTheme.Accent);
    private readonly RichTextBox log = new() {
        ReadOnly = true, DetectUrls = false, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle,
        BackColor = DeskTheme.Terminal, ForeColor = DeskTheme.Text, AccessibleName = "ATC-Funkverlauf"
    };
    private readonly TextBox input = new() {
        Dock = DockStyle.Fill, PlaceholderText = "Funkspruch schreiben",
        AccessibleName = "Funkspruch"
    };
    private bool weatherPending;
    private DateTimeOffset trafficNextCall;
    private uint? lastTrafficTarget;

    public void UpdateTraffic(AircraftPosition? own, IEnumerable<TrafficAircraft> traffic)
    {
        if (TrafficAdvisory.Find(own, traffic) is not { } advisory)
        {
            lastTrafficTarget = null;
            return;
        }
        var now = DateTimeOffset.UtcNow;
        if (advisory.Target.Id == lastTrafficTarget || now < trafficNextCall) return;
        lastTrafficTarget = advisory.Target.Id;
        trafficNextCall = now.AddSeconds(20);
        Reply("Verkehrshinweis · MSFS", advisory.Phrase);
    }
    private readonly ListBox copilotRequests = new() {
        AccessibleName = "Copilot-Anfrage", IntegralHeight = false, Width = 260, Height = 142
    };
    private readonly Label phrasePreview = DeskTheme.Label("", 10, false, DeskTheme.Muted);
    private readonly CheckBox autoReadback = new() {
        Text = "IFR-Readback automatisch", AutoSize = true, Checked = true
    };
    private readonly Button sendCopilot = new() { Text = "Copilot funkt", AutoSize = true };
    private readonly Label situation = DeskTheme.Label("Warte auf Flugplan und Simulatordaten", 10, false, DeskTheme.Muted);
    private CopilotAction[] activeOperations = [];
    private bool lastAirborne;
    private FlightRules flightRules;
    private bool hasPlan;

    public RadioDesk(CancellationToken cancellation, AirportDirectory? airports, PreferencesStore preferences)
    {
        this.cancellation = cancellation;
        this.preferences = preferences;
        session = new RadioSession(airports);
        voiceEnabled.Checked = preferences.Current.RadioAudio;
        autoReadback.Checked = preferences.Current.AutoReadback;
        BackColor = DeskTheme.Canvas;
        ForeColor = DeskTheme.Text;
        grid = new TableLayoutPanel {
            Dock = DockStyle.Fill, Padding = new Padding(22, 18, 22, 22), ColumnCount = 3, RowCount = 2,
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 16));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 304));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 111));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };

        title.Location = new Point(0, 0);
        active.Location = new Point(2, 47);
        active.ForeColor = DeskTheme.Accent;
        active.Font = DeskTheme.Ui(11, FontStyle.Bold);
        phase.Location = new Point(2, 69);
        phase.ForeColor = DeskTheme.Muted;
        comReadout.Location = new Point(2, 89);
        header.Controls.AddRange([title, active, phase, comReadout]);
        grid.Controls.Add(header, 0, 0);
        grid.SetColumnSpan(header, 3);

        var conversation = new TableLayoutPanel {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(16), BackColor = DeskTheme.Surface,
            ColumnCount = 2, RowCount = 3, GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        conversation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        conversation.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
        conversation.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        conversation.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        conversation.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        var logTitle = DeskTheme.Label("Funkverlauf", 13, true);
        conversation.Controls.Add(logTitle, 0, 0);
        log.Margin = new Padding(0, 0, 0, 8);
        log.BorderStyle = BorderStyle.None;
        log.BackColor = DeskTheme.Terminal;
        conversation.Controls.Add(log, 0, 1);
        conversation.SetColumnSpan(log, 2);
        input.Margin = new Padding(0, 12, 8, 0);
        conversation.Controls.Add(input, 0, 2);
        var send = new Button { Text = "Senden", Dock = DockStyle.Bottom, Height = 36, Margin = Padding.Empty };
        conversation.Controls.Add(send, 1, 2);
        send.Click += async (_, _) => await SendInputAsync();
        input.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await SendInputAsync();
        };
        grid.Controls.Add(conversation, 0, 1);

        var copilot = copilotPanel = new FlowLayoutPanel {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(16),
            BackColor = DeskTheme.Surface, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true
        };
        copilotRequests.Width = 260;
        copilotRequests.BackColor = DeskTheme.Field;
        copilotRequests.ForeColor = DeskTheme.Text;
        situation.MaximumSize = new Size(260, 0);
        copilotRequests.Margin = new Padding(0, 2, 0, 12);
        sendCopilot.Width = 260;
        sendCopilot.Height = 42;
        sendCopilot.Margin = new Padding(0, 0, 0, 12);
        voiceStatus.ForeColor = DeskTheme.Muted;
        voiceStatus.MaximumSize = new Size(262, 0);

        phrasePreview.MaximumSize = new Size(260, 0);
        copilotRequests.SelectedIndexChanged += (_, _) =>
            phrasePreview.Text = copilotRequests.SelectedItem is CopilotOption option
                ? session.CopilotTransmission(option.Action) ?? "" : "";
        copilot.Controls.AddRange([
            DeskTheme.Label("Copilot", 17, true), situation, requestLabel, copilotRequests, sendCopilot, phrasePreview, autoReadback, voiceEnabled, voiceStatus
        ]);
        voiceEnabled.CheckedChanged += (_, _) =>
        {
            if (!voiceEnabled.Checked) StopVoice();
            Save(current => current with { RadioAudio = voiceEnabled.Checked });
        };
        autoReadback.CheckedChanged += (_, _) => Save(current => current with { AutoReadback = autoReadback.Checked });
        void Save(Func<UserPreferences, UserPreferences> edit)
        {
            if (!preferences.Update(edit)) voiceStatus.Text = preferences.Error;
        }
        sendCopilot.Click += async (_, _) => await SendCopilotAsync();
        grid.Controls.Add(copilot, 2, 1);
        Controls.Add(grid);
        DeskTheme.StyleFields(grid);
        DeskTheme.Button(sendCopilot, primary: true);
        RefreshCopilotOptions();
    }


    public void SetCompact(bool compact)
    {
        grid.SuspendLayout();
        grid.Padding = compact ? new Padding(10) : new Padding(22, 18, 22, 22);
        grid.ColumnStyles[1].Width = compact ? 8 : 16;
        grid.ColumnStyles[2].Width = compact ? 248 : 304;
        grid.RowStyles[0].Height = compact ? 70 : 111;
        title.Visible = !compact;
        active.Top = compact ? 2 : 47;
        phase.Top = compact ? 23 : 69;
        comReadout.Top = compact ? 44 : 89;
        copilotPanel.Padding = compact ? new Padding(10) : new Padding(16);
        copilotRequests.Width = sendCopilot.Width = compact ? 220 : 260;
        copilotRequests.Height = compact ? 76 : 142;
        requestLabel.Visible = !compact;
        phrasePreview.Visible = !compact;
        sendCopilot.Margin = new Padding(0, 0, 0, compact ? 5 : 12);
        situation.MaximumSize = new Size(copilotRequests.Width, 0);
        voiceStatus.MaximumSize = situation.MaximumSize;
        grid.ResumeLayout(performLayout: true);
    }

    private sealed record CopilotOption(CopilotAction Action, string Label)
    {
        public override string ToString() => Label;
    }

    private void RefreshCopilotOptions()
    {
        var selected = (copilotRequests.SelectedItem as CopilotOption)?.Action;
        var options = new List<CopilotOption> { new(CopilotAction.RadioCheck, "Funkprobe") };
        if (hasPlan)
        {
            if (!session.Airborne && flightRules == FlightRules.Ifr)
            {
                options.Add(new(CopilotAction.IfrClearance, "IFR-Streckenfreigabe anfragen"));
                if (session.Phase == RadioPhase.Readback)
                    options.Add(new(CopilotAction.IfrReadback, "IFR-Freigabe zurücklesen"));
            }
            else if (!session.Airborne)
                options.Add(new(CopilotAction.VfrDeparture, "VFR-Abflug anfragen"));
            options.Add(new(CopilotAction.DepartureWeather, "ATIS am Abflugplatz"));
            options.Add(new(CopilotAction.ArrivalWeather, "ATIS am Zielplatz"));
        }
        if (session.AltitudeReadback is not null)
            options.Add(new(CopilotAction.AltitudeReadback, "Höhenfreigabe zurücklesen"));
        activeOperations = session.OperationalActions.ToArray();
        foreach (var action in activeOperations)
        {
            string label = action switch
            {
                CopilotAction.Pushback => "Pushback anfragen",
                CopilotAction.Taxi => "Rollinformationen anfragen",
                CopilotAction.HoldingShort => "Am Rollhalt melden",
                CopilotAction.Takeoff => "Startbereit · Startfreigabe anfragen",
                CopilotAction.DepartureContact => "Bei Departure melden",
                CopilotAction.CenterContact => "Bei der Streckenflugstelle melden",
                CopilotAction.PositionReport => "Position und Höhe melden",
                CopilotAction.Descent => "Sinkflug anfragen",
                CopilotAction.Approach => "Bei Approach melden",
                CopilotAction.Landing => "Piste in Sicht · Landung anfragen",
                CopilotAction.GoAround => "Durchstarten melden",
                CopilotAction.RunwayVacated => "Piste verlassen melden",
                _ => action.ToString()
            };
            options.Insert(options.Count - 2, new CopilotOption(action, label));
        }
        copilotRequests.Items.Clear();
        copilotRequests.Items.AddRange(options.ToArray());
        int previous = options.FindIndex(option => option.Action == selected);
        copilotRequests.SelectedIndex = Math.Max(0, previous);

    }

    private async Task SendCopilotAsync()
    {
        if (copilotRequests.SelectedItem is not CopilotOption selected ||
            session.CopilotTransmission(selected.Action) is not { } transmission) return;
        await SendAsync(transmission, copilot: true);
        if (selected.Action == CopilotAction.IfrClearance && autoReadback.Checked &&
            session.CopilotTransmission(CopilotAction.IfrReadback) is { } readback)
            await SendAsync(readback, copilot: true);
    }

    public void SetPlan(FlightPlan plan, FlightRules rules)
    {
        if (session.SetPlan(plan, rules)) automation.Reset();
        hasPlan = true;
        flightRules = rules;
        RefreshCopilotOptions();
        active.Text = $"{plan.Callsign}   ·   {plan.Departure} → {plan.Arrival}   ·   {rules.ToString().ToUpperInvariant()}";
        UpdatePhase();
    }

    public void UpdateRadios(AircraftRadios? radios)
    {
        string display = radios is null ? "COM1 —    COM2 —"
            : $"COM1  {AircraftRadios.Display(radios.Com1.ActiveHz)}     COM2  {AircraftRadios.Display(radios.Com2.ActiveHz)}";
        if (comReadout.Text != display) comReadout.Text = display;
    }

    public void UpdateAircraft(AircraftPosition? aircraft)
    {
        session.UpdateAircraft(aircraft);
        var state = session.Situation;
        string stage = state.Stage switch
        {
            FlightStage.Parked => "Am Boden · steht",
            FlightStage.GroundRoll => "Am Boden · in Bewegung",
            FlightStage.EnRoute => "In der Luft · Streckenflug",
            FlightStage.Arrival => "In der Luft · Anflug",
            FlightStage.Arrived => "Am Ziel gelandet",
            _ => "Warte auf Flugplan und Simulatordaten"
        };
        if (state.AirportCode is { } airport && state.SuggestedRunway is { } runway)
            stage += $" · {airport} Piste {runway.Designator} ({(state.PlannedRunway is null ? "Wind" : "Flugplan")})";
        else if (state.AirportCode is { } code && state.PlannedRunway is { } planned)
            stage += $" · {code} Piste {planned} (Geometrie fehlt)";
        if (state.ArrivalDistance is { } distance) stage += $" · Ziel {distance:F0} NM";
        if (situation.Text != stage) situation.Text = stage;
        if (lastAirborne != session.Airborne || !activeOperations.SequenceEqual(session.OperationalActions))
        {
            lastAirborne = session.Airborne;
            RefreshCopilotOptions();
        }
        UpdatePhase();
        var now = DateTimeOffset.UtcNow;
        if (preferences.Current.AtcInitiative)
        {
            // Der ATC meldet sich von selbst, wenn weder Pilot noch Copilot rechtzeitig rufen.
            if (session.TakeInitiative(now, ReadyToDepart?.Invoke() ?? true) is { } initiative)
            {
                Reply(initiative.Controller, initiative.Message);
                RefreshCopilotOptions();
                UpdatePhase();
            }
        }
        else
        {
            if (session.TakeSurfaceNotice() is { } surfaceNotice)
                Reply(surfaceNotice.Controller, surfaceNotice.Message);
            if (session.TakeAirborneNotice() is { } notice)
            {
                if (session.NextAirborneCall is { } next)
                {
                    for (int i = 0; i < copilotRequests.Items.Count; i++)
                    {
                        if (copilotRequests.Items[i] is not CopilotOption option || option.Action != next) continue;
                        copilotRequests.SelectedIndex = i;
                        break;
                    }
                }
                Reply(notice.Controller, notice.Message);
            }
        }

        if (preferences.Current.AutoCopilot && autoReadback.Checked &&
            session.CopilotTransmission(CopilotAction.AltitudeReadback) is { } altitudeReadback)
        {
            _ = SendAsync(altitudeReadback, copilot: true);
            return;
        }

        if (!preferences.Current.AutoCopilot ||
            automation.Next(session, aircraft, now, ReadyToDepart?.Invoke() ?? true) is not { } action ||
            session.CopilotTransmission(action) is not { } transmission) return;
        _ = SendAsync(transmission, copilot: true);
    }

    private Task SendInputAsync()
    {
        var transmission = input.Text;
        input.Clear();
        return SendAsync(transmission);
    }

    public Task SendAsync(string transmission) => SendAsync(transmission, copilot: false);

    private async Task SendAsync(string transmission, bool copilot)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(transmission)) return;
        InterruptTour();
        Append(copilot ? $"Copilot · {session.Pilot}" : session.Pilot, transmission.Trim(), Color.FromArgb(110, 214, 255));
        if (copilot && voiceEnabled.Checked) _ = SpeakAsync(transmission, copilot: true);
        RadioPhase previous = session.Phase;
        var previousAltitudeReadback = session.AltitudeReadback;
        var response = session.Receive(transmission);
        if (previousAltitudeReadback != session.AltitudeReadback) RefreshCopilotOptions();
        if (previous != session.Phase || !activeOperations.SequenceEqual(session.OperationalActions)) RefreshCopilotOptions();
        UpdatePhase();
        if (response.WeatherAirport is not { } airport)
        {
            if (previous == RadioPhase.Readback && session.Phase == RadioPhase.ClearanceAcknowledged &&
                GroundHandoff?.Invoke(response.Controller.Split(' ')[0], preferences.Current.AutoCopilot) is { } frequency)
            {
                string channel = AircraftRadios.Display(frequency);
                string spokenChannel = string.Join(" ", channel.Select(character => character == '.' ? "decimal" : character.ToString()));
                Reply(response.Controller, $"{session.Pilot}, readback correct. Contact Ground {channel} when ready.",
                    $"{session.Pilot}, readback correct. Contact Ground {spokenChannel} when ready.");
            }
            else Reply(response.Controller, response.Message);
            return;
        }
        if (weatherPending) { Append(response.Controller, "Ein Wetterabruf läuft bereits.", Color.Gold); return; }
        weatherPending = true;
        try
        {
            string metar = await weather.GetMetarAsync(airport, cancellation);
            if (IsDisposed) return;
            if (AtisReport.Compose(airport, metar) is { } report)
            {
                Append($"{airport} Wetter", metar, DeskTheme.Muted);
                Reply($"{airport} ATIS · Simulation", report);
            }
            else Reply($"{airport} Wetter", metar, "No METAR available.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (!IsDisposed) Append(response.Controller, "METAR derzeit nicht abrufbar.", Color.Gold);
        }
        finally { weatherPending = false; }
    }

    public async Task PreviewVoiceAsync(bool copilot)
    {
        StopVoice();
        using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellation, voiceInterrupt.Token);
        string sample = copilot
            ? "Berlin Ground, Lufthansa three zero zero, ready for departure, runway two four left."
            : "Lufthansa three zero zero, hold short runway 24L. Contact tower on 118.805 when advised.";
        await PlayRadioVoice(sample, copilot, token.Token);
    }

    private Task PlayRadioVoice(string text, bool copilot, CancellationToken token) =>
        voice.SpeakAsync(text, OutputDevice?.Invoke() ?? -1, token, copilot,
            speaker: copilot ? preferences.Current.CopilotSpeaker : preferences.Current.ControllerSpeaker,
            radioFilter: preferences.Current.RadioFilter,
            volume: (copilot ? preferences.Current.CopilotVolume : preferences.Current.ControllerVolume) / 100f);

    public FlightSituation FlightState => session.Situation;
    public bool DepartureCleared => session.DepartureCleared;
    public bool TakeoffCleared => session.TakeoffCleared;

    /// <summary>Sprachausgabe für Kabinen- und Cockpit-Ansagen der Crew.</summary>
    public async Task SpeakCrewAsync(string text, bool firstOfficer, bool german, CancellationToken request)
    {
        using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellation, tourInterrupt.Token, request);
        float volume = (firstOfficer ? preferences.Current.CopilotVolume : preferences.Current.ControllerVolume) / 100f;
        await voice.SpeakAsync(text, OutputDevice?.Invoke() ?? -1, token.Token, copilot: firstOfficer && !german, tour: german, volume: volume);
    }

    public async Task SpeakTourAsync(string text, CancellationToken request)
    {
        using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellation, tourInterrupt.Token, request);
        await voice.SpeakAsync(text, OutputDevice?.Invoke() ?? -1, token.Token, tour: true, volume: preferences.Current.TourVolume / 100f);
    }

    private void InterruptTour()
    {
        var previous = tourInterrupt;
        tourInterrupt = new CancellationTokenSource();
        previous.Cancel();
        previous.Dispose();
    }

    public void StopVoice()
    {
        InterruptTour();
        var previous = voiceInterrupt;
        voiceInterrupt = new CancellationTokenSource();
        previous.Cancel();
        previous.Dispose();
    }

    private void Reply(string controller, string message, string? spoken = null)
    {
        Append(controller, message, DeskTheme.Good);
        if (voiceEnabled.Checked) _ = SpeakAsync(spoken ?? message);
    }

    private async Task SpeakAsync(string message, bool copilot = false)
    {
        using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellation, voiceInterrupt.Token);
        try
        {
            voiceStatus.Text = "";
            await PlayRadioVoice(message, copilot, token.Token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!IsDisposed && !token.IsCancellationRequested) voiceStatus.Text = "Audio · " + error.GetBaseException().Message;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tourInterrupt.Cancel();
            tourInterrupt.Dispose();
            voiceInterrupt.Cancel();
            voiceInterrupt.Dispose();
            voice.Shutdown();
        }
        base.Dispose(disposing);
    }

    private void UpdatePhase()
    {
        string message = session.AltitudeReadback is { } pending
            ? $"Höhenfreigabe zurücklesen · {pending}"
            : session.NextAirborneCall switch
        {
            CopilotAction.CenterContact => "Nächster Funkschritt: Streckenflugstelle kontaktieren",
            CopilotAction.DepartureContact => "Nächster Funkschritt: Abflug und Höhe melden",
            CopilotAction.Descent => "Nächster Funkschritt: Sinkflug anfragen",
            CopilotAction.Approach => "Nächster Funkschritt: beim Anfluglotsen melden",
            CopilotAction.Landing => "Nächster Funkschritt: bei Pistensicht den Endanflug melden",
            CopilotAction.PositionReport => "Nächster Funkschritt: bei Bedarf Position und Höhe melden",
            _ when activeOperations.Contains(CopilotAction.Takeoff) => "Am Rollhalt · Startbereitschaft manuell melden",
            _ when activeOperations.Contains(CopilotAction.HoldingShort) => "Am Rollhalt · Position manuell bestätigen",
            _ when session.Airborne && !hasPlan => "Flugplan übernehmen, um den Streckenfunk zu starten",
            _ => session.Phase switch
            {
                RadioPhase.Ready => "Flugplan aktiv · bereit für Funkspruch",
                RadioPhase.Readback => "IFR-Freigabe erteilt · Readback ausstehend",
                RadioPhase.ClearanceAcknowledged => "IFR-Readback bestätigt",
                _ => ""
            }
        };
        if (phase.Text != message) phase.Text = message;
    }
    private readonly List<CompanionMessage> history = [];

    /// <summary>Die letzten Funkmeldungen für den zweiten Bildschirm.</summary>
    public IReadOnlyList<CompanionMessage> RecentMessages => history.Skip(Math.Max(0, history.Count - 30)).ToList();

    private void Append(string sender, string message, Color color)
    {
        history.Add(new CompanionMessage(DateTime.Now.ToString("HH:mm:ss"), sender, message));
        if (history.Count > 60) history.RemoveRange(0, history.Count - 60);
        log.SelectionStart = log.TextLength;
        log.SelectionColor = color;
        log.AppendText($"{DateTime.Now:HH:mm:ss}   {sender}\r\n");
        log.SelectionColor = log.ForeColor;
        log.AppendText(message + "\r\n\r\n");
        log.ScrollToCaret();
    }
}


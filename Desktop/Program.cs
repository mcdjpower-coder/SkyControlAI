using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Xml;
using SkyControl;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new FlightDesk());
    }
}

internal sealed class FlightDesk : Form
{
    private readonly Simulator simulator = new();
    private readonly RadioDesk radio;
    private readonly RadioPanel radioPanel;
    private readonly DeskDrawer drawer;
    private FlightPlan? currentPlan;
    private readonly FlightBoard overview;
    private readonly AirportDesk airportDesk;
    private readonly LogbookDesk logbook;
    private readonly ChecklistDesk checklists;
    private readonly TourDesk tours;
    private readonly CrewDesk crewDesk;
    private CompanionServer? companion;
    private readonly CopilotLights copilotLights = new();
    private readonly PreferencesStore preferences = new(GetSettingsPath());
    private readonly TextBox profileAlias = new() { Width = 255, AccessibleName = "Gespeicherter SimBrief-Name" };
    private readonly Label profileStatus = new() { AutoSize = true };
    private readonly ComboBox rules = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly CancellationTokenSource lifetime = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    private long nextOperationsRefresh;
    private readonly Label status = new() { AutoSize = true };
    private readonly Label position = new() { AutoSize = true };
    private readonly Label audio = new() { AutoSize = true };
    private readonly Label planStatus = new() { AutoSize = true };
    private readonly TextBox departure = new() { Width = 100, MaxLength = 4 };
    private readonly TextBox arrival = new() { Width = 100, MaxLength = 4 };
    private readonly TextBox callsign = new() { Width = 160, MaxLength = 12 };
    private readonly TextBox departureRunway = new() { Width = 100, MaxLength = 7, AccessibleName = "Startpiste" };
    private readonly TextBox arrivalRunway = new() { Width = 100, MaxLength = 7, AccessibleName = "Landepiste" };
    private readonly TextBox route = new() { Width = 500, Multiline = true, Height = 70 };
    private readonly TextBox alias = new() { Width = 225 };
    private readonly Button import = new() { Text = "SimBrief abrufen", AutoSize = true };

    public FlightDesk()
    {
        Text = "SkyControl AI";
        MinimumSize = new Size(875, 570);
        ClientSize = new Size(1040, 690);
        Font = DeskTheme.Ui(11);
        BackColor = DeskTheme.Canvas;
        ForeColor = DeskTheme.Text;

        var airports = LoadAirports();
        radio = new RadioDesk(lifetime.Token, airports, preferences) { Dock = DockStyle.Fill };
        var shell = new TableLayoutPanel {
            Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 2, GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 192));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var navigation = new HoloRail {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(9, 16, 8, 10),
            BackColor = DeskTheme.Rail, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true
        };
        navigation.Controls.Add(new CockpitMark { Margin = new Padding(0, 0, 0, 12) });
        shell.Controls.Add(navigation, 0, 0);
        shell.SetRowSpan(navigation, 2);

        var telemetry = new FlowLayoutPanel {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(19, 12, 12, 0),
            BackColor = DeskTheme.Surface, WrapContents = false
        };
        status.ForeColor = DeskTheme.Accent;
        position.ForeColor = DeskTheme.Muted;
        status.Margin = new Padding(0, 2, 20, 0);
        position.Margin = new Padding(0, 2, 0, 0);
        telemetry.Controls.AddRange([status, position]);
        var strip = new HoloStrip { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = DeskTheme.Surface, Padding = new Padding(0, 6, 10, 6) };
        var compactButton = new Button { Text = "Kompaktfunk", Dock = DockStyle.Right, Width = 132 };
        var drawerButton = new Button { Text = "Bedienfeld", Dock = DockStyle.Right, Width = 112 };
        DeskTheme.Button(compactButton);
        DeskTheme.Button(drawerButton);
        strip.Controls.Add(telemetry);
        strip.Controls.Add(drawerButton);
        strip.Controls.Add(compactButton);
        shell.Controls.Add(strip, 1, 0);

        var menu = new List<(Button Button, Control Page)>();
        var pages = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var planPage = Stack();
        var audioPage = Stack();
        var profilePage = Stack();
        var settingsPage = Stack();
        radioPanel = new RadioPanel(simulator) { Dock = DockStyle.Fill };
        radio.GroundHandoff = radioPanel.GroundHandoff;
        var voicePage = new VoiceDesk(preferences, radio.PreviewVoiceAsync) { Dock = DockStyle.Fill };
        tours = new TourDesk(radio.SpeakTourAsync) { Dock = DockStyle.Fill };
        crewDesk = new CrewDesk(airports, radio.SpeakCrewAsync) { Dock = DockStyle.Fill };
        crewDesk.ApplySettings(preferences.Current);
        radio.ReadyToDepart = () => crewDesk.ReadyForPushback;
        settingsPage.Controls.Add(Caption("Einstellungen", 24));
        var settingsError = Caption("", 10);
        var crewSwitch = new CheckBox { Text = "Kabinencrew aktiv", Checked = preferences.Current.CrewEnabled, AutoSize = true };
        var crewLanguage = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, AccessibleName = "Sprache der Crew-Ansagen" };
        crewLanguage.Items.AddRange(["Deutsch", "English"]);
        crewLanguage.SelectedIndex = preferences.Current.CrewEnglish ? 1 : 0;
        var autoCopilot = new CheckBox { Text = "Copilot erledigt Funk und Lichter selbst", Checked = preferences.Current.AutoCopilot, AutoSize = true };
        var atcInitiative = new CheckBox { Text = "ATC meldet sich selbst", Checked = preferences.Current.AtcInitiative, AutoSize = true };
        settingsPage.Controls.Add(Caption("Kabine und Crew", 14));
        settingsPage.Controls.Add(crewSwitch);
        settingsPage.Controls.Add(Row("Ansagensprache", crewLanguage));
        settingsPage.Controls.Add(Caption("Copilot", 14));
        settingsPage.Controls.Add(autoCopilot);
        settingsPage.Controls.Add(Caption("Wetter, Freigabe, Pushback (nach dem Boarding), Rollen, Erstkontakt, Sinkflug, Anflug und Final.\nDazu Navigations-, Beacon-, Roll-, Strobe- und Landelicht nach Flugphase.", 10));
        settingsPage.Controls.Add(Caption("ATC", 14));
        settingsPage.Controls.Add(atcInitiative);
        var trafficNotices = new CheckBox { Text = "MSFS-Verkehrshinweise", Checked = preferences.Current.TrafficAdvisories, AutoSize = true };
        settingsPage.Controls.Add(trafficNotices);
        settingsPage.Controls.Add(Caption("Wind und Piste, Pushback, Rollen, Rollhalt, Radarkontakt, Sinkflug, Anflug, Landefreigabe\nund Pistenverlassen, wenn Pilot und Copilot nicht selbst rufen.", 10));
        var companionSwitch = new CheckBox { Text = "Zweiter Bildschirm (nur dieser PC)", Checked = preferences.Current.CompanionEnabled, AutoSize = true };
        var companionLink = new TextBox { ReadOnly = true, Width = 560, AccessibleName = "Adresse des zweiten Bildschirms" };
        settingsPage.Controls.Add(Caption("Zweiter Bildschirm", 14));
        settingsPage.Controls.Add(companionSwitch);
        settingsPage.Controls.Add(companionLink);
        settingsPage.Controls.Add(Caption("Schreibgeschützte Statusseite mit Funkverkehr für einen zweiten Monitor an diesem PC. Der Link enthält ein Zugriffs-Token.", 10));
        settingsPage.Controls.Add(Caption("Weitere Einstellungen", 14));
        foreach (var (label, target) in new[] { ("Audio und PTT", (Control)audioPage), ("Stimmen", (Control)voicePage),
            ("SimBrief", (Control)profilePage), ("Funkgeräte und Cockpit", (Control)radioPanel) })
        {
            var shortcut = new Button { Text = label, AutoSize = true };
            DeskTheme.Button(shortcut);
            shortcut.Click += (_, _) => ShowPage(target);
            settingsPage.Controls.Add(shortcut);
        }
        settingsPage.Controls.Add(settingsError);
        void SaveSettings()
        {
            bool saved = preferences.Update(current => current with {
                CrewEnabled = crewSwitch.Checked, CrewEnglish = crewLanguage.SelectedIndex == 1, AutoCopilot = autoCopilot.Checked, AtcInitiative = atcInitiative.Checked,
                TrafficAdvisories = trafficNotices.Checked, CompanionEnabled = companionSwitch.Checked
            });
            settingsError.Text = preferences.Error ?? "";
            if (saved) crewDesk.ApplySettings(preferences.Current);
            ApplyCompanion();
        }
        void ApplyCompanion()
        {
            if (!companionSwitch.Checked)
            {
                StopCompanion();
                companionLink.Text = "";
                return;
            }
            if (companion is not null) return;
            StopCompanion();
            try
            {
                companion = new CompanionServer();
                companion.Start();
                companionLink.Text = $"http://127.0.0.1:{companion.Port}/?t={companion.Token}";
            }
            catch (SocketException error)
            {
                StopCompanion();
                companionLink.Text = "Zweiter Bildschirm nicht verfügbar: " + error.Message;
            }
        }
        crewSwitch.CheckedChanged += (_, _) => SaveSettings();
        crewLanguage.SelectedIndexChanged += (_, _) => SaveSettings();
        autoCopilot.CheckedChanged += (_, _) => SaveSettings();
        atcInitiative.CheckedChanged += (_, _) => SaveSettings();
        trafficNotices.CheckedChanged += (_, _) => SaveSettings();
        companionSwitch.CheckedChanged += (_, _) => SaveSettings();
        ApplyCompanion();
        airportDesk = new AirportDesk(airports, lifetime.Token) { Dock = DockStyle.Fill };
        logbook = new LogbookDesk(Path.Combine(Path.GetDirectoryName(GetSettingsPath())!, "flights.jsonl")) { Dock = DockStyle.Fill };
        checklists = new ChecklistDesk(radio.SpeakCrewAsync, lifetime.Token, preferences) { Dock = DockStyle.Fill };
        overview = new FlightBoard(airports, () => ShowPage(planPage), () => ShowPage(radio)) { Dock = DockStyle.Fill };
        pages.Controls.AddRange([overview, radio, crewDesk, radioPanel, planPage, airportDesk, tours, logbook, checklists, audioPage, voicePage, profilePage, settingsPage]);
        shell.Controls.Add(pages, 1, 1);
        Controls.Add(shell);

        var screens = new[] { (Title: "Flugübersicht", Page: (Control)overview), (Title: "Funkzentrale", Page: (Control)radio), (Title: "Funkgeräte", Page: (Control)radioPanel), (Title: "Kabine und Crew", Page: (Control)crewDesk),
            (Title: "Flugplanung", Page: (Control)planPage), (Title: "Flughäfen", Page: (Control)airportDesk),
            (Title: "Rundflüge", Page: (Control)tours), (Title: "Logbuch", Page: (Control)logbook), (Title: "Checklisten", Page: (Control)checklists), (Title: "Einstellungen", Page: (Control)settingsPage), (Title: "Audio und PTT", Page: (Control)audioPage),
            (Title: "Stimmen", Page: (Control)voicePage), (Title: "SimBrief", Page: (Control)profilePage) };

        foreach (var screen in screens)
        {
            if (screen.Page == overview || screen.Page == settingsPage)
            {
                var group = DeskTheme.Label(screen.Page == overview ? "Flugbetrieb" : "Einstellungen", 9, false, DeskTheme.Muted);
                group.Margin = new Padding(10, 12, 0, 6);
                navigation.Controls.Add(group);
            }
            string glyph = screen.Title switch
            {
                "Flugübersicht" => "\uE774", "Funkzentrale" => "\uE95B", "Funkgeräte" => "\uE701", "Flugplanung" => "\uE8F1",
                "Flughäfen" => "\uE709", "Rundflüge" => "\uE128", "Logbuch" => "\uE7BC",
                "Audio und PTT" => "\uE7F5", "Stimmen" => "\uE767", "Kabine und Crew" => "\uE716", _ => "\uE713"
            };
            var item = new NavigationButton(glyph) {
                Text = screen.Title, TextAlign = ContentAlignment.MiddleLeft, Width = 174, Height = 36, Margin = new Padding(0, 0, 0, 4)
            };
            item.Click += (_, _) => ShowPage(screen.Page);
            menu.Add((item, screen.Page));
            navigation.Controls.Add(item);
        }
        void ShowPage(Control page)
        {
            foreach (var entry in menu)
            {
                bool current = entry.Page == page;
                entry.Page.Visible = current;
                DeskTheme.Navigation(entry.Button, current);
                entry.Button.Padding = new Padding(38, 0, 4, 0);
                entry.Button.AccessibleDescription = current ? "Aktive Ansicht" : null;
            }
            page.BringToFront();
            if (drawer is { Visible: true }) drawer.BringToFront();
        }

        Control previousPage = overview;
        bool compact = false;
        Rectangle regularBounds = Bounds;
        compactButton.Click += (_, _) =>
        {
            compact = !compact;
            if (compact)
            {
                previousPage = menu.FirstOrDefault(entry => entry.Page.Visible).Page ?? overview;
                if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                regularBounds = Bounds;
                navigation.Hide();
                shell.ColumnStyles[0].Width = 0;
                position.Hide();
                MinimumSize = new Size(635, 475);
                radio.SetCompact(true);
                ShowPage(radio);
                Size = new Size(682, 485);
                compactButton.Text = "Vollansicht";
            }
            else
            {
                MinimumSize = new Size(875, 570);
                navigation.Show();
                shell.ColumnStyles[0].Width = 192;
                position.Visible = strip.Width >= 760;
                radio.SetCompact(false);
                Bounds = regularBounds;
                ShowPage(previousPage);
                compactButton.Text = "Kompaktfunk";
            }
        };

        drawer = new DeskDrawer(preferences, () => ShowDrawer(false),
            ("Funkgeräte öffnen", () => OpenFromDrawer(radioPanel)),
            ("Audio und PTT öffnen", () => OpenFromDrawer(audioPage)),
            ("Stimmen öffnen", () => OpenFromDrawer(voicePage)),
            ("Flugplanung öffnen", () => OpenFromDrawer(planPage))) { Visible = false };
        pages.Controls.Add(drawer);
        pages.Resize += (_, _) => PositionDrawer();
        drawerButton.Click += (_, _) => ShowDrawer(!drawer.Visible);
        strip.Resize += (_, _) => position.Visible = !compact && strip.Width >= 760;
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (!drawer.Visible || e.KeyCode != Keys.Escape) return;
            e.SuppressKeyPress = true;
            ShowDrawer(false);
        };

        void ShowDrawer(bool show)
        {
            if (drawer is not { } panel) return;
            panel.Visible = show;
            drawerButton.Text = show ? "Schließen" : "Bedienfeld";
            if (!show) return;
            PositionDrawer();
            panel.BringToFront();
        }

        void PositionDrawer() => drawer.SetBounds(Math.Max(0, pages.ClientSize.Width - drawer.Width - 10), 8,
            drawer.Width, Math.Max(0, pages.ClientSize.Height - 16));

        void OpenFromDrawer(Control page)
        {
            ShowDrawer(false);
            if (compact) compactButton.PerformClick();
            ShowPage(page);
        }

        var microphone = new MicrophoneCheck(preferences);
        microphone.SimulatorTransmission += radio.SendAsync;
        microphone.RecordingStarting += radio.StopVoice;
        radio.OutputDevice = () => microphone.OutputDevice;
        Deactivate += (_, _) => microphone.Release();
        audio.ForeColor = DeskTheme.Muted;
        audioPage.Controls.AddRange([DeskTheme.Label("Audio und Push-to-Talk", 24, true), audio, microphone]);
        DeskTheme.StyleFields(audioPage);

        rules.Items.AddRange(["IFR", "VFR"]);
        rules.SelectedIndex = 0;
        var save = new Button { Text = "Flugplan übernehmen", AutoSize = true };
        save.Click += (_, _) =>
        {
            try { ShowPlan(new FlightPlan(departure.Text, arrival.Text, callsign.Text, route.Text, departureRunway.Text, arrivalRunway.Text,
                MatchesCurrentRoute() ? currentPlan!.Fixes : null,
                MatchesCurrentRoute() ? currentPlan!.CruiseAltitudeFeet : null)); ShowPage(radio); }
            catch (FormatException error) { planStatus.Text = error.Message; }
        };
        departure.AccessibleName = "Abflug";
        arrival.AccessibleName = "Ankunft";
        callsign.AccessibleName = "Rufzeichen";
        route.AccessibleName = "Route";
        alias.AccessibleName = "Navigraph-Alias";
        rules.AccessibleName = "Flugregeln";

        var planFields = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        planFields.Controls.AddRange([Field("Abflug", departure), Field("Ankunft", arrival), Field("Rufzeichen", callsign), Field("Flugregeln", rules)]);
        planPage.Controls.AddRange([
            DeskTheme.Label("Flugplanung", 24, true), planFields,
            Row(Field("Startpiste", departureRunway), Field("Landepiste", arrivalRunway)), Field("Route", route), save,
            DeskTheme.Label("SimBrief", 15, true), Row(Field("Navigraph-Alias", alias), import), planStatus
        ]);
        DeskTheme.StyleFields(planPage);
        DeskTheme.Button(save, primary: true);
        alias.Text = profileAlias.Text = preferences.Current.SimBriefAlias;
        alias.TextChanged += (_, _) => { if (profileAlias.Text != alias.Text) profileAlias.Text = alias.Text; };
        profileAlias.TextChanged += (_, _) => { if (alias.Text != profileAlias.Text) alias.Text = profileAlias.Text; };
        alias.Validated += (_, _) => SaveAlias();
        profileAlias.Validated += (_, _) => SaveAlias();
        var saveAlias = new Button { Text = "SimBrief-Name speichern", AutoSize = true };
        saveAlias.Click += (_, _) => SaveAlias(showConfirmation: true);
        var openPlan = new Button { Text = "Zur Flugplanung", AutoSize = true };
        openPlan.Click += (_, _) => ShowPage(planPage);
        profileStatus.Text = preferences.Error ?? "";
        profilePage.Controls.AddRange([
            DeskTheme.Label("SimBrief", 24, true), Field("Navigraph-Alias", profileAlias),
            Row(saveAlias, openPlan), profileStatus
        ]);
        DeskTheme.StyleFields(profilePage);
        DeskTheme.Button(saveAlias, primary: true);
        ShowPage(overview);


        import.Click += async (_, _) => await ImportPlan();
        timer.Tick += (_, _) => RefreshSimulator();
        Shown += (_, _) =>
        {
            audio.Text = $"Windows-Audio · {waveInGetNumDevs()} Aufnahme- und {waveOutGetNumDevs()} Wiedergabegeräte";
            RefreshSimulator();
            timer.Start();
        };
    }

    private async Task ImportPlan()
    {
        SaveAlias();
        import.Enabled = false;
        planStatus.Text = "Lade SimBrief-Flugplan …";
        try { ShowPlan(await SimBrief.FetchAsync(alias.Text, lifetime.Token)); }
        catch (Exception e) when (e is ArgumentException or HttpRequestException or OperationCanceledException
            or IOException or InvalidDataException or XmlException or FormatException)
        {
            if (!IsDisposed) planStatus.Text = "SimBrief · " + e.Message;
        }
        finally { if (!IsDisposed) import.Enabled = true; }
    }

    private bool MatchesCurrentRoute() =>
        currentPlan is { } existing &&
        existing.Departure.Equals(departure.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
        existing.Arrival.Equals(arrival.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
        existing.Route.Equals(route.Text.Trim(), StringComparison.OrdinalIgnoreCase);

    private void ShowPlan(FlightPlan plan)
    {
        if (IsDisposed) return;
        currentPlan = plan;
        departure.Text = plan.Departure;
        arrival.Text = plan.Arrival;
        callsign.Text = plan.Callsign;
        route.Text = plan.Route;
        departureRunway.Text = plan.DepartureRunway ?? "";
        arrivalRunway.Text = plan.ArrivalRunway ?? "";
        var flightRules = rules.SelectedIndex == 1 ? FlightRules.Vfr : FlightRules.Ifr;
        radio.SetPlan(plan, flightRules);
        radioPanel.SetPlan(plan);
        copilotLights.Reset();
        crewDesk.SetPlan(plan);
        overview.SetPlan(plan, flightRules);
        airportDesk.SetAirport(plan.Departure);
        logbook.SetPlan(plan, flightRules);
        planStatus.Text = $"{plan.Callsign} · {plan.Departure} → {plan.Arrival}";
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DeskTheme.DarkTitleBar(Handle);
    }

    /// <summary>Der Copilot schaltet die Beleuchtung bei Phasenwechseln; manuelle Änderungen dazwischen bleiben stehen.</summary>
    private void ApplyCopilotLights()
    {
        if (!preferences.Current.AutoCopilot) { copilotLights.Reset(); return; }
        var change = copilotLights.Update(radio.FlightState, simulator.Position, radio.DepartureCleared, radio.TakeoffCleared, DateTimeOffset.UtcNow);
        if (change is null) return;
        bool[] wanted = [change.Navigation, change.Beacon, change.Taxi, change.Strobe];
        try
        {
            for (int light = 0; light < wanted.Length; light++)
                if (simulator.LightStates[light] is { } current && current != wanted[light]) simulator.SetAuxiliaryLight(light, wanted[light]);
            if (simulator.Radios?.LandingLights is { } landing && landing != change.Landing) simulator.SetLandingLights(change.Landing);
        }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
    }

    private void StopCompanion()
    {
        companion?.Dispose();
        companion = null;
    }

    private void PublishCompanion()
    {
        if (companion is null) return;
        var motion = simulator.Position?.Motion;
        companion.Publish(new CompanionSnapshot(
            currentPlan?.Callsign ?? "", currentPlan?.Departure ?? "", currentPlan?.Arrival ?? "",
            CompanionSnapshot.StageName(radio.FlightState.Stage),
            simulator.Position?.AltitudeFeet, motion?.GroundSpeedKt, motion?.HeadingTrue, motion?.VerticalSpeedFpm,
            crewDesk.BoardingSummary, radio.RecentMessages));
    }

    private void RefreshSimulator()
    {
        simulator.Poll();
        overview.UpdateAircraft(simulator.Position);
        long now = Environment.TickCount64;
        if (now < nextOperationsRefresh) return;
        nextOperationsRefresh = now + 500;
        radio.UpdateAircraft(simulator.Position);
        if (preferences.Current.TrafficAdvisories) radio.UpdateTraffic(simulator.Position, simulator.NearbyTraffic);
        ApplyCopilotLights();
        radioPanel.UpdateState(simulator.Radios);
        drawer.UpdateRadios(simulator.Radios);
        radio.UpdateRadios(simulator.Radios);
        logbook.UpdateAircraft(simulator.Position);
        checklists.UpdateAircraft(simulator.Position, radio.FlightState.Stage, radio.TakeoffCleared);
        tours.UpdateAircraft(simulator.Position);
        crewDesk.UpdateAircraft(simulator.Position, radio.FlightState);
        PublishCompanion();
        status.Text = simulator.Status;
        position.Text = simulator.Position is { } p
            ? $"{p.AltitudeFeet:F0} ft · {p.Motion?.GroundSpeedKt:F0} kt · HDG {p.Motion?.HeadingTrue:000}°"
            : "Keine Live-Position";
    }

    private void SaveAlias(bool showConfirmation = false)
    {
        bool saved = preferences.Update(current => current with { SimBriefAlias = alias.Text.Trim() });
        if (!saved) profileStatus.Text = preferences.Error;
        else if (showConfirmation) profileStatus.Text = "SimBrief-Name gespeichert.";
    }

    private static string GetSettingsPath()
    {
        string? installedProfile = Environment.GetEnvironmentVariable("SKYCONTROL_PROFILE_DIR");
        if (Path.IsPathFullyQualified(installedProfile ?? ""))
            return Path.Combine(installedProfile!, "preferences.json");
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Desktop", "Desktop.csproj")))
                return Path.Combine(directory.FullName, "Profile", "preferences.json");
        }
        return Path.Combine(AppContext.BaseDirectory, "Profile", "preferences.json");
    }

    private static AirportDirectory? LoadAirports()
    {
        try { return new AirportDirectory(Path.Combine(AppContext.BaseDirectory, "Data")); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Microsoft.VisualBasic.FileIO.MalformedLineException)
        {
            return null;
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        SaveAlias();
        logbook.Complete();
        timer.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
        simulator.Dispose();
        StopCompanion();
        base.OnFormClosed(e);
    }

    private static Control Field(string label, Control input)
    {
        var group = new FlowLayoutPanel {
            AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Margin = new Padding(0, 0, 12, 9)
        };
        input.Margin = Padding.Empty;
        group.Controls.AddRange([DeskTheme.Label(label, 10, false, DeskTheme.Muted), input]);
        return group;
    }

    private static FlowLayoutPanel Stack() => new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
        AutoScroll = true, Padding = new Padding(22, 18, 20, 18)
    };

    private static Label Caption(string text, float size) => new() {
        AutoSize = true, Text = text, Font = DeskTheme.Ui(size), Margin = new Padding(3, 10, 3, 4)
    };

    private static FlowLayoutPanel Row(params object[] items)
    {
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        foreach (var item in items)
            row.Controls.Add(item is Control control ? control : Caption((string)item, 10));
        return row;
    }

    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
}


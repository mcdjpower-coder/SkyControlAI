using SkyControl;

internal sealed class TourDesk : UserControl
{
    private readonly TourSession session = new();
    private AircraftPosition? aircraft;
    private readonly Func<string, CancellationToken, Task> speak;
    private readonly ComboBox catalog = new() { Width = 280, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Rundflug auswählen" };
    private readonly Button start = new() { Text = "Tour starten", AutoSize = true };
    private readonly Button skip = new() { Text = "Etappe überspringen", AutoSize = true, Enabled = false };
    private readonly Button repeat = new() { Text = "Ansage anhören", AutoSize = true, Enabled = false };
    private readonly CheckBox audio = new() { Text = "Automatische Ansagen", Checked = true, AutoSize = true };
    private readonly Label guidance = DeskTheme.Label("", 11, true);
    private readonly Label feedback = DeskTheme.Label("", 10, false, DeskTheme.Muted);
    private readonly ListView legs = DeskTable.Create("Touretappen", ("Sehenswürdigkeit", 235), ("Entfernung", 125), ("Peilung", 105), ("Etappe", 130));
    private readonly TextBox text = new() { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill, AccessibleName = "Touransage", ScrollBars = ScrollBars.Vertical };
    private CancellationTokenSource? announcement;
    private TourStop? lastNarration;
    private int displayedSelection = -1;

    public TourDesk(Func<string, CancellationToken, Task> speak)
    {
        this.speak = speak;
        var grid = DeskTable.Page(50, 46, 40, -1, 36, 95, 47);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        actions.Controls.AddRange([catalog, start, skip]);
        var playback = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        playback.Controls.AddRange([repeat, audio, feedback]);
        grid.Controls.Add(DeskTheme.Label("Rundflüge", 24, true), 0, 0);
        grid.Controls.Add(actions, 0, 1);
        grid.Controls.Add(guidance, 0, 2);
        grid.Controls.Add(legs, 0, 3);
        grid.Controls.Add(DeskTheme.Label("Touransage", 10, true, DeskTheme.Muted), 0, 4);
        grid.Controls.Add(text, 0, 5);
        grid.Controls.Add(playback, 0, 6);
        Controls.Add(grid);

        foreach (var tour in TourCatalog.All) catalog.Items.Add(tour);
        catalog.SelectedIndexChanged += (_, _) =>
        {
            CancelAnnouncement();
            lastNarration = null;
            displayedSelection = -1;
            text.Clear();
            feedback.Text = "";
            UpdateView();
        };
        start.Click += (_, _) =>
        {
            CancelAnnouncement();
            if (session.Active) session.Stop();
            else if (catalog.SelectedItem is FlightTour tour)
            {
                session.Start(tour);
                lastNarration = null;
                text.Clear();
            }
            feedback.Text = "";
            UpdateView(force: true);
        };
        skip.Click += (_, _) => { session.Skip(); UpdateView(force: true); };
        repeat.Click += async (_, _) =>
        {
            if ((SelectedStop() ?? lastNarration) is { } stop) await Announce(stop);
        };
        legs.SelectedIndexChanged += (_, _) =>
        {
            displayedSelection = SelectedIndex();
            if (SelectedStop() is { } stop) text.Text = stop.Narration;
            repeat.Enabled = SelectedStop() is not null || lastNarration is not null;
        };
        audio.CheckedChanged += (_, _) => { if (!audio.Checked) CancelAnnouncement(); };
        DeskTheme.StyleFields(grid);
        DeskTheme.Button(start, primary: true);
        catalog.SelectedIndex = 0;
    }

    public void UpdateAircraft(AircraftPosition? position)
    {
        if (aircraft == position) return;
        aircraft = position;
        if (session.Observe(aircraft) is { } stop)
        {
            lastNarration = stop;
            displayedSelection = -1;
            if (legs.SelectedItems.Count > 0) legs.SelectedItems[0].Selected = false;
            text.Text = stop.Narration;
            feedback.Text = $"Etappe erreicht: {stop.Name}";
            if (audio.Checked) _ = Announce(stop);
        }
        UpdateView();
    }

    private void UpdateView(bool force = false)
    {
        if (catalog.SelectedItem is not FlightTour tour) return;
        int next = session.Tour == tour ? session.NextIndex : 0;
        bool completed = next >= tour.Stops.Count;
        catalog.Enabled = !session.Active;
        skip.Enabled = session.Active;
        start.Text = session.Active ? "Tour beenden" : completed ? "Erneut starten" : "Tour starten";
        string current = completed ? "Tour abgeschlossen"
            : session.Active ? $"Nächste Etappe: {tour.Stops[next].Name}" : $"Vorgeschlagener Start: {tour.SuggestedAirport}";
        if (session.Active && aircraft?.Motion is { OnGround: true }) current += " · Ansagen starten in der Luft";
        if (guidance.Text != current) guidance.Text = current;
        bool rebuild = force || legs.Items.Count != tour.Stops.Count || !Equals(legs.Tag, tour);
        int selection = displayedSelection;
        if (rebuild)
        {
            legs.BeginUpdate();
            legs.Items.Clear();
            legs.Tag = tour;
            foreach (var stop in tour.Stops) legs.Items.Add(new ListViewItem([stop.Name, "", "", ""]));
        }

        for (int i = 0; i < tour.Stops.Count; i++)
        {
            var stop = tour.Stops[i];
            string distance = aircraft is null ? "—" : $"{AirportDirectory.DistanceNm(aircraft.Latitude, aircraft.Longitude, stop.Latitude, stop.Longitude):F1} NM";
            string bearing = aircraft is null ? "—" : $"{TourSession.Bearing(aircraft.Latitude, aircraft.Longitude, stop.Latitude, stop.Longitude):000}° wahr";
            string stage = i < next ? "Abgehakt" : i == next && session.Active ? "Als Nächstes" : "Offen";
            SetCell(legs.Items[i].SubItems[1], distance);
            SetCell(legs.Items[i].SubItems[2], bearing);
            SetCell(legs.Items[i].SubItems[3], stage);
        }

        if (rebuild)
        {
            if (selection >= 0 && selection < legs.Items.Count) legs.Items[selection].Selected = true;
            legs.EndUpdate();
        }
        repeat.Enabled = SelectedStop() is not null || lastNarration is not null;
    }

    private static void SetCell(ListViewItem.ListViewSubItem cell, string value)
    {
        if (cell.Text != value) cell.Text = value;
    }

    private int SelectedIndex() => legs.SelectedIndices.Count > 0 ? legs.SelectedIndices[0] : -1;
    private TourStop? SelectedStop() => SelectedIndex() is var index && index >= 0 && catalog.SelectedItem is FlightTour tour
        ? tour.Stops[index] : null;

    private async Task Announce(TourStop stop)
    {
        CancelAnnouncement();
        var source = announcement = new CancellationTokenSource();
        text.Text = stop.Narration;
        feedback.Text = stop.Name;
        try { await speak(stop.Narration, source.Token); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!IsDisposed && announcement == source) feedback.Text = "Ansage · " + error.GetBaseException().Message;
        }
        finally
        {
            if (announcement == source) announcement = null;
            source.Dispose();
        }
    }

    private void CancelAnnouncement() => announcement?.Cancel();

    protected override void Dispose(bool disposing)
    {
        if (disposing) CancelAnnouncement();
        base.Dispose(disposing);
    }
}


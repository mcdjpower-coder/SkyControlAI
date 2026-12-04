using System.Text.Json;
using SkyControl;

internal sealed class AirportDesk : UserControl
{
    private readonly AirportDirectory? airports;
    private readonly CancellationToken lifetime;
    private readonly WeatherClient weather = new();
    private readonly TextBox code = new() { Width = 110, MaxLength = 4, CharacterCasing = CharacterCasing.Upper, AccessibleName = "ICAO-Code" };
    private readonly Label detail = DeskTheme.Label("", 13, true);
    private readonly ListView rows = DeskTable.Create("Pisten", ("Piste", 125), ("Kurs (wahr)", 160), ("Länge", 145));
    private readonly TextBox metar = new() { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill, AccessibleName = "METAR" };
    private readonly Button fetch = new() { Text = "Wetter abrufen", AutoSize = true, Enabled = false };
    private readonly TextBox taf = new() { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill, AccessibleName = "TAF", ScrollBars = ScrollBars.Vertical };
    private string? station;

    public AirportDesk(AirportDirectory? airports, CancellationToken lifetime)
    {
        this.airports = airports;
        this.lifetime = lifetime;
        var grid = DeskTable.Page(50, 48, 39, -1, 27, 58, 27, 70);
        var header = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var show = new Button { Text = "Anzeigen", AutoSize = true };
        header.Controls.AddRange([DeskTheme.Label("ICAO", 10, false, DeskTheme.Muted), code, show, fetch]);
        grid.Controls.Add(DeskTheme.Label("Flughäfen", 24, true), 0, 0);
        grid.Controls.Add(header, 0, 1);
        grid.Controls.Add(detail, 0, 2);
        grid.Controls.Add(rows, 0, 3);
        grid.Controls.Add(DeskTheme.Label("METAR", 10, true, DeskTheme.Muted), 0, 4);
        grid.Controls.Add(metar, 0, 5);
        grid.Controls.Add(DeskTheme.Label("TAF", 10, true, DeskTheme.Muted), 0, 6);
        grid.Controls.Add(taf, 0, 7);
        Controls.Add(grid);
        show.Click += (_, _) => ShowAirport();
        fetch.Click += async (_, _) => await FetchWeather();
        code.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ShowAirport(); } };
        DeskTheme.StyleFields(grid);
        DeskTheme.Button(show, primary: true);
    }

    public void SetAirport(string icao)
    {
        code.Text = icao;
        ShowAirport();
    }

    private void ShowAirport()
    {
        rows.Items.Clear();
        metar.Clear();
        taf.Clear();
        station = airports?.Find(code.Text.Trim())?.Code;
        fetch.Enabled = station is not null;
        if (station is not { } icao || airports?.Find(icao) is not { } airport)
        {
            detail.Text = "ICAO-Code eingeben oder Flugplan laden.";
            if (code.Text.Length > 0) detail.Text = $"Flughafen {code.Text} ist in der lokalen Datenbank nicht vorhanden.";
            return;
        }

        detail.Text = $"{airport.Code}  ·  {airport.Name}";
        foreach (var end in airports.Runways(icao).OrderBy(end => end.Designator))
            rows.Items.Add(new ListViewItem([end.Designator, $"{end.Heading:000}°", $"{end.LengthFeet:N0} ft"]));
    }

    private async Task FetchWeather()
    {
        if (station is not { } requested) return;
        fetch.Enabled = false;
        metar.Text = $"METAR für {requested} wird geladen …";
        taf.Text = "TAF wird geladen …";
        try
        {
            string weatherReport = await weather.GetMetarAsync(requested, lifetime);
            if (!IsDisposed && station == requested) metar.Text = weatherReport;
            string forecast = await weather.GetTafAsync(requested, lifetime);
            if (!IsDisposed && station == requested) taf.Text = forecast;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException)
        {
            if (!IsDisposed && station == requested)
            {
                if (metar.Text.EndsWith("…")) metar.Text = "METAR derzeit nicht abrufbar.";
                taf.Text = "TAF derzeit nicht abrufbar.";
            }
        }
        finally { if (!IsDisposed && station == requested) fetch.Enabled = true; }
    }
}

internal sealed class LogbookDesk : UserControl
{
    private readonly FlightLogbook store;
    private readonly FlightRecorder recorder = new();
    private readonly Queue<LoggedFlight> pending = new();
    private readonly Label status = DeskTheme.Label("", 10, false, DeskTheme.Muted);
    private readonly ListView entries = DeskTable.Create("Gespeicherte Flüge", ("Datum", 125), ("Rufzeichen", 115),
        ("Geplante Strecke", 145), ("Luftzeit", 95), ("Distanz", 95), ("Landerate", 95), ("Status", 110));
    private readonly Button finish = new() { Text = "Flug abschließen", AutoSize = true, Enabled = false };

    public LogbookDesk(string path)
    {
        store = new FlightLogbook(path);
        var grid = DeskTable.Page(52, 48, -1);
        var commands = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        commands.Controls.AddRange([finish, status]);
        grid.Controls.Add(DeskTheme.Label("Logbuch", 24, true), 0, 0);
        grid.Controls.Add(commands, 0, 1);
        grid.Controls.Add(entries, 0, 2);
        Controls.Add(grid);
        finish.Click += (_, _) => Complete();
        DeskTheme.Button(finish, primary: true);
        Reload();
    }

    public void SetPlan(FlightPlan plan, FlightRules rules)
    {
        if (recorder.Active) return;
        recorder.SetPlan(plan, rules);
    }

    public void UpdateAircraft(AircraftPosition? sample)
    {
        if (recorder.Observe(sample, DateTimeOffset.Now) is { } entry)
        {
            pending.Enqueue(entry);
            SavePending();
        }
        finish.Enabled = recorder.Active || pending.Count > 0;
        if (recorder.Active && pending.Count == 0) status.Text = "Flug wird aufgezeichnet";
    }

    public void Complete()
    {
        if (recorder.Finish(DateTimeOffset.Now) is { } entry) pending.Enqueue(entry);
        SavePending();
        finish.Enabled = pending.Count > 0;
    }

    private void SavePending()
    {
        if (pending.Count == 0) return;
        try
        {
            while (pending.TryPeek(out var entry))
            {
                store.Append(entry);
                pending.Dequeue();
            }
            Reload();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Text = "Speichern fehlgeschlagen · Flug abschließen erneut wählen.";
        }
    }

    private void Reload()
    {
        entries.Items.Clear();
        try
        {
            var all = store.Read();
            foreach (var flight in all)
                entries.Items.Add(new ListViewItem([
                    flight.Ended.ToLocalTime().ToString("dd.MM.yyyy"), flight.Callsign, $"{flight.Departure} → {flight.Arrival}",
                    $"{(int)flight.AirTime.TotalHours}:{flight.AirTime.Minutes:00}", $"{flight.DistanceNm:F0} NM",
                    flight.LandingRateFpm is { } rate ? $"{rate} ft/min · {LandingGrade.Describe(rate)}" : "—",
                    flight.Landed ? "Gelandet" : "Beendet"
                ]));
            status.Text = all.Count == 0 ? "Aufzeichnung beginnt mit Live-Telemetrie in der Luft." : $"{all.Count} gespeicherte Flüge";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            status.Text = "Logbuch nicht lesbar.";
        }
    }
}

internal static class DeskTable
{
    public static TableLayoutPanel Page(params int[] heights)
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 18, 22, 20), ColumnCount = 1,
            RowCount = heights.Length, GrowStyle = TableLayoutPanelGrowStyle.FixedSize };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in heights)
            grid.RowStyles.Add(height < 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
        return grid;
    }

    public static ListView Create(string label, params (string Caption, int Width)[] columns)
    {
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable, BackColor = DeskTheme.Field, ForeColor = DeskTheme.Text,
            BorderStyle = BorderStyle.FixedSingle, AccessibleName = label };
        foreach (var column in columns) list.Columns.Add(column.Caption, column.Width);
        return list;
    }
}


using System.Runtime.InteropServices;
using SkyControl;

internal sealed class RadioPanel : UserControl
{
    private sealed record Row(Label Active, Label Standby, TextBox Entry, Button Set, Button Swap, int Number);
    private readonly Row[] radios;
    private readonly Simulator simulator;
    private readonly StationDirectory stations = new(Path.Combine(AppContext.BaseDirectory, "Data", "airport-frequencies.csv"));
    private readonly ComboBox stationList = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 350,
        AccessibleName = "Stationsfrequenzen am Abflug- und Zielflughafen" };
    private readonly Button tuneStation = new() { Text = "COM1 Standby setzen", AutoSize = true, Enabled = false };
    private readonly Label status = DeskTheme.Label("Warte auf MSFS-Funkdaten", 10, false, DeskTheme.Muted);
    private readonly Label lightState = DeskTheme.Label("Landescheinwerfer · Status unbekannt", 11);
    private readonly Button lightsOn = new() { Text = "Einschalten", AutoSize = true, Enabled = false };
    private readonly Button lightsOff = new() { Text = "Ausschalten", AutoSize = true, Enabled = false };
    private bool hadRadio;
    private readonly Button[] auxiliaryLights = new Button[Simulator.AuxiliaryLights.Length];
    private Func<bool>? awaitingConfirmation;
    private DateTimeOffset confirmationDeadline;

    public RadioPanel(Simulator simulator)
    {
        this.simulator = simulator;
        radios = [NewRow(1), NewRow(2)];
        var grid = DeskTable.Page(52, 30, 55, 55, 42, 38, 50, 50, 38, 44, -1);
        grid.Controls.Add(DeskTheme.Label("Funkgeräte", 24, true), 0, 0);
        var captions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        foreach (var item in new[] { ("Gerät", 65), ("Aktiv", 98), ("Standby", 98), ("Kanal setzen", 150) })
        {
            var label = DeskTheme.Label(item.Item1, 9, true, DeskTheme.Muted);
            label.AutoSize = false;
            label.Width = item.Item2 + 6;
            label.Height = 24;
            captions.Controls.Add(label);
        }
        grid.Controls.Add(captions, 0, 1);
        for (int i = 0; i < radios.Length; i++)
        {
            var radio = radios[i];
            var line = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = DeskTheme.Surface };
            var name = DeskTheme.Label($"COM{radio.Number}", 12, true, DeskTheme.Accent);
            name.AutoSize = false;
            name.Width = 65;
            line.Controls.AddRange([name, radio.Active, radio.Standby, radio.Entry, radio.Set, radio.Swap]);
            grid.Controls.Add(line, 0, i + 2);
            radio.Set.Click += (_, _) =>
            {
                if (!AircraftRadios.TryParseChannel(radio.Entry.Text, out uint hz))
                {
                    status.Text = "Gültigen COM-Kanal eingeben, zum Beispiel 121.805.";
                    return;
                }
                Send(() => simulator.SetStandby(radio.Number, hz), () => CurrentRadio(radio.Number)?.StandbyHz == hz);
            };
            radio.Swap.Click += (_, _) =>
            {
                if (CurrentRadio(radio.Number) is not { } before) return;
                Send(() => simulator.SwapRadio(radio.Number),
                    () => CurrentRadio(radio.Number) is { } after &&
                        after.ActiveHz == before.StandbyHz && after.StandbyHz == before.ActiveHz);
            };
        }
        grid.Controls.Add(status, 0, 4);
        grid.Controls.Add(DeskTheme.Label("Copilot · Cockpitaufgaben", 15, true), 0, 5);
        var tasks = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        tasks.Controls.AddRange([lightState, lightsOn, lightsOff]);
        grid.Controls.Add(tasks, 0, 6);
        lightsOn.Click += (_, _) => Send(() => simulator.SetLandingLights(true), () => simulator.Radios?.LandingLights == true);
        lightsOff.Click += (_, _) => Send(() => simulator.SetLandingLights(false), () => simulator.Radios?.LandingLights == false);

        var auxiliary = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, AutoScroll = true };
        for (int light = 0; light < auxiliaryLights.Length; light++)
        {
            int index = light;
            var item = Simulator.AuxiliaryLights[index];
            var button = new Button { Text = item.Label + " · —", AutoSize = true, Enabled = false };
            button.Click += (_, _) =>
            {
                if (simulator.LightStates[index] is not { } current) return;
                bool target = !current;
                Send(() => simulator.SetAuxiliaryLight(index, target), () => simulator.LightStates[index] == target);
            };
            auxiliaryLights[index] = button;
            auxiliary.Controls.Add(button);
        }
        grid.Controls.Add(auxiliary, 0, 7);
        grid.Controls.Add(DeskTheme.Label("Stationsfrequenzen · OurAirports", 14, true), 0, 8);
        var stationControls = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true };
        stationControls.Controls.AddRange([stationList, tuneStation]);
        grid.Controls.Add(stationControls, 0, 9);
        stationList.SelectedIndexChanged += (_, _) => UpdateTuneButton();
        tuneStation.Click += (_, _) =>
        {
            if (stationList.SelectedItem is StationChannel channel)
                Send(() => simulator.SetStandby(1, channel.Hertz), () => simulator.Radios?.Com1.StandbyHz == channel.Hertz);
        };
        stationList.Items.Add("Flugplan laden, um Stationen anzuzeigen");
        stationList.SelectedIndex = 0;
        Controls.Add(grid);
        DeskTheme.StyleFields(grid);
    }

    public void SetPlan(FlightPlan plan)
    {
        var channels = new[] { plan.Departure, plan.Arrival }.Distinct().SelectMany(stations.Find)
            .OrderBy(channel => channel.Airport).ThenBy(channel => channel.Type).ThenBy(channel => channel.Hertz).ToArray();
        stationList.Items.Clear();
        stationList.Items.Add(channels.Length == 0 ? "Keine Stationsfrequenzen verfügbar" : "Station auswählen");
        stationList.Items.AddRange(channels);
        stationList.SelectedIndex = 0;
    }

    private void UpdateTuneButton() => tuneStation.Enabled =
        stationList.SelectedItem is StationChannel && simulator.Radios?.Com1.StandbyHz > 0 && awaitingConfirmation is null;

    public uint? GroundHandoff(string airport, bool prepareCom)
    {
        uint? hz = stations.UniqueChannel(airport, "GND");
        if (prepareCom && hz is { } frequency && simulator.Radios?.Com1 is { StandbyHz: > 0 } com &&
            com.ActiveHz != frequency && com.StandbyHz != frequency)
            Send(() => simulator.SetStandby(1, frequency), () => simulator.Radios?.Com1.StandbyHz == frequency);
        return hz;
    }

    private static Row NewRow(int number)
    {
        Label Readout(string label, Color color) => new()
        {
            Text = "—", Width = 98, Height = 36, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Consolas", 15, FontStyle.Bold), ForeColor = color, AccessibleName = $"COM{number} {label}"
        };
        return new Row(Readout("Aktiv", DeskTheme.Accent), Readout("Standby", DeskTheme.Muted),
            new TextBox { Width = 91, MaxLength = 7, PlaceholderText = "121.805", AccessibleName = $"COM{number} Eingabe" },
            new Button { Text = "Setzen", AutoSize = true, Enabled = false, AccessibleName = $"COM{number} Standby setzen" },
            new Button { Text = "Tauschen", AutoSize = true, Enabled = false, AccessibleName = $"COM{number} tauschen" }, number);
    }

    private RadioPair? CurrentRadio(int radio) => radio == 1 ? simulator.Radios?.Com1 : simulator.Radios?.Com2;

    private void Send(Action command, Func<bool> confirmed)
    {
        if (awaitingConfirmation is not null) return;
        try
        {
            command();
            awaitingConfirmation = confirmed;
            confirmationDeadline = DateTimeOffset.UtcNow.AddSeconds(3);
            status.Text = "Befehl gesendet · warte auf MSFS-Rückmeldung.";
        }
        catch (Exception error) when (error is InvalidOperationException or COMException)
        {
            status.Text = error.Message;
        }
    }

    public void UpdateState(AircraftRadios? state)
    {
        if (hadRadio != (state is not null))
        {
            hadRadio = state is not null;
            status.Text = hadRadio ? "Funkdaten aktiv" : "Keine Live-Funkdaten";
        }
        Set(radios[0], state?.Com1);
        Set(radios[1], state?.Com2);
        var lights = state?.LandingLights;
        lightState.Text = lights switch { true => "Landescheinwerfer · EIN", false => "Landescheinwerfer · AUS", _ => "Landescheinwerfer · Status unbekannt" };
        lightsOn.Enabled = lights == false;
        lightsOff.Enabled = lights == true;
        for (int light = 0; light < auxiliaryLights.Length; light++)
        {
            bool? current = simulator.LightStates[light];
            var button = auxiliaryLights[light];
            button.Enabled = current.HasValue;
            button.Text = Simulator.AuxiliaryLights[light].Label + (current switch { true => " · EIN", false => " · AUS", _ => " · —" });
        }

        UpdateTuneButton();
        if (awaitingConfirmation is not { } confirmed) return;
        if (confirmed())
            status.Text = "Stellung von MSFS bestätigt.";
        else if (DateTimeOffset.UtcNow >= confirmationDeadline)
            status.Text = "MSFS hat die gewünschte Stellung nicht bestätigt.";
        else return;
        awaitingConfirmation = null;
    }

    private static void Set(Row row, RadioPair? pair)
    {
        row.Active.Text = AircraftRadios.Display(pair?.ActiveHz ?? 0);
        row.Standby.Text = AircraftRadios.Display(pair?.StandbyHz ?? 0);
        row.Set.Enabled = pair?.StandbyHz > 0;
        row.Swap.Enabled = pair is { ActiveHz: > 0, StandbyHz: > 0 };
    }
}


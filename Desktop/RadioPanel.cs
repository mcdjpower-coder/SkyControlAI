using System.Runtime.InteropServices;
using SkyControl;

internal sealed class RadioPanel : UserControl
{
    private sealed record Row(Label Active, Label Standby, TextBox Entry, Button Set, Button Swap, int Number);
    private readonly Row[] radios;
    private readonly Simulator simulator;
    private readonly Label status = DeskTheme.Label("Warte auf MSFS-Funkdaten", 10, false, DeskTheme.Muted);
    private readonly Label lightState = DeskTheme.Label("Landescheinwerfer · Status unbekannt", 11);
    private readonly Button lightsOn = new() { Text = "Einschalten", AutoSize = true, Enabled = false };
    private readonly Button lightsOff = new() { Text = "Ausschalten", AutoSize = true, Enabled = false };
    private bool hadRadio;

    public RadioPanel(Simulator simulator)
    {
        this.simulator = simulator;
        radios = [NewRow(1), NewRow(2)];
        var grid = DeskTable.Page(52, 30, 55, 55, 42, 38, 50, -1);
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
                Send(() => simulator.SetStandby(radio.Number, hz));
            };
            radio.Swap.Click += (_, _) => Send(() => simulator.SwapRadio(radio.Number));
        }
        grid.Controls.Add(status, 0, 4);
        grid.Controls.Add(DeskTheme.Label("Copilot · Cockpitaufgaben", 15, true), 0, 5);
        var tasks = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        tasks.Controls.AddRange([lightState, lightsOn, lightsOff]);
        grid.Controls.Add(tasks, 0, 6);
        lightsOn.Click += (_, _) => Send(() => simulator.SetLandingLights(true));
        lightsOff.Click += (_, _) => Send(() => simulator.SetLandingLights(false));
        Controls.Add(grid);
        DeskTheme.StyleFields(grid);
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

    private void Send(Action command)
    {
        try { command(); status.Text = "Befehl gesendet · der angezeigte Istwert kommt aus MSFS."; }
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
    }

    private static void Set(Row row, RadioPair? pair)
    {
        row.Active.Text = AircraftRadios.Display(pair?.ActiveHz ?? 0);
        row.Standby.Text = AircraftRadios.Display(pair?.StandbyHz ?? 0);
        row.Set.Enabled = pair?.StandbyHz > 0;
        row.Swap.Enabled = pair is { ActiveHz: > 0, StandbyHz: > 0 };
    }
}


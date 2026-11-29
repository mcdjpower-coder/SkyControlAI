using SkyControl;

internal sealed class VoiceDesk : UserControl
{
    private sealed record VoiceOption(int Id, string Name)
    {
        public override string ToString() => Name;
    }

    public VoiceDesk(PreferencesStore preferences, Func<bool, Task> play)
    {
        var grid = DeskTable.Page(53, 52, 52, 50, 46, -1);
        var voices = new[]
        {
            new VoiceOption(1, "Bella · US"), new VoiceOption(3, "Sarah · US"),
            new VoiceOption(6, "Michael · US"), new VoiceOption(7, "Emma · UK"),
            new VoiceOption(9, "George · UK"), new VoiceOption(10, "Lewis · UK")
        };
        var controller = new ComboBox { Width = 190, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Lotsenstimme" };
        var copilot = new ComboBox { Width = 190, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Copilot-Stimme" };
        var filter = new CheckBox { Text = "Leichter Funkfilter", Checked = preferences.Current.RadioFilter, AutoSize = true };
        var status = DeskTheme.Label("", 10, false, DeskTheme.Muted);
        controller.Items.AddRange(voices);
        copilot.Items.AddRange(voices);
        controller.SelectedItem = voices.FirstOrDefault(x => x.Id == preferences.Current.ControllerSpeaker) ?? voices[4];
        copilot.SelectedItem = voices.FirstOrDefault(x => x.Id == preferences.Current.CopilotSpeaker) ?? voices[0];
        grid.Controls.Add(DeskTheme.Label("Stimmen und Funk", 24, true), 0, 0);
        AddVoice("Lotse", controller, false, 1);
        AddVoice("Copilot", copilot, true, 2);
        grid.Controls.Add(filter, 0, 3);
        grid.Controls.Add(status, 0, 4);
        Controls.Add(grid);
        DeskTheme.StyleFields(grid);

        controller.SelectedIndexChanged += (_, _) => Save();
        copilot.SelectedIndexChanged += (_, _) => Save();
        filter.CheckedChanged += (_, _) => Save();

        void AddVoice(string label, ComboBox choices, bool crew, int row)
        {
            var line = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            var title = DeskTheme.Label(label, 11, true);
            title.AutoSize = false;
            title.Width = 92;
            var button = new Button { Text = label + " anhören", AutoSize = true };
            button.Click += async (_, _) =>
            {
                button.Enabled = false;
                status.Text = "Hörprobe wird abgespielt …";
                try { await play(crew); if (!IsDisposed) status.Text = ""; }
                catch (OperationCanceledException) { if (!IsDisposed) status.Text = ""; }
                catch (Exception error) { if (!IsDisposed) status.Text = error.GetBaseException().Message; }
                finally { if (!IsDisposed) button.Enabled = true; }
            };
            line.Controls.AddRange([title, choices, button]);
            grid.Controls.Add(line, 0, row);
        }

        void Save()
        {
            if (controller.SelectedItem is not VoiceOption selectedController || copilot.SelectedItem is not VoiceOption selectedCopilot) return;
            status.Text = preferences.Update(current => current with {
                ControllerSpeaker = selectedController.Id, CopilotSpeaker = selectedCopilot.Id, RadioFilter = filter.Checked
            }) ? "Gespeichert" : preferences.Error;
        }
    }
}


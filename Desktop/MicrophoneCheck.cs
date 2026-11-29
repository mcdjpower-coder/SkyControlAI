using System.Runtime.InteropServices;
using NAudio;
using NAudio.Wave;
using SkyControl;

internal sealed class MicrophoneCheck : FlowLayoutPanel
{
    private static readonly WaveFormat Format = new(16000, 16, 1);
    private const int MaxSeconds = 10;
    private readonly ComboBox microphones = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, AccessibleName = "Mikrofon" };
    private readonly ComboBox speakers = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230, AccessibleName = "Wiedergabegerät" };
    private readonly CheckBox backgroundPtt = new() { Text = "PTT in MSFS", AutoSize = true };
    private readonly Button transcribe = new() { Text = "Lokal transkribieren", AutoSize = true, Enabled = false };
    private readonly TextBox transcript = new() { ReadOnly = true, Multiline = true, Width = 555, Height = 55, ScrollBars = ScrollBars.Vertical, AccessibleName = "Funkprotokoll" };
    private readonly CancellationTokenSource lifetime = new();
    private readonly SimulatorPushToTalk simulatorPtt;
    private readonly Button talk = new() { Text = "Zum Sprechen halten", AutoSize = true };
    private readonly Button listen = new() { Text = "Aufnahme anhören", AutoSize = true, Enabled = false };
    private readonly Label status = new() { AutoSize = true, Text = "Mikrofontest" };
    private readonly System.Windows.Forms.Timer limit = new() { Interval = MaxSeconds * 1000 };
    private byte[]? recording;
    private int recordedBytes;
    private WaveInEvent? input;
    private WaveOutEvent? output;
    private RawSourceWaveStream? playback;
    private bool stopping;
    private bool spaceDown;
    private bool currentRecordingLogged;

    public MicrophoneCheck(PreferencesStore preferences)
    {
        AutoSize = true;
        WrapContents = false;
        FlowDirection = FlowDirection.TopDown;
        var devices = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        devices.Controls.AddRange([
            new Label { Text = "Mikrofon", AutoSize = true, Anchor = AnchorStyles.Left },
            microphones,
            new Label { Text = "Ausgabe", AutoSize = true, Anchor = AnchorStyles.Left },
            speakers
        ]);
        var controls = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        controls.Controls.AddRange([talk, listen, status]);
        simulatorPtt = new SimulatorPushToTalk(() => Start(transcribeOnRelease: true), Stop);
        var bindingLabel = new Label { Text = simulatorPtt.SettingsError ?? simulatorPtt.Description, AutoSize = true };
        var keyboard = new Button { Text = "Taste zuweisen", AutoSize = true };
        var joystick = new Button { Text = "Joystick zuweisen", AutoSize = true };
        var clearJoystick = new Button { Text = "Joystick entfernen", AutoSize = true };
        var pttControls = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        pttControls.Controls.AddRange([backgroundPtt, keyboard, joystick, clearJoystick]);
        Controls.AddRange([devices, controls, pttControls, bindingLabel, transcribe,
            new Label { Text = "Funkprotokoll", AutoSize = true }, transcript]);
        backgroundPtt.Checked = preferences.Current.PttEnabled;
        simulatorPtt.SetEnabled(backgroundPtt.Checked);
        backgroundPtt.CheckedChanged += (_, _) =>
        {
            simulatorPtt.SetEnabled(backgroundPtt.Checked);
            Save(current => current with { PttEnabled = backgroundPtt.Checked });
        };
        keyboard.Click += (_, _) => { transcript.Focus(); simulatorPtt.LearnKeyboard(); };
        joystick.Click += (_, _) => { transcript.Focus(); simulatorPtt.LearnJoystick(); };
        clearJoystick.Click += (_, _) => simulatorPtt.ClearJoystick();
        simulatorPtt.Changed += message => bindingLabel.Text = message;
        transcribe.Click += async (_, _) => await TranscribeAsync();
        for (int i = 0; i < WaveInEvent.DeviceCount; i++)
            microphones.Items.Add(new AudioDevicePreference(WaveDeviceIdentity.Read(i, true), WaveInEvent.GetCapabilities(i).ProductName));
        for (int i = 0; i < waveOutGetNumDevs(); i++)
        {
            uint result = waveOutGetDevCaps((UIntPtr)i, out WaveOutCapabilities caps,
                (uint)Marshal.SizeOf<WaveOutCapabilities>());
            speakers.Items.Add(new AudioDevicePreference(WaveDeviceIdentity.Read(i, false), result == 0 ? caps.ProductName : $"Ausgabegerät {i + 1}"));
        }
        microphones.Format += FormatDevice;
        speakers.Format += FormatDevice;
        microphones.FormattingEnabled = speakers.FormattingEnabled = true;
        bool restoredInput = Restore(microphones, preferences.Current.Microphone);
        bool restoredOutput = Restore(speakers, preferences.Current.Speaker);
        if (!restoredInput || !restoredOutput) status.Text = "Gespeichertes Gerät fehlt · verfügbare Auswahl aktiv";
        microphones.SelectedIndexChanged += (_, _) => Save(current => current with {
            Microphone = microphones.SelectedItem as AudioDevicePreference
        });
        speakers.SelectedIndexChanged += (_, _) => Save(current => current with {
            Speaker = speakers.SelectedItem as AudioDevicePreference
        });

        void Save(Func<UserPreferences, UserPreferences> edit)
        {
            status.Text = preferences.Update(edit) ? "Auswahl gespeichert" : preferences.Error;
        }

        talk.Enabled = microphones.SelectedIndex >= 0;
        if (!talk.Enabled) status.Text = "Kein Mikrofon verfügbar";

        talk.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) Start(); };
        talk.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) Stop(); };
        talk.MouseCaptureChanged += (_, _) => { if (!talk.Capture) Stop(); };
        talk.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space) return;
            e.Handled = true;
            if (spaceDown) return;
            spaceDown = true;
            Start();
        };
        talk.KeyUp += (_, e) =>
        {
            if (e.KeyCode != Keys.Space) return;
            e.Handled = true;
            spaceDown = false;
            Stop();
        };
        talk.LostFocus += (_, _) => Release();
        limit.Tick += (_, _) => Stop();
        listen.Click += (_, _) => Play();
    }

    private static void FormatDevice(object? sender, ListControlConvertEventArgs args)
    {
        if (args.ListItem is AudioDevicePreference device) args.Value = device.Name;
    }

    private static bool Restore(ComboBox choices, AudioDevicePreference? preference)
    {
        int index = -1;
        if (preference is not null)
        {
            for (int i = 0; i < choices.Items.Count; i++)
            {
                if (choices.Items[i] is not AudioDevicePreference item) continue;
                bool matches = preference.Id.Length > 0
                    ? string.Equals(item.Id, preference.Id, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(item.Name, preference.Name, StringComparison.OrdinalIgnoreCase);
                if (!matches) continue;
                index = i;
                break;
            }
        }
        choices.SelectedIndex = index >= 0 ? index : choices.Items.Count > 0 ? 0 : -1;
        return preference is null || index >= 0;
    }

    public event Func<string, Task>? SimulatorTransmission;
    public event Action? RecordingStarting;
    public int OutputDevice => speakers.SelectedIndex;

    public void Release()
    {
        spaceDown = false;
        simulatorPtt.CancelLearning();
        Stop();
    }

    private bool Start(bool transcribeOnRelease = false)
    {
        if (input is not null || output is not null || !talk.Enabled || microphones.SelectedIndex < 0) return false;
        listen.Enabled = false;
        transcribe.Enabled = false;
        currentRecordingLogged = false;
        var buffer = new byte[Format.AverageBytesPerSecond * MaxSeconds];
        int bytesCaptured = 0;
        recordedBytes = 0;
        recording = buffer;
        var capture = new WaveInEvent { DeviceNumber = microphones.SelectedIndex, WaveFormat = Format, BufferMilliseconds = 40 };
        capture.DataAvailable += (_, e) =>
        {
            int count = Math.Min(buffer.Length - bytesCaptured, e.BytesRecorded);
            Array.Copy(e.Buffer, 0, buffer, bytesCaptured, count);
            bytesCaptured += count;
        };
        capture.RecordingStopped += async (_, e) =>
        {
            if (input != capture) return;
            recordedBytes = bytesCaptured;
            Finish(capture, e.Exception);
            if (transcribeOnRelease && e.Exception is null && recordedBytes > 0 && !IsDisposed)
                await TranscribeAsync(sendToRadio: true);
        };
        input = capture;
        try
        {
            RecordingStarting?.Invoke();
            capture.StartRecording();
            status.Text = "Aufnahme läuft …";
            limit.Start();
            return true;
        }
        catch (Exception e) when (e is MmException or InvalidOperationException)
        {
            Finish(capture, e);
            return false;
        }
    }

    private void Stop()
    {
        if (input is null || stopping) return;
        stopping = true;
        limit.Stop();
        try { input.StopRecording(); }
        catch (MmException error) { Finish(input, error); }
    }

    private void Finish(WaveInEvent capture, Exception? error)
    {
        if (input != capture) return;
        input = null;
        capture.Dispose();
        limit.Stop();
        stopping = false;
        listen.Enabled = error is null && recordedBytes > 0 && speakers.SelectedIndex >= 0;
        transcribe.Enabled = error is null && recordedBytes > 0;
        status.Text = error is not null
            ? "Mikrofon konnte nicht geöffnet oder gelesen werden · " + error.Message
            : listen.Enabled ? "Aufnahme bereit" : "Keine Audiodaten";
    }

    private void Play()
    {
        if (input is not null || output is not null || recording is null || recordedBytes == 0 || speakers.SelectedIndex < 0) return;
        listen.Enabled = false;
        var player = new WaveOutEvent { DeviceNumber = speakers.SelectedIndex };
        output = player;
        player.PlaybackStopped += (_, e) => FinishPlayback(player, e.Exception);
        try
        {
            playback = new RawSourceWaveStream(recording, 0, recordedBytes, Format);
            player.Init(playback);
            player.Play();
            status.Text = "Wiedergabe läuft …";
        }
        catch (Exception e) when (e is MmException or InvalidOperationException)
        {
            FinishPlayback(player, e);
        }
    }

    private void FinishPlayback(WaveOutEvent player, Exception? error)
    {
        if (output != player) return;
        output = null;
        player.Dispose();
        playback?.Dispose();
        playback = null;
        listen.Enabled = true;
        status.Text = error is null ? "Aufnahme bereit" : "Wiedergabe · " + error.Message;
    }

    private async Task TranscribeAsync(bool sendToRadio = false)
    {
        if (input is not null || output is not null || recording is null || recordedBytes == 0) return;
        var snapshot = recording.AsMemory(0, recordedBytes).ToArray();
        var cancellation = lifetime.Token;
        var modelPath = Path.Combine(AppContext.BaseDirectory, "models", "ggml-tiny.bin");
        transcribe.Enabled = talk.Enabled = listen.Enabled = false;
        status.Text = "Lokale Spracherkennung läuft …";
        try
        {
            var result = await Task.Run(async () =>
            {
                using var pcm = new RawSourceWaveStream(snapshot, 0, snapshot.Length, Format);
                using var wav = new MemoryStream();
                WaveFileWriter.WriteWavFileToStream(wav, pcm);
                wav.Position = 0;
                return await LocalTranscriber.ReadAsync(modelPath, wav, cancellation);
            }, cancellation);
            if (IsDisposed || cancellation.IsCancellationRequested) return;
            if (!currentRecordingLogged && !string.IsNullOrWhiteSpace(result))
            {
                transcript.Lines = [.. transcript.Lines.TakeLast(39), $"{DateTime.Now:HH:mm:ss}  {result}"];
                transcript.SelectionStart = transcript.TextLength;
                transcript.ScrollToCaret();
                currentRecordingLogged = true;
                if (sendToRadio && SimulatorTransmission is { } send)
                    await send(result);
            }
            status.Text = string.IsNullOrWhiteSpace(result) ? "Keine Sprache erkannt" : "Transkription bereit";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (!IsDisposed) status.Text = "Spracherkennung · " + error.GetBaseException().Message;
        }
        finally
        {
            if (!IsDisposed)
            {
                talk.Enabled = microphones.SelectedIndex >= 0;
                transcribe.Enabled = recordedBytes > 0;
                listen.Enabled = recordedBytes > 0 && speakers.SelectedIndex >= 0;
            }
        }
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Auto)]
    private static extern uint waveOutGetDevCaps(UIntPtr device, out WaveOutCapabilities caps, uint size);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            simulatorPtt.Dispose();
            lifetime.Cancel();
            lifetime.Dispose();
            limit.Dispose();
            var capture = input;
            input = null;
            var player = output;
            output = null;
            capture?.Dispose();
            player?.Dispose();
            playback?.Dispose();
            recording = null;
        }
        base.Dispose(disposing);
    }
}


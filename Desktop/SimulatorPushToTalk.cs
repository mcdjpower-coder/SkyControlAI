using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;

internal sealed class SimulatorPushToTalk : IDisposable
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetEnvironmentVariable("SKYCONTROL_PROFILE_DIR") is { } profile && Path.IsPathFullyQualified(profile)
            ? profile : AppContext.BaseDirectory, "ptt-settings.json");
    private const int ShiftKey = 0x10, ControlKey = 0x11, AltKey = 0x12;
    private const int JoystickSlots = 16;
    private readonly Func<bool> start;
    private readonly Action stop;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 25 };
    private readonly bool[] previousKeys = new bool[256];
    private readonly uint[] previousButtons = new uint[JoystickSlots];
    private Bindings binding = new();
    private LearnMode learning;
    private bool enabled, wasDown, transmitting;
    private uint foregroundProcess;
    private bool simulatorFocused;

    public SimulatorPushToTalk(Func<bool> start, Action stop)
    {
        this.start = start;
        this.stop = stop;
        try
        {
            if (File.Exists(SettingsPath))
                binding = JsonSerializer.Deserialize<Bindings>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            SettingsError = "PTT-Belegung konnte nicht geladen werden.";
        }
        timer.Tick += (_, _) => Poll();
    }

    public string? SettingsError { get; }
    public event Action<string>? Changed;

    public string Description
    {
        get
        {
            var keyboard = new List<string>();
            if (binding.Control) keyboard.Add("Strg");
            if (binding.Alt) keyboard.Add("Alt");
            if (binding.Shift) keyboard.Add("Umschalt");
            keyboard.Add(((Keys)binding.Key).ToString());
            string chord = string.Join("+", keyboard);
            return binding.Joystick is { } joystick
                ? $"{chord} · {joystick.Name}, Taste {joystick.Button + 1}"
                : chord;
        }
    }

    public void SetEnabled(bool value)
    {
        if (enabled == value) return;
        enabled = value;
        wasDown = BindingDown();
        if (!value) EndTransmission();
        UpdateTimer();
    }

    public void LearnKeyboard() => BeginLearning(LearnMode.Keyboard);
    public void LearnJoystick() => BeginLearning(LearnMode.Joystick);
    public void ClearJoystick() => SetBinding(binding with { Joystick = null });

    private void BeginLearning(LearnMode mode)
    {
        EndTransmission();
        learning = mode;
        for (int i = 0; i < previousKeys.Length; i++) previousKeys[i] = IsDown(i);
        for (int i = 0; i < previousButtons.Length; i++) previousButtons[i] = ReadButtons(i);
        Changed?.Invoke(mode == LearnMode.Keyboard
            ? "Neue Taste oder Kombination drücken · Esc bricht ab"
            : "Joystick-Taste drücken · Esc bricht ab");
        UpdateTimer();
    }

    public void CancelLearning()
    {
        if (learning == LearnMode.None) return;
        learning = LearnMode.None;
        wasDown = BindingDown();
        Changed?.Invoke(Description);
        UpdateTimer();
    }

    private void SetBinding(Bindings updated)
    {
        binding = updated;
        learning = LearnMode.None;
        wasDown = BindingDown();
        string message = Description;
        try
        {
            string pending = SettingsPath + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(binding));
            File.Move(pending, SettingsPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            message += " · Speichern fehlgeschlagen";
        }
        Changed?.Invoke(message);
        UpdateTimer();
    }

    private void Poll()
    {
        if (learning != LearnMode.None)
        {
            if (NewKey((int)Keys.Escape)) { CancelLearning(); return; }
            if (learning == LearnMode.Keyboard)
            {
                for (int i = 0x08; i <= 0xFE; i++)
                {
                    if (!ValidKey(i) || !NewKey(i)) continue;
                    SetBinding(binding with { Key = i, Control = IsDown(ControlKey), Alt = IsDown(AltKey), Shift = IsDown(ShiftKey) });
                    return;
                }
            }
            else
            {
                for (int i = 0; i < previousButtons.Length; i++)
                {
                    uint buttons = ReadButtons(i);
                    uint pressed = buttons & ~previousButtons[i];
                    previousButtons[i] = buttons;
                    if (pressed == 0) continue;
                    SetBinding(binding with { Joystick = new JoystickBinding(i, BitOperations.TrailingZeroCount(pressed), JoystickName(i)) });
                    return;
                }
            }
            return;
        }

        bool down = BindingDown();
        bool rising = down && !wasDown;
        wasDown = down;
        bool focused = SimulatorHasFocus();
        if (transmitting && (!down || !focused)) EndTransmission();
        if (rising && focused) transmitting = start();
    }

    private bool BindingDown()
    {
        bool keyboard = ValidKey(binding.Key) && IsDown(binding.Key) &&
            IsDown(ControlKey) == binding.Control && IsDown(AltKey) == binding.Alt && IsDown(ShiftKey) == binding.Shift;
        bool joystick = binding.Joystick is { Slot: >= 0 and < JoystickSlots, Button: >= 0 and < 32 } device &&
            (ReadButtons(device.Slot) & (1u << device.Button)) != 0;
        return keyboard || joystick;
    }

    private bool SimulatorHasFocus()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint processId);
        if (processId == foregroundProcess) return simulatorFocused;
        foregroundProcess = processId;
        simulatorFocused = false;
        if (processId == 0) return false;
        try
        {
            using var process = Process.GetProcessById((int)processId);
            simulatorFocused = process.ProcessName.Equals("FlightSimulator2024", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception) { }
        return simulatorFocused;
    }

    private bool NewKey(int key)
    {
        bool down = IsDown(key);
        bool rising = down && !previousKeys[key];
        previousKeys[key] = down;
        return rising;
    }

    private static bool ValidKey(int key) => key is >= 8 and <= 254
        and not (ShiftKey or ControlKey or AltKey or 0x1B or 0x5B or 0x5C or >= 0xA0 and <= 0xA5);

    private static bool IsDown(int key) => GetAsyncKeyState(key) < 0;

    private static uint ReadButtons(int slot)
    {
        var info = new JoyInfo { Size = (uint)Marshal.SizeOf<JoyInfo>(), Flags = 0x80 };
        return joyGetPosEx((uint)slot, ref info) == 0 ? info.Buttons : 0;
    }

    private static string JoystickName(int slot) => $"Joystick {slot + 1}";

    private void UpdateTimer() => timer.Enabled = enabled || learning != LearnMode.None;

    private void EndTransmission()
    {
        if (!transmitting) return;
        transmitting = false;
        stop();
    }

    public void Dispose()
    {
        timer.Dispose();
        EndTransmission();
    }

    private enum LearnMode { None, Keyboard, Joystick }

    public sealed record JoystickBinding(int Slot, int Button, string Name);
    public sealed record Bindings(int Key = (int)Keys.F9, bool Control = true, bool Alt = true,
        bool Shift = false, JoystickBinding? Joystick = null);

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfo
    {
        public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
    }

    [DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint device, ref JoyInfo info);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}


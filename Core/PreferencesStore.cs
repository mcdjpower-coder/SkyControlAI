using System.Text.Json;

namespace SkyControl;

public sealed record AudioDevicePreference(string Id, string Name);
public sealed record UserPreferences(string SimBriefAlias = "", AudioDevicePreference? Microphone = null,
    AudioDevicePreference? Speaker = null, bool PttEnabled = false, bool RadioAudio = true, bool AutoReadback = true,
    int ControllerSpeaker = 9, int CopilotSpeaker = 1, bool RadioFilter = false,
    int ControllerVolume = 100, int CopilotVolume = 100, int TourVolume = 100, bool CrewEnabled = true, bool CrewEnglish = false, bool AutoCopilot = true, bool AtcInitiative = true, bool CockpitCallouts = true, bool TrafficAdvisories = true, bool CompanionEnabled = false);

public sealed class PreferencesStore
{
    private readonly string path;
    public UserPreferences Current { get; private set; } = new();
    public string? Error { get; private set; }

    public PreferencesStore(string path)
    {
        this.path = path;
        try
        {
            if (File.Exists(path)) Current = JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Error = "Einstellungen konnten nicht geladen werden.";
        }
    }

    public bool Update(Func<UserPreferences, UserPreferences> edit)
    {
        var next = edit(Current);
        if (next == Current && Error is null) return true;
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(next, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, overwrite: true);
            Current = next;
            Error = null;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Error = "Einstellungen konnten nicht gespeichert werden.";
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}


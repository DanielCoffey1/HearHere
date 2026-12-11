using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using HearHere.Audio;
using HearHere.Logging;

namespace HearHere.Config;

public sealed class AppConfig
{
    private static readonly string ConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HearHere");
    private static readonly string ConfigPath = Path.Combine(ConfigDir, "config.json");

    /// <summary>Ordered list of device IDs the user wants to cycle through.</summary>
    public List<string> EnabledDeviceIds { get; set; } = new();

    public Dictionary<string, string> DeviceNames { get; set; } = new();

    /// <summary>Hotkey for switching to the next output device.</summary>
    public HotkeyBinding NextDeviceHotkey { get; set; } = new()
    {
        Modifiers = ModifierKeys.Control | ModifierKeys.Alt,
        Key = Key.F11
    };

    /// <summary>Hotkey for switching to the previous output device.</summary>
    public HotkeyBinding PreviousDeviceHotkey { get; set; } = new()
    {
        Modifiers = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift,
        Key = Key.F11
    };

    /// <summary>Hotkey that restores the configured default device, endpoint volumes, and mixer sessions.</summary>
    public HotkeyBinding ApplyDefaultsHotkey { get; set; } = new()
    {
        Modifiers = ModifierKeys.Control | ModifierKeys.Alt,
        Key = Key.F12
    };

    /// <summary>Per-device volume defaults and the device to make primary when defaults are applied.</summary>
    public List<DeviceDefault> DeviceDefaults { get; set; } = new();

    public bool StartWithWindows { get; set; }

    internal bool ReconcileDevices(IReadOnlyList<AudioDevice> devices, Func<string, string?> getSavedName)
    {
        var savedIds = EnabledDeviceIds.Concat(DeviceDefaults.Select(d => d.DeviceId))
            .Where(id => !string.IsNullOrWhiteSpace(id)).ToHashSet();
        var activeById = devices.ToDictionary(d => d.Id);
        var names = new Dictionary<string, string>();
        foreach (var id in savedIds)
        {
            var name = activeById.TryGetValue(id, out var device)
                ? device.FriendlyName
                : DeviceNames.GetValueOrDefault(id) ?? getSavedName(id);
            if (!string.IsNullOrWhiteSpace(name) && name != id)
                names[id] = name;
        }

        var replacements = new Dictionary<string, string>();
        foreach (var group in names.GroupBy(entry => entry.Value, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() != 1)
                continue;

            var saved = group.Single();
            if (activeById.ContainsKey(saved.Key))
                continue;

            var matches = devices.Where(d => StringComparer.OrdinalIgnoreCase.Equals(d.FriendlyName, saved.Value))
                .Take(2).ToArray();
            if (matches.Length == 1 && !savedIds.Contains(matches[0].Id))
                replacements.Add(saved.Key, matches[0].Id);
        }

        foreach (var (oldId, newId) in replacements)
        {
            names.Remove(oldId);
            names[newId] = activeById[newId].FriendlyName;
        }

        bool changed = replacements.Count > 0 || names.Count != DeviceNames.Count
            || names.Any(entry => DeviceNames.GetValueOrDefault(entry.Key) != entry.Value);
        if (!changed)
            return false;

        EnabledDeviceIds = EnabledDeviceIds.Select(id => replacements.GetValueOrDefault(id, id)).ToList();
        foreach (var deviceDefault in DeviceDefaults)
        {
            if (replacements.TryGetValue(deviceDefault.DeviceId, out var replacement))
                deviceDefault.DeviceId = replacement;
        }

        DeviceNames = names;
        return true;
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                return JsonSerializer.Deserialize<AppConfig>(json, JsonOpts) ?? new AppConfig();
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Failed to load config: {ex.Message}");
        }
        return new AppConfig();
    }

    public void Save()
    {
        string temporaryPath = Path.Combine(ConfigDir, $"config-{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(ConfigDir);
            string json = JsonSerializer.Serialize(this, JsonOpts);
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, ConfigPath, overwrite: true);
            Log.Write("Config saved.");
        }
        catch (Exception ex)
        {
            Log.Write($"Failed to save config: {ex.Message}");
            try { File.Delete(temporaryPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}

public sealed class DeviceDefault
{
    public string DeviceId { get; set; } = "";
    public int Volume { get; set; } = 50;
    public bool IsPrimary { get; set; }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinpoint.Core.Models;

[Flags]
public enum HotKeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,     // MOD_ALT
    Control = 0x0002, // MOD_CONTROL
    Shift = 0x0004,   // MOD_SHIFT
    Win = 0x0008      // MOD_WIN
}

public readonly record struct HotKeyShortcut
{
    /// <summary>Windows virtual key code (e.g. 0x51 = 'Q').</summary>
    public uint KeyCode { get; init; }
    public uint Modifiers { get; init; }

    public const uint AltMask = (uint)HotKeyModifiers.Alt;
    public const uint ControlMask = (uint)HotKeyModifiers.Control;
    public const uint ShiftMask = (uint)HotKeyModifiers.Shift;
    public const uint WinMask = (uint)HotKeyModifiers.Win;
    private const uint AllModifiers = AltMask | ControlMask | ShiftMask | WinMask;

    /// <summary>Default Windows global shortcut: Alt+Q (avoids WeChat Alt+A and QQ Ctrl+Alt+A).</summary>
    public static readonly HotKeyShortcut DefaultCapture = new(0x51, AltMask);

    [JsonConstructor]
    public HotKeyShortcut(uint keyCode, uint modifiers)
    {
        KeyCode = keyCode;
        Modifiers = modifiers & AllModifiers;
    }

    [JsonIgnore] public bool HasAlt => (Modifiers & AltMask) != 0;
    [JsonIgnore] public bool HasControl => (Modifiers & ControlMask) != 0;
    [JsonIgnore] public bool HasShift => (Modifiers & ShiftMask) != 0;
    [JsonIgnore] public bool HasWin => (Modifiers & WinMask) != 0;

    [JsonIgnore]
    public bool IsValid => Modifiers != 0 && KeyCodeToDisplay.ContainsKey(KeyCode);

    [JsonIgnore]
    public string KeyDisplayName => KeyCodeToDisplay.TryGetValue(KeyCode, out var name) ? name : $"Key{KeyCode}";

    [JsonIgnore]
    public string DisplayString
    {
        get
        {
            var parts = new List<string>(5);
            if (HasControl) parts.Add("Ctrl");
            if (HasAlt) parts.Add("Alt");
            if (HasShift) parts.Add("Shift");
            if (HasWin) parts.Add("Win");
            parts.Add(KeyDisplayName);
            return string.Join("+", parts);
        }
    }

    public static readonly IReadOnlyDictionary<uint, string> KeyCodeToDisplay = new Dictionary<uint, string>
    {
        [0x41] = "A", [0x42] = "B", [0x43] = "C", [0x44] = "D", [0x45] = "E",
        [0x46] = "F", [0x47] = "G", [0x48] = "H", [0x49] = "I", [0x4A] = "J",
        [0x4B] = "K", [0x4C] = "L", [0x4D] = "M", [0x4E] = "N", [0x4F] = "O",
        [0x50] = "P", [0x51] = "Q", [0x52] = "R", [0x53] = "S", [0x54] = "T",
        [0x55] = "U", [0x56] = "V", [0x57] = "W", [0x58] = "X", [0x59] = "Y",
        [0x5A] = "Z",
        [0x30] = "0", [0x31] = "1", [0x32] = "2", [0x33] = "3", [0x34] = "4",
        [0x35] = "5", [0x36] = "6", [0x37] = "7", [0x38] = "8", [0x39] = "9",
        [0x20] = "Space",
        [0xBD] = "-", [0xBB] = "=", [0xDB] = "[", [0xDD] = "]", [0xDC] = "\\",
        [0xBA] = ";", [0xDE] = "'", [0xBC] = ",", [0xBE] = ".", [0xBF] = "/", [0xC0] = "`",
        [0x70] = "F1", [0x71] = "F2", [0x72] = "F3", [0x73] = "F4",
        [0x74] = "F5", [0x75] = "F6", [0x76] = "F7", [0x77] = "F8",
        [0x78] = "F9", [0x79] = "F10", [0x7A] = "F11", [0x7B] = "F12"
    };
}

[JsonConverter(typeof(JsonStringEnumConverter<BadgeColorTheme>))]
public enum BadgeColorTheme
{
    [JsonStringEnumMemberName("vermilion")] Vermilion,
    [JsonStringEnumMemberName("orange")] Orange,
    [JsonStringEnumMemberName("blue")] Blue,
    [JsonStringEnumMemberName("purple")] Purple
}

public static class BadgeColorThemeExtensions
{
    public static string DisplayName(this BadgeColorTheme theme) => theme switch
    {
        BadgeColorTheme.Vermilion => L.Tr("朱红（高对比）", "Vermilion (high contrast)"),
        BadgeColorTheme.Orange => L.Tr("活力橙", "Orange"),
        BadgeColorTheme.Blue => L.Tr("系统蓝", "Blue"),
        BadgeColorTheme.Purple => L.Tr("优雅紫", "Purple"),
        _ => theme.ToString()
    };

    public static string Hex(this BadgeColorTheme theme) => theme switch
    {
        BadgeColorTheme.Vermilion => "#FF3B30",
        BadgeColorTheme.Orange => "#FF6B00",
        BadgeColorTheme.Blue => "#007AFF",
        BadgeColorTheme.Purple => "#AF52DE",
        _ => "#FF3B30"
    };

    public static (byte R, byte G, byte B) RgbBytes(this BadgeColorTheme theme) => theme switch
    {
        BadgeColorTheme.Vermilion => (255, 59, 48),
        BadgeColorTheme.Orange => (255, 107, 0),
        BadgeColorTheme.Blue => (0, 122, 255),
        BadgeColorTheme.Purple => (175, 82, 222),
        _ => (255, 59, 48)
    };

    public static (double R, double G, double B) RgbNormalized(this BadgeColorTheme theme)
    {
        var (r, g, b) = theme.RgbBytes();
        return (r / 255.0, g / 255.0, b / 255.0);
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<AutoCleanupPolicy>))]
public enum AutoCleanupPolicy
{
    [JsonStringEnumMemberName("never")] Never,
    [JsonStringEnumMemberName("days3")] Days3,
    [JsonStringEnumMemberName("days7")] Days7,
    [JsonStringEnumMemberName("days30")] Days30,
    [JsonStringEnumMemberName("keepLatest30")] KeepLatest30,
    [JsonStringEnumMemberName("keepLatest100")] KeepLatest100
}

public static class AutoCleanupPolicyExtensions
{
    public static string DisplayName(this AutoCleanupPolicy policy) => policy switch
    {
        AutoCleanupPolicy.Never => L.Tr("不自动清理", "Keep forever"),
        AutoCleanupPolicy.Days3 => L.Tr("清理 3 天前的截图", "Delete after 3 days"),
        AutoCleanupPolicy.Days7 => L.Tr("清理 7 天前的截图（推荐）", "Delete after 7 days (recommended)"),
        AutoCleanupPolicy.Days30 => L.Tr("清理 30 天前的截图", "Delete after 30 days"),
        AutoCleanupPolicy.KeepLatest30 => L.Tr("仅保留最近 30 张", "Keep the latest 30"),
        AutoCleanupPolicy.KeepLatest100 => L.Tr("仅保留最近 100 张", "Keep the latest 100"),
        _ => policy.ToString()
    };

    public static TimeSpan? MaxAge(this AutoCleanupPolicy policy) => policy switch
    {
        AutoCleanupPolicy.Days3 => TimeSpan.FromDays(3),
        AutoCleanupPolicy.Days7 => TimeSpan.FromDays(7),
        AutoCleanupPolicy.Days30 => TimeSpan.FromDays(30),
        _ => null
    };

    public static int? MaxFileCount(this AutoCleanupPolicy policy) => policy switch
    {
        AutoCleanupPolicy.KeepLatest30 => 30,
        AutoCleanupPolicy.KeepLatest100 => 100,
        _ => null
    };
}

public sealed record PinpointConfig
{
    public HotKeyShortcut CaptureShortcut { get; init; } = HotKeyShortcut.DefaultCapture;
    public string CapturesDirectoryPath { get; init; } = DefaultCapturesDirectoryPath;
    public bool EnableAutoOCR { get; init; } = true;
    public BadgeColorTheme BadgeTheme { get; init; } = BadgeColorTheme.Vermilion;
    public bool CloseAfterCopyForAI { get; init; } = true;

    private int _maxRecentHistoryCount = 20;
    public int MaxRecentHistoryCount
    {
        get => _maxRecentHistoryCount;
        init => _maxRecentHistoryCount = Math.Max(1, Math.Min(100, value));
    }

    public AutoCleanupPolicy AutoCleanupPolicy { get; init; } = AutoCleanupPolicy.Days7;

    /// <summary>New Windows installs follow the system language (no legacy Chinese-only migration rule).</summary>
    public AppLanguage Language { get; init; } = AppLanguage.System;

    public bool ShowTrayIcon { get; init; } = true;

    public static string DefaultAppDataDirectory
    {
        get
        {
            var overrideDir = Environment.GetEnvironmentVariable("PINPOINT_APPDATA_DIR");
            if (!string.IsNullOrWhiteSpace(overrideDir))
            {
                return overrideDir;
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pinpoint");
        }
    }

    public static string DefaultConfigFilePath => Path.Combine(DefaultAppDataDirectory, "config.json");

    public static string DefaultHomeDirectory
    {
        get
        {
            var overrideDir = Environment.GetEnvironmentVariable("PINPOINT_HOME_DIR");
            if (!string.IsNullOrWhiteSpace(overrideDir))
            {
                return overrideDir;
            }
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
    }

    public static string DefaultPinpointBaseDirectory => Path.Combine(DefaultHomeDirectory, ".pinpoint");

    public static string DefaultCapturesDirectoryPath => Path.Combine(DefaultPinpointBaseDirectory, "captures");

    /// <summary>A hidden tray icon comes back while another app owns the shortcut.</summary>
    public bool NeedsTrayIcon(bool shortcutRegistered) => ShowTrayIcon || !shortcutRegistered;

    [JsonIgnore]
    public string ExpandedCapturesDirectoryPath
    {
        get
        {
            var expanded = Environment.ExpandEnvironmentVariables(CapturesDirectoryPath);
            if (expanded.StartsWith('~'))
            {
                var home = DefaultHomeDirectory;
                expanded = expanded.Length == 1
                    ? home
                    : Path.Combine(home, expanded[1..].TrimStart('/', '\\'));
            }
            return expanded;
        }
    }
}

public sealed class PinpointConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public string ConfigFilePath { get; }

    public PinpointConfigStore(string? configFilePath = null)
    {
        ConfigFilePath = string.IsNullOrWhiteSpace(configFilePath)
            ? PinpointConfig.DefaultConfigFilePath
            : configFilePath;
    }

    public PinpointConfig Load()
    {
        try
        {
            if (!File.Exists(ConfigFilePath))
            {
                return new PinpointConfig();
            }
            var json = File.ReadAllText(ConfigFilePath);
            var loaded = JsonSerializer.Deserialize<PinpointConfig>(json, JsonOptions);
            return loaded ?? new PinpointConfig();
        }
        catch
        {
            return new PinpointConfig();
        }
    }

    public void Save(PinpointConfig config)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(ConfigFilePath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        var json = JsonSerializer.Serialize(config, JsonOptions);
        var tmp = ConfigFilePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, ConfigFilePath, overwrite: true);
    }

    public void ApplyLanguage()
    {
        Localization.Use(Load().Language.Resolved());
    }

    public PinpointConfig Update(Func<PinpointConfig, PinpointConfig> transform)
    {
        var updated = transform(Load());
        Save(updated);
        return updated;
    }
}

using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Pinpoint.App.Interop;

namespace Pinpoint.App.Themes;

internal static class ThemeManager
{
    private static bool _isDark;
    private static ResourceDictionary? _activeDictionary;

    public static bool IsDark => _isDark;
    public static event Action<bool>? ThemeChanged;

    public static bool DetectSystemDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("AppsUseLightTheme");
            if (val is int i)
            {
                return i == 0;
            }
        }
        catch { }
        return false;
    }

    public static bool DetectSystemTaskbarDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var val = key?.GetValue("SystemUsesLightTheme");
            if (val is int i)
            {
                return i == 0;
            }
        }
        catch { }
        return DetectSystemDarkMode();
    }

    public static void Apply(bool isDark)
    {
        _isDark = isDark;
        var uri = new Uri(
            isDark
                ? "pack://application:,,,/Pinpoint;component/Themes/DarkTheme.xaml"
                : "pack://application:,,,/Pinpoint;component/Themes/LightTheme.xaml",
            UriKind.Absolute);
        var dict = new ResourceDictionary { Source = uri };

        var merged = Application.Current.Resources.MergedDictionaries;
        if (_activeDictionary is not null)
        {
            merged.Remove(_activeDictionary);
        }
        merged.Add(dict);
        _activeDictionary = dict;

        foreach (Window window in Application.Current.Windows)
        {
            ApplyWindowTitleBarTheme(window);
        }
        ThemeChanged?.Invoke(isDark);
    }

    public static void ApplySystemTheme()
    {
        Apply(DetectSystemDarkMode());
    }

    public static void ApplyWindowTitleBarTheme(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }
        var dark = _isDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }
}

using Microsoft.Win32;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Shell;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Pinpoint";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
                var val = key?.GetValue(ValueName) as string;
                return !string.IsNullOrWhiteSpace(val);
            }
            catch
            {
                return false;
            }
        }
    }

    public static (bool Success, string Message) SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return (false, L.Tr("无法获取程序路径", "Could not locate executable path"));
                }
                key.SetValue(ValueName, $"\"{exePath}\"", RegistryValueKind.String);
                return (true, L.Tr("已启用开机自启", "Starts at sign-in"));
            }

            key.DeleteValue(ValueName, throwOnMissingValue: false);
            return (true, L.Tr("已关闭开机自启", "Off"));
        }
        catch (Exception ex)
        {
            return (false, L.Tr($"设置失败：{ex.Message}", $"Failed: {ex.Message}"));
        }
    }
}

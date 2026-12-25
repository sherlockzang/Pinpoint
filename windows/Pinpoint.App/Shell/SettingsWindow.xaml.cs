using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Pinpoint.App.Themes;
using Pinpoint.Core.Export;
using Pinpoint.Core.Models;
using AppLocalization = Pinpoint.Core.Models.Localization;

namespace Pinpoint.App.Shell;

public partial class SettingsWindow : Window
{
    private readonly PinpointConfigStore _configStore;
    private readonly Action<bool> _onThemeChanged;
    private PinpointConfig _config;
    private bool _suppressEvents;
    private bool _isRecordingShortcut;

    public Func<string?>? OcrAvailabilityNoteProvider { get; set; }
    public Action<string>? ErrorNotifier { get; set; }
    public event Action<PinpointConfig>? ConfigChanged;
    public event Action? LanguageChanged;
    public event Action? QuitRequested;

    public SettingsWindow(PinpointConfigStore configStore)
    {
        _configStore = configStore;
        _config = configStore.Load();

        InitializeComponent();

        _onThemeChanged = _ => ThemeManager.ApplyWindowTitleBarTheme(this);
        SourceInitialized += (_, _) => ThemeManager.ApplyWindowTitleBarTheme(this);
        Loaded += (_, _) => ThemeManager.ThemeChanged += _onThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= _onThemeChanged;
        Closed += (_, _) => _isRecordingShortcut = false;

        ApplyLocalizationAndData();
    }

    public void RefreshFromStore()
    {
        _config = _configStore.Load();
        ApplyLocalizationAndData();
    }

    public void ApplyLocalizationAndData()
    {
        _suppressEvents = true;

        var isEn = AppLocalization.Current == DisplayLanguage.English;
        var labelWidth = new GridLength(isEn ? 116 : 86);
        LangLabelCol.Width = labelWidth;
        HotKeyLabelCol.Width = labelWidth;
        PathLabelCol.Width = labelWidth;
        ThemeLabelCol.Width = labelWidth;
        CleanupLabelCol.Width = labelWidth;

        Title = L.Tr("Pinpoint 设置", "Pinpoint Settings");
        GeneralHeader.Text = L.Tr("通用", "General");
        LanguageLabel.Text = L.Tr("语言", "Language");
        HotKeyLabel.Text = L.Tr("截图快捷键", "Capture shortcut");
        ResetShortcutButton.Content = L.Tr("恢复默认 (Alt+Q)", "Reset (Alt+Q)");
        HotKeyHint.Text = L.Tr(
            "点击上面的按钮，再按下新的组合键；按 Esc 取消。",
            "Click the shortcut, then press a new combination. Esc cancels.");
        TrayIconCheck.Content = L.Tr("在系统托盘显示图标", "Show icon in the system tray");
        TrayIconHint.Text = L.Tr(
            "快捷键照常可用。想回到这里，再打开一次 Pinpoint。",
            "The shortcut keeps working. Open Pinpoint again to come back here.");

        CaptureHeader.Text = L.Tr("截图与批注", "Capture & Annotation");
        SavePathLabel.Text = L.Tr("保存位置", "Save to");
        OpenDirButton.Content = L.Tr("打开", "Open");
        ChangeDirButton.Content = L.Tr("更改…", "Change…");
        ThemeLabel.Text = L.Tr("编号颜色", "Badge color");
        CleanupLabel.Text = L.Tr("清理旧截图", "Old captures");
        CleanupNowButton.Content = L.Tr("立即清理", "Clean Up Now");
        AutoOcrCheck.Content = L.Tr(
            "自动识别截图里的文字，写进修改指令（离线）",
            "Recognize text in screenshots and add it to the instructions (offline)");
        CloseAfterCopyCheck.Content = L.Tr(
            "「复制给 AI」后关闭批注窗口",
            "Close the window after Copy for AI");

        SystemHeader.Text = L.Tr("系统", "System");
        StartupCheck.Content = L.Tr("登录时自动启动 Pinpoint", "Open Pinpoint at sign-in");
        QuitButton.Content = L.Tr("退出 Pinpoint", "Quit Pinpoint");

        LanguageCombo.Items.Clear();
        foreach (var lang in Enum.GetValues<AppLanguage>())
        {
            LanguageCombo.Items.Add(new ComboBoxItem { Content = lang.DisplayName(), Tag = lang });
        }
        LanguageCombo.SelectedIndex = Math.Max(0, Array.IndexOf(Enum.GetValues<AppLanguage>(), _config.Language));

        UpdateShortcutButtonText();
        SavePathValue.Text = _config.ExpandedCapturesDirectoryPath;
        SavePathValue.ToolTip = _config.ExpandedCapturesDirectoryPath;

        ThemeCombo.Items.Clear();
        foreach (var theme in Enum.GetValues<BadgeColorTheme>())
        {
            ThemeCombo.Items.Add(new ComboBoxItem { Content = theme.DisplayName(), Tag = theme });
        }
        ThemeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(Enum.GetValues<BadgeColorTheme>(), _config.BadgeTheme));

        CleanupCombo.Items.Clear();
        foreach (var policy in Enum.GetValues<AutoCleanupPolicy>())
        {
            CleanupCombo.Items.Add(new ComboBoxItem { Content = policy.DisplayName(), Tag = policy });
        }
        CleanupCombo.SelectedIndex = Math.Max(0, Array.IndexOf(Enum.GetValues<AutoCleanupPolicy>(), _config.AutoCleanupPolicy));

        TrayIconCheck.IsChecked = _config.ShowTrayIcon;
        TrayIconHint.Visibility = _config.ShowTrayIcon ? Visibility.Collapsed : Visibility.Visible;
        AutoOcrCheck.IsChecked = _config.EnableAutoOCR;
        CloseAfterCopyCheck.IsChecked = _config.CloseAfterCopyForAI;
        StartupCheck.IsChecked = StartupManager.IsEnabled;

        var ocrNote = OcrAvailabilityNoteProvider?.Invoke();
        OcrStatusHint.Text = ocrNote ?? "";
        OcrStatusHint.Visibility = string.IsNullOrWhiteSpace(ocrNote) ? Visibility.Collapsed : Visibility.Visible;

        _suppressEvents = false;
    }

    private void UpdateShortcutButtonText()
    {
        ShortcutButton.Content = _isRecordingShortcut
            ? L.Tr("请按下快捷键…", "Press shortcut…")
            : _config.CaptureShortcut.DisplayString;
    }

    private void ShowError(string message)
    {
        if (ErrorNotifier is not null)
        {
            ErrorNotifier(message);
        }
        else
        {
            MessageBox.Show(this, message, "Pinpoint", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SaveAndNotify(Func<PinpointConfig, PinpointConfig> transform)
    {
        try
        {
            _config = _configStore.Update(transform);
            ConfigChanged?.Invoke(_config);
        }
        catch (Exception ex)
        {
            ShowError(L.Tr($"保存设置失败：{ex.Message}", $"Could not save settings: {ex.Message}"));
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!_isRecordingShortcut)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        if (e.Key == Key.ImeProcessed)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            _isRecordingShortcut = false;
            UpdateShortcutButtonText();
            return;
        }

        // Ignore pure modifier presses
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        var mods = Keyboard.Modifiers;
        uint winMods = 0;
        if ((mods & ModifierKeys.Alt) != 0) winMods |= HotKeyShortcut.AltMask;
        if ((mods & ModifierKeys.Control) != 0) winMods |= HotKeyShortcut.ControlMask;
        if ((mods & ModifierKeys.Shift) != 0) winMods |= HotKeyShortcut.ShiftMask;
        if ((mods & ModifierKeys.Windows) != 0) winMods |= HotKeyShortcut.WinMask;

        var vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        var candidate = new HotKeyShortcut(vk, winMods);
        if (candidate.IsValid)
        {
            _isRecordingShortcut = false;
            SaveAndNotify(c => c with { CaptureShortcut = candidate });
            UpdateShortcutButtonText();
        }
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || LanguageCombo.SelectedItem is not ComboBoxItem { Tag: AppLanguage lang }) return;
        SaveAndNotify(c => c with { Language = lang });
        AppLocalization.Use(lang.Resolved());
        ApplyLocalizationAndData();
        LanguageChanged?.Invoke();
    }

    private void OnShortcutButtonClick(object sender, RoutedEventArgs e)
    {
        _isRecordingShortcut = !_isRecordingShortcut;
        UpdateShortcutButtonText();
    }

    private void OnResetShortcutClick(object sender, RoutedEventArgs e)
    {
        _isRecordingShortcut = false;
        SaveAndNotify(c => c with { CaptureShortcut = HotKeyShortcut.DefaultCapture });
        UpdateShortcutButtonText();
    }

    private void OnTrayIconChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        var show = TrayIconCheck.IsChecked == true;
        TrayIconHint.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        SaveAndNotify(c => c with { ShowTrayIcon = show });
    }

    private void OnOpenDirClick(object sender, RoutedEventArgs e)
    {
        var dir = _config.ExpandedCapturesDirectoryPath;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowError(L.Tr($"无法打开截图目录：{ex.Message}", $"Could not open captures folder: {ex.Message}"));
        }
    }

    private void OnChangeDirClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = L.Tr("选择截图保存目录", "Choose Captures Folder"),
            InitialDirectory = Directory.Exists(_config.ExpandedCapturesDirectoryPath)
                ? _config.ExpandedCapturesDirectoryPath
                : PinpointConfig.DefaultHomeDirectory
        };
        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            SaveAndNotify(c => c with { CapturesDirectoryPath = dialog.FolderName });
            SavePathValue.Text = dialog.FolderName;
            SavePathValue.ToolTip = dialog.FolderName;
        }
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || ThemeCombo.SelectedItem is not ComboBoxItem { Tag: BadgeColorTheme theme }) return;
        SaveAndNotify(c => c with { BadgeTheme = theme });
    }

    private void OnCleanupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || CleanupCombo.SelectedItem is not ComboBoxItem { Tag: AutoCleanupPolicy policy }) return;
        SaveAndNotify(c => c with { AutoCleanupPolicy = policy });
    }

    private void OnCleanupNowClick(object sender, RoutedEventArgs e)
    {
        if (_config.AutoCleanupPolicy == AutoCleanupPolicy.Never)
        {
            ShowCleanupFeedback(L.Tr("请先选择自动清理规则", "Choose a cleanup rule first"));
            return;
        }

        try
        {
            var storage = new CaptureStorage(_config.ExpandedCapturesDirectoryPath);
            var result = storage.CleanupOldCaptures(_config.AutoCleanupPolicy);
            if (result.RemovedFiles > 0)
            {
                var mb = result.FreedBytes / 1_048_576.0;
                var sizeText = mb >= 0.1
                    ? mb.ToString("0.0", CultureInfo.InvariantCulture) + " MB"
                    : $"{Math.Max(1, (int)Math.Round(result.FreedBytes / 1024.0, MidpointRounding.AwayFromZero))} KB";
                ShowCleanupFeedback(L.Tr(
                    $"已清理 {result.RemovedFiles} 张旧截图（释放 {sizeText}）",
                    $"Removed {result.RemovedFiles} old captures ({sizeText} freed)"));
            }
            else
            {
                ShowCleanupFeedback(L.Tr("当前没有需要清理的旧截图", "Nothing to clean up"));
            }
        }
        catch (Exception ex)
        {
            ShowError(L.Tr($"清理旧截图失败：{ex.Message}", $"Could not clean up old captures: {ex.Message}"));
        }
    }

    private void ShowCleanupFeedback(string message)
    {
        CleanupFeedbackText.Text = message;
        CleanupFeedbackText.Visibility = Visibility.Visible;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (CleanupFeedbackText.Text == message)
            {
                CleanupFeedbackText.Visibility = Visibility.Collapsed;
            }
        };
        timer.Start();
    }

    private void OnAutoOcrChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        var enabled = AutoOcrCheck.IsChecked == true;
        SaveAndNotify(c => c with { EnableAutoOCR = enabled });
    }

    private void OnCloseAfterCopyChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        var enabled = CloseAfterCopyCheck.IsChecked == true;
        SaveAndNotify(c => c with { CloseAfterCopyForAI = enabled });
    }

    private void OnStartupChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        var enabled = StartupCheck.IsChecked == true;
        var (ok, msg) = StartupManager.SetEnabled(enabled);
        StartupStatusText.Text = msg;
        StartupStatusText.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
        if (!ok)
        {
            _suppressEvents = true;
            StartupCheck.IsChecked = StartupManager.IsEnabled;
            _suppressEvents = false;
        }
    }

    private void OnQuitClick(object sender, RoutedEventArgs e) => QuitRequested?.Invoke();
}

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Pinpoint.App.Capture;
using Pinpoint.App.Editor;
using Pinpoint.App.Interop;
using Pinpoint.App.Rendering;
using Pinpoint.App.Themes;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using AppLocalization = Pinpoint.Core.Models.Localization;

namespace Pinpoint.App.Shell;

/// <summary>
/// Single-process resident coordinator for Pinpoint on Windows.
/// Owns the tray icon, global hotkey, selection overlay, editor window, and settings window.
/// </summary>
public sealed class AppCoordinator : IDisposable
{
    private readonly PinpointConfigStore _configStore = new();
    private readonly GlobalHotKeyManager _hotKeyManager = new();
    private readonly TrayIconController _trayController;
    private readonly SelectionOverlayController _overlayController = new();

    private AnnotationEditorWindow? _editorWindow;
    private SettingsWindow? _settingsWindow;
    private bool _disposed;

    public bool HasUnsavedEditorWork => _editorWindow?.HasUnsavedWork == true;
    public bool IsDisposed => _disposed;
    public Action? ShutdownAction { get; set; }
    public Action<string, string>? ReopenFailureNotifier { get; set; }
    public Action<string, string>? ErrorNotifier { get; set; }

    internal void AttachEditorForTest(AnnotationEditorWindow editor) => _editorWindow = editor;
    internal SettingsWindow? CurrentSettingsWindowForTest => _settingsWindow;

    /// <summary>Optional OCR handler wired in Step 7.</summary>
    public Func<PixelBuffer, SizeD, Task<(List<Pinpoint.Core.Models.OCRTextBlock> Blocks, string? UnavailableReason)>>? OcrHandler { get; set; }
    /// <summary>Optional OCR availability note shown in Settings (wired in Step 7).</summary>
    public Func<string?>? OcrAvailabilityNoteProvider { get; set; }

    public AppCoordinator()
    {
        var config = _configStore.Load();
        AppLocalization.Use(config.Language.Resolved());
        ThemeManager.ApplySystemTheme();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _trayController = new TrayIconController(_configStore);
        _trayController.StartCaptureRequested += StartCapture;
        _trayController.ReopenEditRequested += ReopenSession;
        _trayController.OpenCapturesDirectoryRequested += OpenCapturesDirectory;
        _trayController.OpenSettingsRequested += ShowSettings;
        _trayController.QuitRequested += Quit;

        OcrHandler = Ocr.WindowsOcrEngine.RecognizeAsync;
        OcrAvailabilityNoteProvider = () => Ocr.WindowsOcrEngine.GetAvailability().SettingsNote;
    }

    public void Start()
    {
        RegisterConfiguredHotKey();

        // Schedule background cleanup 2 seconds after launch
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var config = _configStore.Load();
            if (config.AutoCleanupPolicy != AutoCleanupPolicy.Never)
            {
                var capturesDir = config.ExpandedCapturesDirectoryPath;
                var policy = config.AutoCleanupPolicy;
                Task.Run(() => new CaptureStorage(capturesDir).CleanupOldCaptures(policy));
            }
        };
        timer.Start();
    }

    private void RegisterConfiguredHotKey()
    {
        var config = _configStore.Load();
        var ok = _hotKeyManager.Register(config.CaptureShortcut, StartCapture);
        _trayController.IsShortcutRegistered = ok;
        _trayController.UpdateIconVisibility();
        _trayController.UpdateTooltip(config.CaptureShortcut);
    }

    public void StartCapture()
    {
        if (_overlayController.IsActive)
        {
            _overlayController.FocusActive();
            return;
        }
        if (_editorWindow is not null)
        {
            _editorWindow.BringToFront();
            return;
        }

        // Capture ALL monitors BEFORE creating/showing any overlay window so we never capture ourselves.
        List<CapturedDisplay> displays;
        try
        {
            displays = ScreenCaptureService.CaptureAllDisplays();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                L.Tr($"截图失败：{ex.Message}", $"Capture failed: {ex.Message}"),
                "Pinpoint",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var ownPid = (uint)Environment.ProcessId;
        var windowsInfo = WindowContextInspector.CaptureWindowSnapshots(ownPid);

        _overlayController.Present(
            displays,
            windowsInfo,
            onComplete: OpenEditorForSelection,
            onCancel: ReleaseScreenshotMemory);
    }

    /// <summary>
    /// Screenshots are tens of megabytes. The app then idles in the tray, where nothing else would trigger a
    /// collection, so give the memory back once the closed windows have been torn down.
    /// </summary>
    private static void ReleaseScreenshotMemory()
    {
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            Task.Run(() =>
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            });
        });
    }

    private void OpenEditorForSelection(SelectionResult result)
    {
        var config = _configStore.Load();
        var storage = new CaptureStorage(config.ExpandedCapturesDirectoryPath);
        var doc = new AnnotationDocument
        {
            Geometry = result.Geometry,
            SourceContext = result.SourceContext,
            BadgeTheme = config.BadgeTheme
        };
        ShowEditorWindow(result.CroppedPixels, doc, storage);
    }

    public void ReopenSession(Guid sessionId)
    {
        if (_editorWindow is not null)
        {
            _editorWindow.BringToFront();
            return;
        }
        var config = _configStore.Load();
        var storage = new CaptureStorage(config.ExpandedCapturesDirectoryPath);
        var doc = storage.LoadDocumentState(sessionId);
        if (doc is null || string.IsNullOrEmpty(doc.RawImagePath) || !File.Exists(doc.RawImagePath))
        {
            NotifyReopenFailure();
            return;
        }
        try
        {
            var rawBytes = File.ReadAllBytes(doc.RawImagePath);
            var pixels = AnnotationRenderer.DecodePng(rawBytes);
            ShowEditorWindow(pixels, doc, storage);
        }
        catch
        {
            NotifyReopenFailure();
        }
    }

    private void NotifyReopenFailure()
    {
        var title = L.Tr("无法重新打开该批注", "These annotations cannot be reopened");
        var body = L.Tr("原始未标注底图已不存在或会话文件已清理。", "The original screenshot has been removed or cleaned up.");
        if (ReopenFailureNotifier is not null)
        {
            ReopenFailureNotifier(title, body);
        }
        else
        {
            MessageBox.Show(body, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ShowEditorWindow(PixelBuffer pixels, AnnotationDocument doc, CaptureStorage storage)
    {
        var editor = new AnnotationEditorWindow(pixels, doc, _configStore, storage)
        {
            OcrHandler = OcrHandler
        };
        _editorWindow = editor;
        editor.Finished += () =>
        {
            _editorWindow = null;
        };
        editor.Closed += (_, _) =>
        {
            if (ReferenceEquals(_editorWindow, editor))
            {
                _editorWindow = null;
            }
            if (_settingsWindow is not null)
            {
                _settingsWindow.Topmost = false;
            }
            ReleaseScreenshotMemory();
        };
        editor.Show();
        editor.Activate();
        editor.BeginOcrIfEnabled();
    }

    public void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.RefreshFromStore();
            _settingsWindow.Topmost = _editorWindow is not null;
            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }
            _settingsWindow.Activate();
            var existingHwnd = new WindowInteropHelper(_settingsWindow).Handle;
            if (existingHwnd != IntPtr.Zero)
            {
                NativeMethods.SetForegroundWindow(existingHwnd);
            }
            return;
        }

        var win = new SettingsWindow(_configStore)
        {
            OcrAvailabilityNoteProvider = OcrAvailabilityNoteProvider,
            // The editor is always on top, so Settings would open behind it.
            Topmost = _editorWindow is not null
        };
        win.RefreshFromStore();
        win.ConfigChanged += _ => RegisterConfiguredHotKey();
        win.LanguageChanged += () =>
        {
            _trayController.RebuildMenu();
            _trayController.UpdateIconVisibility();
        };
        win.QuitRequested += Quit;
        win.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow = win;
        win.Show();
        win.Activate();
        var hwnd = new WindowInteropHelper(win).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(hwnd);
        }
    }

    private void OpenCapturesDirectory()
    {
        var dir = _configStore.Load().ExpandedCapturesDirectoryPath;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            var title = "Pinpoint";
            var body = L.Tr($"无法打开截图目录：{ex.Message}", $"Could not open captures folder: {ex.Message}");
            if (ErrorNotifier is not null)
            {
                ErrorNotifier(title, body);
            }
            else
            {
                MessageBox.Show(body, title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                ThemeManager.ApplySystemTheme();
                _trayController.RefreshThemeIcon();
            });
        }
    }

    public void PromptUnsavedEditorOnSessionEnding()
    {
        if (_editorWindow is { HasUnsavedWork: true } editor)
        {
            editor.BringToFront();
            editor.RequestCloseWithConfirmation();
        }
    }

    public bool TryQuit()
    {
        if (_editorWindow is { HasUnsavedWork: true } editor)
        {
            editor.BringToFront();
            if (!editor.RequestCloseWithConfirmation())
            {
                return false;
            }
        }
        else if (_editorWindow is not null)
        {
            _editorWindow.Close();
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.Close();
        }

        Dispose();
        if (ShutdownAction is not null)
        {
            ShutdownAction();
        }
        else
        {
            Application.Current?.Shutdown(0);
        }
        return true;
    }

    public void Quit() => TryQuit();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _overlayController.Dismiss();
        _hotKeyManager.Dispose();
        _trayController.Dispose();
    }
}

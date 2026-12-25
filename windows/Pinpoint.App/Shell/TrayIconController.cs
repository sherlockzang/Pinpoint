using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Pinpoint.App.Export;
using Pinpoint.App.Interop;
using Pinpoint.App.Rendering;
using Pinpoint.App.Themes;
using Pinpoint.Core.Export;
using Pinpoint.Core.Models;

namespace Pinpoint.App.Shell;

public sealed class TrayIconController : IDisposable
{
    private const uint TrayIconId = 1;
    private const uint CallbackMessage = NativeMethods.WM_APP + 101;
    private const int MaxAddRetries = 20;

    private readonly PinpointConfigStore _configStore;
    private readonly HwndSource _messageWindow;
    private readonly ContextMenu _menu = new();
    private readonly Func<uint, NativeMethods.NOTIFYICONDATAW, bool> _shellNotifyIcon;
    private readonly TimeSpan _retryInterval;
    private readonly string? _storageBaseDirectory;
    private readonly uint _taskbarCreatedMsg;
    private DispatcherTimer? _retryTimer;
    private int _retryAttempts;
    private IntPtr _iconHandle;
    private bool _iconAdded;

    public bool IsShortcutRegistered { get; set; } = true;
    internal IntPtr MessageWindowHandle => _messageWindow.Handle;
    internal bool IsIconAdded => _iconAdded;
    internal ContextMenu ContextMenu => _menu;

    public event Action? StartCaptureRequested;
    public event Action<Guid>? ReopenEditRequested;
    public event Action? OpenCapturesDirectoryRequested;
    public event Action? OpenSettingsRequested;
    public event Action? QuitRequested;

    public TrayIconController(PinpointConfigStore configStore)
        : this(configStore, null, null, null)
    {
    }

    internal TrayIconController(
        PinpointConfigStore configStore,
        Func<uint, NativeMethods.NOTIFYICONDATAW, bool>? shellNotifyIcon = null,
        TimeSpan? retryInterval = null,
        string? storageBaseDirectory = null)
    {
        _configStore = configStore;
        _shellNotifyIcon = shellNotifyIcon ?? DefaultShellNotifyIcon;
        _retryInterval = retryInterval ?? TimeSpan.FromSeconds(3);
        _storageBaseDirectory = storageBaseDirectory;
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        var parameters = new HwndSourceParameters("PinpointTraySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
        _menu.Opened += (_, _) => RebuildMenu();
    }

    private static bool DefaultShellNotifyIcon(uint message, NativeMethods.NOTIFYICONDATAW data)
        => NativeMethods.Shell_NotifyIconW(message, ref data);

    public void UpdateIconVisibility()
    {
        var config = _configStore.Load();
        var needed = config.NeedsTrayIcon(IsShortcutRegistered);
        if (needed && !_iconAdded)
        {
            AddIcon(config);
        }
        else if (!needed)
        {
            StopRetryTimer();
            if (_iconAdded)
            {
                RemoveIcon();
            }
        }
        else if (needed && _iconAdded)
        {
            StopRetryTimer();
            UpdateTooltip(config.CaptureShortcut);
        }
    }

    public void RefreshThemeIcon()
    {
        if (!_iconAdded) return;
        ReplaceIconHandle();
        var config = _configStore.Load();
        var data = CreateNotifyData(config.CaptureShortcut);
        data.uFlags = NativeMethods.NIF_ICON | NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP;
        _shellNotifyIcon(NativeMethods.NIM_MODIFY, data);
    }

    public void UpdateTooltip(HotKeyShortcut shortcut)
    {
        if (!_iconAdded) return;
        var data = CreateNotifyData(shortcut);
        data.uFlags = NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP;
        _shellNotifyIcon(NativeMethods.NIM_MODIFY, data);
    }

    private void AddIcon(PinpointConfig config)
    {
        ReplaceIconHandle();
        // The shell refuses to add an icon it already has. That happens when TaskbarCreated is broadcast for a
        // display scale change, or when an earlier add timed out but went through. Start clean every time.
        DeleteShellIcon();
        var data = CreateNotifyData(config.CaptureShortcut);
        data.uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP | NativeMethods.NIF_SHOWTIP;
        data.uCallbackMessage = CallbackMessage;
        if (_shellNotifyIcon(NativeMethods.NIM_ADD, data))
        {
            data.uTimeoutOrVersion = NativeMethods.NOTIFYICON_VERSION_4;
            _shellNotifyIcon(NativeMethods.NIM_SETVERSION, data);
            _iconAdded = true;
            _retryAttempts = 0;
            StopRetryTimer();
        }
        else
        {
            ScheduleRetry();
        }
    }

    private void ScheduleRetry()
    {
        if (_retryAttempts >= MaxAddRetries)
        {
            StopRetryTimer();
            return;
        }
        if (_retryTimer is null)
        {
            _retryTimer = new DispatcherTimer { Interval = _retryInterval };
            _retryTimer.Tick += (_, _) =>
            {
                _retryTimer?.Stop();
                if (_iconAdded)
                {
                    _retryAttempts = 0;
                    return;
                }
                _retryAttempts++;
                UpdateIconVisibility();
            };
        }
        if (!_retryTimer.IsEnabled)
        {
            _retryTimer.Start();
        }
    }

    private void StopRetryTimer()
    {
        if (_retryTimer is not null)
        {
            _retryTimer.Stop();
        }
    }

    private void RemoveIcon()
    {
        StopRetryTimer();
        if (!_iconAdded) return;
        DeleteShellIcon();
        _iconAdded = false;
    }

    private void DeleteShellIcon()
    {
        var data = new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = _messageWindow.Handle,
            uID = TrayIconId
        };
        _shellNotifyIcon(NativeMethods.NIM_DELETE, data);
    }

    private void ReplaceIconHandle()
    {
        if (_iconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
        var darkTaskbar = ThemeManager.DetectSystemTaskbarDarkMode();
        _iconHandle = StatusGlyph.CreateIconHandle(32, lightGlyph: darkTaskbar);
    }

    private NativeMethods.NOTIFYICONDATAW CreateNotifyData(HotKeyShortcut shortcut)
    {
        var tip = L.Tr(
            $"Pinpoint · 区域截图 ({shortcut.DisplayString})",
            $"Pinpoint · Capture ({shortcut.DisplayString})");
        if (tip.Length > 120) tip = tip[..120];
        return new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = _messageWindow.Handle,
            uID = TrayIconId,
            hIcon = _iconHandle,
            szTip = tip
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            _iconAdded = false;
            _retryAttempts = 0;
            StopRetryTimer();
            UpdateIconVisibility();
            handled = true;
            return IntPtr.Zero;
        }
        if (msg == CallbackMessage)
        {
            var eventId = (int)(lParam.ToInt64() & 0xFFFF);
            if (eventId is NativeMethods.WM_RBUTTONUP or NativeMethods.WM_CONTEXTMENU)
            {
                handled = true;
                ShowContextMenu();
            }
            else if (eventId is NativeMethods.WM_LBUTTONUP or NativeMethods.NIN_SELECT or NativeMethods.NIN_KEYSELECT)
            {
                handled = true;
                ShowContextMenu();
            }
        }
        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        RebuildMenu();
        NativeMethods.SetForegroundWindow(_messageWindow.Handle);
        _menu.IsOpen = true;
    }

    public void RebuildMenu()
    {
        _menu.Items.Clear();
        _menu.SetResourceReference(Control.BackgroundProperty, "MenuBgBrush");
        _menu.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        _menu.SetResourceReference(Control.BorderBrushProperty, "CardBorderBrush");

        var config = _configStore.Load();
        var storage = new CaptureStorage(config.ExpandedCapturesDirectoryPath, _storageBaseDirectory);

        // Header
        _menu.Items.Add(MakeHeader("Pinpoint"));

        var captureItem = new MenuItem
        {
            Header = EscapeAccessKey(L.Tr(
                $"区域截图 ({config.CaptureShortcut.DisplayString})",
                $"Capture ({config.CaptureShortcut.DisplayString})"))
        };
        captureItem.Click += (_, _) => StartCaptureRequested?.Invoke();
        _menu.Items.Add(captureItem);

        if (!IsShortcutRegistered)
        {
            var conflict = new MenuItem
            {
                Header = EscapeAccessKey(L.Tr(
                    $"快捷键 {config.CaptureShortcut.DisplayString} 已被占用（点击更换）",
                    $"{config.CaptureShortcut.DisplayString} is used by another app (click to change)")),
                FontWeight = FontWeights.SemiBold
            };
            conflict.SetResourceReference(Control.ForegroundProperty, "DangerBrush");
            conflict.Click += (_, _) => OpenSettingsRequested?.Invoke();
            _menu.Items.Add(conflict);
        }

        _menu.Items.Add(new Separator());
        _menu.Items.Add(MakeHeader(L.Tr("最近截图", "Recent")));

        var entries = storage.LoadHistory().Take(8).ToList();
        if (entries.Count == 0)
        {
            _menu.Items.Add(new MenuItem
            {
                Header = L.Tr("暂无截图记录", "No captures yet"),
                IsEnabled = false
            });
        }
        else
        {
            foreach (var entry in entries)
            {
                var item = new MenuItem { Header = EscapeAccessKey(FormatEntryLabel(entry)) };

                var copyMd = new MenuItem { Header = L.Tr("复制 Markdown 指令", "Copy Markdown Instructions") };
                copyMd.Click += (_, _) => ClipboardService.TrySetText(entry.MarkdownPrompt, out _);
                item.Items.Add(copyMd);

                var copyImg = new MenuItem
                {
                    Header = L.Tr("复制标注图 (PNG)", "Copy Annotated Image (PNG)"),
                    IsEnabled = File.Exists(entry.ImagePath)
                };
                copyImg.Click += (_, _) => CopyHistoryImage(entry.ImagePath);
                item.Items.Add(copyImg);

                var canReopen = File.Exists(storage.SessionDocumentPath(entry.Id))
                                && !string.IsNullOrEmpty(entry.RawImagePath)
                                && File.Exists(entry.RawImagePath);
                if (canReopen)
                {
                    var reopen = new MenuItem { Header = L.Tr("重新打开批注…", "Reopen Annotations…") };
                    var id = entry.Id;
                    reopen.Click += (_, _) => ReopenEditRequested?.Invoke(id);
                    item.Items.Add(reopen);
                }

                item.Items.Add(new Separator());

                var reveal = new MenuItem
                {
                    Header = L.Tr("在文件资源管理器中显示", "Show in File Explorer"),
                    IsEnabled = File.Exists(entry.ImagePath)
                };
                reveal.Click += (_, _) => RevealInExplorer(entry.ImagePath);
                item.Items.Add(reveal);

                _menu.Items.Add(item);
            }
        }

        _menu.Items.Add(new Separator());

        var openDir = new MenuItem { Header = L.Tr("打开截图目录", "Open Captures Folder") };
        openDir.Click += (_, _) => OpenCapturesDirectoryRequested?.Invoke();
        _menu.Items.Add(openDir);

        var settings = new MenuItem { Header = L.Tr("设置…", "Settings…") };
        settings.Click += (_, _) => OpenSettingsRequested?.Invoke();
        _menu.Items.Add(settings);

        _menu.Items.Add(new Separator());

        var quit = new MenuItem { Header = L.Tr("退出 Pinpoint", "Quit Pinpoint") };
        quit.Click += (_, _) => QuitRequested?.Invoke();
        _menu.Items.Add(quit);
    }

    private static string EscapeAccessKey(string text) => text.Replace("_", "__");

    private static MenuItem MakeHeader(string text)
    {
        var item = new MenuItem
        {
            Header = text,
            IsEnabled = false,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold
        };
        return item;
    }

    private static string FormatEntryLabel(CaptureHistoryEntry entry)
    {
        var time = entry.CreatedAt.LocalDateTime.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        var app = string.IsNullOrWhiteSpace(entry.AppName) ? L.Tr("截图", "Screenshot") : entry.AppName;
        var count = entry.AnnotationCount > 0
            ? L.Tr($" · {entry.AnnotationCount} 处批注", $" · {entry.AnnotationCount} {(entry.AnnotationCount == 1 ? "note" : "notes")}")
            : "";
        var raw = $"{time}  {app}{count}";
        return raw.Length > 42 ? raw[..41] + "…" : raw;
    }

    private static void CopyHistoryImage(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var pixels = AnnotationRenderer.DecodePng(bytes);
            var bmp = Capture.CapturedDisplay.CreateFrozenBitmap(pixels);
            ClipboardService.TrySetPngImage(bytes, bmp);
        }
        catch { }
    }

    private static void RevealInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true
            });
        }
        catch { }
    }

    public void Dispose()
    {
        StopRetryTimer();
        RemoveIcon();
        if (_iconHandle != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Pinpoint.App.Capture;
using Pinpoint.App.Diagnostics;
using Pinpoint.App.Editor;
using Pinpoint.App.Rendering;
using Pinpoint.App.Shell;
using Pinpoint.App.Themes;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using AppLocalization = Pinpoint.Core.Models.Localization;

namespace Pinpoint.App;

public partial class App : Application
{
    private SingleInstanceManager? _singleInstance;
    private AppCoordinator? _coordinator;
    private bool _showingUnhandledError;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var galleryDir = GetOptionValue(e.Args, "--capture-gallery");
        if (!string.IsNullOrWhiteSpace(galleryDir))
        {
            RunFullGallery(galleryDir);
            return;
        }

        // Normal resident launch
        var instanceId = GetOptionValue(e.Args, "--instance-id");
        _singleInstance = new SingleInstanceManager(instanceId);
        if (!_singleInstance.IsPrimaryInstance)
        {
            _singleInstance.SignalPrimaryToReopen();
            _singleInstance.Dispose();
            Shutdown(0);
            return;
        }

        _coordinator = new AppCoordinator();
        _singleInstance.ReopenRequested += () => _coordinator.ShowSettings();
        SessionEnding += OnSessionEnding;
        _coordinator.Start();

        if (HasFlag(e.Args, "--open-settings"))
        {
            _coordinator.ShowSettings();
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (_showingUnhandledError)
        {
            return;
        }
        _showingUnhandledError = true;
        try
        {
            MessageBox.Show(
                L.Tr($"Pinpoint 遇到未预期的错误，但程序仍在运行：\n{e.Exception.Message}", $"Pinpoint encountered an unexpected error, but is still running:\n{e.Exception.Message}"),
                "Pinpoint",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _showingUnhandledError = false;
        }
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        if (_coordinator?.HasUnsavedEditorWork == true)
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(() => _coordinator.PromptUnsavedEditorOnSessionEnding());
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _coordinator?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private static void PumpUi(int ms)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < deadline)
        {
            Current?.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(20);
        }
    }

    private void RunFullGallery(string outputDir)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            var tempRoot = Path.Combine(Path.GetTempPath(), $"PinpointGallery-{Guid.NewGuid():N}");
            var capturesDir = Path.Combine(tempRoot, "captures");
            var configStore = new PinpointConfigStore(Path.Combine(tempRoot, "config.json"));
            configStore.Save(new PinpointConfig
            {
                CapturesDirectoryPath = capturesDir,
                CaptureShortcut = HotKeyShortcut.DefaultCapture,
                ShowTrayIcon = false
            });
            var storage = new CaptureStorage(capturesDir, tempRoot);
            storage.EnsureDirectoriesExist();

            // Seed real history files so the expanded submenu shows all actions enabled.
            var dummyPixels = new PixelBuffer(32, 32, PixelChannelOrder.Bgra32);
            for (var y = 0; y < 32; y++)
            {
                for (var x = 0; x < 32; x++)
                {
                    dummyPixels.WriteRaw(x, y, 59, 130, 246, 255);
                }
            }
            var dummyPng = AnnotationRenderer.EncodePng(dummyPixels);
            var sampleId = Guid.NewGuid();
            var sampleImgPath = Path.Combine(capturesDir, "2026-01-01_120000.png");
            var sampleRawPath = storage.RawCaptureFilePath(sampleId);
            storage.SavePng(dummyPng, sampleImgPath);
            storage.SavePng(dummyPng, sampleRawPath);
            storage.SaveDocumentState(new AnnotationDocument
            {
                Id = sampleId,
                ImagePath = sampleImgPath,
                RawImagePath = sampleRawPath,
                Geometry = new CaptureGeometry(new SizeD(32, 32), new SizeD(32, 32), 1.0)
            });

            storage.AppendHistory(new CaptureHistoryEntry
            {
                Id = Guid.NewGuid(),
                AppName = "Browser",
                AnnotationCount = 0,
                CreatedAt = DateTimeOffset.Now.AddHours(-3)
            });
            storage.AppendHistory(new CaptureHistoryEntry
            {
                Id = Guid.NewGuid(),
                AppName = "Code Editor",
                AnnotationCount = 1,
                CreatedAt = DateTimeOffset.Now.AddHours(-1)
            });
            storage.AppendHistory(new CaptureHistoryEntry
            {
                Id = sampleId,
                ImagePath = sampleImgPath,
                RawImagePath = sampleRawPath,
                AppName = "my_sample_app",
                AnnotationCount = 3,
                CreatedAt = DateTimeOffset.Now.AddMinutes(-5)
            });

            foreach (var lang in new[] { DisplayLanguage.Chinese, DisplayLanguage.English })
            {
                var isEn = lang == DisplayLanguage.English;
                AppLocalization.Use(lang);
                var (backdrop, sampleWin) = SampleSceneFactory.BuildDesktopBackdrop(isEn, 1280, 800);
                var sampleApp = SampleSceneFactory.BuildSampleAppWindow(isEn, 760, 440);
                var samplePixels = ScreenshotHelper.RenderVisualToPixelBuffer(sampleApp, 760, 440);

                foreach (var isDark in new[] { false, true })
                {
                    ThemeManager.Apply(isDark);
                    var suffix = $"{(isEn ? "en" : "zh")}-{(isDark ? "dark" : "light")}";

                    // 1. Selection
                    var monitor = new MonitorDescriptor(1, new RectD(0, 0, 1280, 800), 1.0);
                    using (var display = new CapturedDisplay(monitor, backdrop))
                    {
                        var overlay = new SelectionOverlayWindow(display, [sampleWin]) { Width = 1280, Height = 800 };
                        overlay.SetPreviewHover(sampleWin, new Point(520, 420));
                        ScreenshotHelper.SaveVisualPng((FrameworkElement)overlay.Content, 1280, 800, Path.Combine(outputDir, $"selection-{suffix}.png"));
                        overlay.Close();
                    }

                    // 2. Editor
                    var doc = new AnnotationDocument
                    {
                        ImagePath = sampleImgPath,
                        Geometry = new CaptureGeometry(new SizeD(760, 440), new SizeD(760, 440), 1.0),
                        SourceContext = new SourceWindowContext
                        {
                            AppName = "Sample App",
                            WindowTitle = isEn ? "General Settings" : "通用设置",
                            WindowLogicalSize = new SizeD(760, 440),
                            DisplayID = 1,
                            ScaleFactor = 1.0
                        },
                        BadgeTheme = BadgeColorTheme.Vermilion
                    };
                    var editor = new AnnotationEditorWindow(samplePixels, doc, configStore, storage);
                    editor.SeedPreviewState(
                        annotations:
                        [
                            new AnnotationItem { Kind = AnnotationKind.Box, Point = new PointD(222, 94), Size = new SizeD(506, 52), Comment = isEn ? "Change row height to 44px" : "这一行高度改成 44px", SrgbColor = new SRGBColor(255, 255, 255), OcrText = isEn ? "Open last project on launch" : "启动时打开上次的项目" },
                            new AnnotationItem { Kind = AnnotationKind.Arrow, Point = new PointD(620, 396), TailPoint = new PointD(528, 412), Comment = isEn ? "Set button radius to 8px" : "主按钮圆角改为 8px", SrgbColor = new SRGBColor(59, 130, 246), OcrText = isEn ? "Save Changes" : "保存更改" },
                            new AnnotationItem { Kind = AnnotationKind.Pin, Point = new PointD(138, 102), Comment = "", SrgbColor = new SRGBColor(233, 235, 240), OcrText = isEn ? "Appearance" : "外观" }
                        ],
                        redactions: [new RedactionRegion(new RectD(226, 304, 210, 22))],
                        globalNote: isEn ? "Keep dark contrast and current spacing" : "保持深色模式对比度与现有间距风格",
                        ocrStatus: isEn ? "Text found: 12" : "已识别 12 处文字");
                    ScreenshotHelper.SaveVisualPng((FrameworkElement)editor.Content, 1140, 600, Path.Combine(outputDir, $"editor-{suffix}.png"));
                    editor.Close();

                    // 3. Settings
                    var settings = new SettingsWindow(configStore)
                    {
                        OcrAvailabilityNoteProvider = () => isEn ? "System OCR ready (sample preview)." : "系统文字识别已就绪（示例预览）。"
                    };
                    settings.RefreshFromStore();
                    var sContent = (FrameworkElement)settings.Content;
                    sContent.Measure(new Size(540, double.PositiveInfinity));
                    var sh = Math.Max(480, Math.Ceiling(sContent.DesiredSize.Height));
                    ScreenshotHelper.SaveVisualPng(sContent, 540, sh, Path.Combine(outputDir, $"settings-{suffix}.png"));
                    settings.Close();

                    // 4. Real Tray ContextMenu + expanded recent submenu captured from screen
                    using var tray = new TrayIconController(configStore, shellNotifyIcon: (_, _) => true, storageBaseDirectory: tempRoot)
                    {
                        IsShortcutRegistered = false
                    };
                    var hostWin = new Window
                    {
                        WindowStyle = WindowStyle.None,
                        ResizeMode = ResizeMode.NoResize,
                        ShowInTaskbar = false,
                        Topmost = true,
                        Left = 60,
                        Top = 60,
                        Width = 760,
                        Height = 480
                    };
                    hostWin.SetResourceReference(Control.BackgroundProperty, "WindowBgBrush");
                    hostWin.Show();
                    PumpUi(150);

                    tray.ContextMenu.PlacementTarget = hostWin;
                    tray.ContextMenu.Placement = PlacementMode.Relative;
                    tray.ContextMenu.HorizontalOffset = 20;
                    tray.ContextMenu.VerticalOffset = 20;
                    tray.ContextMenu.StaysOpen = true;
                    tray.RebuildMenu();
                    tray.ContextMenu.IsOpen = true;
                    PumpUi(220);

                    var firstRecent = tray.ContextMenu.Items.OfType<MenuItem>().FirstOrDefault(m => m.HasItems);
                    if (firstRecent is not null)
                    {
                        firstRecent.IsSubmenuOpen = true;
                        PumpUi(250);
                    }

                    var tl = hostWin.PointToScreen(new Point(0, 0));
                    var br = hostWin.PointToScreen(new Point(hostWin.ActualWidth, hostWin.ActualHeight));
                    var shot = ScreenCaptureService.CaptureRegionPhysical(new RectD(tl.X, tl.Y, br.X - tl.X, br.Y - tl.Y));
                    File.WriteAllBytes(Path.Combine(outputDir, $"tray-{suffix}.png"), AnnotationRenderer.EncodePng(shot));

                    if (firstRecent is not null)
                    {
                        firstRecent.IsSubmenuOpen = false;
                    }
                    tray.ContextMenu.IsOpen = false;
                    hostWin.Close();
                    PumpUi(80);
                }
            }

            try { Directory.Delete(tempRoot, recursive: true); } catch { }
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Shutdown(1);
        }
    }

    private static string? GetOptionValue(string[] args, string option)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], option, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static bool HasFlag(string[] args, string flag)
        => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
}

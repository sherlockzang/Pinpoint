using System.IO;
using System.Windows;
using Pinpoint.App.Capture;
using Pinpoint.App.Diagnostics;
using Pinpoint.App.Editor;
using Pinpoint.App.Shell;
using Pinpoint.App.Themes;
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

        var step6Dir = GetOptionValue(e.Args, "--screenshot-step6");
        if (!string.IsNullOrWhiteSpace(step6Dir))
        {
            RunStep6Screenshots(step6Dir);
            return;
        }

        var editorDir = GetOptionValue(e.Args, "--screenshot-editor");
        if (!string.IsNullOrWhiteSpace(editorDir))
        {
            RunEditorScreenshots(editorDir);
            return;
        }

        var selectionDir = GetOptionValue(e.Args, "--screenshot-selection");
        if (!string.IsNullOrWhiteSpace(selectionDir))
        {
            RunSelectionScreenshots(selectionDir);
            return;
        }

        var smokePath = GetOptionValue(e.Args, "--smoke-screenshot");
        if (!string.IsNullOrWhiteSpace(smokePath))
        {
            var window = new MainWindow();
            window.Show();
            if (window.Content is FrameworkElement content)
            {
                ScreenshotHelper.SaveVisualPng(content, window.ActualWidth, window.ActualHeight, smokePath);
            }
            window.Close();
            Shutdown(0);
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

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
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

    private void RunSelectionScreenshots(string outputDir)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            foreach (var lang in new[] { DisplayLanguage.Chinese, DisplayLanguage.English })
            {
                AppLocalization.Use(lang);
                var isEn = lang == DisplayLanguage.English;
                var (backdrop, sampleWin) = SampleSceneFactory.BuildDesktopBackdrop(isEn, 1280, 800);
                var monitor = new MonitorDescriptor(1, new RectD(0, 0, 1280, 800), 1.0);
                using var display = new CapturedDisplay(monitor, backdrop);
                var overlay = new SelectionOverlayWindow(display, [sampleWin]) { Width = 1280, Height = 800 };
                overlay.SetPreviewHover(sampleWin, new Point(520, 420));
                ScreenshotHelper.SaveVisualPng(
                    (FrameworkElement)overlay.Content,
                    1280,
                    800,
                    Path.Combine(outputDir, $"selection-{(isEn ? "en" : "zh")}.png"));
                overlay.Close();
            }
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Shutdown(1);
        }
    }

    private void RunEditorScreenshots(string outputDir)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            var tempRoot = Path.Combine(Path.GetTempPath(), $"PinpointGallery-{Guid.NewGuid():N}");
            var configStore = new PinpointConfigStore(Path.Combine(tempRoot, "config.json"));
            var storage = new CaptureStorage(Path.Combine(tempRoot, "captures"), tempRoot);

            foreach (var lang in new[] { DisplayLanguage.Chinese, DisplayLanguage.English })
            {
                var isEn = lang == DisplayLanguage.English;
                AppLocalization.Use(lang);
                var sampleApp = SampleSceneFactory.BuildSampleAppWindow(isEn, 760, 440);
                var samplePixels = ScreenshotHelper.RenderVisualToPixelBuffer(sampleApp, 760, 440);

                foreach (var isDark in new[] { false, true })
                {
                    ThemeManager.Apply(isDark);
                    var doc = new AnnotationDocument
                    {
                        ImagePath = @"C:\Users\demo\.pinpoint\captures\sample.png",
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
                            new AnnotationItem
                            {
                                Kind = AnnotationKind.Box,
                                Point = new PointD(222, 94),
                                Size = new SizeD(506, 52),
                                Comment = isEn ? "Change row height to 44px" : "这一行高度改成 44px",
                                SrgbColor = new SRGBColor(255, 255, 255),
                                OcrText = isEn ? "Open last project on launch" : "启动时打开上次的项目"
                            },
                            new AnnotationItem
                            {
                                Kind = AnnotationKind.Arrow,
                                Point = new PointD(620, 396),
                                TailPoint = new PointD(528, 412),
                                Comment = isEn ? "Set button radius to 8px" : "主按钮圆角改为 8px",
                                SrgbColor = new SRGBColor(59, 130, 246),
                                OcrText = isEn ? "Save Changes" : "保存更改"
                            },
                            new AnnotationItem
                            {
                                Kind = AnnotationKind.Pin,
                                Point = new PointD(138, 102),
                                Comment = "",
                                SrgbColor = new SRGBColor(233, 235, 240),
                                OcrText = isEn ? "Appearance" : "外观"
                            }
                        ],
                        redactions: [new RedactionRegion(new RectD(226, 304, 210, 22))],
                        globalNote: isEn ? "Keep dark contrast and current spacing" : "保持深色模式对比度与现有间距风格",
                        ocrStatus: isEn ? "Text found: 12" : "已识别 12 处文字");

                    ScreenshotHelper.SaveVisualPng(
                        (FrameworkElement)editor.Content,
                        1140,
                        600,
                        Path.Combine(outputDir, $"editor-{(isEn ? "en" : "zh")}-{(isDark ? "dark" : "light")}.png"));
                    editor.Close();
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

    private void RunStep6Screenshots(string outputDir)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            var tempRoot = Path.Combine(Path.GetTempPath(), $"PinpointStep6-{Guid.NewGuid():N}");
            var configStore = new PinpointConfigStore(Path.Combine(tempRoot, "config.json"));
            configStore.Save(new PinpointConfig
            {
                CapturesDirectoryPath = Path.Combine(tempRoot, "captures"),
                CaptureShortcut = HotKeyShortcut.DefaultCapture,
                ShowTrayIcon = false // so hint text is visible and verified too!
            });

            var sampleEntries = new[]
            {
                new CaptureHistoryEntry { AppName = "Sample App", AnnotationCount = 3, CreatedAt = DateTimeOffset.Now.AddMinutes(-5) },
                new CaptureHistoryEntry { AppName = "Code Editor", AnnotationCount = 1, CreatedAt = DateTimeOffset.Now.AddHours(-1) },
                new CaptureHistoryEntry { AppName = "Browser", AnnotationCount = 0, CreatedAt = DateTimeOffset.Now.AddHours(-3) }
            };

            foreach (var lang in new[] { DisplayLanguage.Chinese, DisplayLanguage.English })
            {
                var isEn = lang == DisplayLanguage.English;
                AppLocalization.Use(lang);

                foreach (var isDark in new[] { false, true })
                {
                    ThemeManager.Apply(isDark);
                    var suffix = $"{(isEn ? "en" : "zh")}-{(isDark ? "dark" : "light")}";

                    var settings = new SettingsWindow(configStore)
                    {
                        OcrAvailabilityNoteProvider = () => isEn
                            ? "System OCR ready (sample preview)."
                            : "系统文字识别已就绪（示例预览）。"
                    };
                    settings.RefreshFromStore();
                    var content = (FrameworkElement)settings.Content;
                    content.Measure(new Size(540, double.PositiveInfinity));
                    var h = Math.Max(480, Math.Ceiling(content.DesiredSize.Height));
                    ScreenshotHelper.SaveVisualPng(content, 540, h, Path.Combine(outputDir, $"settings-{suffix}.png"));
                    settings.Close();

                    var trayCard = TrayIconController.BuildMenuPreviewCard(
                        HotKeyShortcut.DefaultCapture,
                        shortcutTaken: true,
                        sampleEntries);
                    trayCard.Measure(new Size(400, double.PositiveInfinity));
                    var th = Math.Ceiling(trayCard.DesiredSize.Height);
                    ScreenshotHelper.SaveVisualPng(trayCard, 400, th, Path.Combine(outputDir, $"tray-{suffix}.png"));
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

    private void RunFullGallery(string outputDir)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            var tempRoot = Path.Combine(Path.GetTempPath(), $"PinpointGallery-{Guid.NewGuid():N}");
            var configStore = new PinpointConfigStore(Path.Combine(tempRoot, "config.json"));
            configStore.Save(new PinpointConfig
            {
                CapturesDirectoryPath = Path.Combine(tempRoot, "captures"),
                CaptureShortcut = HotKeyShortcut.DefaultCapture,
                ShowTrayIcon = false
            });
            var storage = new CaptureStorage(Path.Combine(tempRoot, "captures"), tempRoot);
            var sampleEntries = new[]
            {
                new CaptureHistoryEntry { AppName = "Sample App", AnnotationCount = 3, CreatedAt = DateTimeOffset.Now.AddMinutes(-5) },
                new CaptureHistoryEntry { AppName = "Code Editor", AnnotationCount = 1, CreatedAt = DateTimeOffset.Now.AddHours(-1) },
                new CaptureHistoryEntry { AppName = "Browser", AnnotationCount = 0, CreatedAt = DateTimeOffset.Now.AddHours(-3) }
            };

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
                        ImagePath = @"C:\Users\demo\.pinpoint\captures\sample.png",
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

                    // 4. Tray menu
                    var trayCard = TrayIconController.BuildMenuPreviewCard(HotKeyShortcut.DefaultCapture, shortcutTaken: true, sampleEntries);
                    trayCard.Measure(new Size(400, double.PositiveInfinity));
                    var th = Math.Ceiling(trayCard.DesiredSize.Height);
                    ScreenshotHelper.SaveVisualPng(trayCard, 400, th, Path.Combine(outputDir, $"tray-{suffix}.png"));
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

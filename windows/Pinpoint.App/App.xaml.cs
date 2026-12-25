using System.IO;
using System.Windows;
using System.Windows.Threading;
using Pinpoint.App.Capture;
using Pinpoint.App.Diagnostics;
using Pinpoint.App.Editor;
using Pinpoint.App.Themes;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using AppLocalization = Pinpoint.Core.Models.Localization;

namespace Pinpoint.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        if (!string.IsNullOrWhiteSpace(smokePath))
        {
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                try
                {
                    if (window.Content is FrameworkElement content)
                    {
                        ScreenshotHelper.SaveVisualPng(content, window.ActualWidth, window.ActualHeight, smokePath);
                    }
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    Shutdown(1);
                }
            });
        }
        else
        {
            window.Closed += (_, _) => Shutdown(0);
        }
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
                var overlay = new SelectionOverlayWindow(display, [sampleWin])
                {
                    Width = 1280,
                    Height = 800
                };
                overlay.SetPreviewHover(sampleWin, new Point(520, 420));
                var suffix = isEn ? "en" : "zh";
                ScreenshotHelper.SaveVisualPng(
                    (FrameworkElement)overlay.Content,
                    1280,
                    800,
                    Path.Combine(outputDir, $"selection-{suffix}.png"));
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
                        redactions:
                        [
                            new RedactionRegion(new RectD(226, 304, 210, 22))
                        ],
                        globalNote: isEn ? "Keep dark contrast and current spacing" : "保持深色模式对比度与现有间距风格",
                        ocrStatus: isEn ? "Text found: 12" : "已识别 12 处文字");

                    var name = $"editor-{(isEn ? "en" : "zh")}-{(isDark ? "dark" : "light")}.png";
                    ScreenshotHelper.SaveVisualPng(
                        (FrameworkElement)editor.Content,
                        1140,
                        600,
                        Path.Combine(outputDir, name));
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
}

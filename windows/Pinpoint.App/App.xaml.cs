using System.IO;
using System.Windows;
using System.Windows.Threading;
using Pinpoint.App.Capture;
using Pinpoint.App.Diagnostics;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;

namespace Pinpoint.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
                Pinpoint.Core.Models.Localization.Use(lang);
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

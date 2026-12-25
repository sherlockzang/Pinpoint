using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Pinpoint.App.Capture;
using Pinpoint.App.Editor;
using Pinpoint.App.Shell;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.App.Tests;

public class MemoryAndInstanceTests
{
    private static void PumpUi()
    {
        Application.Current?.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
    }

    [Fact]
    public void SingleInstanceSecondLaunchSignalsPrimary()
    {
        var id = $"pinpoint-ipc-test-{Guid.NewGuid():N}";
        using var primary = new SingleInstanceManager(id);
        Assert.True(primary.IsPrimaryInstance);

        using var secondary = new SingleInstanceManager(id);
        Assert.False(secondary.IsPrimaryInstance);
        Assert.True(secondary.SignalPrimaryToReopen());
    }

    [Fact]
    public void ThirtyConsecutiveCaptureAndCloseCyclesDoNotLeakMemory()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointMem-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var configStore = new PinpointConfigStore(Path.Combine(root, "config.json"));
                configStore.Save(new PinpointConfig { EnableAutoOCR = false, ShowTrayIcon = false });
                var storage = new CaptureStorage(Path.Combine(root, "captures"), root);

                // Warm up & establish baseline at cycle 5, then verify cycle 30 does not climb unboundedly.
                long baselineManaged = 0;
                long baselinePrivate = 0;
                var editors = new List<WeakReference>();

                for (var i = 0; i < 30; i++)
                {
                    var displays = ScreenCaptureService.CaptureAllDisplays();
                    PixelBuffer cropped;
                    CaptureGeometry geometry;
                    try
                    {
                        Assert.NotEmpty(displays);
                        var first = displays[0];
                        var overlay = new SelectionOverlayWindow(first, []);
                        overlay.Show();
                        PumpUi();

                        var cropW = Math.Min(400, first.Pixels!.Width);
                        var cropH = Math.Min(300, first.Pixels!.Height);
                        cropped = first.CropPhysical(new RectD(0, 0, cropW, cropH));
                        Assert.Equal(cropW, cropped.Width);
                        Assert.Equal(cropH, cropped.Height);

                        geometry = new CaptureGeometry(
                            new SizeD(cropW / first.ScaleFactor, cropH / first.ScaleFactor),
                            new SizeD(cropW, cropH),
                            first.ScaleFactor);

                        overlay.Close();
                    }
                    finally
                    {
                        foreach (var d in displays) d.Dispose();
                    }

                    var doc = new AnnotationDocument
                    {
                        Geometry = geometry,
                        BadgeTheme = BadgeColorTheme.Vermilion
                    };
                    var editor = new AnnotationEditorWindow(cropped, doc, configStore, storage)
                    {
                        ConfirmDiscardPrompt = _ => true
                    };
                    editors.Add(new WeakReference(editor));
                    editor.Show();
                    editor.AddAnnotationForTest(new AnnotationItem
                    {
                        Kind = AnnotationKind.Pin,
                        Point = new PointD(40, 40),
                        Comment = $"Cycle {i}"
                    });
                    editor.Close();
                    PumpUi();

                    if (i == 4)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        baselineManaged = GC.GetTotalMemory(forceFullCollection: true);
                        baselinePrivate = Process.GetCurrentProcess().PrivateMemorySize64;
                    }
                }

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var finalManaged = GC.GetTotalMemory(forceFullCollection: true);
                var finalPrivate = Process.GetCurrentProcess().PrivateMemorySize64;

                var managedDeltaMb = (finalManaged - baselineManaged) / (1024.0 * 1024.0);
                var privateDeltaMb = (finalPrivate - baselinePrivate) / (1024.0 * 1024.0);

                // The crops are small, so a leaked editor would hide below the limits. Count them too.
                var aliveEditors = editors.Count(e => e.IsAlive);
                Assert.True(aliveEditors <= 2, $"{aliveEditors} of 30 closed editors are still in memory.");
                Assert.True(managedDeltaMb < 40.0, $"Managed memory grew by {managedDeltaMb:F1} MB across 25 full cycles.");
                Assert.True(privateDeltaMb < 128.0, $"Private memory grew by {privateDeltaMb:F1} MB across 25 full cycles.");
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }
}

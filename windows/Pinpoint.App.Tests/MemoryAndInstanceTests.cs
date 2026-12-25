using System.Diagnostics;
using Pinpoint.App.Capture;
using Pinpoint.App.Shell;
using Pinpoint.Core.Geometry;
using Xunit;

namespace Pinpoint.App.Tests;

public class MemoryAndInstanceTests
{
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
        // Warm up & establish baseline at cycle 5, then verify cycle 30 does not climb unboundedly.
        long baselineManaged = 0;
        long baselinePrivate = 0;

        for (var i = 0; i < 30; i++)
        {
            var displays = ScreenCaptureService.CaptureAllDisplays();
            try
            {
                Assert.NotEmpty(displays);
                var first = displays[0];
                var cropW = Math.Min(400, first.Pixels!.Width);
                var cropH = Math.Min(300, first.Pixels!.Height);
                var cropped = first.CropPhysical(new RectD(0, 0, cropW, cropH));
                Assert.Equal(cropW, cropped.Width);
                Assert.Equal(cropH, cropped.Height);
            }
            finally
            {
                foreach (var d in displays) d.Dispose();
            }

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

        Assert.True(managedDeltaMb < 32.0, $"Managed memory grew by {managedDeltaMb:F1} MB across 25 cycles.");
        Assert.True(privateDeltaMb < 96.0, $"Private memory grew by {privateDeltaMb:F1} MB across 25 cycles.");
    }
}

using System.Windows;
using System.Windows.Input;
using Pinpoint.App.Capture;
using Pinpoint.Core.Color;
using Pinpoint.Core.Geometry;
using Xunit;

namespace Pinpoint.App.Tests;

public class MultiMonitorSelectionTests
{
    private static CapturedDisplay MakeSolidDisplay(uint id, double x, byte r, byte g, byte b)
    {
        var pixels = new PixelBuffer(400, 300, PixelChannelOrder.Bgra32);
        for (var y = 0; y < 300; y++)
        {
            for (var px = 0; px < 400; px++)
            {
                pixels.WriteRaw(px, y, r, g, b, 255);
            }
        }
        return new CapturedDisplay(new MonitorDescriptor(id, new RectD(x, 0, 400, 300), 1.0), pixels);
    }

    [Fact]
    public void LeavingFirstMonitorClearsCrosshairAndLoupeWhenNotDragging()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var d1 = MakeSolidDisplay(1, 0, 255, 0, 0);
            var d2 = MakeSolidDisplay(2, 400, 0, 0, 255);
            var w1 = new SelectionOverlayWindow(d1, []);
            var w2 = new SelectionOverlayWindow(d2, []);
            try
            {
                w1.Show();
                w2.Show();
                w1.UpdateCursorAt(new Point(100, 100));

                var vLine1 = (UIElement)w1.FindName("VerticalLine")!;
                var loupe1 = (UIElement)w1.FindName("LoupeCard")!;
                Assert.Equal(Visibility.Visible, vLine1.Visibility);
                Assert.Equal(Visibility.Visible, loupe1.Visibility);

                // Raise real MouseLeave on window 1 and MouseEnter on window 2
                w1.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseLeaveEvent });
                Assert.Equal(Visibility.Collapsed, vLine1.Visibility);
                Assert.Equal(Visibility.Collapsed, loupe1.Visibility);
            }
            finally
            {
                w1.Close();
                w2.Close();
                d1.Dispose();
                d2.Dispose();
            }
        });
    }

    [Fact]
    public void EnteringSecondMonitorGivesItFocusSoEnterAndCUseSecondMonitor()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var d1 = MakeSolidDisplay(1, 0, 255, 0, 0);   // #FF0000
            var d2 = MakeSolidDisplay(2, 400, 0, 0, 255); // #0000FF
            var w1 = new SelectionOverlayWindow(d1, []);
            var w2 = new SelectionOverlayWindow(d2, []);
            SelectionOverlayWindow? lastFocused = null;
            try
            {
                w1.Show();
                w2.Show();
                w1.Activated += (_, _) => lastFocused = w1;
                w2.Activated += (_, _) => lastFocused = w2;

                w1.UpdateCursorAt(new Point(80, 80));
                w1.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseLeaveEvent });
                w2.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseEnterEvent });

                // On the current code, OnMouseEnter is not overridden so w2 is never focused/activated.
                Assert.Same(w2, lastFocused);
            }
            finally
            {
                w1.Close();
                w2.Close();
                d1.Dispose();
                d2.Dispose();
            }
        });
    }
}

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
    public void LeavingFirstMonitorClearsCrosshairAndLoupeWhenNotDraggingButKeepsWhileDragging()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var d1 = MakeSolidDisplay(1, 0, 255, 0, 0);
            var w1 = new SelectionOverlayWindow(d1, []);
            try
            {
                w1.Show();
                w1.UpdateCursorAt(new Point(100, 100));
                Assert.True(w1.IsCrosshairVisible);
                Assert.True(w1.IsLoupeVisible);

                // Not dragging -> clears crosshair & loupe
                w1.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseLeaveEvent });
                Assert.False(w1.IsCrosshairVisible);
                Assert.False(w1.IsLoupeVisible);

                // Dragging -> MUST NOT clear crosshair & loupe
                w1.BeginDragForTest(new Point(50, 50));
                Assert.True(w1.IsCrosshairVisible);
                Assert.True(w1.IsLoupeVisible);
                w1.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseLeaveEvent });
                Assert.True(w1.IsCrosshairVisible);
                Assert.True(w1.IsLoupeVisible);
            }
            finally
            {
                w1.Close();
                d1.Dispose();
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
            var controller = new SelectionOverlayController();
            SelectionResult? captured = null;
            try
            {
                controller.Present([d1, d2], [], r => captured = r, () => { });
                var w1 = controller.ActiveOverlay;
                SelectionOverlayWindow? lastActivated = null;
                w1!.ActivatedByMouse += w => lastActivated = w;

                // Simulate finding second overlay via Application.Current.Windows
                var w2 = Application.Current.Windows.OfType<SelectionOverlayWindow>()
                    .First(w => w.Display.DisplayId == 2);
                var w1Ref = Application.Current.Windows.OfType<SelectionOverlayWindow>()
                    .First(w => w.Display.DisplayId == 1);
                w2.ActivatedByMouse += w => lastActivated = w;

                w1Ref.UpdateCursorAt(new Point(80, 80));
                w1Ref.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseLeaveEvent });
                w2.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseEnterEvent });
                w2.UpdateCursorAt(new Point(120, 120));

                Assert.Same(w2, lastActivated);
                Assert.Same(w2, controller.ActiveOverlay);
                Assert.False(w1Ref.IsCrosshairVisible);
                Assert.Equal("#0000FF", controller.ActiveOverlay!.CurrentSampledColor.Hex);

                // Press Enter on the active overlay -> must capture Display 2 (#0000FF)
                var enterEvt = new KeyEventArgs(
                    Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(controller.ActiveOverlay)!,
                    Environment.TickCount,
                    Key.Enter)
                {
                    RoutedEvent = UIElement.PreviewKeyDownEvent
                };
                controller.ActiveOverlay.RaiseEvent(enterEvt);

                Assert.NotNull(captured);
                var center = ColorSampler.SampleSrgb(captured!.CroppedPixels, 100, 100);
                Assert.Equal("#0000FF", center?.Hex);
            }
            finally
            {
                controller.Dismiss();
            }
        });
    }
}

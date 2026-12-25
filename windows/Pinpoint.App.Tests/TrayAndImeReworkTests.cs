using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinpoint.App.Capture;
using Pinpoint.App.Editor;
using Pinpoint.App.Interop;
using Pinpoint.App.Shell;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.App.Tests;

public class TrayAndImeReworkTests
{
    private static void PumpDispatcher(TimeSpan duration)
    {
        var deadline = DateTime.UtcNow + duration;
        while (DateTime.UtcNow < deadline)
        {
            Application.Current?.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(15);
        }
    }

    [Fact]
    public void TaskbarCreatedReAddsVisibleTrayIcon()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointTrayTaskbar-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var configStore = new PinpointConfigStore(Path.Combine(root, "config.json"));
                configStore.Save(new PinpointConfig { ShowTrayIcon = true });

                var addCount = 0;
                using var tray = new TrayIconController(configStore, shellNotifyIcon: (msg, _) =>
                {
                    if (msg == NativeMethods.NIM_ADD) addCount++;
                    return true;
                }, storageBaseDirectory: root)
                {
                    IsShortcutRegistered = true
                };

                tray.UpdateIconVisibility();
                Assert.Equal(1, addCount);
                Assert.True(tray.IsIconAdded);

                var taskbarCreated = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
                Assert.NotEqual(0u, taskbarCreated);
                NativeMethods.SendMessageW(tray.MessageWindowHandle, taskbarCreated, IntPtr.Zero, IntPtr.Zero);

                Assert.Equal(2, addCount);
                Assert.True(tray.IsIconAdded);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void TaskbarCreatedDoesNotAddIconWhenHiddenAndShortcutRegistered()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointTrayHidden-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var configStore = new PinpointConfigStore(Path.Combine(root, "config.json"));
                configStore.Save(new PinpointConfig { ShowTrayIcon = false });

                var addCount = 0;
                using var tray = new TrayIconController(configStore, shellNotifyIcon: (msg, _) =>
                {
                    if (msg == NativeMethods.NIM_ADD) addCount++;
                    return true;
                }, storageBaseDirectory: root)
                {
                    IsShortcutRegistered = true
                };

                tray.UpdateIconVisibility();
                Assert.Equal(0, addCount);
                Assert.False(tray.IsIconAdded);

                var taskbarCreated = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
                NativeMethods.SendMessageW(tray.MessageWindowHandle, taskbarCreated, IntPtr.Zero, IntPtr.Zero);

                Assert.Equal(0, addCount);
                Assert.False(tray.IsIconAdded);

                // If shortcut is NOT registered, hidden icon must come back and be re-added on TaskbarCreated.
                tray.IsShortcutRegistered = false;
                tray.UpdateIconVisibility();
                Assert.Equal(1, addCount);
                NativeMethods.SendMessageW(tray.MessageWindowHandle, taskbarCreated, IntPtr.Zero, IntPtr.Zero);
                Assert.Equal(2, addCount);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void InitialNimAddFailureRetriesUntilSucceeded()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointTrayRetry-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var configStore = new PinpointConfigStore(Path.Combine(root, "config.json"));
                configStore.Save(new PinpointConfig { ShowTrayIcon = true });

                var addCount = 0;
                using var tray = new TrayIconController(
                    configStore,
                    shellNotifyIcon: (msg, _) =>
                    {
                        if (msg == NativeMethods.NIM_ADD)
                        {
                            addCount++;
                            return addCount >= 2;
                        }
                        return true;
                    },
                    retryInterval: TimeSpan.FromMilliseconds(40),
                    storageBaseDirectory: root);

                tray.UpdateIconVisibility();
                Assert.Equal(1, addCount);
                Assert.False(tray.IsIconAdded);

                var deadline = DateTime.UtcNow.AddMilliseconds(600);
                while (!tray.IsIconAdded && DateTime.UtcNow < deadline)
                {
                    PumpDispatcher(TimeSpan.FromMilliseconds(30));
                }

                Assert.True(tray.IsIconAdded, "Tray icon should have been added after retry.");
                Assert.True(addCount >= 2, $"Expected at least 2 NIM_ADD attempts, got {addCount}.");
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void HistoryAppNameUnderscoresAreEscapedInTrayMenu()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointTrayUnderscore-{Guid.NewGuid():N}");
            var capturesDir = Path.Combine(root, "captures");
            Directory.CreateDirectory(capturesDir);
            try
            {
                var configStore = new PinpointConfigStore(Path.Combine(root, "config.json"));
                configStore.Save(new PinpointConfig
                {
                    CapturesDirectoryPath = capturesDir,
                    ShowTrayIcon = true
                });

                var storage = new CaptureStorage(capturesDir, root);
                storage.AppendHistory(new CaptureHistoryEntry
                {
                    Id = Guid.NewGuid(),
                    CreatedAt = DateTimeOffset.Now,
                    AppName = "my_cool_app",
                    AnnotationCount = 2
                });

                using var tray = new TrayIconController(configStore, shellNotifyIcon: (_, _) => true, storageBaseDirectory: root);
                tray.RebuildMenu();

                var item = tray.ContextMenu.Items
                    .OfType<MenuItem>()
                    .FirstOrDefault(m => m.Header is string s && s.Contains("my", StringComparison.Ordinal));
                Assert.NotNull(item);
                var header = (string)item!.Header;
                Assert.Contains("my__cool__app", header, StringComparison.Ordinal);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void CanvasAndSelectionDisableImeWithoutForcingThreadImeStateOff()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var pixels = new PixelBuffer(64, 48, PixelChannelOrder.Bgra32);
            var geom = new CaptureGeometry(new SizeD(64, 48), new SizeD(64, 48), 1.0);
            var canvas = new AnnotationCanvasControl(pixels, geom, BadgeColorTheme.Vermilion);

            Assert.False(InputMethod.GetIsInputMethodEnabled(canvas));
            Assert.NotEqual(InputMethodState.Off, InputMethod.GetPreferredImeState(canvas));

            using var display = new CapturedDisplay(new MonitorDescriptor(1, new RectD(0, 0, 64, 48), 1.0), pixels);
            var overlay = new SelectionOverlayWindow(display, []);
            try
            {
                Assert.False(InputMethod.GetIsInputMethodEnabled(overlay));
                Assert.NotEqual(InputMethodState.Off, InputMethod.GetPreferredImeState(overlay));
            }
            finally
            {
                overlay.Close();
            }
        });
    }
}

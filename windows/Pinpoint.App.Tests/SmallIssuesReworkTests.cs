using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Pinpoint.App.Editor;
using Pinpoint.App.Interop;
using Pinpoint.App.Rendering;
using Pinpoint.App.Shell;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.App.Tests;

/// <summary>Runs alone: these tests redirect Pinpoint's folders and observe garbage collection.</summary>
[CollectionDefinition(nameof(IsolatedCoordinatorCollection), DisableParallelization = true)]
public sealed class IsolatedCoordinatorCollection;

[Collection(nameof(IsolatedCoordinatorCollection))]
public class SmallIssuesReworkTests
{
    /// <summary>A real coordinator whose settings and captures live in a temporary folder.</summary>
    private sealed class IsolatedCoordinator : IDisposable
    {
        private const string AppDataVariable = "PINPOINT_APPDATA_DIR";
        private const string HomeVariable = "PINPOINT_HOME_DIR";

        private readonly string _root = Path.Combine(Path.GetTempPath(), $"PinpointCoordinator-{Guid.NewGuid():N}");
        private readonly string? _oldAppData = Environment.GetEnvironmentVariable(AppDataVariable);
        private readonly string? _oldHome = Environment.GetEnvironmentVariable(HomeVariable);
        private readonly CaptureStorage _storage;

        public AppCoordinator Coordinator { get; }

        public IsolatedCoordinator()
        {
            Directory.CreateDirectory(_root);
            Environment.SetEnvironmentVariable(AppDataVariable, Path.Combine(_root, "appdata"));
            Environment.SetEnvironmentVariable(HomeVariable, _root);
            var captures = Path.Combine(_root, "captures");
            new PinpointConfigStore().Save(new PinpointConfig
            {
                CapturesDirectoryPath = captures,
                EnableAutoOCR = false,
                ShowTrayIcon = false
            });
            _storage = new CaptureStorage(captures);
            Coordinator = new AppCoordinator();
        }

        /// <summary>Opens an editor the way "Reopen Annotations" does.</summary>
        public AnnotationEditorWindow OpenEditor(int width = 400, int height = 300)
        {
            var id = Guid.NewGuid();
            var rawPath = _storage.RawCaptureFilePath(id);
            _storage.SavePng(AnnotationRenderer.EncodePng(new PixelBuffer(width, height, PixelChannelOrder.Bgra32)), rawPath);
            _storage.SaveDocumentState(new AnnotationDocument
            {
                Id = id,
                RawImagePath = rawPath,
                Geometry = new CaptureGeometry(new SizeD(width, height), new SizeD(width, height), 1.0)
            });
            Coordinator.ReopenSession(id);
            return Application.Current.Windows.OfType<AnnotationEditorWindow>()
                .Single(w => w.CurrentDocumentForTest.Id == id);
        }

        public void Dispose()
        {
            foreach (var editor in Application.Current.Windows.OfType<AnnotationEditorWindow>().ToList())
            {
                editor.ConfirmDiscardPrompt = _ => true;
                editor.Close();
            }
            Coordinator.CurrentSettingsWindowForTest?.Close();
            Coordinator.Dispose();
            Environment.SetEnvironmentVariable(AppDataVariable, _oldAppData);
            Environment.SetEnvironmentVariable(HomeVariable, _oldHome);
            try { Directory.Delete(_root, recursive: true); } catch { }
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    private static bool IsAbove(Window upper, Window lower)
    {
        const uint next = 2; // GW_HWNDNEXT: the window right below in Z order
        var target = new WindowInteropHelper(lower).Handle;
        for (var h = GetWindow(new WindowInteropHelper(upper).Handle, next); h != IntPtr.Zero; h = GetWindow(h, next))
        {
            if (h == target) return true;
        }
        return false;
    }

    // 1. The tray menu stays usable while the discard dialog is open.

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QuittingWhileTheDiscardDialogIsOpenChangesNothing(bool sessionEnding)
    {
        WpfTestHost.RunOnSta(() =>
        {
            using var isolated = new IsolatedCoordinator();
            var shutdown = false;
            isolated.Coordinator.ShutdownAction = () => shutdown = true;
            var editor = isolated.OpenEditor();
            editor.AddAnnotationForTest(new AnnotationItem
            {
                Kind = AnnotationKind.Pin,
                Point = new PointD(20, 20),
                Comment = "Unsaved note"
            });

            Exception? error = null;
            var quit = false;
            var dialogs = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            timer.Tick += (_, _) =>
            {
                var dialog = Application.Current.Windows.OfType<ConfirmDiscardDialog>().FirstOrDefault(d => d.IsVisible);
                if (dialog is null) return;
                timer.Stop();
                try
                {
                    if (sessionEnding) isolated.Coordinator.PromptUnsavedEditorOnSessionEnding();
                    else quit = isolated.Coordinator.TryQuit();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                dialogs = Application.Current.Windows.OfType<ConfirmDiscardDialog>().Count(d => d.IsVisible);
                dialog.KeepEditingBtn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            };
            timer.Start();

            Assert.False(editor.RequestCloseWithConfirmation());
            Assert.True(error is null, $"Quitting a second time threw: {error?.Message}");
            Assert.False(quit);
            Assert.False(shutdown);
            Assert.False(isolated.Coordinator.IsDisposed);
            Assert.Equal(1, dialogs);
            Assert.True(editor.IsVisible);
            Assert.Single(editor.CurrentDocumentForTest.Annotations);

            // Asking again later still works.
            editor.ConfirmDiscardPrompt = _ => true;
            Assert.True(isolated.Coordinator.TryQuit());
            Assert.True(shutdown);
        });
    }

    // 2. Windows also broadcasts TaskbarCreated when the primary display's scale changes. The icon is still there then.

    [Fact]
    public void TaskbarCreatedWhileTheIconStillExistsKeepsControlOfIt()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointTrayScale-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var store = new PinpointConfigStore(Path.Combine(root, "config.json"));
                store.Save(new PinpointConfig { ShowTrayIcon = true });

                var onTaskbar = false;
                using var tray = new TrayIconController(store, shellNotifyIcon: (msg, _) =>
                {
                    switch (msg)
                    {
                        case NativeMethods.NIM_ADD when onTaskbar: return false; // The shell refuses duplicates.
                        case NativeMethods.NIM_ADD: onTaskbar = true; return true;
                        case NativeMethods.NIM_DELETE: var had = onTaskbar; onTaskbar = false; return had;
                        default: return onTaskbar;
                    }
                }, storageBaseDirectory: root);

                CheckIconAfterScaleChange(tray, store, () => onTaskbar);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void TaskbarCreatedWithTheRealShellKeepsControlOfTheIcon()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointTrayReal-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var store = new PinpointConfigStore(Path.Combine(root, "config.json"));
                store.Save(new PinpointConfig { ShowTrayIcon = true });
                using var tray = new TrayIconController(store, storageBaseDirectory: root);
                tray.UpdateIconVisibility();
                if (!tray.IsIconAdded)
                {
                    Assert.Skip("This session has no taskbar to add an icon to.");
                }
                CheckIconAfterScaleChange(tray, store, () => IsOnRealTaskbar(tray));
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    private static void CheckIconAfterScaleChange(TrayIconController tray, PinpointConfigStore store, Func<bool> isOnTaskbar)
    {
        tray.UpdateIconVisibility();
        Assert.True(tray.IsIconAdded);
        Assert.True(isOnTaskbar());

        var taskbarCreated = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        NativeMethods.SendMessageW(tray.MessageWindowHandle, taskbarCreated, IntPtr.Zero, IntPtr.Zero);
        Assert.True(isOnTaskbar());
        Assert.True(tray.IsIconAdded, "Pinpoint lost track of an icon that is still on the taskbar.");

        store.Save(new PinpointConfig { ShowTrayIcon = false });
        tray.UpdateIconVisibility();
        Assert.False(isOnTaskbar(), "Hiding the tray icon did not remove it.");
    }

    /// <summary>NIM_MODIFY succeeds only while the shell knows the icon.</summary>
    private static bool IsOnRealTaskbar(TrayIconController tray)
    {
        var data = new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = tray.MessageWindowHandle,
            uID = 1,
            uFlags = NativeMethods.NIF_TIP,
            szTip = "Pinpoint"
        };
        return NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
    }

    // 3. The app sits in the tray for hours, so a closed editor must give its screenshot back on its own.

    [Fact]
    public void ClosingTheEditorReleasesTheScreenshotByItself()
    {
        WpfTestHost.RunOnSta(() =>
        {
            using var isolated = new IsolatedCoordinator();
            var pixels = OpenAndCloseEditor(isolated);
            // Never collects here: that is the app's job.
            WpfTestHost.PumpUntil(() => !pixels.IsAlive, timeoutMs: 6000);
            if (!pixels.IsAlive) return;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.Fail("The screenshot is still in memory 6 seconds after closing the editor: "
                        + (pixels.IsAlive ? "something still refers to it." : "nothing collected it."));
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndCloseEditor(IsolatedCoordinator isolated)
    {
        var editor = isolated.OpenEditor(1600, 1200);
        WpfTestHost.PumpDispatcher(200);
        var canvas = (AnnotationCanvasControl)editor.CanvasHost.Children[0];
        var pixels = new WeakReference(canvas.VisiblePixels.Pixels);
        editor.Close();
        return pixels;
    }

    // 4. The editor is always on top, so Settings has to be raised above it.

    [Fact]
    public void SettingsOpenAboveTheEditor()
    {
        WpfTestHost.RunOnSta(() =>
        {
            using var isolated = new IsolatedCoordinator();
            var editor = isolated.OpenEditor();
            WpfTestHost.PumpDispatcher(150);

            isolated.Coordinator.ShowSettings();
            WpfTestHost.PumpDispatcher(150);
            var settings = isolated.Coordinator.CurrentSettingsWindowForTest!;
            Assert.True(IsAbove(settings, editor), "Settings opened behind the editor.");

            editor.Close();
            WpfTestHost.PumpDispatcher(150);
            Assert.False(settings.Topmost, "Settings must not stay on top of other apps after the editor closes.");
        });
    }

    [Fact]
    public void SettingsAlreadyOpenComeForwardAboveTheEditor()
    {
        WpfTestHost.RunOnSta(() =>
        {
            using var isolated = new IsolatedCoordinator();
            isolated.Coordinator.ShowSettings();
            var settings = isolated.Coordinator.CurrentSettingsWindowForTest!;
            Assert.False(settings.Topmost);
            var editor = isolated.OpenEditor();
            WpfTestHost.PumpDispatcher(150);

            isolated.Coordinator.ShowSettings();
            WpfTestHost.PumpDispatcher(150);
            Assert.Same(settings, isolated.Coordinator.CurrentSettingsWindowForTest);
            Assert.True(IsAbove(settings, editor), "Settings stayed behind the editor.");
        });
    }
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using Pinpoint.App.Capture;
using Pinpoint.App.Editor;
using Pinpoint.App.Export;
using Pinpoint.App.Interop;
using Pinpoint.App.Shell;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.App.Tests;

public class ErrorHandlingReworkTests
{
    [Fact]
    public void ExportForDraggingFailureShowsAlertKeepsEditorAndAnnotationsIntact()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointDragFail-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var configStore = new PinpointConfigStore(Path.Combine(root, "config.json"));
                var storage = new CaptureStorage(Path.Combine(root, "captures"), root);
                var pixels = new PixelBuffer(80, 60, PixelChannelOrder.Bgra32);
                var doc = new AnnotationDocument
                {
                    Geometry = new CaptureGeometry(new SizeD(80, 60), new SizeD(80, 60), 1.0)
                };

                var editor = new AnnotationEditorWindow(pixels, doc, configStore, storage)
                {
                    ExportHandler = (_, _, _) => throw new UnauthorizedAccessException("disk read-only"),
                    ConfirmDiscardPrompt = _ => true
                };
                string? notifiedMessage = null;
                editor.SaveFailureNotifier = msg => notifiedMessage = msg;

                try
                {
                    editor.Show();
                    editor.AddAnnotationForTest(new AnnotationItem
                    {
                        Kind = AnnotationKind.Pin,
                        Point = new PointD(20, 20),
                        Comment = "keep annotation"
                    });

                    var result = editor.ThumbnailChip.PrepareFilePath?.Invoke();
                    Assert.Null(result);
                    Assert.False(string.IsNullOrWhiteSpace(notifiedMessage));
                    Assert.True(editor.IsVisible);
                    Assert.Single(editor.CurrentDocumentForTest.Annotations);
                }
                finally
                {
                    editor.Close();
                }
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void CaptureExporterSucceedsEvenWhenPostSaveCleanupFails()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointCleanupFail-{Guid.NewGuid():N}");
            var capturesDir = Path.Combine(root, "captures");
            Directory.CreateDirectory(capturesDir);
            try
            {
                var storage = new CaptureStorage(capturesDir, root);
                storage.EnsureDirectoriesExist();

                // Seed an old managed capture referenced by history so CleanupOldCaptures attempts to rewrite history.json.
                var oldPng = Path.Combine(capturesDir, "2020-01-01_000000.png");
                File.WriteAllBytes(oldPng, [1, 2, 3, 4]);
                File.SetLastWriteTimeUtc(oldPng, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                storage.AppendHistory(new CaptureHistoryEntry
                {
                    Id = Guid.NewGuid(),
                    CreatedAt = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
                    ImagePath = oldPng,
                    AppName = "OldApp"
                });

                // Create a directory at history.json.tmp so rewriting history throws UnauthorizedAccessException / IOException.
                Directory.CreateDirectory(storage.HistoryFilePath + ".tmp");

                var image = new PixelBuffer(32, 32, PixelChannelOrder.Bgra32);
                for (var y = 0; y < 32; y++)
                {
                    for (var x = 0; x < 32; x++)
                    {
                        image.WriteRaw(x, y, 120, 140, 200, 255);
                    }
                }
                var targetPath = storage.NextCaptureFilePath();
                var doc = new AnnotationDocument
                {
                    ImagePath = targetPath,
                    Geometry = new CaptureGeometry(new SizeD(32, 32), new SizeD(32, 32), 1.0)
                };

                var exporter = new CaptureExporter(storage, maxHistoryCount: 20, cleanupPolicy: AutoCleanupPolicy.Days7);
                var result = exporter.Export(image, doc, targetPath);

                Assert.True(File.Exists(targetPath));
                Assert.Equal(targetPath, result.Document.ImagePath);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void ReopenSessionShowsAlertWhenSessionMissing()
    {
        WpfTestHost.RunOnSta(() =>
        {
            using var coordinator = new AppCoordinator();
            string? title = null;
            string? body = null;
            coordinator.ReopenFailureNotifier = (t, b) =>
            {
                title = t;
                body = b;
            };

            coordinator.ReopenSession(Guid.NewGuid());

            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.False(string.IsNullOrWhiteSpace(body));
            Assert.True(
                title!.Contains("无法重新打开该批注", StringComparison.Ordinal) ||
                title.Contains("These annotations cannot be reopened", StringComparison.Ordinal),
                $"Unexpected reopen alert title: {title}");
        });
    }

    [Fact]
    public void SettingsWindowHandlesUnwritableOpenDirAndConfigSaveWithoutThrowing()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), $"PinpointSettingsFail-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var blockerFile = Path.Combine(root, "blocker");
                File.WriteAllText(blockerFile, "not a directory");
                var configPath = Path.Combine(root, "config.json");
                var configStore = new PinpointConfigStore(configPath);
                configStore.Save(new PinpointConfig
                {
                    CapturesDirectoryPath = Path.Combine(blockerFile, "captures"),
                    CaptureShortcut = new HotKeyShortcut(0x51, HotKeyShortcut.AltMask | HotKeyShortcut.ControlMask)
                });

                // Block atomic config writes by putting a directory at config.json.tmp
                Directory.CreateDirectory(configPath + ".tmp");

                var errors = new List<string>();
                var settings = new SettingsWindow(configStore)
                {
                    ErrorNotifier = msg => errors.Add(msg)
                };
                try
                {
                    settings.Show();

                    // Trigger OpenDirButton click (Directory.CreateDirectory under a file path fails)
                    settings.OpenDirButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.True(errors.Count >= 1, "Expected ErrorNotifier to be called when opening unwritable captures directory.");

                    var afterOpenErrors = errors.Count;
                    // Trigger ResetShortcutButton click (config save fails because config.json.tmp is a directory)
                    settings.ResetShortcutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.True(errors.Count > afterOpenErrors, "Expected ErrorNotifier to be called when config save fails.");
                }
                finally
                {
                    settings.Close();
                }
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void ScreenCaptureThrowsWhenBitBltReturnsFalse()
    {
        var original = ScreenCaptureService.BitBltFunc;
        try
        {
            ScreenCaptureService.BitBltFunc = (_, _, _, _, _, _, _, _, _) => false;
            Assert.Throws<InvalidOperationException>(() =>
                ScreenCaptureService.CaptureRegionPhysical(new RectD(0, 0, 16, 16)));
        }
        finally
        {
            ScreenCaptureService.BitBltFunc = original;
        }
    }
}

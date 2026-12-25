using System.IO;
using Pinpoint.App.Editor;
using Pinpoint.App.Shell;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.App.Tests;

public class CloseAndQuitReworkTests
{
    private static (AnnotationEditorWindow Editor, string TempDir) CreateEditorWithUnsavedPin()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"PinpointClose-{Guid.NewGuid():N}");
        var configStore = new PinpointConfigStore(Path.Combine(tmp, "config.json"));
        var storage = new CaptureStorage(Path.Combine(tmp, "captures"), tmp);
        var pixels = new PixelBuffer(100, 80, PixelChannelOrder.Bgra32);
        var doc = new AnnotationDocument
        {
            Geometry = new CaptureGeometry(new SizeD(100, 80), new SizeD(100, 80), 1.0)
        };
        var editor = new AnnotationEditorWindow(pixels, doc, configStore, storage);
        editor.AddAnnotationForTest(new AnnotationItem
        {
            Kind = AnnotationKind.Pin,
            Point = new PointD(20, 20),
            Comment = "Unsaved note"
        });
        return (editor, tmp);
    }

    [Fact]
    public void EditorWindowStaysTopmostLikeMacFloatingPanel()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var (editor, tmp) = CreateEditorWithUnsavedPin();
            try
            {
                Assert.True(editor.Topmost, "AnnotationEditorWindow must be Topmost so switching apps does not hide it.");
                editor.ConfirmDiscardPrompt = _ => true;
                editor.Close();
            }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void ClosingEditorWindowWithUnsavedWorkDoesNotThrowOnDiscard()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var (editor, tmp) = CreateEditorWithUnsavedPin();
            try
            {
                var finishedCount = 0;
                editor.Finished += () => finishedCount++;
                editor.ConfirmDiscardPrompt = _ => true;
                editor.Show();

                // Previously threw InvalidOperationException due to re-entrant Close() inside Closing.
                var closed = editor.RequestCloseWithConfirmation();
                Assert.True(closed);
                Assert.Equal(1, finishedCount);
            }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void ClosingEditorWindowAndChoosingKeepEditingPreservesWindowAndAnnotation()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var (editor, tmp) = CreateEditorWithUnsavedPin();
            try
            {
                var finishedCount = 0;
                editor.Finished += () => finishedCount++;
                editor.ConfirmDiscardPrompt = _ => false;
                editor.Show();

                var closed = editor.RequestCloseWithConfirmation();
                Assert.False(closed);
                Assert.Equal(0, finishedCount);
                Assert.True(editor.IsVisible);
                Assert.Single(editor.CurrentDocumentForTest.Annotations);
                Assert.Equal("Unsaved note", editor.CurrentDocumentForTest.Annotations[0].Comment);

                // Clean up
                editor.ConfirmDiscardPrompt = _ => true;
                editor.Close();
            }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void QuitWithUnsavedWorkCanBeCancelledAndProceedsOnDiscard()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var (editor, tmp) = CreateEditorWithUnsavedPin();
            var shutdownCalled = false;
            var coordinator = new AppCoordinator
            {
                ShutdownAction = () => shutdownCalled = true
            };
            try
            {
                coordinator.AttachEditorForTest(editor);
                editor.Show();

                // User chooses Keep Editing -> must NOT quit or dispose coordinator
                editor.ConfirmDiscardPrompt = _ => false;
                Assert.False(coordinator.TryQuit());
                Assert.False(shutdownCalled);
                Assert.False(coordinator.IsDisposed);
                Assert.True(editor.IsVisible);

                // User chooses Discard -> cleanly closes, disposes, and invokes shutdown
                editor.ConfirmDiscardPrompt = _ => true;
                Assert.True(coordinator.TryQuit());
                Assert.True(shutdownCalled);
                Assert.True(coordinator.IsDisposed);
            }
            finally
            {
                coordinator.Dispose();
                try { Directory.Delete(tmp, recursive: true); } catch { }
            }
        });
    }

    [Fact]
    public void ConfirmDiscardDialogUsesKeepEditingAsDefaultAndDiscardAsConfirm()
    {
        WpfTestHost.RunOnSta(() =>
        {
            var dlg = new ConfirmDiscardDialog();
            Assert.True(dlg.Topmost);
            Assert.True(dlg.KeepEditingBtn.IsDefault);
            Assert.True(dlg.KeepEditingBtn.IsCancel);
            Assert.False(dlg.DiscardBtn.IsDefault);
            dlg.Close();
        });
    }
}

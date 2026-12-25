using System.IO;
using Pinpoint.App.Editor;
using Pinpoint.Core.Color;
using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.App.Tests;

public class CloseAndQuitReworkTests
{
    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    [Fact]
    public void EditorWindowStaysTopmostLikeMacFloatingPanel()
    {
        RunOnSta(() =>
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"PinpointTopmost-{Guid.NewGuid():N}");
            try
            {
                var configStore = new PinpointConfigStore(Path.Combine(tmp, "config.json"));
                var storage = new CaptureStorage(Path.Combine(tmp, "captures"), tmp);
                var pixels = new PixelBuffer(100, 80, PixelChannelOrder.Bgra32);
                var doc = new AnnotationDocument
                {
                    Geometry = new CaptureGeometry(new SizeD(100, 80), new SizeD(100, 80), 1.0)
                };
                var editor = new AnnotationEditorWindow(pixels, doc, configStore, storage);
                Assert.True(editor.Topmost, "AnnotationEditorWindow must be Topmost so switching apps does not hide it.");
                editor.Close();
            }
            finally
            {
                try { Directory.Delete(tmp, recursive: true); } catch { }
            }
        });
    }
}

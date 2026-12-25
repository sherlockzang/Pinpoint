using System.Text.Json;
using Pinpoint.Core.Capture;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Pinpoint.Core.OCR;
using Xunit;

namespace Pinpoint.Core.Tests;

public class OcrMatcherAndConfigTests
{
    [Fact]
    public void OcrNearestAndBoxMatching()
    {
        var blocks = new[]
        {
            new OCRTextBlock { Text = "Save Preset", BoundingBox = new RectD(100, 50, 90, 22), Confidence = 0.99f },
            new OCRTextBlock { Text = "Cancel", BoundingBox = new RectD(220, 50, 60, 22), Confidence = 0.95f },
            new OCRTextBlock { Text = "Footer Note", BoundingBox = new RectD(100, 300, 100, 20), Confidence = 0.90f }
        };

        Assert.Equal("Save Preset", OCRMatcher.NearestText(new PointD(140, 60), blocks));
        Assert.Equal("Cancel", OCRMatcher.NearestText(new PointD(215, 60), blocks));
        Assert.Null(OCRMatcher.NearestText(new PointD(500, 500), blocks, maxDistance: 50));

        var boxText = OCRMatcher.TextInBox(new RectD(90, 40, 200, 40), blocks);
        Assert.Equal("Save Preset · Cancel", boxText);
    }

    [Fact]
    public void UndoRedoStackBehavior()
    {
        var stack = new UndoRedoStack<int>(capacity: 3);
        var value = 0;

        stack.RecordBeforeMutation(value); value = 1;
        stack.RecordBeforeMutation(value); value = 2;
        stack.RecordBeforeMutation(value); value = 3;

        Assert.True(stack.CanUndo);
        Assert.False(stack.CanRedo);

        Assert.True(stack.TryUndo(value, out value));
        Assert.Equal(2, value);
        Assert.True(stack.TryUndo(value, out value));
        Assert.Equal(1, value);
        Assert.True(stack.CanRedo);

        stack.RecordBeforeMutation(value);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void HotKeyShortcutAndConfigStoreRoundTrip()
    {
        var def = HotKeyShortcut.DefaultCapture;
        Assert.Equal("Alt+Q", def.DisplayString);
        Assert.True(def.IsValid);

        var tempDir = Path.Combine(Path.GetTempPath(), $"PinpointConfig-{Guid.NewGuid():N}");
        try
        {
            var store = new PinpointConfigStore(Path.Combine(tempDir, "config.json"));
            var cfg = store.Load();
            Assert.Equal(HotKeyShortcut.DefaultCapture, cfg.CaptureShortcut);

            cfg = cfg with
            {
                CaptureShortcut = new HotKeyShortcut(0x34, HotKeyShortcut.ControlMask | HotKeyShortcut.ShiftMask),
                BadgeTheme = BadgeColorTheme.Blue,
                EnableAutoOCR = false
            };
            Assert.Equal("Ctrl+Shift+4", cfg.CaptureShortcut.DisplayString);
            store.Save(cfg);

            var reloaded = store.Load();
            Assert.Equal("Ctrl+Shift+4", reloaded.CaptureShortcut.DisplayString);
            Assert.Equal(BadgeColorTheme.Blue, reloaded.BadgeTheme);
            Assert.False(reloaded.EnableAutoOCR);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void LegacyConfigWithoutCleanupPolicyDefaultsToDays7()
    {
        const string legacyJson = """
        {
          "captureShortcut": { "keyCode": 81, "modifiers": 1 },
          "capturesDirectoryPath": "C:\\temp\\pinpoint-legacy",
          "enableAutoOCR": false,
          "badgeTheme": "blue",
          "closeAfterCopyForAI": false,
          "maxRecentHistoryCount": 15
        }
        """;

        var decoded = JsonSerializer.Deserialize<PinpointConfig>(legacyJson, PinpointConfigStore.JsonOptions);
        Assert.NotNull(decoded);
        Assert.Equal(@"C:\temp\pinpoint-legacy", decoded.CapturesDirectoryPath);
        Assert.Equal(BadgeColorTheme.Blue, decoded.BadgeTheme);
        Assert.False(decoded.EnableAutoOCR);
        Assert.False(decoded.CloseAfterCopyForAI);
        Assert.Equal(15, decoded.MaxRecentHistoryCount);
        Assert.Equal(AutoCleanupPolicy.Days7, decoded.AutoCleanupPolicy);
    }

    [Fact]
    public void DetectsFrontMostSourceWindow()
    {
        var windows = new[]
        {
            new WindowInfoSnapshot { WindowId = 1, OwnerPid = 10, OwnerName = "Shell_TrayWnd", Bounds = new RectD(0, 1000, 1920, 80), Layer = 20 },
            new WindowInfoSnapshot { WindowId = 2, OwnerPid = 20, OwnerName = "SampleIDE", WindowTitle = "Pinpoint", Bounds = new RectD(100, 100, 900, 700), Layer = 0 },
            new WindowInfoSnapshot { WindowId = 3, OwnerPid = 30, OwnerName = "Edge", WindowTitle = "Docs", Bounds = new RectD(0, 0, 1920, 1080), Layer = 0 }
        };

        var ctx = WindowSelectionLogic.DetectSourceWindow(
            new RectD(200, 200, 300, 200),
            displayId: 1,
            scaleFactor: 1.5,
            windows,
            pid => pid == 20 ? "sampleide.exe" : null);

        Assert.NotNull(ctx);
        Assert.Equal("SampleIDE", ctx.AppName);
        Assert.Equal("Pinpoint", ctx.WindowTitle);
        Assert.Equal("sampleide.exe", ctx.BundleIdentifier);
        Assert.Equal(1.5, ctx.ScaleFactor);
    }

    [Fact]
    public void TrayIconVisibilityMatchesSettingsAndShortcutState()
    {
        var config = new PinpointConfig();
        Assert.True(config.ShowTrayIcon);
        Assert.True(config.NeedsTrayIcon(shortcutRegistered: true));
        Assert.True(config.NeedsTrayIcon(shortcutRegistered: false));

        var saved = JsonSerializer.Deserialize<PinpointConfig>("""{"enableAutoOCR":true,"language":"en"}""", PinpointConfigStore.JsonOptions);
        Assert.NotNull(saved);
        Assert.True(saved.ShowTrayIcon);

        var hidden = config with { ShowTrayIcon = false };
        Assert.False(hidden.NeedsTrayIcon(shortcutRegistered: true));
        Assert.True(hidden.NeedsTrayIcon(shortcutRegistered: false));
    }

    [Fact]
    public void HidingTrayIconIsSaved()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PinpointTray-{Guid.NewGuid():N}");
        try
        {
            var store = new PinpointConfigStore(Path.Combine(tempDir, "config.json"));
            store.Update(c => c with { ShowTrayIcon = false });
            Assert.False(store.Load().ShowTrayIcon);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void OcrLineAssemblerMergesCjkAndKeepsLatinSpacesAndScalesDownscaledCoords()
    {
        var tokens = new[]
        {
            new OcrWordToken("保", new RectD(10, 20, 20, 20)),
            new OcrWordToken("存", new RectD(32, 20, 20, 20)),
            new OcrWordToken("Save", new RectD(100, 20, 40, 20)),
            new OcrWordToken("Changes", new RectD(146, 20, 70, 20))
        };

        // Simulate 2x downscale: ocr image is half logical size
        var block = OcrLineAssembler.AssembleLine(tokens, new SizeD(500, 250), new SizeD(1000, 500));
        Assert.NotNull(block);
        Assert.Equal("保存 Save Changes", block.Text);
        Assert.Equal(new RectD(20, 40, 40, 40), block.Segments[0].BoundingBox);
        Assert.Equal(new RectD(20, 40, 412, 40), block.BoundingBox);
    }

    [Fact]
    public void OcrLineAssemblerDoesNotInsertSpaceBetweenPureCjk()
    {
        var tokens = new[]
        {
            new OcrWordToken("通", new RectD(0, 0, 16, 16)),
            new OcrWordToken("用", new RectD(18, 0, 16, 16)),
            new OcrWordToken("设", new RectD(36, 0, 16, 16)),
            new OcrWordToken("置", new RectD(54, 0, 16, 16))
        };
        var block = OcrLineAssembler.AssembleLine(tokens, new SizeD(200, 100), new SizeD(200, 100));
        Assert.NotNull(block);
        Assert.Equal("通用设置", block.Text);
    }
}

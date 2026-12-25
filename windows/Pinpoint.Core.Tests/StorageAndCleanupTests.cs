using Pinpoint.Core.Export;
using Pinpoint.Core.Geometry;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.Core.Tests;

public class StorageAndCleanupTests
{
    private static string CreateTempDir(string prefix)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void StorageFilenameCollisionAndHistoryRoundTrip()
    {
        var tmpRoot = CreateTempDir("PinpointTests");
        try
        {
            var capturesDir = Path.Combine(tmpRoot, "captures");
            var storage = new CaptureStorage(capturesDir, tmpRoot);
            storage.EnsureDirectoriesExist();

            var fixedDate = DateTimeOffset.FromUnixTimeSeconds(1_766_492_400);
            var path1 = storage.NextCaptureFilePath(fixedDate);
            Assert.Equal(".png", Path.GetExtension(path1));
            storage.SavePng([1, 2, 3], path1);

            var path2 = storage.NextCaptureFilePath(fixedDate);
            Assert.NotEqual(path1, path2);
            Assert.Contains("_2.png", Path.GetFileName(path2));

            var entry = new CaptureHistoryEntry
            {
                ImagePath = path1,
                AppName = "Sample IDE",
                WindowTitle = "ContentView.xaml",
                AnnotationCount = 2,
                MarkdownPrompt = "## UI 批注修改指令",
                LogicalWidth = 800,
                LogicalHeight = 600,
                ScaleFactor = 2.0
            };
            storage.AppendHistory(entry, maxCount: 5);
            var loaded = storage.LoadHistory();
            Assert.Single(loaded);
            Assert.Equal("Sample IDE", loaded[0].AppName);
            Assert.Equal(2, loaded[0].AnnotationCount);
        }
        finally
        {
            try { Directory.Delete(tmpRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void CleanupByAgeProtectsNonPinpointFiles()
    {
        var tmpRoot = CreateTempDir("PinpointCleanupAge");
        try
        {
            var capturesDir = Path.Combine(tmpRoot, "captures");
            var storage = new CaptureStorage(capturesDir, tmpRoot);
            storage.EnsureDirectoriesExist();

            var now = DateTimeOffset.UtcNow;
            var oldDate = now.AddDays(-10).UtcDateTime;
            var recentDate = now.AddDays(-2).UtcDateTime;

            var oldFile = Path.Combine(capturesDir, "2026-12-01_100000.png");
            var recentFile = Path.Combine(capturesDir, "2026-12-21_100000.png");
            var personalFile = Path.Combine(capturesDir, "personal_photo.png");

            var payload = new byte[1024];
            Array.Fill(payload, (byte)7);
            storage.SavePng(payload, oldFile);
            storage.SavePng(payload, recentFile);
            storage.SavePng(payload, personalFile);

            File.SetLastWriteTimeUtc(oldFile, oldDate);
            File.SetLastWriteTimeUtc(recentFile, recentDate);
            File.SetLastWriteTimeUtc(personalFile, oldDate);

            var result = storage.CleanupOldCaptures(AutoCleanupPolicy.Days7, now);
            Assert.Equal(1, result.RemovedFiles);
            Assert.True(result.FreedBytes >= 1024);
            Assert.False(File.Exists(oldFile));
            Assert.True(File.Exists(recentFile));
            Assert.True(File.Exists(personalFile));
        }
        finally
        {
            try { Directory.Delete(tmpRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void CleanupByCountPrunesHistoryEntries()
    {
        var tmpRoot = CreateTempDir("PinpointCleanupCount");
        try
        {
            var capturesDir = Path.Combine(tmpRoot, "captures");
            var storage = new CaptureStorage(capturesDir, tmpRoot);
            storage.EnsureDirectoriesExist();

            var now = DateTimeOffset.UtcNow;
            for (var idx = 0; idx < 35; idx++)
            {
                var filePath = Path.Combine(capturesDir, $"2026-12-20_10{idx:D2}00.png");
                storage.SavePng(new byte[256], filePath);
                var mdate = now.AddSeconds(-((35 - idx) * 60)).UtcDateTime;
                File.SetLastWriteTimeUtc(filePath, mdate);

                var entry = new CaptureHistoryEntry
                {
                    ImagePath = filePath,
                    AppName = "TestApp",
                    AnnotationCount = 1,
                    MarkdownPrompt = $"item {idx}",
                    LogicalWidth = 100,
                    LogicalHeight = 100,
                    ScaleFactor = 2.0
                };
                storage.AppendHistory(entry, maxCount: 50);
            }

            var result = storage.CleanupOldCaptures(AutoCleanupPolicy.KeepLatest30, now);
            Assert.Equal(5, result.RemovedFiles);
            Assert.Equal(30, storage.LoadHistory().Count);
            Assert.False(File.Exists(Path.Combine(capturesDir, "2026-12-20_100000.png")));
            Assert.True(File.Exists(Path.Combine(capturesDir, "2026-12-20_103400.png")));
        }
        finally
        {
            try { Directory.Delete(tmpRoot, recursive: true); } catch { }
        }
    }
}

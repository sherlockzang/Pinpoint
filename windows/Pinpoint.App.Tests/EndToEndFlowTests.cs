using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinpoint.App.Rendering;
using Pinpoint.Core.Color;
using Pinpoint.Core.Models;
using Xunit;

namespace Pinpoint.App.Tests;

[Trait("Category", "E2E")]
public class EndToEndFlowTests
{
    private const int INPUT_MOUSE = 0;
    private const int INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const ushort VK_RETURN = 0x0D;
    private const ushort VK_TAB = 0x09;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_MENU = 0x12; // Alt
    private const ushort VK_ESCAPE = 0x1B;
    private const ushort VK_F4 = 0x73;
    private const ushort VK_1 = 0x31;
    private const ushort VK_2 = 0x32;
    private const ushort VK_3 = 0x33;
    private const ushort VK_4 = 0x34;
    private const ushort VK_Q = 0x51;

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    private static string GetTitle(IntPtr hWnd)
    {
        var sb = new System.Text.StringBuilder(256);
        GetWindowTextW(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    [Fact]
    public void AltQThenEscWhileHoldingAltClosesOverlayImmediately()
    {
        RunAltQEscTest(holdAltDuringEsc: true);
    }

    [Fact]
    public void AltQReleaseAltThenSingleEscClosesOverlayImmediately()
    {
        RunAltQEscTest(holdAltDuringEsc: false);
    }

    private static void RunAltQEscTest(bool holdAltDuringEsc)
    {
        var exePath = Environment.GetEnvironmentVariable("PINPOINT_TEST_EXE");
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            exePath = Path.Combine(AppContext.BaseDirectory, "Pinpoint.exe");
        }
        Assert.True(File.Exists(exePath), $"Pinpoint executable not found at: {exePath}");

        var tempRoot = Path.Combine(Path.GetTempPath(), $"PinpointE2EEsc-{Guid.NewGuid():N}");
        var appDataDir = Path.Combine(tempRoot, "appdata");
        var homeDir = Path.Combine(tempRoot, "home");
        var capturesDir = Path.Combine(homeDir, ".pinpoint", "captures");
        Directory.CreateDirectory(appDataDir);
        Directory.CreateDirectory(capturesDir);

        new PinpointConfigStore(Path.Combine(appDataDir, "config.json")).Save(new PinpointConfig
        {
            CaptureShortcut = HotKeyShortcut.DefaultCapture,
            CapturesDirectoryPath = capturesDir,
            Language = AppLanguage.English,
            EnableAutoOCR = false,
            ShowTrayIcon = false
        });

        var instanceId = $"e2e-esc-{Guid.NewGuid():N}";
        Process? appProc = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"--instance-id {instanceId}",
                UseShellExecute = false
            };
            psi.Environment["PINPOINT_APPDATA_DIR"] = appDataDir;
            psi.Environment["PINPOINT_HOME_DIR"] = homeDir;
            psi.Environment["PINPOINT_INSTANCE_ID"] = instanceId;
            appProc = Process.Start(psi)!;
            Thread.Sleep(1500);

            if (holdAltDuringEsc)
            {
                // Hold Alt down, tap Q, wait for overlay, press Esc while Alt is STILL down, then release Alt.
                var altDown = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_MENU } } };
                var altUp = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_MENU, dwFlags = KEYEVENTF_KEYUP } } };
                SendInput(1, [altDown], Marshal.SizeOf<INPUT>());
                try
                {
                    Thread.Sleep(50);
                    PressKey(VK_Q);
                    var overlay = WaitForWindow((uint)appProc.Id, r => (r.Right - r.Left) >= 600 && (r.Bottom - r.Top) >= 400, timeoutMs: 8000);
                    Assert.True(overlay != IntPtr.Zero, "Overlay did not appear after Alt+Q.");
                    Thread.Sleep(150);
                    PressKey(VK_ESCAPE);
                    Thread.Sleep(400);
                    Assert.False(IsWindowVisible(overlay), "Overlay did not close on Esc while Alt was still held.");
                }
                finally
                {
                    SendInput(1, [altUp], Marshal.SizeOf<INPUT>());
                }
            }
            else
            {
                PressChord(VK_MENU, VK_Q);
                var overlay = WaitForWindow((uint)appProc.Id, r => (r.Right - r.Left) >= 600 && (r.Bottom - r.Top) >= 400, timeoutMs: 8000);
                Assert.True(overlay != IntPtr.Zero, "Overlay did not appear after Alt+Q.");
                Thread.Sleep(150);
                PressKey(VK_ESCAPE);
                Thread.Sleep(400);
                Assert.False(IsWindowVisible(overlay), "Overlay did not close on single Esc after releasing Alt.");
            }
        }
        finally
        {
            try
            {
                if (appProc is not null && !appProc.HasExited)
                {
                    appProc.Kill(entireProcessTree: true);
                    appProc.WaitForExit(3000);
                }
            }
            catch { }
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void CloseEditorWithAltF4KeepEditingThenDiscardKeepsAppAlive()
    {
        var exePath = Environment.GetEnvironmentVariable("PINPOINT_TEST_EXE");
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            exePath = Path.Combine(AppContext.BaseDirectory, "Pinpoint.exe");
        }
        Assert.True(File.Exists(exePath), $"Pinpoint executable not found at: {exePath}");

        var tempRoot = Path.Combine(Path.GetTempPath(), $"PinpointE2EClose-{Guid.NewGuid():N}");
        var appDataDir = Path.Combine(tempRoot, "appdata");
        var homeDir = Path.Combine(tempRoot, "home");
        var capturesDir = Path.Combine(homeDir, ".pinpoint", "captures");
        Directory.CreateDirectory(appDataDir);
        Directory.CreateDirectory(capturesDir);

        var configStore = new PinpointConfigStore(Path.Combine(appDataDir, "config.json"));
        configStore.Save(new PinpointConfig
        {
            CaptureShortcut = HotKeyShortcut.DefaultCapture, // Alt+Q
            CapturesDirectoryPath = capturesDir,
            Language = AppLanguage.English,
            EnableAutoOCR = false,
            CloseAfterCopyForAI = true,
            ShowTrayIcon = false
        });

        var instanceId = $"e2e-close-{Guid.NewGuid():N}";
        Process? appProc = null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"--instance-id {instanceId}",
                UseShellExecute = false
            };
            psi.Environment["PINPOINT_APPDATA_DIR"] = appDataDir;
            psi.Environment["PINPOINT_HOME_DIR"] = homeDir;
            psi.Environment["PINPOINT_INSTANCE_ID"] = instanceId;
            appProc = Process.Start(psi)!;
            Thread.Sleep(1500);

            // Open selection overlay with Alt+Q and drag a 300x200 capture
            PressChord(VK_MENU, VK_Q);
            var overlayHwnd = WaitForWindow((uint)appProc.Id, r => (r.Right - r.Left) >= 600 && (r.Bottom - r.Top) >= 400, timeoutMs: 8000);
            Assert.True(overlayHwnd != IntPtr.Zero, "Selection overlay did not appear.");
            SetForegroundWindow(overlayHwnd);
            Thread.Sleep(200);
            DragMouse(120, 120, 420, 320);

            var editorHwnd = WaitForWindow((uint)appProc.Id, r => (r.Right - r.Left) >= 760 && (r.Right - r.Left) < 1200 && (r.Bottom - r.Top) >= 420 && (r.Bottom - r.Top) < 900, timeoutMs: 8000);
            Assert.True(editorHwnd != IntPtr.Zero, "Editor window did not appear.");
            SetForegroundWindow(editorHwnd);
            Thread.Sleep(300);

            // Add 1 Pin annotation so HasUnsavedWork == true
            GetWindowRect(editorHwnd, out var er);
            PressKey(VK_1);
            Thread.Sleep(100);
            ClickMouse(er.Left + 180, er.Top + 200);
            Thread.Sleep(200);
            TypeText("Keep me");
            PressKey(VK_RETURN);
            Thread.Sleep(200);

            // 1) Alt+F4 -> press Enter on default button (Keep Editing) -> editor must remain open!
            PressChord(VK_MENU, VK_F4);
            var dlg1 = WaitForWindow((uint)appProc.Id, r => (r.Right - r.Left) > 150 && (r.Right - r.Left) < 600 && (r.Bottom - r.Top) < 300, timeoutMs: 5000);
            Assert.True(dlg1 != IntPtr.Zero, "Discard confirmation dialog did not appear on Alt+F4.");
            SetForegroundWindow(dlg1);
            Thread.Sleep(150);
            PressKey(VK_RETURN); // default = Keep Editing
            Thread.Sleep(400);
            Assert.True(IsWindow(editorHwnd) && IsWindowVisible(editorHwnd), "Editor should stay open after choosing Keep Editing.");
            Assert.False(appProc.HasExited, "Process must stay alive after choosing Keep Editing.");

            // 2) Alt+F4 again -> switch to Discard button (Tab + Enter) -> editor closes, process MUST stay alive!
            SetForegroundWindow(editorHwnd);
            Thread.Sleep(150);
            PressChord(VK_MENU, VK_F4);
            var dlg2 = WaitForWindow((uint)appProc.Id, r => (r.Right - r.Left) > 150 && (r.Right - r.Left) < 600 && (r.Bottom - r.Top) < 300, timeoutMs: 5000);
            Assert.True(dlg2 != IntPtr.Zero, "Discard confirmation dialog did not appear on second Alt+F4.");
            SetForegroundWindow(dlg2);
            Thread.Sleep(150);
            // Click the Discard button / press Tab+Enter (works on both MessageBox OK/Cancel and custom dialog)
            PressKey(VK_TAB);
            Thread.Sleep(100);
            PressKey(VK_RETURN);
            Thread.Sleep(700);

            Assert.False(appProc.HasExited, "Pinpoint.exe crashed when discarding annotations!");
            Assert.False(IsWindowVisible(editorHwnd), "Editor window should be closed after discarding.");

            // 3) Verify hotkey Alt+Q still works afterwards!
            PressChord(VK_MENU, VK_Q);
            var overlay2 = WaitForWindow((uint)appProc.Id, r => (r.Right - r.Left) >= 600 && (r.Bottom - r.Top) >= 400, timeoutMs: 5000);
            Assert.True(overlay2 != IntPtr.Zero, "Alt+Q stopped working after discarding annotations.");
            PressKey(VK_ESCAPE);
            Thread.Sleep(200);
        }
        finally
        {
            try
            {
                if (appProc is not null && !appProc.HasExited)
                {
                    appProc.Kill(entireProcessTree: true);
                    appProc.WaitForExit(3000);
                }
            }
            catch { }
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RealAppSendInputFullCaptureAnnotateAndExportFlow()
    {
        var exePath = Environment.GetEnvironmentVariable("PINPOINT_TEST_EXE");
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            exePath = Path.Combine(AppContext.BaseDirectory, "Pinpoint.exe");
        }
        Assert.True(File.Exists(exePath), $"Pinpoint executable not found at: {exePath}");

        var tempRoot = Path.Combine(Path.GetTempPath(), $"PinpointE2E-{Guid.NewGuid():N}");
        var appDataDir = Path.Combine(tempRoot, "appdata");
        var homeDir = Path.Combine(tempRoot, "home");
        var capturesDir = Path.Combine(homeDir, ".pinpoint", "captures");
        Directory.CreateDirectory(appDataDir);
        Directory.CreateDirectory(capturesDir);

        var configStore = new PinpointConfigStore(Path.Combine(appDataDir, "config.json"));
        configStore.Save(new PinpointConfig
        {
            CaptureShortcut = HotKeyShortcut.DefaultCapture, // Alt+Q
            CapturesDirectoryPath = capturesDir,
            Language = AppLanguage.English,
            EnableAutoOCR = false,
            CloseAfterCopyForAI = true,
            ShowTrayIcon = false
        });

        var instanceId = $"e2e-{Guid.NewGuid():N}";
        Process? appProc = null;
        string clipboardText = "";
        Exception? failure = null;

        var sta = new Thread(() =>
        {
            Window? backdropWindow = null;
            try
            {
                // Show a high-contrast synthetic target window with vertical stripes for mosaic verification
                var stripeBuf = new PixelBuffer(200, 120, PixelChannelOrder.Bgra32);
                for (var y = 0; y < 120; y++)
                {
                    for (var x = 0; x < 200; x++)
                    {
                        var dark = ((x / 2) % 2) == 0;
                        var v = dark ? (byte)0 : (byte)255;
                        stripeBuf.WriteRaw(x, y, v, v, v, 255);
                    }
                }
                var stripeImg = BitmapSource.Create(200, 120, 96, 96, PixelFormats.Bgra32, null, stripeBuf.Pixels, stripeBuf.Stride);
                stripeImg.Freeze();

                var stripeControl = new Image
                {
                    Source = stripeImg,
                    Width = 200,
                    Height = 120
                };
                Canvas.SetLeft(stripeControl, 100.0);
                Canvas.SetTop(stripeControl, 120.0);

                var canvas = new Canvas();
                canvas.Children.Add(new Border
                {
                    Width = 560,
                    Height = 60,
                    Background = new SolidColorBrush(Color.FromRgb(59, 130, 246))
                });
                canvas.Children.Add(stripeControl);

                backdropWindow = new Window
                {
                    Title = "Pinpoint E2E Target",
                    WindowStyle = WindowStyle.None,
                    Left = 80,
                    Top = 80,
                    Width = 560,
                    Height = 400,
                    Background = new SolidColorBrush(Color.FromRgb(245, 246, 248)),
                    Topmost = false,
                    Content = canvas
                };
                backdropWindow.Show();
                PumpEvents(400);

                // Launch real Pinpoint.exe
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--instance-id {instanceId}",
                    UseShellExecute = false
                };
                psi.Environment["PINPOINT_APPDATA_DIR"] = appDataDir;
                psi.Environment["PINPOINT_HOME_DIR"] = homeDir;
                psi.Environment["PINPOINT_INSTANCE_ID"] = instanceId;
                appProc = Process.Start(psi)!;
                Thread.Sleep(1500);

                // Clear clipboard first so we know fresh output was written
                Clipboard.Clear();

                // 1) Press Alt+Q to open Selection Overlay (retry briefly for cold single-file extraction)
                IntPtr overlayHwnd = IntPtr.Zero;
                for (var attempt = 0; attempt < 3 && overlayHwnd == IntPtr.Zero; attempt++)
                {
                    PressChord(VK_MENU, VK_Q);
                    overlayHwnd = WaitForWindow((uint)appProc.Id, r => (r.Right - r.Left) >= 600 && (r.Bottom - r.Top) >= 400, timeoutMs: 2500);
                }
                Assert.True(overlayHwnd != IntPtr.Zero, "Selection overlay window did not appear after Alt+Q.");
                SetForegroundWindow(overlayHwnd);
                Thread.Sleep(300);

                // 2) Drag a 400x300 selection over our synthetic target window (120,120 -> 520,420)
                DragMouse(120, 120, 520, 420);
                var editorHwnd = WaitForWindow((uint)appProc.Id, r =>
                {
                    var w = r.Right - r.Left;
                    var h = r.Bottom - r.Top;
                    return w >= 760 && w < 1200 && h >= 420 && h < 900;
                }, timeoutMs: 8000);
                Assert.True(editorHwnd != IntPtr.Zero, "Annotation editor window did not appear after selection drag.");
                SetForegroundWindow(editorHwnd);
                Thread.Sleep(500);

                GetWindowRect(editorHwnd, out var er);
                var canvasLeft = er.Left + 40;
                var canvasTop = er.Top + 100;
                var canvasW = Math.Max(300, (er.Right - er.Left) - 360);
                var canvasH = Math.Max(220, (er.Bottom - er.Top) - 170);

                // 3) Add Pin (#1) + comment
                PressKey(VK_1);
                Thread.Sleep(120);
                ClickMouse(canvasLeft + (int)(canvasW * 0.2), canvasTop + (int)(canvasH * 0.25));
                Thread.Sleep(250);
                TypeText("Pin note");
                PressKey(VK_RETURN);
                Thread.Sleep(200);

                // 4) Add Box (#2) + comment
                PressKey(VK_2);
                Thread.Sleep(120);
                DragMouse(
                    canvasLeft + (int)(canvasW * 0.35), canvasTop + (int)(canvasH * 0.15),
                    canvasLeft + (int)(canvasW * 0.65), canvasTop + (int)(canvasH * 0.35));
                Thread.Sleep(250);
                TypeText("Box note");
                PressKey(VK_RETURN);
                Thread.Sleep(200);

                // 5) Add Arrow (#3) + comment
                PressKey(VK_3);
                Thread.Sleep(120);
                DragMouse(
                    canvasLeft + (int)(canvasW * 0.72), canvasTop + (int)(canvasH * 0.72),
                    canvasLeft + (int)(canvasW * 0.88), canvasTop + (int)(canvasH * 0.50));
                Thread.Sleep(250);
                TypeText("Arrow note");
                PressKey(VK_RETURN);
                Thread.Sleep(200);

                // 6) TEMPORARILY DISABLED FOR E1 RED PROOF: Add Mosaic (#4) over the lower half of the stripe patch
                // PressKey(VK_4);
                // Thread.Sleep(120);
                // DragMouse(
                //     canvasLeft + (int)(canvasW * 0.20), canvasTop + (int)(canvasH * 0.48),
                //     canvasLeft + (int)(canvasW * 0.62), canvasTop + (int)(canvasH * 0.76));
                // Thread.Sleep(250);

                // 7) Press Ctrl+Enter to Copy for AI & export PNG
                PressChord(VK_CONTROL, VK_RETURN);

                // Wait for clipboard Markdown to populate
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline)
                {
                    PumpEvents(150);
                    try
                    {
                        if (Clipboard.ContainsText())
                        {
                            var txt = Clipboard.GetText();
                            if (txt.Contains("## UI change requests", StringComparison.Ordinal))
                            {
                                clipboardText = txt;
                                break;
                            }
                        }
                    }
                    catch { }
                }

                backdropWindow.Close();
            }
            catch (Exception ex)
            {
                failure = ex;
                try { backdropWindow?.Close(); } catch { }
            }
        });

        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        try
        {
            if (appProc is not null && !appProc.HasExited)
            {
                appProc.Kill(entireProcessTree: true);
                appProc.WaitForExit(3000);
            }
        }
        catch { }

        try
        {
            if (failure is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            }

            Assert.Contains("## UI change requests", clipboardText);
            Assert.Contains("px", clipboardText);
            Assert.Contains("Pin note", clipboardText);
            Assert.Contains("Box note", clipboardText);
            Assert.Contains("Arrow note", clipboardText);

            var match = Regex.Match(clipboardText, @"`([^`]+\.png)`");
            Assert.True(match.Success, $"No PNG path found in clipboard markdown:\n{clipboardText}");
            var pngPath = match.Groups[1].Value;
            Assert.True(File.Exists(pngPath), $"Exported PNG does not exist: {pngPath}");

            var decoded = AnnotationRenderer.DecodePng(File.ReadAllBytes(pngPath));
            Assert.InRange(decoded.Width, 395, 405);
            Assert.InRange(decoded.Height, 295, 305);

            // Check BEFORE "Redacted" markdown text so disabling mosaic fails on actual pixel verification.
            // 1) Outside mosaic (upper rows of the 2px stripe patch, y = 90): stripes must stay crisp 0 vs 255.
            var crispUnredactedStripePairs = 0;
            for (var x = 100; x < 200; x += 4)
            {
                var p1 = ColorSampler.SampleSrgb(decoded, x, 90);
                var p2 = ColorSampler.SampleSrgb(decoded, x + 2, 90);
                if (p1.HasValue && p2.HasValue && Math.Abs(p1.Value.Red - p2.Value.Red) >= 200)
                {
                    crispUnredactedStripePairs++;
                }
            }
            Assert.True(crispUnredactedStripePairs >= 10,
                $"Expected crisp unredacted 2px stripes at y=90 (crispUnredactedStripePairs={crispUnredactedStripePairs}).");

            // 2) Inside mosaic (lower rows of the stripe patch, y = 165): x and x+2 in the same block must match and be mid-gray.
            var mosaickedMidGrayPairs = 0;
            for (var x = 100; x < 200; x += 4)
            {
                var p1 = ColorSampler.SampleSrgb(decoded, x, 165);
                var p2 = ColorSampler.SampleSrgb(decoded, x + 2, 165);
                if (p1.HasValue && p1 == p2 && p1.Value.Red > 60 && p1.Value.Red < 200)
                {
                    mosaickedMidGrayPairs++;
                }
            }
            Assert.True(mosaickedMidGrayPairs >= 10,
                $"Expected mosaicked mid-gray matching (x, x+2) pairs at y=165 (mosaickedMidGrayPairs={mosaickedMidGrayPairs}).");

            Assert.Contains("Redacted", clipboardText);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static IntPtr WaitForWindow(uint pid, Func<RECT, bool> predicate, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                GetWindowThreadProcessId(hWnd, out var wpid);
                if (wpid != pid) return true;
                if (GetWindowRect(hWnd, out var rect) && predicate(rect))
                {
                    found = hWnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero) return found;
            PumpEvents(100);
        }
        return IntPtr.Zero;
    }

    private static void PumpEvents(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            Application.Current?.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            Thread.Sleep(20);
        }
    }

    private static (int AbsX, int AbsY) ToAbsolute(int screenX, int screenY)
    {
        var vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        var vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        var vw = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
        var vh = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        var ax = (int)Math.Round(((screenX - vx) * 65535.0) / Math.Max(1, vw - 1));
        var ay = (int)Math.Round(((screenY - vy) * 65535.0) / Math.Max(1, vh - 1));
        return (Math.Clamp(ax, 0, 65535), Math.Clamp(ay, 0, 65535));
    }

    private static void MoveMouse(int x, int y)
    {
        var (ax, ay) = ToAbsolute(x, y);
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            U = new InputUnion
            {
                mi = new MOUSEINPUT { dx = ax, dy = ay, dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK }
            }
        };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    private static void ClickMouse(int x, int y)
    {
        MoveMouse(x, y);
        Thread.Sleep(40);
        var down = new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN } } };
        var up = new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP } } };
        SendInput(1, [down], Marshal.SizeOf<INPUT>());
        Thread.Sleep(40);
        SendInput(1, [up], Marshal.SizeOf<INPUT>());
    }

    private static void DragMouse(int x1, int y1, int x2, int y2)
    {
        MoveMouse(x1, y1);
        Thread.Sleep(50);
        var down = new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTDOWN } } };
        SendInput(1, [down], Marshal.SizeOf<INPUT>());
        Thread.Sleep(40);
        for (var i = 1; i <= 6; i++)
        {
            var nx = x1 + (x2 - x1) * i / 6;
            var ny = y1 + (y2 - y1) * i / 6;
            MoveMouse(nx, ny);
            Thread.Sleep(25);
        }
        var up = new INPUT { type = INPUT_MOUSE, U = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_LEFTUP } } };
        SendInput(1, [up], Marshal.SizeOf<INPUT>());
        Thread.Sleep(60);
    }

    private static void PressKey(ushort vk)
    {
        var down = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk } } };
        var up = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = KEYEVENTF_KEYUP } } };
        SendInput(1, [down], Marshal.SizeOf<INPUT>());
        Thread.Sleep(35);
        SendInput(1, [up], Marshal.SizeOf<INPUT>());
    }

    private static void PressChord(ushort modifierVk, ushort keyVk)
    {
        var modDown = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = modifierVk } } };
        var keyDown = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = keyVk } } };
        var keyUp = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = keyVk, dwFlags = KEYEVENTF_KEYUP } } };
        var modUp = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = modifierVk, dwFlags = KEYEVENTF_KEYUP } } };
        SendInput(1, [modDown], Marshal.SizeOf<INPUT>());
        Thread.Sleep(40);
        SendInput(1, [keyDown], Marshal.SizeOf<INPUT>());
        Thread.Sleep(40);
        SendInput(1, [keyUp], Marshal.SizeOf<INPUT>());
        Thread.Sleep(40);
        SendInput(1, [modUp], Marshal.SizeOf<INPUT>());
    }

    private static void TypeText(string text)
    {
        foreach (var ch in text)
        {
            var down = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } };
            var up = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } };
            SendInput(1, [down, up], Marshal.SizeOf<INPUT>());
            Thread.Sleep(15);
        }
    }
}

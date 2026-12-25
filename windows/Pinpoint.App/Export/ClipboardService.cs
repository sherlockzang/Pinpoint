using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Pinpoint.App.Interop;

namespace Pinpoint.App.Export;

public static class ClipboardService
{
    private const int MaxAttempts = 10;
    private const int RetryDelayMs = 30;

    public static bool TrySetText(string text, out uint sequenceNumber)
    {
        sequenceNumber = 0;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                sequenceNumber = NativeMethods.GetClipboardSequenceNumber();
                return true;
            }
            catch
            {
                Thread.Sleep(RetryDelayMs);
            }
        }
        return false;
    }

    public static bool TrySetPngImage(byte[] pngBytes, BitmapSource bitmap)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            try
            {
                var data = new DataObject();
                data.SetData("PNG", new MemoryStream(pngBytes, writable: false), autoConvert: false);
                data.SetData(DataFormats.Bitmap, bitmap, autoConvert: true);
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch
            {
                Thread.Sleep(RetryDelayMs);
            }
        }
        return false;
    }

    /// <summary>
    /// Clears the clipboard only if its sequence number still matches what we wrote,
    /// so we never wipe something the user copied afterwards.
    /// </summary>
    public static bool ClearIfUnchanged(uint expectedSequenceNumber)
    {
        if (expectedSequenceNumber == 0)
        {
            return false;
        }
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            try
            {
                if (NativeMethods.GetClipboardSequenceNumber() != expectedSequenceNumber)
                {
                    return false;
                }
                Clipboard.Clear();
                return true;
            }
            catch
            {
                Thread.Sleep(RetryDelayMs);
            }
        }
        return false;
    }
}

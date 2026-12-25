using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Pinpoint.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var smokePath = GetOptionValue(e.Args, "--smoke-screenshot");
        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        if (!string.IsNullOrWhiteSpace(smokePath))
        {
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                try
                {
                    window.UpdateLayout();
                    var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth));
                    var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight));
                    var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(window);

                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(rtb));

                    var dir = Path.GetDirectoryName(Path.GetFullPath(smokePath));
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    using var stream = File.Create(smokePath);
                    encoder.Save(stream);
                    Shutdown(0);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    Shutdown(1);
                }
            });
        }
        else
        {
            window.Closed += (_, _) => Shutdown(0);
        }
    }

    private static string? GetOptionValue(string[] args, string option)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], option, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }
}

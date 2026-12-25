using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Pinpoint.App.Interop;

namespace Pinpoint.App.Shell;

public sealed class SingleInstanceManager : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private Task? _serverTask;
    private bool _ownsMutex;

    public bool IsPrimaryInstance => _ownsMutex;
    public event Action? ReopenRequested;

    public SingleInstanceManager(string? instanceIdOverride = null)
    {
        var key = ComputeInstanceKey(instanceIdOverride);
        _mutex = new Mutex(initiallyOwned: true, $@"Local\Pinpoint.Windows.{key}", out _ownsMutex);
        _pipeName = $"Pinpoint.Windows.IPC.{key}";

        if (_ownsMutex)
        {
            _serverTask = Task.Run(() => RunPipeServerAsync(_cts.Token));
        }
    }

    public static string ComputeInstanceKey(string? instanceIdOverride = null)
    {
        var raw = !string.IsNullOrWhiteSpace(instanceIdOverride)
            ? instanceIdOverride
            : Environment.GetEnvironmentVariable("PINPOINT_INSTANCE_ID");
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = Environment.UserName;
        }
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes)[..12];
    }

    public bool SignalPrimaryToReopen()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
            client.Connect(timeout: 1500);
            using var writer = new StreamWriter(client, Encoding.UTF8) { AutoFlush = true };
            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
            writer.WriteLine("REOPEN_SETTINGS");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task RunPipeServerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (string.Equals(line, "REOPEN_SETTINGS", StringComparison.Ordinal))
                {
                    Application.Current?.Dispatcher.BeginInvoke(() => ReopenRequested?.Invoke());
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (_ownsMutex)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            _ownsMutex = false;
        }
        _mutex.Dispose();
        _cts.Dispose();
    }
}

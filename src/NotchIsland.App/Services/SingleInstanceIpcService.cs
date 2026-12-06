using System.IO;
using System.IO.Pipes;
using System.Text;

namespace NotchIsland.App.Services;

/// <summary>
/// Single-instance named pipe server/client enabling instant CLI commands
/// (--open, --close, --toggle, --hide, --show, --settings, --quit) against a running Mac Island instance.
/// </summary>
public sealed class SingleInstanceIpcService : IDisposable
{
    public const string PipeName = "MacIsland_Standalone_IPC_v2";
    public const string MutexName = @"Local\MacIsland_Standalone_Mutex_v2";

    private CancellationTokenSource? _cts;
    private bool _disposed;

    public event Action<string>? CommandReceived;

    public static bool TrySendCommand(string command, int timeoutMs = 450)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            var bytes = Encoding.UTF8.GetBytes(command.Trim().ToLowerInvariant());
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void StartServer()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(ct);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var cmd = (await reader.ReadToEndAsync(ct)).Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(cmd))
                {
                    CommandReceived?.Invoke(cmd);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(120, ct);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts?.Cancel(); } catch { }
        _cts?.Dispose();
        _cts = null;
    }
}

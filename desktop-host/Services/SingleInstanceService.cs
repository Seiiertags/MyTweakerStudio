using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text;

namespace WinTweakStudio.Services;

internal sealed class SingleInstanceService : IDisposable
{
    private readonly string _name;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task? _listener;
    public bool IsPrimary { get; }

    public SingleInstanceService(string name, Action<string?> activate)
    {
        _name = name;
        _mutex = new Mutex(true, @"Local\" + name, out var created);
        IsPrimary = created;
        if (IsPrimary) _listener = ListenAsync(activate, _stop.Token);
    }

    private async Task ListenAsync(Action<string?> activate, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(_name, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var header = new byte[4];
                await server.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
                var size = BinaryPrimitives.ReadInt32LittleEndian(header);
                if (size < 0 || size > 32768) continue;
                var body = new byte[size];
                await server.ReadExactlyAsync(body, timeout.Token).ConfigureAwait(false);
                activate(size == 0 ? null : Encoding.UTF8.GetString(body));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
            catch (OperationCanceledException) { /* A stalled client must not block later launches. */ }
            catch (IOException) { /* Disconnected client; accept the next launch. */ }
        }
    }

    // Startup must finish forwarding before the secondary Application shuts down.
    public void Forward(string? pluginPath) => ForwardAsync(pluginPath).GetAwaiter().GetResult();

    public async Task ForwardAsync(string? pluginPath)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var client = new NamedPipeClientStream(".", _name, PipeDirection.Out, PipeOptions.Asynchronous);
        await client.ConnectAsync(timeout.Token).ConfigureAwait(false);
        var body = Encoding.UTF8.GetBytes(pluginPath ?? "");
        if (body.Length > 32768) throw new InvalidDataException("Plugin path is too long.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        await client.WriteAsync(header, timeout.Token).ConfigureAwait(false);
        await client.WriteAsync(body, timeout.Token).ConfigureAwait(false);
        await client.FlushAsync(timeout.Token).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (_listener != null)
        {
            try { _listener.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        }
        _stop.Dispose();
        if (IsPrimary) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}

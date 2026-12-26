using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace MuLinuxLauncher.Services;

/// <summary>
/// Local TCP bridge listening on 127.0.0.1:44407 (inside MuMain's 44288-44543 ConnectServer range)
/// and forwarding raw TCP streams to the remote Portwarp ConnectServer endpoint.
/// Keeps MuMain in encrypted=0 / g_bGameServerConnected=0 mode on the login screen.
/// </summary>
public sealed class TcpBridgeService : IDisposable
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    public bool IsRunning => _listener != null && _cts != null && !_cts.IsCancellationRequested;
    public int LocalPort { get; private set; }
    public string RemoteHost { get; private set; } = "";
    public int RemotePort { get; private set; }

    public int Start(int preferredLocalPort, string remoteHost, int remotePort)
    {
        if (IsRunning && RemoteHost == remoteHost && RemotePort == remotePort)
        {
            return LocalPort;
        }

        Stop();

        Exception? lastError = null;
        for (var port = preferredLocalPort; port <= Math.Min(44543, preferredLocalPort + 15); port++)
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                listener.Start();

                _listener = listener;
                LocalPort = port;
                RemoteHost = remoteHost;
                RemotePort = remotePort;
                _cts = new CancellationTokenSource();
                _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, remoteHost, remotePort, _cts.Token));
                return LocalPort;
            }
            catch (SocketException ex)
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException(
            $"Não foi possível abrir a ponte TCP local na faixa 44407-44422: {lastError?.Message}",
            lastError);
    }

    public void Stop()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
            // ignore
        }

        try
        {
            _listener?.Stop();
        }
        catch
        {
            // ignore
        }

        _listener = null;
        _cts?.Dispose();
        _cts = null;
        _acceptLoop = null;
    }

    private static async Task AcceptLoopAsync(TcpListener listener, string remoteHost, int remotePort, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient? incoming = null;
            try
            {
                incoming = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => ForwardClientAsync(incoming, remoteHost, remotePort, ct), ct);
            }
            catch (OperationCanceledException)
            {
                incoming?.Dispose();
                break;
            }
            catch (ObjectDisposedException)
            {
                incoming?.Dispose();
                break;
            }
            catch
            {
                incoming?.Dispose();
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task ForwardClientAsync(TcpClient localClient, string remoteHost, int remotePort, CancellationToken ct)
    {
        using (localClient)
        using (var remoteClient = new TcpClient())
        {
            try
            {
                localClient.NoDelay = true;
                remoteClient.NoDelay = true;

                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connectCts.CancelAfter(TimeSpan.FromSeconds(8));
                await remoteClient.ConnectAsync(remoteHost, remotePort, connectCts.Token).ConfigureAwait(false);

                await using var localStream = localClient.GetStream();
                await using var remoteStream = remoteClient.GetStream();

                var c2s = localStream.CopyToAsync(remoteStream, 16384, ct);
                var s2c = remoteStream.CopyToAsync(localStream, 16384, ct);

                await Task.WhenAny(c2s, s2c).ConfigureAwait(false);
            }
            catch
            {
                // Client disconnected or remote reset
            }
        }
    }

    public void Dispose()
    {
        Stop();
    }
}

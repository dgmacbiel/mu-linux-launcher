using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using MuLinuxLauncher.Models;

namespace MuLinuxLauncher.Services;

public static class ServerProbeService
{
    public static async Task<ServerProbeResult> ProbeAsync(
        string host,
        int connectPort,
        int gamePort,
        CancellationToken ct = default)
    {
        string resolvedIp = host;
        try
        {
            if (!IPAddress.TryParse(host, out _))
            {
                var addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
                var ipv4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (ipv4 != null)
                {
                    resolvedIp = ipv4.ToString();
                }
            }
        }
        catch (Exception ex)
        {
            return new ServerProbeResult(false, false, -1, host, $"Falha DNS: {ex.Message}");
        }

        // OpenMU ConnectServer hello: C1 04 00 01
        var (connectOk, connectPing) = await ProbeHelloAsync(resolvedIp, connectPort, expectedFirstByte: 0xC1, minBytes: 4, ct).ConfigureAwait(false);
        // OpenMU GameServer hello: C1 0C F1 ...
        var (gameOk, gamePing) = await ProbeHelloAsync(resolvedIp, gamePort, expectedFirstByte: 0xC1, minBytes: 4, ct).ConfigureAwait(false);

        var bestPing = connectOk ? connectPing : (gameOk ? gamePing : -1);
        string detail;
        if (connectOk && gameOk)
        {
            detail = "Servidor pronto";
        }
        else if (connectOk)
        {
            detail = "Connect OK • Game Server offline";
        }
        else if (gameOk)
        {
            detail = "Game OK • Connect Server offline";
        }
        else
        {
            detail = "Servidor offline";
        }

        return new ServerProbeResult(connectOk, gameOk, bestPing, resolvedIp, detail);
    }

    private static async Task<(bool Ok, int PingMs)> ProbeHelloAsync(
        string ip,
        int port,
        byte expectedFirstByte,
        int minBytes,
        CancellationToken ct)
    {
        using var client = new TcpClient();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

        var sw = Stopwatch.StartNew();
        try
        {
            await client.ConnectAsync(ip, port, timeoutCts.Token).ConfigureAwait(false);
            var ping = (int)Math.Max(1, sw.ElapsedMilliseconds);

            var stream = client.GetStream();
            var buf = new byte[32];
            var read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), timeoutCts.Token).ConfigureAwait(false);
            if (read >= minBytes && buf[0] == expectedFirstByte)
            {
                return (true, ping);
            }

            return (false, -1);
        }
        catch
        {
            return (false, -1);
        }
    }
}

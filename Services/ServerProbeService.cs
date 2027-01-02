using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MuLinuxLauncher.Models;

namespace MuLinuxLauncher.Services;

public static class ServerProbeService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    static ServerProbeService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"MuLinuxLauncher/{UpdateService.CurrentVersion}");
    }

    public static async Task<ServerProbeResult> ProbeAsync(
        string host,
        int connectPort,
        int gamePort,
        string? statusApiUrl = null,
        CancellationToken ct = default)
    {
        var apiTask = FetchStatusApiAsync(statusApiUrl, ct);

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
            var apiFallback = await apiTask.ConfigureAwait(false);
            var fallbackRoom = ResolveRoomName(apiFallback);
            return new ServerProbeResult(
                false,
                false,
                -1,
                host,
                $"Falha DNS: {ex.Message}",
                apiFallback?.OnlinePlayers,
                apiFallback?.MaxPlayers,
                fallbackRoom);
        }

        // OpenMU ConnectServer hello: C1 04 00 01
        var connectTask = ProbeHelloAsync(resolvedIp, connectPort, expectedFirstByte: 0xC1, minBytes: 4, ct);
        // OpenMU GameServer hello: C1 0C F1 ...
        var gameTask = ProbeHelloAsync(resolvedIp, gamePort, expectedFirstByte: 0xC1, minBytes: 4, ct);

        await Task.WhenAll(connectTask, gameTask, apiTask).ConfigureAwait(false);

        var (connectOk, connectPing) = connectTask.Result;
        var (gameOk, gamePing) = gameTask.Result;
        var apiStatus = apiTask.Result;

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

        var roomName = ResolveRoomName(apiStatus);
        return new ServerProbeResult(
            connectOk,
            gameOk,
            bestPing,
            resolvedIp,
            detail,
            apiStatus?.OnlinePlayers,
            apiStatus?.MaxPlayers,
            roomName);
    }

    private static string ResolveRoomName(RemoteStatusApiResponse? api)
    {
        var srv = api?.Servers?.FirstOrDefault(s => s.Online && !string.IsNullOrWhiteSpace(s.Name))
                  ?? api?.Servers?.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Name));
        return !string.IsNullOrWhiteSpace(srv?.Name) ? srv.Name.Trim() : "Debian";
    }

    private static async Task<RemoteStatusApiResponse?> FetchStatusApiAsync(string? url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url.Trim());
            req.Headers.Accept.ParseAdd("application/json");
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<RemoteStatusApiResponse>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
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

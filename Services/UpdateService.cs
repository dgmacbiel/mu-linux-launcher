using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MuLinuxLauncher.Models;

namespace MuLinuxLauncher.Services;

public sealed class UpdateService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    static UpdateService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"MuLinuxLauncher/{CurrentVersion}");
    }

    public static string CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";
        }
    }

    public static async Task<RemoteManifest?> FetchManifestAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        // 1. Prioriza a GitHub Contents API (evita o cache de 5 min do raw.githubusercontent.com)
        if (TryBuildGitHubApiRawUrl(url, out var apiUrl))
        {
            var apiManifest = await TryFetchManifestUrlAsync(apiUrl, isGitHubApi: true, ct).ConfigureAwait(false);
            if (apiManifest != null)
            {
                return apiManifest;
            }
        }

        // 2. Fallback para a URL original (rate limit da API ou host customizado)
        var sep = url.Contains('?') ? "&" : "?";
        var fallbackUrl = $"{url}{sep}t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
        return await TryFetchManifestUrlAsync(fallbackUrl, isGitHubApi: false, ct).ConfigureAwait(false);
    }

    private static async Task<RemoteManifest?> TryFetchManifestUrlAsync(
        string targetUrl,
        bool isGitHubApi,
        CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, targetUrl);
            request.Headers.CacheControl = new CacheControlHeaderValue
            {
                NoCache = true,
                NoStore = true,
                MaxAge = TimeSpan.Zero
            };
            request.Headers.Pragma.ParseAdd("no-cache");

            if (isGitHubApi)
            {
                request.Headers.Accept.ParseAdd("application/vnd.github.raw+json");
                request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            }

            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<RemoteManifest>(json, JsonOptions);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryBuildGitHubApiRawUrl(string rawUrl, out string apiUrl)
    {
        apiUrl = string.Empty;
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 4)
        {
            return false;
        }

        var owner = segments[0];
        var repo = segments[1];
        string branch;
        string filePath;

        if (segments.Length >= 6 &&
            segments[2].Equals("refs", StringComparison.OrdinalIgnoreCase) &&
            segments[3].Equals("heads", StringComparison.OrdinalIgnoreCase))
        {
            branch = segments[4];
            filePath = string.Join('/', segments.Skip(5));
        }
        else
        {
            branch = segments[2];
            filePath = string.Join('/', segments.Skip(3));
        }

        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        apiUrl = $"https://api.github.com/repos/{owner}/{repo}/contents/{filePath}?ref={Uri.EscapeDataString(branch)}";
        return true;
    }

    public static bool IsNewerVersion(string? remoteVersion)
    {
        if (string.IsNullOrWhiteSpace(remoteVersion))
        {
            return false;
        }

        var cleanRemote = remoteVersion.Trim().TrimStart('v', 'V');
        if (Version.TryParse(cleanRemote, out var rv) && Version.TryParse(CurrentVersion, out var cv))
        {
            return rv > cv;
        }

        return false;
    }

    public static string? GetDownloadUrlForCurrentPlatform(RemoteManifest manifest)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return manifest.WindowsDownloadUrl;
        }

        var isAppImage = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE"));
        if (isAppImage && !string.IsNullOrWhiteSpace(manifest.LinuxAppImageDownloadUrl))
        {
            return manifest.LinuxAppImageDownloadUrl;
        }

        return !string.IsNullOrWhiteSpace(manifest.LinuxBinaryDownloadUrl)
            ? manifest.LinuxBinaryDownloadUrl
            : manifest.LinuxAppImageDownloadUrl;
    }

    public static async Task<(bool Ok, string Message)> DownloadAndApplySelfUpdateAsync(
        RemoteManifest manifest,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        var downloadUrl = GetDownloadUrlForCurrentPlatform(manifest);
        if (string.IsNullOrWhiteSpace(downloadUrl))
        {
            return (false, "URL de download não configurada no manifest.json para este sistema.");
        }

        var appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
        var targetPath = !string.IsNullOrEmpty(appImagePath) ? appImagePath : Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return (false, "Não foi possível localizar o executável atual.");
        }

        var tempPath = targetPath + ".new";
        using (var response = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1L;
            await using var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = File.Create(tempPath);

            var buffer = new byte[65536];
            long received = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                received += read;
                if (total > 0)
                {
                    progress?.Report((int)Math.Clamp(received * 100 / total, 0, 100));
                }
            }
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var scriptPath = Path.Combine(Path.GetTempPath(), $"mulinux_update_{Environment.ProcessId}.cmd");
            var script = $"""
@echo off
timeout /t 2 /nobreak >nul
move /y "{tempPath}" "{targetPath}"
start "" "{targetPath}"
del "%~f0"
""";
            File.WriteAllText(scriptPath, script);
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            });
            return (true, "Atualização baixada! Reiniciando launcher...");
        }
        else
        {
            File.SetUnixFileMode(
                tempPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

            File.Move(tempPath, targetPath, overwrite: true);

            Process.Start(new ProcessStartInfo
            {
                FileName = targetPath,
                UseShellExecute = false
            });
            return (true, "Atualização aplicada! Reiniciando launcher...");
        }
    }
}

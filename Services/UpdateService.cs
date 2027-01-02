using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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

    private static readonly HttpClient ManifestHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly HttpClient DownloadHttp = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 10
    })
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    static UpdateService()
    {
        var ua = $"MuLinuxLauncher/{CurrentVersion}";
        ManifestHttp.DefaultRequestHeaders.UserAgent.ParseAdd(ua);
        DownloadHttp.DefaultRequestHeaders.UserAgent.ParseAdd(ua);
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

            using var response = await ManifestHttp.SendAsync(request, ct).ConfigureAwait(false);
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

    public static string? GetExpectedSha256ForCurrentPlatform(RemoteManifest manifest)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return manifest.WindowsSha256;
        }

        var isAppImage = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE"));
        if (isAppImage && !string.IsNullOrWhiteSpace(manifest.LinuxAppImageDownloadUrl))
        {
            return manifest.LinuxAppImageSha256;
        }

        return !string.IsNullOrWhiteSpace(manifest.LinuxBinaryDownloadUrl)
            ? manifest.LinuxBinarySha256
            : manifest.LinuxAppImageSha256;
    }

    public static async Task<(bool Ok, string Message)> DownloadAndApplySelfUpdateAsync(
        RemoteManifest manifest,
        IProgress<int>? progress = null,
        Action? beforeRelaunch = null,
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
        TryDeleteFile(tempPath);

        try
        {
            long expectedTotal = -1;
            long received = 0;

            using (var response = await DownloadHttp.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                expectedTotal = response.Content.Headers.ContentLength ?? -1L;

                await using var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true);

                var buffer = new byte[131072];
                int read;
                while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    received += read;
                    if (expectedTotal > 0)
                    {
                        progress?.Report((int)Math.Clamp(received * 100 / expectedTotal, 0, 100));
                    }
                }
            }

            if (received <= 0 || (expectedTotal > 0 && received != expectedTotal))
            {
                TryDeleteFile(tempPath);
                return (false, "Download incompleto da atualização. Tente novamente.");
            }

            var expectedSha256 = GetExpectedSha256ForCurrentPlatform(manifest)?.Trim();
            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                var actualSha256 = await ComputeSha256Async(tempPath, ct).ConfigureAwait(false);
                if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(tempPath);
                    return (false, "Falha na verificação de integridade (SHA-256) do arquivo baixado.");
                }
            }

            progress?.Report(100);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var scriptPath = Path.Combine(Path.GetTempPath(), $"mulinux_update_{Environment.ProcessId}.cmd");
                const string script = """
@echo off
chcp 65001 >nul
setlocal
set /a retries=0
:wait_loop
timeout /t 1 /nobreak >nul
move /y "%MULINUX_UPDATE_SRC%" "%MULINUX_UPDATE_DST%" >nul 2>&1
if %errorlevel%==0 goto launch
set /a retries+=1
if %retries% LSS 20 goto wait_loop
exit /b 1
:launch
set "MULINUX_UPDATE_SRC="
start "" "%MULINUX_UPDATE_DST%" --restarting
del /f /q "%~f0" >nul 2>&1
""";
                File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                beforeRelaunch?.Invoke();

                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/d /c \"{scriptPath}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                psi.Environment["MULINUX_UPDATE_SRC"] = tempPath;
                psi.Environment["MULINUX_UPDATE_DST"] = targetPath;

                Process.Start(psi);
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
                beforeRelaunch?.Invoke();

                var appDir = Environment.GetEnvironmentVariable("APPDIR");
                var owd = Environment.GetEnvironmentVariable("OWD");
                var workingDir = !string.IsNullOrEmpty(owd) && Directory.Exists(owd)
                    ? owd
                    : (Path.GetDirectoryName(targetPath) ?? Environment.CurrentDirectory);

                var psi = new ProcessStartInfo
                {
                    FileName = targetPath,
                    Arguments = "--restarting",
                    WorkingDirectory = workingDir,
                    UseShellExecute = false
                };

                // Limpa variáveis herdadas do mount FUSE do AppImage antigo
                foreach (var key in new[] { "APPIMAGE", "APPDIR", "ARGV0", "OWD" })
                {
                    psi.Environment.Remove(key);
                }

                if (!string.IsNullOrEmpty(appDir) &&
                    psi.Environment.TryGetValue("LD_LIBRARY_PATH", out var ldPath) &&
                    !string.IsNullOrEmpty(ldPath))
                {
                    var normalizedAppDir = appDir.TrimEnd('/');
                    var remaining = ldPath
                        .Split(':', StringSplitOptions.RemoveEmptyEntries)
                        .Where(p => !p.StartsWith(normalizedAppDir, StringComparison.Ordinal))
                        .ToArray();

                    if (remaining.Length == 0)
                    {
                        psi.Environment.Remove("LD_LIBRARY_PATH");
                    }
                    else
                    {
                        psi.Environment["LD_LIBRARY_PATH"] = string.Join(':', remaining);
                    }
                }

                Process.Start(psi);
                return (true, "Atualização aplicada! Reiniciando launcher...");
            }
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // ignore
        }
    }
}

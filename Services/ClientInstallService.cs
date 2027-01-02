using System;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MuLinuxLauncher.Models;

namespace MuLinuxLauncher.Services;

public static class ClientInstallService
{
    private const string DefaultClientVersion = "1.51.0";
    private const string DefaultDataTag = "1dca1ec64c46e125";
    private const string DefaultAudioTag = "s6";

    private static readonly string GitHubBase = string.Concat("https://", "github.com/");

    private static readonly string DefaultWindowsZipUrl =
        GitHubBase + "dgmacbiel/mu-linux-launcher/releases/download/client-v1.51.0/MuClient-win-x64-v1.51.0.zip";

    private static readonly string DefaultLinuxZipUrl =
        GitHubBase + "dgmacbiel/mu-linux-launcher/releases/download/client-v1.51.0/MuClient-linux-x64-v1.51.0.zip";

    private static readonly string DefaultDataTarGzUrl =
        GitHubBase + "Mutizens/MuMain/releases/download/data-1dca1ec64c46e125/MuMain-data-1dca1ec64c46e125.tar.gz";

    private static readonly string DefaultAudioZipUrl =
        GitHubBase + "dgmacbiel/mu-linux-launcher/releases/download/client-v1.51.0/MuClient-audio-s6.zip";

    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 10
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    static ClientInstallService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"MuLinuxLauncher/{UpdateService.CurrentVersion}");
    }

    private static string ResolveRuntimeUrl(RemoteManifest? manifest)
    {
        bool isWin = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        return isWin
            ? (!string.IsNullOrWhiteSpace(manifest?.ClientWindowsZipUrl) ? manifest!.ClientWindowsZipUrl!.Trim() : DefaultWindowsZipUrl)
            : (!string.IsNullOrWhiteSpace(manifest?.ClientLinuxZipUrl) ? manifest!.ClientLinuxZipUrl!.Trim() : DefaultLinuxZipUrl);
    }

    private static string ResolveDataUrl(RemoteManifest? manifest) =>
        !string.IsNullOrWhiteSpace(manifest?.ClientDataTarGzUrl)
            ? manifest!.ClientDataTarGzUrl!.Trim()
            : DefaultDataTarGzUrl;

    private static string? ResolveAudioUrl(RemoteManifest? manifest) =>
        manifest != null && manifest.ClientAudioZipUrl == ""
            ? null
            : (!string.IsNullOrWhiteSpace(manifest?.ClientAudioZipUrl) ? manifest!.ClientAudioZipUrl!.Trim() : DefaultAudioZipUrl);

    private static string SanitizeTag(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_')
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    private static string ShortUrlHash(string url)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(url.Trim()));
        return Convert.ToHexString(bytes).ToLowerInvariant()[..12];
    }

    private static string ResolveRuntimeTag(RemoteManifest? manifest)
    {
        if (!string.IsNullOrWhiteSpace(manifest?.ClientVersion))
        {
            var clean = SanitizeTag(manifest.ClientVersion.TrimStart('v', 'V'));
            if (!string.IsNullOrEmpty(clean))
            {
                return clean;
            }
        }

        return DefaultClientVersion;
    }

    private static string ResolveDataTag(RemoteManifest? manifest, string dataUrl)
    {
        if (!string.IsNullOrWhiteSpace(manifest?.ClientDataVersion))
        {
            var clean = SanitizeTag(manifest.ClientDataVersion);
            if (!string.IsNullOrEmpty(clean))
            {
                return clean;
            }
        }

        if (string.Equals(dataUrl, DefaultDataTarGzUrl, StringComparison.OrdinalIgnoreCase))
        {
            return DefaultDataTag;
        }

        var fileName = Path.GetFileName(dataUrl.Split('?')[0]);
        const string prefix = "MuMain-data-";
        const string suffix = ".tar.gz";
        if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
            fileName.Length > prefix.Length + suffix.Length)
        {
            var extracted = SanitizeTag(fileName[prefix.Length..^suffix.Length]);
            if (!string.IsNullOrEmpty(extracted))
            {
                return extracted;
            }
        }

        return ShortUrlHash(dataUrl);
    }

    private static string ResolveAudioTag(RemoteManifest? manifest, string audioUrl)
    {
        if (!string.IsNullOrWhiteSpace(manifest?.ClientAudioVersion))
        {
            var clean = SanitizeTag(manifest.ClientAudioVersion);
            if (!string.IsNullOrEmpty(clean))
            {
                return clean;
            }
        }

        if (string.Equals(audioUrl, DefaultAudioZipUrl, StringComparison.OrdinalIgnoreCase) ||
            audioUrl.EndsWith("/MuClient-audio-s6.zip", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultAudioTag;
        }

        return ShortUrlHash(audioUrl);
    }

    public static bool NeedsClientUpdate(string? clientDir, RemoteManifest? manifest)
    {
        if (string.IsNullOrWhiteSpace(clientDir) || manifest == null || !Directory.Exists(clientDir))
        {
            return false;
        }

        var fullTarget = Path.GetFullPath(clientDir);

        // Só atualiza automaticamente instalações gerenciadas (que possuem marcador anterior)
        var runtimeTag = ResolveRuntimeTag(manifest);
        var expectedRuntimeMarker = Path.Combine(fullTarget, $".installed-runtime-{runtimeTag}.ok");
        if (HasAnyMarker(fullTarget, ".installed-runtime-*.ok") && !File.Exists(expectedRuntimeMarker))
        {
            return true;
        }

        var dataUrl = ResolveDataUrl(manifest);
        var dataTag = ResolveDataTag(manifest, dataUrl);
        var expectedDataMarker = Path.Combine(fullTarget, $".installed-data-{dataTag}.ok");
        if (HasAnyMarker(fullTarget, ".installed-data-*.ok") && !File.Exists(expectedDataMarker))
        {
            return true;
        }

        var audioUrl = ResolveAudioUrl(manifest);
        if (!string.IsNullOrWhiteSpace(audioUrl))
        {
            var audioTag = ResolveAudioTag(manifest, audioUrl);
            var expectedAudioMarker = Path.Combine(fullTarget, $".installed-audio-{audioTag}.ok");
            if (HasAnyMarker(fullTarget, ".installed-audio-*.ok") && !File.Exists(expectedAudioMarker))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAnyMarker(string dir, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(dir, pattern).Any();
        }
        catch
        {
            return false;
        }
    }

    private static void CleanupOldMarkers(string dir, string pattern, string keepMarkerPath)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, pattern))
            {
                if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(keepMarkerPath), StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(file);
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    public static async Task<ClientInstallResult> InstallClientAsync(
        string targetDir,
        string profileName,
        RemoteManifest? manifest = null,
        IProgress<ClientInstallProgress>? progress = null,
        CancellationToken ct = default)
    {
        var fullTarget = Path.GetFullPath(targetDir);
        Directory.CreateDirectory(fullTarget);

        var tmpDir = Path.Combine(fullTarget, ".install-tmp");
        Directory.CreateDirectory(tmpDir);

        bool isWin = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        string runtimeUrl = ResolveRuntimeUrl(manifest);
        string dataUrl = ResolveDataUrl(manifest);
        string? audioUrl = ResolveAudioUrl(manifest);

        var runtimeTag = ResolveRuntimeTag(manifest);
        var dataTag = ResolveDataTag(manifest, dataUrl);
        var audioTag = !string.IsNullOrWhiteSpace(audioUrl) ? ResolveAudioTag(manifest, audioUrl) : DefaultAudioTag;

        var runtimeMarker = Path.Combine(fullTarget, $".installed-runtime-{runtimeTag}.ok");
        var dataMarker = Path.Combine(fullTarget, $".installed-data-{dataTag}.ok");
        var audioMarker = Path.Combine(fullTarget, $".installed-audio-{audioTag}.ok");

        void Report(int pct, string msg) =>
            progress?.Report(new ClientInstallProgress(Math.Clamp(pct, 0, 100), msg));

        try
        {
            // Stage 1: Platform runtime binaries (~20 MB) -> 0..10%
            var exePath = Path.Combine(fullTarget, MuConfigService.GetClientExecutableName());
            var libPath = Path.Combine(fullTarget, MuConfigService.GetClientLibraryName());
            if (!File.Exists(runtimeMarker) || !File.Exists(exePath) || !File.Exists(libPath))
            {
                var runtimeZip = Path.Combine(tmpDir, "runtime.zip");
                await DownloadFileAsync(
                    runtimeUrl,
                    runtimeZip,
                    stageLabel: isWin ? $"Etapa 1/3: Baixando cliente Windows v{runtimeTag}" : $"Etapa 1/3: Baixando cliente Linux v{runtimeTag}",
                    startPct: 0,
                    endPct: 7,
                    progress,
                    ct).ConfigureAwait(false);

                await ExtractZipAsync(
                    runtimeZip,
                    fullTarget,
                    stageLabel: "Etapa 1/3: Extraindo cliente",
                    startPct: 7,
                    endPct: 10,
                    progress,
                    ct).ConfigureAwait(false);

                TryDeleteFile(runtimeZip);
                await File.WriteAllTextAsync(runtimeMarker, DateTimeOffset.UtcNow.ToString("O"), ct).ConfigureAwait(false);
                CleanupOldMarkers(fullTarget, ".installed-runtime-*.ok", runtimeMarker);
            }
            else
            {
                Report(10, $"Etapa 1/3: Binários do cliente v{runtimeTag} já instalados.");
            }

            // Stage 2: Base game Data + fonts (~459 MB) -> 10..66%
            var dataVersionPath = Path.Combine(fullTarget, "Data", "DataVersion.txt");
            if (!File.Exists(dataMarker) || !File.Exists(dataVersionPath))
            {
                var dataArchive = Path.Combine(tmpDir, "data.tar.gz");
                await DownloadFileAsync(
                    dataUrl,
                    dataArchive,
                    stageLabel: "Etapa 2/3: Baixando arquivos do jogo",
                    startPct: 10,
                    endPct: 54,
                    progress,
                    ct).ConfigureAwait(false);

                await ExtractTarGzAsync(
                    dataArchive,
                    fullTarget,
                    stageLabel: "Etapa 2/3: Extraindo arquivos do jogo",
                    startPct: 54,
                    endPct: 66,
                    progress,
                    ct).ConfigureAwait(false);

                TryDeleteFile(dataArchive);
                await File.WriteAllTextAsync(dataMarker, DateTimeOffset.UtcNow.ToString("O"), ct).ConfigureAwait(false);
                CleanupOldMarkers(fullTarget, ".installed-data-*.ok", dataMarker);
            }
            else
            {
                Report(66, "Etapa 2/3: Dados do jogo já instalados.");
            }

            // Stage 3: Season 6 Music & Sound pack (~293 MB) -> 66..97%
            var soundDir = Path.Combine(fullTarget, "Data", "Sound");
            var musicDir = Path.Combine(fullTarget, "Data", "Music");
            if (!string.IsNullOrWhiteSpace(audioUrl) &&
                (!File.Exists(audioMarker) || !Directory.Exists(soundDir) || !Directory.Exists(musicDir)))
            {
                var audioZip = Path.Combine(tmpDir, "audio.zip");
                await DownloadFileAsync(
                    audioUrl!,
                    audioZip,
                    stageLabel: "Etapa 3/3: Baixando músicas e sons",
                    startPct: 66,
                    endPct: 89,
                    progress,
                    ct).ConfigureAwait(false);

                await ExtractZipAsync(
                    audioZip,
                    fullTarget,
                    stageLabel: "Etapa 3/3: Extraindo músicas e sons",
                    startPct: 89,
                    endPct: 97,
                    progress,
                    ct).ConfigureAwait(false);

                TryDeleteFile(audioZip);
                await File.WriteAllTextAsync(audioMarker, DateTimeOffset.UtcNow.ToString("O"), ct).ConfigureAwait(false);
                CleanupOldMarkers(fullTarget, ".installed-audio-*.ok", audioMarker);
            }
            else
            {
                Report(97, "Etapa 3/3: Músicas e sons prontos.");
            }

            // Stage 4: Finalize permissions, profile & cleanup -> 97..100%
            Report(98, "Finalizando instalação...");

            if (!isWin && File.Exists(exePath))
            {
                try
                {
                    var mode = File.GetUnixFileMode(exePath);
                    File.SetUnixFileMode(
                        exePath,
                        mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                }
                catch
                {
                    // Ignore chmod failures on filesystems without unix mode bits
                }
            }

            // Ensure profile config.ini exists
            var cfgPath = MuConfigService.GetMuConfigPath(fullTarget, profileName);
            if (!File.Exists(cfgPath))
            {
                var defaultCfg = new MuClientConfig { ProfileName = profileName };
                MuConfigService.SaveMuConfig(fullTarget, defaultCfg);
            }

            // Ensure ServerList.json shows "Debian" instead of default "Valhalla"
            FileVerificationService.EnsureServerListBranding(fullTarget);

            TryDeleteDirectory(tmpDir);

            if (!MuConfigService.IsValidClientDirectory(fullTarget))
            {
                return new ClientInstallResult(
                    false,
                    fullTarget,
                    "Instalação incompleta: arquivos essenciais não encontrados após extração.");
            }

            Report(100, "Cliente instalado • Pronto para jogar!");
            return new ClientInstallResult(true, fullTarget, "Cliente instalado • Pronto para jogar!");
        }
        catch (OperationCanceledException)
        {
            return new ClientInstallResult(false, fullTarget, "Instalação cancelada. Clique em INSTALAR para retomar.");
        }
    }

    private static async Task DownloadFileAsync(
        string url,
        string destinationPath,
        string stageLabel,
        int startPct,
        int endPct,
        IProgress<ClientInstallProgress>? progress,
        CancellationToken ct)
    {
        var partPath = destinationPath + ".part";
        TryDeleteFile(partPath);

        progress?.Report(new ClientInstallProgress(startPct, $"{stageLabel}..."));

        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? -1L;
            long received = 0;

            await using (var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072, useAsync: true))
            {
                var buffer = new byte[131072];
                int read;
                var lastReportTick = Environment.TickCount64;

                while ((read = await src.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    received += read;

                    var now = Environment.TickCount64;
                    if (now - lastReportTick >= 150)
                    {
                        lastReportTick = now;
                        var recvMb = received / (1024.0 * 1024.0);
                        if (totalBytes > 0)
                        {
                            var totalMb = totalBytes / (1024.0 * 1024.0);
                            var ratio = Math.Clamp((double)received / totalBytes, 0.0, 1.0);
                            var pct = startPct + (int)Math.Round(ratio * (endPct - startPct));
                            progress?.Report(new ClientInstallProgress(pct, $"{stageLabel} ({recvMb:F1} / {totalMb:F1} MB)..."));
                        }
                        else
                        {
                            progress?.Report(new ClientInstallProgress(startPct, $"{stageLabel} ({recvMb:F1} MB)..."));
                        }
                    }
                }
            }

            if (received <= 0 || (totalBytes > 0 && received != totalBytes))
            {
                throw new IOException($"Download incompleto ({received} / {totalBytes} bytes).");
            }

            File.Move(partPath, destinationPath, overwrite: true);
            progress?.Report(new ClientInstallProgress(endPct, $"{stageLabel} concluído."));
        }
        catch
        {
            TryDeleteFile(partPath);
            throw;
        }
    }

    private static async Task ExtractZipAsync(
        string zipPath,
        string targetDir,
        string stageLabel,
        int startPct,
        int endPct,
        IProgress<ClientInstallProgress>? progress,
        CancellationToken ct)
    {
        var rootWithSep = EnsureTrailingSeparator(Path.GetFullPath(targetDir));
        progress?.Report(new ClientInstallProgress(startPct, $"{stageLabel}..."));

        using var archive = ZipFile.OpenRead(zipPath);
        int totalEntries = Math.Max(1, archive.Entries.Count);
        int done = 0;
        var lastReportTick = Environment.TickCount64;

        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            done++;

            var rel = NormalizeArchivePath(entry.FullName);
            if (string.IsNullOrEmpty(rel))
            {
                continue;
            }

            var destPath = Path.GetFullPath(Path.Combine(rootWithSep, rel));
            if (!destPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(destPath);
            }
            else
            {
                var parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                await using var entryStream = entry.Open();
                await using var outStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await entryStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
            }

            var now = Environment.TickCount64;
            if (now - lastReportTick >= 150 || done == totalEntries)
            {
                lastReportTick = now;
                var ratio = Math.Clamp((double)done / totalEntries, 0.0, 1.0);
                var pct = startPct + (int)Math.Round(ratio * (endPct - startPct));
                var innerPct = (int)Math.Round(ratio * 100);
                progress?.Report(new ClientInstallProgress(pct, $"{stageLabel} ({innerPct}%)..."));
            }
        }
    }

    private static async Task ExtractTarGzAsync(
        string tarGzPath,
        string targetDir,
        string stageLabel,
        int startPct,
        int endPct,
        IProgress<ClientInstallProgress>? progress,
        CancellationToken ct)
    {
        var rootWithSep = EnsureTrailingSeparator(Path.GetFullPath(targetDir));
        progress?.Report(new ClientInstallProgress(startPct, $"{stageLabel}..."));

        await using var fileStream = new FileStream(tarGzPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true);
        long totalLen = Math.Max(1L, fileStream.Length);
        await using var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress, leaveOpen: true);
        await using var tarReader = new TarReader(gzipStream, leaveOpen: true);

        var lastReportTick = Environment.TickCount64;
        TarEntry? entry;

        while ((entry = await tarReader.GetNextEntryAsync(copyData: false, ct).ConfigureAwait(false)) != null)
        {
            ct.ThrowIfCancellationRequested();

            var rel = NormalizeArchivePath(entry.Name);
            if (string.IsNullOrEmpty(rel))
            {
                continue;
            }

            var destPath = Path.GetFullPath(Path.Combine(rootWithSep, rel));
            if (!destPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (entry.EntryType == TarEntryType.Directory)
            {
                Directory.CreateDirectory(destPath);
            }
            else if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
            {
                var parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                await using var outStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                if (entry.DataStream != null)
                {
                    await entry.DataStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
                }
            }

            var now = Environment.TickCount64;
            if (now - lastReportTick >= 180)
            {
                lastReportTick = now;
                var ratio = Math.Clamp((double)fileStream.Position / totalLen, 0.0, 1.0);
                var pct = startPct + (int)Math.Round(ratio * (endPct - startPct));
                var innerPct = (int)Math.Round(ratio * 100);
                progress?.Report(new ClientInstallProgress(pct, $"{stageLabel} ({innerPct}%)..."));
            }
        }

        progress?.Report(new ClientInstallProgress(endPct, $"{stageLabel} (100%)..."));
    }

    private static string NormalizeArchivePath(string rawPath)
    {
        var normalized = rawPath.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        normalized = normalized.TrimStart('/');
        if (normalized == "." || string.IsNullOrWhiteSpace(normalized))
        {
            return "";
        }

        return normalized.Replace('/', Path.DirectorySeparatorChar);
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // ignore
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MuLinuxLauncher.Models;

namespace MuLinuxLauncher.Services;

public static class FileVerificationService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    static FileVerificationService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"MuLinuxLauncher/{UpdateService.CurrentVersion}");
    }

    public static async Task<VerificationResult> VerifyClientAsync(
        string clientDir,
        string profileName,
        RemoteManifest? manifest = null,
        IProgress<VerificationProgress>? progress = null,
        CancellationToken ct = default)
    {
        var missing = new List<string>();
        int repaired = 0;

        var requiredFiles = new List<(string RelativePath, string Label)>
        {
            (MuConfigService.GetClientExecutableName(), "Executável do jogo"),
            (MuConfigService.GetClientLibraryName(), "Biblioteca de rede"),
            ("config.ini.template", "Template de configuração"),
            (Path.Combine("Data", "DataVersion.txt"), "Versão dos dados"),
            (Path.Combine("Data", "Enc1.dat"), "Tabela Enc1.dat"),
            (Path.Combine("Data", "Dec2.dat"), "Tabela Dec2.dat"),
            (Path.Combine("Data", "gate.bmd"), "Portais (gate.bmd)"),
            (Path.Combine("Data", "Local", "ServerList.json"), "Lista de servidores")
        };

        var requiredDirs = new List<(string RelativePath, string Label)>
        {
            ("Data", "Pasta Data"),
            (Path.Combine("Data", "Interface"), "Interface"),
            (Path.Combine("Data", "Item"), "Itens"),
            (Path.Combine("Data", "Monster"), "Monstros"),
            (Path.Combine("Data", "Player"), "Personagens"),
            (Path.Combine("Data", "World1"), "Mapa Lorencia"),
            ("shaders", "Shaders"),
            ("fonts", "Fontes")
        };

        var manifestFiles = manifest?.Files ?? new List<ManifestFileEntry>();
        int totalSteps = requiredFiles.Count + requiredDirs.Count + manifestFiles.Count + 1;
        int currentStep = 0;

        void Report(string msg)
        {
            currentStep++;
            var pct = (int)Math.Clamp(currentStep * 100.0 / Math.Max(1, totalSteps), 0, 100);
            progress?.Report(new VerificationProgress(pct, msg));
        }

        // 1. Essential files
        foreach (var (relPath, label) in requiredFiles)
        {
            ct.ThrowIfCancellationRequested();
            var fullPath = Path.Combine(clientDir, relPath);
            Report($"Verificando {relPath}...");
            if (!File.Exists(fullPath) || new FileInfo(fullPath).Length == 0)
            {
                missing.Add($"{relPath} ({label})");
            }
            else if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && relPath == "Main")
            {
                // Ensure Main has execute permission on Linux
                try
                {
                    var mode = File.GetUnixFileMode(fullPath);
                    if (!mode.HasFlag(UnixFileMode.UserExecute))
                    {
                        File.SetUnixFileMode(fullPath, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                        repaired++;
                    }
                }
                catch
                {
                    // ignore permission read failures on non-unix fs
                }
            }

            await Task.Delay(25, ct).ConfigureAwait(false);
        }

        // 2. Essential folders (non-empty)
        foreach (var (relPath, label) in requiredDirs)
        {
            ct.ThrowIfCancellationRequested();
            var fullPath = Path.Combine(clientDir, relPath);
            Report($"Verificando {relPath}/...");
            if (!Directory.Exists(fullPath))
            {
                missing.Add($"{relPath}/ ({label})");
            }
            else
            {
                using var enumerator = Directory.EnumerateFileSystemEntries(fullPath).GetEnumerator();
                if (!enumerator.MoveNext())
                {
                    missing.Add($"{relPath}/ vazia ({label})");
                }
            }

            await Task.Delay(20, ct).ConfigureAwait(false);
        }

        // 3. Optional remote manifest SHA-256 verification & auto-repair
        foreach (var entry in manifestFiles)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(entry.Path))
            {
                Report("Ignorando entrada vazia...");
                continue;
            }

            var safeRel = entry.Path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            var fullPath = Path.GetFullPath(Path.Combine(clientDir, safeRel));
            var clientRoot = Path.GetFullPath(clientDir);
            if (!fullPath.StartsWith(clientRoot, StringComparison.OrdinalIgnoreCase))
            {
                Report($"Ignorando caminho inválido: {entry.Path}");
                continue;
            }

            Report($"Validando hash: {entry.Path}...");
            bool ok = File.Exists(fullPath);
            if (ok && !string.IsNullOrWhiteSpace(entry.Sha256))
            {
                var actualHash = await ComputeSha256Async(fullPath, ct).ConfigureAwait(false);
                ok = string.Equals(actualHash, entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase);
            }

            if (!ok)
            {
                if (!string.IsNullOrWhiteSpace(entry.DownloadUrl))
                {
                    try
                    {
                        Report($"Reparando {entry.Path}...");
                        var dir = Path.GetDirectoryName(fullPath);
                        if (!string.IsNullOrEmpty(dir))
                        {
                            Directory.CreateDirectory(dir);
                        }

                        var bytes = await Http.GetByteArrayAsync(entry.DownloadUrl, ct).ConfigureAwait(false);
                        await File.WriteAllBytesAsync(fullPath, bytes, ct).ConfigureAwait(false);
                        repaired++;
                    }
                    catch
                    {
                        missing.Add(entry.Path);
                    }
                }
                else
                {
                    missing.Add(entry.Path);
                }
            }
        }

        // 4. Verify & ensure user profile config.ini + ServerList.json branding
        Report("Verificando perfil e config.ini...");
        try
        {
            var cfgPath = MuConfigService.GetMuConfigPath(clientDir, profileName);
            if (!File.Exists(cfgPath))
            {
                var defaultCfg = new MuClientConfig { ProfileName = profileName };
                MuConfigService.SaveMuConfig(clientDir, defaultCfg);
                repaired++;
            }
        }
        catch
        {
            missing.Add("config.ini (perfil do usuário)");
        }

        if (EnsureServerListBranding(clientDir))
        {
            repaired++;
        }

        int totalChecked = requiredFiles.Count + requiredDirs.Count + manifestFiles.Count + 1;
        if (missing.Count == 0)
        {
            var summary = repaired > 0
                ? $"Arquivos OK ({totalChecked} itens verificados • {repaired} reparado(s))"
                : $"Todos os arquivos verificados ({totalChecked} itens íntegros)";
            return new VerificationResult(true, totalChecked, repaired, missing, summary);
        }

        var firstMissing = missing[0];
        var summaryErr = missing.Count == 1
            ? $"Arquivo ausente/inválido: {firstMissing}"
            : $"{missing.Count} itens ausentes (ex.: {firstMissing})";
        return new VerificationResult(false, totalChecked, repaired, missing, summaryErr);
    }

    public static bool EnsureServerListBranding(string clientDir, string targetGroupName = "Debian")
    {
        try
        {
            var serverListPath = Path.Combine(clientDir, "Data", "Local", "ServerList.json");
            if (!File.Exists(serverListPath))
            {
                return false;
            }

            var raw = File.ReadAllText(serverListPath, new UTF8Encoding(false));
            var root = JsonNode.Parse(raw);
            if (root?["groups"] is not JsonArray groups)
            {
                return false;
            }

            bool changed = false;
            foreach (var item in groups)
            {
                if (item is JsonObject obj &&
                    obj["id"]?.GetValue<int>() == 0)
                {
                    var currentName = obj["name"]?.GetValue<string>();
                    if (!string.Equals(currentName, targetGroupName, StringComparison.Ordinal))
                    {
                        obj["name"] = targetGroupName;
                        changed = true;
                    }
                    break;
                }
            }

            if (changed)
            {
                var updated = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
                File.WriteAllText(serverListPath, updated, new UTF8Encoding(false));
            }

            return changed;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken ct)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

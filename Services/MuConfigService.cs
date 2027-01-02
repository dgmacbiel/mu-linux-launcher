using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using MuLinuxLauncher.Models;

namespace MuLinuxLauncher.Services;

public static class MuConfigService
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string GetLauncherConfigDirectory()
    {
        var baseDir = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : (Environment.GetEnvironmentVariable("XDG_CONFIG_HOME")
               ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"));

        var dir = Path.Combine(baseDir, "MuLinuxLauncher");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetLauncherSettingsPath() =>
        Path.Combine(GetLauncherConfigDirectory(), "launcher-settings.json");

    public static LauncherSettings LoadLauncherSettings()
    {
        var path = GetLauncherSettingsPath();
        if (File.Exists(path))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(path, Utf8NoBom), JsonOpts);
                if (parsed != null)
                {
                    if (string.Equals(parsed.GitHubOwner?.Trim(), "dgamcbiel", StringComparison.OrdinalIgnoreCase))
                    {
                        parsed.GitHubOwner = "dgmacbiel";
                        try
                        {
                            SaveLauncherSettings(parsed);
                        }
                        catch
                        {
                            // ignore transient write errors
                        }
                    }

                    return parsed;
                }
            }
            catch
            {
                // fallback to default
            }
        }

        return new LauncherSettings();
    }

    public static void SaveLauncherSettings(LauncherSettings settings)
    {
        var path = GetLauncherSettingsPath();
        File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOpts), Utf8NoBom);
    }

    public static string GetDefaultClientInstallDirectory()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "MuLinux", "Client");
        }

        var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var dataHome = !string.IsNullOrWhiteSpace(xdgData)
            ? xdgData
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(dataHome, "MuLinux", "Client");
    }

    public static string? DetectClientDirectory(string? configuredDir)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredDir))
        {
            candidates.Add(configuredDir);
        }

        var appImagePath = Environment.GetEnvironmentVariable("APPIMAGE");
        var exeDir = !string.IsNullOrEmpty(appImagePath)
            ? Path.GetDirectoryName(appImagePath)
            : Path.GetDirectoryName(Environment.ProcessPath);

        var baseDirs = new[]
        {
            exeDir,
            AppContext.BaseDirectory,
            Directory.GetCurrentDirectory()
        }.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct();

        foreach (var d in baseDirs)
        {
            var dir = d!;
            candidates.Add(dir);
            candidates.Add(Path.Combine(dir, "Client"));
            var parent = Directory.GetParent(dir);
            if (parent != null)
            {
                candidates.Add(parent.FullName);
                candidates.Add(Path.Combine(parent.FullName, "Client"));
                var grandParent = parent.Parent;
                if (grandParent != null)
                {
                    candidates.Add(Path.Combine(grandParent.FullName, "Client"));
                }
            }
        }

        candidates.Add(GetDefaultClientInstallDirectory());

        foreach (var candidate in candidates.Distinct())
        {
            if (IsValidClientDirectory(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    public static bool IsValidClientDirectory(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return false;
        }

        var exeName = GetClientExecutableName();
        var libName = GetClientLibraryName();
        return File.Exists(Path.Combine(dir, exeName))
               && File.Exists(Path.Combine(dir, libName))
               && File.Exists(Path.Combine(dir, "Data", "DataVersion.txt"));
    }

    public static string GetClientExecutableName() =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "Main.exe" : "Main";

    public static string GetClientLibraryName() =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? "MUnique.Client.Library.dll"
            : "MUnique.Client.Library.so";

    public static string GetMuUserFolder(string profileName)
    {
        var cleanName = string.IsNullOrWhiteSpace(profileName) ? "MuLinux" : profileName.Trim();
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "MuMain", cleanName);
        }

        var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var dataHome = !string.IsNullOrWhiteSpace(xdgData)
            ? xdgData
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(dataHome, "MuMain", cleanName);
    }

    public static string GetMuConfigPath(string? clientDir, string defaultProfileName)
    {
        var profile = defaultProfileName;
        if (!string.IsNullOrWhiteSpace(clientDir))
        {
            var templatePath = Path.Combine(clientDir, "config.ini.template");
            if (File.Exists(templatePath))
            {
                var templateName = ReadIniValue(templatePath, "Client", "Name");
                if (!string.IsNullOrWhiteSpace(templateName))
                {
                    profile = templateName.Trim();
                }
                else
                {
                    try
                    {
                        UpdateIniValues(templatePath, new Dictionary<(string, string), string>
                        {
                            [("Client", "Name")] = profile
                        });
                    }
                    catch
                    {
                        // read-only client dir
                    }
                }
            }
        }

        var folder = GetMuUserFolder(profile);
        Directory.CreateDirectory(folder);
        var configPath = Path.Combine(folder, "config.ini");

        if (!File.Exists(configPath) && !string.IsNullOrWhiteSpace(clientDir))
        {
            var templatePath = Path.Combine(clientDir, "config.ini.template");
            if (File.Exists(templatePath))
            {
                File.Copy(templatePath, configPath, overwrite: false);
            }
        }

        return configPath;
    }

    public static MuClientConfig LoadMuConfig(string? clientDir, string defaultProfileName)
    {
        var cfg = new MuClientConfig { ProfileName = defaultProfileName };
        var path = GetMuConfigPath(clientDir, defaultProfileName);
        if (!File.Exists(path))
        {
            return cfg;
        }

        cfg.ProfileName = ReadIniValue(path, "Client", "Name") is { Length: > 0 } n ? n : defaultProfileName;
        cfg.RememberMe = ReadIniValue(path, "LOGIN", "RememberMe") == "1";
        cfg.SavePassword = ReadIniValue(path, "LOGIN", "SavePassword") == "1";

        var encUser = ReadIniValue(path, "LOGIN", "EncryptedUsername");
        cfg.HasEncryptedUsername = !string.IsNullOrWhiteSpace(encUser);
        cfg.DecryptedUsername = MuCredentialService.TryDecryptUsername(encUser);

        var mode = ReadIniValue(path, "Window", "Mode");
        cfg.WindowMode = string.Equals(mode, "Fullscreen", StringComparison.OrdinalIgnoreCase)
            ? "Fullscreen"
            : "Windowed";

        if (int.TryParse(ReadIniValue(path, "Window", "Width"), out var w) && w >= 640)
        {
            cfg.Width = w;
        }

        if (int.TryParse(ReadIniValue(path, "Window", "Height"), out var h) && h >= 480)
        {
            cfg.Height = h;
        }

        if (int.TryParse(ReadIniValue(path, "Audio", "SoundVolume"), out var sv))
        {
            cfg.SoundVolume = Math.Clamp(sv, 0, 10);
        }

        if (int.TryParse(ReadIniValue(path, "Audio", "MusicVolume"), out var mv))
        {
            cfg.MusicVolume = Math.Clamp(mv, 0, 10);
        }

        var ip = ReadIniValue(path, "CONNECTION SETTINGS", "ServerIP");
        if (!string.IsNullOrWhiteSpace(ip))
        {
            cfg.ServerIP = ip;
        }

        if (int.TryParse(ReadIniValue(path, "CONNECTION SETTINGS", "ServerPort"), out var port) && port > 0)
        {
            cfg.ServerPort = port;
        }

        return cfg;
    }

    public static void SaveMuConfig(
        string? clientDir,
        MuClientConfig cfg,
        string? usernameToWrite = null,
        bool usernameChanged = false,
        bool clearSavedCredentials = false)
    {
        var path = GetMuConfigPath(clientDir, cfg.ProfileName);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, BuildMinimalIni(cfg), Utf8NoBom);
        }

        var updates = new Dictionary<(string, string), string>
        {
            [("Client", "Name")] = cfg.ProfileName,
            [("LOGIN", "RememberMe")] = cfg.RememberMe ? "1" : "0",
            [("LOGIN", "SavePassword")] = cfg.SavePassword ? "1" : "0",
            [("Window", "Width")] = cfg.Width.ToString(),
            [("Window", "Height")] = cfg.Height.ToString(),
            [("Window", "Mode")] = cfg.WindowMode,
            [("Audio", "SoundVolume")] = Math.Clamp(cfg.SoundVolume, 0, 10).ToString(),
            [("Audio", "MusicVolume")] = Math.Clamp(cfg.MusicVolume, 0, 10).ToString(),
            [("CONNECTION SETTINGS", "ServerIP")] = cfg.ServerIP,
            [("CONNECTION SETTINGS", "ServerPort")] = cfg.ServerPort.ToString(),
            [("CONNECTION SETTINGS", "Relay")] = ""
        };

        if (clearSavedCredentials || !cfg.RememberMe)
        {
            updates[("LOGIN", "EncryptedUsername")] = "";
            updates[("LOGIN", "EncryptedPassword")] = "";
        }
        else
        {
            var trimmedUser = (usernameToWrite ?? "").Trim();
            if (!string.IsNullOrEmpty(trimmedUser))
            {
                var encryptedHex = MuCredentialService.EncryptUsername(trimmedUser);
                if (!string.IsNullOrEmpty(encryptedHex))
                {
                    updates[("LOGIN", "EncryptedUsername")] = encryptedHex;
                    if (usernameChanged)
                    {
                        updates[("LOGIN", "EncryptedPassword")] = "";
                    }
                }
            }

            if (!cfg.SavePassword)
            {
                updates[("LOGIN", "EncryptedPassword")] = "";
            }
        }

        UpdateIniValues(path, updates);
    }

    private static string BuildMinimalIni(MuClientConfig cfg) =>
$"""
[Client]
Name={cfg.ProfileName}
[LOGIN]
RememberMe={(cfg.RememberMe ? 1 : 0)}
SavePassword={(cfg.SavePassword ? 1 : 0)}
Language=Eng
EncryptedUsername=
EncryptedPassword=
[Window]
Width={cfg.Width}
Height={cfg.Height}
Mode={cfg.WindowMode}
[Audio]
SoundVolume={Math.Clamp(cfg.SoundVolume, 0, 10)}
MusicVolume={Math.Clamp(cfg.MusicVolume, 0, 10)}
[CONNECTION SETTINGS]
ServerIP={cfg.ServerIP}
ServerPort={cfg.ServerPort}
Relay=
""";

    private static string? ReadIniValue(string path, string section, string key)
    {
        string currentSection = "";
        foreach (var rawLine in File.ReadLines(path, Encoding.UTF8))
        {
            var line = rawLine.TrimStart('\uFEFF').Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line[1..^1].Trim();
                continue;
            }

            if (!string.Equals(currentSection, section, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var k = line[..eq].Trim();
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            {
                return line[(eq + 1)..].Trim();
            }
        }

        return null;
    }

    private static void UpdateIniValues(string path, Dictionary<(string Section, string Key), string> updates)
    {
        var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
        if (lines.Count > 0)
        {
            lines[0] = lines[0].TrimStart('\uFEFF');
        }

        var applied = new HashSet<(string, string)>();
        string currentSection = "";

        for (int i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                currentSection = trimmed[1..^1].Trim();
                continue;
            }

            if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#'))
            {
                continue;
            }

            var eq = trimmed.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = trimmed[..eq].Trim();
            foreach (var kv in updates)
            {
                if (string.Equals(kv.Key.Section, currentSection, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(kv.Key.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = $"{kv.Key.Key}={kv.Value}";
                    applied.Add(kv.Key);
                    break;
                }
            }
        }

        foreach (var group in updates.Where(kv => !applied.Contains(kv.Key)).GroupBy(kv => kv.Key.Section))
        {
            int insertIndex = -1;
            bool inTarget = false;
            for (int i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                {
                    var sec = trimmed[1..^1].Trim();
                    if (inTarget)
                    {
                        insertIndex = i;
                        break;
                    }

                    if (string.Equals(sec, group.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        inTarget = true;
                        insertIndex = lines.Count;
                    }
                }
            }

            if (inTarget && insertIndex >= 0)
            {
                foreach (var kv in group)
                {
                    lines.Insert(insertIndex++, $"{kv.Key.Key}={kv.Value}");
                }
            }
            else
            {
                lines.Add($"[{group.Key}]");
                foreach (var kv in group)
                {
                    lines.Add($"{kv.Key.Key}={kv.Value}");
                }
            }
        }

        File.WriteAllLines(path, lines, Utf8NoBom);
    }
}

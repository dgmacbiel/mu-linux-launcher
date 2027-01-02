using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MuLinuxLauncher.Models;

public sealed class LauncherSettings
{
    [JsonPropertyName("savedUsername")]
    public string SavedUsername { get; set; } = "";

    [JsonPropertyName("clientDirectory")]
    public string ClientDirectory { get; set; } = "";

    [JsonPropertyName("minimizeOnLaunch")]
    public bool MinimizeOnLaunch { get; set; } = true;

    [JsonPropertyName("remoteHost")]
    public string RemoteHost { get; set; } = "vf35momn.free.tryportwarp.cc";

    [JsonPropertyName("remoteConnectPort")]
    public int RemoteConnectPort { get; set; } = 15685;

    [JsonPropertyName("remoteGamePort")]
    public int RemoteGamePort { get; set; } = 13046;

    [JsonPropertyName("bridgePort")]
    public int BridgePort { get; set; } = 44407;

    [JsonPropertyName("profileName")]
    public string ProfileName { get; set; } = "MuLinux";

    [JsonPropertyName("githubOwner")]
    public string GitHubOwner { get; set; } = "dgmacbiel";

    [JsonPropertyName("githubRepo")]
    public string GitHubRepo { get; set; } = "mu-linux-launcher";

    [JsonPropertyName("githubBranch")]
    public string GitHubBranch { get; set; } = "main";

    [JsonPropertyName("manifestUrl")]
    public string ManifestUrl { get; set; } = "";

    [JsonPropertyName("statusApiUrl")]
    public string StatusApiUrl { get; set; } = string.Concat(
        "https://",
        "g-eduardo.",
        "tail2167aa.",
        "ts.net/mu-api/status");

    public string ResolveManifestUrl()
    {
        if (!string.IsNullOrWhiteSpace(ManifestUrl))
        {
            return ManifestUrl;
        }

        if (string.IsNullOrWhiteSpace(GitHubOwner) || string.IsNullOrWhiteSpace(GitHubRepo))
        {
            return "";
        }

        var branch = string.IsNullOrWhiteSpace(GitHubBranch) ? "main" : GitHubBranch.Trim();
        return string.Concat(
            "https://",
            "raw.githubusercontent.com/",
            GitHubOwner.Trim(),
            "/",
            GitHubRepo.Trim(),
            "/",
            branch,
            "/manifest.json");
    }
}

public sealed class ManifestFileEntry
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = "";

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    [JsonPropertyName("url")]
    public string? DownloadUrl { get; set; }
}

public sealed class RemoteManifest
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("remoteHost")]
    public string? RemoteHost { get; set; }

    [JsonPropertyName("remoteConnectPort")]
    public int? RemoteConnectPort { get; set; }

    [JsonPropertyName("remoteGamePort")]
    public int? RemoteGamePort { get; set; }

    [JsonPropertyName("statusApiUrl")]
    public string? StatusApiUrl { get; set; }

    [JsonPropertyName("windowsDownloadUrl")]
    public string? WindowsDownloadUrl { get; set; }

    [JsonPropertyName("linuxAppImageDownloadUrl")]
    public string? LinuxAppImageDownloadUrl { get; set; }

    [JsonPropertyName("linuxBinaryDownloadUrl")]
    public string? LinuxBinaryDownloadUrl { get; set; }

    [JsonPropertyName("windowsSha256")]
    public string? WindowsSha256 { get; set; }

    [JsonPropertyName("linuxAppImageSha256")]
    public string? LinuxAppImageSha256 { get; set; }

    [JsonPropertyName("linuxBinarySha256")]
    public string? LinuxBinarySha256 { get; set; }

    [JsonPropertyName("releaseNotes")]
    public string? ReleaseNotes { get; set; }

    [JsonPropertyName("clientVersion")]
    public string? ClientVersion { get; set; }

    [JsonPropertyName("clientDataVersion")]
    public string? ClientDataVersion { get; set; }

    [JsonPropertyName("clientAudioVersion")]
    public string? ClientAudioVersion { get; set; }

    [JsonPropertyName("clientWindowsZipUrl")]
    public string? ClientWindowsZipUrl { get; set; }

    [JsonPropertyName("clientLinuxZipUrl")]
    public string? ClientLinuxZipUrl { get; set; }

    [JsonPropertyName("clientDataTarGzUrl")]
    public string? ClientDataTarGzUrl { get; set; }

    [JsonPropertyName("clientAudioZipUrl")]
    public string? ClientAudioZipUrl { get; set; }

    [JsonPropertyName("files")]
    public List<ManifestFileEntry>? Files { get; set; }
}

public sealed class MuClientConfig
{
    public string ProfileName { get; set; } = "MuLinux";
    public bool RememberMe { get; set; } = true;
    public bool SavePassword { get; set; } = false;
    public bool HasEncryptedUsername { get; set; } = false;
    public string? DecryptedUsername { get; set; }
    public string WindowMode { get; set; } = "Windowed"; // Windowed | Fullscreen
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public int SoundVolume { get; set; } = 5; // 0..10
    public int MusicVolume { get; set; } = 5; // 0..10
    public string ServerIP { get; set; } = "127.0.0.1";
    public int ServerPort { get; set; } = 44407;
}

public sealed record ServerProbeResult(
    bool ConnectOnline,
    bool GameOnline,
    int PingMs,
    string ResolvedAddress,
    string Detail,
    int? OnlinePlayers = null,
    int? MaxPlayers = null,
    string? RoomName = null);

public sealed class RemoteRoomStatus
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("online")]
    public bool Online { get; set; }

    [JsonPropertyName("players")]
    public int Players { get; set; }

    [JsonPropertyName("maxPlayers")]
    public int MaxPlayers { get; set; }
}

public sealed class RemoteStatusApiResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("online")]
    public bool Online { get; set; }

    [JsonPropertyName("onlinePlayers")]
    public int? OnlinePlayers { get; set; }

    [JsonPropertyName("maxPlayers")]
    public int? MaxPlayers { get; set; }

    [JsonPropertyName("servers")]
    public List<RemoteRoomStatus>? Servers { get; set; }
}

public sealed record VerificationProgress(int Percent, string Message);

public sealed record VerificationResult(
    bool Success,
    int CheckedCount,
    int RepairedCount,
    List<string> MissingItems,
    string Summary);

public sealed record ClientInstallProgress(int Percent, string Message);

public sealed record ClientInstallResult(
    bool Success,
    string ClientDirectory,
    string Summary);

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MuLinuxLauncher.Models;
using MuLinuxLauncher.Services;

namespace MuLinuxLauncher;

public partial class MainWindow : Window
{
    private static readonly (int W, int H, string Label)[] Resolutions =
    [
        (1024, 768, "1024 × 768 (Clássico 4:3)"),
        (1280, 720, "1280 × 720 (HD 16:9)"),
        (1366, 768, "1366 × 768 (Widescreen)"),
        (1600, 900, "1600 × 900 (HD+ 16:9)"),
        (1920, 1080, "1920 × 1080 (Full HD)"),
        (2560, 1440, "2560 × 1440 (QHD 16:9)")
    ];

    private readonly TcpBridgeService _bridge = new();
    private LauncherSettings _settings = new();
    private MuClientConfig _muConfig = new();
    private RemoteManifest? _latestManifest;
    private RemoteManifest? _availableUpdate;
    private string? _clientDir;
    private string _lastSyncedUsername = "";
    private bool _loadingUi = true;
    private bool _isBusy = false;
    private bool _isGameRunning = false;
    private bool _isClientVerified = false;
    private Process? _gameProcess;
    private CancellationTokenSource? _installCts;
    private DispatcherTimer? _statusTimer;
    private bool _isProbingServer = false;

    public MainWindow()
    {
        InitializeComponent();

        var runtimeTag = OperatingSystem.IsWindows()
            ? "Windows"
            : (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPIMAGE")) ? "AppImage" : "Linux");
        VersionText.Text = $"{runtimeTag} v{UpdateService.CurrentVersion}";

        ResolutionCombo.ItemsSource = Resolutions.Select(r => r.Label).ToList();

        LoadInitialState();

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private string ResolvePortalWebsiteUrl()
    {
        var owner = string.IsNullOrWhiteSpace(_settings.GitHubOwner) ? "dgmacbiel" : _settings.GitHubOwner.Trim();
        var repo = string.IsNullOrWhiteSpace(_settings.GitHubRepo) ? "mu-linux-launcher" : _settings.GitHubRepo.Trim();
        return string.Concat("https", "://", owner, ".github.io/", repo, "/");
    }

    private void OnOpenWebsiteClick(object? sender, RoutedEventArgs e)
    {
        var url = ResolvePortalWebsiteUrl();
        try
        {
            Process.Start(new ProcessStartInfo(url)
            {
                UseShellExecute = true
            });
        }
        catch
        {
            if (OperatingSystem.IsLinux())
            {
                try
                {
                    Process.Start(new ProcessStartInfo("xdg-open", url)
                    {
                        UseShellExecute = false
                    });
                }
                catch
                {
                    // ignore
                }
            }
        }
    }

    private static void SetDotColor(Border dot, string hex, bool glow = true)
    {
        dot.Background = SolidColorBrush.Parse(hex);
        if (glow)
        {
            var raw = hex.TrimStart('#');
            if (raw.Length == 6)
            {
                dot.BoxShadow = BoxShadows.Parse($"0 0 8 0 #99{raw}");
                return;
            }
        }

        dot.BoxShadow = default;
    }

    private void SetPlayButtonText(string title, string subtitle, bool showCheckIcon = false, bool showUpdateIcon = false)
    {
        PlayTitleText.Text = title;
        PlaySubtitleText.Text = subtitle;
        PlayCheckIcon.IsVisible = showCheckIcon && !showUpdateIcon;
        PlayUpdateIcon.IsVisible = showUpdateIcon;
        PlayTriangleIcon.IsVisible = !showUpdateIcon;
    }

    private void SetActionStatus(string text, string colorHex, string icon = "✓")
    {
        ActionStatusIcon.Text = icon;
        ActionStatusIcon.Foreground = SolidColorBrush.Parse(colorHex);
        ActionStatusText.Text = text;
        ActionStatusText.Foreground = SolidColorBrush.Parse(colorHex);
    }

    private void LoadInitialState()
    {
        _loadingUi = true;
        try
        {
            _settings = MuConfigService.LoadLauncherSettings();
            _clientDir = MuConfigService.DetectClientDirectory(_settings.ClientDirectory);
            if (!string.IsNullOrEmpty(_clientDir))
            {
                _settings.ClientDirectory = _clientDir;
            }

            _muConfig = MuConfigService.LoadMuConfig(_clientDir, _settings.ProfileName);

            var initialUser = !string.IsNullOrWhiteSpace(_settings.SavedUsername)
                ? _settings.SavedUsername.Trim()
                : (_muConfig.DecryptedUsername ?? "");

            _lastSyncedUsername = initialUser;
            UsernameBox.Text = initialUser;
            MinimizeOnLaunchCheck.IsChecked = _settings.MinimizeOnLaunch;

            SyncUiFromMuConfig();
            UpdateClientAvailabilityUi();
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private void SyncUiFromMuConfig()
    {
        bool prevLoading = _loadingUi;
        _loadingUi = true;
        try
        {
            RememberUserCheck.IsChecked = _muConfig.RememberMe;
            if (!string.IsNullOrWhiteSpace(_muConfig.DecryptedUsername))
            {
                UsernameBox.Text = _muConfig.DecryptedUsername;
                _settings.SavedUsername = _muConfig.DecryptedUsername;
                _lastSyncedUsername = _muConfig.DecryptedUsername;
            }

            FullScreenCheck.IsChecked = string.Equals(_muConfig.WindowMode, "Fullscreen", StringComparison.OrdinalIgnoreCase);

            var resIndex = Array.FindIndex(Resolutions, r => r.W == _muConfig.Width && r.H == _muConfig.Height);
            if (resIndex < 0)
            {
                resIndex = 1; // 1280x720 default
            }

            ResolutionCombo.SelectedIndex = resIndex;

            SoundSlider.Value = Math.Clamp(_muConfig.SoundVolume, 0, 10);
            MusicSlider.Value = Math.Clamp(_muConfig.MusicVolume, 0, 10);
            UpdateAudioLabels();
        }
        finally
        {
            _loadingUi = prevLoading;
        }
    }

    private void SetSettingsEnabled(bool enabled)
    {
        RememberUserCheck.IsEnabled = enabled;
        UsernameBox.IsEnabled = enabled;
        FullScreenCheck.IsEnabled = enabled;
        ResolutionCombo.IsEnabled = enabled;
        SoundSlider.IsEnabled = enabled;
        MusicSlider.IsEnabled = enabled;
        MinimizeOnLaunchCheck.IsEnabled = enabled;
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        await CheckUpdatesAsync();
        var probeTask = ProbeServerAsync();

        _statusTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _statusTimer.Tick += async (_, _) => await ProbeServerAsync(silent: true);
        _statusTimer.Start();

        if (string.IsNullOrEmpty(_clientDir) || !MuConfigService.IsValidClientDirectory(_clientDir))
        {
            await InstallClientAsync();
        }
        else if (ClientInstallService.NeedsClientUpdate(_clientDir, _latestManifest))
        {
            await InstallClientAsync(targetDirOverride: _clientDir, isClientUpdate: true);
        }
        else
        {
            await RunVerificationOnlyAsync(checkUpdatesFirst: false, probeAfter: false);
        }

        await probeTask;
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_statusTimer != null)
        {
            _statusTimer.Stop();
            _statusTimer = null;
        }

        try
        {
            _installCts?.Cancel();
        }
        catch
        {
            // ignore
        }

        _installCts?.Dispose();
        _installCts = null;

        if (!_isGameRunning)
        {
            PersistAllSettings();
        }

        _bridge.Dispose();
    }

    private void UpdateClientAvailabilityUi(bool preserveStatusText = false)
    {
        bool valid = !string.IsNullOrEmpty(_clientDir) && MuConfigService.IsValidClientDirectory(_clientDir);

        if (_availableUpdate != null)
        {
            SetPlayButtonText(
                $"ATUALIZAR v{_availableUpdate.Version}",
                "NOVA VERSÃO DO LAUNCHER • CLIQUE PARA BAIXAR",
                showUpdateIcon: true);
            PickClientDirBtn.IsVisible = false;
            ToolTip.SetTip(
                OpenFolderButton,
                valid
                    ? $"Abrir pasta do jogo:\n{_clientDir}\n(Botão direito para alterar pasta)"
                    : "Selecionar pasta do jogo (botão direito para mais opções)");
            if (!preserveStatusText)
            {
                ActionProgressBar.Value = 100;
                SetActionStatus($"Nova versão v{_availableUpdate.Version} disponível", "#F0C76E", "⬇");
            }

            return;
        }

        if (valid)
        {
            if (_isClientVerified)
            {
                SetPlayButtonText("JOGAR", "INICIAR MU LINUX • SALA DEBIAN", showCheckIcon: false);
            }
            else
            {
                SetPlayButtonText("VERIFICAR E JOGAR", "VERIFICA INTEGRIDADE E INICIA O JOGO", showCheckIcon: true);
            }

            PickClientDirBtn.IsVisible = false;
            ToolTip.SetTip(
                OpenFolderButton,
                $"Abrir pasta do jogo:\n{_clientDir}\n(Botão direito para alterar pasta)");
            if (!preserveStatusText)
            {
                ActionProgressBar.Value = 100;
                SetActionStatus("Pronto para jogar", "#C8D2E0", "✓");
            }
        }
        else
        {
            _isClientVerified = false;
            SetPlayButtonText("INSTALAR CLIENTE", "BAIXA E CONFIGURA O MU LINUX", showCheckIcon: false);
            PickClientDirBtn.Content = "Já tenho o jogo (selecionar pasta)";
            PickClientDirBtn.IsVisible = true;
            ToolTip.SetTip(
                OpenFolderButton,
                "Selecionar pasta do jogo (botão direito para mais opções)");
            if (!preserveStatusText)
            {
                ActionProgressBar.Value = 0;
                SetActionStatus("Cliente não encontrado. Preparando instalação...", "#E6BD63", "•");
            }
        }
    }

    private void UpdateAudioLabels()
    {
        SoundValueText.Text = $"{(int)Math.Round(SoundSlider.Value) * 10}%";
        MusicValueText.Text = $"{(int)Math.Round(MusicSlider.Value) * 10}%";
    }

    private void PersistAllSettings(bool forceWriteUsername = false)
    {
        if (_loadingUi || _isGameRunning)
        {
            return;
        }

        var remember = RememberUserCheck.IsChecked == true;
        var currentUser = remember ? (UsernameBox.Text ?? "").Trim() : "";
        bool usernameChanged = !string.Equals(currentUser, _lastSyncedUsername, StringComparison.Ordinal);

        _settings.SavedUsername = currentUser;
        _settings.MinimizeOnLaunch = MinimizeOnLaunchCheck.IsChecked == true;

        if (!string.IsNullOrWhiteSpace(_clientDir))
        {
            _settings.ClientDirectory = _clientDir;
        }

        _muConfig.ProfileName = _settings.ProfileName;
        _muConfig.RememberMe = remember;
        _muConfig.WindowMode = FullScreenCheck.IsChecked == true ? "Fullscreen" : "Windowed";

        var idx = ResolutionCombo.SelectedIndex;
        if (idx >= 0 && idx < Resolutions.Length)
        {
            _muConfig.Width = Resolutions[idx].W;
            _muConfig.Height = Resolutions[idx].H;
        }

        _muConfig.SoundVolume = Math.Clamp((int)Math.Round(SoundSlider.Value), 0, 10);
        _muConfig.MusicVolume = Math.Clamp((int)Math.Round(MusicSlider.Value), 0, 10);
        _muConfig.ServerIP = "127.0.0.1";
        _muConfig.ServerPort = _bridge.IsRunning ? _bridge.LocalPort : _settings.BridgePort;

        try
        {
            MuConfigService.SaveLauncherSettings(_settings);

            string? userToEncrypt = (remember && !string.IsNullOrEmpty(currentUser) && (usernameChanged || forceWriteUsername))
                ? currentUser
                : null;

            MuConfigService.SaveMuConfig(
                _clientDir,
                _muConfig,
                usernameToWrite: userToEncrypt,
                usernameChanged: usernameChanged);

            if (userToEncrypt != null || !remember)
            {
                _lastSyncedUsername = currentUser;
            }
        }
        catch
        {
            // Ignore transient IO failures during UI updates
        }
    }

    private async Task ProbeServerAsync(bool silent = false)
    {
        if (_isProbingServer)
        {
            return;
        }

        _isProbingServer = true;
        try
        {
            if (!silent)
            {
                SetDotColor(StatusDot, "#D4A64A");
                StatusText.Text = "Verificando servidor...";
                PlayersDivider.IsVisible = false;
                PlayersCountText.IsVisible = false;
            }

            var result = await Task.Run(() =>
                ServerProbeService.ProbeAsync(
                    _settings.RemoteHost,
                    _settings.RemoteConnectPort,
                    _settings.RemoteGamePort,
                    _settings.StatusApiUrl));

            var roomName = string.IsNullOrWhiteSpace(result.RoomName) ? "Debian" : result.RoomName;

            if (result.ConnectOnline && result.GameOnline)
            {
                SetDotColor(StatusDot, "#38D97B");
                StatusText.Text = $"ONLINE  •  {roomName}  •  Ping: {result.PingMs}ms";
                if (result.OnlinePlayers.HasValue)
                {
                    var count = Math.Max(0, result.OnlinePlayers.Value);
                    PlayersCountText.Text = count == 1 ? "1 jogador" : $"{count} jogadores";
                    PlayersDivider.IsVisible = true;
                    PlayersCountText.IsVisible = true;
                }
                else
                {
                    PlayersDivider.IsVisible = false;
                    PlayersCountText.IsVisible = false;
                }
            }
            else if (result.ConnectOnline || result.GameOnline)
            {
                SetDotColor(StatusDot, "#E5A93B");
                StatusText.Text = $"PARCIAL  •  {roomName}  •  {result.Detail}";
                PlayersDivider.IsVisible = false;
                PlayersCountText.IsVisible = false;
            }
            else
            {
                SetDotColor(StatusDot, "#E05858");
                StatusText.Text = $"OFFLINE  •  {result.Detail}";
                PlayersDivider.IsVisible = false;
                PlayersCountText.IsVisible = false;
            }
        }
        finally
        {
            _isProbingServer = false;
        }
    }

    private async Task CheckUpdatesAsync()
    {
        var manifestUrl = _settings.ResolveManifestUrl();
        if (string.IsNullOrWhiteSpace(manifestUrl))
        {
            SetDotColor(UpdateDot, "#6C7789", glow: false);
            UpdateStatusText.Text = "GitHub: repositório não configurado";
            return;
        }

        try
        {
            var manifest = await UpdateService.FetchManifestAsync(manifestUrl);
            _latestManifest = manifest;

            if (manifest == null)
            {
                SetDotColor(UpdateDot, "#8C7A58", glow: false);
                UpdateStatusText.Text = $"GitHub ({_settings.GitHubOwner}): pronto";
                return;
            }

            bool endpointChanged = false;
            if (!string.IsNullOrWhiteSpace(manifest.RemoteHost) && manifest.RemoteHost != _settings.RemoteHost)
            {
                _settings.RemoteHost = manifest.RemoteHost.Trim();
                endpointChanged = true;
            }

            if (manifest.RemoteConnectPort is > 0 and <= 65535 && manifest.RemoteConnectPort != _settings.RemoteConnectPort)
            {
                _settings.RemoteConnectPort = manifest.RemoteConnectPort.Value;
                endpointChanged = true;
            }

            if (manifest.RemoteGamePort is > 0 and <= 65535 && manifest.RemoteGamePort != _settings.RemoteGamePort)
            {
                _settings.RemoteGamePort = manifest.RemoteGamePort.Value;
                endpointChanged = true;
            }

            if (!string.IsNullOrWhiteSpace(manifest.StatusApiUrl) && manifest.StatusApiUrl.Trim() != _settings.StatusApiUrl)
            {
                _settings.StatusApiUrl = manifest.StatusApiUrl.Trim();
                endpointChanged = true;
            }

            if (endpointChanged)
            {
                MuConfigService.SaveLauncherSettings(_settings);
            }

            var releaseNotes = manifest.ReleaseNotes?.Trim();

            if (UpdateService.IsNewerVersion(manifest.Version))
            {
                _availableUpdate = manifest;
                SetDotColor(UpdateDot, "#F0C76E");
                UpdateStatusText.Text = $"Nova versão disponível: v{manifest.Version}";

                var tip = !string.IsNullOrWhiteSpace(releaseNotes)
                    ? $"Novidades da v{manifest.Version}:\n{releaseNotes}"
                    : $"Clique para atualizar para a v{manifest.Version}";
                ToolTip.SetTip(PlayButton, tip);
                ToolTip.SetTip(UpdateStatusText, tip);

                if (!_isBusy && !_isGameRunning)
                {
                    UpdateClientAvailabilityUi(preserveStatusText: true);
                }
            }
            else
            {
                _availableUpdate = null;
                ToolTip.SetTip(PlayButton, null);
                SetDotColor(UpdateDot, "#38D97B");
                UpdateStatusText.Text = $"GitHub ({_settings.GitHubOwner}): pronto";

                if (!string.IsNullOrWhiteSpace(releaseNotes))
                {
                    var currentTip = $"Versão atual (v{UpdateService.CurrentVersion}):\n{releaseNotes}";
                    ToolTip.SetTip(UpdateStatusText, currentTip);
                    ToolTip.SetTip(VersionText, currentTip);
                }

                if (!_isBusy && !_isGameRunning)
                {
                    UpdateClientAvailabilityUi(preserveStatusText: true);
                }
            }
        }
        catch
        {
            SetDotColor(UpdateDot, "#8C7A58", glow: false);
            UpdateStatusText.Text = $"GitHub ({_settings.GitHubOwner}): sem conexão para checar update";
        }
    }

    private void OnConfigChanged(object? sender, RoutedEventArgs e)
    {
        PersistAllSettings();
    }

    private void OnUsernameChanged(object? sender, TextChangedEventArgs e)
    {
        if (_loadingUi)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(UsernameBox.Text) && RememberUserCheck.IsChecked != true)
        {
            _loadingUi = true;
            RememberUserCheck.IsChecked = true;
            _loadingUi = false;
        }

        PersistAllSettings();
    }

    private void OnResolutionChanged(object? sender, SelectionChangedEventArgs e)
    {
        PersistAllSettings();
    }

    private void OnAudioSliderChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (SoundValueText == null || MusicValueText == null)
        {
            return;
        }

        UpdateAudioLabels();
        PersistAllSettings();
    }

    private async Task InstallClientAsync(string? targetDirOverride = null, bool isClientUpdate = false)
    {
        if (_isBusy || _isGameRunning)
        {
            return;
        }

        _isBusy = true;
        _installCts?.Dispose();
        _installCts = new CancellationTokenSource();
        var ct = _installCts.Token;

        PlayButton.IsEnabled = false;
        VerifyButton.IsEnabled = false;
        OpenFolderButton.IsEnabled = false;
        SetPlayButtonText(
            isClientUpdate ? "ATUALIZANDO..." : "INSTALANDO...",
            isClientUpdate ? "ATUALIZANDO CLIENTE MU LINUX" : "BAIXANDO ARQUIVOS DO MU LINUX");
        ActionProgressBar.IsVisible = true;
        ActionProgressBar.Value = 0;
        SetActionStatus(
            isClientUpdate ? "Atualizando cliente para a nova versão..." : "Preparando instalação automática do cliente...",
            "#F0C76E",
            "⬇");

        PickClientDirBtn.Content = isClientUpdate ? "Cancelar atualização" : "Cancelar instalação";
        PickClientDirBtn.IsVisible = true;
        PickClientDirBtn.IsEnabled = true;

        try
        {
            var targetDir = !string.IsNullOrWhiteSpace(targetDirOverride)
                ? targetDirOverride
                : MuConfigService.GetDefaultClientInstallDirectory();
            var progress = new Progress<ClientInstallProgress>(p =>
            {
                ActionProgressBar.Value = p.Percent;
                ActionStatusText.Text = p.Message;
            });

            var result = await Task.Run(
                () => ClientInstallService.InstallClientAsync(targetDir, _settings.ProfileName, _latestManifest, progress, ct),
                ct);

            if (result.Success)
            {
                _clientDir = result.ClientDirectory;
                _settings.ClientDirectory = _clientDir;
                MuConfigService.SaveLauncherSettings(_settings);

                _muConfig = MuConfigService.LoadMuConfig(_clientDir, _settings.ProfileName);
                SyncUiFromMuConfig();
                PersistAllSettings();

                _isClientVerified = true;
                ActionProgressBar.Value = 100;
                SetActionStatus(result.Summary, "#4CE08A", "✓");
            }
            else
            {
                SetActionStatus(result.Summary, "#E88274", "✕");
            }
        }
        catch (OperationCanceledException)
        {
            SetActionStatus("Instalação cancelada. Clique em INSTALAR para retomar.", "#E5A93B", "!");
        }
        catch (Exception ex)
        {
            SetActionStatus($"Falha na instalação: {ex.Message}", "#E88274", "✕");
        }
        finally
        {
            _installCts?.Dispose();
            _installCts = null;
            _isBusy = false;
            PlayButton.IsEnabled = true;
            VerifyButton.IsEnabled = true;
            OpenFolderButton.IsEnabled = true;
            PickClientDirBtn.IsEnabled = true;
            UpdateClientAvailabilityUi(preserveStatusText: true);
        }
    }

    private async void OnOpenClientFolderClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_clientDir) || !Directory.Exists(_clientDir))
        {
            await PickClientFolderAsync();
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_clientDir}\"")
                {
                    UseShellExecute = true
                });
            }
            else if (OperatingSystem.IsLinux())
            {
                Process.Start(new ProcessStartInfo("xdg-open", _clientDir)
                {
                    UseShellExecute = false
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo(_clientDir)
                {
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            SetActionStatus($"Não foi possível abrir a pasta: {ex.Message}", "#E88274", "✕");
        }
    }

    private async void OnChangeClientDirMenuClick(object? sender, RoutedEventArgs e)
    {
        await PickClientFolderAsync();
    }

    private async Task PickClientFolderAsync()
    {
        if (_isBusy || _isGameRunning)
        {
            return;
        }

        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Selecione a pasta Client do Mu Linux",
            AllowMultiple = false
        });

        var picked = folders.FirstOrDefault()?.Path.LocalPath;
        if (!string.IsNullOrWhiteSpace(picked))
        {
            _clientDir = picked;
            _isClientVerified = false;
            _settings.ClientDirectory = picked;
            MuConfigService.SaveLauncherSettings(_settings);
            UpdateClientAvailabilityUi();

            if (MuConfigService.IsValidClientDirectory(_clientDir))
            {
                _muConfig = MuConfigService.LoadMuConfig(_clientDir, _settings.ProfileName);
                SyncUiFromMuConfig();
                PersistAllSettings();
                ActionProgressBar.Value = 100;
                SetActionStatus("Pasta do jogo configurada • Pronto para jogar", "#4CE08A", "✓");
            }
            else
            {
                ActionProgressBar.Value = 0;
                SetActionStatus("Pasta inválida (faltam Main.exe/Main ou Data).", "#E88274", "✕");
            }
        }
    }

    private async void OnPickClientDirClick(object? sender, RoutedEventArgs e)
    {
        if (_installCts != null)
        {
            PickClientDirBtn.IsEnabled = false;
            SetActionStatus("Cancelando instalação...", "#E5A93B", "!");
            try
            {
                _installCts.Cancel();
            }
            catch
            {
                // ignore
            }
            return;
        }

        await PickClientFolderAsync();
    }

    private async Task<bool> RunVerificationOnlyAsync(bool checkUpdatesFirst, bool probeAfter)
    {
        if (_isBusy || _isGameRunning)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(_clientDir) || !MuConfigService.IsValidClientDirectory(_clientDir))
        {
            await InstallClientAsync();
            return !string.IsNullOrWhiteSpace(_clientDir) && MuConfigService.IsValidClientDirectory(_clientDir);
        }

        _isBusy = true;
        VerifyButton.IsEnabled = false;
        PlayButton.IsEnabled = false;
        SetPlayButtonText("VERIFICANDO...", "CONFERINDO INTEGRIDADE DOS ARQUIVOS", showCheckIcon: true);
        ActionProgressBar.IsVisible = true;
        ActionProgressBar.Value = 0;
        SetActionStatus("Verificando arquivos do jogo...", "#E8BE67", "↻");

        try
        {
            if (checkUpdatesFirst)
            {
                await CheckUpdatesAsync();
            }

            var progress = new Progress<VerificationProgress>(p =>
            {
                ActionProgressBar.Value = p.Percent;
                ActionStatusText.Text = p.Message;
            });

            var result = await Task.Run(() =>
                FileVerificationService.VerifyClientAsync(_clientDir, _settings.ProfileName, _latestManifest, progress));

            _isClientVerified = result.Success;
            ActionProgressBar.Value = result.Success ? 100 : Math.Max(15, ActionProgressBar.Value);
            SetActionStatus(result.Summary, result.Success ? "#4CE08A" : "#E88274", result.Success ? "✓" : "✕");

            if (probeAfter)
            {
                await ProbeServerAsync();
            }

            return result.Success;
        }
        catch (Exception ex)
        {
            _isClientVerified = false;
            SetActionStatus($"Erro na verificação: {ex.Message}", "#E88274", "✕");
            return false;
        }
        finally
        {
            _isBusy = false;
            VerifyButton.IsEnabled = true;
            PlayButton.IsEnabled = true;
            UpdateClientAvailabilityUi(preserveStatusText: true);
        }
    }

    private async void OnVerifyFilesClick(object? sender, RoutedEventArgs e)
    {
        await RunVerificationOnlyAsync(checkUpdatesFirst: true, probeAfter: true);
    }

    private async void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if (_isBusy || _isGameRunning)
        {
            return;
        }

        if (_availableUpdate != null)
        {
            await ApplyLauncherUpdateAsync();
            return;
        }

        if (string.IsNullOrWhiteSpace(_clientDir) || !MuConfigService.IsValidClientDirectory(_clientDir))
        {
            await InstallClientAsync();
            return;
        }

        // Only verify if not yet verified in this session
        if (!_isClientVerified)
        {
            var verifiedOk = await RunVerificationOnlyAsync(checkUpdatesFirst: false, probeAfter: false);
            if (!verifiedOk)
            {
                return;
            }
        }

        var exeName = MuConfigService.GetClientExecutableName();
        var exePath = Path.Combine(_clientDir, exeName);
        if (!File.Exists(exePath))
        {
            SetActionStatus($"Executável não encontrado: {exeName}", "#E88274", "✕");
            return;
        }

        PlayButton.IsEnabled = false;
        VerifyButton.IsEnabled = false;
        SetPlayButtonText("INICIANDO...", "CONECTANDO AO SERVIDOR MU LINUX");

        try
        {
            SetActionStatus("Conectando ao Mu Linux...", "#E8BE67", "▶");

            var localBridgePort = _bridge.Start(_settings.BridgePort, _settings.RemoteHost, _settings.RemoteConnectPort);
            const string localHost = "127.0.0.1";

            _muConfig.ServerIP = localHost;
            _muConfig.ServerPort = localBridgePort;
            // Force-write config.ini without BOM and with encrypted username before launching Main
            PersistAllSettings(forceWriteUsername: true);

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"connect /u{localHost} /p{localBridgePort}",
                WorkingDirectory = _clientDir,
                UseShellExecute = false
            };

            _gameProcess = Process.Start(psi);
            if (_gameProcess == null)
            {
                SetActionStatus("Falha ao iniciar o jogo.", "#E88274", "✕");
                PlayButton.IsEnabled = true;
                VerifyButton.IsEnabled = true;
                UpdateClientAvailabilityUi(preserveStatusText: true);
                return;
            }

            _isGameRunning = true;
            SetSettingsEnabled(false);
            SetPlayButtonText("EM EXECUÇÃO", "MU LINUX ESTÁ ABERTO");
            SetActionStatus("Mu Linux em execução", "#4CE08A", "▶");

            if (_settings.MinimizeOnLaunch)
            {
                WindowState = WindowState.Minimized;
            }

            _ = MonitorGameExitAsync(_gameProcess);
        }
        catch (Exception ex)
        {
            SetActionStatus($"Erro ao abrir: {ex.Message}", "#E88274", "✕");
            PlayButton.IsEnabled = true;
            VerifyButton.IsEnabled = true;
            SetSettingsEnabled(true);
            UpdateClientAvailabilityUi(preserveStatusText: true);
        }
    }

    private async Task MonitorGameExitAsync(Process proc)
    {
        try
        {
            await proc.WaitForExitAsync();
        }
        catch
        {
            // ignore
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _isGameRunning = false;
            SetSettingsEnabled(true);
            PlayButton.IsEnabled = true;
            VerifyButton.IsEnabled = true;
            UpdateClientAvailabilityUi(preserveStatusText: true);
            SetActionStatus("Jogo encerrado • Pronto para jogar", "#C8D2E0", "✓");

            _muConfig = MuConfigService.LoadMuConfig(_clientDir, _settings.ProfileName);
            SyncUiFromMuConfig();

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }
        });
    }

    private async Task ApplyLauncherUpdateAsync()
    {
        if (_availableUpdate == null || _isBusy || _isGameRunning)
        {
            return;
        }

        _isBusy = true;
        PlayButton.IsEnabled = false;
        VerifyButton.IsEnabled = false;
        OpenFolderButton.IsEnabled = false;
        SetPlayButtonText("ATUALIZANDO...", $"BAIXANDO LAUNCHER v{_availableUpdate.Version}", showUpdateIcon: true);
        ActionProgressBar.IsVisible = true;
        ActionProgressBar.Value = 0;
        SetActionStatus($"Baixando v{_availableUpdate.Version}...", "#F0C76E", "⬇");

        try
        {
            var progress = new Progress<int>(p => ActionProgressBar.Value = p);
            var (ok, message) = await UpdateService.DownloadAndApplySelfUpdateAsync(
                _availableUpdate,
                progress,
                beforeRelaunch: () => Dispatcher.UIThread.Invoke(Program.ReleaseSingleInstanceLock));
            SetActionStatus(message, ok ? "#4CE08A" : "#E88274", ok ? "✓" : "✕");
            if (ok)
            {
                await Task.Delay(700);
                Close();
            }
            else
            {
                PlayButton.IsEnabled = true;
                VerifyButton.IsEnabled = true;
                OpenFolderButton.IsEnabled = true;
                _isBusy = false;
                UpdateClientAvailabilityUi(preserveStatusText: true);
            }
        }
        catch (Exception ex)
        {
            SetActionStatus($"Falha no update: {ex.Message}", "#E88274", "✕");
            PlayButton.IsEnabled = true;
            VerifyButton.IsEnabled = true;
            OpenFolderButton.IsEnabled = true;
            _isBusy = false;
            UpdateClientAvailabilityUi(preserveStatusText: true);
        }
    }
}

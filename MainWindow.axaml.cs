using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
        (1024, 768, "1024 x 768 (Clássico 4:3)"),
        (1280, 720, "1280 x 720 (HD 16:9)"),
        (1366, 768, "1366 x 768 (Widescreen)"),
        (1600, 900, "1600 x 900 (HD+ 16:9)"),
        (1920, 1080, "1920 x 1080 (Full HD)")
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
    private Process? _gameProcess;
    private CancellationTokenSource? _installCts;
    private DispatcherTimer? _statusTimer;
    private bool _isProbingServer = false;

    public MainWindow()
    {
        InitializeComponent();

        VersionText.Text = $"v{UpdateService.CurrentVersion}";
        ResolutionCombo.ItemsSource = Resolutions.Select(r => r.Label).ToList();

        LoadInitialState();

        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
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
        if (valid)
        {
            PlayButton.Content = "▶  JOGAR";
            PlayButton.FontSize = 21;
            PickClientDirBtn.IsVisible = false;
            if (!preserveStatusText)
            {
                ActionStatusText.Text = "Pronto para jogar";
                ActionStatusText.Foreground = SolidColorBrush.Parse("#CEC4AF");
            }
        }
        else
        {
            PlayButton.Content = "⬇ INSTALAR";
            PlayButton.FontSize = 17;
            PickClientDirBtn.Content = "Já tenho o jogo (selecionar pasta)";
            PickClientDirBtn.IsVisible = true;
            if (!preserveStatusText)
            {
                ActionStatusText.Text = "Cliente não encontrado. Preparando instalação automática...";
                ActionStatusText.Foreground = SolidColorBrush.Parse("#D8B160");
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
                StatusDot.Fill = SolidColorBrush.Parse("#D4A64A");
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
                StatusDot.Fill = SolidColorBrush.Parse("#38D97B");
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
                StatusDot.Fill = SolidColorBrush.Parse("#E5A93B");
                StatusText.Text = $"PARCIAL  •  {roomName}  •  {result.Detail}";
                PlayersDivider.IsVisible = false;
                PlayersCountText.IsVisible = false;
            }
            else
            {
                StatusDot.Fill = SolidColorBrush.Parse("#E05858");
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
            UpdateDot.Fill = SolidColorBrush.Parse("#6C7789");
            UpdateStatusText.Text = "GitHub: repositório não configurado";
            return;
        }

        try
        {
            var manifest = await UpdateService.FetchManifestAsync(manifestUrl);
            _latestManifest = manifest;

            if (manifest == null)
            {
                UpdateDot.Fill = SolidColorBrush.Parse("#8C7A58");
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

            if (UpdateService.IsNewerVersion(manifest.Version))
            {
                _availableUpdate = manifest;
                UpdateDot.Fill = SolidColorBrush.Parse("#F0C76E");
                UpdateStatusText.Text = $"Nova versão disponível: v{manifest.Version}";
                ApplyUpdateBtn.Content = $"Atualizar para v{manifest.Version}";
                ApplyUpdateBtn.IsVisible = true;
            }
            else
            {
                _availableUpdate = null;
                ApplyUpdateBtn.IsVisible = false;
                UpdateDot.Fill = SolidColorBrush.Parse("#38D97B");
                UpdateStatusText.Text = $"Atualizado via GitHub ({_settings.GitHubOwner})";
            }
        }
        catch
        {
            UpdateDot.Fill = SolidColorBrush.Parse("#8C7A58");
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

    private async Task InstallClientAsync()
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
        PlayButton.Content = "INSTALANDO";
        PlayButton.FontSize = 16;
        VerifyButton.IsEnabled = false;
        ActionProgressBar.IsVisible = true;
        ActionProgressBar.Value = 0;
        ActionStatusText.Text = "Preparando instalação automática do cliente...";
        ActionStatusText.Foreground = SolidColorBrush.Parse("#F0C76E");

        PickClientDirBtn.Content = "Cancelar instalação";
        PickClientDirBtn.IsVisible = true;
        PickClientDirBtn.IsEnabled = true;

        try
        {
            var targetDir = MuConfigService.GetDefaultClientInstallDirectory();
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

                ActionProgressBar.Value = 100;
                ActionStatusText.Text = result.Summary;
                ActionStatusText.Foreground = SolidColorBrush.Parse("#66D38C");
            }
            else
            {
                ActionStatusText.Text = result.Summary;
                ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
            }
        }
        catch (OperationCanceledException)
        {
            ActionStatusText.Text = "Instalação cancelada. Clique em INSTALAR para retomar.";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#E5A93B");
        }
        catch (Exception ex)
        {
            ActionStatusText.Text = $"Falha na instalação: {ex.Message}";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
        }
        finally
        {
            _installCts?.Dispose();
            _installCts = null;
            _isBusy = false;
            PlayButton.IsEnabled = true;
            VerifyButton.IsEnabled = true;
            PickClientDirBtn.IsEnabled = true;
            UpdateClientAvailabilityUi(preserveStatusText: true);
        }
    }

    private async void OnPickClientDirClick(object? sender, RoutedEventArgs e)
    {
        if (_installCts != null)
        {
            PickClientDirBtn.IsEnabled = false;
            ActionStatusText.Text = "Cancelando instalação...";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#E5A93B");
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
            _settings.ClientDirectory = picked;
            MuConfigService.SaveLauncherSettings(_settings);
            UpdateClientAvailabilityUi();

            if (MuConfigService.IsValidClientDirectory(_clientDir))
            {
                _muConfig = MuConfigService.LoadMuConfig(_clientDir, _settings.ProfileName);
                SyncUiFromMuConfig();
                PersistAllSettings();
                ActionStatusText.Text = "Pasta do jogo configurada • Pronto para jogar";
                ActionStatusText.Foreground = SolidColorBrush.Parse("#66D38C");
            }
            else
            {
                ActionStatusText.Text = "Pasta inválida (faltam Main.exe/Main ou Data). Clique em INSTALAR.";
                ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
            }
        }
    }

    private async void OnVerifyFilesClick(object? sender, RoutedEventArgs e)
    {
        if (_isBusy || _isGameRunning)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_clientDir) || !MuConfigService.IsValidClientDirectory(_clientDir))
        {
            await InstallClientAsync();
            return;
        }

        _isBusy = true;
        VerifyButton.IsEnabled = false;
        PlayButton.IsEnabled = false;
        ActionProgressBar.IsVisible = true;
        ActionProgressBar.Value = 0;
        ActionStatusText.Text = "Verificando arquivos do jogo...";
        ActionStatusText.Foreground = SolidColorBrush.Parse("#D8B160");

        try
        {
            await CheckUpdatesAsync();

            var progress = new Progress<VerificationProgress>(p =>
            {
                ActionProgressBar.Value = p.Percent;
                ActionStatusText.Text = p.Message;
            });

            var result = await Task.Run(() =>
                FileVerificationService.VerifyClientAsync(_clientDir, _settings.ProfileName, _latestManifest, progress));

            ActionProgressBar.Value = 100;
            ActionStatusText.Text = result.Summary;
            ActionStatusText.Foreground = SolidColorBrush.Parse(result.Success ? "#66D38C" : "#E38474");

            await ProbeServerAsync();
        }
        catch (Exception ex)
        {
            ActionStatusText.Text = $"Erro na verificação: {ex.Message}";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
        }
        finally
        {
            _isBusy = false;
            VerifyButton.IsEnabled = true;
            PlayButton.IsEnabled = true;
        }
    }

    private async void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if (_isBusy || _isGameRunning)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_clientDir) || !MuConfigService.IsValidClientDirectory(_clientDir))
        {
            await InstallClientAsync();
            return;
        }

        var exeName = MuConfigService.GetClientExecutableName();
        var exePath = Path.Combine(_clientDir, exeName);
        if (!File.Exists(exePath))
        {
            ActionStatusText.Text = $"Executável não encontrado: {exeName}";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
            return;
        }

        PlayButton.IsEnabled = false;
        VerifyButton.IsEnabled = false;
        ActionProgressBar.IsVisible = false;

        try
        {
            ActionStatusText.Text = "Conectando ao Mu Linux...";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#D8B160");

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
                ActionStatusText.Text = "Falha ao iniciar o jogo.";
                ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
                PlayButton.IsEnabled = true;
                VerifyButton.IsEnabled = true;
                return;
            }

            _isGameRunning = true;
            SetSettingsEnabled(false);
            ActionStatusText.Text = "Mu Linux em execução";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#66D38C");

            _ = MonitorGameExitAsync(_gameProcess);
        }
        catch (Exception ex)
        {
            ActionStatusText.Text = $"Erro ao abrir: {ex.Message}";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
            PlayButton.IsEnabled = true;
            VerifyButton.IsEnabled = true;
            SetSettingsEnabled(true);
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
            ActionStatusText.Text = "Jogo encerrado • Pronto para jogar";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#BEB49F");

            _muConfig = MuConfigService.LoadMuConfig(_clientDir, _settings.ProfileName);
            SyncUiFromMuConfig();
        });
    }

    private async void OnApplyUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (_availableUpdate == null || _isBusy || _isGameRunning)
        {
            return;
        }

        _isBusy = true;
        ApplyUpdateBtn.IsEnabled = false;
        PlayButton.IsEnabled = false;
        VerifyButton.IsEnabled = false;
        ActionProgressBar.IsVisible = true;
        ActionProgressBar.Value = 0;
        ActionStatusText.Text = $"Baixando v{_availableUpdate.Version}...";
        ActionStatusText.Foreground = SolidColorBrush.Parse("#F0C76E");

        try
        {
            var progress = new Progress<int>(p => ActionProgressBar.Value = p);
            var (ok, message) = await UpdateService.DownloadAndApplySelfUpdateAsync(_availableUpdate, progress);
            ActionStatusText.Text = message;
            if (ok)
            {
                await Task.Delay(700);
                Close();
            }
            else
            {
                ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
                ApplyUpdateBtn.IsEnabled = true;
                PlayButton.IsEnabled = true;
                VerifyButton.IsEnabled = true;
                _isBusy = false;
            }
        }
        catch (Exception ex)
        {
            ActionStatusText.Text = $"Falha no update: {ex.Message}";
            ActionStatusText.Foreground = SolidColorBrush.Parse("#E38474");
            ApplyUpdateBtn.IsEnabled = true;
            PlayButton.IsEnabled = true;
            VerifyButton.IsEnabled = true;
            _isBusy = false;
        }
    }
}

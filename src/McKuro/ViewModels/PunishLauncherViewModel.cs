using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Services;

namespace McKuro.ViewModels;

/// <summary>战双版本检测、只读更新预检、另存新版与独立全新安装。</summary>
public sealed partial class PunishLauncherViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;
    private readonly PunishVersionProbe _probe;
    private readonly GameServerType[] _channels;
    private GameSettings Profile => _settings.Current.ForGame(KuroGame.Punish);
    private CancellationTokenSource? _pending;
    private int _selectionGeneration;
    private bool _active;

    internal PunishLauncherViewModel(ISettingsService settings, PunishVersionProbe probe, PunishFullInstaller? installer = null)
    {
        AppServices.PunishMonitor.SessionEnded += OnPunishMonitorSessionEnded;
        _settings = settings;
        _probe = probe;
        _installer = installer;
        _channels = probe.Profile.Channels.Keys.Order().ToArray();
        ChannelNames = _channels.Select(channel => LanguageService.Get($"Server.{channel}")).ToArray();
        WeakReferenceMessenger.Default.Register<PunishLauncherViewModel, GameDirectoryLinkedMessage>(this, static (r, m) =>
        {
            if (m.Game != KuroGame.Punish || r.IsInstalling) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (r.IsInstalling) return;
                if (Array.IndexOf(r._channels, m.Server) >= 0 && r.Profile.ServerType != m.Server)
                {
                    r.Profile.ServerType = m.Server;
                    r._settings.Save();
                    r.OnPropertyChanged(nameof(r.ChannelIndex));
                }
                r.SetDirectory(m.Value);
            });
        });
    }

    private System.Diagnostics.Process? _launchedGame;

    internal void ForceExit()
    {
        if (_launchedGame is null) return;
        try
        {
            _launchedGame.Kill(entireProcessTree: true);
            Status = LanguageService.Get("Launcher.GameForceExited");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            Status = LanguageService.Get("Launcher.GameForceExitFailed");
        }
    }

    private void OnPunishMonitorSessionEnded(GameSessionEndReason reason)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _launchedGame?.Dispose();
            _launchedGame = null;
            IsPunishLaunching = false;
            if (Status == LanguageService.Get("Launcher.Punish.Launching")) _ = CheckVersionAsync(interactive: false);
        });
    }

    public IReadOnlyList<string> ChannelNames { get; }
    public string GameRootDir => Profile.GameRootDir;
    internal GameServerType CurrentServerType => Profile.ServerType;

    public int ChannelIndex
    {
        get => Array.IndexOf(_channels, Profile.ServerType);
        set
        {
            if (!_active || IsInstalling || value < 0 || value >= _channels.Length || value == ChannelIndex) return;
            ResetPreview();
            ++_selectionGeneration;
            Profile.ServerType = _channels[value];
            _settings.Save();
            OnPropertyChanged();
            NotifyDirectoryChanged();
            _ = CheckVersionAsync(interactive: false);
        }
    }

    [ObservableProperty] private string _serverVersion = "—";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LocalVersion))] private string? _installedVersion;
    public string LocalVersion => InstalledVersion ?? "—";
    private IDisposable? _statusTimer;
    private string _status = "";
    [ObservableProperty] private bool _showStatusBar;

    public string Status
    {
        get => _status;
        set
        {
            SetProperty(ref _status, value);
            _statusTimer?.Dispose();
            _statusTimer = null;
            ShowStatusBar = value.Length > 0 && value != LanguageService.Get("Launcher.Punish.NoDirectory");
            if (_active && ShowStatusBar && value != LanguageService.Get("Launcher.Checking"))
            {
                _statusTimer = Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                {
                    ShowStatusBar = false;
                    _statusTimer = null;
                }, LauncherViewModel.TransientStatusLifetime);
            }
        }
    }

    [ObservableProperty] private bool _isChecking;

    public bool HasDirectory => !string.IsNullOrWhiteSpace(GameRootDir);
    private bool HasExecutable => HasDirectory && File.Exists(Path.Combine(GameRootDir, _probe.Profile.ExeName));
    public bool CanLaunchPunish => _installer is not null && !IsInstalling && !IsChecking && !IsPunishLaunching
        && ChannelIndex >= 0 && HasExecutable;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanLaunchPunish))] private bool _isPunishLaunching;

    [RelayCommand]
    private void LaunchPunish()
    {
        if (_installer is null || IsInstalling || IsChecking || IsPunishLaunching) return;
        var root = GameRootDir;
        var exe = string.IsNullOrWhiteSpace(root) ? null : Path.Combine(root, "PGR.exe");
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            Status = LanguageService.Get("Launcher.Punish.LaunchMissing");
            return;
        }
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = root!,
                UseShellExecute = true,
            };
            var args = Profile.StartGameArguments?.Trim();
            if (!string.IsNullOrEmpty(args))
                psi.Arguments = args;
            _launchedGame = System.Diagnostics.Process.Start(psi);
            if (_launchedGame is null)
            {
                Status = LanguageService.Get("Launcher.Punish.LaunchMissing");
                return;
            }
            Status = LanguageService.Get("Launcher.Punish.Launching");
            AppServices.PunishMonitor.BeginLaunch(["PGR"]);
            IsPunishLaunching = true;
            AppServices.PunishPlayTime.Start();
        }
        catch (Exception ex)
        {
            Status = LanguageService.Format("Launcher.Punish.LaunchFailed", ex.Message);
        }
    }


    private PunishRecordSource _recordSource;
    // 另存完成后关联的仍是原目录，提示要保留到本次副本结果被清除。
    public bool ShowLocateNotice => (ShowInstall && InstallSummary.Length > 0) || _copyState != CopyState.None;

    private void NotifyDirectoryChanged()
    {
        OnPropertyChanged(nameof(GameRootDir));
        OnPropertyChanged(nameof(HasDirectory));
        OnPropertyChanged(nameof(CanLaunchPunish));
        OnPropertyChanged(nameof(ShowInstall));
        OnPropertyChanged(nameof(ShowLocateNotice));
    }

    [ObservableProperty] private LauncherVersionCard? _versionCard;

    private void SetLocalVersion(string? version, PunishRecordSource source = PunishRecordSource.None)
    {
        InstalledVersion = version;
        _recordSource = source;
        VersionCard = null;
    }

    public override void SetPageActive(bool active)
    {
        if (active == _active) return;
        _active = active;
        if (active && ShowStatusBar) Status = _status;
        if (!active)
        {
            _statusTimer?.Dispose();
            _statusTimer = null;
            ShowStatusBar = false;
            ++_selectionGeneration;
            // 已确认的任务跨页面继续；不能清掉副本所属的渠道和目录，否则返回时无法取消。
            if (!IsInstalling)
            {
                CancelCheck();
                ResetPreview();
            }
        }
        OnPropertyChanged(nameof(ShowUpdatePreview));
    }

    public override void OnNavigatedTo()
    {
        var returning = !_active;
        SetPageActive(true);
        OnPropertyChanged(nameof(ChannelIndex));
        NotifyDirectoryChanged();
        if (IsInstalling)
        {
            OnPropertyChanged(nameof(IsInstalling));
            NotifyInstallState();
            return;
        }
        // 离页期间完成、失败或取消，先展示本轮结果，不能被自动检查冲掉。
        if (returning && _copyState != CopyState.None && MatchesUpdateTarget) return;
        _ = CheckVersionAsync(interactive: false);
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (!_active || IsInstalling || ChannelIndex < 0 || Avalonia.Application.Current?.ApplicationLifetime is not
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner }) return;

        var generation = _selectionGeneration;
        var server = Profile.ServerType;
        bool StillSelected() => _active && generation == _selectionGeneration && server == Profile.ServerType;
        try
        {
            var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = LanguageService.Get("Launcher.Punish.PickFolder"), AllowMultiple = false,
            });
            if (StillSelected() && folders.Count > 0 && folders[0].TryGetLocalPath() is { } root)
            {
                SetDirectory(root);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            if (StillSelected()) Status = LanguageService.Get("Launcher.Punish.FolderError");
        }
    }

    [RelayCommand]
    private void ClearDirectory() => SetDirectory("");

    private bool AutoLocateEnabled
    {
        get
        {
            if (_probe.AutoLocateOverride is not null) return true;
            if (App.HeadlessTestMode) return false;
            try { return ReferenceEquals(_settings, McKuro.Services.AppServices.Settings); } catch { return false; }
        }
    }

    internal void SetDirectory(string root)
    {
        if (!_active || IsInstalling || ChannelIndex < 0) return;
        ResetPreview();
        ++_selectionGeneration;
        Profile.GameRootDir = root;
        _settings.Save();
        NotifyDirectoryChanged();
        _ = CheckVersionAsync(interactive: false);
    }

    private void CancelCheck()
    {
        ClearUpdatePreview();
        var previous = _pending;
        _pending = null;
        previous?.Cancel();
        IsChecking = false;
    }

    [RelayCommand]
    private Task CheckAsync() => CheckVersionAsync(interactive: true);

    private async Task CheckVersionAsync(bool interactive)
    {
        if (!_active || IsInstalling) return;
        ResetPreview();
        CancelCheck();
        ServerVersion = "—";
        SetLocalVersion(null);
        if (ChannelIndex < 0)
        {
            Status = LanguageService.Get("Launcher.Punish.PickChannel");
            return;
        }
        using var request = new CancellationTokenSource();
        _pending = request;
        IsChecking = true;
        Status = interactive ? LanguageService.Get("Launcher.Checking") : "";
        // 未手动关联目录时，按官方启动器唯一已核实安装记录自动关联一次（只写有完整官方记录的目录）。
        if (string.IsNullOrWhiteSpace(GameRootDir) && AutoLocateEnabled)
        {
            var autoServer = Profile.ServerType;
            var generationAtStart = _selectionGeneration;
            try
            {
                var launcherDir = _settings.Current.OfficialLauncherDir;
                var waves = _settings.Current.GameRootDir;
                var auto = await Task.Run(() => _probe.AutoLocateAsync(autoServer, waves, launcherDir, request.Token), request.Token);
                if (!request.IsCancellationRequested && generationAtStart == _selectionGeneration
                    && autoServer == Profile.ServerType && launcherDir == _settings.Current.OfficialLauncherDir
                    && string.IsNullOrWhiteSpace(GameRootDir) && auto is not null
                    && OfficialLauncherLocator.IsMatchingGameDirectory(auto.GameDirectory, _probe.Profile, _probe.Profile.FindChannel(autoServer)!))
                {
                    Profile.GameRootDir = auto.GameDirectory;
                    _settings.Save();
                    NotifyDirectoryChanged();
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (Exception) { /* 自动发现失败回落手动浏览，不影响版本检查 */ }
        }
        if (request.IsCancellationRequested) return;
        var server = Profile.ServerType;
        var root = GameRootDir;
        try
        {
            var result = await _probe.CheckAsync(server, root, request.Token);
            // 同一渠道也可能 A → B → A；取消只减少请求，结果归属以本轮对象为准。
            if (_pending != request || server != Profile.ServerType || root != GameRootDir) return;
            ServerVersion = result.ServerVersion ?? "—";
            SetLocalVersion(result.InstalledVersion, result.RecordSource);
            if (result.Status == PunishVersionStatus.UpdateAvailable || result.PredownloadVersion is not null)
            {
                var target = result.PredownloadVersion ?? ServerVersion;
                var label = result.PredownloadVersion is null ? "Launcher.NewVersion" : "Launcher.CanPredownload";
                VersionCard = new(LanguageService.Get("Launcher.Punish.Name"), LanguageService.Format(label, target), target, InstalledVersion);
            }
            Status = result.Status switch
            {
                PunishVersionStatus.NoDirectory => LanguageService.Get("Launcher.Punish.NoDirectory"),
                PunishVersionStatus.NotInstalled when ShowInstall => LanguageService.Get("Launcher.InstallHint"),
                PunishVersionStatus.NotInstalled => LanguageService.Format("Launcher.DirInvalid", _probe.Profile.ExeName),
                PunishVersionStatus.Unknown => LanguageService.Get("Launcher.Punish.Unknown"),
                PunishVersionStatus.MissingPackRecord => LanguageService.Get("Launcher.Punish.MissingPackRecord"),
                PunishVersionStatus.OfficialInstallPending => LanguageService.Get("Launcher.Punish.OfficialInstallPending"),
                PunishVersionStatus.Current when !interactive => "",
                PunishVersionStatus.Current when VersionCard is not null => VersionCard.State,
                PunishVersionStatus.Current => LanguageService.Get("Launcher.Latest"),
                PunishVersionStatus.UpdateAvailable => LanguageService.Format("Launcher.NewVersion", result.ServerVersion),
                PunishVersionStatus.Newer => LanguageService.Get("Launcher.Punish.Newer"),
                _ => LanguageService.Get("Launcher.Punish.Failed"),
            };
            if (result.Status == PunishVersionStatus.UpdateAvailable)
            {
                _updateTarget = (server, root);
                OnPropertyChanged(nameof(ShowUpdatePreview));
            OnPropertyChanged(nameof(CanLaunchPunish));
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            // 自动检查也从导航/属性变更触发，不允许异常逸出到 UI 线程或留下「检查中」。
            if (_pending == request) Status = LanguageService.Get("Launcher.Punish.Failed");
        }
        finally
        {
            if (_pending == request)
            {
                _pending = null;
                IsChecking = false;
                NotifyDirectoryChanged();
            }
        }
    }
}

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
    private PunishGameSettings Profile => (PunishGameSettings)_settings.Current.ForGame(KuroGame.Punish);
    private CancellationTokenSource? _pending;
    private int _selectionGeneration;
    private bool _active;

    internal PunishLauncherViewModel(ISettingsService settings, PunishVersionProbe probe, PunishFullInstaller? installer = null)
    {
        AppServices.PunishMonitor.StateChanged += OnPunishStateChanged;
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
                if (r.IsInstalling || !m.Matches(r._settings.Current)) return;
                // 设置页已保存。这里只刷新当前选择，不把排队的旧消息写回配置。
                ++r._selectionGeneration;
                r.OnPropertyChanged(nameof(r.ChannelIndex));
                r.NotifyDirectoryChanged();
                if (r._active) _ = r.CheckVersionAsync(interactive: false);
            });
        });
    }

    private System.Diagnostics.Process? _launchedGame;
    internal event Action<GameSessionEndReason>? SessionEnded;
    internal Func<System.Diagnostics.ProcessStartInfo, System.Diagnostics.Process?> StartProcess { get; init; }
        = System.Diagnostics.Process.Start;
    internal Action<string> CheckPatchAccess { get; init; } = PunishPatchAccess.EnsureWritable;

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

    private void OnPunishStateChanged(GameSessionState state)
    {
        IsPunishLaunching = state != GameSessionState.Idle;
        OnPropertyChanged(nameof(LaunchButtonText));
    }

    public string LaunchButtonText => LanguageService.Get(AppServices.PunishMonitor.State switch
    {
        GameSessionState.Launching => "Launcher.StateLaunching",
        GameSessionState.InGame => "Launcher.StateInGame",
        _ => "Launcher.Launch",
    });

    private void OnPunishMonitorSessionEnded(GameSessionEndReason reason)
    {
        if (_launchedGame is null) return;
        _launchedGame.Dispose();
        _launchedGame = null;
        if (reason is GameSessionEndReason.Failed or GameSessionEndReason.RestartFailed)
            Status = LanguageService.Get("Launcher.LaunchProcessDied");
        else if (Status.Length == 0)
            _ = CheckVersionAsync(interactive: false);
        SessionEnded?.Invoke(reason);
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
            if (_active && ShowStatusBar && value != LanguageService.Get("Launcher.Checking")
                && value != LanguageService.Get("Launcher.Punish.PatchDenied"))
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
    public bool CanLaunchPunish => _installer is not null && (!IsInstalling || _preloading) && !IsChecking && !IsPunishLaunching
        && ChannelIndex >= 0 && HasExecutable;
    public bool CanSelectVersion => CanCheck && !IsPunishLaunching && ChannelIndex >= 0 && HasExecutable && !_pendingOfficialInstall;
    private bool _pendingOfficialInstall;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanLaunchPunish), nameof(CanSelectVersion), nameof(CanRepair))] private bool _isPunishLaunching;

    [RelayCommand]
    private async Task LaunchPunishAsync()
    {
        if (!CanLaunchPunish) return;
        var root = GameRootDir;
        var generation = _selectionGeneration;
        var exe = Path.Combine(root, _probe.Profile.ExeName);
        if (!File.Exists(exe))
        {
            Status = LanguageService.Get("Launcher.Punish.LaunchMissing");
            return;
        }
        try
        {
            if (GameRunning())
            {
                Status = LanguageService.Get("Launcher.Punish.AlreadyRunning");
                return;
            }
            try
            {
                await Task.Run(() => CheckPatchAccess(root));
            }
            catch (UnauthorizedAccessException)
            {
                if (StillSelected()) Status = LanguageService.Get("Launcher.Punish.PatchDenied");
                return;
            }
            if (!StillSelected()) return;
            if (GameRunning())
            {
                Status = LanguageService.Get("Launcher.Punish.AlreadyRunning");
                return;
            }
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = Path.GetFullPath(exe),
                WorkingDirectory = Path.GetFullPath(root),
                UseShellExecute = true,
            };
            var args = Profile.StartGameArguments?.Trim();
            if (!string.IsNullOrEmpty(args))
                psi.Arguments = args;
            _launchedGame = StartProcess(psi);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
            or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Status = LanguageService.Format("Launcher.Punish.LaunchFailed", ex.Message);
            return;
        }
        if (_launchedGame is null)
        {
            Status = LanguageService.Get("Launcher.Punish.LaunchMissing");
            return;
        }
        Status = "";
        AppServices.PunishMonitor.BeginLaunch(["PGR"]);
        AppServices.PunishPlayTime.Start();
        if (Profile.MinimizeOnLaunch) LauncherViewModel.MinimizeMainWindow(Profile.MinimizeLocationOnLaunch);

        bool StillSelected() => generation == _selectionGeneration && root == GameRootDir && CanLaunchPunish;
    }


    private PunishRecordSource _recordSource;
    // 另存完成后关联的仍是原目录，提示要保留到本次副本结果被清除。
    public bool ShowLocateNotice => (ShowInstall && InstallSummary.Length > 0) || _copyState != CopyState.None;

    private void NotifyDirectoryChanged()
    {
        OnPropertyChanged(nameof(GameRootDir));
        OnPropertyChanged(nameof(HasDirectory));
        OnPropertyChanged(nameof(CanSelectVersion));
        OnPropertyChanged(nameof(CanRepair));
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
        PreloadLabel = LanguageService.Get("Launcher.Predownload");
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

    internal Func<Func<Task<IReadOnlyList<string>>>, string?, Task<(string? Version, bool Verify)>> PickVersion { get; init; }
        = (reload, current) => Views.VersionSelectWindow.ShowAsync(
            (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow,
            reload, current, verifyLatestOnly: true);

    internal async Task SelectVersionAsync()
    {
        if (!_active || !CanSelectVersion) return;
        var generation = _selectionGeneration;
        var server = Profile.ServerType;
        var root = GameRootDir;
        using var request = new CancellationTokenSource();
        _pending = request;
        IsChecking = true;
        bool Current() => _pending == request && _active && generation == _selectionGeneration
            && server == Profile.ServerType && root == GameRootDir && HasExecutable;
        try
        {
            IReadOnlyList<string> versions = [];
            async Task<IReadOnlyList<string>> Reload()
                => versions = await _probe.GetKnownVersionsAsync(server, request.Token);
            var (version, verify) = await PickVersion(Reload, InstalledVersion);
            if (!Current() || version is null || IsPunishLaunching || ShowStop) return;
            if (!versions.Contains(version))
            {
                Status = LanguageService.Get("Launcher.Punish.Failed");
                return;
            }
            if (verify)
            {
                if (version != versions[0]) return;
                if (_confirmedCurrent && version == ServerVersion && _installer is not null)
                {
                    _pending = null;
                    IsChecking = false;
                    await PrepareMaintenanceAsync(version, false);
                    return;
                }
                Status = LanguageService.Get("Launcher.Checking");
                var progress = new Progress<DiffProgress>(p =>
                {
                    if (Current()) Status = LanguageService.Format("Launcher.Verifying", p.Checked, p.Total);
                });
                var missing = await _probe.VerifyCurrentAsync(server, root, version, progress, request.Token);
                if (!Current()) return;
                if (missing > 0)
                {
                    Status = LanguageService.Format("Launcher.Punish.VerifyMismatch", missing);
                    return;
                }
            }
            var choice = Profile.VersionChoice;
            Profile.VersionChoice = choice is null
                ? new(version, InstalledVersion, _recordSource)
                : choice with { Version = version };
            if (Profile.VersionChoice.DetectedVersion == version) Profile.VersionChoice = null;
            _settings.Save();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            if (Current()) Status = LanguageService.Format("Launcher.CheckFailedWith", ex.Message);
            return;
        }
        finally
        {
            if (_pending == request)
            {
                _pending = null;
                IsChecking = false;
            }
        }
        await CheckVersionAsync(interactive: true);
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
        _confirmedCurrent = ShowPreload = false;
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
            var result = await _probe.CheckAsync(server, root, request.Token, Profile.VersionChoice);
            // 同一渠道也可能 A → B → A；取消只减少请求，结果归属以本轮对象为准。
            if (_pending != request || server != Profile.ServerType || root != GameRootDir) return;
            _confirmedCurrent = result.Status == PunishVersionStatus.Current && result.RecordSource != PunishRecordSource.Manual;
            ShowPreload = _installer is not null && _confirmedCurrent && result.PredownloadVersion is not null;
            _pendingOfficialInstall = result.Status == PunishVersionStatus.OfficialInstallPending;
            if (Profile.VersionChoice is not null && result.Status != PunishVersionStatus.Failed
                && result.RecordSource != PunishRecordSource.Manual)
            {
                Profile.VersionChoice = null;
                _settings.Save();
            }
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
                PunishVersionStatus.Current or PunishVersionStatus.UpdateAvailable when !interactive => "",
                PunishVersionStatus.Current when VersionCard is not null => VersionCard.State,
                PunishVersionStatus.Current => LanguageService.Get("Launcher.Latest"),
                PunishVersionStatus.UpdateAvailable => LanguageService.Format("Launcher.NewVersion", result.ServerVersion),
                PunishVersionStatus.Newer => LanguageService.Get("Launcher.Punish.Newer"),
                _ => LanguageService.Get("Launcher.Punish.Failed"),
            };
            if (result.Status == PunishVersionStatus.UpdateAvailable && result.RecordSource != PunishRecordSource.Manual)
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

using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Services.Game;
using McKuro.Services;
using static McKuro.ViewModels.LauncherViewModel;

namespace McKuro.ViewModels;

public sealed partial class PunishLauncherViewModel
{
    private readonly PunishFullInstaller? _installer;
    private PunishInstallPlan? _plan;
    private CancellationTokenSource? _operation;
    internal Func<Task<string?>> PickInstallFolder { get; init; } = PickInstallFolderAsync;

    [ObservableProperty] private bool _isInstalling;
    [ObservableProperty] private bool _isPreparing;
    [ObservableProperty] private bool _canConfirm;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLocateNotice))] private string _installSummary = "";
    [ObservableProperty] private double _installPercent;
    public bool ShowInstall => _installer is not null && ChannelIndex >= 0 && !HasExecutable;
    public bool ShowStop => IsPreparing || IsInstalling;
    public bool CanCheck => !ShowStop && !IsChecking;

    partial void OnIsCheckingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanCheck));
        OnPropertyChanged(nameof(CanSelectVersion));
        OnPropertyChanged(nameof(CanRepair));
        OnPropertyChanged(nameof(CanLaunchPunish));
    }
    partial void OnIsPreparingChanged(bool value) => NotifyInstallState();
    partial void OnIsInstallingChanged(bool value) => NotifyInstallState();

    private void NotifyInstallState()
    {
        OnPropertyChanged(nameof(ShowStop));
        OnPropertyChanged(nameof(CanCheck));
        OnPropertyChanged(nameof(CanSelectVersion));
        OnPropertyChanged(nameof(CanRepair));
        OnPropertyChanged(nameof(CanConfirmCopy));
        OnPropertyChanged(nameof(CanLaunchPunish));
    }

    private static async Task<string?> PickInstallFolderAsync()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner }) return null;
        var selected = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = LanguageService.Get("Launcher.Punish.PickInstall"), AllowMultiple = false,
        });
        return selected.Count == 0 ? null : selected[0].TryGetLocalPath();
    }

    private void ResetPreview()
    {
        if (IsInstalling) return;
        _operation?.Cancel();
        _operation = null;
        _plan = null;
        _maintenance = null;
        ShowMaintenance = CanConfirmMaintenance = false;
        SetCopyState(CopyState.None);
        IsPreparing = CanConfirm = false;
        InstallSummary = "";
        InstallPercent = 0;
        OnPropertyChanged(nameof(ShowInstall));
    }

    [RelayCommand]
    private void StopInstall() => _operation?.Cancel();

    private Progress<DownloadProgress> ProgressFor(CancellationTokenSource request) => new(value =>
    {
        if (_operation != request || request.IsCancellationRequested) return;
        if (ShowMaintenance) CanPauseMaintenance = value.CanPause && value.Phase == DownloadPhase.Download;
        InstallPercent = value.DisplayPercent;
        InstallSummary = value.Phase switch
        {
            DownloadPhase.Stage => value.StageText!,
            DownloadPhase.Verify => LanguageService.Format("Launcher.Verifying", value.FileIndex, value.FileTotal),
            _ => LanguageService.Format("Launcher.Punish.Downloading", FormatSize(value.BytesDownloaded),
                FormatSize(value.BytesTotal), FormatSize((long)value.SpeedBps)),
        };
    });

    [RelayCommand]
    private async Task PrepareInstallAsync()
    {
        if (!_active || !ShowInstall || !CanCheck || _installer is null) return;
        ResetPreview();
        using var request = new CancellationTokenSource();
        _operation = request;
        IsPreparing = true;
        var server = Profile.ServerType;
        var configured = GameRootDir;
        bool Current() => _active && _operation == request && server == Profile.ServerType && configured == GameRootDir && ShowInstall;
        try
        {
            var parent = Directory.Exists(configured) ? configured : await PickInstallFolder();
            if (parent is null || !Current() || request.IsCancellationRequested) return;
            InstallSummary = LanguageService.Get("Launcher.Punish.Preparing");
            var plan = await _installer.PrepareAsync(server, parent, request.Token, ProgressFor(request));
            request.Token.ThrowIfCancellationRequested();
            if (!Current()) return;
            ServerVersion = plan.Version;
            _plan = plan;
            var summary = plan.TotalArchives == 0
                ? LanguageService.Format("Launcher.Punish.Plan", ChannelNames[ChannelIndex], plan.Version,
                    plan.FileCount, FormatSize(plan.TotalBytes), FormatSize(plan.DownloadBytes), FormatSize(plan.RequiredBytes),
                    FormatSize(plan.AvailableBytes), plan.FinalRoot)
                : LanguageService.Format("Launcher.Punish.ArchivePlan", ChannelNames[ChannelIndex], plan.Version,
                    plan.FileCount, FormatSize(plan.TotalBytes), plan.TotalArchives, plan.RequiredArchives, plan.LooseFiles,
                    FormatSize(plan.DownloadBytes), FormatSize(plan.RequiredBytes), FormatSize(plan.AvailableBytes), plan.FinalRoot);
            if (plan.FallbackPackages > 0)
                summary += "\n" + LanguageService.Format("Launcher.Punish.ArchiveFallback", plan.FallbackPackages);
            if (!plan.HasSpace) summary += "\n" + LanguageService.Get("Launcher.Punish.LowSpace");
            InstallSummary = summary;
            CanConfirm = plan.HasSpace;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (Current()) InstallSummary = "";
        }
        catch (InvalidDataException ex)
        {
            if (Current()) InstallSummary = LanguageService.Format("Launcher.Punish.Rejected", ex.Message);
        }
        catch (Exception)
        {
            if (Current()) InstallSummary = LanguageService.Get("Launcher.Punish.PrepareFailed");
        }
        finally
        {
            if (_operation == request)
            {
                _operation = null;
                IsPreparing = false;
            }
        }
    }

    [RelayCommand]
    private async Task ConfirmInstallAsync()
    {
        if (!_active || !CanCheck || !CanConfirm || !ShowInstall || _installer is null || _plan is not { } plan
            || Profile.ServerType != plan.Server) return;
        ResetPreview();
        using var request = new CancellationTokenSource();
        _operation = request;
        IsInstalling = true;
        InstallSummary = LanguageService.Get("Launcher.Punish.Preparing");
        try
        {
            await _installer.InstallAsync(plan, ProgressFor(request), request.Token);
            // 切到其他页面不会改变已确认任务的归属；不得给后来切换的渠道或目录写设置。
            if (Profile.ServerType == plan.Server && ShowInstall)
            {
                ++_selectionGeneration;
                Profile.GameRootDir = plan.FinalRoot;
                NotifyDirectoryChanged();
                ServerVersion = plan.Version;
                SetLocalVersion(plan.Version, PunishRecordSource.McKuroReceipt);
                Status = LanguageService.Get("Launcher.Punish.Complete");
                InstallSummary = "";
                try { _settings.Save(); }
                catch (Exception) { Status = LanguageService.Get("Launcher.Punish.SaveFailed"); }
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            InstallSummary = LanguageService.Get("Launcher.Punish.Stopped");
        }
        catch (InvalidDataException ex)
        {
            InstallSummary = plan.TotalArchives > 0
                ? LanguageService.Format("Launcher.Punish.ArchiveRejected", ex.Message)
                : LanguageService.Format("Launcher.Punish.Rejected", ex.Message);
        }
        catch (Exception)
        {
            InstallSummary = LanguageService.Get("Launcher.Punish.InstallFailed");
        }
        finally
        {
            _operation = null;
            IsInstalling = false;
        }
    }
}

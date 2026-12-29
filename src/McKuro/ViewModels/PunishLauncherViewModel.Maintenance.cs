using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Services.Game;
using McKuro.Services;
using static McKuro.ViewModels.LauncherViewModel;

namespace McKuro.ViewModels;

public sealed partial class PunishLauncherViewModel
{
    internal Func<bool> GameRunning { get; init; } = () =>
    {
        if (AppServices.PunishMonitor.State != GameSessionState.Idle) return true;
        var games = System.Diagnostics.Process.GetProcessesByName("PGR");
        foreach (var game in games) game.Dispose();
        return games.Length > 0;
    };

    private PunishMaintenancePlan? _maintenance;
    private bool _preloading;
    internal bool IsWritingGameFiles => IsInstalling && !_preloading;
    private bool _confirmedCurrent;
    [ObservableProperty] private bool _showPreload;
    [ObservableProperty] private string _preloadLabel = LanguageService.Get("Launcher.Predownload");
    [ObservableProperty] private bool _showMaintenance;
    [ObservableProperty] private bool _canConfirmMaintenance;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PauseLabel))] private bool _maintenancePaused;
    [ObservableProperty] private bool _canPauseMaintenance;
    [ObservableProperty] private string _maintenanceTitle = "";
    public string PauseLabel => LanguageService.Get(MaintenancePaused ? "Launcher.Resume" : "Launcher.Pause");
    public bool CanRepair => _installer is not null && _confirmedCurrent && CanSelectVersion;

    private void MarkPreloaded()
    {
        PreloadLabel = LanguageService.Get("Launcher.Punish.RecheckPreload");
        if (VersionCard is { } card)
            VersionCard = card with { State = LanguageService.Get("Launcher.PredownloadDone") };
    }

    [RelayCommand]
    private Task PreparePreloadAsync() => ShowPreload && VersionCard is { } card
        ? PrepareMaintenanceAsync(card.Target, true) : Task.CompletedTask;

    internal async Task PrepareMaintenanceAsync(string version, bool preload)
    {
        if (!_active || _installer is null || !CanCheck || !_confirmedCurrent || (!preload && !CanRepair)) return;
        ResetPreview();
        if (preload) PreloadLabel = LanguageService.Get("Launcher.Predownload");
        using var request = new CancellationTokenSource();
        _operation = request;
        IsPreparing = true;
        ShowMaintenance = true;
        MaintenanceTitle = LanguageService.Get(preload ? "Launcher.Predownload" : "Launcher.Menu.Repair") + "  " + version;
        InstallSummary = LanguageService.Get("Launcher.Checking");
        try
        {
            var plan = await _installer.PrepareMaintenanceAsync(Profile.ServerType, GameRootDir, version, preload,
                ProgressFor(request), request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (_operation != request || plan.Root != GameRootDir || plan.Server != Profile.ServerType) return;
            if (plan.FileCount == 0 || (preload && plan.RequiredBytes == 0))
            {
                if (preload) MarkPreloaded();
                ShowMaintenance = false;
                Status = plan.SkippedCount > 0
                    ? LanguageService.Format("Launcher.Punish.Skipped", plan.SkippedCount)
                    : LanguageService.Get(preload ? "Launcher.PredownloadDone" : "Launcher.Punish.FilesIntact");
                return;
            }
            _maintenance = plan;
            InstallSummary = LanguageService.Format("Launcher.Punish.MaintenancePlan", plan.FileCount,
                FormatSize(plan.DownloadBytes), FormatSize(plan.RequiredBytes), FormatSize(plan.AvailableBytes));
            if (plan.DeletionPaths.Any())
                InstallSummary += "\n" + LanguageService.Format("Launcher.Punish.DeleteSkipped", string.Join("、", plan.DeletionPaths));
            if (!plan.HasSpace) InstallSummary += "\n" + LanguageService.Get("Launcher.Punish.LowSpace");
            CanConfirmMaintenance = plan.HasSpace;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (_operation == request) ShowMaintenance = false;
        }
        catch (Exception ex)
        {
            if (_operation == request) InstallSummary = LanguageService.Format("Launcher.CheckFailedWith", ex.Message);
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
    private void DismissMaintenance() => ResetPreview();

    [RelayCommand]
    private void PauseMaintenance()
    {
        if (!CanPauseMaintenance || !IsInstalling || _installer is null) return;
        MaintenancePaused = !MaintenancePaused;
        _installer.SetMaintenancePaused(MaintenancePaused);
    }

    [RelayCommand]
    private async Task ConfirmMaintenanceAsync()
    {
        if (!_active || !CanCheck || !CanConfirmMaintenance || _installer is null || _maintenance is not { } plan
            || plan.Root != GameRootDir || plan.Server != Profile.ServerType) return;
        if (!plan.Preload && (!CanRepair || AppServices.PunishMonitor.State != GameSessionState.Idle))
        {
            Status = LanguageService.Get("Launcher.Punish.CloseGame");
            return;
        }
        using var request = new CancellationTokenSource();
        _operation = request;
        CanConfirmMaintenance = false;
        bool IsCurrentTarget() => plan.Root == GameRootDir && plan.Server == Profile.ServerType;
        _preloading = plan.Preload;
        IsInstalling = true;
        InstallPercent = 0;
        InstallSummary = LanguageService.Get(plan.Preload ? "Launcher.Predownloading" : "Launcher.Repairing");
        try
        {
            await _installer.RunMaintenanceAsync(plan, ProgressFor(request), GameRunning, request.Token);
            if (!IsCurrentTarget()) return;
            if (plan.Preload) MarkPreloaded();
            Status = LanguageService.Get(plan.Preload ? "Launcher.PredownloadDone" : "Launcher.RepairDone");
            ShowMaintenance = false;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            ShowMaintenance = false;
            if (IsCurrentTarget()) Status = LanguageService.Get("Launcher.Punish.CacheKept");
        }
        catch (Exception ex)
        {
            if (IsCurrentTarget())
                InstallSummary = LanguageService.Format(plan.Preload ? "Launcher.PredownloadFailedWith" : "Launcher.RepairFailedWith", ex.Message);
        }
        finally
        {
            _installer.SetMaintenancePaused(false);
            _operation = null;
            _maintenance = null;
            if (!IsCurrentTarget()) ShowMaintenance = false;
            CanPauseMaintenance = MaintenancePaused = _preloading = false;
            IsInstalling = false;
        }
    }
}

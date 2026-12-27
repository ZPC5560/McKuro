using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Services.Game;
using McKuro.Services;
using static McKuro.ViewModels.LauncherViewModel;

namespace McKuro.ViewModels;

public sealed partial class PunishLauncherViewModel
{
    // Offered 只允许选择位置。只有该位置预检通过后，才持有一次性的确认计划。
    private enum CopyState { None, Offered, Completed }
    private CopyState _copyState;
    private PunishCopyPlan? _copyPlan;

    public bool ShowCopy => _copyState == CopyState.Offered;
    public bool CanConfirmCopy => ShowCopy && !ShowStop && _copyPlan is { HasSpace: true };

    private void SetCopyState(CopyState state)
    {
        _copyPlan = null;
        _copyState = state;
        OnPropertyChanged(nameof(ShowCopy));
        OnPropertyChanged(nameof(CanConfirmCopy));
        OnPropertyChanged(nameof(ShowLocateNotice));
        OnPropertyChanged(nameof(ShowUpdatePreview));
    }

    [RelayCommand]
    private async Task PrepareCopyAsync()
    {
        if (!CanCheck || !ShowCopy || !ShowUpdatePreview || _updateTarget is not { } target || _installer is null) return;
        using var request = new CancellationTokenSource();
        _operation = request;
        _copyPlan = null; // 即使取消重新选址，也不能确认上次的位置。
        IsPreparing = true;
        InstallPercent = 0;
        InstallSummary = "";
        bool Current() => _operation == request && ShowUpdatePreview && ShowCopy;
        try
        {
            var parent = await PickInstallFolder();
            if (parent is null || !Current() || request.IsCancellationRequested) return;
            UpdatePreviewSummary = ""; // 原目录的分批峰值不能与副本所在盘的空间预算混用。
            InstallSummary = LanguageService.Get("Launcher.Punish.CopyPreparing");
            var plan = await _installer.PrepareCopyAsync(target.Server, target.Root, parent, request.Token, ProgressFor(request));
            request.Token.ThrowIfCancellationRequested();
            if (!Current()) return;
            if (plan.Server != target.Server || plan.SourceRoot != Path.TrimEndingDirectorySeparator(Path.GetFullPath(target.Root))
                || plan.InstalledVersion != LocalVersion || plan.Version != ServerVersion || plan.RecordSource != _recordSource)
            {
                InvalidateVersionCheck();
                return;
            }

            InstallSummary = LanguageService.Format("Launcher.Punish.CopyPlan", ChannelNames[ChannelIndex],
                plan.InstalledVersion, plan.Version, FormatSize(plan.DownloadBytes), FormatSize(plan.RequiredBytes),
                FormatSize(plan.AvailableBytes), plan.FinalRoot);
            if (plan.FallbackPackages > 0)
                InstallSummary += "\n" + LanguageService.Format("Launcher.Punish.CopyFallback", plan.FallbackPackages);
            if (!plan.HasSpace) InstallSummary += "\n" + LanguageService.Get("Launcher.Punish.LowSpace");
            else _copyPlan = plan;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (Current()) InstallSummary = LanguageService.Get("Launcher.Punish.PreviewCanceled");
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
    private async Task ConfirmCopyAsync()
    {
        if (!CanCheck || !ShowUpdatePreview || !CanConfirmCopy || _copyPlan is not { } plan || _installer is null
            || plan.Server != Profile.ServerType || plan.InstalledVersion != LocalVersion || plan.Version != ServerVersion
            || plan.RecordSource != _recordSource) return;
        using var request = new CancellationTokenSource();
        _operation = request;
        _copyPlan = null;
        IsInstalling = true;
        InstallPercent = 0;
        InstallSummary = LanguageService.Get("Launcher.Punish.CopyPreparing");
        try
        {
            await _installer.InstallCopyAsync(plan, ProgressFor(request), request.Token);
            // 已确认的副本不是当前关联的安装，不改设置、本地版本或官方记录。
            InstallSummary = "";
            Status = LanguageService.Format("Launcher.Punish.CopyComplete", plan.FinalRoot);
            SetCopyState(CopyState.Completed);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            InstallSummary = LanguageService.Get("Launcher.Punish.CopyStopped");
        }
        catch (InvalidDataException)
        {
            InstallSummary = LanguageService.Get("Launcher.Punish.CopyRejected");
        }
        catch (Exception)
        {
            InstallSummary = LanguageService.Get("Launcher.Punish.CopyFailed");
        }
        finally
        {
            _operation = null;
            IsInstalling = false;
            if (!MatchesUpdateTarget && _active) _ = CheckVersionAsync(interactive: false);
        }
    }
}

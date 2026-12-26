using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Core.Services.Game;
using McKuro.Services;
using static McKuro.ViewModels.LauncherViewModel;

namespace McKuro.ViewModels;

public sealed partial class PunishLauncherViewModel
{
    private (GameServerType Server, string Root)? _updateTarget;

    [ObservableProperty] private string _updatePreviewSummary = "";
    private bool MatchesUpdateTarget => _updateTarget is { } target
        && target.Server == Profile.ServerType && target.Root == GameRootDir;
    public bool ShowUpdatePreview => _active && (IsInstalling && ShowCopy
        || _copyState != CopyState.Completed && MatchesUpdateTarget);

    private void ClearUpdatePreview()
    {
        _updateTarget = null;
        UpdatePreviewSummary = "";
        OnPropertyChanged(nameof(ShowUpdatePreview));
    }

    private void InvalidateVersionCheck()
    {
        SetCopyState(CopyState.None);
        ClearUpdatePreview();
        SetLocalVersion(null);
        ServerVersion = "—";
        InstallSummary = "";
        Status = LanguageService.Get("Launcher.Punish.PreviewChanged");
    }

    [RelayCommand]
    private async Task PreviewUpdateAsync()
    {
        if (!CanCheck || !ShowUpdatePreview || _updateTarget is not { } target) return;

        // 这里只读估算；即使可另存，也必须另选位置、重新核算空间才能生成确认计划。
        ResetPreview();
        using var request = new CancellationTokenSource();
        _operation = request;
        IsPreparing = true;
        UpdatePreviewSummary = LanguageService.Get("Launcher.Punish.Previewing");
        bool Current() => _operation == request && ShowUpdatePreview;
        var progress = new Progress<DiffProgress>(value =>
        {
            if (!Current() || request.IsCancellationRequested) return;
            UpdatePreviewSummary = LanguageService.Format("Launcher.Verifying", value.Checked, value.Total);
        });
        try
        {
            var preview = await _probe.PreviewUpdateAsync(target.Server, target.Root, progress, request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!Current()) return;
            // 预检会重新读取远端索引与本地记录，不能把另一对版本的估算挂在旧版本下。
            if (preview.InstalledVersion != LocalVersion || preview.Version != ServerVersion || preview.RecordSource != _recordSource)
            {
                InvalidateVersionCheck();
                return;
            }
            UpdatePreviewSummary = FormatPreview(preview);
            if (_installer is not null) SetCopyState(CopyState.Offered);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            if (Current()) UpdatePreviewSummary = LanguageService.Get("Launcher.Punish.PreviewCanceled");
        }
        catch (InvalidDataException)
        {
            if (Current()) UpdatePreviewSummary = LanguageService.Get("Launcher.Punish.PreviewRejected");
        }
        catch (Exception)
        {
            if (Current()) UpdatePreviewSummary = LanguageService.Get("Launcher.Punish.PreviewFailed");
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

    private static string FormatPreview(PunishUpdatePreview preview)
    {
        var zip = preview.TotalArchives != 0;
        var groups = zip
            ? LanguageService.Format("Launcher.Punish.PreviewArchives", preview.TotalArchives, preview.RequiredArchives,
                preview.TotalArchives - preview.RequiredArchives, preview.RepairFiles, preview.ObsoleteFiles)
            : LanguageService.Format("Launcher.Punish.PreviewGroups", preview.TotalGroups, preview.PatchGroups,
                preview.FallbackGroups, preview.ReusedGroups, preview.RepairFiles, preview.ObsoleteFiles);
        var download = LanguageService.Format(zip ? "Launcher.Punish.ArchiveDownload" : "Launcher.Punish.PreviewDownload",
            FormatSize(preview.DownloadBytes), FormatSize(zip ? preview.ArchiveBytes : preview.PatchBytes), FormatSize(preview.OriginBytes));
        var space = LanguageService.Format(zip ? "Launcher.Punish.ArchiveSpace" : "Launcher.Punish.PreviewSpace",
            FormatSize(preview.EstimatedPeakBytes), FormatSize(preview.OutputPeakBytes), FormatSize(preview.AvailableBytes));
        if (preview.AvailableBytes < preview.EstimatedPeakBytes)
            space += "\n" + LanguageService.Get("Launcher.Punish.PreviewLowSpace");
        return $"{preview.InstalledVersion} → {preview.Version}\n{groups}\n{download}\n{space}";
    }
}

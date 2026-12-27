using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Services;

namespace McKuro.ViewModels;

public sealed record OfficialGameCardViewModel(
    KuroGame Game,
    GameServerType Server,
    string Title,
    string ChannelText,
    string VersionText,
    string Directory,
    string SourceLabel);

public sealed partial class SettingsViewModel
{
    [ObservableProperty] private string _officialLauncherDir = "";
    [ObservableProperty] private bool _useOfficialLauncherEndpoints;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOfficialStatus))] private string _officialLauncherStatus = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOfficialSource))] private string _officialLauncherSourceText = "";
    public bool HasOfficialStatus => OfficialLauncherStatus.Length > 0;
    public bool HasOfficialSource => OfficialLauncherSourceText.Length > 0;
    [ObservableProperty] private bool _isOfficialLauncherBusy;
    [ObservableProperty] private bool _hasOfficialGames;

    private OfficialLauncherService? _officialServiceOverride;
    private bool _suppressOfficialChanges;
    private OfficialLauncherService OfficialService => _officialServiceOverride ?? AppServices.OfficialLauncher;
    private CancellationTokenSource? _officialDetectCts;

    public ObservableCollection<OfficialGameCardViewModel> OfficialInstalledGames { get; } = [];

    partial void OnOfficialLauncherDirChanged(string value)
    {
        if (_suppressOfficialChanges) return;
        OfficialService.SetDirectoryPreference(value);
    }

    partial void OnUseOfficialLauncherEndpointsChanged(bool value)
    {
        if (_suppressOfficialChanges) return;
        OfficialService.SetEndpointPreference(value);
        OfficialLauncherStatus = LanguageService.Get(value ? "Settings.OfficialEndpointsOn" : "Settings.OfficialEndpointsOff");
    }

    internal void ConfigureOfficialLauncherForTests(OfficialLauncherService service, bool loadInitial = false)
    {
        _officialServiceOverride = service;
        _suppressOfficialChanges = true;
        try
        {
            OfficialLauncherDir = "";
            UseOfficialLauncherEndpoints = false;
        }
        finally { _suppressOfficialChanges = false; }
        // 初始值直接读 service 内部 settings（同源于生产 DI），不触发保存。
        OfficialLauncherDir = service.CurrentDirectory;
        UseOfficialLauncherEndpoints = service.EndpointsPreference;
        OfficialLauncherSourceText = LanguageService.Get("Settings.OfficialNotDetected");
    }

    private void InitializeOfficialLauncherState()
    {
        var s = AppServices.Settings.Current;
        _suppressOfficialChanges = true;
        try
        {
            OfficialLauncherDir = s.OfficialLauncherDir;
            UseOfficialLauncherEndpoints = s.UseOfficialLauncherEndpoints;
        }
        finally { _suppressOfficialChanges = false; }
        OfficialLauncherSourceText = LanguageService.Get("Settings.OfficialNotDetected");
    }

    private void RefreshOfficialLauncherOnEntry()
    {
        if (!IsOfficialLauncherBusy && OfficialInstalledGames.Count == 0) _ = DetectOfficialLauncherAsync();
    }

    [RelayCommand]
    private async Task DetectOfficialLauncherAsync()
    {
        if (IsOfficialLauncherBusy) return;
        _officialDetectCts?.Cancel();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _officialDetectCts = cts;
        IsOfficialLauncherBusy = true;
        OfficialLauncherStatus = LanguageService.Get("Settings.OfficialDetecting");
        try
        {
            var bootstrap = await OfficialService.RefreshAsync(cts.Token);
            if (cts.IsCancellationRequested) return;
            OfficialInstalledGames.Clear();
            if (bootstrap is null)
            {
                OfficialLauncherSourceText = "";
                OfficialLauncherStatus = LanguageService.Get("Settings.OfficialNotFound");
                HasOfficialGames = false;
                return;
            }

            OfficialLauncherSourceText = LanguageService.Format("Settings.OfficialSource", bootstrap.SourceDirectory);
            var found = OfficialService.FindInstalledGames(bootstrap, KuroGame.Waves)
                .Concat(OfficialService.FindInstalledGames(bootstrap, KuroGame.Punish))
                .OrderBy(g => g.Game).ThenBy(g => g.Server);
            foreach (var item in found)
            {
                OfficialInstalledGames.Add(new OfficialGameCardViewModel(
                    item.Game, item.Server,
                    LanguageService.Get(item.Game == KuroGame.Punish ? "Launcher.Punish.Name" : "Nav.Launcher"),
                    LanguageService.Get($"Server.{item.Server}"),
                    item.InstalledVersion, item.GameDirectory, item.VersionSource));
            }
            HasOfficialGames = OfficialInstalledGames.Count > 0;
            OfficialLauncherStatus = LanguageService.Format("Settings.OfficialDetectedCount",
                bootstrap.Games.Count, OfficialInstalledGames.Count);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception)
        {
            OfficialLauncherStatus = LanguageService.Get("Settings.OfficialReadFailed");
        }
        finally
        {
            if (ReferenceEquals(_officialDetectCts, cts))
            {
                _officialDetectCts = null;
                IsOfficialLauncherBusy = false;
            }
        }
    }

    [RelayCommand]
    private async Task BrowseOfficialLauncherDirAsync()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner }) return;
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = LanguageService.Get("Settings.PickOfficialLauncherDir"),
            AllowMultiple = false,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } dir)
        {
            OfficialLauncherDir = dir;
            await DetectOfficialLauncherAsync();
        }
    }

    [RelayCommand]
    private async Task ClearOfficialLauncherDirAsync()
    {
        OfficialLauncherDir = "";
        await DetectOfficialLauncherAsync();
    }

    [RelayCommand]
    private void LinkOfficialGame(OfficialGameCardViewModel? item)
    {
        if (item is null) return;
        var result = OfficialService.AssociateDirectory(item.Game, item.Server, item.Directory);
        switch (result.Status)
        {
            case OfficialAssociationStatus.Associated:
                if (item.Game == _selectedGame)
                    GameRootDir = result.GameDirectory!;
                OfficialLauncherStatus = LanguageService.Format("Settings.OfficialLinked", item.Title, item.Directory);
                WeakReferenceMessenger.Default.Send(new GameDirectoryLinkedMessage(item.Game, item.Server, result.GameDirectory!));
                break;
            case OfficialAssociationStatus.WrongChannelOrGame:
                OfficialLauncherStatus = LanguageService.Get("Settings.OfficialWrongChannel");
                break;
            default:
                OfficialLauncherStatus = LanguageService.Get("Settings.OfficialLinkRejected");
                break;
        }
    }
}

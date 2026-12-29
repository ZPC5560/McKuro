using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentIcons.Common;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Infrastructure;
using McKuro.Services;
using McKuro.Views;

namespace McKuro.ViewModels;

/// <summary>按游戏创建并保留的专属页面。BuildView 用显式工厂，兼容 Native AOT。</summary>
internal abstract class ModulePage : ViewModelBase
{
    public abstract string Key { get; }
    public abstract string Title { get; }
    public abstract Icon Icon { get; }
    public abstract Control BuildView();
    public virtual bool CanChangeGame => true;
}

/// <summary>模块只接收点击时已核实的目标，无需从全局选择反推所属游戏。</summary>
internal sealed record GameLaunchRequest(KuroGame Game, string Executable, string Directory,
    GameServerType Server, string Arguments);

internal interface IGameLauncher
{
    Task LaunchAsync(GameLaunchRequest request);
}

internal sealed partial class ModuleLauncherViewModel(GameInstanceSet.Runtime runtime, IGameLauncher launcher) : ModulePage
{
    public override string Key => NavigationKeys.Launcher;
    public override string Title => LanguageService.Get("Nav.GameLauncher");
    public override Icon Icon => Icon.Play;
    public override Control BuildView() => new ModuleLauncherView();
    public string GameName => runtime.Module.DisplayName;
    public string DirectoryText => runtime.Paths.GameRootDir ?? LanguageService.Get("Launcher.NoGameDir");
    public bool IsInstalled => runtime.Paths.IsGameInstalled;
    public bool SupportsShortcut => DesktopShortcutService.IsSupported;
    public HomeWallpaper Wallpaper => AppServices.Wallpaper;
    internal Func<KuroGame, Task<bool>> CreateShortcut { get; init; } = static game => AppServices.Games.Registry.CreateShortcutAsync(game);
    private bool _active;
    private int _statusGeneration;
    private bool IsCurrent => _active && runtime.Settings.Current.SelectedGame == (int)runtime.Game
        && runtime.Settings.Current.IsGameEnabled(runtime.Game);
    private bool CanUpdateStatus(int generation, string? exe)
        => generation == _statusGeneration && IsCurrent && runtime.Paths.RootExePath == exe;
    [ObservableProperty] private string _status = "";

    public override void SetPageActive(bool active)
    {
        _active = active;
        if (!active) ++_statusGeneration;
    }

    public override void OnNavigatedTo() => RefreshInstallation();

    private void RefreshInstallation()
    {
        ++_statusGeneration;
        OnPropertyChanged(nameof(DirectoryText));
        OnPropertyChanged(nameof(IsInstalled));
        Status = LanguageService.Get(IsInstalled ? "Launcher.GameReady" : "Launcher.NotInstalled");
    }

    [RelayCommand]
    private async Task LaunchAsync()
    {
        if (!IsCurrent) return;
        if (runtime.Paths.RootExePath is not { } exe || !File.Exists(exe))
        {
            RefreshInstallation();
            return;
        }
        var generation = ++_statusGeneration;
        var root = Path.GetDirectoryName(exe)!;
        var settings = runtime.ProfileSettings;
        var request = new GameLaunchRequest(runtime.Game, exe, root, settings.ServerType, settings.StartGameArguments);
        try
        {
            await launcher.LaunchAsync(request);
        }
        catch (Exception ex)
        {
            if (CanUpdateStatus(generation, exe))
                Status = LanguageService.Format("Launcher.LaunchFailed", ex.Message);
        }
    }

    [RelayCommand]
    private async Task CreateShortcutAsync()
    {
        if (!IsCurrent) return;
        var generation = ++_statusGeneration;
        var exe = runtime.Paths.RootExePath;
        var created = await CreateShortcut(runtime.Game);
        if (CanUpdateStatus(generation, exe))
            Status = LanguageService.Get(created ? "Launcher.ShortcutCreated" : "Launcher.ShortcutFailed");
    }
}

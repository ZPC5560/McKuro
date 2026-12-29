using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.ViewModels;

namespace McKuro.Services;

internal static class GameSelection
{
    // 现有双游戏视图的边界。新增游戏必须显式实现对应页面，不能借用鸣潮的分支。
    public static bool IsPunish(this KuroGame game) => game switch
    {
        KuroGame.Punish => true,
        KuroGame.Waves => false,
        _ => throw new NotSupportedException($"双游戏视图不支持 {game}"),
    };
}

/// <summary>桌面端注册契约。每款游戏提供自己的身份、配置和可用页面，不依赖当前选中项。</summary>
internal interface IGameModule
{
    GameProfile Profile { get; }
    string Key { get; }
    string DisplayName => Profile.DisplayName;
    string ShortName => DisplayName;
    string ShortcutName => "McKuro - " + Key;
    string? Artwork => null;
    string? Wordmark => null;
    GameSettings GetSettings(AppSettings settings) => settings.ForGame(Profile.Game);
    IEnumerable<ModulePage> CreatePages(GameInstanceSet.Runtime runtime) => [];
}

internal sealed class BuiltInGameModule(KuroGame game) : IGameModule
{
    public GameProfile Profile { get; } = GameCatalog.Default.Get(game);
    public string Key { get; } = game.ToString();
    public string DisplayName => LanguageService.Get(game.IsPunish() ? "Launcher.Punish.Name" : "Launcher.Punish.WavesLabel");
    public string ShortName => LanguageService.Get("Settings.GameAvailability." + Key);
    public string ShortcutName => LanguageService.Get(game.IsPunish() ? "Launcher.Punish.ShortcutName" : "Launcher.ShortcutName");
    public string Artwork => $"avares://McKuro/Assets/home_{Key.ToLowerInvariant()}.webp";
    public string Wordmark => $"avares://McKuro/Assets/{Key.ToLowerInvariant()}_wordmark.png";

    public bool SupportsPage(string pageKey) => pageKey switch
    {
        NavigationKeys.Gacha or NavigationKeys.RedeemCodes => game == KuroGame.Waves,
        NavigationKeys.Home or NavigationKeys.Launcher or NavigationKeys.Roles or NavigationKeys.Sign
            or NavigationKeys.Activity or NavigationKeys.Wiki or NavigationKeys.PlayTime or NavigationKeys.Tower
            or NavigationKeys.Account or NavigationKeys.Settings => true,
        _ => false,
    };
}

using McKuro.Core.Services.Game;
using McKuro.Core.Services.Infrastructure;
using McKuro.Core.Services.Settings;

namespace McKuro.Services;

/// <summary>在 DI 初始化之前也可用，启动参数与桌面端共用这份模块清单。</summary>
internal sealed class GameRegistry
{
    public static GameRegistry Default { get; } = new([
        new BuiltInGameModule(KuroGame.Waves),
        new BuiltInGameModule(KuroGame.Punish),
    ]);

    public IReadOnlyList<IGameModule> Modules { get; }
    private readonly Dictionary<KuroGame, IGameModule> _byGame;
    private readonly Dictionary<string, KuroGame> _byKey;

    public GameRegistry(IEnumerable<IGameModule> modules)
    {
        Modules = modules.ToArray();
        if (Modules.Count == 0) throw new ArgumentException("至少注册一款游戏", nameof(modules));
        foreach (var module in Modules)
        {
            if ((int)module.Profile.Game < 0 || string.IsNullOrWhiteSpace(module.Key)
                || !module.Key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
                throw new ArgumentException($"无效的游戏编号或命令名: {module.Key}", nameof(modules));
            var exe = module.Profile.ExeName;
            if (string.IsNullOrWhiteSpace(exe) || exe is "." or ".." || exe.IndexOfAny(['/', '\\', ':']) >= 0
                || exe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException($"游戏 {module.Key} 的主程序必须是文件名", nameof(modules));
        }
        _byGame = Modules.ToDictionary(m => m.Profile.Game);
        _byKey = Modules.ToDictionary(m => m.Key, m => m.Profile.Game, StringComparer.OrdinalIgnoreCase);
    }

    public IGameModule Get(KuroGame game) => _byGame.TryGetValue(game, out var module)
        ? module : throw new NotSupportedException($"游戏未注册: {game}");

    public KuroGame? FindGame(string? key) => key is not null && _byKey.TryGetValue(key, out var game) ? game : null;

    public bool IsEnabled(KuroGame game, AppSettings settings)
        => _byGame.ContainsKey(game) && settings.IsGameEnabled(game);

    public IEnumerable<IGameModule> Enabled(AppSettings settings) => Modules.Where(m => settings.IsGameEnabled(m.Profile.Game));

    public KuroGame Resolve(KuroGame requested, AppSettings settings) =>
        IsEnabled(requested, settings) ? requested : Enabled(settings).First().Profile.Game;

    public string Argument(KuroGame game) => "--game=" + Get(game).Key.ToLowerInvariant();

    public async Task<bool> CreateShortcutAsync(KuroGame game)
    {
        var exe = Environment.ProcessPath;
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrEmpty(desktop) || !File.Exists(exe)) return false;
        var name = Get(game).ShortcutName;
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        var path = Path.Combine(desktop, name + ".lnk");
        return await Task.Run(() => DesktopShortcutService.CreateShortcut(path, exe,
            workingDir: Path.GetDirectoryName(exe), arguments: Argument(game), description: name)) is not null;
    }

    public KuroGame? ParseGame(string[]? args) =>
        args is [var arg] && arg.StartsWith("--game=", StringComparison.Ordinal) ? FindGame(arg[7..]) : null;
}

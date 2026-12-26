using System.Collections.Frozen;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>
/// 官方统一启动器配置的分包端点覆盖目录。
/// 只有显式启用且官方配置中按 gameId+resId+serverCode 唯一命中的渠道才替换分包端点；
/// 其余渠道和字段原样保留内置预设。启用状态与快照可原子替换，读写不加锁。
/// </summary>
public sealed class OfficialLauncherGameCatalog : IGameCatalog
{
    private readonly IGameCatalog _fallback;
    private State _state = new(null, null, false);

    private sealed record State(OfficialLauncherBootstrap? Bootstrap, string? Directory, bool Enabled);

    public OfficialLauncherGameCatalog(IGameCatalog fallback)
    {
        _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));
    }

    public bool IsEnabled => Volatile.Read(ref _state).Enabled;
    public string? ActiveLauncherDirectory => Volatile.Read(ref _state).Directory;
    public IReadOnlyList<GameProfile> Games => _fallback.Games.Select(p => Get(p.Game)).ToArray();

    public void SetOfficialConfiguration(OfficialLauncherBootstrap? snapshot, string? launcherDirectory, bool enabled)
    {
        Volatile.Write(ref _state, new(snapshot, launcherDirectory, enabled && snapshot is not null));
    }

    public void DisableOfficialConfiguration() =>
        Volatile.Write(ref _state, new(null, null, false));

    public GameProfile Get(KuroGame game)
    {
        var preset = _fallback.Get(game);
        var state = Volatile.Read(ref _state);
        if (!state.Enabled || state.Bootstrap is null) return preset;
        var channels = preset.Channels.ToDictionary(kv => kv.Key, kv => Override(preset, kv.Value, state.Bootstrap));
        return preset with { Channels = channels.ToFrozenDictionary() };
    }

    public GameChannelProfile ResolveChannel(KuroGame game, GameServerType server) =>
        Get(game).FindChannel(server)
        ?? throw new NotSupportedException($"游戏 {game} 不支持分包渠道 {server}");

    private static GameChannelProfile Override(GameProfile profile, GameChannelProfile preset, OfficialLauncherBootstrap bootstrap)
    {
        var resolved = OfficialLauncherConfigReader.ResolveChannel(bootstrap, profile, preset);
        if (resolved is null || resolved.ServerCode != preset.ServerCode) return preset;
        // 只替换分包协议端点与容器标识，绝不改 ResId / ServerType / Language。
        return preset with
        {
            IndexUrl = resolved.IndexUrl,
            BackupIndexUrl = resolved.BackupIndexUrl,
            LauncherAppId = resolved.LauncherAppId,
            LauncherAppKey = resolved.LauncherAppKey,
        };
    }
}

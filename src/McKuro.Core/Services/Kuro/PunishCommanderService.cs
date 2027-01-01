using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Settings;
using McKuro.Core.Services.User;

namespace McKuro.Core.Services.Kuro;

/// <summary>
/// 战双指挥官跨页共享选择与查询缓存：账号页、角色页、首页今日数据、周期活动共用同一选中角色。
/// 复合键固定为 <c>库街区UID|serverId|roleId</c>（跨服同 roleId 不串号），绝不写入鸣潮的 <c>RoleId</c>。
/// </summary>
public sealed class PunishCommanderService(IKuroClient client, ISettingsService settings)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private sealed record CacheEntry(string UserId, DateTimeOffset At, IReadOnlyList<GameRoilDataItem> Roles);
    private volatile CacheEntry? _cache;
    private int _generation;

    public static string KeyOf(GameRoilDataItem role) => $"{role.UserId}|{role.ServerId}|{role.RoleId}";
    public static string KeyOf(string userId, string serverId, string roleId) => $"{userId}|{serverId}|{roleId}";

    public static GameRoilDataItem? Resolve(IEnumerable<GameRoilDataItem>? roles, string? key)
    {
        if (roles is null) return null;
        if (!string.IsNullOrWhiteSpace(key))
        {
            var found = roles.FirstOrDefault(r => KeyOf(r) == key);
            if (found is not null) return found;
        }
        return roles.OrderByDescending(r => r.IsDefault).FirstOrDefault();
    }

    public GameRoilDataItem? SelectedFrom(IReadOnlyList<GameRoilDataItem>? roles)
        => Resolve(roles, settings.Current.PunishSelectedCommanderId);

    /// <summary>首页、周期进度和提醒共用同一角色。库街区与启动器账号 ID 并不通用，按国服区服和角色匹配。</summary>
    public async Task<PunishDailyData?> GetDailyAsync(KuroAccount? account, LocalPunishDailyService launcher,
        CancellationToken ct = default, IReadOnlyList<GameRoilDataItem>? commanders = null,
        IReadOnlyList<LocalPunishPlayer>? players = null)
    {
        var bound = settings.Current.PunishHomeBoundCommanderId;
        var selected = settings.Current.PunishSelectedCommanderId;
        players ??= await launcher.GetPlayersCachedAsync(ct: ct).ConfigureAwait(false);
        if (bound.StartsWith("loc:", StringComparison.Ordinal))
        {
            var local = await launcher.GetDailyDataForAsync(bound[4..], ct).ConfigureAwait(false);
            return local?.ToDaily(players.FirstOrDefault(p => p.BindKey == bound[4..]), null);
        }

        var key = bound.StartsWith("cmd:", StringComparison.Ordinal) ? bound[4..] : selected;
        if (key.Length > 0 && (account is null || !key.StartsWith(account.UserId + "|", StringComparison.Ordinal)))
            return null;
        if (commanders is null && account is not null)
            commanders = await GetDailyCommandersAsync(account, false, ct).ConfigureAwait(false);
        var role = key.Length == 0 ? Resolve(commanders, null) : commanders?.FirstOrDefault(c => KeyOf(c) == key);
        if (role is not null)
        {
            if (role.UserId != account?.UserId) return null;
            key = KeyOf(role);
        }

        LocalPunishPlayer? player;
        if (key.Length != 0)
        {
            // 登录失效时仍可用已选指挥官的精确键查 SDK。拒绝异服、国际服同号和有歧义的多个本地绑定。
            var matches = players.Where(p => p.ChannelGameId == "G148" && p.ServerId is not ("" or "0")
                && KeyOf(account!.UserId, p.ServerId, p.RoleId) == key).Take(2).ToArray();
            player = matches.Length == 1 ? matches[0] : null;
        }
        else
        {
            // 未登录且只有一条本地记录时可以自动选择。已有社区账号时不能代入未验证的 SDK 身份。
            player = account is null && players.Count == 1 ? players[0] : null;
        }
        if (player is not null)
        {
            var local = await launcher.GetDailyDataForAsync(player.BindKey, ct).ConfigureAwait(false);
            if (local is not null) return local.ToDaily(player, key.Length == 0 ? null : account!.UserId);
        }
        return role is null || account is null ? null
            : await client.GetPunishDailyAsync(account, role, ct).ConfigureAwait(false);
    }

    // 库街区暂不可用时，独立的官方启动器仍可查询。调用方主动取消则向上传递。
    public async Task<IReadOnlyList<GameRoilDataItem>?> GetDailyCommandersAsync(
        KuroAccount account, bool forceRefresh, CancellationToken ct)
    {
        try { return await GetCommandersAsync(account, forceRefresh, ct).ConfigureAwait(false); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return null;
        }
    }

    public void Select(GameRoilDataItem role)
    {
        if (role.GameId != (int)KuroGameType.Punish || string.IsNullOrWhiteSpace(role.ServerId)
            || string.IsNullOrWhiteSpace(role.RoleId)) return;
        settings.Current.PunishSelectedCommanderId = KeyOf(role);
        settings.Current.PunishPlayTimeRoleKey = $"{role.ServerId}:{role.RoleId}";
        if (settings.Current.PunishHomeBoundCommanderId.Length == 0) { /* 首页自动模式自动跟随共享选择 */ }
        settings.Save();
    }

    public async Task<IReadOnlyList<GameRoilDataItem>?> GetCommandersAsync(KuroAccount account, bool forceRefresh = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(account.UserId) || string.IsNullOrWhiteSpace(account.Token)) return null;
        var userId = account.UserId;
        var generation = Volatile.Read(ref _generation);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (generation != Volatile.Read(ref _generation) || userId != account.UserId) return null;
            if (!forceRefresh && _cache is { } cached && cached.UserId == userId
                && DateTimeOffset.UtcNow - cached.At < TimeSpan.FromMinutes(3))
                return cached.Roles;
            var fresh = await client.GetPunishCommandersAsync(account, ct).ConfigureAwait(false);
            if (generation != Volatile.Read(ref _generation) || userId != account.UserId) return null;
            _cache = fresh is null ? null : new(userId, DateTimeOffset.UtcNow, fresh);
            return fresh;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Invalidate()
    {
        Interlocked.Increment(ref _generation);
        _cache = null;
    }
}


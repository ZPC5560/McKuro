using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Settings;

namespace McKuro.Core.Services.Kuro;

/// <summary>
/// 战双指挥官跨页共享选择与查询缓存：账号页、角色页、首页今日数据、周期活动共用同一选中角色。
/// 复合键固定为 <c>库街区UID|serverId|roleId</c>（跨服同 roleId 不串号），绝不写入鸣潮的 <c>RoleId</c>。
/// </summary>
public sealed class PunishCommanderService(IKuroClient client, ISettingsService settings)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<GameRoilDataItem>? _cached;
    private string? _cachedUserId;
    private DateTimeOffset _cachedAt;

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
        if (!forceRefresh && _cached is { } cached && _cachedUserId == account.UserId
            && DateTimeOffset.UtcNow - _cachedAt < TimeSpan.FromMinutes(3))
            return cached;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _cached is { } c2 && _cachedUserId == account.UserId
                && DateTimeOffset.UtcNow - _cachedAt < TimeSpan.FromMinutes(3))
                return c2;
            var fresh = await client.GetPunishCommandersAsync(account, ct).ConfigureAwait(false);
            if (fresh is not null)
            {
                _cached = fresh;
                _cachedUserId = account.UserId;
                _cachedAt = DateTimeOffset.UtcNow;
            }
            return fresh;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Invalidate()
    {
        _cached = null;
        _cachedUserId = null;
        _cachedAt = default;
    }
}


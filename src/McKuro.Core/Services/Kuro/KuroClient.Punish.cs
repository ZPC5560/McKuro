using System.Text.Json;
using McKuro.Core.Models.Kuro;

namespace McKuro.Core.Services.Kuro;

public sealed partial class KuroClient
{
    private static bool IsCommander(KuroAccount account, GameRoilDataItem? role) =>
        role is { GameId: (int)KuroGameType.Punish } && role.UserId == account.UserId
        && !string.IsNullOrWhiteSpace(account.UserId) && !string.IsNullOrWhiteSpace(account.Token)
        && !string.IsNullOrWhiteSpace(role.ServerId) && !string.IsNullOrWhiteSpace(role.RoleId);

    /// <summary>仅成功的空数组表示未绑定；全是异服、异账号或残缺行时不能误报空。</summary>
    public async Task<IReadOnlyList<GameRoilDataItem>?> GetPunishCommandersAsync(
        KuroAccount account, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(account.UserId) || string.IsNullOrWhiteSpace(account.Token)) return null;
        var result = await GetGamerAsync(account, (int)KuroGameType.Punish, ct).ConfigureAwait(false);
        if (result is not { Code: 200, Success: not false, Data: { } roles }) return null;
        if (roles.Count == 0) return [];
        var valid = roles.Where(role => IsCommander(account, role))
            .OrderByDescending(role => role.IsDefault)
            .DistinctBy(role => (role.ServerId, role.RoleId)).ToArray();
        return valid.Length == 0 ? null : valid;
    }

    /// <summary>战双角色信息小组件。必须显式携带区服，否则可能拿到另一位默认指挥官。</summary>
    public async Task<PunishDailyData?> GetPunishDailyAsync(
        KuroAccount account, GameRoilDataItem role, CancellationToken ct = default)
    {
        if (!IsCommander(account, role)) return null;
        var (userId, serverId, roleId) = (account.UserId, role.ServerId!, role.RoleId!);
        var json = await SendAndReadAsync(BaseUrl + "/gamer/widget/game2/getData", GetDeviceHeader(account), new()
        {
            ["gameId"] = "2", ["roleId"] = roleId, ["serverId"] = serverId, ["type"] = "2",
        }, ct).ConfigureAwait(false);
        var result = JsonSerializer.Deserialize(json, KuroJsonContext.Default.KuroClientReturnCodePunishDailyData);
        if (result is not { Code: 200, Success: true, Data: { } data }
            || data.GameId != (int)KuroGameType.Punish || data.UserId != userId
            || data.ServerId != serverId || data.RoleId != roleId) return null;
        return data;
    }
}

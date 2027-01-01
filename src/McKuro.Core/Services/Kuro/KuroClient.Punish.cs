using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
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

    /// <summary>请求刷新战双小组件。不能用 getData 的旧快照替代本次刷新，且必须校验返回的区服和角色。</summary>
    public async Task<PunishDailyData?> GetPunishDailyAsync(
        KuroAccount account, GameRoilDataItem role, CancellationToken ct = default)
    {
        if (!IsCommander(account, role)) return null;
        var (userId, serverId, roleId) = (account.UserId, role.ServerId!, role.RoleId!);
        var json = await SendAndReadAsync(BaseUrl + "/gamer/widget/game2/refresh", GetDeviceHeader(account), new()
        {
            ["gameId"] = "2", ["roleId"] = roleId, ["serverId"] = serverId, ["type"] = "2",
        }, ct).ConfigureAwait(false);
        var result = JsonSerializer.Deserialize(json, KuroJsonContext.Default.KuroClientReturnCodePunishDailyData);
        if (result is not { Code: 200, Success: true, Data: { } data }
            || data.GameId != (int)KuroGameType.Punish || data.UserId != userId
            || data.ServerId != serverId || data.RoleId != roleId) return null;
        return data;
    }

    public Task<PunishRoster?> GetPunishRosterAsync(KuroAccount account, GameRoilDataItem role, CancellationToken ct = default)
        => ReadBoxAsync(account, role, "roleIndex", PunishBoxJson.Default.KuroClientReturnCodePunishRoster, ct);

    public async Task<PunishBuild?> GetPunishBuildAsync(KuroAccount account, GameRoilDataItem role, int characterId, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(characterId);
        var build = await ReadBoxAsync(account, role, "roleDetail", PunishBoxJson.Default.KuroClientReturnCodePunishBuild,
            ct, characterId).ConfigureAwait(false);
        return build?.Character?.Body?.BodyId == characterId || build?.Show == false ? build : null;
    }

    public Task<PunishFashion?> GetPunishFashionAsync(KuroAccount account, GameRoilDataItem role, bool weapon, CancellationToken ct = default)
        => ReadBoxAsync(account, role, weapon ? "weaponFashion" : "characterFashion", PunishBoxJson.Default.KuroClientReturnCodePunishFashion, ct);

    public Task<PunishBattleRecord?> GetPunishRecordAsync(KuroAccount account, GameRoilDataItem role, PunishRecord mode, CancellationToken ct = default)
        => ReadBoxAsync(account, role, mode switch
        {
            PunishRecord.PrisonerCage => "prisonerCage",
            PunishRecord.Area => "area",
            PunishRecord.Transfinite => "transfinite",
            PunishRecord.Stronghold => "stronghold",
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        }, PunishBoxJson.Default.KuroClientReturnCodePunishBattleRecord, ct);

    private async Task<T?> ReadBoxAsync<T>(KuroAccount account, GameRoilDataItem role, string endpoint,
        JsonTypeInfo<KuroClientReturnCode<T>> type, CancellationToken ct, int? characterId = null) where T : PunishBox
    {
        if (!IsCommander(account, role)) return null;
        var form = new Dictionary<string, string> { ["serverId"] = role.ServerId!, ["roleId"] = role.RoleId! };
        if (characterId.HasValue) form["characterId"] = characterId.Value.ToString(CultureInfo.InvariantCulture);
        var json = await SendAndReadAsync(BaseUrl + "/haru/roleBox/" + endpoint, GetDeviceHeader(account), form, ct)
            .ConfigureAwait(false);
        if (JsonSerializer.Deserialize(json, type) is not { Code: 200, Success: true, Data: { } data }) return null;
        if (data.UserId is not null && data.UserId != account.UserId ||
            data.RoleId is not null && data.RoleId != role.RoleId ||
            data.ServerId is not null && data.ServerId != role.ServerId) return null;
        return data;
    }
}

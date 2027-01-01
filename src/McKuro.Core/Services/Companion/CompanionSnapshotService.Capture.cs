using System.Globalization;
using System.Text.Json;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Companion;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Models.Tower;
using McKuro.Core.Models.User;
using McKuro.Core.Services.Tower;

namespace McKuro.Core.Services.Companion;

public sealed partial class CompanionSnapshotService
{
    public void CaptureLocalWavesDaily(RoleDailyData data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(data.LauncherAccountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(data.ServerName);
        CaptureWavesDaily($"local:{data.LauncherAccountId}", data, "desktop-daily/local-sdk");
    }

    public void CaptureWavesDaily(string accountId, RoleDailyData data, string source = "desktop-daily")
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(data.RoleId);
        if (data.GameId != 0 && data.GameId != (int)KuroGameType.Waves
            || data.UserId > 0 && data.UserId.ToString(CultureInfo.InvariantCulture) != accountId)
            throw new ArgumentException("鸣潮每日数据不属于当前游戏或账号", nameof(data));
        var metrics = new List<CompanionMetric>();
        Add("energy", "结晶波片", data.EnergyData);
        Add("storeEnergy", "结晶单质", data.StoreEnergyData);
        Add("liveness", "每日活跃", data.LivenessData);
        Add("weekly", "周本已完成", data.WeeklyData);
        Add("rouge", "电台", data.RougeData);
        Add("weeklyFrame", "周度游历", data.WeeklyFrameData);
        Add("newTower", "终焉矩阵", data.NewTowerData);
        Add("slashTower", "冥歌海墟", data.SlashTowerData);
        var daily = new CompanionDaily(data.RoleName, data.Level > 0 ? data.Level : null, metrics);
        Capture("waves", accountId, data.RoleId, data.LauncherAccountId is null ? null : data.ServerName, data.RoleName, account => account.Daily = CompanionSection.Available(
            JsonSerializer.SerializeToElement(daily, CompanionJsonContext.Default.CompanionDaily), DateTimeOffset.UtcNow, source));
        void Add(string id, string name, RoleDailyDetail? item)
        {
            if (item is not null) metrics.Add(new(id, name, item.Cur, item.Total > 0 ? item.Total : null, item.Key, null));
        }
    }

    public void CaptureWavesChallenges(string accountId, TowerDataResult data)
    {
        if (!string.IsNullOrEmpty(data.Error)) return;
        var now = DateTimeOffset.UtcNow;
        var records = new List<CompanionChallenge>();
        if (data.Tower is { DifficultyList.Count: > 0 } tower)
            records.Add(new("tower", null, now, Project(JsonSerializer.SerializeToElement(tower, TowerJsonContext.Default.TowerSeasonData))));
        if (data.Slash is { DifficultyList.Count: > 0 } slash)
            records.Add(new("slash", null, now, Project(JsonSerializer.SerializeToElement(slash, TowerJsonContext.Default.SlashData))));
        if (records.Count == 0) return;
        Capture("waves", accountId, data.RoleId, null, null, account => account.Challenges = CompanionSection.Available(
            JsonSerializer.SerializeToElement(records, CompanionJsonContext.Default.ListCompanionChallenge), now,
            "desktop-cache/waves-challenge", "深塔和海墟为上次读取的挑战记录"));
    }

    public void CapturePunishDaily(string accountId, string serverId, string playerId, PunishDailyData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.GameId is > 0 and not (int)KuroGameType.Punish)
            throw new ArgumentException("战双每日数据的游戏编号不匹配", nameof(data));
        EnsureIdentity(accountId, serverId, playerId, data.UserId, data.ServerId, data.RoleId);
        var metrics = new List<CompanionMetric>();
        Add("serum", "血清", data.Serum);
        Add("activity", "每日活跃", data.Activity, data.ActivityProgress);
        if (data.ActivityProgress < data.Activity?.Current)
            metrics.Add(new("activityEarned", "实际获得活跃", data.Activity.Current, null, null, null));
        Add("dorm", "宿舍委托", data.Dorm);
        if (data.Challenges is { } challenges)
        {
            for (var i = 0; i < challenges.Count; i++)
            {
                var id = data.FromLauncher ? (i == 0 ? "prisonerCage" : "area") : "challenge-" + i.ToString(CultureInfo.InvariantCulture);
                Add(id, "周期挑战", challenges[i]);
            }
        }
        var daily = new CompanionDaily(data.RoleName, data.Level, metrics);
        Capture("punish", accountId, playerId, serverId, data.RoleName, account => account.Daily = CompanionSection.Available(
            JsonSerializer.SerializeToElement(daily, CompanionJsonContext.Default.CompanionDaily), DateTimeOffset.UtcNow,
            data.FromLauncher ? "desktop-daily/local-sdk" : "desktop-daily/kurobbs"));
        void Add(string id, string name, PunishProgress? item, int? progress = null)
        {
            if (item is not null) metrics.Add(new(id, item.Name ?? name, progress ?? item.Current, item.Total, item.Unit, item.RefreshTimeStamp));
        }
    }

    public void CapturePunishRoster(string accountId, string serverId, string playerId, string? name, PunishRoster data)
    {
        ArgumentNullException.ThrowIfNull(data);
        EnsureIdentity(accountId, serverId, playerId, data.UserId, data.ServerId, data.RoleId);
        if (data.Show is false || data.CharacterList is null) return;
        Capture("punish", accountId, playerId, serverId, name, account =>
        {
            var previous = ReadCapturedRoles(account).ToDictionary(r => r.Id, StringComparer.Ordinal);
            var roles = data.CharacterList.Where(r => r.BodyId > 0 && !string.IsNullOrWhiteSpace(r.BodyName)).DistinctBy(r => r.BodyId)
                .Select(r =>
                {
                    var role = FromPunishFrame(r);
                    return previous.TryGetValue(role.Id, out var old) && old.Details is { } details && Property(details, "body") is not null
                        ? role with { Weapon = old.Weapon, Details = details } : role;
                }).ToList();
            account.Roles = CompanionSection.Available(JsonSerializer.SerializeToElement(roles, CompanionJsonContext.Default.ListCompanionRole),
                DateTimeOffset.UtcNow, "desktop-cache/punish-roster", "已保存的养成详情可能早于本次机体列表同步");
        });
    }

    public void CapturePunishBuild(string accountId, string serverId, string playerId, string? name, PunishBuild data,
        PunishFrame? listedFrame = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        EnsureIdentity(accountId, serverId, playerId, data.UserId, data.ServerId, data.RoleId);
        if (data.Show is false || data.Character?.Body is not { BodyId: > 0 } body) return;
        // 详情接口可能只返回机体编号和职业，名称与战力需从同一条已选机体记录取得。
        if (listedFrame is not null)
        {
            if (listedFrame.BodyId != body.BodyId) throw new ArgumentException("机体详情与列表编号不同", nameof(listedFrame));
            body = new PunishFrame
            {
                BodyId = body.BodyId, BodyName = string.IsNullOrWhiteSpace(body.BodyName) ? listedFrame.BodyName : body.BodyName,
                Career = body.Career ?? listedFrame.Career, Grade = body.Grade ?? listedFrame.Grade,
                Element = body.Element ?? listedFrame.Element, Effect = body.Effect ?? listedFrame.Effect,
                FightAbility = body.FightAbility ?? listedFrame.FightAbility, Level = body.Level ?? listedFrame.Level,
                IconUrl = body.IconUrl ?? listedFrame.IconUrl,
            };
        }
        var detail = Project(JsonSerializer.SerializeToElement(data.Character with { Body = body },
            CompanionCaptureJsonContext.Default.PunishCharacter));
        var role = FromPunishFrame(body) with { Weapon = Property(detail, "weaponInfo"), Details = detail };
        Capture("punish", accountId, playerId, serverId, name, account =>
        {
            var roles = ReadCapturedRoles(account);
            var index = roles.FindIndex(r => r.Id == role.Id);
            if (index >= 0) roles[index] = role;
            else roles.Add(role);
            account.Roles = CompanionSection.Available(JsonSerializer.SerializeToElement(roles, CompanionJsonContext.Default.ListCompanionRole),
                DateTimeOffset.UtcNow, "desktop-cache/punish-build", "上方时间对应最近查看的机体，其他机体的详情可能更早");
        });
    }

    public void CapturePunishChallenge(string accountId, string serverId, string playerId, string? name, PunishRecord mode, PunishBattleRecord data)
    {
        ArgumentNullException.ThrowIfNull(data);
        EnsureIdentity(accountId, serverId, playerId, data.UserId, data.ServerId, data.RoleId);
        if (data.Show is false) return;
        var json = JsonSerializer.SerializeToElement(data, CompanionCaptureJsonContext.Default.PunishBattleRecord);
        var now = DateTimeOffset.UtcNow;
        var entry = new CompanionChallenge(mode.ToString(), null, now, Project(json));
        Capture("punish", accountId, playerId, serverId, name, account =>
        {
            var records = account.Challenges.Data is { } old
                ? JsonSerializer.Deserialize(old, CompanionJsonContext.Default.ListCompanionChallenge) ?? throw new JsonException("挑战列表缺失") : [];
            records.RemoveAll(r => r.Mode == entry.Mode);
            records.Add(entry);
            account.Challenges = CompanionSection.Available(JsonSerializer.SerializeToElement(records, CompanionJsonContext.Default.ListCompanionChallenge),
                now, "desktop-cache/punish-challenge", "读取时的挑战快照，赛季截止时间未保存");
        });
    }

    private void Capture(string gameId, string accountId, string playerId, string? serverId, string? name, Action<CompanionAccount> update)
    {
        var key = AccountKey(gameId, accountId, playerId, serverId);
        lock (_captureGate)
        {
            var accounts = ReadCaptured();
            var index = accounts.FindIndex(a => a.Key == key);
            var account = index >= 0 ? accounts[index] with { Name = name ?? accounts[index].Name } : new(key, playerId, serverId, name);
            update(account);
            if (index >= 0) accounts[index] = account;
            else accounts.Add(account);
            AtomicFile.WriteJson(_capturePath, accounts, CompanionJsonContext.Default.ListCompanionAccount, privateMode: true);
        }
    }

    private static List<CompanionRole> ReadCapturedRoles(CompanionAccount account)
        => account.Roles.Data is { } old ? JsonSerializer.Deserialize(old, CompanionJsonContext.Default.ListCompanionRole)
            ?? throw new JsonException("机体列表缺失") : [];

    private static CompanionRole FromPunishFrame(PunishFrame frame)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(frame.BodyName);
        return new(frame.BodyId.ToString(CultureInfo.InvariantCulture), frame.BodyName, frame.Level, null, frame.Element,
            HttpsUrl(frame.IconUrl), null, null, null, null, null,
            Project(JsonSerializer.SerializeToElement(frame, CompanionCaptureJsonContext.Default.PunishFrame)));
    }

    private static void EnsureIdentity(string account, string server, string player, string? actualAccount, string? actualServer, string? actualPlayer)
    {
        if ((actualAccount is not null && account != actualAccount) || (actualServer is not null && server != actualServer)
            || (actualPlayer is not null && player != actualPlayer))
            throw new ArgumentException("响应身份与请求账号不一致，不能保存同步快照");
    }
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
[System.Text.Json.Serialization.JsonSerializable(typeof(PunishCharacter))]
[System.Text.Json.Serialization.JsonSerializable(typeof(PunishFrame))]
[System.Text.Json.Serialization.JsonSerializable(typeof(PunishBattleRecord))]
internal sealed partial class CompanionCaptureJsonContext : System.Text.Json.Serialization.JsonSerializerContext;

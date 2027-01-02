using System.Globalization;
using System.Text.Json;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Gacha;
using McKuro.Core.Models.Companion;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Gacha;
using McKuro.Core.Services.Settings;
using Microsoft.Data.Sqlite;

namespace McKuro.Core.Services.Companion;

/// <summary>导出明确许可的游戏数据。读取现有缓存，不调用账号接口，也不修改现有数据库。</summary>
public sealed partial class CompanionSnapshotService
{
    private readonly AppDatabase _database;
    private readonly string _capturePath;
    private readonly object _captureGate = new();
    private readonly ISettingsService? _settings;

    public CompanionSnapshotService(AppDatabase database, string dataDirectory, ISettingsService? settings = null)
    {
        _database = database;
        _capturePath = Path.Combine(dataDirectory, "companion-data.json");
        _settings = settings;
    }

    public CompanionSnapshot GetSnapshot(string? gameId = null, string? accountKey = null,
        bool respectEnabledGames = false, IReadOnlyDictionary<CardPoolType, HashSet<int>>? upIds = null)
    {
        if (gameId is not null and not "waves" and not "punish")
            throw new ArgumentOutOfRangeException(nameof(gameId), "游戏必须是 waves 或 punish");
        bool wavesEnabled = !respectEnabledGames || _settings?.Current.IsGameEnabled(KuroGame.Waves) != false;
        bool punishEnabled = !respectEnabledGames || _settings?.Current.IsGameEnabled(KuroGame.Punish) != false;
        var accounts = new List<CompanionAccount>();
        lock (_captureGate)
        {
            var captured = ReadCaptured();
            // 保留捕获文件中的账号顺序；角色缓存与本地记录会归并到同一游戏角色所属的账号。
            accounts.AddRange(captured.Where(a =>
                a.Key.StartsWith("waves:", StringComparison.Ordinal) ? wavesEnabled
                : a.Key.StartsWith("punish:", StringComparison.Ordinal) ? punishEnabled : false));
            List<(string Owner, string Player)> roleOwners = [];
            _database.Execute(connection =>
            {
                if (wavesEnabled)
                {
                    roleOwners = ReadRoles(connection, accounts);
                    MergeWavesAliases(accounts, roleOwners);
                }
                ReadPlayerData(connection, accounts, wavesEnabled, punishEnabled, upIds);
            });
        }
        var games = new List<CompanionGame>();
        foreach (var (id, name) in new[] { ("waves", "鸣潮"), ("punish", "战双帕弥什") })
        {
            if (id == "waves" && !wavesEnabled) continue;
            if (id == "punish" && !punishEnabled) continue;
            if (gameId is not null && id != gameId) continue;
            games.Add(new(id, name, accounts.Where(a => a.Key.StartsWith(id + ":", StringComparison.Ordinal)
                && (accountKey is null || a.Key == accountKey)).OrderBy(a => a.Key, StringComparer.Ordinal).ToList()));
        }
        return new(1, DateTimeOffset.UtcNow, games);
    }

    public async Task<string> SerializePhoneSnapshotAsync(IUpPoolProvider? upPools = null, CancellationToken ct = default)
    {
        IReadOnlyDictionary<CardPoolType, HashSet<int>>? upIds = null;
        if (upPools is not null)
        {
            // UP 判定依赖第三方卡池接口；超时或失败时照常导出，仅把 UP/歪标为不可判定。
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            try
            {
                upIds = await upPools.GetUpIdsAsync(timeout.Token).ConfigureAwait(false);
                if (upIds.Count == 0) upIds = null;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                upIds = null;
            }
        }
        return SerializeSnapshot(null, null, respectEnabledGames: true, upIds: upIds);
    }

    public string SerializeSnapshot(string? gameId = null, string? accountKey = null,
        bool respectEnabledGames = false, IReadOnlyDictionary<CardPoolType, HashSet<int>>? upIds = null)
        => JsonSerializer.Serialize(GetSnapshot(gameId, accountKey, respectEnabledGames, upIds), CompanionJsonContext.Default.CompanionSnapshot);

    public string SerializeAgentSnapshot(string? gameId, string? accountKey)
    {
        var snapshot = GetSnapshot(gameId, accountKey);
        if (accountKey is null && snapshot.Games.Sum(g => g.Accounts.Count) > 1)
        {
            var select = CompanionSection.Missing("有多个账号，请选择游戏和 accountKey 后再读取详情");
            foreach (var account in snapshot.Games.SelectMany(g => g.Accounts))
                account.Roles = account.Daily = account.Challenges = account.Gacha = account.PlayTime = select;
        }
        return JsonSerializer.Serialize(snapshot, CompanionJsonContext.Default.CompanionSnapshot);
    }

    public static CompanionCapabilities GetCapabilities() => new(1, ["waves", "punish"],
        ["roles", "daily", "challenges", "gacha", "playTime"], true, false,
        ["只读桌面已有数据，手机不登录库街区；缺失数据需先在桌面同步对应页面",
         "generatedAt 仅表示导出时间；数据新鲜度应读取每个 section.capturedAt",
         "鸣潮角色缓存会合并旧详情，角色缓存更新时间不代表每件装备刚刚刷新",
         "历史缓存可能缺少服务器标识，无法确定账号归属的数据不会自动合并",
         "抽卡与游玩数据为已导入或已记录的范围，不代表完整账号历史",
         "未保存材料库存、实时活动规则或当前版本攻略；需要额外提供或联网核实"]);

    public static string SerializeCapabilities()
        => JsonSerializer.Serialize(GetCapabilities(), CompanionJsonContext.Default.CompanionCapabilities);

    public static string AccountKey(string gameId, string accountId, string playerId, string? serverId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
        return gameId switch
        {
            "waves" when !string.IsNullOrWhiteSpace(serverId) => $"waves:{Uri.EscapeDataString(accountId)}:{Uri.EscapeDataString(serverId)}:{Uri.EscapeDataString(playerId)}",
            "waves" => $"waves:{Uri.EscapeDataString(accountId)}:{Uri.EscapeDataString(playerId)}",
            "punish" when !string.IsNullOrWhiteSpace(serverId) => $"punish:{Uri.EscapeDataString(accountId)}:{Uri.EscapeDataString(serverId)}:{Uri.EscapeDataString(playerId)}",
            _ => throw new ArgumentException("战双账号需要服务器标识，游戏标识必须有效", nameof(gameId)),
        };
    }

    private List<CompanionAccount> ReadCaptured()
    {
        if (!File.Exists(_capturePath)) return [];
        return JsonSerializer.Deserialize(File.ReadAllText(_capturePath), CompanionJsonContext.Default.ListCompanionAccount)
            ?? throw new JsonException("已保存的手机同步数据为空");
    }

    private static List<(string Owner, string Player)> ReadRoles(SqliteConnection connection, List<CompanionAccount> accounts)
    {
        var rows = new List<(string Owner, string Player, CompanionSection Section)>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT account_id, player_id, json, update_time FROM role_cache ORDER BY account_id, player_id";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var owner = reader.GetString(0);
            var player = reader.GetString(1);
            using var document = JsonDocument.Parse(reader.GetString(2));
            var roles = document.RootElement.EnumerateArray().Select(ReadWavesRole).ToList();
            rows.Add((owner, player, CompanionSection.Available(JsonSerializer.SerializeToElement(roles, CompanionJsonContext.Default.ListCompanionRole),
                ParseTimestamp(reader.GetString(3)), "desktop-cache/role_cache", "列表可能合并此前已读取的装备与技能详情，各详情的单独更新时间未保存")));
        }
        foreach (var (owner, player, section) in rows)
        {
            var key = owner.Length == 0 ? "waves:legacy:" + Uri.EscapeDataString(player) : AccountKey("waves", owner, player);
            var sameKey = accounts.FindIndex(a => a.Key == key);
            if (sameKey >= 0)
            {
                accounts[sameKey] = accounts[sameKey] with { Roles = section };
                continue;
            }
            // 旧版缓存没有记录库街区账号（account_id 为空），只在唯一同角色别名且无其他已知所有者时归并。
            if (owner.Length == 0 && !rows.Any(r => r.Player == player && r.Owner.Length > 0))
            {
                var legacyAliases = accounts
                    .Where(a => a.Roles.Data is null && IsLocalLauncherAlias(a.Key) && SamePlayerKey(a.Key, player))
                    .ToList();
                if (legacyAliases.Count == 1)
                {
                    var legacyIndex = accounts.IndexOf(legacyAliases[0]);
                    accounts[legacyIndex] = legacyAliases[0] with { Roles = section };
                    continue;
                }
            }
            accounts.Add(new CompanionAccount(key, player, null, null) { Roles = section });
        }
        return rows.Select(r => (r.Owner, r.Player)).ToList();
    }

    // 本地启动器读取每日数据时只知道启动器账号（local:*），而库街区角色缓存归属库街区账号。
    // 当 role_cache 只记录了一个库街区所有者、且本地捕获里只有一个同角色别名时，两者可确认指向同一游戏角色；
    // 把它并回角色账号，避免手机出现重复账号。存在多个所有者或多个别名时保持隔离。
    private static void MergeWavesAliases(List<CompanionAccount> accounts, List<(string Owner, string Player)> roleOwners)
    {
        foreach (var group in roleOwners.Where(r => r.Owner.Length > 0).GroupBy(r => r.Player))
        {
            var owners = group.Select(r => r.Owner).Distinct(StringComparer.Ordinal).ToList();
            if (owners.Count != 1) continue;
            var canonicalKey = AccountKey("waves", owners[0], group.Key);
            var targetIndex = accounts.FindIndex(a => a.Key == canonicalKey);
            if (targetIndex < 0) continue;
            var aliases = accounts.Select((account, index) => (account, index))
                .Where(x => x.account.Key != canonicalKey && SamePlayerKey(x.account.Key, group.Key) && IsLocalLauncherAlias(x.account.Key))
                .ToList();
            if (aliases.Count != 1) continue;
            var alias = aliases[0].account;
            var target = accounts[targetIndex];
            accounts[targetIndex] = target with
            {
                Name = string.IsNullOrWhiteSpace(target.Name) ? alias.Name : target.Name,
                ServerId = target.ServerId ?? alias.ServerId,
                Daily = target.Daily.Data is null && alias.Daily.Data is not null
                    || alias.Daily.Data is not null && target.Daily.CapturedAt is { } current && alias.Daily.CapturedAt is { } incoming && incoming > current
                    ? alias.Daily
                    : target.Daily,
            };
            accounts.RemoveAll(a => a.Key == alias.Key);
        }
    }

    private static bool SamePlayerKey(string key, string player)
        => key.StartsWith("waves:", StringComparison.Ordinal)
            && key.EndsWith(":" + Uri.EscapeDataString(player), StringComparison.Ordinal);

    private static bool IsLocalLauncherAlias(string key)
        => key.StartsWith("waves:local%3A", StringComparison.Ordinal)
            || key.StartsWith("waves:local:", StringComparison.Ordinal)
            || key.StartsWith("waves:legacy:", StringComparison.Ordinal);

    private static bool IsWavesLibraryAccount(CompanionAccount account)
    {
        if (!account.Key.StartsWith("waves:", StringComparison.Ordinal)) return false;
        var parts = account.Key.Split(':');
        return parts.Length == 3 && parts[1] != "player" && !IsLocalLauncherAlias(account.Key)
            && parts[1].Length > 0 && parts[1] != "legacy";
    }

    private static void ReadPlayerData(SqliteConnection connection, List<CompanionAccount> accounts,
        bool wavesEnabled, bool punishEnabled, IReadOnlyDictionary<CardPoolType, HashSet<int>>? upIds)
    {
        var players = new List<(string Game, string Player)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT 'waves', player_id FROM players UNION SELECT 'waves', player_id FROM gacha_records UNION SELECT game, role_id FROM game_time UNION SELECT 'waves', role_id FROM new_tower_history";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var game = reader.GetString(0);
                var enabled = game == "waves" ? wavesEnabled : game == "punish" && punishEnabled;
                if (enabled && reader.GetString(1).Length > 0)
                    players.Add((game, reader.GetString(1)));
            }
        }
        foreach (var (game, player) in players)
        {
            var matching = accounts.Select((account, index) => (account, index)).Where(x => x.account.Key.StartsWith(game + ":", StringComparison.Ordinal)
                && (game == "waves" ? x.account.PlayerId == player : x.account.ServerId + ":" + x.account.PlayerId == player)).ToList();
            CompanionAccount account;
            int index;
            var linked = false;
            if (matching.Count == 1)
            {
                account = matching[0].account;
                index = matching[0].index;
                linked = true;
            }
            else if (game == "waves" && matching.Count(x => IsWavesLibraryAccount(x.account)) == 1)
            {
                var canonical = matching.Single(x => IsWavesLibraryAccount(x.account));
                account = canonical.account;
                index = canonical.index;
                linked = true;
            }
            else
            {
                var key = game + ":player:" + Uri.EscapeDataString(player);
                index = accounts.FindIndex(a => a.Key == key);
                if (index < 0)
                {
                    account = new(key, player, null, "本地记录（未关联账号）");
                    accounts.Add(account);
                    index = accounts.Count - 1;
                }
                else account = accounts[index];
            }
            // 已确认归属的旧版「本地记录（未关联账号）」只是同一角色 UID 的过期副本，快照里不再重复列出；
            // 捕获文件本身保持原样不改写。若所有数据只属于未能确认归属的本地 UID，仍保留独立记录。
            if (linked && game == "waves")
            {
                var staleKey = game + ":player:" + Uri.EscapeDataString(player);
                if (staleKey != account.Key) accounts.RemoveAll(a => a.Key == staleKey);
                if (index >= accounts.Count || accounts[index].Key != account.Key) index = accounts.FindIndex(a => a.Key == account.Key);
            }
            // 仅有游戏 UID、没有明确库街区账号或本地账号的记录，可能是同一角色的未关联历史会话，
            // 不能把它写回一个仍在使用的账号。保留为独立记录并标注归属未确认。
            var unlinked = !linked;
            account = account with { PlayTime = ReadPlayTime(connection, game, player, unlinked) };
            if (game == "waves")
            {
                account = account with
                {
                    Gacha = ReadGacha(connection, player, unlinked, upIds),
                    Challenges = ReadTower(connection, player, account.Challenges, unlinked),
                };
            }
            accounts[index] = account;
        }
    }

    private static CompanionSection ReadPlayTime(SqliteConnection connection, string game, string player, bool unlinked)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*), SUM(duration_sec), MIN(start_time), MAX(end_time) FROM game_time WHERE game=$game AND role_id=$player";
        command.Parameters.AddWithValue("$game", game);
        command.Parameters.AddWithValue("$player", player);
        using var reader = command.ExecuteReader();
        reader.Read();
        if (reader.GetInt32(0) == 0) return CompanionSection.Missing("没有已记录的游玩会话");
        var data = new CompanionPlayTime(reader.GetInt32(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3));
        return CompanionSection.Available(JsonSerializer.SerializeToElement(data, CompanionJsonContext.Default.CompanionPlayTime),
            ParseTimestamp(data.LastSessionAt), "desktop-cache/game_time",
            unlinked ? "仅代表本启动器已记录的该角色 UID 的会话；未找到唯一关联账号，归属未确认" : "仅代表本启动器已记录的会话");
    }

    private static CompanionSection ReadGacha(SqliteConnection connection, string player, bool unlinked,
        IReadOnlyDictionary<CardPoolType, HashSet<int>>? upIds)
    {
        var records = new List<CompanionGachaRecord>();
        using (var command = connection.CreateCommand())
        {
            // 与桌面抽卡分析页 GachaRecordStore 口径一致：官方接口按新→旧返回，同秒内 id 倒序还原真实抽取顺序。
            // 导出的 records 保持新→旧（同秒按入库 id 正序），供「最近记录」按最新展示。
            command.CommandText = "SELECT card_pool_type, resource_id, quality_level, name, count, time FROM gacha_records WHERE player_id=$player ORDER BY time DESC, id ASC";
            command.Parameters.AddWithValue("$player", player);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                records.Add(new(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3),
                    reader.GetInt32(4), reader.GetString(5)));
        }
        using var timestampCommand = connection.CreateCommand();
        timestampCommand.CommandText = "SELECT last_sync_time FROM players WHERE player_id=$player";
        timestampCommand.Parameters.AddWithValue("$player", player);
        var timestamp = timestampCommand.ExecuteScalar() as string;
        if (records.Count == 0 && string.IsNullOrWhiteSpace(timestamp)) return CompanionSection.Missing("没有已同步的抽卡记录");

        // 导出顺序的倒序正好是真实抽序（time 升序、同秒 id 倒序），分析输入与回填共用同一顺序。
        var chron = records.Select((r, i) => (r, i)).OrderByDescending(x => x.i).ToList();
        var analysis = new GachaAnalysisService().Analyze(player,
            chron.Select(x => new GachaRecord
            {
                CardPoolType = x.r.PoolType.ToString(CultureInfo.InvariantCulture),
                StoredPoolType = (CardPoolType)x.r.PoolType,
                ResourceId = x.r.ResourceId,
                QualityLevel = x.r.Quality,
                Name = x.r.Name,
                Count = x.r.Count,
                Time = x.r.Time,
                PlayerId = player,
            }),
            upIds);
        var poolStats = analysis.Pools.ToDictionary(p => (int)p.PoolType);

        // 回填到导出记录：同一池内五星按真实抽序一一对应，普通抽不标抽数。
        var enriched = new CompanionGachaRecord[records.Count];
        foreach (var group in chron.GroupBy(x => x.r.PoolType))
        {
            if (poolStats.TryGetValue(group.Key, out var stats))
            {
                var fiveQueue = new Queue<(int Pulls, bool? Off)>();
                foreach (var entry in stats.FiveStarEntries)
                    fiveQueue.Enqueue((entry.Pity + 1, entry.IsOffBanner));
                foreach (var (r, idx) in group)
                {
                    if (r.Quality == 5 && fiveQueue.Count > 0)
                    {
                        var (pulls, off) = fiveQueue.Dequeue();
                        enriched[idx] = r with { Pulls = pulls, IsOffBanner = off };
                    }
                    else enriched[idx] = r;
                }
            }
            else
            {
                foreach (var (r, idx) in group) enriched[idx] = r;
            }
        }
        var pools = records.GroupBy(r => r.PoolType).Select(g => new CompanionGachaPool(g.Key, g.Sum(r => r.Count),
            g.Where(r => r.Quality == 5).Sum(r => r.Count), g.Where(r => r.Quality == 4).Sum(r => r.Count),
            poolStats.TryGetValue(g.Key, out var ps) ? ps.CurrentPity : null)).ToList();
        var data = new CompanionGacha(records.Sum(r => r.Count), records.Max(r => r.Time), pools, enriched.ToList());
        var lastTime = records.Max(r => r.Time) ?? "";
        var capturedAt = string.IsNullOrWhiteSpace(timestamp) ? ParseTimestamp(lastTime) : ParseTimestamp(timestamp);
        return CompanionSection.Available(JsonSerializer.SerializeToElement(data, CompanionJsonContext.Default.CompanionGacha),
            capturedAt, "desktop-cache/gacha_records",
            (unlinked ? "按角色 UID 查到抽卡记录；未找到唯一关联账号，归属未确认。" : "") +
            (timestamp is null ? "未保存导入时间，capturedAt 使用最后一条抽卡时间；记录可能不完整" : "仅代表已导入的记录范围，不推断完整历史或未来出货"));
    }

    private static CompanionSection ReadTower(SqliteConnection connection, string player, CompanionSection captured, bool unlinked)
    {
        var records = new List<CompanionChallenge>();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT end_time, json, update_time FROM new_tower_history WHERE role_id=$player ORDER BY end_time DESC";
        command.Parameters.AddWithValue("$player", player);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            using var document = JsonDocument.Parse(reader.GetString(1));
            records.Add(new("newTower", reader.GetInt64(0), ParseTimestamp(reader.GetString(2)), Project(document.RootElement)));
        }
        if (records.Count == 0) return captured;
        if (captured.Data is { } data)
            records.InsertRange(0, JsonSerializer.Deserialize(data, CompanionJsonContext.Default.ListCompanionChallenge)
                ?? throw new JsonException("挑战列表缺失"));
        return CompanionSection.Available(JsonSerializer.SerializeToElement(records, CompanionJsonContext.Default.ListCompanionChallenge),
            records.Max(r => r.CapturedAt), "desktop-cache/waves-challenge",
            (unlinked ? "按角色 UID 查到挑战记录；未找到唯一关联账号，归属未确认。" : "") + "终焉矩阵为历史快照，各模式按各自的采集时间查看");
    }

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal);
}

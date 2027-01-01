using System.Globalization;
using System.Text.Json;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Companion;
using Microsoft.Data.Sqlite;

namespace McKuro.Core.Services.Companion;

/// <summary>导出明确许可的游戏数据。读取现有缓存，不调用账号接口，也不修改现有数据库。</summary>
public sealed partial class CompanionSnapshotService
{
    private readonly AppDatabase _database;
    private readonly string _capturePath;
    private readonly object _captureGate = new();

    public CompanionSnapshotService(AppDatabase database, string dataDirectory)
    {
        _database = database;
        _capturePath = Path.Combine(dataDirectory, "companion-data.json");
    }

    public CompanionSnapshot GetSnapshot(string? gameId = null, string? accountKey = null)
    {
        if (gameId is not null and not "waves" and not "punish")
            throw new ArgumentOutOfRangeException(nameof(gameId), "游戏必须是 waves 或 punish");
        List<CompanionAccount> captured;
        lock (_captureGate) captured = ReadCaptured();
        var accounts = captured.ToDictionary(a => a.Key, StringComparer.Ordinal);
        _database.Execute(connection =>
        {
            ReadRoles(connection, accounts);
            ReadPlayerData(connection, accounts);
        });
        var games = new List<CompanionGame>();
        foreach (var (id, name) in new[] { ("waves", "鸣潮"), ("punish", "战双帕弥什") })
        {
            if (gameId is not null && id != gameId) continue;
            games.Add(new(id, name, accounts.Values.Where(a => a.Key.StartsWith(id + ":", StringComparison.Ordinal)
                && (accountKey is null || a.Key == accountKey)).OrderBy(a => a.Key, StringComparer.Ordinal).ToList()));
        }
        return new(1, DateTimeOffset.UtcNow, games);
    }

    public string SerializeSnapshot(string? gameId = null, string? accountKey = null)
        => JsonSerializer.Serialize(GetSnapshot(gameId, accountKey), CompanionJsonContext.Default.CompanionSnapshot);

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

    private static void ReadRoles(SqliteConnection connection, Dictionary<string, CompanionAccount> accounts)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT account_id, player_id, json, update_time FROM role_cache ORDER BY account_id, player_id";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var owner = reader.GetString(0);
            var player = reader.GetString(1);
            var key = owner.Length == 0 ? "waves:legacy:" + Uri.EscapeDataString(player) : AccountKey("waves", owner, player);
            if (!accounts.TryGetValue(key, out var account)) accounts.Add(key, account = new(key, player, null, null));
            using var document = JsonDocument.Parse(reader.GetString(2));
            var roles = document.RootElement.EnumerateArray().Select(ReadWavesRole).ToList();
            account.Roles = CompanionSection.Available(JsonSerializer.SerializeToElement(roles, CompanionJsonContext.Default.ListCompanionRole),
                ParseTimestamp(reader.GetString(3)), "desktop-cache/role_cache", "列表可能合并此前已读取的装备与技能详情，各详情的单独更新时间未保存");
        }
    }

    private static void ReadPlayerData(SqliteConnection connection, Dictionary<string, CompanionAccount> accounts)
    {
        var players = new List<(string Game, string Player)>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT 'waves', player_id FROM players UNION SELECT 'waves', player_id FROM gacha_records UNION SELECT game, role_id FROM game_time UNION SELECT 'waves', role_id FROM new_tower_history";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                if (reader.GetString(0) is "waves" or "punish" && reader.GetString(1).Length > 0)
                    players.Add((reader.GetString(0), reader.GetString(1)));
        }
        foreach (var (game, player) in players)
        {
            var matching = accounts.Values.Where(a => a.Key.StartsWith(game + ":", StringComparison.Ordinal)
                && (game == "waves" ? a.PlayerId == player : a.ServerId + ":" + a.PlayerId == player)).ToArray();
            CompanionAccount account;
            if (matching.Length == 1) account = matching[0];
            else
            {
                var key = game + ":player:" + Uri.EscapeDataString(player);
                if (!accounts.TryGetValue(key, out account!))
                {
                    account = new(key, player, null, "本地记录（未关联账号）");
                    accounts.Add(key, account);
                }
            }
            account.PlayTime = ReadPlayTime(connection, game, player);
            if (game == "waves")
            {
                account.Gacha = ReadGacha(connection, player);
                account.Challenges = ReadTower(connection, player, account.Challenges);
            }
        }
    }

    private static CompanionSection ReadPlayTime(SqliteConnection connection, string game, string player)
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
            ParseTimestamp(data.LastSessionAt), "desktop-cache/game_time", "仅代表本启动器已记录的会话");
    }

    private static CompanionSection ReadGacha(SqliteConnection connection, string player)
    {
        var records = new List<CompanionGachaRecord>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT card_pool_type, resource_id, quality_level, name, count, time FROM gacha_records WHERE player_id=$player ORDER BY time, id";
            command.Parameters.AddWithValue("$player", player);
            using var reader = command.ExecuteReader();
            while (reader.Read()) records.Add(new(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3), reader.GetInt32(4), reader.GetString(5)));
        }
        using var timestampCommand = connection.CreateCommand();
        timestampCommand.CommandText = "SELECT last_sync_time FROM players WHERE player_id=$player";
        timestampCommand.Parameters.AddWithValue("$player", player);
        var timestamp = timestampCommand.ExecuteScalar() as string;
        if (records.Count == 0 && string.IsNullOrWhiteSpace(timestamp)) return CompanionSection.Missing("没有已同步的抽卡记录");
        var pools = records.GroupBy(r => r.PoolType).Select(g => new CompanionGachaPool(g.Key, g.Sum(r => r.Count),
            g.Where(r => r.Quality == 5).Sum(r => r.Count), g.Where(r => r.Quality == 4).Sum(r => r.Count))).ToList();
        var data = new CompanionGacha(records.Sum(r => r.Count), records.LastOrDefault()?.Time, pools, records);
        var capturedAt = string.IsNullOrWhiteSpace(timestamp) ? ParseTimestamp(records[^1].Time) : ParseTimestamp(timestamp);
        return CompanionSection.Available(JsonSerializer.SerializeToElement(data, CompanionJsonContext.Default.CompanionGacha),
            capturedAt, "desktop-cache/gacha_records", timestamp is null ? "未保存导入时间，capturedAt 使用最后一条抽卡时间；记录可能不完整" : "仅代表已导入的记录范围，不推断完整历史或未来出货");
    }

    private static CompanionSection ReadTower(SqliteConnection connection, string player, CompanionSection captured)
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
            records.Max(r => r.CapturedAt), "desktop-cache/waves-challenge", "终焉矩阵为历史快照，各模式按各自的采集时间查看");
    }

    private static DateTimeOffset ParseTimestamp(string value)
        => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal);
}

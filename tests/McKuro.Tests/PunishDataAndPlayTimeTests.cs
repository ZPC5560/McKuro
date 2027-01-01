using System.Net;
using System.Text;
using System.Text.Json;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Settings;
using McKuro.Core.Services.User;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

public sealed class PunishDataAndPlayTimeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mckuro-pgr-tests-" + Guid.NewGuid().ToString("N"));

    public PunishDataAndPlayTimeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public async Task LocalPunish_ReadsChannelCacheAndQueriesHaruEndpoints_WithExactRoleMatch()
    {
        var roaming = Path.Combine(_dir, "Roaming");
        var cacheDir = Path.Combine(roaming, "KR_G148", "A1393");
        Directory.CreateDirectory(cacheDir);
        var oauth = "oauth-pgr-123";
        var obfuscated = LocalGameDailyDataService.XorDecrypt(oauth, 5);
        await File.WriteAllTextAsync(Path.Combine(cacheDir, "KRSDKUserLauncherCache.json"),
            $"[{{\"id\":526781653,\"oauthCode\":\"{obfuscated}\",\"username\":\"U123\",\"phone\":\"13800001111\"}}]");

        var urls = new List<string>();
        var bodies = new List<string>();
        var handler = new DelegateHandler(async (req, ct) =>
        {
            urls.Add(req.RequestUri!.ToString());
            var body = await req.Content!.ReadAsStringAsync(ct);
            bodies.Add(body);
            if (req.RequestUri.AbsolutePath.EndsWith("queryPlayerInfo"))
            {
                var p1 = JsonSerializer.Serialize(new { playerId = 46218962L, playerName = "星火指挥官", playerLevel = 120, serverId = 1000 });
                var p2 = JsonSerializer.Serialize(new { playerId = 7711L, playerName = "信标指挥官", playerLevel = 95, serverId = 1002 });
                var outer = $"{{\"code\":0,\"data\":{{\"1000\":{JsonSerializer.Serialize(p1)},\"1002\":{JsonSerializer.Serialize(p2)}}}}}";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(outer) };
            }
            // queryRole: 故意在字典里放两条，第一条是其他角色，验证不能盲取 Values.First。
            var wrong = JsonSerializer.Serialize(new { roleId = 9999L, playerName = "错误角色", actionPoint = 1, actionPointTotal = 240 });
            var right = JsonSerializer.Serialize(new
            {
                roleId = 7711L, playerName = "信标指挥官", playerLevel = 95,
                actionPoint = 222, actionPointTotal = 240, actionPointNextExpiredTime = 1719509303000L,
                dormQuestUnlocked = true, dormQuestAchievedCount = 7,
                activenessUnlocked = true, activeness = 80, activenessTotal = 100,
                bossSingleUnlocked = true, bossSingleRewardCount = 3, bossSingleRewardCountTotal = 3,
                arenaUnlocked = true, arenaRewardCount = 450, arenaRewardCountTotal = 600,
            });
            var payload = $"{{\"code\":0,\"data\":{{\"other\":{JsonSerializer.Serialize(wrong)},\"7711\":{JsonSerializer.Serialize(right)}}}}}";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) };
        });
        using var http = new HttpClient(handler);
        var settings = new SettingsService(_dir, NullLogger<SettingsService>.Instance);
        settings.Current.ForGame(KuroGame.Punish).SdkPkgId = "A1508"; // 自定义包号不覆盖预设枚举，且仍能找到 A1393
        var svc = new LocalPunishDailyService(http, settings, roamingRoot: roaming);

        var players = await svc.GetPlayersAsync();
        Assert.Equal(2, players.Count);
        Assert.Equal("526781653", players[0].KuroUid);
        Assert.Equal("46218962", players[0].RoleId);
        Assert.StartsWith("G148:A1393:", players[0].BindKey);
        Assert.True(await svc.HasCredentialAsync("526781653"));
        Assert.False(await svc.HasCredentialAsync("999999"));

        var target = players.Single(p => p.RoleId == "7711");
        var daily = await svc.GetDailyDataForAsync(target.BindKey);
        Assert.NotNull(daily);
        Assert.Equal("7711", daily!.RoleId);
        Assert.Equal("信标指挥官", daily.RoleName);
        Assert.Equal(222, daily.ActionPoint);
        Assert.Equal(80, daily.Activeness);
        Assert.Equal(7, daily.DormQuestAchievedCount);
        Assert.Equal(450, daily.ArenaRewardCount);

        Assert.Contains(urls, u => u.StartsWith("https://pc-launcher-sdk-haru-api.kurogames.com/game/queryPlayerInfo"));
        Assert.Contains(urls, u => u.StartsWith("https://pc-launcher-sdk-haru-api.kurogames.com/game/queryRole"));
        Assert.Contains(bodies, b => b.Contains("oauth-pgr-123") && b.Contains("\"playerId\":\"7711\""));
    }

    [Fact]
    public async Task Daily_RejectsConflictingRoleOrRegionAndMissingSerum_ButAcceptsRealZero()
    {
        var cache = Directory.CreateDirectory(Path.Combine(_dir, "KR_G148", "A1393"));
        await File.WriteAllTextAsync(Path.Combine(cache.FullName, "KRSDKUserLauncherCache.json"),
            """[{"id":71,"oauthCode":"test-only"}]""");
        var rows = new Queue<string>([
            """{"code":0,"data":{"42":"{\"roleId\":88,\"actionPoint\":1,\"actionPointTotal\":240}"}}""",
            """{"code":0,"data":{"信标服":"{\"roleId\":42,\"actionPoint\":1,\"actionPointTotal\":240}"}}""",
            """{"code":0,"data":{"星火服":"{\"roleId\":42,\"actionPointTotal\":240}"}}""",
            """{"code":0,"data":{"星火服":"{\"roleId\":42,\"actionPoint\":0,\"actionPointTotal\":240,\"activenessUnlocked\":true,\"actionPointFullTime\":1893456000000,\"arenaEndTime\":1893456000}"}}"""
        ]);
        using var http = new HttpClient(new DelegateHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(rows.Dequeue()) })));
        var sdk = new LocalPunishDailyService(http, roamingRoot: _dir);
        const string binding = "G148:A1393:71|42|星火服";
        for (var i = 0; i < 3; i++) Assert.Null(await sdk.GetDailyDataForAsync(binding));
        var actual = await sdk.GetDailyDataForAsync(binding);
        Assert.NotNull(actual);
        Assert.Equal(0, actual.ActionPoint);
        Assert.Null(actual.Activeness);
        Assert.Equal(1893456000, actual.ActionPointFullTimeSec);
        Assert.Equal(1893456000, actual.ArenaEndTimeSec);
    }

    [Theory]
    [InlineData("G148", "1002", "42")]
    [InlineData("G148", "1000", "13")]
    [InlineData("G143", "1000", "42")]
    public async Task Daily_ExpiredLoginNeverUsesUnrelatedLocalPlayer(string gameId, string serverId, string roleId)
    {
        var settings = new SettingsService(_dir);
        settings.Current.PunishSelectedCommanderId = "710|1000|42";
        var account = new KuroAccount { UserId = "710", Token = "fixture" };
        var player = new LocalPunishPlayer { ChannelGameId = gameId, PkgId = "A1393", KuroUid = "71",
            ServerId = serverId, RoleId = roleId, Region = "星火服" };
        var requests = new List<string>();
        using var http = new HttpClient(new DelegateHandler((r, _) =>
        {
            requests.Add(r.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"code":220,"success":false}""")
            });
        }));
        var commands = new PunishCommanderService(new KuroClient(http), settings);
        var sdk = new LocalPunishDailyService(http, settings, roamingRoot: _dir);
        var cache = Directory.CreateDirectory(Path.Combine(_dir, "KR_G148", "A1393"));
        await File.WriteAllTextAsync(Path.Combine(cache.FullName, "KRSDKUserLauncherCache.json"),
            """[{"id":71,"oauthCode":"test-only"}]""");
        Assert.Null(await commands.GetDailyAsync(account, sdk, players: [player]));
        Assert.Equal("/gamer/role/list", Assert.Single(requests));
    }

    [Fact]
    public async Task AccountIsolation_NoVerifiedCommanderCannotAdoptAnUnrelatedSdkUser()
    {
        var settings = new SettingsService(_dir);
        var cache = Directory.CreateDirectory(Path.Combine(_dir, "KR_G148", "A1393"));
        await File.WriteAllTextAsync(Path.Combine(cache.FullName, "KRSDKUserLauncherCache.json"),
            """[{"id":71,"oauthCode":"test-only"}]""");
        var requests = new List<string>();
        using var http = new HttpClient(new DelegateHandler((request, _) =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"code":220,"success":false}"""),
            });
        }));
        var commands = new PunishCommanderService(new KuroClient(http), settings);
        var sdk = new LocalPunishDailyService(http, settings, roamingRoot: _dir);
        var account = new KuroAccount { UserId = "other-owner", Token = "fixture" };
        var player = new LocalPunishPlayer { ChannelGameId = "G148", PkgId = "A1393", KuroUid = "71",
            ServerId = "1000", RoleId = "42", Region = "星火服" };
        Assert.Null(await commands.GetDailyAsync(account, sdk, commanders: [], players: [player]));
        Assert.Null(await commands.GetDailyAsync(null, sdk, players: [player, new LocalPunishPlayer
        {
            ChannelGameId = "G148", PkgId = "A1393", KuroUid = "72", ServerId = "1002", RoleId = "42", Region = "乙服",
        }]));
        Assert.Empty(requests);
    }

    [Fact]
    public async Task LocalPunish_GlobalChannelUsesDotNetSdkEndpoint()
    {
        var roaming = Path.Combine(_dir, "GlobalRoaming");
        var dir = Path.Combine(roaming, "KR_G143", "A1728");
        Directory.CreateDirectory(dir);
        var oauth = LocalGameDailyDataService.XorDecrypt("gl-oauth", 5);
        await File.WriteAllTextAsync(Path.Combine(dir, "KRSDKUserLauncherCache.json"),
            $"[{{\"id\":88,\"oauthCode\":\"{oauth}\"}}]");
        var seen = new List<string>();
        using var http = new HttpClient(new DelegateHandler((req, _) =>
        {
            seen.Add(req.RequestUri!.Host);
            var json = req.RequestUri.AbsolutePath.EndsWith("queryPlayerInfo")
                ? """{"code":0,"data":{"NA":"{\"playerId\":501,\"playerName\":\"NA\",\"playerLevel\":50,\"serverId\":1}"}}"""
                : """{"code":0,"data":{"501":"{\"roleId\":501,\"playerName\":\"NA\",\"playerLevel\":50,\"actionPoint\":240,\"actionPointTotal\":240}"}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }));
        var svc = new LocalPunishDailyService(http, roamingRoot: roaming);
        var players = await svc.GetPlayersAsync();
        var p = Assert.Single(players);
        Assert.Equal("501", p.RoleId);
        var data = await svc.GetDailyDataForAsync(p.BindKey);
        Assert.Equal(240, data!.ActionPoint);
        Assert.All(seen, h => Assert.Equal("pc-launcher-sdk-haru-api.kurogames.net", h));
    }

    [Fact]
    public async Task SignAllGames_SignsBothWavesAndPunish_AndSkipsForeignRoles()
    {
        var seenForms = new List<string>();
        var handler = new DelegateHandler(async (req, ct) =>
        {
            var body = await req.Content!.ReadAsStringAsync(ct);
            seenForms.Add(body);
            if (req.RequestUri!.AbsolutePath.EndsWith("/gamer/role/list"))
            {
                var json = body.Contains("gameId=3")
                    ? """{"code":200,"success":true,"data":[{"gameId":3,"userId":"42","serverId":"s3","roleId":"r3"}]}"""
                    : """{"code":200,"success":true,"data":[{"gameId":2,"userId":"42","serverId":"1000","roleId":"r2"}, {"gameId":2,"userId":"999","serverId":"1000","roleId":"foreign"}]}""";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"code":0,"success":true}""") };
        });
        using var http = new HttpClient(handler);
        var settings = new SettingsService(_dir, NullLogger<SettingsService>.Instance);
        var accounts = new KuroAccountService(settings);
        var acc = new KuroAccount { UserId = "42", Token = "t", DeviceId = "d" };
        accounts.AddOrUpdate(acc);
        var client = new KuroClient(http);
        var summary = await new KuroSignService(client).SignAsync([(KuroGameType.Waves, acc), (KuroGameType.Punish, acc)]);

        Assert.Equal(2, summary.SuccessCount);
        Assert.Equal(0, summary.FailedCount);
        Assert.Equal(2, summary.TotalCount);
        Assert.Contains(seenForms, f => f.Contains("gameId=2") && f.Contains("roleId=r2") && f.Contains("serverId=1000"));
        Assert.DoesNotContain(seenForms, f => f.Contains("roleId=foreign"));
    }

    [Fact]
    public void GameTimeSchemaMigration_LegacyRowsBecomeWaves_AndPunishIsSeparated()
    {
        using (var db = new AppDatabase(_dir))
        {
            using var cmd = db.Connection.CreateCommand();
            cmd.CommandText = "INSERT INTO game_time (role_id, game_date, start_time, end_time, duration_sec) VALUES ('r1', $d, '2026-12-26T10:00:00.0000000', '2026-12-26T11:00:00.0000000', 3600)";
            cmd.Parameters.AddWithValue("$d", DateTime.Today.ToString("yyyy-MM-dd"));
            cmd.ExecuteNonQuery();
        }
        // 新建一个带 game 列但插入 legacy 默认值的库再验证过滤隔离
        using var db2 = new AppDatabase(_dir);
        var waves = new PlayTimeService(new GamePathResolver(() => null), db2).GetAnalysis();
        var punish = new PunishPlayTimeService(db2, new SettingsService(_dir), () => null).GetAnalysis();

        Assert.Equal(3600, waves.TotalSeconds); // 迁移列默认 'waves'
        Assert.Equal(0, punish.TotalSeconds);
    }

    [Fact]
    public void PunishPlayTime_ProcessSessionsAreIsolatedFromWavesAndSplitAcrossMidnight()
    {
        var now = new DateTime(2026, 12, 25, 23, 50, 0);
        var running = true;
        using var db = new AppDatabase(_dir);
        var settings = new SettingsService(_dir);
        settings.Current.PunishPlayTimeRoleKey = "1000:46218962";
        using var svc = new PunishPlayTimeService(db, settings, () => null,
            isProcessRunning: () => running, now: () => now);

        Assert.True(svc.SyncOnce()); // 23:50 开始
        now = new DateTime(2026, 12, 26, 0, 10, 0); // 跨到次日 00:10，仍运行
        Assert.True(svc.SyncOnce());

        running = false;
        Assert.False(svc.SyncOnce()); // 结束会话并落盘
        var pAnalysis = svc.GetAnalysis();
        Assert.Equal(1200, pAnalysis.TotalSeconds);
        var expectedToday = DateTime.Today == new DateTime(2026, 12, 26) ? 600 : 0;
        Assert.Equal(expectedToday, pAnalysis.TodaySeconds);
        Assert.True(pAnalysis.TotalSeconds > 0);
        Assert.Equal(0, new PlayTimeService(new GamePathResolver(() => null), db).GetAnalysis().TotalSeconds);
    }


    [Fact]
    public void PunishLogParser_ReadsRealUnityLogFormat_AndExcludesLongIdleGaps()
    {
        var sample = """
            <Debug> [2026/12/26 18:04:51.6921] XFramework.InitFramework
            =============================================================================================================
            <Debug> [2026/12/26 18:04:58.7025] LoadScene XGame
            <Debug> [2026/12/26 18:05:40.1000] EnterLobby
            <Debug> [2026/12/26 18:12:20.2915] OnLoginSucces cuid: 526781653 userName: U123A
            <Debug> [2026/12/26 18:30:00.0000] GameplayTick
            <Debug> [2026/12/26 20:30:00.0000] BackgroundWake
            <Debug> [2026/12/26 20:40:00.0000] QuitGame
            """;
        var sessions = PunishPlayTimeService.ParseLogText(sample);
        Assert.NotEmpty(sessions);
        var totalSec = sessions.Sum(s => s.DurationSec);
        // 第一段 18:04:51~18:30:00 有 <30min 间隔（7分20秒与17分39秒）算连续活动；到 20:30 隔 2 小时判空闲断开
        // 预期段：18:12:20~18:30:00 = 1060s（与前面 18:05:40 间隔 >120s 切分），以及 20:30:00~20:40:00 = 600s；排除中间 2h 空闲。
        Assert.Equal(1660, totalSec);
        Assert.DoesNotContain(sessions, s => s.StartTime.Hour == 20 && s.EndTime.Subtract(s.StartTime).TotalMinutes > 30);
    }
    [Fact]
    public void ImportHistoricalLogs_FromRealLocalLowFixtureFile_WritesOnlyPunishRows()
    {
        var logDir = Path.Combine(_dir, "LocalLow", "kurogame", "战双帕弥什", "log");
        Directory.CreateDirectory(logDir);
        File.WriteAllText(Path.Combine(logDir, "2026_12_24_10_00_00.log"), """
            <Debug> [2026/12/24 10:00:00.1000] Start
            <Debug> [2026/12/24 10:30:00.1000] Play
            <Debug> [2026/12/24 11:00:00.1000] End
            """, Encoding.UTF8);
        using var db = new AppDatabase(_dir);
        using var svc = new PunishPlayTimeService(db, new SettingsService(_dir), () => null, isProcessRunning: () => false);
        var n = svc.ImportHistoricalLogs(logDir);
        Assert.True(n > 0);
        Assert.True(svc.GetAnalysis().TotalSeconds >= 3590);
        Assert.Equal(0, new PlayTimeService(new GamePathResolver(() => null), db).GetAnalysis().TotalSeconds);
    }
    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => fn(request, cancellationToken);
    }
}

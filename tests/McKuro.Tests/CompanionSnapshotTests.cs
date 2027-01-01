using System.Text.Json;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Models.Tower;
using McKuro.Core.Models.User;
using McKuro.Core.Services.Companion;
using Microsoft.Data.Sqlite;

namespace McKuro.Tests;

public sealed class CompanionSnapshotTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("mckuro-companion-");
    private readonly AppDatabase _database;
    private readonly CompanionSnapshotService _service;

    public CompanionSnapshotTests()
    {
        _database = new(_directory.FullName);
        _service = new(_database, _directory.FullName);
    }

    public void Dispose()
    {
        SqliteConnection.ClearPool(_database.Connection);
        _database.Dispose();
        _directory.Delete(recursive: true);
    }

    [Fact]
    public void ExportAllowlist_RemovesCredentialsUnknownFieldsAndLocalPaths()
    {
        SeedRole("owner-a", "player-a", """
            [{"role":{"roleId":1301,"roleName":"测试共鸣者","level":80,"starLevel":5,"roleIconUrl":"C:\\private\\avatar.png","token":"secret-in-role"},
              "level":80,"token":"secret-top","deviceId":"secret-device","weaponData":{"level":70,"weapon":{"weaponName":"测试武器","weaponId":2101,"weaponIcon":"https://example.com/icon.png","oauthCode":"secret-nested"}},
              "skillList":[{"level":7,"skill":{"id":1,"name":"测试技能"}}],"AttributeIconPath":"C:\\private\\icon.png"}]
            """);
        var before = Changes();
        var json = _service.SerializeSnapshot();
        Assert.DoesNotContain("secret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("private", json, StringComparison.Ordinal);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, Changes());
        var account = Assert.Single(_service.GetSnapshot("waves").Games[0].Accounts);
        var role = account.Roles.Data!.Value[0];
        Assert.Equal("测试共鸣者", role.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, role.GetProperty("iconUrl").ValueKind);
        Assert.Equal(70, role.GetProperty("weapon").GetProperty("level").GetInt32());
        Assert.Equal(7, role.GetProperty("skills")[0].GetProperty("level").GetInt32());
        Assert.Equal("2026-01-02T03:04:05+00:00", account.Roles.CapturedAt!.Value.ToString("yyyy-MM-ddTHH:mm:sszzz"));
        Assert.Null(account.Daily.Data);
        Assert.Equal("unavailable", account.Daily.Status);
    }

    [Fact]
    public void AccountFilter_DoesNotFallBackToAnotherOwnersRoleCache()
    {
        SeedRole("owner-a", "shared-player", """[{"role":{"roleId":1,"roleName":"甲角色"}}]""");
        SeedRole("owner-b", "shared-player", """[{"role":{"roleId":2,"roleName":"乙角色"}}]""");
        var key = CompanionSnapshotService.AccountKey("waves", "owner-a", "shared-player");
        var snapshot = _service.GetSnapshot("waves", key);
        var account = Assert.Single(Assert.Single(snapshot.Games).Accounts);
        Assert.Equal("甲角色", account.Roles.Data!.Value[0].GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, account.Roles.Data.Value[0].GetProperty("level").ValueKind);
        Assert.Empty(_service.GetSnapshot("waves", "missing").Games[0].Accounts);
        Assert.Throws<ArgumentOutOfRangeException>(() => _service.GetSnapshot("unknown"));
    }

    [Fact]
    public void WavesChallenges_KeepCurrentModesSeparateFromMatrixHistoryAndOtherPlayers()
    {
        var tower = new TowerSeasonData
        {
            IsUnlock = true,
            DifficultyList = [new() { DifficultyName = "深境区", TowerAreaList = [new()
            {
                AreaName = "试验塔", Star = 0, MaxStar = 12,
                FloorList = [new() { Floor = 1, RoleList = [new() { RoleId = 1501 }] }],
            }] }],
        };
        var slash = new SlashData
        {
            DifficultyList = [new() { AllScore = 3200, ChallengeList = [new() { ChallengeName = "试炼", Score = 3200 }] }],
        };
        _service.CaptureWavesChallenges("owner", new(tower, null, slash, null, null, null, "", "player"));
        _service.CaptureWavesChallenges("other", new(tower, null, null, null, null, null, "failed", "player"));
        _database.UpsertNewTowerHistory("player", 100, """[{"modeId":0,"score":100}]""");
        _database.UpsertNewTowerHistory("other-player", 100, """[{"modeId":0,"score":200}]""");
        var accounts = _service.GetSnapshot("waves").Games[0].Accounts;
        var records = Assert.Single(accounts, x => x.PlayerId == "player").Challenges.Data!.Value;
        Assert.Equal(3, records.GetArrayLength());
        var area = records[0].GetProperty("details").GetProperty("difficultyList")[0].GetProperty("towerAreaList")[0];
        Assert.Equal("试验塔", area.GetProperty("areaName").GetString());
        Assert.Equal(0, area.GetProperty("star").GetInt32());
        Assert.Equal(1501, area.GetProperty("floorList")[0].GetProperty("roleList")[0].GetProperty("roleId").GetInt32());
        Assert.Equal(3200, records[1].GetProperty("details").GetProperty("difficultyList")[0].GetProperty("challengeList")[0].GetProperty("score").GetInt32());
        Assert.Equal("newTower", records[2].GetProperty("mode").GetString());
        Assert.Equal(1, Assert.Single(accounts, x => x.PlayerId == "other-player").Challenges.Data!.Value.GetArrayLength());
    }

    [Fact]
    public void PlayerOnlyHistory_IsNotAssignedWhenOwnerIsAmbiguous()
    {
        SeedRole("owner-a", "shared-player", """[{"role":{"roleId":1,"roleName":"甲角色"}}]""");
        SeedRole("owner-b", "shared-player", """[{"role":{"roleId":2,"roleName":"乙角色"}}]""");
        Execute("INSERT INTO gacha_records(player_id,card_pool_type,resource_id,quality_level,name,count,time) VALUES ('shared-player',1,10,5,'已记录物品',1,'2026-01-03T00:00:00Z')");
        var accounts = _service.GetSnapshot("waves").Games[0].Accounts;
        Assert.Equal(3, accounts.Count);
        Assert.All(accounts.Where(a => !a.Key.StartsWith("waves:player:", StringComparison.Ordinal)), a => Assert.Null(a.Gacha.Data));
        Assert.Equal(1, Assert.Single(accounts, a => a.Key.StartsWith("waves:player:", StringComparison.Ordinal)).Gacha.Data!.Value.GetProperty("totalPulls").GetInt32());
    }

    [Fact]
    public void AccountIsolation_AgentRequiresSelectionForSharedIdsButPairedPhoneKeepsSeparateSnapshots()
    {
        foreach (var (user, server, serum) in new[] { ("a", "1000", 11), ("b", "1000", 22), ("a", "1002", 33) })
        {
            _service.CapturePunishDaily(user, server, "42", new()
            {
                UserId = user, ServerId = server, RoleId = "42", RoleName = "同名", Serum = new() { Current = serum, Total = 240 },
            });
            _service.CapturePunishBuild(user, server, "42", "同名", new()
            {
                Character = new(new() { BodyId = 1, BodyName = "同名机体" },
                    new(new($"武器{serum}", null, null), null, null), null, null),
            });
            _service.CapturePunishChallenge(user, server, "42", "同名", PunishRecord.Area, new() { Process = serum });
        }
        _service.CaptureWavesDaily("a", new() { RoleId = "42", RoleName = "同名", EnergyData = new() { Cur = 44 } });
        using var index = JsonDocument.Parse(_service.SerializeAgentSnapshot("punish", null));
        var choices = index.RootElement.GetProperty("games")[0].GetProperty("accounts");
        Assert.Equal(3, choices.GetArrayLength());
        foreach (var account in choices.EnumerateArray())
            foreach (var section in new[] { "roles", "daily", "challenges", "gacha", "playTime" })
                Assert.Equal(JsonValueKind.Null, account.GetProperty(section).GetProperty("data").ValueKind);
        var key = CompanionSnapshotService.AccountKey("punish", "a", "42", "1002");
        using var selected = JsonDocument.Parse(_service.SerializeAgentSnapshot("punish", key));
        var choice = Assert.Single(selected.RootElement.GetProperty("games")[0].GetProperty("accounts").EnumerateArray());
        Assert.Equal(33, choice.GetProperty("daily").GetProperty("data").GetProperty("metrics")[0].GetProperty("current").GetInt32());
        Assert.Equal("武器33", choice.GetProperty("roles").GetProperty("data")[0].GetProperty("weapon").GetProperty("weapon").GetProperty("name").GetString());
        Assert.Equal(33, choice.GetProperty("challenges").GetProperty("data")[0].GetProperty("details").GetProperty("process").GetInt32());
        Assert.Empty(_service.GetSnapshot("waves", key).Games[0].Accounts);
        var phone = _service.GetSnapshot("punish").Games[0].Accounts;
        Assert.Equal(new[] { 11, 22, 33 }, phone.Select(a => a.Daily.Data!.Value.GetProperty("metrics")[0].GetProperty("current").GetInt32()).Order().ToArray());
    }

    [Fact]
    public void AccountIsolation_WavesLauncherIdentitiesDoNotShareDailyData()
    {
        foreach (var (user, server, energy) in new[] { ("a", "China", 10), ("b", "China", 20), ("a", "Japan", 30) })
            _service.CaptureLocalWavesDaily(new()
            {
                LauncherAccountId = user, ServerName = server, RoleId = "42", EnergyData = new() { Cur = energy },
            });
        var accounts = _service.GetSnapshot("waves").Games[0].Accounts;
        Assert.Equal(3, accounts.Count);
        Assert.Equal(3, accounts.Select(a => a.Key).Distinct().Count());
        Assert.Throws<ArgumentException>(() => _service.CaptureWavesDaily("21", new() { RoleId = "42", UserId = 22 }));
        Assert.Throws<ArgumentException>(() => _service.CaptureWavesDaily("21", new() { RoleId = "42", GameId = 2 }));
        Assert.Throws<ArgumentException>(() => _service.CapturePunishDaily("21", "1000", "42", new() { GameId = 3 }));
    }

    [Fact]
    public void CapturedDaily_PreservesTrueZeroAndPersistsAcrossServiceInstances()
    {
        _service.CaptureWavesDaily("owner-a", new RoleDailyData
        {
            RoleId = "player-a", RoleName = "测试玩家", EnergyData = new() { Cur = 0, Total = 240 },
        });
        var account = Assert.Single(new CompanionSnapshotService(_database, _directory.FullName).GetSnapshot("waves").Games[0].Accounts);
        Assert.Equal("available", account.Daily.Status);
        var metrics = account.Daily.Data!.Value.GetProperty("metrics");
        Assert.Equal(1, metrics.GetArrayLength());
        Assert.Equal(0, metrics[0].GetProperty("current").GetInt32());
        Assert.Equal(JsonValueKind.Null, account.Daily.Data.Value.GetProperty("level").ValueKind);
        Assert.Null(account.Roles.Data);
    }

    [Fact]
    public void Punish_SeparatesServersRejectsWrongIdentityAndRetainsLoadedBuild()
    {
        var body = new PunishFrame { BodyId = 1001, BodyName = "测试机体", Level = 80 };
        _service.CapturePunishBuild("owner", "1000", "player", "指挥官", new PunishBuild
        {
            UserId = "owner", ServerId = "1000", RoleId = "player", Show = true,
            Character = new(body, new(new("测试武器", null, 1), 2, null), null, [new("测试意识", null, 4)]),
        });
        _service.CapturePunishRoster("owner", "1000", "player", "指挥官", new PunishRoster
        {
            UserId = "owner", ServerId = "1000", RoleId = "player", CharacterList = [body],
        });
        _service.CapturePunishDaily("owner", "1002", "player", new PunishDailyData
        {
            UserId = "owner", ServerId = "1002", RoleId = "player", Serum = new() { Current = 1, Total = 240 },
        });
        Assert.Throws<ArgumentException>(() => _service.CapturePunishDaily("other", "1002", "player", new PunishDailyData { UserId = "owner" }));
        var accounts = _service.GetSnapshot("punish").Games[0].Accounts;
        Assert.Equal(2, accounts.Count);
        var first = Assert.Single(accounts, a => a.ServerId == "1000");
        Assert.Null(first.Daily.Data);
        Assert.Equal("测试武器", first.Roles.Data!.Value[0].GetProperty("weapon").GetProperty("weapon").GetProperty("name").GetString());
        Assert.Null(Assert.Single(accounts, a => a.ServerId == "1002").Roles.Data);
    }

    [Fact]
    public void Punish_PartialBuildUsesOnlyMatchingRosterFrameAndKeepsExplicitZero()
    {
        var frame = new PunishFrame { BodyId = 11, BodyName = "深痕", FightAbility = 8120, Grade = "SS", Level = 80 };
        var build = new PunishBuild
        {
            Character = new(new() { BodyId = 11, Career = "进攻型", FightAbility = 0 },
                new(new("零落", null, null), 0, [new("死线计时", null, null)]), null, [new("列文虎克", null, 4)]),
        };
        Assert.Throws<ArgumentException>(() => _service.CapturePunishBuild("a", "s", "p", "测试", build,
            new() { BodyId = 22, BodyName = "鸦羽" }));
        _service.CapturePunishBuild("a", "s", "p", "测试", build, frame);
        var role = Assert.Single(_service.GetSnapshot("punish").Games[0].Accounts).Roles.Data!.Value[0];
        Assert.Equal("深痕", role.GetProperty("name").GetString());
        Assert.Equal(80, role.GetProperty("level").GetInt32());
        var details = role.GetProperty("details");
        Assert.Equal(0, details.GetProperty("body").GetProperty("fightAbility").GetInt32());
        Assert.Equal("SS", details.GetProperty("body").GetProperty("grade").GetString());
        Assert.Equal("进攻型", details.GetProperty("body").GetProperty("career").GetString());
        Assert.Equal("零落", role.GetProperty("weapon").GetProperty("weapon").GetProperty("name").GetString());
        Assert.Equal(4, details.GetProperty("chipSuitList")[0].GetProperty("num").GetInt32());
    }

    [Fact]
    public void SyncedEmptyGacha_IsDifferentFromNeverSynced()
    {
        Execute("INSERT INTO players(player_id, player_name, last_sync_time) VALUES ('player', '玩家', '2026-01-04T00:00:00Z')");
        var account = Assert.Single(_service.GetSnapshot("waves").Games[0].Accounts);
        Assert.Equal("available", account.Gacha.Status);
        Assert.Equal(0, account.Gacha.Data!.Value.GetProperty("totalPulls").GetInt32());
        Assert.Empty(account.Gacha.Data.Value.GetProperty("records").EnumerateArray());
    }

    private void SeedRole(string owner, string player, string json) => _database.Execute(connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO role_cache(account_id,player_id,json,update_time) VALUES($owner,$player,$json,'2026-01-02T03:04:05Z')";
        command.Parameters.AddWithValue("$owner", owner);
        command.Parameters.AddWithValue("$player", player);
        command.Parameters.AddWithValue("$json", json);
        command.ExecuteNonQuery();
    });

    private void Execute(string sql) => _database.Execute(connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    });

    private long Changes() => _database.Execute(connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT total_changes()";
        return (long)command.ExecuteScalar()!;
    });
}

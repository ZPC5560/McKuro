using System.Text.Json;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Gacha;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Models.Tower;
using McKuro.Core.Models.User;
using McKuro.Core.Services.Companion;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Gacha;
using McKuro.Core.Services.Settings;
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
    public void WavesAccounts_MergeRoleCacheLauncherAliasAndLocalRecords_WhileKeepingUnconfirmedSeparate()
    {
        SeedRole("15714568", "103242935", """
            [{"role":{"roleId":1108,"roleName":"绯雪","level":90,"starLevel":5,"attributeId":1,"attributeName":"冷凝",
              "roleIconUrl":"https://web-static.kurobbs.com/adminConfig/27/role_icon/1.png",
              "rolePicUrl":"https://web-static.kurobbs.com/adminConfig/27/role_pic/1.png"},
              "level":90,"weaponData":{"level":90,"weapon":{"weaponName":"灼霜"}}}]
            """);
        _service.CaptureLocalWavesDaily(new()
        {
            LauncherAccountId = "526781653", ServerName = "China", RoleId = "103242935", RoleName = "以椿为鸣", Level = 80,
            EnergyData = new() { Cur = 420, Total = 240 },
        });
        Execute("INSERT INTO players(player_id,last_sync_time) VALUES ('103242935','2026-12-22 21:42:55')");
        Execute("INSERT INTO gacha_records(player_id,card_pool_type,resource_id,quality_level,name,count,time) VALUES ('103242935',1,1409,5,'卡提希娅',1,'2026-12-22 09:54:28')");
        Execute("INSERT INTO game_time(game,role_id,game_date,start_time,end_time,duration_sec) VALUES ('waves','103242935','2026-12-22','2026-12-22T10:00:00','2026-12-22T10:30:00',1800)");
        Execute("INSERT INTO new_tower_history(role_id,end_time,json,update_time) VALUES ('103242935',1797883200000,'[{\"modeId\":1,\"score\":59269}]','2026-12-21T19:46:46Z')");
        Execute("INSERT INTO game_time(game,role_id,game_date,start_time,end_time,duration_sec) VALUES ('waves','103050791','2026-12-20','2026-12-20T10:00:00','2026-12-20T10:10:00',600)");

        var accounts = _service.GetSnapshot("waves").Games[0].Accounts;
        var linked = Assert.Single(accounts, a => a.PlayerId == "103242935");
        Assert.Equal("waves:15714568:103242935", linked.Key);
        Assert.Equal("以椿为鸣", linked.Name);
        Assert.Equal("China", linked.ServerId);
        Assert.Equal("available", linked.Roles.Status);
        Assert.Equal("available", linked.Daily.Status);
        Assert.Equal(420, linked.Daily.Data!.Value.GetProperty("metrics")[0].GetProperty("current").GetInt32());
        Assert.Equal("available", linked.Gacha.Status);
        Assert.Equal(1, linked.Gacha.Data!.Value.GetProperty("totalPulls").GetInt32());
        Assert.Equal("available", linked.Challenges.Status);
        Assert.Equal("available", linked.PlayTime.Status);
        Assert.Equal(1800, linked.PlayTime.Data!.Value.GetProperty("totalSeconds").GetInt64());
        Assert.DoesNotContain(accounts, a => a.Key.StartsWith("waves:local%3A", StringComparison.Ordinal));
        Assert.DoesNotContain(accounts, a => a.Key.StartsWith("waves:player:", StringComparison.Ordinal) && a.PlayerId == "103242935");

        var unlinked = Assert.Single(accounts, a => a.PlayerId == "103050791");
        Assert.Equal("waves:player:103050791", unlinked.Key);
        Assert.Equal("本地记录（未关联账号）", unlinked.Name);
        Assert.Equal(600, unlinked.PlayTime.Data!.Value.GetProperty("totalSeconds").GetInt64());
        Assert.Contains("归属未确认", unlinked.PlayTime.Reason);
        Assert.Equal(2, accounts.Count);
    }

    [Fact]
    public void WavesAccounts_KeepDuplicateOwnersSeparate_AndLegacyRowsHiddenOnlyWhenConfirmed()
    {
        SeedRole("owner-a", "shared-player", """[{"role":{"roleId":1,"roleName":"甲角色"}}]""");
        SeedRole("owner-b", "shared-player", """[{"role":{"roleId":2,"roleName":"乙角色"}}]""");
        _service.CaptureLocalWavesDaily(new() { LauncherAccountId = "526781653", ServerName = "China", RoleId = "shared-player", EnergyData = new() { Cur = 1 } });
        Execute("INSERT INTO game_time(game,role_id,game_date,start_time,end_time,duration_sec) VALUES ('waves','shared-player','2026-12-20','2026-12-20T10:00:00','2026-12-20T10:10:00',600)");
        var accounts = _service.GetSnapshot("waves").Games[0].Accounts;
        Assert.Equal(4, accounts.Count);
        var alias = Assert.Single(accounts, a => a.Key.StartsWith("waves:local%3A", StringComparison.Ordinal));
        Assert.Equal("available", alias.Daily.Status);
        Assert.Equal("unavailable", alias.PlayTime.Status);
        var localRecord = Assert.Single(accounts, a => a.Key == "waves:player:shared-player");
        Assert.Equal("available", localRecord.PlayTime.Status);
        Assert.All(accounts.Where(a => a.Key.StartsWith("waves:owner-", StringComparison.Ordinal)), a => Assert.Equal("available", a.Roles.Status));

        Execute("DELETE FROM role_cache");
        SeedRole("owner-a", "103242935", """[{"role":{"roleId":1,"roleName":"甲角色"}}]""");
        Execute("INSERT INTO game_time(game,role_id,game_date,start_time,end_time,duration_sec) VALUES ('waves','103242935','2026-12-20','2026-12-20T10:00:00','2026-12-20T10:10:00',600)");
        Execute("INSERT INTO players(player_id,last_sync_time) VALUES ('103242935','2026-12-22 21:42:55')");
        var merged = Assert.Single(_service.GetSnapshot("waves").Games[0].Accounts, a => a.PlayerId == "103242935");
        Assert.Equal("waves:owner-a:103242935", merged.Key);
        Assert.Equal("available", merged.Roles.Status);
        Assert.Equal("available", merged.Gacha.Status);
        Assert.Equal("available", merged.PlayTime.Status);
    }

    [Fact]
    public void WavesRoleProjection_ExportsOnlySafePortraitAndAttributeId()
    {
        SeedRole("owner", "player", """
            [{"role":{"roleId":1108,"roleName":"绯雪","level":90,"starLevel":5,"attributeId":1,"attributeName":"冷凝",
              "rolePicUrl":"https://web-static.kurobbs.com/adminConfig/27/role_pic/1.png"},
              "roleIconUrl":"https://web-static.kurobbs.com/adminConfig/27/role_pic/1777457884545.png?a=1"}]
            """);
        var role = Assert.Single(_service.GetSnapshot("waves").Games[0].Accounts[0].Roles.Data!.Value.EnumerateArray());
        Assert.Equal("https://web-static.kurobbs.com/adminConfig/27/role_pic/1.png", role.GetProperty("picUrl").GetString());
        Assert.Equal(1, role.GetProperty("attributeId").GetInt32());
        Assert.Equal(JsonValueKind.Null, role.GetProperty("iconUrl").ValueKind);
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

    [Fact]
    public async Task PhoneSnapshot_RespectsEnabledGameFlags_WhileDefaultSnapshotKeepsBoth()
    {
        var settings = new SettingsService(_directory.FullName);
        var service = new CompanionSnapshotService(_database, _directory.FullName, settings);
        SeedRole("owner", "w-player", """[{"role":{"roleId":1,"roleName":"角色甲"}}]""");
        service.CapturePunishDaily("owner", "1000", "p-player", new PunishDailyData
        {
            UserId = "owner", ServerId = "1000", RoleId = "p-player", RoleName = "指挥官",
        });

        Assert.Equal(2, service.GetSnapshot().Games.Count);
        settings.Current.SetGameEnabled(KuroGame.Punish, false);
        using (var onlyWaves = JsonDocument.Parse(await service.SerializePhoneSnapshotAsync()))
        {
            var game = Assert.Single(onlyWaves.RootElement.GetProperty("games").EnumerateArray());
            Assert.Equal("waves", game.GetProperty("id").GetString());
            Assert.Single(game.GetProperty("accounts").EnumerateArray());
        }

        settings.Current.SetGameEnabled(KuroGame.Punish, true);
        settings.Current.SetGameEnabled(KuroGame.Waves, false);
        using (var onlyPunish = JsonDocument.Parse(await service.SerializePhoneSnapshotAsync()))
        {
            var game = Assert.Single(onlyPunish.RootElement.GetProperty("games").EnumerateArray());
            Assert.Equal("punish", game.GetProperty("id").GetString());
            Assert.Single(game.GetProperty("accounts").EnumerateArray());
        }
    }

    [Fact]
    public async Task PhoneGacha_AttachesPullCountAndUpOffBanner_WithoutChangingRecordOrder()
    {
        // API 按新→旧入库：同一秒内先插五星（id 最小 = 最新一抽），后插普通；读取按 id DESC 即为「先 5 抽普通再出金」的真实抽序。
        Execute("INSERT INTO gacha_records(player_id,card_pool_type,resource_id,quality_level,name,count,time) VALUES ('p1',1,900,5,'限定角色',1,'2026-12-20 10:00:00')");
        for (var i = 0; i < 5; i++)
            Execute($"INSERT INTO gacha_records(player_id,card_pool_type,resource_id,quality_level,name,count,time) VALUES ('p1',1,3,3,'普通{i}',1,'2026-12-20 10:00:00')");
        Execute("""
            INSERT INTO gacha_records(player_id,card_pool_type,resource_id,quality_level,name,count,time) VALUES
            ('p1',1,3,3,'四星垫1',1,'2026-12-21 09:59:00'),
            ('p1',1,1301,5,'卡卡罗',1,'2026-12-21 10:00:00'),
            ('p1',1,3,3,'后续垫抽',1,'2026-12-21 10:01:00'),
            ('p1',2,2101,5,'专武',1,'2026-12-21 11:00:00');
            INSERT INTO players(player_id,last_sync_time) VALUES ('p1','2026-12-22 12:00:00');
            """);

        var upIds = new Dictionary<CardPoolType, HashSet<int>> { [CardPoolType.RoleActivity] = [900], [CardPoolType.WeaponsActivity] = [2101] };
        var service = new CompanionSnapshotService(_database, _directory.FullName);
        using var doc = JsonDocument.Parse(await service.SerializePhoneSnapshotAsync(new FakeUpPoolProvider(upIds)));
        var account = doc.RootElement.GetProperty("games")[0].GetProperty("accounts").EnumerateArray()
            .Single(a => a.GetProperty("playerId").GetString() == "p1");
        var gacha = account.GetProperty("gacha").GetProperty("data");
        var records = gacha.GetProperty("records").EnumerateArray().ToList();
        // 最新一条（12-21 11:00 专武）仍在最前，且保底抽数已附上。
        Assert.Equal("专武", records[0].GetProperty("name").GetString());
        Assert.Equal(1, records[0].GetProperty("pulls").GetInt32());
        Assert.False(records[0].GetProperty("isOffBanner").GetBoolean());

        var fives = records.Where(r => r.GetProperty("quality").GetInt32() == 5).ToList();
        // 从新到旧：专武(1抽,UP) -> 卡卡罗(2抽,歪) -> 限定角色(6抽,UP，前 5 抽普通 + 本次出金)。
        Assert.Equal(3, fives.Count);
        Assert.Equal(2, fives[1].GetProperty("pulls").GetInt32());
        Assert.True(fives[1].GetProperty("isOffBanner").GetBoolean());
        Assert.Equal(6, fives[2].GetProperty("pulls").GetInt32());
        Assert.False(fives[2].GetProperty("isOffBanner").GetBoolean());
        Assert.All(records.Where(r => r.GetProperty("quality").GetInt32() != 5), r =>
        {
            Assert.Equal(JsonValueKind.Null, r.GetProperty("pulls").ValueKind);
            Assert.Equal(JsonValueKind.Null, r.GetProperty("isOffBanner").ValueKind);
        });
        var pools = gacha.GetProperty("pools").EnumerateArray().ToList();
        Assert.Equal(0, pools.Single(p => p.GetProperty("poolType").GetInt32() == 2).GetProperty("currentPity").GetInt32());
        Assert.Equal(1, pools.Single(p => p.GetProperty("poolType").GetInt32() == 1).GetProperty("currentPity").GetInt32());
    }

    private sealed class FakeUpPoolProvider(IReadOnlyDictionary<CardPoolType, HashSet<int>> upIds) : IUpPoolProvider
    {
        public Task<IReadOnlyDictionary<CardPoolType, HashSet<int>>> GetUpIdsAsync(CancellationToken ct = default)
            => Task.FromResult(upIds);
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

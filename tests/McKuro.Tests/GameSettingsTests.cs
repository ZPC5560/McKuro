using System.Text.Json;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

public sealed class GameSettingsTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("McKuro-games-");
    private string SettingsPath => Path.Combine(_dir.FullName, "settings.json");
    private SettingsService Open() => new(_dir.FullName, NullLogger<SettingsService>.Instance);

    public void Dispose() => _dir.Delete(recursive: true);

    [Fact]
    public void PunishLaunch_DefaultsAndChangesStaySeparateFromLegacyWavesSettings()
    {
        File.WriteAllText(SettingsPath, """{"MinimizeOnLaunch":false,"MinimizeLocationOnLaunch":"Tray","AfterGameExitAction":"ExitApp","Punish":{"ServerType":0}}""");
        var service = Open();
        var game = Assert.IsType<PunishGameSettings>(service.Current.ForGame(KuroGame.Punish));
        Assert.True(game.MinimizeOnLaunch);
        Assert.Equal("Taskbar", game.MinimizeLocationOnLaunch);
        Assert.Equal("ShowMainWindow", game.AfterGameExitAction);
        game.MinimizeOnLaunch = false;
        game.MinimizeLocationOnLaunch = "Tray";
        game.AfterGameExitAction = "KeepCurrent";
        service.Save();
        var loaded = Open().Current;
        var saved = Assert.IsType<PunishGameSettings>(loaded.ForGame(KuroGame.Punish));
        Assert.False(saved.MinimizeOnLaunch);
        Assert.Equal("Tray", saved.MinimizeLocationOnLaunch);
        Assert.Equal("KeepCurrent", saved.AfterGameExitAction);
        Assert.False(loaded.MinimizeOnLaunch);
        Assert.Equal("Tray", loaded.MinimizeLocationOnLaunch);
        Assert.Equal("ExitApp", loaded.AfterGameExitAction);
    }

    [Fact]
    public void RepairSettings_RetainLegacyWavesKeysAndSeparatePunishRules()
    {
        File.WriteAllText(SettingsPath, """{"SkipVerifyFiles":["Client/config.ini"],"AutoSkipVerifyDelete":true}""");
        var service = Open();
        var pgr = service.Current.ForGame(KuroGame.Punish);
        Assert.Empty(pgr.SkipVerifyFiles);
        Assert.False(pgr.AutoSkipVerifyDelete);
        pgr.SkipVerifyFiles = ["PGR_Data/custom.bin"];
        service.Save();

        var saved = Open().Current;
        Assert.Equal("Client/config.ini", Assert.Single(saved.SkipVerifyFiles));
        Assert.True(saved.ForGame(KuroGame.Waves).AutoSkipVerifyDelete);
        Assert.Equal("PGR_Data/custom.bin", Assert.Single(saved.ForGame(KuroGame.Punish).SkipVerifyFiles));
        Assert.False(saved.ForGame(KuroGame.Punish).AutoSkipVerifyDelete);
    }

    [Fact]
    public void Load_LegacyFieldsApplyOnlyToWaves()
    {
        File.WriteAllText(SettingsPath, """
            {
                "GameRootDir": "D:/Waves",
                "ServerType": 2,
                "ResourceLevel": "uhd",
                "StartGameArguments": "-windowed",
                "StartGameExeName": "Waves.exe"
            }
            """);

        var settings = Open().Current;
        var waves = settings.ForGame(KuroGame.Waves);
        Assert.Equal("D:/Waves", waves.GameRootDir);
        Assert.Equal(GameServerType.WeGame, waves.ServerType);
        Assert.Equal("uhd", waves.ResourceLevel);
        Assert.Equal("-windowed", waves.StartGameArguments);
        Assert.Equal("Waves.exe", waves.StartGameExeName);

        var punish = settings.ForGame(KuroGame.Punish);
        Assert.Equal(GameServerType.Official, punish.ServerType);
        Assert.Empty(punish.GameRootDir);
        Assert.Empty(punish.ResourceLevel);
        Assert.Empty(punish.StartGameArguments);
        Assert.Empty(punish.StartGameExeName);
    }

    [Fact]
    public void Load_LegacyResourceArgumentMigratesIntoWaves()
    {
        File.WriteAllText(SettingsPath, """{"StartGameArguments":"-krqlv=sd -windowed"}""");

        var settings = Open().Current;
        var waves = settings.ForGame(KuroGame.Waves);
        Assert.Equal(GameServerType.Unknown, waves.ServerType);
        Assert.Equal("sd", waves.ResourceLevel);
        Assert.Equal("-windowed", waves.StartGameArguments);
        Assert.Empty(settings.ForGame(KuroGame.Punish).ResourceLevel);
    }

    [Fact]
    public void ForGame_WavesAndLegacyFieldsStayInSync()
    {
        var settings = new AppSettings();
        var waves = settings.ForGame(KuroGame.Waves);
        settings.GameRootDir = "old";
        settings.ServerType = GameServerType.Global;
        settings.ResourceLevel = "hd";
        settings.StartGameArguments = "-old";
        settings.StartGameExeName = "Old.exe";

        Assert.Equal("old", waves.GameRootDir);
        Assert.Equal(GameServerType.Global, waves.ServerType);
        Assert.Equal("hd", waves.ResourceLevel);
        Assert.Equal("-old", waves.StartGameArguments);
        Assert.Equal("Old.exe", waves.StartGameExeName);

        waves.GameRootDir = "new";
        waves.ServerType = GameServerType.Bilibili;
        waves.ResourceLevel = "sd";
        waves.StartGameArguments = "-new";
        waves.StartGameExeName = "New.exe";

        Assert.Equal("new", settings.GameRootDir);
        Assert.Equal(GameServerType.Bilibili, settings.ServerType);
        Assert.Equal("sd", settings.ResourceLevel);
        Assert.Equal("-new", settings.StartGameArguments);
        Assert.Equal("New.exe", settings.StartGameExeName);
    }

    [Fact]
    public void Save_KeepsLegacyJsonAndReloadsSeparateGames()
    {
        var service = Open();
        var waves = service.Current.ForGame(KuroGame.Waves);
        waves.GameRootDir = "D:/Waves";
        waves.ServerType = GameServerType.Global;
        waves.ResourceLevel = "uhd";
        waves.StartGameArguments = "-windowed";
        waves.StartGameExeName = "Waves.exe";
        var punish = service.Current.ForGame(KuroGame.Punish);
        punish.ServerType = GameServerType.Tw;
        punish.GameRootDir = "E:/Punish";
        punish.StartGameArguments = "-pgr";
        punish.StartGameExeName = "PGR.exe";
        service.Current.DownloadConcurrency = 12;
        service.Save();

        // 旧版只看顶层字段,不能仅用新版读取器来验证兼容性。
        using var json = JsonDocument.Parse(File.ReadAllText(SettingsPath));
        var root = json.RootElement;
        Assert.Equal("D:/Waves", root.GetProperty("GameRootDir").GetString());
        Assert.Equal(3, root.GetProperty("ServerType").GetInt32());
        Assert.Equal("uhd", root.GetProperty("ResourceLevel").GetString());
        Assert.Equal("-windowed", root.GetProperty("StartGameArguments").GetString());
        Assert.Equal("Waves.exe", root.GetProperty("StartGameExeName").GetString());

        var loaded = Open().Current;
        Assert.Equal(12, loaded.DownloadConcurrency);
        var loadedPunish = loaded.ForGame(KuroGame.Punish);
        Assert.Equal(GameServerType.Tw, loadedPunish.ServerType);
        Assert.Equal("E:/Punish", loadedPunish.GameRootDir);
        Assert.Empty(loadedPunish.ResourceLevel);
        Assert.Equal("-pgr", loadedPunish.StartGameArguments);
        Assert.Equal("PGR.exe", loadedPunish.StartGameExeName);
        var loadedWaves = loaded.ForGame(KuroGame.Waves);
        Assert.Equal(GameServerType.Global, loadedWaves.ServerType);
        Assert.Equal("D:/Waves", loadedWaves.GameRootDir);
        Assert.Equal("uhd", loadedWaves.ResourceLevel);
        Assert.Equal("-windowed", loadedWaves.StartGameArguments);
        Assert.Equal("Waves.exe", loadedWaves.StartGameExeName);
    }

    [Fact]
    public async Task SaveAsync_PunishRemembersChannelAndIndependentDirectories()
    {
        var service = Open();
        var punish = service.Current.ForGame(KuroGame.Punish);
        punish.GameRootDir = "official";
        punish.ServerType = GameServerType.Bilibili;
        Assert.Empty(punish.GameRootDir);
        punish.GameRootDir = "bilibili";
        punish.ServerType = GameServerType.Tw;
        Assert.Empty(punish.GameRootDir);
        punish.GameRootDir = "tw";
        await service.SaveAsync();

        var settings = Open().Current;
        var loaded = settings.ForGame(KuroGame.Punish);
        Assert.Equal(GameServerType.Tw, loaded.ServerType);
        Assert.Equal("tw", loaded.GameRootDir);
        loaded.ServerType = GameServerType.Global;
        Assert.Empty(loaded.GameRootDir);
        loaded.ServerType = GameServerType.Official;
        Assert.Equal("official", loaded.GameRootDir);
        loaded.ServerType = GameServerType.Bilibili;
        Assert.Equal("bilibili", loaded.GameRootDir);
        Assert.Equal(GameServerType.Unknown, settings.ServerType);
        Assert.Empty(settings.GameRootDir);
    }

    [Fact]
    public void ForGame_InvalidGameDoesNotFallBackToWaves()
    {
        var settings = new AppSettings();
        Assert.Throws<ArgumentOutOfRangeException>(() => settings.ForGame((KuroGame)(-1)));
    }
}

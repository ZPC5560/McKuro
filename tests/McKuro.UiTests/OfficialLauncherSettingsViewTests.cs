using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

public sealed class OfficialLauncherSettingsViewTests
{
    private const string Key = "oLNgHF1CESo51DGHN2odtp40e3oI1HfZ";

    [AvaloniaFact]
    public async Task OfficialLauncherCard_AutoDetects_RealCatalog_ConfirmAndLinkOnlySelectedGame()
    {
        var root = Directory.CreateTempSubdirectory("mckuro-p3-ui-");
        AppServices.Initialize(root.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var previousLanguage = LanguageService.Current;
        LanguageService.Load("zh-Hans");
        var version = Path.Combine(root.FullName, "launcher", "3.2.0.2");
        Directory.CreateDirectory(Path.Combine(version, "Assets"));
        File.WriteAllText(Path.Combine(version, "launcher.exe"), "MZ");
        File.WriteAllText(Path.Combine(root.FullName, "launcher", "launcher.exe"), "MZ");
        File.WriteAllText(Path.Combine(version, "Assets", "KRApp.conf"), BuildConf());

        var pgr = Path.Combine(root.FullName, "launcher", "Punishing Gray Raven Game");
        Directory.CreateDirectory(pgr);
        File.WriteAllText(Path.Combine(pgr, "PGR.exe"), "MZ");
        File.WriteAllText(Path.Combine(pgr, "launcherDownloadConfig.json"),
            """{"appId":"10012","version":"7.0.0","state":"","bundles":{"default":{"version":"7.0.0","state":"","resourcePacks":["default"]}}}""");

        var settings = new StubSettings();
        var decorator = new OfficialLauncherGameCatalog(GameCatalog.Default);
        var reader = new OfficialLauncherConfigReader();
        var locator = new OfficialLauncherLocator(reader);
        var service = new OfficialLauncherService(locator, reader, decorator, settings);
        settings.Current.OfficialLauncherDir = version;

        var vm = new SettingsViewModel();
        vm.ConfigureOfficialLauncherForTests(service);
        var view = new SettingsView { DataContext = vm };
        var window = new Window { Width = 1020, Height = 820, Content = view };
        try
        {
            window.Show();
            vm.SelectCategoryCommand.Execute(vm.Categories.Single(c => c.Key == SettingsCategoryKeys.Game));
            vm.SelectSubTabCommand.Execute(SettingsCategoryKeys.GameDir);
            Dispatcher.UIThread.RunJobs();
            view.UpdateLayout();
            await vm.DetectOfficialLauncherCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            view.UpdateLayout();

            Assert.True(vm.HasOfficialGames);
            Assert.Single(vm.OfficialInstalledGames);
            Assert.False(decorator.IsEnabled);
            Assert.False(vm.UseOfficialLauncherEndpoints);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBox>(), b => b.Name == "OfficialLauncherDirInput" && b.IsEffectivelyVisible);

            vm.LinkOfficialGameCommand.Execute(vm.OfficialInstalledGames[0]);
            Assert.Equal(pgr, settings.Current.ForGame(KuroGame.Punish).GameRootDir, ignoreCase: true);
            Assert.Equal(GameServerType.Official, settings.Current.ForGame(KuroGame.Punish).ServerType);

            vm.UseOfficialLauncherEndpoints = true;
            Assert.True(decorator.IsEnabled);
            Assert.Equal(settings.Current.OfficialLauncherDir, version);
            vm.UseOfficialLauncherEndpoints = false;
            Assert.False(decorator.IsEnabled);
        }
        finally
        {
            LanguageService.Load(previousLanguage);
            window.Close();
            if (Directory.Exists(root.FullName)) Directory.Delete(root.FullName, true);
        }
    }

    internal static string BuildConf()
    {
        var json = $$"""
            {"appId":"10003","appKey":"{{Key}}","launcherIdentity":"Platform","defaultActiveGameId":"G152",
             "games":[
               {"gameId":"G152","resId":"10003","appKey":"{{Key}}","serverCode":"official","gameExeName":"Wuthering Waves.exe",
                "configUrl":"https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/10003_{{Key}}/G152/official/index.json","defaultBundleName":"HD"},
               {"gameId":"G148","resId":"10012","appKey":"{{Key}}","serverCode":"official","gameExeName":"PGR.exe",
                "configUrl":"https://prod-cn-alicdn-gamestarter.kurogame.com/launcher/game/10003_{{Key}}/G148/official/index.json","defaultBundleName":""}
             ]}
            """;
        var bytes = Encoding.UTF8.GetBytes(json);
        for (var i = 0; i < bytes.Length; i++) bytes[i] ^= 99;
        return Convert.ToBase64String(bytes);
    }

    private sealed class StubSettings : ISettingsService
    {
        public AppSettings Current { get; } = new();
        public void Save() { }
        public Task SaveAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Reload() { }
    }
}

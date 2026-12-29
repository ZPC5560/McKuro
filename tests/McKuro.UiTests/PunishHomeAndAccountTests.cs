using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Models.User;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Settings;
using McKuro.Core.Services.User;
using McKuro.Core.Services.Wiki;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

public sealed class PunishHomeAndAccountTests
{
    private const string CommandersJson = """
        {"code":200,"success":true,"data":[
          {"gameId":2,"userId":"710","serverId":"1000","serverName":"星火服","roleId":"46218962","roleName":"露西亚","gameLevel":"120","isDefault":true,"headPhotoUrl":"https://fixture.kurobbs.com/avatar1.png"},
          {"gameId":2,"userId":"710","serverId":"1002","serverName":"信标服","roleId":"46218962","roleName":"里","gameLevel":"90"}]}
        """;

    private static string Widget(string serverId, string roleId, string name, int serum) =>
        "{\"code\":200,\"success\":true,\"data\":{\"gameId\":2,\"userId\":\"710\",\"serverId\":\"" + serverId + "\",\"roleId\":\"" + roleId
        + "\",\"roleName\":\"" + name + "\",\"serverName\":\"测试服\",\"hasSignIn\":true,"
        + "\"actionData\":{\"name\":\"血清\",\"cur\":" + serum + ",\"total\":240,\"refreshTimeStamp\":0},"
        + "\"activeData\":{\"cur\":50,\"total\":100},\"dormData\":{\"cur\":8,\"total\":8},"
        + "\"bossData\":[{\"name\":\"纷争战区\",\"key\":\"黑卡\",\"cur\":600,\"total\":600,\"refreshTimeStamp\":0},"
        + "{\"name\":\"幻痛囚笼\",\"cur\":120,\"total\":240},{\"name\":\"历战映射\"},{\"name\":\"诺曼矿区\"}]}}";

    [AvaloniaFact]
    public void Home_BothGamesUseSameDailyCardSizeAtEachWindowSize()
    {
        var temp = Directory.CreateTempSubdirectory("mckuro-daily-size-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var vm = new HomeViewModel();
        var view = new HomeView { DataContext = vm };
        var window = new Window { Content = view };
        try
        {
            window.Show();
            foreach (var (width, height) in new[] { (1104, 618), (824, 471) })
            {
                window.Width = width;
                window.Height = height;
                Avalonia.Size MeasureGame(int game)
                {
                    vm.ApplyGlobalGame(game);
                    view.DataContext = null;
                    vm.HomeAccountOptions.Add(new HomeAccountOption { Key = "alternate" });
                    view.DataContext = vm;
                    vm.RoleNameText = width == 824 ? "长昵称用来验证不会挤掉等级与切换账号按键" : game == 0 ? "听潮" : "露西亚";
                    vm.RoleIdText = "ID: 123456789";
                    vm.LevelText = game == 0 ? "LV.80" : "LV.120";
                    vm.IsLaunchPlayer = game == 0;
                    vm.PlayDaysText = game == 0 ? "已游玩 895 天" : "星火服";
                    vm.RegisterText = game == 0 ? "注册于 2024-05-23" : "评分 7654";
                    vm.HasProfile = true;
                    vm.DailyItems.Clear();
                    for (var i = 0; i < (game == 0 ? 6 : 5); i++)
                        vm.DailyItems.Add(new DailyItem
                        {
                            Icon = FluentIcons.Common.Icon.Flash, Name = "测试", ValueText = "190 / 240",
                            Cur = 190, Total = 240, SubText = game == 0 && i == 5 ? "经验 80/100" : null,
                        });
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var cards = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("dailyCard")).ToArray();
                    Assert.Equal(vm.DailyItems.Count, cards.Length);
                    Assert.True(cards[0].Bounds.Width > 0);
                    Assert.Equal(cards[0].Bounds.Y, cards[2].Bounds.Y);
                    var id = view.FindControl<TextBlock>("ProfileId")!;
                    var facts = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("profileFacts"));
                    var veteran = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("veteranLabel"));
                    Assert.True(view.FindControl<Button>("SwitchAccountButton")!.IsEffectivelyVisible);
                    Assert.True(id.IsEffectivelyVisible);
                    Assert.Equal(vm.RoleIdText, id.Text);
                    Assert.Equal(game == 0 && width > 824, veteran.IsEffectivelyVisible);
                    Assert.True(id.TranslatePoint(new Point(id.Bounds.Width, 0), view)!.Value.X
                        < facts.TranslatePoint(default, view)!.Value.X);
                    return cards[0].Bounds.Size;
                }
                Assert.Equal(MeasureGame(0), MeasureGame(1));
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Home_PunishTab_LoadsWidgetCards_SwitchesCrossServerCommandersAndRestoresWavesWithoutCrossTalk()
    {
        var temp = Directory.CreateTempSubdirectory("mckuro-pgr-home-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = AppServices.Settings.Current;
        var oldWavesBound = settings.HomeBoundAccountId;
        var oldPunishBound = settings.PunishHomeBoundCommanderId;
        var oldDataGame = settings.SelectedGame;
        var oldCmd = settings.PunishSelectedCommanderId;

        try
        {
            settings.HomeBoundAccountId = "";
            settings.PunishHomeBoundCommanderId = "";
            settings.SelectedGame = 0;

            var bodies = new List<string>();
            var handler = new FakeHandler((url, body) =>
            {
                bodies.Add(body);
                if (url.Contains("/gamer/role/list")) return CommandersJson;
                if (body.Contains("serverId=1002")) return Widget("1002", "46218962", "里", 12);
                return Widget("1000", "46218962", "露西亚", 190);
            });
            using var http = new HttpClient(handler);
            var kuro = new KuroClient(http);
            var account = new KuroAccount { UserId = "710", Token = "fixture-token", Nickname = "测试指挥官", DeviceId = "d" };
            var commanderSvc = new PunishCommanderService(kuro, AppServices.Settings);
            var localSvc = new LocalPunishDailyService(http, AppServices.Settings, roamingRoot: Path.Combine(temp.FullName, "no-roaming"));

            var vm = new HomeViewModel
            {
                TestKuroClient = kuro,
                TestAccount = account,
                TestCommanderService = commanderSvc,
                TestLocalPunishService = localSvc,
            };
            var view = new HomeView { DataContext = vm };
            var window = new Window { Width = 1180, Height = 720, Content = view };
            try
            {
                window.Show();
                settings.SelectedGame = 1;
                vm.SetPageActive(true);
                vm.ApplyGlobalGame(1);
                await vm.CurrentDailyLoad;
                Dispatcher.UIThread.RunJobs();

                Assert.True(vm.IsPunishHomeSelected);
                Assert.Equal("露西亚", vm.RoleNameText);
                Assert.False(vm.IsLaunchPlayer);
                Assert.Contains("190 / 240", vm.DailyItems.Select(i => i.ValueText));
                Assert.Contains("600 / 600", vm.DailyItems.Select(i => i.ValueText));
                // 官方小组件样式：已签到以右上角圆圈勾角标呈现（BadgeKind=check），不再单独占位一张签到卡；图标均为本地官方素材
                Assert.Equal("check", vm.DailyItems[0].BadgeKind);
                Assert.All(vm.DailyItems, item => Assert.NotNull(item.ImageUrl));
                Assert.True(System.IO.File.Exists(vm.DailyItems[0].ImageUrl));
                Assert.True(vm.HasHomeAccountChoice);
                window.Width = 824;
                window.Height = 471;
                Assert.Contains(vm.DailyItems, i => i.Name == "幻痛囚笼");
                Assert.DoesNotContain(vm.DailyItems, i => i.Name is "历战映射" or "诺曼矿区");
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var scroll = view.FindControl<ScrollViewer>("TodayScroll")!;
                var cards = scroll.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("dailyCard")).ToArray();
                Assert.Equal(5, cards.Length);
                var radius = view.FindControl<Button>("SwitchAccountButton")!.CornerRadius;
                var selection = view.FindControl<Border>("SelectionFrame")!.CornerRadius;
                Assert.Equal(new Avalonia.CornerRadius(13), selection);
                var gameCard = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "GameSwitchPunishButton");
                Assert.Equal(selection, gameCard.CornerRadius);
                Assert.All(cards, card => Assert.Equal(radius, card.CornerRadius));
                foreach (var card in cards)
                {
                    var bar = Assert.Single(card.GetVisualDescendants().OfType<ProgressBar>());
                    Assert.Equal(5, bar.Bounds.Height);
                    Assert.True(bar.Bounds.Width <= card.Bounds.Width);
                    var image = Assert.Single(card.GetVisualDescendants().OfType<McKuro.Controls.AsyncImage>());
                    Assert.Equal(34, image.Bounds.Width);
                    Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), t => t.FontSize == 18);
                }
                Assert.True(scroll.Extent.Height <= scroll.Viewport.Height + 1, $"Daily overflow: {scroll.Extent} / {scroll.Viewport}");
                Assert.True(view.FindControl<Border>("PunishTitle")!.IsEffectivelyVisible);
                Assert.False(view.FindControl<Border>("WavesTitle")!.IsEffectivelyVisible);

                // 切换到信标服同 roleId 的指挥官：必须按 serverId 精确请求与落盘，且不碰鸣潮 HomeBoundAccountId / RoleId。
                var crossServer = vm.HomeAccountOptions.First(o => o.Display.Contains("信标服"));
                vm.ApplyAccountSelection(crossServer.Key);
                for (var i = 0; i < 100 && vm.RoleNameText != "里"; i++)
                {
                    await Task.Delay(20);
                    await vm.CurrentDailyLoad;
                }
                Assert.Equal("里", vm.RoleNameText);
                Assert.Contains("12 / 240", vm.DailyItems.Select(i => i.ValueText));
                Assert.Equal("cmd:710|1002|46218962", settings.PunishHomeBoundCommanderId);
                Assert.Equal("", settings.HomeBoundAccountId);

                var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToArray();
                Assert.Contains("里", texts);
                Assert.DoesNotContain(texts, t => t is not null && t.Contains("结晶单质"));

                // 战双 → 鸣潮 → 战双：先发的请求最后才返回，不能阻塞或覆盖新一轮血清数据。
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                handler.NextWidget = () =>
                {
                    started.SetResult();
                    return delayed.Task;
                };
                var previous = vm.RefreshDailyCommand.ExecuteAsync(null);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                settings.SelectedGame = 0;
                vm.ApplyGlobalGame(0);
                Assert.DoesNotContain("12 / 240", vm.DailyItems.Select(i => i.ValueText));
                settings.SelectedGame = 1;
                vm.ApplyGlobalGame(1);
                await vm.CurrentDailyLoad.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Contains("12 / 240", vm.DailyItems.Select(i => i.ValueText));
                delayed.SetResult(Widget("1002", "46218962", "里", 99));
                await previous;
                Assert.Contains("12 / 240", vm.DailyItems.Select(i => i.ValueText));
                Assert.DoesNotContain("99 / 240", vm.DailyItems.Select(i => i.ValueText));

                // 指定角色消失时不能回落到同 UID 的另一服。
                vm.ApplyAccountSelection("cmd:710|missing|46218962");
                await vm.CurrentDailyLoad;
                Assert.Empty(vm.DailyItems);
                Assert.False(vm.HasProfile);
                Assert.Empty(vm.AvatarUrl);

                // 切回鸣潮：不再显示战双血清/囚笼数据（无鸣潮登录或本地服务在隔离环境失败，也不应残留战双卡片）
                settings.SelectedGame = 0;
                vm.ApplyGlobalGame(0);
                await vm.CurrentDailyLoad;
                Assert.False(vm.IsPunishHomeSelected);
                Assert.Equal("", settings.HomeBoundAccountId);
                Assert.DoesNotContain(vm.DailyItems.Select(i => i.ValueText), v => v == "600 / 600");
            }
            finally
            {
                vm.SetPageActive(false);
                window.Close();
            }
        }
        finally
        {
            settings.HomeBoundAccountId = oldWavesBound;
            settings.PunishHomeBoundCommanderId = oldPunishBound;
            settings.SelectedGame = oldDataGame;
            settings.PunishSelectedCommanderId = oldCmd;
            AppServices.Settings.Save();
        }
    }

    [AvaloniaFact]
    public void Home_WavesOnlyShowsDailyAndWeeklyResources()
    {
        var temp = Directory.CreateTempSubdirectory("mckuro-waves-home-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var vm = new HomeViewModel();
        vm.ApplyDailyData(new RoleDailyData
        {
            NewTowerData = new() { Name = "终焉矩阵" },
            SlashTowerData = new() { Name = "冥歌海墟" },
            RougeData = new() { Name = "千道门扉" },
            EnergyData = new() { Name = "结晶波片" },
            WeeklyFrameData = new() { Name = "周度游历" },
        });
        Assert.Equal(["结晶波片", "周度游历"], vm.DailyItems.Select(i => i.Name));
    }

    [AvaloniaFact]
    public void AccountPage_FollowsHomeWithoutGameSwitchesOrProgress()
    {
        var temp = Directory.CreateTempSubdirectory("mckuro-pgr-acct-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var settings = AppServices.Settings.Current;
        var original = (settings.WavesGameEnabled, settings.PunishGameEnabled, settings.SelectedGame, settings.RoleId, settings.PunishSelectedCommanderId);
        settings.WavesGameEnabled = settings.PunishGameEnabled = true;
        settings.SelectedGame = 1;
        settings.RoleId = "103242935";
        settings.PunishSelectedCommanderId = "710|1000|46218962";
        var vm = new AccountViewModel { VerifyCodeInput = "123456" };
        var view = new AccountView { DataContext = vm };
        var window = new Window { Width = 820, Height = 650, Content = view };

        string?[] Visible() => view.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToArray();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsPunishAccountSelected);
            Assert.Contains("库街区账号", Visible());
            Assert.DoesNotContain("云鸣潮账号", Visible());
            Assert.Single(view.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("ifaceCard") && b.IsEffectivelyVisible);
            Assert.Null(view.FindControl<ComboBox>("PunishAccountCommanderPicker"));

            Assert.Null(view.FindControl<Button>("ManageWaves"));
            Assert.Null(view.FindControl<Button>("ManagePunish"));
            Assert.Contains(vm.GameName, Visible());
            settings.SelectedGame = 0;
            vm.SetPageActive(true);
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsPunishAccountSelected);
            Assert.Empty(vm.VerifyCodeInput);
            Assert.Contains("云鸣潮账号", Visible());
            Assert.Contains("官方养成评级", Visible());
            Assert.Contains(vm.GameName, Visible());

            settings.SelectedGame = 1;
            vm.SetPageActive(true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsPunishAccountSelected);
            Assert.DoesNotContain("官方养成评级", Visible());
            Assert.Equal("103242935", settings.RoleId);
            Assert.Equal("710|1000|46218962", settings.PunishSelectedCommanderId);
            settings.WavesGameEnabled = false;
            vm.ApplyGlobalGame(true);
            Assert.True(vm.IsPunishAccountSelected);
            settings.WavesGameEnabled = true;
            settings.PunishGameEnabled = false;
            settings.SelectedGame = 0;
            vm.ApplyGlobalGame(false);
            Assert.False(vm.IsPunishAccountSelected);
            Assert.Contains("云鸣潮账号", Visible());
        }
        finally
        {
            window.Close();
            (settings.WavesGameEnabled, settings.PunishGameEnabled, settings.SelectedGame, settings.RoleId, settings.PunishSelectedCommanderId) = original;
        }
    }

    [AvaloniaFact]
    public async Task Activity_PunishPersonalCycleProgress_ShowsBossDataAndCountdown_WithoutTouchingWavesIgnores()
    {
        var settings = new MemorySettings();
        settings.State.IgnoredEndingActivityIds = ["pool:legacy", "waves-key|20310120|20310122"];
        const string wikiJson = """
            {"code":200,"data":{"contentJson":{"sideModules":[
              {"type":"hot-content-side","content":[{"title":"战双活动甲","countDown":{"dateRange":["2031-01-20 09:00","2031-01-25 09:00"]}}]}
            ]}}}
            """;
        var handler = new FakeHandler((url, _) => wikiJson);
        using var http = new HttpClient(handler);
        LanguageService.Load("zh-Hans");
        var daily = new PunishDailyData
        {
            GameId = 2, UserId = "710", ServerId = "1000", RoleId = "12", RoleName = "露西亚",
            Challenges =
            [
                new PunishProgress { Name = "幻痛囚笼", Unit = "黑卡", Current = 60, Total = 100 },
                new PunishProgress { Name = "纷争战区", Unit = "黑卡", Current = 600, Total = 600 },
            ],
        };
        var vm = new ActivityViewModel(new WikiClient(http), settings, () => new DateTime(2031, 1, 21, 9, 0, 0),
            _ => Task.FromResult<PunishDailyData?>(daily));
        var view = new ActivityView { DataContext = vm };
        var window = new Window { Width = 960, Height = 720, Content = view };
        try
        {
            window.Show();
            vm.SetPageActive(true); vm.ApplyGlobalGame(true);
            await vm.RefreshCommand.ExecutionTask!;
            Dispatcher.UIThread.RunJobs();

            Assert.True(vm.HasPunishProgress);
            Assert.Equal(2, vm.PunishProgressItems.Count);
            Assert.Equal("60 / 100", vm.PunishProgressItems[0].ProgressText);
            Assert.Contains("幻痛囚笼", vm.PunishProgressItems.Select(p => p.Name));
            Assert.Equal(["pool:legacy", "waves-key|20310120|20310122"], settings.State.IgnoredEndingActivityIds);
            Assert.Equal(0, settings.Writes);

            var texts = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToArray();
            Assert.Contains("我的周期挑战进度", texts);
            Assert.Contains("60 / 100", texts);

            vm.ApplyGlobalGame(false);
            await vm.RefreshCommand.ExecutionTask!;
            Assert.False(vm.HasPunishProgress);
            Assert.Empty(vm.PunishProgressItems);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class MemorySettings : ISettingsService
    {
        internal int Writes { get; private set; }
        internal AppSettings State { get; } = new();
        public AppSettings Current => State;
        public void Save() => Writes++;
        public Task SaveAsync(CancellationToken ct = default) { Save(); return Task.CompletedTask; }
        public void Reload() { }
    }

    private sealed class FakeHandler(Func<string, string, string> reply) : HttpMessageHandler
    {
        public Func<Task<string>>? NextWidget { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            if (NextWidget is { } pending && !request.RequestUri!.AbsolutePath.Contains("/gamer/role/list"))
            {
                NextWidget = null;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(await pending()) };
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply(request.RequestUri!.AbsoluteUri, body)) };
        }
    }
}

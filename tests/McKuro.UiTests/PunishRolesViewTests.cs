using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Wiki;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

public sealed class PunishRolesViewTests
{
    private const string Roles = """
        {"code":200,"success":true,"data":[
          {"gameId":2,"userId":21,"serverId":"2","roleId":"12","serverName":"乙服","roleName":"同名"},
          {"gameId":2,"userId":21,"serverId":"1","roleId":"12","serverName":"甲服","roleName":"同名",
           "gameLevel":"91","roleScore":"33333","roleNum":27,"fashionCollectionPercent":0.125,"isDefault":true}]}
        """;
    private const string Daily = """
        {"code":200,"success":true,"data":{"gameId":2,"userId":"21","serverId":"1","roleId":"12","hasSignIn":false,
         "actionData":{"cur":190,"total":240},"activeData":{"cur":65,"total":100},"dormData":{"cur":6,"total":8},
         "bossData":[null,{"name":"幻痛囚笼","value":"未选区","cur":0,"total":0}]}}
        """;
    private const string Second = """
        {"code":200,"success":true,"data":{"gameId":2,"userId":"21","serverId":"2","roleId":"12","hasSignIn":true,
         "actionData":{"cur":12,"total":240}}}
        """;

    [AvaloniaFact]
    public async Task RolesPicker_GuestCanBrowseCatalogueAndNavigateToAccountWithoutPrivateRequests()
    {
        var temp = Directory.CreateTempSubdirectory("mckuro-pgr-roles-");
        AppServices.Initialize(temp.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var messenger = new WeakReferenceMessenger();
        string? destination = null;
        messenger.Register<NavigationRequestedMessage>(this, (_, m) => destination = m.Value);
        var requests = new Script(Reply("""{"code":200,"data":{"results":{"pages":0,"records":[]}}}"""));
        using var http = new HttpClient(requests);
        var page = new PunishRolesViewModel(new KuroClient(http), () => null, new WikiClient(http), messenger);
        var vm = new RolesViewModel(messenger, page);
        var oldRoleId = AppServices.Settings.Current.RoleId;
        var view = new RolesView { DataContext = vm };
        var window = new Window { Width = 710, Height = 460, Content = view };
        try
        {
            window.Show();
            vm.SetPageActive(true);
            Assert.False(vm.IsPunishSelected);
            var share = view.FindControl<Button>("ShareButton")!;
            Assert.True(share.IsEffectivelyVisible);
            Assert.True(view.FindControl<ComboBox>("RolesGamePicker") is null);
            AppServices.Settings.Current.SelectedGame = 1;
            vm.ApplyGlobalGame(true);
            Dispatcher.UIThread.RunJobs();
            var texts = Visible(view);
            Assert.True(vm.IsPunishSelected);
            Assert.DoesNotContain("暂无角色数据", texts);
            Assert.Contains("未登录库街区", texts);
            Assert.False(share.IsEffectivelyVisible);
            Assert.False(vm.PlaySkillDemo);
            var child = view.GetVisualDescendants().OfType<PunishRolesView>().Single();
            Assert.False(child.FindControl<Button>("SyncCommanders")!.IsEffectivelyVisible);
            Click(window, child.FindControl<Button>("AccountButton")!);
            Assert.Equal(NavigationKeys.Account, destination);
            Assert.Empty(requests.Calls);
            var tabs = child.FindControl<TabControl>("PunishTabs")!;
            tabs.SelectedIndex = 1;
            await page.Catalogue.RefreshCommand.ExecutionTask!;
            Assert.Contains("库街区暂无角色图鉴条目。", Visible(view));
            Assert.Equal(("/wiki/core/catalogue/item/getPage", false), Assert.Single(requests.Calls));
            AppServices.Settings.Current.SelectedGame = 0;
            vm.ApplyGlobalGame(false);
            Assert.False(vm.IsPunishSelected);
            Assert.Contains("暂无角色数据", Visible(view));
            Assert.True(share.IsEffectivelyVisible);
            Assert.False(child.IsEffectivelyVisible);
            Assert.False(page.Catalogue.RefreshCommand.CanExecute(null));            Assert.Equal(oldRoleId, AppServices.Settings.Current.RoleId);
        }
        finally
        {
            vm.SetPageActive(false);
            AppServices.Settings.Current.SelectedGame = 0;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Sync_ShowsCommanderAndDailyMetrics_SwitchAndRefreshKeepSameUidOnCorrectServer()
    {
        LanguageService.Load("zh-Hans");
        var requests = new Script(Reply(Roles), Reply(Daily), Reply(Second), Reply(Roles), Reply(Second));
        using var http = new HttpClient(requests);
        var account = Account();
        var vm = Create(http, () => account);
        var view = new PunishRolesView { DataContext = vm };
        var window = new Window { Width = 680, Height = 530, Content = view };
        try
        {
            window.Show();
            vm.SetPageActive(true);
            Assert.Contains("测试账号", Visible(view));
            Assert.Empty(requests.Calls);
            var sync = view.FindControl<Button>("SyncCommanders")!;
            Click(window, sync);
            await vm.CurrentLoad;
            var texts = Visible(view);
            foreach (var expected in new[] { "91", "33333", "27", "12.5%", "血清", "190 / 240", "65 / 100", "6 / 8", "今日尚未签到", "未选区" })
                Assert.Contains(expected, texts);
            var picker = view.FindControl<ComboBox>("CommanderPicker")!;
            Assert.Equal(0, picker.SelectedIndex);
            Assert.Contains("甲服", vm.Selected!.Label, StringComparison.Ordinal);
            picker.SelectedIndex = 1;
            await vm.CurrentLoad;
            Assert.Contains("乙服", vm.Selected!.Label, StringComparison.Ordinal);
            Assert.DoesNotContain("33333", Visible(view));
            Assert.DoesNotContain("190 / 240", Visible(view));
            Assert.Contains("12 / 240", Visible(view));
            Assert.Contains("今日已签到", Visible(view));
            Assert.Contains("—", Visible(view));
            Click(window, sync);
            await vm.CurrentLoad;
            Assert.Equal(1, picker.SelectedIndex);
            Assert.Contains("12 / 240", Visible(view));
            Assert.Equal(["gameId=2", "gameId=2&roleId=12&serverId=1&type=2", "gameId=2&roleId=12&serverId=2&type=2",
                "gameId=2", "gameId=2&roleId=12&serverId=2&type=2"], requests.Forms);
            Assert.All(requests.Calls, call => Assert.True(call.Authenticated));
        }
        finally
        {
            vm.SetPageActive(false);
            AppServices.Settings.Current.SelectedGame = 0;
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task LateDaily_SwitchServerThenLeavePage_CannotOverwriteOrRestorePrivateData()
    {
        var tempDir = Directory.CreateTempSubdirectory("mckuro-pgr-roles-g-");
        AppServices.Initialize(tempDir.FullName, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        LanguageService.Load("zh-Hans");
        var old = Deferred();
        var next = Deferred();
        var last = Deferred();
        var requests = new Script(Reply(Roles), old.Task, next.Task, last.Task);
        using var http = new HttpClient(requests);
        var account = Account();
        var vm = Create(http, () => account);
        AppServices.Settings.Current.SelectedGame = 1;
        vm.SetPageActive(true);
        vm.SyncCommand.Execute(null);
        var first = vm.CurrentLoad;
        Assert.True(vm.IsBusy);
        vm.Selected = vm.Commanders[1];
        var second = vm.CurrentLoad;
        Assert.True(requests.Tokens[1].IsCancellationRequested);
        old.SetResult(Response(Daily));
        await first;
        Assert.True(vm.IsBusy);
        Assert.Empty(vm.Progress);
        next.SetResult(Response(Second));
        await second;
        Assert.Equal("12 / 240", vm.Progress[0].Value);
        vm.Selected = vm.Commanders[0];
        Assert.Empty(vm.Progress);
        vm.SetPageActive(false);
        Assert.True(requests.Tokens[3].IsCancellationRequested);
        last.SetResult(Response(Daily));
        await vm.CurrentLoad;
        Assert.False(vm.IsBusy);
        Assert.Empty(vm.Commanders);
        Assert.Null(vm.Selected);
        Assert.Empty(vm.Progress);
        Assert.Empty(vm.AccountName);
        AppServices.Settings.Current.SelectedGame = 0;
    }

    [AvaloniaFact]
    public async Task AccountSwitch_WithoutNotification_DropsPendingListAndRejectsOldSelection()
    {
        LanguageService.Load("zh-Hans");
        var pending = Deferred();
        var requests = new Script(pending.Task, Reply(Roles), Reply(Daily));
        using var http = new HttpClient(requests);
        KuroAccount? account = Account();
        var vm = Create(http, () => account);
        vm.SetPageActive(true);
        vm.SyncCommand.Execute(null);
        account = new KuroAccount { UserId = "22", Token = "other", Nickname = "新账号" };
        pending.SetResult(Response(Roles));
        await vm.CurrentLoad;
        Assert.Equal("新账号", vm.AccountName);
        Assert.Empty(vm.Commanders);
        Assert.Single(requests.Calls);
        account = Account();
        vm.ResetAccount();
        vm.SyncCommand.Execute(null);
        await vm.CurrentLoad;
        Assert.NotEmpty(vm.Progress);
        account = null;
        vm.Selected = vm.Commanders[1];
        Assert.Empty(vm.Progress);
        Assert.Empty(vm.Commanders);
        Assert.Equal("未登录库街区", vm.StatusText);
        Assert.Equal(3, requests.Calls.Count);
    }

    [AvaloniaFact]
    public async Task Sync_SeparatesRejectionUnboundAndUnavailableWidget_InEnglish()
    {
        LanguageService.Load("en-US");
        try
        {
            var requests = new Script(Reply("""{"code":220,"msg":"private-error"}"""), Reply("""{"code":200,"data":[]}"""),
                Reply(Roles), Reply(Second), Reply(Roles), Reply("<not-json>"));
            using var http = new HttpClient(requests);
            var account = Account();
            var vm = Create(http, () => account);
            vm.SetPageActive(true);
            vm.SyncCommand.Execute(null);
            await vm.CurrentLoad;
            Assert.StartsWith("Could not load Commandants", vm.StatusText, StringComparison.Ordinal);
            Assert.DoesNotContain("private-error", vm.StatusText, StringComparison.Ordinal);
            vm.SyncCommand.Execute(null);
            await vm.CurrentLoad;
            Assert.StartsWith("No PGR Commandants linked", vm.StatusText, StringComparison.Ordinal);
            for (var i = 0; i < 2; i++)
            {
                vm.SyncCommand.Execute(null);
                await vm.CurrentLoad;
                Assert.StartsWith("Daily progress is unavailable", vm.StatusText, StringComparison.Ordinal);
                Assert.Empty(vm.Progress);
                Assert.Equal("91", vm.Selected!.Level);
                Assert.False(vm.IsBusy);
            }
            Assert.Equal(6, requests.Calls.Count);
        }
        finally { LanguageService.Load("zh-Hans"); }
    }

    private static KuroAccount Account() => new() { UserId = "21", Nickname = "测试账号", Token = "fixture" };
    private static PunishRolesViewModel Create(HttpClient http, Func<KuroAccount?> account) =>
        new(new KuroClient(http), account, new WikiClient(http), new WeakReferenceMessenger());
    private static TaskCompletionSource<HttpResponseMessage> Deferred() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static HttpResponseMessage Response(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };
    private static Task<HttpResponseMessage> Reply(string json) => Task.FromResult(Response(json));

    private static string?[] Visible(Control view)
    {
        Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        return view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToArray();
    }

    private static void Click(Window window, Button button)
    {
        window.UpdateLayout();
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class Script(params Task<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        public List<(string Path, bool Authenticated)> Calls { get; } = [];
        public List<string> Forms { get; } = [];
        public List<CancellationToken> Tokens { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var index = Calls.Count;
            Calls.Add((request.RequestUri!.AbsolutePath, request.Headers.Contains("token")));
            Tokens.Add(ct);
            Forms.Add(await request.Content!.ReadAsStringAsync(ct));
            return await replies[index];
        }
    }
}

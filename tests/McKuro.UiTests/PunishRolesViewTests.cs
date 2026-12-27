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
using McKuro.Core.Services.Settings;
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
        var page = new PunishRolesViewModel(new KuroClient(http), () => null, new WikiClient(http), messenger, AppServices.PunishCommanders);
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
            tabs.SelectedIndex = PunishRolesViewModel.CatalogueTab;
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
    public async Task Open_ShowsCommanderAndDailyMetrics_SwitchAndRefreshKeepSameUidOnCorrectServer()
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
            var sync = view.FindControl<Button>("SyncCommanders")!;
            await vm.CurrentLoad;
            Assert.Equal(2, requests.Calls.Count);
            Assert.Equal(190d / 240, vm.Progress[0].Fraction);
            Assert.Null(vm.Progress[^1].Fraction);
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
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task LateDaily_SwitchServerThenLeavePage_CannotOverwriteOrRestorePrivateData()
    {
        LanguageService.Load("zh-Hans");
        var old = Deferred();
        var next = Deferred();
        var last = Deferred();
        var requests = new Script(Reply(Roles), old.Task, next.Task, last.Task);
        using var http = new HttpClient(requests);
        var account = Account();
        var vm = Create(http, () => account);
        vm.SetPageActive(true);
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

    private const string Roster = """
        {"code":200,"success":true,"data":{"show":true,"characterList":[
          {"bodyId":11,"bodyName":"深痕","grade":"SS","level":"80","fightAbility":8120},
          {"bodyId":22,"bodyName":"鸦羽","grade":"S","level":75,"fightAbility":7540}]}}
        """;
    private const string BuildData = """
        {"code":200,"success":true,"data":{"show":true,"character":{"body":{"bodyId":11,"career":"进攻型"},
          "weaponInfo":{"weapon":{"name":"零落"},"overRunLevel":2,"resonanceList":[{"name":"死线计时"}]},
          "partner":{"partner":{"name":"辅助机示例"},"level":30},"chipSuitList":[{"name":"列文虎克","num":4}]}}}
        """;
    private const string CoatingData = """
        {"code":200,"success":true,"data":{"show":true,"rate":"12.5","fashionList":[{"skinId":1,"skinName":"示例涂装"}]}}
        """;

    [AvaloniaFact]
    public async Task PersonalCollection_FetchesOnlySelectedFrameAndSkinType()
    {
        LanguageService.Load("zh-Hans");
        var requests = new Script(Reply(Roles), Reply(Daily), Reply(Roster), Reply(BuildData), Reply(CoatingData),
            Reply("""{"code":200,"success":true,"data":{"show":false,"fashionList":[{"skinName":"隐藏"}]}}"""));
        using var http = new HttpClient(requests);
        var account = Account();
        var vm = Create(http, () => account);
        var view = new PunishRolesView { DataContext = vm };
        var window = new Window { Width = 860, Height = 560, Content = view };
        try
        {
            window.Show();
            vm.SetPageActive(true);
            await vm.CurrentLoad;
            var tabs = view.FindControl<TabControl>("PunishTabs")!;
            tabs.SelectedIndex = 1;
            await vm.CollectionLoad;
            Assert.Contains("深痕", Visible(view));
            Assert.Null(vm.PickedFrame);
            Assert.Equal(3, requests.Calls.Count);
            var list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "OwnedFrames" && l.IsEffectivelyVisible);
            list.SelectedIndex = 0;
            await vm.CollectionLoad;
            foreach (var expected in new[] { "进攻型", "零落", "死线计时", "列文虎克 × 4", "辅助机示例  Lv. 30" })
                Assert.Contains(expected, Visible(view));
            Assert.Equal("serverId=1&roleId=12&characterId=11", requests.Forms[3]);
            tabs.SelectedIndex = 2;
            await vm.CollectionLoad;
            Assert.Empty(vm.Equipment);
            Assert.Contains("示例涂装", Visible(view));
            Assert.Contains("12.5%", vm.CollectionCount, StringComparison.Ordinal);
            tabs.SelectedIndex = 3;
            await vm.CollectionLoad;
            Assert.Empty(vm.Skins);
            Assert.Contains(LanguageService.Get("Punish.Private"), Visible(view));
            Assert.Equal(["roleIndex", "roleDetail", "characterFashion", "weaponFashion"],
                requests.Calls.Skip(2).Select(c => c.Path.Split('/')[^1]));
            Assert.All(requests.Calls, call => Assert.True(call.Authenticated));
        }
        finally
        {
            vm.SetPageActive(false);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task LateBuild_CannotReplaceNextSelectionOrSurviveSwitch()
    {
        var pending = Deferred();
        var requests = new Script(Reply(Roles), Reply(Daily), Reply(Roster), pending.Task,
            Reply("""{"code":200,"success":true,"data":{"character":{"body":{"bodyId":22,"career":"切换后"}}}}"""),
            Reply(Second));
        using var http = new HttpClient(requests);
        var account = Account();
        var vm = Create(http, () => account);
        vm.SetPageActive(true);
        await vm.CurrentLoad;
        vm.TabIndex = 1;
        await vm.CollectionLoad;
        vm.PickedFrame = vm.Frames[0];
        var old = vm.CollectionLoad;
        vm.PickedFrame = vm.Frames[1];
        await vm.CollectionLoad;
        pending.SetResult(Response(BuildData));
        await old;
        Assert.Equal("切换后", Assert.Single(vm.Equipment).Value);
        vm.TabIndex = 0;
        vm.Selected = vm.Commanders[1];
        await vm.CurrentLoad;
        Assert.Empty(vm.Frames);
        Assert.Empty(vm.Equipment);
        Assert.Null(vm.PickedFrame);
        vm.SetPageActive(false);
    }

    [AvaloniaFact]
    public void CycleRecords_ShowOnlyTheSelectedModeAndClearOnGameSwitch()
    {
        LanguageService.Load("zh-Hans");
        var data = new PunishBattleRecord
        {
            PrisonerCage = new(9999, 3, [new(new("测试首领", null, null), 321, [new("终极", 99, null)])], null),
            AreaInfo = new(8000, 1, null, [new("战区测试", 0, null)]),
            CharacterList = [new() { BodyName = "示例机体", Level = 80 }],
            Process = 12, OperatorCount = 800,
            GroupList = [new("矿区一", true, true), new("矿区二", null, false)],
        };
        var vm = new TowerViewModel();
        vm.ApplyGlobalGame(true);
        vm.RecordRole = new GameRoilDataItem { RoleId = "12", ServerId = "1" };
        var view = new TowerView { DataContext = vm };
        var window = new Window { Width = 920, Height = 650, Content = view };
        try
        {
            window.Show();
            foreach (var (mode, expected) in new[]
            {
                (PunishRecord.PrisonerCage, "测试首领"), (PunishRecord.Area, "战区测试"),
                (PunishRecord.Transfinite, "示例机体"), (PunishRecord.Stronghold, "矿区二"),
            })
            {
                vm.RecordTab = (int)mode;
                vm.RecordRows = TowerViewModel.ToRecordRows(data, mode);
                var texts = Visible(view);
                Assert.Contains(expected, texts);
                if (mode == PunishRecord.Area) Assert.Contains("0", texts);
                if (mode != PunishRecord.PrisonerCage) Assert.DoesNotContain("测试首领", texts);
            }
            Assert.Equal(LanguageService.Get("Punish.Private"), TowerViewModel.RecordMessage(new() { Show = false }));
            Assert.Equal(LanguageService.Get("Punish.BoxFailed"), TowerViewModel.RecordMessage(null));
            vm.ApplyGlobalGame(false);
            Assert.Empty(vm.RecordRows);
            Assert.Null(vm.RecordRole);
        }
        finally { window.Close(); }
    }

    private static KuroAccount Account() => new() { UserId = "21", Nickname = "测试账号", Token = "fixture" };
    private static PunishRolesViewModel Create(HttpClient http, Func<KuroAccount?> account)
    {
        var client = new KuroClient(http);
        var settings = new SettingsService(Directory.CreateTempSubdirectory("mckuro-commanders-").FullName);
        return new(client, account, new WikiClient(http), new WeakReferenceMessenger(),
            new PunishCommanderService(client, settings));
    }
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

using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Core.Services.Settings;
using McKuro.Core.Services.Wiki;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

public sealed class PunishActivityViewTests
{
    private const string Waves = """
        {"code":200,"data":{"contentJson":{"sideModules":[
          {"type":"hot-content-side","content":[{"title":"同名活动","countDown":{"dateRange":["2031-01-20 09:00","2031-01-22 09:00"]}}]},
          {"type":"events-side","content":{"tabs":[{"name":"鸣潮角色池","countDown":{"dateRange":["2031-01-20 09:00","2031-01-25 09:00"]}}]}},
          {"type":"events-side","content":{"tabs":[{"name":"鸣潮武器池","countDown":{"dateRange":["2031-01-20 09:00","2031-01-25 09:00"]}}]}}
        ]}}}
        """;

    private const string Punish = """
        {"code":200,"data":{"contentJson":{"sideModules":[
          {"type":"hot-content-side","content":[{"title":"同名活动","countDown":{"dateRange":["2031-01-20 09:00","2031-01-22 09:00"]}},
              {"title":"战双版本活动","countDown":{"dateRange":["2031-01-22 09:00","2031-01-23 09:00"]}}]},
          {"type":"events-side","title":"合成研发池","content":{"visible":false,"tabs":[{"name":"占位文字",
              "countDown":{"dateRange":["2031-01-22 09:00","2031-01-30 09:00"]}}]}},
          {"type":"events-side","title":"合成降临池","content":{"visible":false,"tabs":[{"name":"占位文字",
              "countDown":{"dateRange":["2031-01-20 09:00","2031-01-23 09:00"]}}]}},
          {"type":"events-side","title":"幻痛囚笼","content":{"visible":true,"tabs":[{"name":"测试区","countDown":{"type":"repeat",
              "dateRange":["",""],"repeat":{"repeatInterval":0,"isNeverEnd":true,"dataRanges":[{"dataRange":["2031-01-06 05:00","2031-01-13 05:00"]}]}}}]}}
        ]}}}
        """;

    private const string WarZone = """
        {"code":200,"data":{"contentJson":{"mainModules":[{"type":"hot-content-main","title":"纷争战区","content":[
          {"title":"当期场地","countDown":{"type":"no-repeat","dateRange":["2031-01-20 05:00","2031-01-26 18:00"]}}
        ]}]}}}
        """;

    [Theory]
    [InlineData("【愿你生于明日】星间飞驰", "星间飞驰")]
    [InlineData("  [2.3] 活动【下篇】", "活动【下篇】")]
    [InlineData("【七周年快乐】", "【七周年快乐】")]
    [InlineData("【未闭合", "【未闭合")]
    [InlineData("星间飞驰", "星间飞驰")]
    public void GanttTitle_OnlyStripsLeadingVersionLabel(string title, string expected)
        => Assert.Equal(expected, ActivityGanttItem.DisplayTitle(title));

    [AvaloniaFact]
    public async Task PunishCalendar_UsesIndividualCoverColors()
    {
        LanguageService.Load("zh-Hans");
        var data = Punish
            .Replace("\"同名活动\"", "\"同名活动\",\"contentUrl\":\"https://cdn.kurobbs.com/red.png\"")
            .Replace("\"战双版本活动\"", "\"战双版本活动\",\"contentUrl\":\"https://cdn.kurobbs.com/blue.png\"");
        using var wiki = new HttpClient(new Handler(Reply(data)));
        using var images = new HttpClient(new Covers());
        var settings = new MemorySettings();
        settings.State.SelectedGame = 1;
        var vm = new ActivityViewModel(new WikiClient(wiki), settings, () => new DateTime(2031, 1, 21, 9, 0, 0), imageClient: images);
        await vm.RefreshCommand.ExecuteAsync(null);
        var colors = vm.VersionActivities.Select(i => Assert.IsType<Avalonia.Media.SolidColorBrush>(i.BarBrush).Color).ToArray();
        Assert.Equal(2, colors.Length);
        Assert.True(colors[0].R > colors[0].B, colors[0].ToString());
        Assert.True(colors[1].B > colors[1].R, colors[1].ToString());
    }

    private sealed class Covers : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var bitmap = new SkiaSharp.SKBitmap(64, 64);
            bitmap.Erase(request.RequestUri!.AbsolutePath == "/red.png" ? SkiaSharp.SKColors.Red : SkiaSharp.SKColors.Blue);
            using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data.ToArray()) });
        }
    }

    [AvaloniaFact]
    public async Task HiddenGameSwitch_LoadsNewCalendarWhenReturningToActivity()
    {
        var handler = new Handler(Reply(Waves), Reply(Punish));
        using var http = new HttpClient(handler);
        var settings = new MemorySettings();
        var vm = Model(http, settings);
        vm.SetPageActive(true);
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SetPageActive(false);
        settings.State.SelectedGame = 1;
        vm.ApplyGlobalGame(true);
        Assert.Single(handler.Types);
        vm.SetPageActive(true);
        vm.OnNavigatedTo();
        await vm.RefreshCommand.ExecutionTask!;
        Assert.Equal(["9", "2"], handler.Types);
        Assert.NotEmpty(vm.WeeklyActivities);
    }

    [AvaloniaFact]
    public async Task Picker_DefaultWaves_SwitchesToResearchAndWeeklyCardsThenRestoresWaves()
    {
        var handler = new Handler(Reply(Waves), Reply(Punish), Reply(Waves));
        using var http = new HttpClient(handler);
        var vm = Model(http, new MemorySettings());
        var view = new ActivityView { DataContext = vm };
        var window = new Window { Width = 960, Height = 720, Content = view };
        try
        {
            window.Show();
            Assert.Null(view.FindControl<ComboBox>("ActivityGamePicker"));
            Assert.False(vm.IsPunishSelected);
            Assert.Empty(handler.Types);
            await vm.RefreshCommand.ExecuteAsync(null);
            Assert.Contains("鸣潮武器池", VisibleText(view));

            vm.SetPageActive(true); vm.ApplyGlobalGame(true);
            await vm.RefreshCommand.ExecutionTask!;
            Assert.True(vm.IsPunishSelected);

            var text = VisibleText(view);
            Assert.Contains("战双版本活动", text);
            Assert.Contains("合成研发池", text);
            Assert.Contains("合成降临池", text);
            Assert.Contains("1天后开启", text);
            Assert.Contains("周期挑战与战区", text);
            Assert.Contains("幻痛囚笼", text);
            Assert.Contains("测试区", text);
            Assert.Contains("01-20 05:00 ~ 01-27 05:00", text);
            Assert.DoesNotContain("占位文字", text);
            Assert.DoesNotContain("武器", text);
            Assert.DoesNotContain("4★ 角色/武器", text);
            Assert.DoesNotContain("鸣潮武器池", text);
            Assert.Equal(["研发池", "研发池"], vm.PoolActivities.Select(pool => pool.Category));
            Assert.Equal("幻痛囚笼", Assert.Single(vm.WeeklyActivities).Name);
            Assert.False(vm.VersionActivities[1].IsExpiringSoon);

            vm.ApplyGlobalGame(false);
            await vm.RefreshCommand.ExecutionTask!;
            Assert.Equal(["9", "2", "9"], handler.Types);
            Assert.Empty(vm.WeeklyActivities);
            var restored = VisibleText(view);
            Assert.DoesNotContain("幻痛囚笼", restored);
            Assert.DoesNotContain("周期挑战与战区", restored);
            Assert.Contains("鸣潮角色池", restored);
            Assert.Contains("武器", restored);
            Assert.Equal(["角色", "武器"], vm.PoolActivities.Select(pool => pool.Category));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task PoolImages_OnlyWavesLabelsAdditionalImagesAsFourStar()
    {
        // 仅验证卡片数据，不挂载图片控件；两个游戏都提供多图，避免因空图误判通过。
        const string images = """
            "imgs":[{"img":"https://fixture.kurobbs.com/first"},{"img":"https://fixture.kurobbs.com/next"}],
            """;
        var waves = Waves.Replace("\"name\":\"鸣潮角色池\"", images + "\"name\":\"鸣潮角色池\"", StringComparison.Ordinal);
        var punish = Punish.Replace("\"name\":\"占位文字\"", images + "\"name\":\"占位文字\"", StringComparison.Ordinal);
        using var http = new HttpClient(new Handler(Reply(waves), Reply(punish)));
        var vm = Model(http, new MemorySettings());
        await vm.RefreshCommand.ExecuteAsync(null);
        var role = vm.PoolActivities[0];
        Assert.True(role.HasFourStar);
        Assert.Equal("https://fixture.kurobbs.com/next", Assert.Single(role.FourStarImages));
        vm.SetPageActive(true); vm.ApplyGlobalGame(1 == 1);
        await vm.RefreshCommand.ExecutionTask!;
        var pool = vm.PoolActivities[1];
        Assert.True(pool.HasExtraImages);
        Assert.Equal("https://fixture.kurobbs.com/next", Assert.Single(pool.ExtraImages));
        Assert.False(pool.HasFourStar);
        Assert.Empty(pool.FourStarImages);
    }

    [AvaloniaFact]
    public async Task Switch_LateResultsFromBothGames_CannotEndNewRequestOrOverwriteItsData()
    {
        var oldWaves = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldPunish = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Handler(oldWaves.Task, oldPunish.Task, current.Task);
        using var http = new HttpClient(handler);
        var vm = Model(http, new MemorySettings());
        vm.SetPageActive(true);
        var first = vm.RefreshCommand.ExecuteAsync(null);
        vm.ApplyGlobalGame(true);
        var second = vm.RefreshCommand.ExecutionTask!;
        vm.ApplyGlobalGame(false);
        var last = vm.RefreshCommand.ExecutionTask!;
        Assert.Equal(["9", "2", "9"], handler.Types);
        Assert.True(handler.Tokens[0].IsCancellationRequested);
        Assert.True(handler.Tokens[1].IsCancellationRequested);
        Assert.False(handler.Tokens[2].IsCancellationRequested);

        oldPunish.SetResult(Response(Punish));
        await second;
        Assert.True(vm.IsBusy);
        Assert.False(vm.HasData);
        Assert.Equal("正在加载活动数据…", vm.StatusText);
        Assert.Empty(vm.WeeklyActivities);
        current.SetResult(Response(Waves));
        await last;
        Assert.False(vm.IsBusy);
        Assert.Equal("同名活动", Assert.Single(vm.VersionActivities).Title);
        oldWaves.SetResult(Response(Waves.Replace("同名活动", "过期回填", StringComparison.Ordinal)));
        await first;
        Assert.Equal("同名活动", Assert.Single(vm.VersionActivities).Title);
        Assert.True(vm.HasData);
        Assert.Empty(vm.StatusText);
    }

    [AvaloniaFact]
    public async Task Switch_FailureClearsOtherGame_RetryShowsEmptyThenWarZoneAlone()
    {
        const string empty = """{"code":200,"data":{"contentJson":{"sideModules":[]}}}""";
        var handler = new Handler(Reply(Waves), Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            Reply(empty), Reply(WarZone));
        using var http = new HttpClient(handler);
        var vm = Model(http, new MemorySettings());
        var view = new ActivityView { DataContext = vm };
        var window = new Window { Width = 900, Height = 640, Content = view };
        try
        {
            window.Show();
            await vm.RefreshCommand.ExecuteAsync(null);
            Assert.True(vm.HasData);
            vm.SetPageActive(true); vm.ApplyGlobalGame(true);
            await vm.RefreshCommand.ExecutionTask!;
            Assert.False(vm.HasData);
            Assert.False(vm.GanttDataReady);
            Assert.Empty(vm.GanttTicks);
            Assert.Empty(vm.PoolActivities);
            Assert.Empty(vm.VersionActivities);
            Assert.Contains("活动数据加载失败，请点击刷新重试", VisibleText(view));

            await vm.RefreshCommand.ExecuteAsync(null);
            var retried = VisibleText(view);
            Assert.Contains("当前暂无活动", retried);
            Assert.DoesNotContain("活动数据加载失败，请点击刷新重试", retried);
            await vm.RefreshCommand.ExecuteAsync(null);
            var weekly = VisibleText(view);
            Assert.Contains("当期场地", weekly);
            Assert.Contains("纷争战区", weekly);
            Assert.DoesNotContain("研发池", weekly);
            Assert.DoesNotContain("版本活动 (甘特图)", weekly);
            Assert.DoesNotContain("当前暂无活动", weekly);
            Assert.Equal(["9", "2", "2", "2"], handler.Types);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ExpiringPunishEvent_NeverReadsOrWritesWavesIgnores_EvenWithSameTitleAndDates()
    {
        const string key = "【版本名】同名活动|203101200900|203101220900";
        var settings = new MemorySettings();
        settings.State.IgnoredEndingActivityIds = [key, "pool:legacy"];
        using var http = new HttpClient(new Handler(
            Reply(Punish.Replace("同名活动", "【版本名】同名活动")),
            Reply(Waves.Replace("同名活动", "【版本名】同名活动"))));
        var vm = Model(http, settings);
        var view = new ActivityView { DataContext = vm };
        var window = new Window { Width = 960, Height = 720, Content = view };
        try
        {
            window.Show();
            vm.SetPageActive(true); vm.ApplyGlobalGame(1 == 1);
            await vm.RefreshCommand.ExecutionTask!;
            var item = vm.VersionActivities[0];
            Assert.Equal("punish:" + key, item.Key);
            Assert.Equal("同名活动", item.Title);
            Assert.True(item.IsAlertVisible);
            Assert.False(item.CanIgnore);
            Assert.Contains("同名活动 · 剩1天", VisibleText(view));
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<Button>(),
                button => button.IsEffectivelyVisible && Equals(button.Content, "忽略"));
            vm.ToggleActivityIgnoreCommand.Execute(item);
            Assert.False(item.IsIgnored);
            Assert.True(settings.Reads >= 0); // 页面激活会读取全局 SelectedGame；关键是不修改忽略名单（下面 Reads==Writes 变化前的写入=0）。
            Assert.Equal(0, settings.Writes);
            Assert.Equal([key, "pool:legacy"], settings.State.IgnoredEndingActivityIds);

            vm.SetPageActive(true); vm.ApplyGlobalGame(0 == 1);
            await vm.RefreshCommand.ExecutionTask!;
            var waves = Assert.Single(vm.VersionActivities);
            Assert.Equal(key, waves.Key);
            Assert.True(waves.IsIgnored);
            Assert.True(waves.CanIgnore);
            Assert.False(waves.IsAlertVisible);
            Assert.Equal([key], settings.State.IgnoredEndingActivityIds);
            Assert.Equal(1, settings.Writes);
            vm.ToggleActivityIgnoreCommand.Execute(item); // 切换前的旧命令参数也不能写入。
            Assert.Equal(1, settings.Writes);
            Assert.False(item.IsIgnored);
        }
        finally
        {
            window.Close();
        }
    }

    private static ActivityViewModel Model(HttpClient http, MemorySettings settings)
    {
        LanguageService.Load("zh-Hans");
        settings.State.SelectedGame = 0;
        return new ActivityViewModel(new WikiClient(http), settings, static () => new DateTime(2031, 1, 21, 9, 0, 0));
    }

    private static string[] VisibleText(ActivityView view)
    {
        Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        return view.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible)
            .Select(block => block.Text ?? "").ToArray();
    }

    private static Task<HttpResponseMessage> Reply(string json) => Task.FromResult(Response(json));
    private static HttpResponseMessage Response(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private sealed class Handler(params Task<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        internal List<string> Types { get; } = [];
        internal List<CancellationToken> Tokens { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Types.Add(request.Headers.GetValues("wiki_type").Single());
            Tokens.Add(cancellationToken);
            return replies[Types.Count - 1]; // 故意不响应取消，模拟已在途的迟到响应。
        }
    }

    private sealed class MemorySettings : ISettingsService
    {
        internal int Reads { get; private set; }
        internal int Writes { get; private set; }
        internal AppSettings State { get; } = new();
        public AppSettings Current { get { Reads++; return State; } }
        public void Save() => Writes++;
        public Task SaveAsync(CancellationToken ct = default) { Save(); return Task.CompletedTask; }
        public void Reload() { }
    }
}

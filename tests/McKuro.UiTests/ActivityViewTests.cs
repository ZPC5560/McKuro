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

public sealed class ActivityViewTests
{
    private const string DatedPage = """
        {"code":200,"data":{"contentJson":{"sideModules":[
          {"type":"hot-content-side","content":[
            {"title":"版本活动样例","countDown":{"dateRange":["2020-12-01 04:00:00","2020-12-20 04:00:00"]}}
          ]},
          {"type":"events-side","content":{"tabs":[
            {"name":"角色卡池样例","countDown":{"dateRange":["2020-12-01 04:00:00","2020-12-20 04:00:00"]}}
          ]}}
        ]}}}
        """;

    [AvaloniaFact]
    public async Task Refresh_AllEntriesExpired_ReplacesLoadingWithEmptyState()
    {
        var reply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new WikiHandler(reply.Task));
        var (view, window) = CreatePage(http);
        try
        {
            window.Show();
            var refresh = RefreshButton(view);
            var load = Assert.IsType<ActivityViewModel>(view.DataContext).RefreshCommand.ExecuteAsync(null);
            Assert.False(refresh.IsEnabled);
            Assert.Contains("正在加载活动数据…", VisibleText(view));
            Assert.DoesNotContain("当前暂无活动", VisibleText(view));

            reply.SetResult(WikiReply(DatedPage));
            await load;

            var text = VisibleText(view);
            Assert.Contains("当前暂无活动", text);
            Assert.DoesNotContain("正在加载活动数据…", text);
            Assert.DoesNotContain("版本活动样例", text);
            Assert.DoesNotContain("角色卡池样例", text);
            Assert.True(refresh.IsEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Refresh_RequestFailsThenSucceedsWithoutActivityModules_ShowsErrorThenEmptyState()
    {
        const string noModules = """{"code":200,"data":{"contentJson":{"sideModules":[]}}}""";
        using var http = new HttpClient(new WikiHandler(
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            Task.FromResult(WikiReply(noModules))));
        var (view, window) = CreatePage(http);
        try
        {
            window.Show();
            var vm = Assert.IsType<ActivityViewModel>(view.DataContext);
            await vm.RefreshCommand.ExecuteAsync(null);

            var failedText = VisibleText(view);
            Assert.Contains("活动数据加载失败，请点击刷新重试", failedText);
            Assert.DoesNotContain("当前暂无活动", failedText);
            Assert.DoesNotContain("正在加载活动数据…", failedText);
            Assert.True(RefreshButton(view).IsEnabled);

            await vm.RefreshCommand.ExecuteAsync(null);

            var retriedText = VisibleText(view);
            Assert.Contains("当前暂无活动", retriedText);
            Assert.DoesNotContain("活动数据加载失败，请点击刷新重试", retriedText);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Refresh_UnexpiredEntries_ShowsBothActivitySections()
    {
        var upcomingPage = DatedPage.Replace("2020-", "2099-", StringComparison.Ordinal);
        using var http = new HttpClient(new WikiHandler(Task.FromResult(WikiReply(upcomingPage))));
        var (view, window) = CreatePage(http);
        try
        {
            window.Show();
            var vm = Assert.IsType<ActivityViewModel>(view.DataContext);
            await vm.RefreshCommand.ExecuteAsync(null);

            var text = VisibleText(view);
            Assert.Contains("版本活动样例", text);
            Assert.Contains("角色卡池样例", text);
            Assert.DoesNotContain("当前暂无活动", text);
            Assert.DoesNotContain("正在加载活动数据…", text);
        }
        finally
        {
            window.Close();
        }
    }

    private static (ActivityView View, Window Window) CreatePage(HttpClient http)
    {
        LanguageService.Load("zh-Hans");
        var view = new ActivityView { DataContext = new ActivityViewModel(new WikiClient(http), new InMemorySettings()) };
        return (view, new Window { Width = 1000, Height = 640, Content = view });
    }

    private static Button RefreshButton(ActivityView view) =>
        Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "刷新"));

    private static string[] VisibleText(ActivityView view)
    {
        Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        return view.GetVisualDescendants().OfType<TextBlock>()
            .Where(block => block.IsEffectivelyVisible)
            .Select(block => block.Text ?? "")
            .ToArray();
    }

    private static HttpResponseMessage WikiReply(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private sealed class WikiHandler(params Task<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        private readonly Queue<Task<HttpResponseMessage>> _replies = new(replies);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            _replies.Dequeue().WaitAsync(cancellationToken);
    }

    private sealed class InMemorySettings : ISettingsService
    {
        public AppSettings Current { get; } = new();
        public void Save() { }
        public Task SaveAsync(CancellationToken ct = default) => Task.CompletedTask;
        public void Reload() { }
    }
}

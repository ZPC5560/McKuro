using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Core.Services.Wiki;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;

namespace McKuro.UiTests;

public sealed class PunishCatalogueViewTests
{
    // 合成条目省略远端头像，详情使用本地委托，不访问浏览器或网络。
    private const string Catalogue = """
        {"code":200,"data":{"results":{"pages":1,"records":[
          {"entryId":71,"name":"Atlas·甲","content":{"relateTagIds":["1","2","5","7"]}},
          {"entryId":72,"name":"Atlas·乙","content":{"relateTagIds":["1","3","4","6"],"linkUrl":"https://example.invalid/"}},
          {"entryId":73,"name":"样例·丙","content":{"relateTagIds":["1","4","5"]}}
        ]},"tagTree":{"id":1030,"children":[
          {"id":18,"children":[{"id":1,"name":"S"}]},
          {"id":45,"children":[{"id":2,"name":"火"},{"id":3,"name":"混合"},{"id":4,"name":"冰"}]},
          {"id":195,"children":[{"id":5,"name":"装甲型"},{"id":6,"name":"进攻型"}]},
          {"id":612,"children":[{"id":7,"name":"焚烧"}]}
        ]}}}
        """;

    private const string Empty = """{"code":200,"data":{"results":{"pages":0,"records":[]}}}""";

    [AvaloniaFact]
    public async Task Catalogue_SearchAndAttribute_IntersectLocallyAndResetSelection()
    {
        var handler = new Replies(Task.FromResult(Reply(Catalogue)));
        using var http = new HttpClient(handler);
        var (vm, view, window) = MakePanel(http);
        try
        {
            window.Show();
            Assert.Empty(handler.Tokens);
            vm.SetPageActive(true);
            await vm.RefreshCommand.ExecutionTask!;
            var text = VisibleText(view);
            Assert.Contains("库街区公开图鉴，不代表你已拥有的角色。", text);
            Assert.Contains("显示 3 / 3 个角色", text);
            Assert.Contains("装甲型", text);
            Assert.Contains("焚烧", text);

            var search = view.FindControl<TextBox>("CharacterSearch")!;
            var picker = view.FindControl<ComboBox>("AttributeFilter")!;
            var list = view.FindControl<ListBox>("Characters")!;
            Assert.Equal("全部属性", picker.SelectedItem);
            Assert.Equal(0, list.SelectedIndex);
            list.SelectedIndex = 1;
            Assert.Contains("进攻型", VisibleText(view));
            Assert.DoesNotContain("焚烧", VisibleText(view));
            search.Text = "  atlAS  ";
            Assert.Contains("显示 2 / 3 个角色", VisibleText(view));
            picker.SelectedItem = "冰";
            Assert.Contains("显示 1 / 3 个角色", VisibleText(view));
            Assert.Equal(72L, Assert.Single(vm.Entries).EntryId);
            Assert.Equal("混合 / 冰", vm.SelectedEntry?.AttributeText);
            Assert.True(PanelButton(view, "在库街区查看详情").IsEffectivelyVisible);

            search.Text = "不存在";
            Assert.Contains("没有匹配的角色，请更改名称或重置筛选。", VisibleText(view));
            Assert.Null(vm.SelectedEntry);
            Assert.False(list.IsEffectivelyVisible);
            PanelButton(view, "重置筛选").Command!.Execute(null);
            Assert.Contains("显示 3 / 3 个角色", VisibleText(view));
            Assert.Equal("全部属性", picker.SelectedItem);
            Assert.True(string.IsNullOrEmpty(search.Text));
            Assert.Equal(72L, vm.SelectedEntry?.EntryId);
            Assert.Equal(1, list.SelectedIndex);
            vm.SetPageActive(false);
            vm.SetPageActive(true);
            Assert.Single(handler.Tokens);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Refresh_FailureEmptyRetryAndStaleData_AreDistinctAndDoNotExposeResponseText()
    {
        var pending = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        const string failure = """{"code":403,"msg":"private-response"}""";
        var handler = new Replies(pending.Task, Task.FromResult(Reply(Empty)), Task.FromResult(Reply(Catalogue)),
            Task.FromResult(Reply(failure)));
        using var http = new HttpClient(handler);
        var (vm, view, window) = MakePanel(http);
        try
        {
            window.Show();
            vm.SetPageActive(true);
            vm.SetPageActive(true);
            Assert.Single(handler.Tokens);
            Assert.Contains("正在加载图鉴…", VisibleText(view));
            var refresh = PanelButton(view, "刷新");
            Assert.False(refresh.IsEffectivelyEnabled);
            pending.SetResult(Reply(failure));
            await vm.RefreshCommand.ExecutionTask!;
            Assert.Contains("图鉴加载失败，请点击刷新重试。", VisibleText(view));
            Assert.DoesNotContain("private-response", vm.StatusText, StringComparison.Ordinal);
            Assert.True(refresh.IsEffectivelyEnabled);
            refresh.Command!.Execute(null);
            await vm.RefreshCommand.ExecutionTask!;
            Assert.Contains("库街区暂无角色图鉴条目。", VisibleText(view));

            vm.SetPageActive(false);
            vm.SetPageActive(true);
            await vm.RefreshCommand.ExecutionTask!;
            Assert.Contains("显示 3 / 3 个角色", VisibleText(view));
            vm.SelectedEntry = vm.Entries[1];
            await vm.RefreshCommand.ExecuteAsync(null);
            Assert.Contains("刷新失败，仍显示上次加载的图鉴。", VisibleText(view));
            Assert.Equal(72L, vm.SelectedEntry?.EntryId);
            Assert.Contains("进攻型", VisibleText(view));
            Assert.True(refresh.IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SetPageActive_CancelsOldLoads_AndIgnoresLateCompletionsAcrossReentry()
    {
        var first = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var latest = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new Replies(first.Task, second.Task, latest.Task);
        using var http = new HttpClient(handler);
        var vm = new PunishCatalogueViewModel(new WikiClient(http));
        Assert.False(vm.RefreshCommand.CanExecute(null));
        vm.SetPageActive(true);
        var old = vm.RefreshCommand.ExecutionTask!;
        vm.SetPageActive(false);
        Assert.False(vm.IsBusy);
        vm.SetPageActive(true);
        var previous = vm.RefreshCommand.ExecutionTask!;
        vm.SetPageActive(false);
        vm.SetPageActive(true);
        var current = vm.RefreshCommand.ExecutionTask!;
        Assert.True(handler.Tokens[0].IsCancellationRequested);
        Assert.True(handler.Tokens[1].IsCancellationRequested);
        Assert.False(handler.Tokens[2].IsCancellationRequested);
        second.SetResult(Reply(Catalogue));
        await previous;
        Assert.True(vm.IsBusy);
        Assert.Empty(vm.Entries);
        latest.SetResult(Reply(Catalogue.Replace("Atlas·甲", "最新条目", StringComparison.Ordinal)));
        await current;
        first.SetResult(Reply(Empty));
        await old;
        Assert.False(vm.IsBusy);
        Assert.Equal("最新条目", vm.SelectedEntry?.Name);
        Assert.True(vm.RefreshCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task OpenDetail_OnlyUsesOfficialSelection_AndDiscardsErrorsForPreviousEntry()
    {
        using var http = new HttpClient(new Replies(Task.FromResult(Reply(Catalogue))));
        var vm = new PunishCatalogueViewModel(new WikiClient(http));
        vm.SetPageActive(true);
        await vm.RefreshCommand.ExecutionTask!;
        vm.SelectedEntry = vm.Entries[1];
        var opened = new List<Uri>();
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var obsolete = vm.OpenDetailAsync(uri => { opened.Add(uri); return pending.Task; });
        Assert.Equal("https://wiki.kurobbs.com/pns/item/72", Assert.Single(opened).AbsoluteUri);
        vm.SelectedEntry = vm.Entries[2];
        pending.SetResult(false);
        await obsolete;
        Assert.False(vm.OpenFailed);
        await vm.OpenDetailAsync(_ => throw new IOException("synthetic"));
        Assert.True(vm.OpenFailed);
        await vm.OpenDetailAsync(_ => Task.FromResult(true));
        Assert.False(vm.OpenFailed);
        vm.SetPageActive(false);
        await vm.OpenDetailAsync(uri => { opened.Add(uri); return Task.FromResult(true); });
        Assert.Single(opened);
    }

    private static (PunishCatalogueViewModel, PunishCatalogueView, Window) MakePanel(HttpClient http)
    {
        LanguageService.Load("zh-Hans");
        var vm = new PunishCatalogueViewModel(new WikiClient(http));
        var view = new PunishCatalogueView { DataContext = vm };
        return (vm, view, new Window { Width = 640, Height = 340, Content = view });
    }

    private static Button PanelButton(PunishCatalogueView view, string label) =>
        Assert.Single(view.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, label));

    private static string[] VisibleText(PunishCatalogueView view)
    {
        Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        return view.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible)
            .Select(block => block.Text ?? "").ToArray();
    }

    private static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private sealed class Replies(params Task<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        public List<CancellationToken> Tokens { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Tokens.Add(cancellationToken);
            // 故意不取消返回任务：验证在旧请求晚到时状态也不回退。
            return replies[Tokens.Count - 1];
        }
    }
}

using System.Net;
using McKuro.Core.Models.Wiki;
using McKuro.Core.Services.Wiki;

namespace McKuro.Tests;

public sealed class PunishActivityCalendarTests
{
    private static readonly DateTime Now = new(2031, 1, 21, 9, 0, 0);

    // 仅仿照公开数据的结构。非活动 id 的类型不稳定，active/visible 也不是档期是否有效的依据。
    private const string Calendar = """
        {"code":200,"success":true,"data":{"id":"1000000000000000001","contentJson":{
          "shortcuts":{"content":[{"id":93}]},"banner":[{"linkConfig":{"entryId":123}}],
          "sideModules":[
            {"type":"hot-content-side","id":123,"content":[
              {"title":"本期活动","active":false,"linkConfig":{"entryId":1000000000000000002},
               "contentUrl":"https://fixture.kurobbs.com/hot.png",
               "countDown":{"type":"no-repeat","dateRange":["2031-01-20 07:00","2031-02-01 05:00"]}},
              {"title":"已到截止时刻","countDown":{"type":"no-repeat","dateRange":["2031-01-08 07:00","2031-01-21 09:00"],
                "repeat":{"isNeverEnd":true,"repeatInterval":0,"dataRanges":[{"dataRange":["2030-01-01 05:00","2030-01-08 05:00"]}]}}},
              {"title":"无效区间","countDown":{"dateRange":["2031-01-28 05:00","2031-01-27 05:00"]}},
              {"title":"空日期","countDown":{"dateRange":[null,123]}},null]},
            {"type":"events-side","title":"幻痛囚笼","content":{"visible":true,"tabs":[
              {"name":"高级区","active":false,"countDown":{"type":"repeat","dateRange":["",""],
               "repeat":{"isNeverEnd":true,"endDate":"","repeatInterval":0,"dataRanges":[
                 {"progressType":1,"dataRange":["2031-01-06 05:00","2031-01-13 05:00"]}]}}},
              {"name":"终级区","active":true,"countDown":{"type":"repeat","dateRange":["",""],
               "repeat":{"isNeverEnd":true,"repeatInterval":0,"dataRanges":[
                 {"dataRange":["2031-01-06 05:00","2031-01-13 05:00"]}]}}}]}},
            {"type":"events-side","title":"样例研发池","id":"demo","content":{"visible":false,"tabs":[
              {"name":"高级区","imgs":[{"img":"https://fixture.kurobbs.com/a.png"},{"img":""},
                 {"img":"https://fixture.kurobbs.com/b.png"},{"img":"local.png"}],
               "countDown":{"type":"no-repeat","dateRange":["2031-01-21 08:00","2031-01-28 05:00"]}},
              {"name":"未配置分区"}]}},
            {"type":"events-side","title":"样例降临池","content":{"tabs":[
              {"name":"占位","countDown":{"dateRange":["2031-02-02 07:00:00","2031-02-09 07:00:00"]}}]}},
            {"type":"events-side","title":"历战映射","content":{"tabs":[
              {"name":"隐藏区","innerTabsVisbile":true,"innerTabs":[{"name":"增益甲","description":"合成说明"}],
               "countDown":{"type":"repeat","repeat":{"repeatInterval":0,"isNeverEnd":true,"dataRanges":[
                 {"dataRange":["2031-01-02 08:00","2031-01-16 08:00"]}]}}}]}},
            {"type":"events-side","title":"无效占位","content":{"tabs":[null,{"countDown":{"type":"repeat",
              "repeat":{"repeatInterval":0,"isNeverEnd":true,"dataRanges":[{"dataRange":["",""]}]}}}]}},
            {"type":"quick-entry","content":{}}],
          "mainModules":[{"type":"hot-content-main","title":"纷争战区","content":[
            {"title":"场地甲","active":false,"countDown":{"type":"no-repeat","dateRange":["2031-01-20 05:00","2031-01-26 18:00"],
              "repeat":{"isNeverEnd":false,"endDate":"2024-01-01 18:00","repeatInterval":7}}}]}]
        }}}
        """;

    [Fact]
    public async Task Fetch_OnePunishHomeRequest_SeparatesCalendarBannersAndWeeklyStages()
    {
        var handler = new HomeHandler(Calendar);
        using var http = new HttpClient(handler);
        var page = Assert.IsType<PunishActivityPage>(await new WikiClient(http).GetPunishActivityPageAsync(Now));

        Assert.Equal([(HttpMethod.Post, "/wiki/core/homepage/getPage", "2")], handler.Requests);
        var item = Assert.Single(page.VersionActivities);
        Assert.Equal("本期活动", item.Title);
        Assert.Equal(new DateTime(2031, 2, 1, 5, 0, 0), item.End);
        Assert.Equal("https://fixture.kurobbs.com/hot.png", Assert.Single(item.Images));
        Assert.Equal(["样例研发池", "样例降临池"], page.Pools.Select(pool => pool.Title));
        Assert.Empty(page.Pools[0].Group);
        Assert.Equal(["https://fixture.kurobbs.com/a.png", "https://fixture.kurobbs.com/b.png"], page.Pools[0].Images);
        Assert.Equal(new DateTime(2031, 2, 2, 7, 0, 0), page.Pools[1].Start);
        Assert.Equal(["幻痛囚笼", "幻痛囚笼", "历战映射", "场地甲"], page.Weeklies.Select(card => card.Title));
        Assert.Equal(["高级区", "终级区", "", "纷争战区"], page.Weeklies.Select(card => card.Group));
        Assert.Equal(new DateTime(2031, 1, 20, 5, 0, 0), page.Weeklies[0].Start);
        Assert.Equal(new DateTime(2031, 1, 27, 5, 0, 0), page.Weeklies[1].End);
        Assert.Equal(new DateTime(2031, 1, 16, 8, 0, 0), page.Weeklies[2].Start);
        Assert.Equal(new DateTime(2031, 1, 30, 8, 0, 0), page.Weeklies[2].End);
        Assert.Equal("增益甲 · 合成说明", page.Weeklies[2].Description);
        Assert.Equal(new DateTime(2031, 1, 26, 18, 0, 0), page.Weeklies[3].End);
    }

    [Fact]
    public async Task Repeat_AtServerReset_RollsToNextWeekWithoutDuplicatingPreviousWeek()
    {
        using var http = new HttpClient(new HomeHandler(Calendar));
        var wiki = new WikiClient(http);
        var resetUtc = new DateTime(2031, 1, 26, 21, 0, 0, DateTimeKind.Utc);
        var before = await wiki.GetPunishActivityPageAsync(resetUtc - TimeSpan.FromTicks(1));
        var at = await wiki.GetPunishActivityPageAsync(resetUtc);
        var after = await wiki.GetPunishActivityPageAsync(resetUtc + TimeSpan.FromTicks(1));

        Assert.Equal(new DateTime(2031, 1, 27, 5, 0, 0), before!.Weeklies[0].End);
        Assert.Equal(before.Weeklies[0].End, at!.Weeklies[0].Start);
        Assert.Equal(new DateTime(2031, 2, 3, 5, 0, 0), at.Weeklies[0].End);
        Assert.Equal(at.Weeklies[0].Start, after!.Weeklies[0].Start);
        Assert.Equal(["高级区", "终级区", ""], at.Weeklies.Select(card => card.Group));
    }

    [Fact]
    public async Task Repeat_WithGapAndCutoff_ShowsNextWindowThenStopsAtCutoff()
    {
        const string finite = """
            {"code":200,"data":{"contentJson":{"sideModules":[{"type":"events-side","title":"挑战甲","content":{"tabs":[
              {"countDown":{"type":"repeat","dateRange":["",""],"repeat":{"repeatInterval":7,"isNeverEnd":false,
                "endDate":"2031-01-23 12:00","dataRanges":[{"dataRange":["2031-01-06 05:00","2031-01-10 05:00"]}]}}}
            ]}}]}}}
            """;
        using var http = new HttpClient(new HomeHandler(finite));
        var wiki = new WikiClient(http);
        var gap = await wiki.GetPunishActivityPageAsync(new DateTime(2031, 1, 18, 6, 0, 0));
        var next = Assert.Single(gap!.Weeklies);
        Assert.Equal(new DateTime(2031, 1, 20, 5, 0, 0), next.Start);
        Assert.Equal(new DateTime(2031, 1, 23, 12, 0, 0), next.End);
        var ended = await wiki.GetPunishActivityPageAsync(next.End);
        Assert.Empty(ended!.Weeklies);
    }

    [Fact]
    public async Task Fetch_InvalidEnvelopesFailWhereasEmptyModulesSucceed()
    {
        static async Task<PunishActivityPage?> ReadAsync(string json)
        {
            using var http = new HttpClient(new HomeHandler(json));
            return await new WikiClient(http).GetPunishActivityPageAsync(Now);
        }

        Assert.Null(await ReadAsync("{"));
        Assert.Null(await ReadAsync("""{"code":403,"data":{"contentJson":{"sideModules":[]}}}"""));
        Assert.Null(await ReadAsync("""{"code":200,"success":false,"data":{"contentJson":{"sideModules":[]}}}"""));
        Assert.Null(await ReadAsync("""{"code":200,"data":{"contentJson":{"mainModules":"unexpected"}}}"""));
        Assert.Null(await ReadAsync("""{"code":200,"data":null}"""));
        var empty = Assert.IsType<PunishActivityPage>(await ReadAsync("""{"code":200,"data":{"contentJson":{"sideModules":[]}}}"""));
        Assert.Empty(empty.VersionActivities);
        Assert.Empty(empty.Pools);
        Assert.Empty(empty.Weeklies);
    }

    [Fact]
    public async Task Fetch_CallerCancellationIsNotReportedAsEmptyOrFailedPage()
    {
        using var stop = new CancellationTokenSource();
        using var http = new HttpClient(new HomeHandler(Calendar));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WikiClient(http).GetPunishActivityPageAsync(Now, stop.Token));
    }

    private sealed class HomeHandler(string json) : HttpMessageHandler
    {
        internal List<(HttpMethod Method, string Path, string WikiType)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.AbsolutePath, request.Headers.GetValues("wiki_type").Single()));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}

using System.Net;
using McKuro.Core.Services.Wiki;

namespace McKuro.Tests;

/// <summary>只回放合成的公开目录，不加载图片，不依赖玩家或本地文件。</summary>
public sealed class PunishCatalogueTests
{
    private const string Page = """
        {"code":200,"data":{"results":{"current":1,"pages":1,"total":1,"size":1000,"records":[
          {"id":12,"entryId":1987654321098765432,"name":"  样例·甲  ","invalid":false,
           "content":{"contentUrl":"https://prod-alicdn-community.kurobbs.com/forum/mock.png",
             "linkUrl":"https://example.invalid/page","linkConfig":{"entryId":"42"},
             "level":"A","relateTagIds":["101",102,"103",104,"105",105,106,107,"0",null]}}
        ]},"tagTree":{"id":1030,"children":[
          {"id":15,"children":[{"id":101,"name":"泛用"},{"id":102,"name":"联动"}]},
          {"id":18,"children":[{"id":103,"name":"B"}]},
          {"id":45,"children":[{"id":104,"name":"冰"},{"id":"105","name":"混合"}]},
          {"id":195,"children":[{"id":106,"name":"装甲型"}]},
          {"id":612,"children":[{"id":107,"name":"覆冰"}]}
        ]}}}
        """;

    [Fact]
    public async Task GetPunishCatalogueAsync_AnonymousForm_MapsInitialRankMultipleTagsAndOfficialDetail()
    {
        var handler = new Replies(Page);
        using var http = new HttpClient(handler);
        var result = await new WikiClient(http).GetPunishCatalogueAsync();

        Assert.Equal("catalogueId=1030&page=1&limit=60", Assert.Single(handler.Forms));
        Assert.NotNull(result);
        var entry = Assert.Single(result);
        Assert.Equal(1987654321098765432L, entry.EntryId);
        Assert.Equal("https://wiki.kurobbs.com/pns/item/1987654321098765432", entry.DetailUrl);
        Assert.Equal("样例·甲", entry.Name);
        Assert.Equal("https://prod-alicdn-community.kurobbs.com/forum/mock.png", entry.ImageUrl);
        Assert.Equal("B", entry.Rank);
        Assert.Equal(new[] { "冰", "混合" }, entry.Attributes);
        Assert.Equal("装甲型", entry.FrameType);
        Assert.Equal("覆冰", entry.Effect);
        Assert.Equal("泛用 / 联动", entry.Category);
    }

    [Fact]
    public async Task GetPunishCatalogueAsync_ShortFirstPage_PreservesOrderAndSkipsInvalidOrRepeatedIds()
    {
        const string second = """
            {"code":200,"data":{"results":{"current":2,"pages":2,"total":9,"records":[
              {"entryId":"1987654321098765432","name":"重复"}, {"entryId":0,"name":"空编号"},
              {"entryId":"123?dest=other","name":"非条目"}, {"entryId":7,"name":"  "},
              {"entryId":88,"name":"撤回","invalid":true}, {"id":45,"name":"不是条目编号"},
              {"entryId":"7","name":"样例·乙","content":{"relateTagIds":["105"]}},
              {"entryId":8,"name":"样例·甲"}
            ]}}}
            """;
        var handler = new Replies(Page.Replace("\"pages\":1,\"total\":1", "\"pages\":2,\"total\":9"), second);
        using var http = new HttpClient(handler);
        var result = await new WikiClient(http).GetPunishCatalogueAsync();

        Assert.Equal(new[] { "catalogueId=1030&page=1&limit=60", "catalogueId=1030&page=2&limit=60" }, handler.Forms);
        Assert.NotNull(result);
        Assert.Equal(new long[] { 1987654321098765432L, 7, 8 }, result.Select(entry => entry.EntryId));
        Assert.Equal("样例·乙", result[1].Name);
        Assert.Equal("混合", result[1].AttributeText);
        Assert.Empty(result[2].ImageUrl);
        Assert.Empty(result[2].Attributes);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("lookalike")]
    [InlineData("query")]
    [InlineData("traversal")]
    [InlineData("http")]
    public async Task GetPunishCatalogueAsync_UntrustedPortrait_KeepsEntryButDropsImage(string kind)
    {
        const string origin = "https://prod-alicdn-community.kurobbs.com/forum/";
        var unsafeUrl = kind switch
        {
            "local" => "file:///local.png",
            "lookalike" => "https://prod-alicdn-community.kurobbs.com.example.invalid/forum/mock.png",
            "query" => origin + "a.png?next=b.png",
            "traversal" => origin + "../mock.png",
            "http" => "http://prod-alicdn-community.kurobbs.com/forum/mock.png",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        using var http = new HttpClient(new Replies(Page.Replace(origin + "mock.png", unsafeUrl)));
        var result = await new WikiClient(http).GetPunishCatalogueAsync();
        Assert.NotNull(result);
        Assert.Empty(Assert.Single(result).ImageUrl);
    }

    [Fact]
    public async Task GetPunishCatalogueAsync_ConfirmedEmpty_ReturnsEmptyList()
    {
        const string empty = """{"code":200,"data":{"results":{"pages":0,"total":0,"records":[]}}}""";
        using var http = new HttpClient(new Replies(empty));
        var result = await new WikiClient(http).GetPunishCatalogueAsync();
        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Theory]
    [InlineData("invalid-json")]
    [InlineData("wrong-catalogue")]
    [InlineData("wrong-page")]
    [InlineData("page-limit")]
    [InlineData("incomplete")]
    [InlineData("missing-records")]
    [InlineData("all-invalid")]
    [InlineData("business-error")]
    [InlineData("explicit-failure")]
    public async Task GetPunishCatalogueAsync_BadPage_ReturnsFailureInsteadOfEmptyOrPartialData(string kind)
    {
        var badPage = kind switch
        {
            "invalid-json" => "<html>",
            "wrong-catalogue" => Page.Replace("1030", "1384"),
            "wrong-page" => Page.Replace("\"current\":1", "\"current\":2"),
            "page-limit" => Page.Replace("\"pages\":1", "\"pages\":21"),
            "incomplete" => Page.Replace("\"total\":1", "\"total\":2"),
            "missing-records" => Page.Replace("records", "notRecords"),
            "all-invalid" => Page.Replace("false", "true"),
            "business-error" => Page.Replace("\"code\":200", "\"code\":403"),
            "explicit-failure" => Page.Replace("\"code\":200", "\"code\":200,\"success\":false"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var handler = new Replies(badPage);
        using var http = new HttpClient(handler);
        Assert.Null(await new WikiClient(http).GetPunishCatalogueAsync());
        Assert.Single(handler.Forms);
    }

    [Fact]
    public async Task GetPunishCatalogueAsync_FailedSecondPage_RejectsPartialCatalogue()
    {
        var handler = new Replies(Page.Replace("\"pages\":1,\"total\":1", "\"pages\":2,\"total\":2"), "");
        using var http = new HttpClient(handler);
        Assert.Null(await new WikiClient(http).GetPunishCatalogueAsync());
        Assert.Equal("catalogueId=1030&page=2&limit=60", handler.Forms.Last());
    }

    [Fact]
    public async Task GetPunishCatalogueAsync_CancelledBeforeStart_DoesNotSendOrReturnFailure()
    {
        var handler = new Replies(Page);
        using var http = new HttpClient(handler);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new WikiClient(http).GetPunishCatalogueAsync(new CancellationToken(true)));
        Assert.Empty(handler.Forms);
    }

    private sealed class Replies(params string[] pages) : HttpMessageHandler
    {
        public List<string> Forms { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://api.kurobbs.com/wiki/core/catalogue/item/getPage", request.RequestUri?.AbsoluteUri);
            Assert.Equal("2", Assert.Single(request.Headers.GetValues("wiki_type")));
            Assert.Equal("https://wiki.kurobbs.com/", request.Headers.Referrer?.AbsoluteUri);
            Assert.Equal("https://wiki.kurobbs.com", Assert.Single(request.Headers.GetValues("Origin")));
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.False(request.Headers.Contains("token"));
            Assert.NotNull(request.Content);
            Assert.Equal("application/x-www-form-urlencoded", request.Content.Headers.ContentType?.MediaType);
            Forms.Add(await request.Content.ReadAsStringAsync(ct));
            var json = pages[Forms.Count - 1];
            return json.Length == 0 ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }
}

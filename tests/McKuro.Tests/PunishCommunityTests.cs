using System.Net;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Wiki;
using Microsoft.Extensions.DependencyInjection;

namespace McKuro.Tests;

public sealed class PunishCommunityTests
{
    private static KuroAccount Account() => new() { UserId = "710", Token = "fixture", DeviceId = "test" };

    [Fact]
    public async Task Bindings_AcceptNumericOwnerAndPreserveStringIds()
    {
        var handler = new Reply("""
            {"code":200,"success":true,"data":[{"userId":710,"gameId":2,"serverId":"1000","roleId":"0012",
             "roleName":"指挥官","gameLevel":"91","roleScore":"12345","roleNum":27}]}
            """);
        using var http = new HttpClient(handler);
        var result = await new KuroClient(http).GetGamerAsync(Account(), (int)KuroGameType.Punish);
        Assert.Equal("https://api.kurobbs.com/gamer/role/list", handler.Url);
        Assert.Equal("gameId=2", handler.Body);
        var role = Assert.Single(result!.Data!);
        Assert.Equal("710", role.UserId);
        Assert.Equal("0012", role.RoleId);
        Assert.Equal("12345", role.RoleScore);
        Assert.Equal(27, role.RoleNum);
    }

    [Fact]
    public async Task Commanders_FilterOwnerAndGame_DefaultFirst_DeduplicateWithinServerOnly()
    {
        var handler = new Reply("""
            {"code":200,"success":true,"data":[null,{},
              {"userId":"710","gameId":3,"serverId":"1","roleId":"88"},
              {"userId":799,"gameId":2,"serverId":"1","roleId":"90"},
              {"userId":"710","gameId":2,"serverId":"1","roleId":"12","gameLevel":91},
              {"userId":710,"gameId":2,"serverId":2,"roleId":12,"roleName":"duplicate"},
              {"userId":710,"gameId":2,"serverId":"2","roleId":"12","isDefault":true,"fashionCollectionPercent":0.125,"roleName":"first"}
            ]}
            """);
        using var http = new HttpClient(handler);
        var roles = await new KuroClient(http).GetPunishCommandersAsync(Account());
        Assert.Equal("gameId=2", handler.Body);
        Assert.NotNull(roles);
        Assert.Equal(new[] { "2", "1" }, roles.Select(r => r.ServerId));
        Assert.Equal("first", roles[0].RoleName);
        Assert.Equal(0.125m, roles[0].FashionCollectionPercent);
        Assert.Equal("91", roles[1].GameLevel);
        Assert.Null(roles[1].RoleNum);
    }

    [Fact]
    public async Task Commanders_OnlySuccessfulEmptyListMeansNotBound()
    {
        using var empty = new HttpClient(new Reply("""{"code":200,"data":[]}"""));
        Assert.Empty((await new KuroClient(empty).GetPunishCommandersAsync(Account()))!);
        foreach (var invalid in new[]
        {
            """{"code":200,"success":false,"data":[]}""", """{"code":220,"data":[]}""", """{"code":200}""",
            """{"code":200,"data":[{"gameId":2,"userId":710,"roleId":"12"}]}""",
            """{"code":200,"data":[{"gameId":2,"userId":710,"serverId":1,"roleId":" "}]}""",
            """{"code":200,"data":[{"gameId":2,"serverId":1,"roleId":12}]}""",
        })
        {
            using var http = new HttpClient(new Reply(invalid));
            Assert.Null(await new KuroClient(http).GetPunishCommandersAsync(Account()));
        }
        using var failed = new HttpClient(new Reply("""{"code":200,"data":[]}""", HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<HttpRequestException>(() => new KuroClient(failed).GetPunishCommandersAsync(Account()));
    }

    private static GameRoilDataItem Commander() => new() { GameId = 2, UserId = "710", ServerId = "1000", RoleId = "12" };

    private const string Snapshot = """
        {"code":200,"success":true,"data":{"gameId":2,"userId":710,"roleId":"12","serverId":"1000",
            "actionData":{"cur":260,"total":240},"dormData":{"cur":8,"total":8,"value":null},
            "activeData":{"cur":0,"total":100},"bossData":[{"name":"幻痛囚笼","value":"未选区","cur":0,"total":0},
              {"name":"战区","key":"黑卡","cur":450,"total":600},{"name":"缺少计数","total":18}]}}
        """;

    [Fact]
    public async Task Daily_UsesExplicitServerAndPreservesOverflowZeroTextAndUnknown()
    {
        var handler = new Reply(Snapshot);
        using var http = new HttpClient(handler);
        var data = await new KuroClient(http).GetPunishDailyAsync(Account(), Commander());
        Assert.Equal("https://api.kurobbs.com/gamer/widget/game2/refresh", handler.Url);
        Assert.Equal("gameId=2&roleId=12&serverId=1000&type=2", handler.Body);
        Assert.NotNull(data);
        Assert.Equal("260 / 240", data.Serum!.Display);
        Assert.Equal("8 / 8", data.Dorm!.Display);
        Assert.Equal("0 / 100", data.Activity!.Display);
        Assert.Null(data.HasSignIn);
        Assert.Equal(new string?[] { "未选区", "450 / 600", null }, data.Challenges!.Select(item => item!.Display));
        Assert.Equal("黑卡", data.Challenges![1]!.Unit);
    }

    [Theory]
    [InlineData("gameId", "2", "3")]
    [InlineData("userId", "710", "711")]
    [InlineData("serverId", "\"1000\"", "\"2000\"")]
    [InlineData("roleId", "\"12\"", "\"13\"")]
    [InlineData("roleId", "\"12\"", "null")]
    [InlineData("code", "200", "6001")]
    [InlineData("code", "200", "220")]
    [InlineData("success", "true", "false")]
    public async Task Daily_RejectsWrongIdentityOrBusinessError(string key, string old, string replacement)
    {
        using var http = new HttpClient(new Reply(Snapshot.Replace($"\"{key}\":{old}", $"\"{key}\":{replacement}")));
        Assert.Null(await new KuroClient(http).GetPunishDailyAsync(Account(), Commander()));
    }

    [Fact]
    public async Task Daily_IncompleteOrForeignSelection_NeverSendsRequest()
    {
        var handler = new Reply(Snapshot);
        using var http = new HttpClient(handler);
        var client = new KuroClient(http);
        foreach (Action<GameRoilDataItem> alter in new Action<GameRoilDataItem>[]
                 { r => r.ServerId = " ", r => r.RoleId = null, r => r.GameId = 3, r => r.UserId = "712" })
        {
            var role = Commander();
            alter(role);
            Assert.Null(await client.GetPunishDailyAsync(Account(), role));
        }
        Assert.Null(await client.GetPunishCommandersAsync(new KuroAccount { UserId = "710" }));
        Assert.Null(handler.Url);
    }

    [Fact]
    public void Container_KuroAndWikiShareIsolatedTransport_AndKeepConcreteKuroType()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mckuro-pgr-di-" + Guid.NewGuid().ToString("N"));
        IServiceProvider? sp = null;
        try
        {
            sp = McKuro.Services.AppServices.BuildForTesting(dir,
                Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
            var kuro = sp.GetRequiredService<IKuroClient>();
            Assert.IsType<KuroClient>(kuro);
            Assert.Same(kuro, sp.GetRequiredService<IKuroClient>());
            var wiki = sp.GetRequiredService<WikiClient>();
            var inner = typeof(KuroClient).GetField("_inner", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(kuro);
            var wikiHttp = typeof(WikiClient).GetField("_http", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(wiki);
            Assert.Same(inner, wikiHttp);
            Assert.NotSame(sp.GetRequiredService<HttpClient>(), inner);
        }
        finally
        {
            if (sp is IDisposable disposable) disposable.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CommunityHttpClient_DoesNotFollowRedirectsOrPersistCookies()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mckuro-pgr-http-" + Guid.NewGuid().ToString("N"));
        var sp = McKuro.Services.AppServices.BuildForTesting(dir,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        try
        {
            var client = sp.GetRequiredService<IKuroClient>();
            var http = (HttpClient)typeof(KuroClient).GetField("_inner",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(client)!;
            var handlerField = typeof(HttpMessageInvoker).GetField("_handler",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var handler = (SocketsHttpHandler)handlerField.GetValue(http)!;
            Assert.False(handler.AllowAutoRedirect);
            Assert.False(handler.UseCookies);
            Assert.True(handler.AutomaticDecompression.HasFlag(DecompressionMethods.GZip));
        }
        finally
        {
            if (sp is IDisposable disposable) disposable.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Theory]
    [InlineData(PunishRecord.PrisonerCage, "prisonerCage")]
    [InlineData(PunishRecord.Area, "area")]
    [InlineData(PunishRecord.Transfinite, "transfinite")]
    [InlineData(PunishRecord.Stronghold, "stronghold")]
    public async Task ChallengeRecord_BindsExplicitServerAndRole(PunishRecord mode, string endpoint)
    {
        var handler = new Reply("""
            {"code":200,"success":true,"data":{"show":true,"prisonerCage":{"totalPoint":"8888","totalChallengeTimes":3},
             "areaInfo":{"stageFightInfoList":[{"stageName":"关卡","point":0}]},
             "process":14,"operatorCount":260,"groupList":[{"groupName":"矿区","pass":true}]}}
            """);
        using var http = new HttpClient(handler);
        var record = await new KuroClient(http).GetPunishRecordAsync(Account(), Commander(), mode);
        Assert.Equal("https://api.kurobbs.com/haru/roleBox/" + endpoint, handler.Url);
        Assert.Equal("serverId=1000&roleId=12", handler.Body);
        Assert.NotNull(record);
        Assert.Equal(8888, record.PrisonerCage!.TotalPoint);
        Assert.Equal(0, Assert.Single(record.AreaInfo!.StageFightInfoList!).Point);
        Assert.Equal(14, record.Process);
        Assert.True(Assert.Single(record.GroupList!).Pass);
    }

    [Fact]
    public async Task RoleBox_RejectsWrongOwnerServerOrFrame()
    {
        using var http = new HttpClient(new Reply("""
            {"code":200,"success":true,"data":{"serverId":2000,"characterList":[]}}
            """));
        Assert.Null(await new KuroClient(http).GetPunishRosterAsync(Account(), Commander()));
        using var detail = new HttpClient(new Reply("""
            {"code":200,"success":true,"data":{"character":{"body":{"bodyId":333}}}}
            """));
        Assert.Null(await new KuroClient(detail).GetPunishBuildAsync(Account(), Commander(), 111));
        var handler = new Reply("{}");
        using var wrong = new HttpClient(handler);
        var role = Commander();
        role.UserId = "other";
        Assert.Null(await new KuroClient(wrong).GetPunishFashionAsync(Account(), role, false));
        Assert.Null(handler.Url);
    }

    [Theory]
    [InlineData("12.5")]
    [InlineData("\"12.5\"")]
    [InlineData("\"12.5%\"")]
    public async Task Fashion_CanReadDecimalOrTextCollectionRate(string rate)
    {
        var handler = new Reply($$$"""
            {"code":200,"success":true,"data":{"rate":{{{rate}}},"fashionList":[{"skinName":"示例涂装"}]}}
            """);
        using var http = new HttpClient(handler);
        var fashion = await new KuroClient(http).GetPunishFashionAsync(Account(), Commander(), true);
        Assert.Equal(12.5m, fashion!.Rate);
        Assert.Equal("示例涂装", Assert.Single(fashion.FashionList!).SkinName);
    }

    private sealed class Reply(string json, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public string? Url { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Null(Url);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("fixture", Assert.Single(request.Headers.GetValues("token")));
            Url = request.RequestUri!.AbsoluteUri;
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(json) };
        }
    }
}

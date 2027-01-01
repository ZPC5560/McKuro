using System.Net;
using System.Text;
using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Notification;
using McKuro.Core.Services.Roles;
using McKuro.Core.Services.Settings;
using McKuro.Core.Services.Tower;
using McKuro.Core.Services.User;

namespace McKuro.Tests;

public sealed class ReminderProgressSourceTests : IDisposable
{
    private const string RefreshPath = "/aki/roleBox/akiBox/refreshData";
    private const string TowerPath = "/aki/roleBox/akiBox/towerDataDetail";
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"McKuro_reminder_{Guid.NewGuid():N}");

    [Fact]
    public async Task GetSeasonSnapshotAsync_Refreshes_Selected_Role_Before_Reading_DeepTower()
    {
        using var handler = new ProgressHandler();
        using var http = new HttpClient(handler);
        var (settings, accounts) = CreateSettings();
        var service = new TowerService(new KujiequApiClient(http), new KuroClient(http), accounts, settings: settings);

        var snapshot = await service.GetSeasonSnapshotAsync();

        Assert.Empty(snapshot.Error);
        Assert.Equal("200", snapshot.RoleId);
        Assert.Equal("gameId=3&roleId=200&serverId=server-two", handler.RefreshBody);
        Assert.Equal(12, TowerReminderPolicy.DeepTowerStars(snapshot.Tower)?.Done);
        Assert.Null(TowerReminderPolicy.EvaluateDeepTower(new DateTime(2026, 12, 20), snapshot.Tower));
    }

    [Fact]
    public async Task GetSeasonSnapshotAsync_Does_Not_Use_Stale_Data_When_Refresh_Fails()
    {
        using var handler = new ProgressHandler { RefreshSucceeds = false };
        using var http = new HttpClient(handler);
        var (settings, accounts) = CreateSettings();
        var service = new TowerService(new KujiequApiClient(http), new KuroClient(http), accounts, settings: settings);

        var snapshot = await service.GetSeasonSnapshotAsync();

        Assert.NotEmpty(snapshot.Error);
        Assert.Contains(RefreshPath, handler.Paths);
        Assert.DoesNotContain(TowerPath, handler.Paths);
        Assert.Null(snapshot.Tower);
    }

    [Theory]
    [InlineData("{\"cur\":0}", 2, null)]
    [InlineData("{\"cur\":1}", 1, 1)]
    [InlineData("{}", null, null)]
    public async Task WeeklyWidget_Uses_Explicit_Zero_But_Not_Missing_Count(
        string weeklyJson, int? done, int? expectedReminder)
    {
        using var handler = new ProgressHandler { WeeklyJson = weeklyJson };
        using var http = new HttpClient(handler);
        var (settings, accounts) = CreateSettings();
        var service = new DailyDataService(new KujiequApiClient(http), new KuroClient(http), accounts, settings: settings);

        var daily = await service.GetDailyDataAsync();

        Assert.NotNull(daily);
        Assert.Equal("200", daily.RoleId);
        Assert.Equal("type=2&sizeType=1&gameId=3&serverId=server-two&roleId=200", handler.WidgetBody);
        Assert.Equal("test-token", handler.WidgetToken);
        Assert.Equal("test-at", handler.WidgetAccess);
        Assert.Equal(100, daily.LivenessData?.Cur);
        Assert.Equal(done, daily.WeeklyData?.Cur);
        var sunday = new DateTime(2026, 12, 20, 20, 0, 0);
        Assert.Equal(expectedReminder, WeeklyReminderPolicy.RemainingToRemind(daily, sunday, sunday));
    }

    [Fact]
    public async Task AccountIsolation_WavesRejectsMixedOwnerOrGameBeforeReadingWidgets()
    {
        foreach (var invalid in new[]
        {
            """{"roleId":"200","serverId":"server-two"}""",
            """{"gameId":2,"userId":"test-uid","roleId":"200","serverId":"server-two"}""",
            """{"gameId":3,"userId":"someone-else","roleId":"200","serverId":"server-two"}""",
        })
        {
            using var handler = new ProgressHandler { SecondRole = invalid };
            using var http = new HttpClient(handler);
            var (settings, accounts) = CreateSettings();
            var service = new DailyDataService(new KujiequApiClient(http), new KuroClient(http), accounts, settings: settings);
            Assert.Null(await service.GetDailyDataAsync());
            Assert.Equal("/gamer/role/list", Assert.Single(handler.Paths));
        }
    }

    [Fact]
    public async Task DailyWidget_DoesNotDisplayAnotherRolesData()
    {
        using var handler = new ProgressHandler { WidgetRoleId = "100" };
        using var http = new HttpClient(handler);
        var (settings, accounts) = CreateSettings();
        var service = new DailyDataService(new KujiequApiClient(http), new KuroClient(http), accounts, settings: settings);

        Assert.Null(await service.GetDailyDataAsync());
        Assert.DoesNotContain("/aki/roleBox/akiBox/baseData", handler.Paths);
    }

    private (SettingsService Settings, KuroAccountService Accounts) CreateSettings()
    {
        var settings = new SettingsService(_tempDir);
        var account = new KuroAccount { UserId = "test-uid", DeviceId = "test-device", Token = "test-token" };
        settings.Current.StableDeviceId = account.DeviceId;
        settings.Current.KuroAccounts.Add(account);
        settings.Current.CurrentKuroUserId = account.UserId;
        settings.Current.RoleId = "200";
        return (settings, new KuroAccountService(settings));
    }

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    private sealed class ProgressHandler : HttpMessageHandler
    {
        public bool RefreshSucceeds { get; init; } = true;
        public string? RefreshBody { get; private set; }
        public string WidgetRoleId { get; init; } = "200";
        public string SecondRole { get; init; } = """{"gameId":3,"userId":"test-uid","roleId":"200","serverId":"server-two"}""";
        public string? WidgetBody { get; private set; }
        public string? WidgetToken { get; private set; }
        public string? WidgetAccess { get; private set; }
        public string WeeklyJson { get; init; } = "{}";
        public List<string> Paths { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (path == RefreshPath)
            {
                RefreshBody = await request.Content!.ReadAsStringAsync(ct);
            }
            if (path == "/gamer/widget/game3/getData")
            {
                WidgetBody = await request.Content!.ReadAsStringAsync(ct);
                WidgetToken = request.Headers.GetValues("token").Single();
                WidgetAccess = request.Headers.GetValues("b-at").Single();
            }
            if (path == "/aki/roleBox/akiBox/baseData")
            {
                Assert.False(request.Headers.Contains("token"));
                Assert.Contains("serverId=server-two", await request.Content!.ReadAsStringAsync(ct));
            }
            var json = path switch
            {
                "/gamer/role/list" =>
                    $$"""{"code":200,"data":[{"gameId":3,"userId":"test-uid","roleId":"100","serverId":"server-one"},{{SecondRole}}]}""",
                "/aki/roleBox/requestToken" => """{"code":200,"data":"{\"accessToken\":\"test-at\"}"}""",
                RefreshPath => RefreshSucceeds ? """{"code":200,"data":true}""" : """{"code":200,"data":false}""",
                TowerPath when RefreshBody is not null && RefreshSucceeds =>
                    """{"code":200,"data":"{\"seasonEndTime\":86400000,\"difficultyList\":[{\"difficulty\":3,\"towerAreaList\":[{\"maxStar\":12,\"star\":12}]}]}"}""",
                TowerPath =>
                    """{"code":200,"data":"{\"seasonEndTime\":86400000,\"difficultyList\":[{\"difficulty\":3,\"towerAreaList\":[{\"maxStar\":12,\"star\":8}]}]}"}""",
                "/aki/roleBox/akiBox/newTowerDetail" or "/aki/roleBox/akiBox/slashDetail" => """{"code":200,"data":"{}"}""",
                "/gamer/widget/game3/getData" => $$$"""{"code":200,"data":{"roleId":"{{{WidgetRoleId}}}","livenessData":{"cur":100},"weeklyData":{{{WeeklyJson}}} }}""",
                "/aki/roleBox/akiBox/baseData" => """{"code":200,"data":"{\"weeklyInstCountLimit\":2}"}""",
                _ => throw new InvalidOperationException($"Unexpected HTTP request: {path}"),
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}

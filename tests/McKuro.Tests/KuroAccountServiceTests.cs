using McKuro.Core.Models.Kuro;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace McKuro.Tests;

/// <summary>
/// 账号页库街区卡片的「退出登录 / 移除」合并回归测试。
/// AccountViewModel 的 <c>Logout</c> 与原 <c>RemoveAccount</c> 功能完全相同(都只做
/// <c>KuroAccounts.Remove(current.UserId)</c>),已合并为单一的「退出登录」入口。
/// 本测试锁定该合并动作所依赖的服务契约:
/// ① 当前账号被移除后 Current(即 ViewModel 的 HasKuroLogin)变为 null —— 对应「退出登录」后按钮态翻转;
/// ② 仅移除当前账号,不影响其他已保存账号;
/// ③ 移除非当前账号时,当前登录态保持不动。
/// (注释:ViewModel 依赖 AppServices 静态容器 + Avalonia DispatcherTimer,无法在单元测试中隔离构造,
/// 故在本服务层验证合并动作的实际行为。)
/// </summary>
public class KuroAccountServiceTests : IDisposable
{
    private readonly string _dir;

    public KuroAccountServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "McKuro-kas-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception)
        {
            // 忽略清理失败
        }
    }

    private static KuroAccount NewAccount(string uid, string mobile = "")
        => new()
        {
            UserId = uid,
            Token = "token-" + uid,
            DeviceId = "device-" + uid,
            Mobile = mobile,
            Nickname = "nick-" + uid,
        };

    private KuroAccountService CreateService()
        => new(new SettingsService(_dir, NullLogger<SettingsService>.Instance));

    [Fact]
    public void UnsupportedGame_CannotReadOrManageWavesAccounts()
    {
        var service = CreateService();
        service.AddOrUpdate(NewAccount("waves"));
        const KuroGame other = (KuroGame)42;
        Assert.Throws<NotSupportedException>(() => service.ForGame(other));
        Assert.Throws<NotSupportedException>(() => service.ForManagement(other));
        Assert.Equal("waves", service.Current!.UserId);
    }

    private sealed class TokenHandler(string mine, string roles) : HttpMessageHandler
    {
        public List<string> Forms { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Assert.Equal("api.kurobbs.com", request.RequestUri!.Host);
            Assert.Equal("test-token", Assert.Single(request.Headers.GetValues("token")));
            Assert.Equal("test-device", Assert.Single(request.Headers.GetValues("devCode")));
            Forms.Add(await request.Content!.ReadAsStringAsync(ct));
            var json = request.RequestUri.AbsolutePath switch
            {
                "/user/mineV2" => mine,
                "/gamer/role/list" => roles,
                _ => throw new InvalidOperationException()
            };
            return new HttpResponseMessage { Content = new StringContent(json) };
        }
    }

    [Theory]
    [InlineData(KuroGame.Punish, 2, 42, 200, true)]
    [InlineData(KuroGame.Waves, 3, 42, 200, true)]
    [InlineData(KuroGame.Waves, 3, 43, 200, false)]
    [InlineData(KuroGame.Punish, 2, 43, 200, false)]
    [InlineData(KuroGame.Waves, 2, 42, 200, false)]
    [InlineData(KuroGame.Punish, 2, 42, 401, false)]
    public async Task TokenLogin_RequiresCurrentGameAndMatchingIdentity(KuroGame game, int gameId, int user, int code, bool expected)
    {
        var account = new KuroAccount { UserId = "42", Token = "test-token", DeviceId = "test-device", IsTokenLogin = true };
        using var http = new HttpClient(new TokenHandler(
            $$"""{"code":{{code}},"success":true}""",
            $$"""{"code":200,"data":[{"gameId":{{gameId}},"userId":{{user}},"roleId":"123"}]}"""));
        var service = CreateService().ForManagement(game);
        Assert.Equal(expected, await service.VerifyTokenAsync(new KuroClient(http), account, CancellationToken.None));
        Assert.Empty(service.GetAccounts());
    }

    [Theory]
    [InlineData(KuroGame.Waves, 3)]
    [InlineData(KuroGame.Punish, 2)]
    public async Task TokenLogin_TokenAndDidIdentifyCommunityAccountFromBoundRoles(KuroGame game, int gameId)
    {
        var account = new KuroAccount { Token = "test-token", DeviceId = "test-device", IsTokenLogin = true };
        var handler = new TokenHandler("""{"code":200,"success":true}""",
            $$"""{"code":200,"data":[{"gameId":{{gameId}},"userId":42,"roleId":"123"},{"gameId":{{gameId}},"userId":"42","roleId":"456"}]}""");
        using var http = new HttpClient(handler);
        var service = CreateService().ForManagement(game);

        Assert.True(await service.VerifyTokenAsync(new KuroClient(http), account, CancellationToken.None));
        Assert.Equal([$"gameId={gameId}", "otherUserId=42"], handler.Forms);
        Assert.Equal("42", account.UserId);
        Assert.Empty(service.GetAccounts());
        service.AddOrUpdate(account);
        Assert.Equal("42", service.Current!.UserId);
        Assert.Equal("test-device", service.Current.DeviceId);
    }

    [Theory]
    [InlineData("""{"code":220}""")]
    [InlineData("""{"code":200,"data":[]}""")]
    [InlineData("""{"code":200,"success":false,"data":[{"gameId":2,"userId":42,"roleId":"123"}]}""")]
    [InlineData("""{"code":200,"data":[null]}""")]
    [InlineData("""{"code":200,"data":[{"gameId":2,"roleId":"123"}]}""")]
    [InlineData("""{"code":200,"data":[{"gameId":2,"userId":"0","roleId":"123"}]}""")]
    [InlineData("""{"code":200,"data":[{"gameId":2,"userId":42,"roleId":""}]}""")]
    [InlineData("""{"code":200,"data":[{"gameId":3,"userId":42,"roleId":"123"}]}""")]
    [InlineData("""{"code":200,"data":[{"gameId":2,"userId":42,"roleId":"123"},{"gameId":2,"userId":43,"roleId":"456"}]}""")]
    public async Task TokenLogin_RejectsUnverifiedRoleOwnerBeforeLookingUpProfile(string roles)
    {
        var account = new KuroAccount { Token = "test-token", DeviceId = "test-device", IsTokenLogin = true };
        var handler = new TokenHandler("""{"code":200,"success":true}""", roles);
        using var http = new HttpClient(handler);
        var service = CreateService().ForManagement(KuroGame.Punish);
        Assert.False(await service.VerifyTokenAsync(new KuroClient(http), account, CancellationToken.None));
        Assert.Equal("gameId=2", Assert.Single(handler.Forms));
        Assert.Empty(account.UserId);
        Assert.Empty(service.GetAccounts());
    }

    [Fact]
    public async Task TokenLogin_FailedProfileCheckDoesNotAssignInferredId()
    {
        var account = new KuroAccount { Token = "test-token", DeviceId = "test-device", IsTokenLogin = true };
        using var http = new HttpClient(new TokenHandler("""{"code":200,"success":false}""",
            """{"code":200,"data":[{"gameId":3,"userId":42,"roleId":"123"}]}"""));
        var service = CreateService().ForManagement(KuroGame.Waves);
        Assert.False(await service.VerifyTokenAsync(new KuroClient(http), account, CancellationToken.None));
        Assert.Empty(account.UserId);
        Assert.Empty(service.GetAccounts());
    }

    [Theory]
    [InlineData("123", true)]
    [InlineData("456", true)]
    [InlineData("42", false)]
    [InlineData("789", false)]
    public async Task PhoneLogin_RequiresSelectedRoleOnTheAuthenticatedAccount(string roleId, bool expected)
    {
        var account = new KuroAccount { Token = "test-token", DeviceId = "test-device", IsTokenLogin = true };
        using var http = new HttpClient(new TokenHandler("""{"code":200,"success":true}""",
            """{"code":200,"data":[{"gameId":3,"userId":42,"roleId":"123"},{"gameId":3,"userId":42,"roleId":"456"}]}"""));
        var service = CreateService().ForManagement(KuroGame.Waves);
        Assert.Equal(expected, await service.VerifyTokenAsync(new KuroClient(http), account, CancellationToken.None, roleId));
        Assert.Equal(expected ? "42" : "", account.UserId);
        Assert.Empty(service.GetAccounts());
    }

    [Fact]
    public void TokenLogin_DeviceSurvivesRestartAndSharedAccountReturnsToSms()
    {
        var service = CreateService();
        service.AddOrUpdate(new KuroAccount { UserId = "42", DeviceId = "test-device", Token = "test-token", IsTokenLogin = true });
        var punish = CreateService().ForManagement(KuroGame.Punish);
        Assert.Equal("test-device", punish.ShareOtherAccount()!.DeviceId);
        Assert.Equal("test-device", CreateService().ForManagement(KuroGame.Punish).Current!.DeviceId);
        punish.AddOrUpdate(NewAccount("42"));
        Assert.False(punish.OtherAccount!.IsTokenLogin);
        Assert.Equal(punish.Current!.DeviceId, punish.OtherAccount.DeviceId);
        Assert.NotEqual("test-device", punish.Current.DeviceId);
    }

    [Fact]
    public void SeparateGames_KeepDifferentAccountsAndRoleBindingsAcrossRestart()
    {
        var settings = new SettingsService(_dir);
        var service = new KuroAccountService(settings);
        service.AddOrUpdate(NewAccount("waves", "123"));
        settings.Current.RoleId = "w-role";
        settings.Current.SelectedGame = 1;
        Assert.Empty(service.GetAccounts());
        Assert.Null(service.Current);
        Assert.True(service.CanShare);
        service.AddOrUpdate(NewAccount("punish", "123"));
        Assert.False(service.CanShare);
        settings.Current.PunishSelectedCommanderId = "punish|1|p-role";
        settings.Save();

        var restored = new SettingsService(_dir);
        service = new KuroAccountService(restored);
        Assert.Equal("punish", Assert.Single(service.GetAccounts()).UserId);
        Assert.Equal("token-punish", service.Current!.Token);
        Assert.Equal("waves", service.ForGame(KuroGame.Waves)!.UserId);
        Assert.Equal("token-waves", restored.Current.KujiequToken);
        service.Remove("punish");
        Assert.Equal("", restored.Current.PunishSelectedCommanderId);
        Assert.Equal("w-role", restored.Current.RoleId);
        Assert.Equal("waves", service.OtherAccount!.UserId);
    }

    [Fact]
    public void Share_RequiresTwoEnabledGames_AndDoesNotReplaceAnExistingLogin()
    {
        var settings = new SettingsService(_dir);
        var service = new KuroAccountService(settings);
        service.AddOrUpdate(NewAccount("42"));
        settings.Current.SelectedGame = 1;
        settings.Current.WavesGameEnabled = false;
        Assert.Null(service.ShareOtherAccount());
        settings.Current.WavesGameEnabled = true;
        Assert.Equal("42", service.ShareOtherAccount()!.UserId);
        Assert.NotSame(service.Current, service.OtherAccount);
        service.AddOrUpdate(NewAccount("different"));
        Assert.Null(service.ShareOtherAccount());
        Assert.Equal("different", service.Current!.UserId);
        Assert.Equal("42", service.OtherAccount!.UserId);
    }

    [Fact]
    public void ManageWavesWhilePunishIsActive_ChangesOnlyWavesLogin()
    {
        var settings = new SettingsService(_dir);
        settings.Current.SelectedGame = 1;
        settings.Current.WavesGameEnabled = settings.Current.PunishGameEnabled = true;
        var home = new KuroAccountService(settings);
        home.AddOrUpdate(NewAccount("pgr"));
        settings.Current.PunishSelectedCommanderId = "pgr|server|role";

        var waves = home.ForManagement(KuroGame.Waves);
        Assert.Null(waves.Current);
        Assert.Equal("pgr", waves.ShareOtherAccount()!.UserId);
        waves.AddOrUpdate(NewAccount("ww"));
        Assert.Equal("token-ww", settings.Current.KujiequToken);
        Assert.Equal("pgr", home.Current!.UserId);
        waves.Remove("ww");
        Assert.Null(waves.Current);
        Assert.Empty(settings.Current.KujiequToken);
        Assert.Equal("pgr", home.Current.UserId);
        Assert.Equal("pgr|server|role", settings.Current.PunishSelectedCommanderId);
        Assert.Equal(1, settings.Current.SelectedGame);
    }

    [Fact]
    public void SameUid_RefreshesTokenOnlyWhenBothEnabled_AndLogoutIsLocal()
    {
        var settings = new SettingsService(_dir);
        var service = new KuroAccountService(settings);
        service.AddOrUpdate(NewAccount("42"));
        settings.Current.SelectedGame = 1;
        settings.Current.WavesGameEnabled = false;
        Assert.False(service.CanShare);
        Assert.Null(service.OtherAccount);
        var login = NewAccount("42");
        login.Token = "p-only";
        service.AddOrUpdate(login);
        Assert.Equal("token-42", settings.Current.KujiequToken);
        settings.Current.WavesGameEnabled = true;
        var refreshed = NewAccount("42");
        refreshed.Token = "renewed";
        service.AddOrUpdate(refreshed);
        Assert.Equal("renewed", service.OtherAccount!.Token);
        Assert.Equal("renewed", settings.Current.KujiequToken);
        service.Remove("42");
        Assert.Empty(service.GetAccounts());
        Assert.True(service.CanShare);
        Assert.Equal("42", service.OtherAccount.UserId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegacyAccounts_MigrateOnce_WithoutImplicitSharing(bool waves)
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), $$"""
            {"WavesGameEnabled":{{(waves ? "true" : "false")}},"PunishGameEnabled":true,
             "KuroAccounts":[{"UserId":"old"}],"CurrentKuroUserId":"old","NotifActivityEnabled":false}
            """);
        var settings = new SettingsService(_dir);
        Assert.False(settings.Current.PunishNotifActivityEnabled);
        var service = new KuroAccountService(settings);
        Assert.Equal("old", service.Current!.UserId);
        Assert.Null(service.OtherAccount);
        settings.Current.WavesGameEnabled = true;
        settings.Current.SelectedGame = waves ? 1 : 0;
        settings.Save();
        var reloaded = CreateService();
        Assert.Null(reloaded.Current);
        Assert.Equal("old", reloaded.OtherAccount!.UserId);
    }

    [Fact]
    public void AddOrUpdate_Makes_Account_Current()
    {
        var svc = CreateService();
        Assert.Null(svc.Current);

        svc.AddOrUpdate(NewAccount("u1"));

        Assert.NotNull(svc.Current);
        Assert.Equal("u1", svc.Current!.UserId);
    }

    [Fact]
    public void Remove_Of_Current_Clears_Current_And_Keeps_Others()
    {
        var svc = CreateService();
        svc.AddOrUpdate(NewAccount("u1"));
        svc.AddOrUpdate(NewAccount("u2"));
        Assert.Equal("u2", svc.Current!.UserId);

        // 合并后的「退出登录」动作对当前账号做 Remove(Current.UserId)
        svc.Remove(svc.Current!.UserId);

        // 当前登录态被注销(→ ViewModel HasKuroLogin = false),其余账号保留
        Assert.Null(svc.Current);
        var remaining = Assert.Single(svc.GetAccounts());
        Assert.Equal("u1", remaining.UserId);
    }

    [Fact]
    public void Remove_Of_NonCurrent_Leaves_Current_Intact()
    {
        var svc = CreateService();
        svc.AddOrUpdate(NewAccount("u1"));
        svc.AddOrUpdate(NewAccount("u2"));

        svc.Remove("u1");

        Assert.Equal("u2", svc.Current!.UserId);
        Assert.Single(svc.GetAccounts());
    }

    [Fact]
    public void Current_Flips_To_Null_After_Logout_Equivalent()
    {
        var svc = CreateService();

        // 未登录 → Current 为 null(对应 HasKuroLogin=false)
        Assert.Null(svc.Current);

        svc.AddOrUpdate(NewAccount("u1"));
        Assert.NotNull(svc.Current);

        // 退出登录 = 移除当前账号
        svc.Remove(svc.Current!.UserId);
        Assert.Null(svc.Current);
        Assert.Empty(svc.GetAccounts());
    }
}

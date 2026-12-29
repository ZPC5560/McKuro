using System.Diagnostics;
using System.Collections.Generic;
using System.Threading.Tasks;
using System;
using Avalonia.Controls;
using FluentIcons.Common;
using McKuro.Core.Services.Game;
using McKuro.Services;
using McKuro.ViewModels;

namespace McKuro.Examples;

/// <summary>只由两个测试项目编译。正式接入时使用自己的永久编号、程序名与资源。</summary>
internal sealed class NextGameModule : IGameModule, IGameLauncher
{
    public const KuroGame Id = (KuroGame)42;
    public string Key => "Example";
    public GameProfile Profile { get; } = new()
    {
        Game = Id,
        DisplayName = "示例游戏",
        GameIdentity = "Example",
        ExeName = "Example.exe",
        DefaultBundleName = "default",
        HasResourceLevels = false,
        SupportsPackageType = false,
        Channels = new Dictionary<GameServerType, GameChannelProfile>(),
    };

    // 测试会注入记录调用的委托，不运行外部程序。
    public Func<GameLaunchRequest, Task> LaunchAsyncHandler { get; set; } = StartClientAsync;
    public Task LaunchAsync(GameLaunchRequest request) => LaunchAsyncHandler(request);

    private static Task StartClientAsync(GameLaunchRequest request)
    {
        using var process = Process.Start(new ProcessStartInfo(request.Executable)
        {
            WorkingDirectory = request.Directory,
            Arguments = request.Arguments,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("客户端未能启动");
        return Task.CompletedTask;
    }

    public IEnumerable<ModulePage> CreatePages(GameInstanceSet.Runtime runtime) => [new AccountPage(runtime)];

    private sealed class AccountPage(GameInstanceSet.Runtime runtime) : ModulePage
    {
        public override string Key => NavigationKeys.Account;
        public override string Title => LanguageService.Get("Nav.Account");
        public override Icon Icon => Icon.PersonCircle;
        public override Control BuildView() => new TextBlock
        {
            Name = "ExampleAccount",
            Text = runtime.Accounts.Current is { } account ? account.Nickname : LanguageService.Get("Sign.NotLoggedIn"),
            Margin = new Avalonia.Thickness(32),
        };
    }
}

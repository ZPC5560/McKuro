# 接入一款新游戏

[NextGameModule.cs](NextGameModule.cs) 是可以编译的完整示例。两个测试项目直接引用这个文件，正式启动器只注册鸣潮和战双。模块在构建时注册，支持 Native AOT。运行中的客户端不扫描外部 DLL。

## 最小接入步骤

1. 在 `src/McKuro` 下创建自己的模块类，可以从示例复制。实现 [IGameModule](../src/McKuro/Services/IGameModule.cs)，填写稳定编号、命令名、显示名和主程序名。需要通用启动页时同时实现 [IGameLauncher](../src/McKuro/ViewModels/ModulePage.cs)。
2. 如有封面、字标，将图片作为 `AvaloniaResource` 打包，并在 `Artwork`、`Wordmark` 返回对应的 `avares://` 地址。两项都可省略，界面会显示默认背景和游戏名称。
3. 在 [GameRegistry.Default](../src/McKuro/Services/GameRegistry.cs) 列表中加入模块实例并重新构建。若在独立副本中直接复制示例到 `src/McKuro/NextGameModule.cs`，注册代码如下。

```csharp
public static GameRegistry Default { get; } = new([
    new BuiltInGameModule(KuroGame.Waves),
    new BuiltInGameModule(KuroGame.Punish),
    new McKuro.Examples.NextGameModule(),
]);
```

用 `McKuro.exe --game=example` 验证示例会直接打开自己的启动页。接入正式游戏时使用独立的模块名、编号与命令名，保留测试项目中的示例。启动前的命令行解析、单实例唤起、首页、导航、设置与运行实例都使用该注册清单。若仅在测试的 DI 容器注册，生产程序及其命令行不会获得这个模块。

## 模块契约

| 成员 | 行为 |
| --- | --- |
| `Profile.Game` | 非负、唯一、不可重用的持久化编号。鸣潮占用 0，战双占用 1。示例用 `(KuroGame)42`，无需修改枚举 |
| `Key` | 不区分大小写的命令名，使用英文字母、数字、短横线或下划线。如 `Example` 对应 `--game=example` |
| `Profile.ExeName` | 相对安装根目录的主程序文件名。不要放绝对路径、参数或命令行 |
| `DisplayName`、`ShortName` | 首页与设置页标签，默认取游戏名称。可用语言资源覆盖 |
| `ShortcutName` | 桌面快捷方式名称，默认使用 `McKuro - Key`，不含 `.lnk` 后缀 |
| `Profile.Channels` | 模块自己的渠道。没有已验证的端点时保留空表，设置页隐藏渠道选择 |
| `Profile.CommunityGameId` | 可选的库街区游戏编号。与持久化编号、渠道资源 ID 分开，缺失时不调用账号验证接口 |
| `LaunchAsync` | 接收点击时的启动目标、目录、渠道和参数。样例展示本地程序启动，测试会注入记录委托 |
| `CreatePages(runtime)` | 可选的游戏专属页工厂。示例只添加账号页。页面按游戏缓存，使用 `SetPageActive` 管理任务生命周期 |

首页和设置是公共入口。实现 `IGameLauncher` 会增加通用启动页和快捷方式。需要自定义启动页时，可以在 `CreatePages` 返回键为 `NavigationKeys.Launcher` 的专属页面，并省略 `IGameLauncher`。同一游戏内页面键必须唯一。对当前游戏没有实现的页面，导航会隐藏入口并拒绝旧跳转。

## 数据和后台任务

- [GameInstanceSet](../src/McKuro/Services/GameInstanceSet.cs) 按游戏分配 `Paths`、`Loader`、`Downloader` 和 `Accounts`。从页面工厂传入的 `runtime` 取服务，避免使用固定绑定鸣潮的 `AppServices.Paths`、`Downloader`、`GameUpdater`。
- `runtime.ProfileSettings` 每次都读取最新配置。扩展模块的目录、渠道、参数、账号与角色按编号分别保存。临时移除模块会保留数据，编号重新注册后可恢复。鸣潮和战双原有配置格式保留。
- 扩展游戏不参与原有两款游戏之间的账号共享。登录、更新、修复、角色数据等协议需要在模块内按实际服务实现，注册本身不会自动获得这些能力。
- 异步操作开始时固定目标。返回后核对请求、账号、渠道和目录，快速切走再切回时也要拒绝迟到的结果。需要独占写盘的页面可以在工作期间将 `CanChangeGame` 设为 `false`。此时从首页、快捷方式或设置停用当前游戏都无法切走，工作结束后必须恢复为 `true`。
- 用户自定义壁纸优先于模块封面。移除壁纸会恢复该模块的封面，不改变其他游戏的设置。

## 验证

在仓库根目录运行以下命令。测试只使用临时配置和模拟启动目标。

```sh
dotnet test tests/McKuro.Tests -c Release --filter "FullyQualifiedName~NextGameModuleTests"
dotnet test tests/McKuro.UiTests -c Release --filter "FullyQualifiedName~ModuleIntegrationTests|FullyQualifiedName~GameIsolationTests"
dotnet test McKuro.slnx -c Release
```

[注册和持久化测试](../tests/McKuro.Tests/NextGameModuleTests.cs) 验证服务隔离、重复编号与命令名、同 UID 账号、重载和模块移除。[主窗口测试](../tests/McKuro.UiTests/ModuleIntegrationTests.cs) 验证第三款游戏的点击路径、自定义启动页、无启动功能的模块、启动时账号校验和八款游戏的卡片滚动。

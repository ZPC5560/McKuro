using McKuro.Core.Infrastructure;
using McKuro.Core.Services.Companion;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.CloudGame;
using McKuro.Core.Services.Gacha;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Guide;
using McKuro.Core.Services.Kuro;
using McKuro.Core.Services.Launcher;
using McKuro.Core.Services.Roles;
using McKuro.Core.Services.Redeem;
using McKuro.Core.Services.Settings;
using McKuro.Core.Services.Tower;
using McKuro.Core.Services.User;
using McKuro.Core.Services.Update;
using McKuro.Core.Services.Wiki;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ILogLoggerFactory = Microsoft.Extensions.Logging.LoggerFactory;

namespace McKuro.Services;

/// <summary>
/// 服务容器(基于 Microsoft.Extensions.DependencyInjection,AOT 兼容)。
/// <para>
/// 既提供静态 facade(<see cref="Settings"/> / <see cref="GameUpdater"/> 等)以兼容既有代码,
/// 也支持 <see cref="Services"/> 获取真正的 <see cref="IServiceProvider"/>,
/// 便于后续 ViewModel 通过构造注入使用。
/// </para>
/// </summary>
public static class AppServices
{
    private static bool _initialized;

    /// <summary>当前数据目录。</summary>
    public static string AppDataDir { get; private set; } = "";

    /// <summary>根 DI 容器(只能用作根解析,scope 由调用方提供)。</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    /// <summary>根 <see cref="ILoggerFactory"/>。</summary>
    public static ILoggerFactory LoggerFactory { get; private set; } = null!;

    /// <summary>文件日志目录(Windows:软件目录\logs;其他平台:%AppData%\McKuro\logs;为空表示不可用)。</summary>
    public static string LogDir { get; private set; } = "";

    // ---------- 静态 facade 兼容旧调用 ----------

    public static ISettingsService Settings => Services.GetRequiredService<ISettingsService>();
    public static AppDatabase Database => Services.GetRequiredService<AppDatabase>();
    public static CompanionSnapshotService? CompanionSnapshots => Services?.GetRequiredService<CompanionSnapshotService>();
    public static CompanionController Companion => Services.GetRequiredService<CompanionController>();
    public static HttpClient Http => Services.GetRequiredService<HttpClient>();

    /// <summary>大文件下载客户端(无总超时、不解压;挂死保护由调用方的空闲超时负责)。</summary>
    public static HttpClient DownloadHttp => Services.GetRequiredService<GameDownloadHttpClient>().Client;
    public static GamePathResolver Paths => Services.GetRequiredService<GamePathResolver>();
    internal static GameInstanceSet Games => Services.GetRequiredService<GameInstanceSet>();
    public static GameManifestLoader ManifestLoader => Services.GetRequiredService<GameManifestLoader>();
    public static DownloadEngine Downloader => Services.GetRequiredService<DownloadEngine>();
    public static UpdateInstaller Installer => Services.GetRequiredService<UpdateInstaller>();
    public static IGameUpdater GameUpdater => Services.GetRequiredService<IGameUpdater>();
    public static PunishVersionProbe PunishVersions => Services.GetRequiredService<PunishVersionProbe>();
    public static PunishFullInstaller PunishInstaller => Services.GetRequiredService<PunishFullInstaller>();
    public static ResourceLevelService ResourceLevels => Services.GetRequiredService<ResourceLevelService>();
    public static OfficialLauncherRecordService OfficialRecords => Services.GetRequiredService<OfficialLauncherRecordService>();
    public static OfficialLauncherService OfficialLauncher => Services.GetRequiredService<OfficialLauncherService>();
    public static GachaApiClient GachaApi => Services.GetRequiredService<GachaApiClient>();
    public static GachaRecordStore GachaStore => Services.GetRequiredService<GachaRecordStore>();
    public static GachaAnalysisService GachaAnalysis => Services.GetRequiredService<GachaAnalysisService>();
    public static IGachaSyncService GachaSync => Services.GetRequiredService<IGachaSyncService>();
    public static CloudGachaService CloudGacha => Services.GetRequiredService<CloudGachaService>();
    public static IUpPoolProvider UpPools => Services.GetRequiredService<IUpPoolProvider>();
    public static GachaIconCatalogService GachaIcons => Services.GetRequiredService<GachaIconCatalogService>();
    public static KujiequApiClient KujiequApi => Services.GetRequiredService<KujiequApiClient>();
    public static LocalRoleDataReader LocalRoles => Services.GetRequiredService<LocalRoleDataReader>();
    public static IRoleDataService Roles => Services.GetRequiredService<IRoleDataService>();
    public static LauncherInfoService LauncherInfo => Services.GetRequiredService<LauncherInfoService>();
    public static PlayTimeService PlayTime => Services.GetRequiredService<PlayTimeService>();
    public static TowerService Tower => Services.GetRequiredService<TowerService>();
    public static DailyDataService DailyData => Services.GetRequiredService<DailyDataService>();
    public static LocalGameDailyDataService LocalDaily => Services.GetRequiredService<LocalGameDailyDataService>();
    public static LocalPunishDailyService LocalPunishDaily => Services.GetRequiredService<LocalPunishDailyService>();
    public static PunishCommanderService PunishCommanders => Services.GetRequiredService<PunishCommanderService>();
    public static PunishPlayTimeService PunishPlayTime => Services.GetRequiredService<PunishPlayTimeService>();
    public static IKuroClient Kuro => Services.GetRequiredService<IKuroClient>();
    public static KuroAccountService KuroAccounts => Services.GetRequiredService<KuroAccountService>();
    public static KuroSignService KuroSign => Services.GetRequiredService<KuroSignService>();
    public static CloudGameService CloudGame => Services.GetRequiredService<CloudGameService>();
    public static GuideAchievementService Guide => Services.GetRequiredService<GuideAchievementService>();
    public static WikiClient Wiki => Services.GetRequiredService<WikiClient>();
    public static RedemptionCodeService RedeemCodes => Services.GetRequiredService<RedemptionCodeService>();
    public static GeetVerifyService GeetVerify => Services.GetRequiredService<GeetVerifyService>();
    public static AppUpdateService AppUpdate => Services.GetRequiredService<AppUpdateService>();
    public static IconDiskCacheService IconCache => Services.GetRequiredService<IconDiskCacheService>();
    public static HomeWallpaper Wallpaper => Services.GetRequiredService<HomeWallpaper>();
    public static PlatformCapabilities Capabilities => Services.GetRequiredService<PlatformCapabilities>();

    /// <summary>macOS 原生版（Mac App Store WutheringWaves.app）启动与更新查询服务。</summary>
    public static MacAppStoreGameManager MacApp => Services.GetRequiredService<MacAppStoreGameManager>();

    /// <summary>
    /// 提醒通知器(悬浮提醒出口):提醒调度器经 Raise 弹出,
    /// 主窗口 ViewModel 订阅 Raised 事件展示卡片(设置页除外)。
    /// </summary>
    public static ReminderNotifier Reminders => Services.GetRequiredService<ReminderNotifier>();

    /// <summary>
    /// 游戏进程监控(启动中 → 20 秒稳定 → 游戏中 → 退出回空闲)。
    /// 全局单例:LauncherViewModel 订阅状态驱动启动按钮文案,游戏结束动作(保持原样/显示主窗口/退出)也由该事件驱动。
    /// </summary>
    public static GameProcessMonitor GameMonitor { get; } = new(pollInterval: TimeSpan.FromSeconds(1));
    /// <summary>战双进程会话监控（PGR.exe，独立于鸣潮 GameMonitor，避免互相抢占状态）。</summary>
    public static GameProcessMonitor PunishMonitor { get; } = new();

    internal static bool IsGameSessionActive =>
        GameMonitor.State != GameSessionState.Idle || PunishMonitor.State != GameSessionState.Idle;

    /// <summary>
    /// 稳定的设备 ID(持久化到 device-id.txt,跨启动不变)。
    /// 库街区 did 头需用稳定设备码,否则每次启动新 did + 持久 token 会触发极验风控。
    /// <para>
    /// 必须惰性求值:静态字段初始化早于 <see cref="Initialize"/>,此时 AppDataDir 还是空串,
    /// 急切求值会把 device-id.txt 读写到进程当前目录(CWD),与 %AppData% 下的正式 ID 分裂
    /// (CloudGameService 工厂用的是正确目录),恰好制造注释要避免的"每次启动 did 不稳定"。
    /// </para>
    /// </summary>
    public static string StableDeviceId
    {
        get
        {
            if (_stableDeviceId is { } id)
            {
                return id;
            }
            lock (_deviceIdGate)
            {
                return _stableDeviceId ??= LoadOrCreateDeviceId(
                    string.IsNullOrEmpty(AppDataDir)
                        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "McKuro")
                        : AppDataDir);
            }
        }
    }

    private static string? _stableDeviceId;
    private static readonly object _deviceIdGate = new();

    /// <summary>
    /// 跨平台打开文件管理器定位路径(Windows 用默认/explorer,macOS 用 open,Linux 用 xdg-open)。
    /// 返回 false 表示打开失败。
    /// </summary>
    public static bool OpenInFileManager(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }
        try
        {
            if (OperatingSystem.IsWindows())
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true,
                });
            }
            else if (OperatingSystem.IsMacOS())
            {
                System.Diagnostics.Process.Start("open", $"\"{path}\"");
            }
            else
            {
                System.Diagnostics.Process.Start("xdg-open", $"\"{path}\"");
            }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 初始化 DI 容器(只会跑一次)。
    /// </summary>
    public static void Initialize(string? overrideDataDir = null, ILoggerFactory? loggerFactory = null)
    {
        if (_initialized)
        {
            return;
        }

        AppDataDir = overrideDataDir
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "McKuro");

        // McKuro 启动器自带 debug + simple console + 文件日志 三个 provider,Core 用 null factory 防止 AOT 反射回退
        // Windows 下日志写到软件(exe)所在目录的 logs\,便于随程序一起查找;其他平台仍用 %AppData%\McKuro\logs
        LogDir = OperatingSystem.IsWindows()
            ? Path.Combine(AppContext.BaseDirectory, "logs")
            : Path.Combine(AppDataDir, "logs");
        LoggerFactory = loggerFactory ?? ILogLoggerFactory.Create(builder =>
        {
#if DEBUG
            // Debug/Console provider 仅 Debug 构建挂载:WinExe 无控制台,Release 下每条日志会被
            // 多格式化两遍(MEL 按 provider 逐个执行 formatter),输出却进不了任何终端。
            // MCKURO-* 启动诊断走 Console.Error 直写不受影响;Release 排查看 logs\ 文件日志。
            builder
                .AddDebug()
                .AddSimpleConsole(o =>
                {
                    o.SingleLine = true;
                    o.TimestampFormat = "HH:mm:ss ";
                });
#endif
            builder
                .AddProvider(new FileLoggerProvider(LogDir))
                .SetMinimumLevel(LogLevel.Information);
        });

        var services = new ServiceCollection();
        // 传入真实 LoggerFactory:否则容器内 ILoggerFactory 默认为 NullLogger,
        // 所有 DI 注入的 ILogger<T>(如 GeetVerifyService)不会写任何日志
        var isolated = App.HeadlessTestMode || Environment.GetEnvironmentVariable("McKuro_SMOKE") == "1";
        RegisterCore(services, AppDataDir, LoggerFactory, isolated ? AppDataDir : null);
        Services = services.BuildServiceProvider();
        // Wiki 攻略权重抓取是静态类:注入共享客户端,走系统代理与连接池(未注入时用其内置短超时客户端)
        WikiGuideService.UseHttpClient(Services.GetRequiredService<HttpClient>());
        _initialized = true;
    }

    /// <summary>
    /// 优雅退出时释放全局容器与日志工厂(幂等、不抛异常)。
    /// <para>
    /// <see cref="Services"/> 负责释放所有由 DI 构造的 <see cref="IDisposable"/> 单例
    /// (数据库连接、HttpClient 等);<see cref="LoggerFactory"/> 作为外部实例注入容器,
    /// DI 不会代为释放,须在此显式 <see cref="IDisposable.Dispose"/> 以刷新并关闭文件日志句柄。
    /// </para>
    /// </summary>
    public static void Shutdown()
    {
        if (!_initialized)
        {
            return;
        }
        _initialized = false;

        var services = Services;
        var loggerFactory = LoggerFactory;
        Services = null!;
        LoggerFactory = null!;

        try
        {
            GameMonitor.Dispose();
            PunishMonitor.Dispose();
        }
        catch (Exception)
        {
            // 退出阶段忽略释放异常,确保其余资源继续清理
        }

        try
        {
            (services as IDisposable)?.Dispose();
        }
        catch (Exception)
        {
            // 退出阶段忽略释放异常
        }

        try
        {
            loggerFactory?.Dispose();
        }
        catch (Exception)
        {
            // 退出阶段忽略释放异常
        }
    }

    /// <summary>供测试或工具项目以自定义数据目录构建完整容器。</summary>
    public static IServiceProvider BuildForTesting(string dataDir, ILoggerFactory? loggerFactory = null)
    {
        var services = new ServiceCollection();
        RegisterCore(services, dataDir, loggerFactory ?? NullLoggerFactory.Instance, dataDir);
        return services.BuildServiceProvider();
    }

    // 既有页面通过静态入口取服务。无头测试可在独立目录临时挂载包含额外模块的完整容器。
    internal static async Task RunHeadlessAsync(string dataDir, IServiceProvider services, Func<Task> action)
    {
        if (!App.HeadlessTestMode) throw new InvalidOperationException("仅适用于无头测试");
        var previous = (AppDataDir, Services);
        (AppDataDir, Services) = (dataDir, services);
        try { await action(); }
        finally { (AppDataDir, Services) = previous; }
    }

    internal static void RegisterCore(IServiceCollection services, string dataDir, ILoggerFactory loggerFactory, string? roamingRoot)
    {
        services.AddSingleton(loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(LoggerFactoryLogger<>));

        // ---- 基础 ----
        // SocketsHttpHandler + 连接池生命周期(对齐 AsyncImage 的用法):
        // CDN 域名 DNS 轮换时 5 分钟后新建连接取到新 IP,HttpClientHandler 会无限复用旧连接。
        // 系统代理自动检测:macOS 上 HttpClient.DefaultProxy 不读系统代理,显式注入(见 SystemProxyDetector)。
        var systemProxy = McKuro.Core.Services.Infrastructure.SystemProxyDetector.Detect();
        services.AddSingleton(sp =>
        {
            var handler = new System.Net.Http.SocketsHttpHandler
            {
                AutomaticDecompression = System.Net.DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            };
            if (systemProxy is not null)
            {
                handler.Proxy = systemProxy;
            }
            return new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(60),
            };
        });

        // 游戏文件下载专用客户端 —— 与上面那个「元数据客户端」必须分开,原因有二:
        // ① 元数据客户端开着 AutomaticDecompression=All,会给请求带上 Accept-Encoding,
        //    而下载走 HTTP Range 续传。若 CDN 对 206 响应做了压缩,Content-Range 指的是
        //    **压缩体**的偏移,而 .NET 解压后再交给写入方 —— 偏移与清单错位。
        //    当前的防护是"写入量对不上就抛 IOException 进重试",表现为"某些节点偶发下载失败"。
        //    下载侧因此必须 identity + 不解压,让字节流与清单严格一一对应。
        // ② 元数据请求要短超时(60s)快速失败,下载不能有总超时 ——
        //    流式下载的挂死由 FileDownloader 的"单次读取空闲超时"负责,总超时会把
        //    大文件的下到 90% 直接掐掉。
        // (连接池参数对齐 Haiyu 1.4.3 的 GameDownloadSocketHandler;并发上限高于 DownloadEngine
        //  默认的 8,避免连接复用成为瓶颈。)
        services.AddSingleton<GameDownloadHttpClient>(sp =>
        {
            var handler = new System.Net.Http.SocketsHttpHandler
            {
                AutomaticDecompression = System.Net.DecompressionMethods.None,
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 10,
                MaxConnectionsPerServer = 16,
                ConnectTimeout = TimeSpan.FromSeconds(30),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                PooledConnectionLifetime = TimeSpan.FromMinutes(10),
                ResponseDrainTimeout = TimeSpan.FromSeconds(5),
                EnableMultipleHttp2Connections = true,
                UseCookies = false,
            };
            if (systemProxy is not null)
            {
                handler.Proxy = systemProxy;
            }

            var client = new HttpClient(handler, disposeHandler: true)
            {
                // 总超时必须无限:大文件一次续传可能持续几分钟到几十分钟,
                // 挂死保护交给 FileDownloader.DefaultIdleReadTimeout(90s 无数据才重试)。
                Timeout = Timeout.InfiniteTimeSpan,
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Encoding", "identity");
            return new GameDownloadHttpClient(client);
        });
        services.AddSingleton(sp => new SettingsService(dataDir,
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<SettingsService>(), sp.GetRequiredService<IGameCatalog>()));
        services.AddSingleton<ISettingsService>(sp => sp.GetRequiredService<SettingsService>());
        services.AddSingleton<PlatformCapabilities>();
        services.AddSingleton(sp => new MacAppStoreGameManager(
            () => sp.GetRequiredService<GameInstanceSet>().Waves.Paths.GameRootDir,
            sp.GetRequiredService<HttpClient>()));
        services.AddSingleton(sp => new HomeWallpaper(dataDir, sp.GetRequiredService<GameRegistry>()));
        // AppDatabase 构造函数需要 dataDir(不可由容器解析),必须工厂注册
        services.AddSingleton(sp => new AppDatabase(dataDir));
        services.AddSingleton(sp => new CompanionSnapshotService(
            sp.GetRequiredService<AppDatabase>(), dataDir, sp.GetRequiredService<ISettingsService>()));
        services.AddSingleton(sp => new CompanionController(dataDir, sp.GetRequiredService<CompanionSnapshotService>(),
            sp.GetRequiredService<IUpPoolProvider>()));
        foreach (var module in GameRegistry.Default.Modules) services.AddSingleton(module);
        services.AddSingleton<GameRegistry>();
        services.AddSingleton(sp => new OfficialLauncherGameCatalog(
            new GameCatalog(sp.GetRequiredService<GameRegistry>().Modules.Select(module => module.Profile))));
        services.AddSingleton<IGameCatalog>(sp => sp.GetRequiredService<OfficialLauncherGameCatalog>());
        services.AddSingleton<OfficialLauncherConfigReader>(sp => new OfficialLauncherConfigReader(
            sp.GetRequiredService<ILogger<OfficialLauncherConfigReader>>()));
        services.AddSingleton<OfficialLauncherLocator>(sp => new OfficialLauncherLocator(
            sp.GetRequiredService<OfficialLauncherConfigReader>(),
            logger: sp.GetRequiredService<ILogger<OfficialLauncherLocator>>()));
        services.AddSingleton(sp => new OfficialLauncherService(
            sp.GetRequiredService<OfficialLauncherLocator>(),
            sp.GetRequiredService<OfficialLauncherConfigReader>(),
            sp.GetRequiredService<OfficialLauncherGameCatalog>(),
            sp.GetRequiredService<ISettingsService>(),
            sp.GetRequiredService<ILogger<OfficialLauncherService>>()));
        services.AddSingleton<GameInstanceSet>();
        // 旧消费者（抽卡、时长、资源管理及所有写入服务）始终绑定鸣潮，而不是界面当前选择。
        services.AddSingleton(sp => sp.GetRequiredService<GameInstanceSet>().Waves.Paths);
        services.AddSingleton(sp => new PunishVersionProbe(sp.GetRequiredService<IGameCatalog>(),
            sp.GetRequiredService<GameInstanceSet>().Punish.Loader));
        services.AddSingleton(sp => new PunishFullInstaller(sp.GetRequiredService<PunishVersionProbe>(),
            sp.GetRequiredService<GameInstanceSet>().Punish.Downloader, sp.GetRequiredService<UpdateInstaller>(),
            sp.GetRequiredService<ISettingsService>()));
        services.AddSingleton<PlayTimeService>(sp => new PlayTimeService(
            sp.GetRequiredService<GamePathResolver>(),
            sp.GetRequiredService<AppDatabase>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<PlayTimeService>()));
        services.AddSingleton<TowerService>(sp => new TowerService(
            sp.GetRequiredService<KujiequApiClient>(),
            sp.GetRequiredService<IKuroClient>(),
            sp.GetRequiredService<KuroAccountService>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<TowerService>(),
            database: sp.GetRequiredService<AppDatabase>(),
            // 深塔页按设置里的角色 ID 选角色(与角色页一致),未配置时才取第一个
            settings: sp.GetRequiredService<ISettingsService>()));
        services.AddSingleton<DailyDataService>(sp => new DailyDataService(
            sp.GetRequiredService<KujiequApiClient>(),
            sp.GetRequiredService<IKuroClient>(),
            sp.GetRequiredService<KuroAccountService>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<DailyDataService>(),
            settings: sp.GetRequiredService<ISettingsService>()));
        services.AddSingleton<LocalGameDailyDataService>(sp => new LocalGameDailyDataService(
            sp.GetRequiredService<HttpClient>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<LocalGameDailyDataService>(), roamingRoot: roamingRoot));
        services.AddSingleton<LocalPunishDailyService>(sp => new LocalPunishDailyService(
            sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<ISettingsService>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<LocalPunishDailyService>(), roamingRoot: roamingRoot));
        services.AddSingleton<PunishCommanderService>();
        services.AddSingleton<PunishPlayTimeService>(sp => new PunishPlayTimeService(
            sp.GetRequiredService<AppDatabase>(),
            sp.GetRequiredService<ISettingsService>(),
            () => sp.GetRequiredService<GameInstanceSet>().Punish.Paths.GameRootDir));

        // ---- 游戏启动器(鸣潮) ----
        services.AddSingleton(sp => sp.GetRequiredService<GameInstanceSet>().Waves.Loader);
        services.AddSingleton(sp => sp.GetRequiredService<GameInstanceSet>().Waves.Downloader);
        services.AddSingleton<UpdateInstaller>();
        services.AddSingleton<PatchInstaller>();
        services.AddSingleton<IGameUpdater>(sp => new GameUpdater(
            sp.GetRequiredService<GameManifestLoader>(),
            sp.GetRequiredService<DownloadEngine>(),
            sp.GetRequiredService<UpdateInstaller>(),
             sp.GetRequiredService<PatchInstaller>(),
            sp.GetRequiredService<GamePathResolver>(),
            dataDir,
            sp.GetRequiredService<AppDatabase>(),
            settings: sp.GetRequiredService<ISettingsService>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<GameUpdater>(),
            catalog: sp.GetRequiredService<IGameCatalog>()));
        services.AddSingleton<ResourceLevelService>(sp => new ResourceLevelService(
            sp.GetRequiredService<GameManifestLoader>(),
            sp.GetRequiredService<DownloadEngine>(),
            sp.GetRequiredService<GamePathResolver>(),
            settings: sp.GetRequiredService<ISettingsService>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<ResourceLevelService>(),
            // 材质包版本判定需要"本地已安装主版本":主版本已追平的老用户不应被提示重下材质包。
            // 惰性取值(而不是构造时取),避免 DI 构建期就读库/读盘。
            installedVersionProvider: () =>
                sp.GetRequiredService<IGameUpdater>().GetInstalledVersion()));
        // 官方启动器安装记录回写:让"用 McKuro 装好的游戏"被官方启动器识别为已安装,
        // 否则官方「定位游戏目录」会判未安装并触发整包重下。独立工具,不进安装/更新主链路。
        services.AddSingleton<OfficialLauncherRecordService>(sp => new OfficialLauncherRecordService(
            sp.GetRequiredService<GamePathResolver>(),
            sp.GetRequiredService<GameManifestLoader>(),
            settings: sp.GetRequiredService<ISettingsService>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<OfficialLauncherRecordService>()));

        // ---- 抽卡 ----
        services.AddSingleton<GachaApiClient>(sp => new GachaApiClient(
            sp.GetRequiredService<HttpClient>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<GachaApiClient>()));
        services.AddSingleton<GachaRecordStore>();
        services.AddSingleton<IGachaSyncService, GachaSyncService>();
        services.AddSingleton<CloudGachaService>(sp => new CloudGachaService(
            sp.GetRequiredService<CloudGameService>(),
            sp.GetRequiredService<IGachaSyncService>(),
            sp.GetRequiredService<ISettingsService>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<CloudGachaService>()));
        services.AddSingleton<GachaAnalysisService>();
        services.AddSingleton<IUpPoolProvider>(sp => new RemoteUpPoolProvider(
            sp.GetRequiredService<HttpClient>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<RemoteUpPoolProvider>()));
        // 图鉴图标目录:运行时拉取 avatar.json/weapon.json 注入 IconCatalog,
        // 免除"每次版本更新手工补 ResourceId"导致的新角色无头像
        services.AddSingleton(sp => new GachaIconCatalogService(
            sp.GetRequiredService<HttpClient>(),
            dataDir,
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<GachaIconCatalogService>()));

        // ---- 库街区 ----
        // 固定 API 端点不跟随跳转，不带跨账号 Cookie；登录头只放在单次私有请求上。
        services.AddSingleton(_ => new CommunityHttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            Proxy = systemProxy,
            AllowAutoRedirect = false,
            UseCookies = false,
        }) { Timeout = TimeSpan.FromSeconds(60) });
        services.AddSingleton<KujiequApiClient>();
        services.AddSingleton<LocalRoleDataReader>();
        services.AddSingleton<IRoleDataService>(sp => new RoleDataService(
            sp.GetRequiredService<KujiequApiClient>(),
            sp.GetRequiredService<LocalRoleDataReader>(),
            sp.GetRequiredService<AppDatabase>(),
            (KuroClient)sp.GetRequiredService<IKuroClient>(),
            sp.GetRequiredService<KuroAccountService>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<RoleDataService>()));
        services.AddSingleton<LauncherInfoService>();
        services.AddSingleton<IKuroClient>(sp => new KuroClient(sp.GetRequiredService<CommunityHttpClient>()));
        services.AddSingleton<KuroAccountService>();
        services.AddSingleton<KuroSignService>(sp => new KuroSignService(
            (KuroClient)sp.GetRequiredService<IKuroClient>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<KuroSignService>()));

        // ---- 云游戏 / 图鉴 / 极验 ----
        services.AddSingleton(sp =>
        {
            var deviceId = LoadOrCreateDeviceId(dataDir);
            return new CloudGameService(sp.GetRequiredService<HttpClient>(), deviceId);
        });
        services.AddSingleton<GuideApiClient>(sp => new GuideApiClient(
            sp.GetRequiredService<HttpClient>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<GuideApiClient>()));
        // 攻略数据 SQLite 缓存(按 cardRoleId;点角色优先读缓存,未命中/过期才拉网络)
        services.AddSingleton<GuideCacheService>(sp => new GuideCacheService(
            sp.GetRequiredService<AppDatabase>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<GuideCacheService>()));
        services.AddSingleton<GuideAchievementService>(sp => new GuideAchievementService(
            sp.GetRequiredService<CloudGameService>(),
            sp.GetRequiredService<GuideApiClient>(),
            sp.GetRequiredService<ISettingsService>(),
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<GuideAchievementService>(),
            cache: sp.GetRequiredService<GuideCacheService>()));
        services.AddSingleton(sp => new WikiClient(sp.GetRequiredService<CommunityHttpClient>()));
        services.AddSingleton<RedemptionCodeService>(sp => new RedemptionCodeService(
            http: null,
            logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<RedemptionCodeService>()));
        services.AddSingleton<GeetVerifyService>();
        services.AddSingleton<AppUpdateService>();

        // ---- 提醒通知器(notifications.json 当日台账,重启不重复打扰;类别开关见设置页) ----
        services.AddSingleton(sp => new ReminderNotifier(dataDir));

        // ---- 角色图标磁盘持久化缓存(库街区正常时缓存, mcguide 兜底时按名称复用) ----
        services.AddSingleton(sp => new IconDiskCacheService(cacheDir: Path.Combine(dataDir, "icon_cache")));
    }

    private sealed class CommunityHttpClient(HttpMessageHandler handler) : HttpClient(handler);

    /// <summary>读取或生成稳定的设备 ID(云游戏 SDK 用)。</summary>
    private static string LoadOrCreateDeviceId(string appDataDir)
    {
        var path = Path.Combine(appDataDir, "device-id.txt");
        try
        {
            if (File.Exists(path))
            {
                var existing = File.ReadAllText(path).Trim();
                if (!string.IsNullOrEmpty(existing))
                {
                    return existing;
                }
            }
            var id = Guid.NewGuid().ToString("N");
            AtomicFile.WriteAllText(path, id, privateMode: true);
            return id;
        }
        catch (Exception)
        {
            return Guid.NewGuid().ToString("N");
        }
    }

    /// <summary>桥接 <see cref="ILoggerFactory"/> 到 <see cref="ILogger{T}"/> 的通用实现,允许通过 <c>sp.GetRequiredService&lt;ILogger&lt;Foo&gt;&gt;()</c> 解析而不必显式注册每个 T。</summary>
    private sealed class LoggerFactoryLogger<T> : ILogger<T>
    {
        private readonly ILogger _logger;
        public LoggerFactoryLogger(ILoggerFactory factory)
            => _logger = factory.CreateLogger(typeof(T).FullName ?? typeof(T).Name);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            => _logger.BeginScope(state);
        public bool IsEnabled(LogLevel logLevel) => _logger.IsEnabled(logLevel);
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _logger.Log(logLevel, eventId, state, exception, formatter);
    }
}

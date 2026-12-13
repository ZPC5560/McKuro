using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using McKuro.Core.Infrastructure;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging;

namespace McKuro.Core.Services.Game;

/// <summary>更新检查结果。</summary>
public sealed class UpdateCheckResult
{
    public required bool Success { get; init; }
    public string? Message { get; init; }

    /// <summary>服务端版本。</summary>
    public string? ServerVersion { get; init; }

    /// <summary>本地已装版本(无则为 null)。</summary>
    public string? InstalledVersion { get; init; }

    /// <summary>是否有更新(或未安装)。</summary>
    public bool HasUpdate { get; init; }

    /// <summary>是否有预下载。</summary>
    public bool HasPredownload { get; init; }

    /// <summary>
    /// 服务端预告的预载版本本地已完整下载(predownload.json 标记完成)。
    /// 此时 UI 应禁用预下载按钮并显示「预下载完成」,
    /// 对齐上游 1.6 修复:避免下载完成后按钮仍可点、重复触发无响应的预下载。
    /// </summary>
    public bool PredownloadCompleted { get; init; }

    public string? PredownloadVersion { get; init; }

    /// <summary>
    /// 分级预载信息(目标版本、全量/精简各自的体积与所需空间);无预载或该渠道无该协议时为 null。
    /// </summary>
    public PredownloadInfo? PredownloadInfo { get; init; }

    /// <summary>需要下载的文件。</summary>
    public IReadOnlyList<GameFileEntry> FilesToDownload { get; init; } = [];

    public long TotalBytes => FilesToDownload.Sum(f => f.Size);

    /// <summary>是否完全未安装(缺少关键文件)。</summary>
    public bool NotInstalled { get; init; }
}

/// <summary>本地图形组件(DLSS/XeSS 等)版本信息。</summary>
public sealed class LocalFileVersion
{
    public required string DisplayName { get; init; }
    public string Version { get; init; } = "";
}

/// <summary>游戏更新编排:检查更新、预下载、安装、启动。</summary>
public sealed partial class GameUpdater : IGameUpdater
{
    /// <summary>预下载标记文件名(位于暂存目录内)。</summary>
    private const string MarkerFileName = "predownload.json";

    private readonly GameManifestLoader _loader;
    private readonly DownloadEngine _downloader;
    private readonly UpdateInstaller _installer;
    private readonly PatchInstaller _patchInstaller;
    private readonly GamePathResolver _paths;
    private readonly string _appDataDir;
    private readonly AppDatabase? _database;
    private readonly ISettingsService? _settings;
    private readonly Func<GameServerType, string> _indexUrlProvider;
    private readonly ILogger<GameUpdater> _logger;

    /// <summary>
    /// 新版协议 index.json 地址(含 <c>resourcePacks</c>/<c>bundles</c>/<c>predownload</c>)。
    /// <para>
    /// <b>为什么预下载必须走这条通道:</b>旧协议端点(<c>.../10003_Y8xXrXk.../index.json</c>)自 3.8 起
    /// 实测 <c>predownloadSwitch=1</c> 却<b>不再提供</b> <c>predownload</c> 节点 —— 官方把分级预下载
    /// 搬到了新版协议端点。继续读旧端点会永远得到"当前无预载",也就是用户看到的
    /// 「检测不到预载下载」。
    /// </para>
    /// <para>
    /// 返回 null 表示该渠道没有新版协议(WeGame):预下载退回旧协议逻辑(拿不到就如实报无预载)。
    /// </para>
    /// </summary>
    // 可空:调用方指定了自己的清单地址(测试/私有部署)时该通道为 null,见构造器注释。
    private readonly Func<GameServerType, string?>? _packIndexUrlProvider;

    /// <summary>
    /// 是否启用快速校验(对齐 Haiyu 1.4.3 FastVerify)。设置服务缺失(测试/工具场景)时保持关闭,
    /// 即回退全文件 MD5 校验。
    /// </summary>
    private bool FastVerifyEnabled => _settings?.Current.FastVerifyEnabled ?? false;

    public GameUpdater(
        GameManifestLoader loader,
        DownloadEngine downloader,
        UpdateInstaller installer,
        GamePathResolver paths,
        string appDataDir,
        AppDatabase? database = null,
        ISettingsService? settings = null,
        Func<GameServerType, string>? indexUrlProvider = null,
        ILogger<GameUpdater>? logger = null,
        Func<GameServerType, string?>? packIndexUrlProvider = null)
        : this(
            loader,
            downloader,
            installer,
            new PatchInstaller(installer),
            paths,
            appDataDir,
            database,
            settings,
            indexUrlProvider,
            logger,
            packIndexUrlProvider)
    {
    }

    public GameUpdater(
        GameManifestLoader loader,
        DownloadEngine downloader,
        UpdateInstaller installer,
        PatchInstaller patchInstaller,
        GamePathResolver paths,
        string appDataDir,
        AppDatabase? database = null,
        ISettingsService? settings = null,
        Func<GameServerType, string>? indexUrlProvider = null,
        ILogger<GameUpdater>? logger = null,
        Func<GameServerType, string?>? packIndexUrlProvider = null)
    {
        _loader = loader;
        _downloader = downloader;
        _installer = installer;
        _patchInstaller = patchInstaller;
        _paths = paths;
        _appDataDir = appDataDir;
        _database = database;
        _settings = settings;
        _indexUrlProvider = indexUrlProvider ?? KuroEndpoints.ForServerType;
        // 端点提供者的默认值必须与 indexUrlProvider 保持同一语义:
        // 调用方显式指定了自己的清单地址(测试、私有部署)时,不能偷偷连官方新版端点 ——
        // 否则单测会依赖外网,离线环境直接超时(实测 StreamingInstallTests 因此挂起)。
        _packIndexUrlProvider = packIndexUrlProvider
            ?? (indexUrlProvider is null ? KuroEndpoints.ResourcePackIndexForServerType : null);
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<GameUpdater>.Instance;
    }

    /// <summary>
    /// 安装/更新成功后,把当前生效等级的材质包标记刷新到线上版本。
    /// <para>
    /// <b>这是「老用户被重复提醒材质包更新」的根因修复:</b>早先只有「切换画质」会写
    /// <c>launcherDownloadConfig/{pack}.json</c>,用主流程一路更新上来的用户标记会永远停在他们
    /// 上次切画质时的版本。引入版本比对后,这些人就会被提示重新下载几十 GB 材质包 —— 而文件早是新的。
    /// </para>
    /// <para>
    /// <b>为什么在这里做而不是调 ResourceLevelService:</b>那会造成 GameUpdater ↔ ResourceLevelService
    /// 的循环依赖;而本类已持有 <see cref="GameManifestLoader"/>/<see cref="GamePathResolver"/>,
    /// 读一次 resourcePacks 索引就够了。
    /// </para>
    /// <para>
    /// 主清单本身包含当前等级的全部文件(实测 default 主清单 = common ∪ hd),所以安装成功后
    /// 把标记对齐到线上包版本是<b>事实上成立的</b>。任何失败都只记日志:标记是元数据缓存,
    /// 不能让它把"更新成功"变成"更新失败"。
    /// </para>
    /// </summary>
    private async Task RefreshResourcePackMarkersAsync(GameServerType serverType)
    {
        try
        {
            var root = _paths.GameRootDir;
            if (string.IsNullOrEmpty(root))
            {
                return;
            }

            var indexUrl = KuroEndpoints.ResourcePackIndexForServerType(serverType);
            if (indexUrl is null)
            {
                return; // 该渠道没有资源包协议(WeGame 无该端点;国服/B站/国际服都有)
            }

            var index = await _loader.LoadResourcePackIndexAsync(indexUrl).ConfigureAwait(false);
            if (index?.ResourcePacks is null)
            {
                return;
            }

            var bundle = ResourceLevelPlanner.LevelToBundleName(_settings?.Current.ResourceLevel);
            Directory.CreateDirectory(Path.Combine(root, OfficialLauncherRecordService.PackVersionDirName));

            var refreshed = 0;
            foreach (var packName in ResourceLevelPlanner.ResolvePackNames(index, bundle))
            {
                if (!index.ResourcePacks.TryGetValue(packName, out var pack)
                    || string.IsNullOrWhiteSpace(pack.Version))
                {
                    continue;
                }

                // 包名来自服务端:不合法(含路径分隔符/..)时跳过,不能让它把 .json 写到游戏目录外。
                var markerPath = ResourceLevelService.MarkerPath(root, packName);
                if (markerPath is null)
                {
                    _logger.LogWarning("资源包名不合法,跳过刷新标记: {Pack}", packName);
                    continue;
                }

                // 与官方启动器同格式(官方也会读这个文件),只写 packName + version。
                await File.WriteAllTextAsync(
                    markerPath,
                    ResourceLevelService.MarkerJson(packName, pack.Version)).ConfigureAwait(false);
                refreshed++;
            }

            _logger.LogInformation("已刷新材质包标记 {Count} 个(组合 {Bundle})", refreshed, bundle);
        }
        catch (Exception ex)
        {
            // 标记只是元数据:刷新失败不影响已完成的安装。
            _logger.LogWarning(ex, "刷新材质包标记失败(不影响安装结果)");
        }
    }

    /// <summary>
    /// 获取预下载的体积预估(下载字节 / 所需磁盘空间)。
    /// <para>
    /// <b>改走新版协议</b>:旧协议端点自 3.8 起不再提供 <c>predownload</c> 节点,
    /// 从它算出来的体积恒为 0(等于「没有预下载」)。新版协议要按资源等级包逐个读补丁清单,
    /// 全量与精简的体积也不同,所以这里按规格分别给出。
    /// </para>
    /// </summary>
    public Task<PredownloadInfo?> GetPredownloadInfoAsync(
        GameServerType serverType,
        CancellationToken ct = default) => GetPredownloadInfoAsync(serverType, null, ct);

    private async Task<PredownloadInfo?> GetPredownloadInfoAsync(
        GameServerType serverType, LauncherRefresh? refresh, CancellationToken ct)
    {
        var packIndexUrl = _packIndexUrlProvider?.Invoke(serverType);
        if (string.IsNullOrWhiteSpace(packIndexUrl))
        {
            // 该渠道没有新版协议(WeGame):预下载退回旧端点(通常报"无预载")。
            return await GetLegacyPredownloadInfoAsync(serverType, ct).ConfigureAwait(false);
        }

        try
        {
            var root = _paths.GameRootDir;
            var installedVersion = string.IsNullOrEmpty(root) ? null : ReadInstalledVersion(root);
            var bundle = ResourceLevelPlanner.LevelToBundleName(_settings?.Current.ResourceLevel);
            return await _loader.LoadPredownloadInfoAsync(packIndexUrl, bundle, installedVersion, refresh, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取分级预下载信息失败");
            return null;
        }
    }

    /// <summary>旧协议(WeGame 等无新版协议的渠道)的预载信息解析。</summary>
    private async Task<PredownloadInfo?> GetLegacyPredownloadInfoAsync(GameServerType serverType, CancellationToken ct)
    {
        try
        {
            var indexUrl = _indexUrlProvider(serverType);
            var load = await _loader.LoadKuroAsync(indexUrl, preDownload: true, ct).ConfigureAwait(false);
            if (!load.Success || !load.HasPredownload)
            {
                return null;
            }
            var version = load.PredownloadVersion;
            if (string.IsNullOrWhiteSpace(version))
            {
                return null;
            }
            // 旧协议没有「全量/精简」之分,两档同值。
            return new PredownloadInfo
            {
                TargetVersion = version,
                BundleName = "",
                FullBytes = load.PredownloadDownloadBytes,
                MinimalBytes = load.PredownloadDownloadBytes,
                FullDiskBytes = load.PredownloadDiskBytes,
                MinimalDiskBytes = load.PredownloadDiskBytes,
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>获取预下载体积(默认全量规格);无预载或读取失败时为 (0,0)。</summary>
    public async Task<(long DownloadBytes, long DiskBytes)> GetPredownloadEstimateAsync(
        GameServerType serverType,
        CancellationToken ct = default)
    {
        var info = await GetPredownloadInfoAsync(serverType, ct).ConfigureAwait(false);
        return info is null ? (0, 0) : (info.FullBytes, info.FullDiskBytes);
    }

    /// <summary>
    /// 加载「当前正式版本」的完整清单:<b>优先新版协议端点</b>,取不到才回退旧协议。
    /// <para>
    /// <b>这是「官方提示更新、我们没提示」的根因修复。</b>实测 2026-11-12(3.8.0 正式发布当天):
    /// 旧协议端点 <c>default.config.version</c> 仍是 3.7.1,而新版协议端点四个资源包都是 3.8.0 ——
    /// 官方把正式版本发布到了新版协议的 <c>resourcePacks</c> 上,旧端点只是没跟上。
    /// 只读旧端点,版本比较永远是「已是最新」。
    /// </para>
    /// <para>
    /// 回退条件很严格:新版端点缺 resourcePacks / 网络失败 / 清单为空 才回退,避免
    /// "新端点偶发失败就静默退到旧端点、又报已是最新"这类更难排查的表现。WeGame 等
    /// 没有新端点的渠道直接走旧协议。
    /// </para>
    /// </summary>
    private async Task<ManifestLoadResult> LoadCurrentManifestAsync(
        GameServerType serverType,
        CancellationToken ct,
        LauncherRefresh? refresh = null)
    {
        var packIndexUrl = _packIndexUrlProvider?.Invoke(serverType);
        if (!string.IsNullOrWhiteSpace(packIndexUrl))
        {
            var bundle = ResourceLevelPlanner.LevelToBundleName(_settings?.Current.ResourceLevel);
            var packed = await (refresh?.ManifestAsync(_loader, packIndexUrl, bundle, ct)
                ?? _loader.LoadResourcePackManifestAsync(packIndexUrl, bundle, ct))
                .ConfigureAwait(false);
            if (packed is { Success: true, Manifest: not null })
            {
                return packed;
            }
            _logger.LogWarning("新版协议清单不可用,回退旧协议端点(可能是发布过渡期)");
        }

        var indexUrl = _indexUrlProvider(serverType);
        return await _loader.LoadKuroAsync(indexUrl, preDownload: false, ct).ConfigureAwait(false);
    }

    /// <summary>检查更新(依据当前渠道的 index.json)。</summary>
    /// <remarks>
    /// 只比较版本号判断是否有更新,不做全量文件 MD5 校验(数万文件会耗时数分钟,
    /// 表现为"一直在检查状态");文件级差异留给预下载/安装阶段计算。
    /// </remarks>
    public Task<UpdateCheckResult> CheckUpdateAsync(
        GameServerType serverType,
        CancellationToken ct = default) => CheckUpdateAsync(new LauncherRefresh(serverType), ct);

    public async Task<UpdateCheckResult> CheckUpdateAsync(LauncherRefresh refresh, CancellationToken ct = default)
    {
        var serverType = refresh.ServerType;
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root))
        {
            return new UpdateCheckResult
            {
                Success = false,
                Message = CoreStrings.T("Core.Updater.NoGameDirSet", "请先在设置中指定游戏安装目录"),
            };
        }
        // 目标目录可以还不存在(全新安装到用户指定目录):此时视为"一个文件都没有的未安装状态",
        // 照常去拉清单,让界面能算出需要下载多少、并允许直接点「下载安装」。
        // 安装流程自己会 Directory.CreateDirectory,不需要在这里建目录。

        var load = await LoadCurrentManifestAsync(serverType, ct, refresh).ConfigureAwait(false);
        if (!load.Success || load.Manifest is null)
        {
            return new UpdateCheckResult { Success = false, Message = load.Message ?? CoreStrings.T("Core.Updater.ManifestFailed", "获取更新清单失败") };
        }
        // 新版协议没有 default 节点:差分会走分级预载通道(见 InstallAsync),这里不依赖 DefaultData。

        var manifest = load.Manifest;
        // 防御:服务端版本缺失视为拉取失败(避免空版本强制"有更新")
        if (string.IsNullOrWhiteSpace(manifest.Version))
        {
            return new UpdateCheckResult { Success = false, Message = CoreStrings.T("Core.Updater.ManifestNoVersion", "更新清单缺少版本号") };
        }
        var installedVersion = ReadInstalledVersion(root);
        // 「未装完」= 根 exe 不存在(从没装过)**或** 上次安装/更新被中途打断。
        // 后者的关键性:下载途中启动器 exe 就可能已落盘,只看 IsGameInstalled 会把它当成
        // "已安装",于是重启后按钮变成「启动游戏」、既没有续传入口,点启动又因客户端 exe
        // 还没下完而失败(用户反馈的原症状)。标记由 InstallAsync 开头写入、写已装版本时清除。
        var incompleteInstall = ReadIncompleteInstall(root);
        var notInstalled = !_paths.IsGameInstalled || incompleteInstall;

        // [过渡代码 · 下个版本移除] 启动即后台把旧版数据目录里的预载包搬到游戏目录 DiffData。
        // 不 await:几十 GB 的跨盘搬迁可能要几分钟,不能卡住「检查更新」;
        // 真正要消费预载包的 PreDownloadAsync / InstallAsync 会 await 同一个任务。
        StartLegacyPredownloadMigrationInBackground();

        // 自愈:游戏已安装但本地无版本记录(用户用官方启动器装好后首次设置目录),
        // 用清单关键文件做廉价存在性校验,通过则记录版本并判定无更新(否则每次检查都误报有更新)
        var hasUpdate = notInstalled;
        if (installedVersion is null && !notInstalled)
        {
            var verified = VerifyKeyFiles(root, manifest.KeyFiles);
            if (verified)
            {
                WriteInstalledVersion(root, manifest.Version);
                installedVersion = manifest.Version;
            }
            else
            {
                hasUpdate = true;
            }
        }
        else if (!notInstalled)
        {
            // 外部渠道(官方启动器)更新后本地记录会滞后:界面于是报「有更新」而游戏其实已是新版,
            // 用户点「更新」等于无谓重下几十 GB。这里用官方自己写的分包标记
            // (<c>launcherDownloadConfig/{pack}.json</c>)做一次权威校正。
            installedVersion = TryReconcileInstalledVersionFromOfficialMarkers(root, installedVersion, manifest.Version)
                ?? installedVersion;
            hasUpdate = IsVersionOlder(installedVersion, manifest.Version);
        }

        // 预载版本的判定改走新版协议(旧端点自 3.8 起不再给 predownload 节点)。
        // 额外读一次分级预载信息:既要拿目标版本号(新版协议的 predownload 节点里没有),
        // 也要把「全量/精简」的体积透给 UI。读不到就如实当作"当前无预载"。
        var predownloadInfo = await GetPredownloadInfoAsync(serverType, refresh, ct).ConfigureAwait(false);
        var predownloadVersion = predownloadInfo?.TargetVersion ?? load.PredownloadVersion;
        var hasPredownload = predownloadInfo is not null || load.HasPredownload;
        // 预载版本已完整下载到本地时,不再把 HasPredownload 置真(按钮显示「预下载完成」并禁用)。
        // 服务器存在 predownload 节点本身不代表还需要下载。
        var predownloadCompleted = false;
        if (hasPredownload && !string.IsNullOrWhiteSpace(predownloadVersion))
        {
            predownloadCompleted = FindStaging(predownloadVersion, serverType, installedVersion) is not null;
        }

        return new UpdateCheckResult
        {
            Success = true,
            ServerVersion = manifest.Version,
            InstalledVersion = installedVersion,
            HasUpdate = hasUpdate,
            HasPredownload = hasPredownload && !predownloadCompleted,
            PredownloadCompleted = predownloadCompleted,
            PredownloadVersion = predownloadVersion,
            PredownloadInfo = predownloadInfo,
            FilesToDownload = [],
            NotInstalled = notInstalled,
        };
    }

    /// <summary>
    /// 用官方启动器的分包标记校正「本地已装版本」记录,返回校正后的版本(无需校正时返回 null)。
    /// <para>
    /// <b>要解决的误报:</b>用户用官方启动器把游戏更到新版后,McKuro 的
    /// <c>installed_versions</c> 记录仍停在旧值 → 检查更新判 <c>IsVersionOlder</c> 为真,
    /// 界面报「有更新」并提示下载几十 GB,而磁盘上其实已经是新版
    /// (2026-11-12 用户反馈:官方启动器更到 3.8,McKuro 仍报本地 3.7.1)。
    /// </para>
    /// <para>
    /// <b>为什么只认官方标记:</b><c>launcherDownloadConfig/{pack}.json</c> 是官方启动器自己写的
    /// "磁盘上实际装了什么版本的哪个包",是这台机器上关于"已装版本"最可信的记录。
    /// 代价是它可能滞后 —— 所以只在<b>四个条件同时成立</b>时才校正,任一不满足就返回 null
    /// (保持原有版本比较,绝不凭空把版本改新):
    /// </para>
    /// <list type="number">
    /// <item>当前组合的每个包都有标记(缺项 = 装到一半,不可信);</item>
    /// <item>所有标记版本完全一致(混合版本 = 更新中断,不可信);</item>
    /// <item>该版本能按清单语法解析;</item>
    /// <item>它<b>比本地记录新</b>(旧标记无意义,不能把记录改旧)。</item>
    /// </list>
    /// <para>
    /// 取值还会与服务端版本求小(<c>min</c>):标记比线上还新说明是预载/灰度,不能据此宣布"已最新"。
    /// </para>
    /// </summary>
    private string? TryReconcileInstalledVersionFromOfficialMarkers(
        string root,
        string? installedVersion,
        string? serverVersion)
    {
        // 资源等级:设置优先,否则按目录里的标记探测(与启动参数走同一判据)
        var level = ResolveResourceLevel(_settings?.Current);
        var bundle = ResourceLevelPlanner.LevelToBundleName(level);
        var packNames = new[] { "common", bundle.ToLowerInvariant() };

        string? common = null;
        foreach (var packName in packNames)
        {
            var marked = ResourceLevelService.ReadInstalledMarkerVersion(root, packName);
            if (string.IsNullOrWhiteSpace(marked) || !TryParseVersion(marked.Trim(), out _))
            {
                // 缺项或脏值:按"装到一半/不可信"处理,不做任何校正
                return null;
            }

            var trimmed = marked.Trim();
            if (common is null)
            {
                common = trimmed;
            }
            else if (!common.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                // 各包版本不一致 = 更新中断,交给正常的版本比较/修复流程
                return null;
            }
        }

        if (common is null)
        {
            return null;
        }

        // 只有"比本地记录新"才校正:旧标记不能把记录改旧
        if (!IsVersionOlder(installedVersion, common))
        {
            return null;
        }

        // 不能比服务端还新(预载/灰度场景),否则会把"有更新"误判成"已最新"
        if (!string.IsNullOrWhiteSpace(serverVersion)
            && TryParseVersion(serverVersion.Trim(), out _)
            && IsVersionOlder(serverVersion, common))
        {
            _logger.LogDebug(
                "官方标记版本 {Marked} 比线上 {Server} 还新,不做校正",
                common, serverVersion);
            return null;
        }

        _logger.LogInformation(
            "按官方启动器标记校正本地已装版本:{From} → {To}(包={Packs})",
            installedVersion ?? "未记录",
            common,
            string.Join("+", packNames));
        WriteInstalledVersion(root, common);
        return common;
    }

    /// <summary>校验清单关键文件是否存在(廉价存在性检查,不做全量 MD5)。</summary>
    private bool VerifyKeyFiles(string root, IReadOnlyList<string> keyFiles)
    {
        if (keyFiles.Count == 0)
        {
            // 无关键文件定义:保守视为未通过(交由版本比较决定)
            return false;
        }
        try
        {
            foreach (var rel in keyFiles)
            {
                var full = Path.Combine(root, rel);
                if (!File.Exists(full))
                {
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "校验关键文件失败: {Root}", root);
            return false;
        }
    }

    /// <summary>
    /// 判断本地版本是否低于服务端版本(需更新)。
    /// 对齐 Haiyu GetGameContextStatusAsync 的 localV &lt; serverV 数值比较语义,
    /// 但修正 .NET Version 把缺失段视为 -1 的坑("2.2.0" 会被判小于 "2.2.0.0"):
    /// 这里把段数补齐(缺失按 0)后逐段数值比较;
    /// 解析失败(如带尾缀/非数字)时回退忽略大小写与首尾空白的字符串比较。
    /// </summary>
    internal static bool IsVersionOlder(string? installed, string server)
    {
        if (string.IsNullOrWhiteSpace(installed))
        {
            // 无本地版本记录:视为未记录,保守提示更新
            return true;
        }
        if (TryParseVersion(installed.Trim(), out var a) && TryParseVersion(server.Trim(), out var b))
        {
            var len = Math.Max(a.Length, b.Length);
            for (var i = 0; i < len; i++)
            {
                var av = i < a.Length ? a[i] : 0;
                var bv = i < b.Length ? b[i] : 0;
                if (av != bv)
                {
                    return av < bv;
                }
            }
            return false;
        }
        return !string.Equals(installed.Trim(), server.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>把 "2.2.0" 拆成数字段 [2,2,0];非纯数字/超过 4 段返回 false。</summary>
    private static bool TryParseVersion(string s, out int[] parts)
    {
        parts = [];
        var segments = s.Split('.');
        if (segments.Length is 0 or > 4)
        {
            return false;
        }
        var list = new List<int>(segments.Length);
        foreach (var seg in segments)
        {
            if (!int.TryParse(seg, out var n) || n < 0)
            {
                return false;
            }
            list.Add(n);
        }
        parts = list.ToArray();
        return true;
    }

    /// <summary>版本号形态("3.7.0"/"3.7.0.1"),用于从补丁清单路径里挑出版本号。</summary>
    [GeneratedRegex(@"\d+(?:\.\d+)+")]
    private static partial Regex VersionInPathRegex();

    /// <summary>
    /// 从服务端补丁清单提取历史版本号,新→旧排序。
    /// <para>
    /// 对齐 Haiyu <c>SelectGameFolderViewModelV2.Loaded</c>:路径里通常带两个版本号(源版本与目标版本),
    /// 取第 2 个匹配作为该补丁的目标版本。
    /// </para>
    /// <para>
    /// <b>必须先去重再取第 2 个</b>(Haiyu 的 <c>matches.Select(x =&gt; x.Value).Distinct()</c>):
    /// 真实路径形如 <c>.../3.7.0/&lt;hash&gt;/resource/10003/3.7.0/1.0.0/indexFile.json</c> ——
    /// 游戏版本号出现<b>两次</b>,不去重时 <c>[1]</c> 取到的永远是那两个相同的游戏版本
    /// (全部 48 条都得到 "3.7.0"),去重后只剩一个,下拉因此只显示当前版本一个候选。
    /// </para>
    /// <para>
    /// 优先用清单里的一等字段 <see cref="KuroPatchConfig.Version"/>(实测与路径推导结果 48/48 一致);
    /// 该字段缺失时才回退到路径解析。只保留 <see cref="TryParseVersion"/> 认可的纯数字 1~4 段值,避免脏路径污染下拉。
    /// </para>
    /// </summary>
    internal static IReadOnlyList<string> ExtractHistoricalVersions(KuroUpdateData? update)
    {
        var configs = update?.Config?.PatchConfig;
        if (configs is null || configs.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var versions = new List<string>();
        foreach (var config in configs)
        {
            var candidate = ResolvePatchVersion(config);
            if (candidate is null || !TryParseVersion(candidate, out _) || !seen.Add(candidate))
            {
                continue;
            }
            versions.Add(candidate);
        }

        versions.Sort(static (x, y) => CompareVersionStrings(y, x));   // 新版本在前
        return versions;
    }

    /// <summary>解析单条补丁配置的目标版本:一等字段优先,缺失时回退路径解析;取不到返回 null。</summary>
    private static string? ResolvePatchVersion(KuroPatchConfig? config)
    {
        if (config is null)
        {
            return null;
        }
        var declared = config.Version?.Trim();
        if (!string.IsNullOrEmpty(declared))
        {
            return declared;
        }
        if (string.IsNullOrWhiteSpace(config.IndexFile))
        {
            return null;
        }
        // 关键:先去重(游戏版本在路径里重复出现),再取第 2 个作为补丁目标版本
        var distinct = VersionInPathRegex().Matches(config.IndexFile)
            .Select(m => m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return distinct.Count > 1 ? distinct[1] : null;
    }

    /// <summary>按数值段比较两个版本号(段数补齐,缺失按 0);两者都非法时回退字符串比较。</summary>
    private static int CompareVersionStrings(string a, string b)
    {
        if (TryParseVersion(a, out var pa) && TryParseVersion(b, out var pb))
        {
            var len = Math.Max(pa.Length, pb.Length);
            for (var i = 0; i < len; i++)
            {
                var av = i < pa.Length ? pa[i] : 0;
                var bv = i < pb.Length ? pb[i] : 0;
                if (av != bv)
                {
                    return av.CompareTo(bv);
                }
            }
            return 0;
        }
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>预下载:按官方补丁清单下载差异文件到暂存目录,不触碰游戏目录、不做全量 MD5 校验。</summary>
    /// <remarks>
    /// 对齐 Haiyu 预下载逻辑:从 predownload.config.patchConfig 找到匹配本地版本的补丁 →
    /// 下载该补丁的 indexFile.json(差异清单) → 仅下载清单中的文件。不做 ComputeDiff 全量校验,
    /// 因此数万文件的游戏也能立即开始下载。
    /// </remarks>
    /// <returns>暂存目录路径(供稍后安装)。</returns>
    public async Task<(bool Success, string? StagingDir, string? Message)> PreDownloadAsync(
        GameServerType serverType,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default,
        PredownloadSpec spec = PredownloadSpec.Full)
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root))
        {
            return (false, null, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }

        // 新版协议(3.8 起的「资源分类下载」)优先:旧端点已不再提供 predownload 节点。
        var packIndexUrl = _packIndexUrlProvider?.Invoke(serverType);
        if (!string.IsNullOrWhiteSpace(packIndexUrl))
        {
            return await PreDownloadResourcePacksAsync(packIndexUrl, serverType, spec, progress, ct)
                .ConfigureAwait(false);
        }

        // ---- 以下为旧协议路径(仅剩 WeGame 等无新版协议的渠道) ----
        var indexUrl = _indexUrlProvider(serverType);
        var load = await _loader.LoadKuroAsync(indexUrl, preDownload: false, ct).ConfigureAwait(false);
        if (!load.Success || load.Manifest is null)
        {
            return (false, null, load.Message);
        }

        var manifest = load.Manifest;
        var targetVersion = load.Predownload?.Version;
        if (string.IsNullOrWhiteSpace(targetVersion))
        {
            return (false, null, CoreStrings.T("Core.Updater.NoPredownload", "当前没有可用的预载版本"));
        }
        // 本地安装版本
        var installedVersion = ReadInstalledVersion(root);

        // 找匹配本地版本的补丁项(predownload.config.patchConfig,纯内存匹配,无二次网络请求)
        var (patchUrl, cdnPrefix, patchConfig) = await ResolvePatchFromIndexAsync(
            load.Predownload,
            load.DefaultData,
            installedVersion,
            ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(patchUrl) || patchConfig is null)
        {
            // Haiyu 只接受从当前本地版本精确匹配到的预载补丁,不能误把默认版本差异当未来版本预载。
            return (false, null, CoreStrings.T("Core.Updater.PredownloadNotFound", "未找到与本地版本匹配的官方预载补丁"));
        }

        var patchLoad = await _loader.LoadPatchAsync(
            patchUrl,
            baseUrl: cdnPrefix + "/" + (patchConfig.BaseUrl ?? "").TrimStart('/'),
            indexFileMd5: patchConfig.IndexFileMd5,
            ct: ct).ConfigureAwait(false);
        if (!patchLoad.Success || patchLoad.Manifest is null || patchLoad.Manifest.Files.Count == 0)
        {
            return (false, null, patchLoad.Message ?? CoreStrings.T("Core.Updater.PredownloadManifestUnavailable", "预载补丁清单不可用"));
        }

        // 为补丁文件补全下载地址(CDN + FromFolder + dest,与 Haiyu GetBaseUrl 一致)
        var patchFiles = patchLoad.Manifest.Files;
        // 预下载目标版本号记录,暂存目录按版本隔离。保留已有 .part 文件以支持断点续传。
        var downloadBytes = patchFiles.Sum(f => f.Size);
        // 暂存目录在游戏目录下的 DiffData:下载盘即游戏盘。
        // 版本号来自服务端,PredownloadStagingDir 只接受纯数字版本号(拒绝 ".."/绝对路径等,见 H3)。
        if (!GamePathResolver.IsSafeVersionSegment(targetVersion))
        {
            _logger.LogWarning("服务端预载版本号不合法,拒绝使用: {Version}", targetVersion);
            return (false, null, CoreStrings.T("Core.Updater.InvalidServerVersion", "服务端返回的版本号无效"));
        }
        var staging = _paths.PredownloadStagingDir(targetVersion);
        if (string.IsNullOrEmpty(staging))
        {
            return (false, null, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }
        // [过渡代码 · 下个版本移除] 先把旧版数据目录里的预载包搬到游戏目录,再继续(可断点续传)。
        await MigrateLegacyPredownloadAsync(root, progress).WaitAsync(ct).ConfigureAwait(false);
        if (!HasFreeSpace(staging, downloadBytes))
        {
            return (false, null, CoreStrings.F("Core.Updater.DownloadDiskFull", $"预载下载盘空间不足: {FormatBytes(downloadBytes)}", FormatBytes(downloadBytes)));
        }
        var requiredBytes = patchConfig.Ext?.RequiredDiskSpace ?? patchConfig.UnCompressSize ?? 0;
        if (!HasFreeSpace(root, requiredBytes))
        {
            return (false, null, CoreStrings.F("Core.Updater.GameDiskFull", $"游戏盘空间不足: {FormatBytes(requiredBytes)}", FormatBytes(requiredBytes)));
        }
        Directory.CreateDirectory(staging);
        var existingMeta = await ReadPreDownloadMetaAsync(staging, ct).ConfigureAwait(false);
        if (existingMeta is null
            ? Directory.EnumerateFileSystemEntries(staging).Any()
            : !string.Equals(existingMeta.Version, targetVersion, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(existingMeta.SourceVersion, installedVersion, StringComparison.OrdinalIgnoreCase)
                || existingMeta.ServerType != serverType)
        {
            // 递归删除前最后一道断言:目标必须是 DiffData 的直接子目录(防御版本号校验之外的任何漏洞)。
            if (!GamePathResolver.IsDirectChildOf(_paths.DiffDataDir, staging))
            {
                _logger.LogError("拒绝删除非 DiffData 直接子目录的暂存目录: {Path}", staging);
                return (false, null, CoreStrings.T("Core.Updater.InvalidServerVersion", "服务端返回的版本号无效"));
            }
            Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
        }

        var meta = new PreDownloadMeta
        {
            Version = targetVersion,
            SourceVersion = installedVersion,
            ServerType = serverType,
            Completed = false,
            PatchIndexUrl = patchUrl,
            IndexFileMd5 = patchConfig.IndexFileMd5,
            BaseUrl = patchConfig.BaseUrl,
            DownloadBaseUrl = patchLoad.Manifest.PatchPlan?.BaseUrl,
        };
        var metaPath = Path.Combine(staging, "predownload.json");
        await File.WriteAllTextAsync(
            metaPath,
            JsonSerializer.Serialize(meta, GameMetaJsonContext.Default.PreDownloadMeta),
            ct).ConfigureAwait(false);

        progress?.Report(new DownloadProgress
        {
            FileIndex = 0,
            FileTotal = patchFiles.Count,
            BytesDownloaded = 0,
            BytesTotal = patchFiles.Sum(f => f.Size),
            SpeedBps = 0,
            CurrentFile = CoreStrings.F("Core.Updater.FilesFound", $"发现 {patchFiles.Count} 个待下载文件,开始下载…", patchFiles.Count),
        });

        // 下载补丁差异文件到暂存目录
        var (success, failures) = await _downloader.DownloadManyAsync(
            patchFiles,
            baseUrl: "",
            staging,
            progress,
            ct).ConfigureAwait(false);

        if (failures.Count > 0)
        {
            return (false, staging, CoreStrings.F("Core.Updater.DownloadFailures", $"有 {failures.Count} 个文件下载失败: {failures[0]}", failures.Count, failures[0]));
        }

        // 仅在全部包完成 MD5 校验后将预载标记切换为可安装。
        meta.Completed = true;
        await File.WriteAllTextAsync(
            metaPath,
            JsonSerializer.Serialize(meta, GameMetaJsonContext.Default.PreDownloadMeta),
            ct).ConfigureAwait(false);

        return (true, staging, null);
    }

    /// <summary>
    /// 3.8 起的分级预下载:按资源等级包(common + 等级包)下载各自的差异包到暂存目录。
    /// <para>
    /// <b>为什么按包递归而不是一次拉一份清单</b>:新版协议的 <c>predownload</c> 节点把内容拆成
    /// <c>common</c>/<c>hd</c>/<c>sd</c>/<c>uhd</c> 多个包,每个包有<b>自己的</b> indexFile 与 baseUrl;
    /// 少下一个包,装完就会缺文件。
    /// </para>
    /// <para>
    /// <b>全量/精简</b>由补丁清单顶层的 <c>tagGroups.min.exclude_prefixes</c> 决定(见
    /// <see cref="PredownloadPlanner"/>):精简规格整组剔除可后补的内容,与官方启动器口径一致。
    /// </para>
    /// </summary>
    private async Task<(bool Success, string? StagingDir, string? Message)> PreDownloadResourcePacksAsync(
        string packIndexUrl,
        GameServerType serverType,
        PredownloadSpec spec,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root))
        {
            return (false, null, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }

        var installedVersion = ReadInstalledVersion(root);
        var bundle = ResourceLevelPlanner.LevelToBundleName(_settings?.Current.ResourceLevel);
        var info = await _loader.LoadPredownloadInfoAsync(packIndexUrl, bundle, installedVersion, ct)
            .ConfigureAwait(false);
        if (info is null)
        {
            return (false, null, CoreStrings.T("Core.Updater.NoPredownload", "当前没有可用的预载版本"));
        }

        var targetVersion = info.TargetVersion;
        // 版本号来自服务端,PredownloadStagingDir 只接受纯数字版本号(拒绝 ".."/绝对路径等)。
        if (!GamePathResolver.IsSafeVersionSegment(targetVersion))
        {
            _logger.LogWarning("服务端预载版本号不合法,拒绝使用: {Version}", targetVersion);
            return (false, null, CoreStrings.T("Core.Updater.InvalidServerVersion", "服务端返回的版本号无效"));
        }

        // 逐个包取补丁清单并按规格过滤 —— 下载集合必须与体积预估同源(同一份 PredownloadPlanner 判据),
        // 否则会出现「预演说 7.30 GB、实际下了 12 GB」。
        var patchPlans = new List<(PredownloadPackPlan Plan, ManifestLoadResult Load)>();
        foreach (var packPlan in info.Packs)
        {
            var patchLoad = await _loader.LoadPatchAsync(
                packPlan.PatchIndexUrl,
                packPlan.BaseUrl,
                packPlan.IndexFileMd5,
                ct,
                spec).ConfigureAwait(false);
            if (!patchLoad.Success || patchLoad.Manifest is null || patchLoad.Manifest.PatchPlan is null)
            {
                return (false, null, patchLoad.Message
                    ?? CoreStrings.T("Core.Updater.PredownloadManifestUnavailable", "预载补丁清单不可用"));
            }
            patchPlans.Add((packPlan, patchLoad));
        }

        // 各包的补丁文件合并成一次下载:共用并发/限速/进度/续传,避免串行等待。
        var allFiles = new List<GameFileEntry>();
        foreach (var (_, load) in patchPlans)
        {
            allFiles.AddRange(load.Manifest!.Files);
        }
        if (allFiles.Count == 0)
        {
            return (false, null, CoreStrings.T("Core.Updater.PredownloadManifestUnavailable", "预载补丁清单不可用"));
        }

        var downloadBytes = allFiles.Sum(f => f.Size);
        var staging = _paths.PredownloadStagingDir(targetVersion, spec);
        if (string.IsNullOrEmpty(staging))
        {
            return (false, null, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }
        // [过渡代码 · 下个版本移除] 先把旧版数据目录里的预载包搬到游戏目录,再继续(可断点续传)。
        await MigrateLegacyPredownloadAsync(root, progress).WaitAsync(ct).ConfigureAwait(false);
        if (!HasFreeSpace(staging, downloadBytes))
        {
            return (false, null, CoreStrings.F("Core.Updater.DownloadDiskFull", $"预载下载盘空间不足: {FormatBytes(downloadBytes)}", FormatBytes(downloadBytes)));
        }
        // 所需空间用「本次下载 + 最大单文件」,复现官方口径(实测国服 3.8.0 HD:12.08 GiB 下载 / 13.48 GiB 预留)。
        // 旧实现取 patchConfig.ext.requiredDiskSpace,新协议该值是游戏盘上差分合成的峰值占用,对预下载明显偏大。
        var requiredBytes = info.DiskBytesFor(spec);
        if (!HasFreeSpace(root, requiredBytes))
        {
            return (false, null, CoreStrings.F("Core.Updater.GameDiskFull", $"游戏盘空间不足: {FormatBytes(requiredBytes)}", FormatBytes(requiredBytes)));
        }

        Directory.CreateDirectory(staging);
        var existingMeta = await ReadPreDownloadMetaAsync(staging, ct).ConfigureAwait(false);
        if (existingMeta is null
            ? Directory.EnumerateFileSystemEntries(staging).Any()
            : !string.Equals(existingMeta.Version, targetVersion, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(existingMeta.SourceVersion, installedVersion, StringComparison.OrdinalIgnoreCase)
                || existingMeta.ServerType != serverType
                // 同一版本换规格(全量↔精简)必须重下:两份目录虽然分开,但若老记录没有 spec 字段
                // (反序列化成 Full)而本次选精简,直接复用会得到一份规格不符的预载包。
                || existingMeta.Spec != spec)
        {
            // 递归删除前最后一道断言:目标必须是 DiffData 的直接子目录(防御版本号校验之外的任何漏洞)。
            if (!GamePathResolver.IsDirectChildOf(_paths.DiffDataDir, staging))
            {
                _logger.LogError("拒绝删除非 DiffData 直接子目录的暂存目录: {Path}", staging);
                return (false, null, CoreStrings.T("Core.Updater.InvalidServerVersion", "服务端返回的版本号无效"));
            }
            Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
        }

        var meta = new PreDownloadMeta
        {
            Version = targetVersion,
            SourceVersion = installedVersion,
            ServerType = serverType,
            Completed = false,
            Spec = spec,
            Packs = patchPlans.Select(p => new PreDownloadPackMeta
            {
                PackName = p.Plan.PackName,
                PatchIndexUrl = p.Plan.PatchIndexUrl,
                BaseUrl = p.Plan.BaseUrl ?? "",
                IndexFileMd5 = p.Plan.IndexFileMd5,
            }).ToList(),
        };
        var metaPath = Path.Combine(staging, MarkerFileName);
        await File.WriteAllTextAsync(
            metaPath,
            JsonSerializer.Serialize(meta, GameMetaJsonContext.Default.PreDownloadMeta),
            ct).ConfigureAwait(false);

        progress?.Report(new DownloadProgress
        {
            FileIndex = 0,
            FileTotal = allFiles.Count,
            BytesDownloaded = 0,
            BytesTotal = downloadBytes,
            SpeedBps = 0,
            CurrentFile = CoreStrings.F("Core.Updater.FilesFound", $"发现 {allFiles.Count} 个待下载文件,开始下载…", allFiles.Count),
        });

        var (_, failures) = await _downloader.DownloadManyAsync(
            allFiles,
            baseUrl: "",
            staging,
            progress,
            ct).ConfigureAwait(false);
        if (failures.Count > 0)
        {
            return (false, staging, CoreStrings.F("Core.Updater.DownloadFailures", $"有 {failures.Count} 个文件下载失败: {failures[0]}", failures.Count, failures[0]));
        }

        // 仅在全部包完成 MD5 校验后将预载标记切换为可安装。
        meta.Completed = true;
        await File.WriteAllTextAsync(
            metaPath,
            JsonSerializer.Serialize(meta, GameMetaJsonContext.Default.PreDownloadMeta),
            ct).ConfigureAwait(false);

        return (true, staging, null);
    }

    /// <summary>
    /// 在补丁清单里找与本地版本<b>精确匹配</b>的那一项(纯内存,不触网);没有或缺 indexFile 时返回 null。
    /// Haiyu 不会把最新项误当成任意本地版本的补丁。
    /// </summary>
    private static KuroPatchConfig? FindPatchConfig(KuroUpdateData? patchData, string? installedVersion)
    {
        if (patchData?.Config?.PatchConfig is not { Count: > 0 } configs
            || string.IsNullOrWhiteSpace(installedVersion))
        {
            return null;
        }
        var match = configs.FirstOrDefault(p =>
            p.Version is not null
            && string.Equals(p.Version, installedVersion, StringComparison.OrdinalIgnoreCase));
        return match is null || string.IsNullOrWhiteSpace(match.IndexFile) ? null : match;
    }

    /// <summary>精确匹配本地版本的补丁，并探测承载 indexFile 的可用 CDN。</summary>
    private async Task<(string? Url, string? CdnPrefix, KuroPatchConfig? PatchConfig)> ResolvePatchFromIndexAsync(
        KuroUpdateData? patchData,
        KuroUpdateData? cdnData,
        string? installedVersion,
        CancellationToken ct)
    {
        var match = FindPatchConfig(patchData, installedVersion);
        if (match?.IndexFile is null)
        {
            return (null, null, null);
        }

        var cdnPrefix = await _loader.SelectCdnAsync(cdnData?.CdnList, match.IndexFile, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(cdnPrefix))
        {
            return (null, null, null);
        }
        cdnPrefix = cdnPrefix.TrimEnd('/');
        return (cdnPrefix + "/" + match.IndexFile.TrimStart('/'), cdnPrefix, match);
    }

    /// <summary>
    /// 执行安装:优先消费已完成预载,否则匹配当前本地版本的官方补丁,最后回退完整清单。
    /// </summary>
    public async Task<(bool Success, string? Message)> InstallAsync(
        GameServerType serverType,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default,
        PredownloadSpec spec = PredownloadSpec.Full)
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root))
        {
            return (false, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }
        // 全新安装到用户指定目录时目标目录可能还不存在:先建出来。
        // 下载/落位全部依赖该目录可用(临时目录 DiffData 也在它下面)。
        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "创建游戏目录失败: {Root}", root);
            return (false, CoreStrings.F("Core.Updater.CreateGameDirFailed",
                $"无法创建游戏目录: {root}", root));
        }

        // 优先新版协议端点:正式版本发布在那里,旧端点会滞后(见 LoadCurrentManifestAsync)。
        var load = await LoadCurrentManifestAsync(serverType, ct).ConfigureAwait(false);
        if (!load.Success || load.Manifest is null)
        {
            return (false, load.Message ?? CoreStrings.T("Core.Updater.ManifestFailed", "获取更新清单失败"));
        }

        var manifest = load.Manifest;
        var installedVersion = ReadInstalledVersion(root);
        // 安装真正开始前打「未完成」标记:此后若被打断(关掉应用/下载失败/取消),
        // 下次启动必须继续按「未装完」处理,而不是因为根 exe 已落盘就误判为已安装。
        // 标记在成功写出已装版本的地方清除(见下方三处 ClearIncompleteInstallFlag)。
        MarkIncompleteInstall(root);

        // [过渡代码 · 下个版本移除] 等旧位置的预载包搬完再找暂存目录,
        // 否则升级后第一次点「安装更新」会在旧位置消费预载包(跨卷复制,慢)。
        await MigrateLegacyPredownloadAsync(root, progress).WaitAsync(ct).ConfigureAwait(false);
        var stagingDir = FindStaging(manifest.Version, serverType, installedVersion);
        ManifestLoadResult? patchLoad = null;
        // 本次使用的官方补丁临时目录(按补丁固定命名);为 null 表示没走官方补丁下载。
        string? patchTempDir = null;

        if (stagingDir is not null)
        {
            var meta = await ReadPreDownloadMetaAsync(stagingDir, ct).ConfigureAwait(false);
            if (meta is not null)
            {
                // 3.8 起的分级预载:多个包各有补丁清单,合并成一份安装计划(下载早已完成,这里只是重建清单)。
                // 老格式(单补丁)走原有分支,已下好的预载包不会因升级而作废。
                patchLoad = meta.Packs is { Count: > 0 }
                    ? await LoadMergedPreDownloadPatchAsync(meta, ct).ConfigureAwait(false)
                    : await LoadLegacyPreDownloadPatchAsync(meta, ct).ConfigureAwait(false);
                if (patchLoad is null || !patchLoad.Success || patchLoad.Manifest?.PatchPlan is null)
                {
                    _logger.LogWarning("预载补丁清单重新加载失败,回退当前版本更新: {Message}", patchLoad?.Message);
                    patchLoad = null;
                    stagingDir = null;
                }
            }
            else
            {
                stagingDir = null;
            }
        }

        // 新版协议的差分更新:各包 patchConfig 里「从本地版本升到目标版本」的补丁清单。
        // 先于旧协议分支尝试 —— 新版协议的 DefaultData 为 null,旧分支根本进不去,
        // 不接这条就只能逐文件对齐完整清单(实测 3.7.1→3.8.0 差分 12.08 GiB vs 全量几十 GB)。
        if (stagingDir is null)
        {
            var packIndexUrl = _packIndexUrlProvider?.Invoke(serverType);
            if (!string.IsNullOrWhiteSpace(packIndexUrl))
            {
                var bundle = ResourceLevelPlanner.LevelToBundleName(_settings?.Current.ResourceLevel);
                var plan = await _loader.LoadUpdatePatchPlanAsync(packIndexUrl, bundle, installedVersion, ct, spec)
                    .ConfigureAwait(false);
                if (plan is not null)
                {
                    var (downloaded, tempDir, message) = await DownloadUpdatePatchAsync(
                        plan, installedVersion, progress, ct).ConfigureAwait(false);
                    if (downloaded && tempDir is not null)
                    {
                        stagingDir = tempDir;
                        patchTempDir = tempDir;
                        patchLoad = await LoadMergedPreDownloadPatchAsync(
                            new PreDownloadMeta
                            {
                                Version = plan.TargetVersion,
                                SourceVersion = installedVersion,
                                ServerType = serverType,
                                // 与下载时同一规格:精简预载只有精简清单里的差分包,
                                // 按全量清单去装会去找根本不存在的文件而失败。
                                Spec = plan.Spec,
                                Packs = plan.Packs.Select(p => new PreDownloadPackMeta
                                {
                                    PackName = p.PackName,
                                    PatchIndexUrl = p.PatchIndexUrl,
                                    BaseUrl = p.BaseUrl ?? "",
                                    IndexFileMd5 = p.IndexFileMd5,
                                }).ToList(),
                            },
                            ct).ConfigureAwait(false);
                        if (patchLoad is null || !patchLoad.Success || patchLoad.Manifest?.PatchPlan is null)
                        {
                            _logger.LogWarning("差分清单重建失败,回退完整清单: {Message}", patchLoad?.Message);
                            patchLoad = null;
                            stagingDir = null;
                            patchTempDir = null;
                        }
                    }
                    else
                    {
                        _logger.LogWarning("差分更新包下载失败,回退完整清单: {Message}", message);
                    }
                }
            }
        }

        // 只有默认节点已经切换到预载目标版本时,才消费预载目录。
        // 服务器存在 predownload 节点本身不会触发未来版本下载。
        if (stagingDir is null && load.DefaultData is not null)
        {
            var (patchUrl, cdnPrefix, patchConfig) = await ResolvePatchFromIndexAsync(
                load.DefaultData,
                load.DefaultData,
                installedVersion,
                ct).ConfigureAwait(false);
            if (patchUrl is not null && cdnPrefix is not null && patchConfig is not null)
            {
                var patchBaseUrl = cdnPrefix + "/" + (patchConfig.BaseUrl ?? "").TrimStart('/');
                patchLoad = await _loader.LoadPatchAsync(
                    patchUrl,
                    patchBaseUrl,
                    patchConfig.IndexFileMd5,
                    ct).ConfigureAwait(false);
                if (patchLoad.Success && patchLoad.Manifest?.PatchPlan is not null)
                {
                    var patchFiles = patchLoad.Manifest.Files;
                    var patchDownloadBytes = patchFiles.Sum(f => f.Size);
                    var patchDiskBytes = patchConfig.Ext?.RequiredDiskSpace ?? patchConfig.UnCompressSize ?? 0;
                    // 补丁包临时目录也在游戏目录下的 DiffData:下载盘即游戏盘,装完即删。
                    // 按补丁固定命名(而不是每次新 GUID):下载中断/取消后下次安装能复用已下文件与 .part 续传。
                    var tempDir = _paths.PatchInstallTempDir(
                        GamePathResolver.ComputePatchKey(patchConfig.IndexFile, patchConfig.IndexFileMd5, installedVersion));
                    if (string.IsNullOrEmpty(tempDir))
                    {
                        return (false, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
                    }
                    // install_tmp 下其它子目录都是别的补丁(或旧版 GUID 目录)留下的,不会再被复用。
                    CleanStaleInstallTemp(tempDir);
                    if (!HasFreeSpace(tempDir, patchDownloadBytes))
                    {
                        return (false, CoreStrings.F("Core.Updater.DownloadDiskFull", $"更新下载盘空间不足: {FormatBytes(patchDownloadBytes)}", FormatBytes(patchDownloadBytes)));
                    }
                    if (!HasFreeSpace(root, patchDiskBytes))
                    {
                        return (false, CoreStrings.F("Core.Updater.GameDiskFull", $"游戏盘空间不足: {FormatBytes(patchDiskBytes)}", FormatBytes(patchDiskBytes)));
                    }
                    stagingDir = tempDir;
                    patchTempDir = tempDir;
                    Directory.CreateDirectory(stagingDir);
                    var (_, failures) = await _downloader.DownloadManyAsync(
                        patchFiles,
                        "",
                        stagingDir,
                        progress,
                        ct).ConfigureAwait(false);
                    if (failures.Count > 0)
                    {
                        // 不删临时目录:已下完的文件与 .part 由 MD5/分片哈希保护,下次安装同一补丁时直接续传。
                        // 回退完整清单成功后再清理(见下方 patchTempDir)。
                        _logger.LogWarning("官方补丁下载失败,回退完整清单(保留已下载部分以便续传): {Message}", failures[0]);
                        patchLoad = null;
                        stagingDir = null;
                    }
                }
                else
                {
                    _logger.LogWarning("官方补丁清单不可用,回退完整清单: {Message}", patchLoad.Message);
                    patchLoad = null;
                }
            }
        }

        // 补丁没动过游戏目录就失败(如缺 hpatchz、空间预检失败)时保留的暂存目录:
        // 预载包仍然可用,完整清单回退成功后才清理(失败则留给下次重试补丁)。
        string? retainedStaging = null;

        if (stagingDir is not null && patchLoad?.Manifest?.PatchPlan is not null)
        {
            // hpatchz 是原地改写游戏文件的:一旦开始写游戏目录,这份暂存就不能再对同一目录重复应用。
            var gameTouched = false;
            PatchInstallResult patchResult;
            try
            {
                patchResult = await _patchInstaller.InstallAsync(
                    patchLoad.Manifest.PatchPlan,
                    stagingDir,
                    root,
                    patchLoad.Manifest.Files,
                    progress,
                    ct,
                    onGameFolderModified: () => gameTouched = true).ConfigureAwait(false);
            }
            catch (Exception) when (gameTouched)
            {
                // 取消(或文件被占用等异常)发生在已改写游戏目录之后:清除 Completed 标记,
                // 避免下次把同一差分盲目应用到半成品目录上。
                InvalidateStagingAfterPartialPatch(stagingDir, patchTempDir);
                throw;
            }

            if (patchResult.Success)
            {
                (bool Success, string? Message) verified;
                try
                {
                    verified = await EnsureManifestCompleteAsync(manifest, root, progress, ct).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // 补丁已完整应用、但最终校验被取消/异常中断:目录已是新版本形态,同样不能再应用一次。
                    InvalidateStagingAfterPartialPatch(stagingDir, patchTempDir);
                    throw;
                }
                if (verified.Success)
                {
                    DeletePatchFiles(root, patchLoad.Manifest.PatchPlan.DeleteFiles, manifest);
                    WriteInstalledVersion(root, manifest.Version);
                    await RefreshResourcePackMarkersAsync(serverType).ConfigureAwait(false);
                    TryDeleteStagingDirectory(stagingDir);
                    TryDeleteStagingDirectory(patchTempDir);
                    return (true, CoreStrings.F("Core.Updater.PatchInstalled", $"补丁安装完成,版本 {manifest.Version}", manifest.Version));
                }
                _logger.LogWarning("补丁安装后最终校验未通过,回退完整清单: {Message}", verified.Message);
            }
            else
            {
                _logger.LogWarning(
                    "补丁安装失败,回退完整清单(游戏目录{Touched}被改写): {Message}",
                    patchResult.GameFolderModified ? "已" : "未",
                    patchResult.Message);
            }

            if (patchResult.Success || patchResult.GameFolderModified)
            {
                // 补丁已写入游戏目录但未完成时,其预载包不能再复用,否则会对已变更目录重复打差分。
                TryDeleteStagingDirectory(stagingDir);
                TryDeleteStagingDirectory(patchTempDir);
            }
            else
            {
                // 游戏目录没被动过(缺 hpatchz、空间预检失败、差分包缺失…):预载包仍然有效,
                // 不能删掉后再走需要更多空间的完整下载;完整回退成功后再清理。
                retainedStaging = stagingDir;
            }
        }

        var fullResult = await EnsureManifestCompleteAsync(manifest, root, progress, ct).ConfigureAwait(false);
        if (!fullResult.Success)
        {
            return fullResult;
        }
        WriteInstalledVersion(root, manifest.Version);
        await RefreshResourcePackMarkersAsync(serverType).ConfigureAwait(false);
        // 已按完整清单装到目标版本:本次的补丁临时目录与保留下来的预载包都过期了。
        TryDeleteStagingDirectory(retainedStaging);
        TryDeleteStagingDirectory(patchTempDir);
        return (true, fullResult.Message ?? CoreStrings.F("Core.Updater.Updated", $"更新完成,版本 {manifest.Version}", manifest.Version));
    }

    /// <summary>作废预载包时写入 predownload.json 的来源版本:不是合法版本号,永远不会与本地版本匹配。</summary>
    private const string PartialPatchSourceVersion = "partial-patch";

    /// <summary>
    /// 补丁已开始改写游戏目录后被取消/中断时,让这份暂存不再被当成"可直接安装"的预载包:
    /// 预载目录把 predownload.json 的 Completed 改回 false 并作废来源版本(FindStaging 不再命中,
    /// 再次预下载会清空重下);官方补丁临时目录直接删除(它只服务于"从原版本打这个补丁",目录已变就没用了)。
    /// </summary>
    private void InvalidateStagingAfterPartialPatch(string stagingDir, string? patchTempDir)
    {
        if (patchTempDir is not null && string.Equals(stagingDir, patchTempDir, StringComparison.OrdinalIgnoreCase))
        {
            TryDeleteStagingDirectory(patchTempDir);
            return;
        }

        var marker = Path.Combine(stagingDir, MarkerFileName);
        try
        {
            if (!File.Exists(marker))
            {
                return;
            }
            var meta = JsonSerializer.Deserialize(File.ReadAllText(marker), GameMetaJsonContext.Default.PreDownloadMeta);
            if (meta is null)
            {
                File.Delete(marker);
                return;
            }
            meta.Completed = false;
            // 来源版本也改成一个不可能匹配的值:只清 Completed 的话,用户再点一次「预下载」时
            // PreDownloadAsync 会认为这是同版本同来源的续传目录,补齐后又标回 Completed,
            // 下次安装仍会把同一份差分打到半成品目录上。来源版本对不上 → 预下载会清空重下,FindStaging 也不再命中。
            meta.SourceVersion = PartialPatchSourceVersion;
            File.WriteAllText(marker, JsonSerializer.Serialize(meta, GameMetaJsonContext.Default.PreDownloadMeta));
            _logger.LogWarning("补丁应用中途被取消,已清除预载完成标记: {Path}", stagingDir);
        }
        catch (Exception ex)
        {
            // 改不了标记就整目录删:宁可重新预下载,也不能对半成品目录重复应用同一份差分。
            _logger.LogWarning(ex, "清除预载完成标记失败,改为删除暂存目录: {Path}", stagingDir);
            TryDeleteStagingDirectory(stagingDir);
        }
    }

    /// <summary>
    /// 清掉 install_tmp 下除 <paramref name="keepDir"/> 以外的子目录:同一时刻只会有一个补丁在安装,
    /// 其余都是别的补丁(或旧版每次新建的 GUID 目录)留下的残留,不会再被复用。
    /// </summary>
    private void CleanStaleInstallTemp(string keepDir)
    {
        var installTemp = _paths.InstallTempDir;
        if (string.IsNullOrEmpty(installTemp) || !Directory.Exists(installTemp))
        {
            return;
        }
        try
        {
            var keepFull = Path.GetFullPath(keepDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var dir in Directory.EnumerateDirectories(installTemp).ToList())
            {
                if (string.Equals(Path.GetFullPath(dir), keepFull, ArchivePathGuard.PathComparison))
                {
                    continue;
                }
                _logger.LogInformation("清理过期的补丁临时目录: {Path}", dir);
                TryDeleteStagingDirectory(dir);
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "枚举补丁临时目录失败: {Path}", installTemp);
        }
    }

    /// <summary>
    /// 递归删除暂存/临时目录,但只允许删 DiffData、DiffData/install_tmp 或旧版 predownload 根目录的
    /// <b>直接</b>子目录。路径来自服务端版本号,这是 H3(版本号 ".." 让删除落到游戏根目录)的最后一道防线。
    /// </summary>
    private void TryDeleteStagingDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        if (!GamePathResolver.IsDirectChildOf(_paths.DiffDataDir, path)
            && !GamePathResolver.IsDirectChildOf(_paths.InstallTempDir, path)
            && !GamePathResolver.IsDirectChildOf(LegacyPredownloadRoot, path))
        {
            _logger.LogError("拒绝递归删除不在暂存区内的目录: {Path}", path);
            return;
        }
        TryDeleteDirectory(path);
    }

    private async Task<(bool Success, string? Message)> EnsureManifestCompleteAsync(
        GameManifest manifest,
        string root,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        IProgress<DiffProgress>? diffProgress = null;
        if (progress is not null)
        {
            diffProgress = new Progress<DiffProgress>(p => progress.Report(new DownloadProgress
            {
                FileIndex = p.Checked,
                FileTotal = Math.Max(p.Total, 1),
                BytesDownloaded = 0,
                BytesTotal = 0,
                SpeedBps = 0,
                CurrentFile = CoreStrings.F("Launcher.Verifying", $"正在校验本地文件 {p.Checked}/{p.Total}…", p.Checked, p.Total),
            }));
        }

        var diff = await Task.Run(
            () => _installer.ComputeDiff(
                manifest,
                root,
                progress: diffProgress,
                ct: ct,
                fastVerify: FastVerifyEnabled),
            ct).ConfigureAwait(false);
        if (!diff.HasChanges)
        {
            // 清单校验通过:上次中断留下的替换前备份也不再需要(没有任何代码从备份恢复)。
            DeleteBackupDirectory(root);
            return (true, CoreStrings.T("Core.Updater.FilesComplete", "游戏文件完整,无需额外下载"));
        }

        var downloadBytes = diff.ToDownload.Sum(file => file.Size);
        // 流式安装:直接下载到游戏根目录,边下载边更新(替换前把旧文件同卷移动到 .McKuro_backup)。
        // 备份是改名而不是复制,不额外占空间;磁盘余量只需满足本次下载体积(.part 落位前与旧文件并存)。
        var requiredOnDisk = downloadBytes;
        if (!HasFreeSpace(root, requiredOnDisk))
        {
            return (false, CoreStrings.F("Core.Updater.GameDiskFull", $"游戏盘空间不足: {FormatBytes(requiredOnDisk)}", FormatBytes(requiredOnDisk)));
        }

        // 取消/失败时<b>保留</b> .part:FileDownloader 会按长度/分片哈希/MD5 续传,
        // 18.6 GB 的 pak 下到 15 GB 时取消,下次只需补剩下的部分(此前 finally 里统一删 .part,续传形同虚设)。
        // ComputeDiff 已判定这些文件缺失或过期,下载侧不必再对旧文件整份算一次 MD5(skipExistingCheck)。
        var (_, failures) = await _downloader.DownloadManyAsync(
            diff.ToDownload,
            baseUrl: "",
            root,
            progress,
            ct,
            streamingGameRoot: root,
            skipExistingCheck: true).ConfigureAwait(false);
        if (failures.Count > 0)
        {
            return (false, CoreStrings.F("Core.Updater.DownloadFailedFirst", $"下载失败: {failures[0]}", failures[0]));
        }

        // 末次复检降级为抽样核对:本次下载的每个文件在 FileDownloader 落位前已做 MD5 校验,
        // InstallFromStaging 安装前又校验一遍,全盘重读数万文件属冗余(分钟级)。
        // 抽样优先覆盖关键文件,并随机补充至最多 40 个。
        var (verified, sampleMessage) = await Task.Run(
            () => QuickVerifyAfterInstall(manifest, root, ct), ct).ConfigureAwait(false);
        if (verified)
        {
            // 最终校验通过:替换前移走的旧文件不会再被用到(全仓库没有从备份恢复的逻辑)。
            DeleteBackupDirectory(root);
        }
        return verified
            ? (true, CoreStrings.F("Core.Updater.FilesPatched", $"已补齐 {diff.ToDownload.Count} 个文件", diff.ToDownload.Count))
            : (false, sampleMessage!);
    }

    /// <summary>删除替换前备份目录 <c>.McKuro_backup</c>(安装/修复最终校验通过后调用;失败只记日志)。</summary>
    private void DeleteBackupDirectory(string root)
    {
        try
        {
            var backup = GameFilePath.CombineUnderRoot(root, UpdateInstaller.BackupDirName);
            if (Directory.Exists(backup))
            {
                Directory.Delete(backup, recursive: true);
            }
        }
        catch (Exception ex)
        {
            // 占用/权限导致删不掉:留给「检查残留」清理,不影响安装结果。
            _logger.LogWarning(ex, "删除替换前备份目录失败");
        }
    }

    /// <summary>
    /// 安装后的抽样核对:关键文件全部复检 + 随机补充至最多 40 个,替代全量 MD5 复检。
    /// 任一抽样失败即返回失败(保守,触发下次修复兜底)。
    /// </summary>
    private static (bool Success, string? Message) QuickVerifyAfterInstall(
        GameManifest manifest,
        string root,
        CancellationToken ct)
    {
        var files = manifest.Files;
        if (files.Count == 0)
        {
            return (true, null);
        }

        var keySet = new HashSet<string>(manifest.KeyFiles, StringComparer.OrdinalIgnoreCase);
        var sample = new List<GameFileEntry>();
        foreach (var f in files)
        {
            if (keySet.Contains(f.Path))
            {
                sample.Add(f);
            }
        }

        var target = Math.Min(40, files.Count);
        var needed = target - sample.Count;
        if (needed > 0)
        {
            var pool = files.Where(f => !keySet.Contains(f.Path)).ToList();
            while (needed > 0 && pool.Count > 0)
            {
                var idx = Random.Shared.Next(pool.Count);
                sample.Add(pool[idx]);
                pool.RemoveAt(idx);
                needed--;
            }
        }

        foreach (var entry in sample)
        {
            ct.ThrowIfCancellationRequested();
            var localPath = GameFilePath.CombineUnderRoot(root, entry.Path);
            if (!File.Exists(localPath)
                || (!string.IsNullOrEmpty(entry.Md5) && !FileDownloader.VerifyLocalFile(localPath, entry)))
            {
                return (false, CoreStrings.F("Core.Updater.VerifySampleFailed", $"安装后抽样校验未通过: {entry.Path}", entry.Path));
            }
        }
        return (true, null);
    }

    private static void DeletePatchFiles(string gameRoot, IEnumerable<string> relativePaths, GameManifest targetManifest)
    {
        var targetPaths = targetManifest.Files
            .Select(file => file.Path.Replace('/', Path.DirectorySeparatorChar))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in relativePaths)
        {
            try
            {
                var normalizedRelative = relative.Replace('/', Path.DirectorySeparatorChar);
                if (targetPaths.Contains(normalizedRelative))
                {
                    continue;
                }
                var path = GameFilePath.CombineUnderRoot(gameRoot, relative);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 单个旧资源删除失败不阻断已完成的安装。
            }
        }
    }

    private static void TryDeleteDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // 临时目录被占用时保留,下次启动可清理。
        }
    }

    // ---------- 安装后的残留/重复文件自检 ----------

    /// <inheritdoc />
    public Task<ResidueScanResult> ScanResidueAsync(
        CancellationToken ct = default,
        IProgress<ResidueScanProgress>? progress = null) => ScanResidueCoreAsync(false, ct, progress);

    /// <inheritdoc />
    public Task<ResidueScanResult> ScanResidueForCleanupAsync(
        CancellationToken ct = default,
        IProgress<ResidueScanProgress>? progress = null) => ScanResidueCoreAsync(true, ct, progress);

    private async Task<ResidueScanResult> ScanResidueCoreAsync(
        bool cleanupOnly, CancellationToken ct, IProgress<ResidueScanProgress>? progress)
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return ResidueScanResult.None;
        }

        try
        {
            // 清单总量只用来做"明显过大"的对比;拿不到就算 0(此时只按残留体积判断)。
            long manifestBytes = 0;
            IReadOnlySet<string>? claimed = null;
            string? currentPatchTemp = null;
            try
            {
                var serverType = GameServerResolver.Resolve(_settings, _paths);
                var load = await _loader.LoadKuroAsync(
                    _indexUrlProvider(serverType), preDownload: false, ct).ConfigureAwait(false);
                if (load.Success && load.Manifest is not null)
                {
                    manifestBytes = load.Manifest.Files.Sum(f => f.Size);
                    claimed = load.Manifest.Files
                        .Select(f => f.Path.Replace('\\', '/'))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    // 当前本地版本对应的官方补丁临时目录(下载中断后待续传):与预载包一样要保住。
                    var installedVersion = ReadInstalledVersion(root);
                    var patchConfig = FindPatchConfig(load.DefaultData, installedVersion);
                    if (patchConfig is not null)
                    {
                        currentPatchTemp = _paths.PatchInstallTempDir(GamePathResolver.ComputePatchKey(
                            patchConfig.IndexFile, patchConfig.IndexFileMd5, installedVersion));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "残留自检:清单不可用,跳过体积比对");
            }

            var inUse = BuildInUsePaths(claimed, currentPatchTemp);

            var (report, actual) = await Task.Run(
                () =>
                {
                    var scan = ResidueScanner.Scan(root, inUse, claimed, ct, progress);
                    ct.ThrowIfCancellationRequested();
                    var actualBytes = cleanupOnly && !scan.HasResidue
                        ? 0L
                        : ResidueScanner.MeasureDirectoryBytes(root, ct, progress);
                    return (scan, actualBytes);
                },
                ct).ConfigureAwait(false);

            return new ResidueScanResult
            {
                Report = report,
                ActualBytes = actual,
                ManifestBytes = manifestBytes,
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 自检失败不能影响安装结果:记录后按"没有残留"处理。
            _logger.LogWarning(ex, "残留自检失败");
            return ResidueScanResult.None;
        }
    }

    /// <inheritdoc />
    public (long FreedBytes, int Failures) DeleteResidue(ResidueScanResult result)
    {
        if (result is null || !result.Report.HasResidue)
        {
            return (0, 0);
        }
        var (freed, failures) = ResidueScanner.Delete(result.Report);
        if (failures > 0)
        {
            _logger.LogWarning("清理残留:回收 {Freed} 字节,{Failures} 项删除失败", freed, failures);
        }
        else
        {
            _logger.LogInformation("清理残留:回收 {Freed} 字节", freed);
        }
        return (freed, failures);
    }

    /// <summary>
    /// 仍在使用的目录:当前完整的预下载暂存目录(续传要用,删了重下几十 GB),
    /// 以及<b>当前本地版本对应补丁</b>的固定临时目录 <paramref name="currentPatchTemp"/>(下载中断后待续传)。
    /// 备份目录与其它补丁的临时目录不在此列 —— 它们随时可以重建或本来就要删。
    /// </summary>
    private HashSet<string> BuildInUsePaths(IReadOnlySet<string>? claimed, string? currentPatchTemp = null)
    {
        var inUse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(currentPatchTemp) && Directory.Exists(currentPatchTemp))
        {
            inUse.Add(currentPatchTemp);
        }
        try
        {
            var diffData = _paths.DiffDataDir;
            if (diffData is null || !Directory.Exists(diffData))
            {
                return inUse;
            }
            // DiffData 下除 install_tmp 以外的子目录都是「某版本的预下载暂存」:
            // 只要带完整标记(predownload.json)就说明是待消费的预载包,必须保住。
            foreach (var dir in Directory.EnumerateDirectories(diffData))
            {
                if (string.Equals(
                        Path.GetFileName(dir),
                        GamePathResolver.InstallTempDirName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (File.Exists(Path.Combine(dir, MarkerFileName)))
                {
                    inUse.Add(dir);
                }
            }
        }
        catch (Exception)
        {
            // 枚举失败就不加保护:残留扫描本身也会跳过读不到的目录
        }
        return inUse;
    }

    // ================== [过渡代码 · 下个版本整段删除] ==================
    // 旧版把预载包放在数据目录 %AppData%\McKuro\predownload\<版本>,吃掉系统盘空间且安装时
    // 必须跨卷复制;现改为游戏目录下的 DiffData\<版本>(与游戏同盘,安装即同卷改名)。
    // 这里负责把旧位置已有的预载包搬到新位置,让已经预下载好的用户不必重新下载几十 GB。
    //
    // 移除清单(删净后行为依旧正确 —— 新位置找不到就等于没预载过):
    //   1. 本区块的字段与方法(含 CleanLegacyInstallTemp);
    //   2. FindStaging 中的 LegacyStagingDir 回退分支;
    //   3. CheckUpdateAsync / PreDownloadAsync / InstallAsync 里的 MigrateLegacyPredownloadAsync 调用。
    // ==========================================================================

    private readonly object _legacyPredownloadSync = new();
    private Task? _legacyPredownloadTask;

    /// <summary>[过渡代码] 旧版预下载根目录(数据目录下的 predownload)。</summary>
    private string LegacyPredownloadRoot => Path.Combine(_appDataDir, "predownload");

    /// <summary>[过渡代码] 旧位置中指定版本的暂存目录。</summary>
    private string LegacyStagingDir(string version) => Path.Combine(LegacyPredownloadRoot, version);

    /// <summary>[过渡代码] 旧版预下载根目录下按规格区分的暂存目录(精简带 _min 后缀)。</summary>
    private string LegacyStagingDir(string version, PredownloadSpec spec) =>
        spec == PredownloadSpec.Minimal
            ? Path.Combine(LegacyPredownloadRoot, version + GamePathResolver.MinimalStagingSuffix)
            : Path.Combine(LegacyPredownloadRoot, version);

    /// <summary>
    /// [过渡代码] 把旧版数据目录里的预载包搬到游戏目录 DiffData 下;并发调用共享同一次执行。
    /// 逐文件移动、标记文件最后搬,因此中途被打断时旧目录仍是一个完整可用的预载包,下次可续跑。
    /// 迁移失败不影响功能:<see cref="FindStaging"/> 会继续在旧位置找到预载包。
    /// </summary>
    /// <remarks>
    /// 共享任务刻意不绑定任何调用方的 CancellationToken(否则先调用方的取消会毒化后续调用方),
    /// 调用方若要支持自己的取消,请对返回的 Task 使用 <c>WaitAsync(ct)</c>。
    /// </remarks>
    internal Task MigrateLegacyPredownloadAsync(
        string gameRoot,
        IProgress<DownloadProgress>? progress = null)
    {
        if (string.IsNullOrEmpty(gameRoot) || string.IsNullOrEmpty(_paths.DiffDataDir) || !HasLegacyWork())
        {
            return Task.CompletedTask;
        }

        lock (_legacyPredownloadSync)
        {
            _legacyPredownloadTask ??= RunLegacyPredownloadMigrationAsync(progress);
            return _legacyPredownloadTask;
        }
    }

    /// <summary>[过渡代码] 数据目录里是否还有需要处理的旧版遗留(预载包或补丁临时目录)。</summary>
    private bool HasLegacyWork() =>
        Directory.Exists(LegacyPredownloadRoot) || Directory.Exists(Path.Combine(_appDataDir, "install_tmp"));

    /// <summary>
    /// [过渡代码] 后台触发一次旧预载目录迁移(不阻塞检查更新/界面)。
    /// 与 <see cref="MigrateLegacyPredownloadAsync"/> 共享同一个任务,重复调用无副作用。
    /// </summary>
    private void StartLegacyPredownloadMigrationInBackground()
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root) || !HasLegacyWork())
        {
            return;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await MigrateLegacyPredownloadAsync(root).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "后台迁移旧预载目录失败(不影响功能)");
            }
        });
    }

    private async Task RunLegacyPredownloadMigrationAsync(IProgress<DownloadProgress>? progress)
    {
        var legacyRoot = LegacyPredownloadRoot;
        var destRoot = _paths.DiffDataDir!;
        var succeeded = false;
        try
        {
            List<string> versionDirs;
            try
            {
                versionDirs = Directory.Exists(legacyRoot)
                    ? Directory.EnumerateDirectories(legacyRoot)
                        .Where(dir => File.Exists(Path.Combine(dir, MarkerFileName)))
                        .ToList()
                    : [];
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "枚举旧预载目录失败: {Path}", legacyRoot);
                CleanLegacyInstallTemp();
                succeeded = true;
                return;
            }
            if (versionDirs.Count == 0)
            {
                // 没有待迁移的旧预载包,清掉空壳根目录后收工
                TryDeleteDirectory(legacyRoot);
                succeeded = true;
                CleanLegacyInstallTemp();
                return;
            }

            _logger.LogInformation(
                "开始迁移旧预载目录到游戏目录: {From} → {To}({Count} 个版本)",
                legacyRoot,
                destRoot,
                versionDirs.Count);
            var migratingText = CoreStrings.T("Core.Updater.MigratingPredownload", "正在把已预下载的数据迁移到游戏目录…");
            progress?.Report(new DownloadProgress
            {
                CurrentFile = migratingText,
                FileIndex = 0,
                FileTotal = 0,
                BytesDownloaded = 0,
                BytesTotal = 0,
                SpeedBps = 0,
                StageText = migratingText,
            });

            var allMoved = true;
            foreach (var legacyVersionDir in versionDirs)
            {
                try
                {
                    if (!await MigrateLegacyVersionAsync(legacyVersionDir, destRoot).ConfigureAwait(false))
                    {
                        allMoved = false;
                    }
                }
                catch (Exception ex)
                {
                    allMoved = false;
                    _logger.LogWarning(ex, "迁移旧预载版本失败,保留原目录: {Path}", legacyVersionDir);
                }
            }

            succeeded = allMoved;
            if (allMoved)
            {
                TryDeleteDirectory(legacyRoot);
                _logger.LogInformation("旧预载目录迁移完成: {Path}", legacyRoot);
            }
            CleanLegacyInstallTemp();
        }
        finally
        {
            // 中途失败时清掉缓存的任务,让下次调用(下次启动或下次预下载)重试;
            // 否则一次失败会把迁移永久锁死。成功时保留已完成任务,重复调用即空操作。
            if (!succeeded)
            {
                lock (_legacyPredownloadSync)
                {
                    _legacyPredownloadTask = null;
                }
            }
        }
    }

    /// <summary>
    /// [过渡代码] 清掉旧版留在数据目录的空壳 install_tmp。补丁临时目录已挪到游戏目录下的
    /// DiffData/install_tmp,旧目录里的内容都是上次安装的残留临时文件,不会再被复用。
    /// </summary>
    private void CleanLegacyInstallTemp()
    {
        var legacy = Path.Combine(_appDataDir, "install_tmp");
        if (Directory.Exists(legacy))
        {
            TryDeleteDirectory(legacy);
            _logger.LogInformation("已清理旧版补丁临时目录: {Path}", legacy);
        }
    }

    /// <summary>[过渡代码] 迁移单个版本的预载目录到 DiffData 下的同名目录;返回是否已处理完毕。</summary>
    private async Task<bool> MigrateLegacyVersionAsync(string legacyVersionDir, string destRoot)
    {
        var version = Path.GetFileName(legacyVersionDir);
        // 旧目录名同样只接受纯数字版本号(它会成为 DiffData 下的目录名并可能被递归删除)。
        if (!GamePathResolver.IsSafeVersionSegment(version))
        {
            _logger.LogWarning("旧预载目录名不是合法版本号,跳过迁移: {Path}", legacyVersionDir);
            return false;
        }
        var destDir = Path.Combine(destRoot, version);
        var markerName = MarkerFileName;

        if (Directory.Exists(destDir))
        {
            // 新位置已有同版本目录:标记已就位说明搬完了,清掉旧副本。
            var marker = Path.Combine(destDir, markerName);
            if (File.Exists(marker))
            {
                TryDeleteDirectory(legacyVersionDir);
                return true;
            }
            // 新位置没有标记、旧目录有标记(调用方只挑带标记的旧目录)= 上次迁移被打断的半成品:
            // 标记文件总是最后搬,所以这里继续迁移(已搬过的同尺寸文件走下方续跑分支直接跳过)。
            // 若在此直接返回,同尺寸续传分支永远到不了,旧目录也一直缺文件、补丁报"差分包不存在"。
            _logger.LogInformation("检测到中断的预载迁移,继续迁移: {Path}", destDir);
        }

        List<string> files;
        try
        {
            files = Directory.EnumerateFiles(legacyVersionDir, "*", SearchOption.AllDirectories).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "枚举旧预载文件失败: {Path}", legacyVersionDir);
            return false;
        }
        if (files.Count == 0)
        {
            // 空目录没有迁移价值,直接清掉
            TryDeleteDirectory(legacyVersionDir);
            return true;
        }

        // 标记文件必须最后搬:标记出现在新目录即代表文件已全部就位,
        // 因此中途被打断时旧目录仍是完整可用的预载包而非半成品。
        files = files
            .OrderBy(f => string.Equals(Path.GetFileName(f), markerName, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ToList();

        Directory.CreateDirectory(destDir);
        var moved = 0;
        var failed = 0;
        foreach (var file in files)
        {
            var relative = Path.GetRelativePath(legacyVersionDir, file);
            var dest = Path.Combine(destDir, relative);
            var destParent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destParent))
            {
                Directory.CreateDirectory(destParent);
            }

            try
            {
                if (File.Exists(dest) && new FileInfo(dest).Length == new FileInfo(file).Length)
                {
                    // 上次迁移已搬过这个文件(同大小视为已就位),删掉旧副本即可续跑
                    File.Delete(file);
                    continue;
                }
                MoveFileAcrossVolumes(file, dest);
                moved++;
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(ex, "迁移预载文件失败(保留旧副本): {Path}", file);
            }
        }

        if (failed > 0)
        {
            _logger.LogWarning("旧预载版本迁移未完整完成: {Version}(成功 {Moved}/{Total},失败 {Failed})",
                version, moved, files.Count, failed);
            return false;
        }

        _logger.LogInformation("已迁移旧预载版本到游戏目录: {Version}({Moved}/{Total} 个文件)", version, moved, files.Count);
        TryDeleteDirectory(legacyVersionDir);
        return true;
    }

    /// <summary>[过渡代码] 跨卷移动文件:同卷走改名,跨卷退化为复制 + 删源。</summary>
    private static void MoveFileAcrossVolumes(string source, string dest)
    {
        try
        {
            File.Move(source, dest, overwrite: true);
        }
        catch (IOException)
        {
            // 跨卷时改名会失败(目标在不同卷),显式退化为复制 + 删源
            File.Copy(source, dest, overwrite: true);
            File.Delete(source);
        }
    }

    /// <summary>
    /// 修复游戏:对比清单重新下载并安装缺失/损坏的文件。
    /// 对齐 Haiyu 的 RepirGame:跳过用户配置的校验文件,并按设置决定是否删除被跳过的文件。
    /// </summary>
    public async Task<(bool Success, string? Message)> RepairGameAsync(
        GameServerType serverType,
        IReadOnlySet<string>? skipPaths = null,
        bool deleteSkipped = false,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return (false, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }

        // 优先新版协议端点:正式版本发布在那里,旧端点会滞后(见 LoadCurrentManifestAsync)。
        var load = await LoadCurrentManifestAsync(serverType, ct).ConfigureAwait(false);
        if (!load.Success || load.Manifest is null)
        {
            return (false, load.Message ?? CoreStrings.T("Core.Updater.ManifestFailed", "获取更新清单失败"));
        }

        var manifest = load.Manifest;
        IProgress<DiffProgress>? diffProgress = progress is null
            ? null
            : new Progress<DiffProgress>(p => progress.Report(new DownloadProgress
            {
                FileIndex = p.Checked,
                FileTotal = Math.Max(p.Total, 1),
                BytesDownloaded = 0,
                BytesTotal = 0,
                SpeedBps = 0,
                CurrentFile = CoreStrings.F("Launcher.Verifying", $"正在检查本地文件 {p.Checked}/{p.Total}…", p.Checked, p.Total),
            }));
        var diff = await Task.Run(
            () => _installer.ComputeDiff(
                manifest,
                root,
                skipPaths,
                diffProgress,
                ct,
                // 修复必须全量校验:用户点「修复」的前提是"文件可能坏了",而快速校验会漏过
                // 未采样分片的损坏,修完仍可能进不去游戏。对齐 Haiyu 在重校验步骤上传
                // forceFullVerify: true 的处置。
                fastVerify: false),
            ct).ConfigureAwait(false);
        if (!diff.HasChanges)
        {
            return (true, CoreStrings.T("Core.Updater.FilesCompleteRepair", "游戏文件完整,无需修复"));
        }

        // 流式修复:直接下载到游戏根目录,边下载边修复(替换前把旧文件同卷移动到 .McKuro_backup)。
        // 备份是改名不是复制,磁盘余量只需满足本次下载体积。
        var repairDownloadBytes = diff.ToDownload.Sum(file => file.Size);
        var requiredOnDisk = repairDownloadBytes;
        if (!HasFreeSpace(root, requiredOnDisk))
        {
            return (false, CoreStrings.F("Core.Updater.GameDiskFull", $"游戏盘空间不足: {FormatBytes(requiredOnDisk)}", FormatBytes(requiredOnDisk)));
        }

        // 取消/失败时保留 .part 以便下次续传(分片哈希/MD5 保证续传内容正确)。
        // ComputeDiff 刚做过全量校验,下载侧跳过对旧文件的重复 MD5(skipExistingCheck)。
        var (_, failures) = await _downloader.DownloadManyAsync(
            diff.ToDownload,
            baseUrl: "",
            root,
            progress,
            ct,
            streamingGameRoot: root,
            skipExistingCheck: true).ConfigureAwait(false);
        if (failures.Count > 0)
        {
            return (false, CoreStrings.F("Core.Updater.DownloadFailedFirst", $"下载失败: {failures[0]}", failures[0]));
        }

        // 与 Haiyu 一致:仅在用户选择删除跳过文件时清理,不擅自删除游戏目录中的额外文件。
        if (deleteSkipped && skipPaths is not null)
        {
            int deleted = DeleteSkippedFiles(root, skipPaths);
            _logger.LogInformation("修复时删除被跳过文件 {Count} 个", deleted);
        }

        // 每个落位文件都已在 FileDownloader 内按 MD5/分片哈希校验:替换前移走的旧文件不再需要。
        DeleteBackupDirectory(root);
        WriteInstalledVersion(root, manifest.Version);
        return (true, CoreStrings.F("Core.Updater.RepairDone", $"修复完成:重新下载 {diff.ToDownload.Count} 个文件,版本 {manifest.Version}", diff.ToDownload.Count, manifest.Version));
    }

    private static int DeleteSkippedFiles(string gameRoot, IReadOnlySet<string> skipPaths)
    {
        int deleted = 0;
        foreach (var relative in skipPaths)
        {
            try
            {
                var full = GameFilePath.CombineUnderRoot(gameRoot, relative);
                if (File.Exists(full))
                {
                    File.Delete(full);
                    deleted++;
                }
            }
            catch (Exception)
            {
                // 忽略单个文件删除失败
            }
        }
        return deleted;
    }

    /// <summary>
    /// 按当前设置组装游戏启动命令行(供启动与测试共用)。
    /// <para>
    /// 资源等级优先级:用户设置 → 按游戏目录里已安装的资源包自动探测(官方启动器在
    /// <c>launcherDownloadConfig\</c> 下留标记)→ 官方默认 hd。
    /// <c>-krqlv</c> 始终存在(缺失会导致游戏启动即崩溃)。
    /// </para>
    /// </summary>
    public string BuildLaunchCommandLine()
    {
        var s = _settings?.Current;
        return LaunchArguments.Build(s?.UseDx11 == true, ResolveResourceLevel(s), s?.StartGameArguments);
    }

    /// <summary>解析生效的资源等级:显式设置优先,其次按已装资源包探测,最后回退官方默认。</summary>
    private string ResolveResourceLevel(AppSettings? settings)
    {
        if (!string.IsNullOrWhiteSpace(settings?.ResourceLevel))
        {
            return settings!.ResourceLevel!;
        }

        return LaunchArguments.DetectInstalledResourceLevel(_paths.GameRootDir)
            ?? LaunchArguments.DefaultResourceLevel;
    }

    /// <summary>
    /// 启动游戏(对齐官方启动器:可选 exe + `Client -dx11 -slno -krqlv={资源等级} {自定义参数}` 命令行)。
    /// </summary>
    public bool LaunchGame(out string? error)
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            error = "未找到游戏安装目录";
            return false;
        }

        var s = _settings?.Current;

        // 对齐官方启动器:Client -dx11 -slno -krqlv=hd {自定义参数}
        // -krqlv 是鸣潮 3.x 起必需的引导参数,缺失会导致游戏启动即崩溃退出。
        var args = BuildLaunchCommandLine();

        // 自定义启动程序(mod 加载器)优先:它的存在意义就是"由我来启动游戏",
        // 因此绕过下面的 exe 解析,直接把游戏参数交给它。
        if (s?.CustomLauncherEnabled == true)
        {
            return LaunchCustomLauncher(s, args, out error);
        }

        // 解析启动 exe:用户指定 → Wuthering Waves.exe → Client-Win64-Shipping.exe
        var exeName = s?.StartGameExeName;
        var exe = ResolveLaunchExe(root, string.IsNullOrWhiteSpace(exeName) ? null : exeName);
        if (exe is null || !File.Exists(exe))
        {
            error = "未找到游戏主程序";
            return false;
        }

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = root,
                UseShellExecute = true,
            };
            System.Diagnostics.Process.Start(psi);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "启动游戏可执行文件失败: {Exe}", exe);
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 用自定义启动程序(如 mod 加载器)启动。
    /// <para>
    /// <b>关键语义:目标不存在时必须报错,绝不回退去启动游戏本体。</b>
    /// 否则用户会以为 mod 生效了,实际打开的是原版游戏 —— 而且没有任何提示,
    /// 排查成本极高。(上游 Haiyu 1.4.6 有专门的测试守这条。)
    /// </para>
    /// </summary>
    private bool LaunchCustomLauncher(AppSettings s, string gameArguments, out string? error)
    {
        var options = CustomLauncherOptions.FromSettings(s);
        var invalid = options.Validate();
        if (invalid is not null)
        {
            error = invalid + "(已开启「使用自定义启动程序」,请修正或关闭该开关)";
            return false;
        }

        try
        {
            System.Diagnostics.Process.Start(options.CreateStartInfo(gameArguments));
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "启动自定义启动程序失败: {Path}", options.Path);
            error = ex.Message;
            return false;
        }
    }

    /// <summary>按优先级解析启动 exe 路径(用户指定 → 根 exe → 客户端 exe)。</summary>
    private string? ResolveLaunchExe(string root, string? userSpecified)
    {
        if (!string.IsNullOrWhiteSpace(userSpecified))
        {
            var p = Path.Combine(root, userSpecified.Trim());
            if (File.Exists(p))
            {
                return p;
            }
        }
        var rootExe = Path.Combine(root, _paths.GameExeName);
        if (File.Exists(rootExe))
        {
            return rootExe;
        }
        var clientExe = Path.Combine(root, GamePathResolver.ExeClientRelative);
        return File.Exists(clientExe) ? clientExe : null;
    }

    /// <inheritdoc/>
    public string? ResolveLaunchExePath()
    {
        // 启用自定义启动程序时,"实际被拉起的进程"就是它 —— 进程监控必须盯这个,
        // 否则会一直等游戏本体进程,「游戏中」状态永远不出现。
        var s = _settings?.Current;
        if (s?.CustomLauncherEnabled == true)
        {
            var custom = CustomLauncherOptions.FromSettings(s);
            return custom.Validate() is null ? custom.Path : null;
        }

        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return null;
        }
        var exeName = s?.StartGameExeName;
        return ResolveLaunchExe(root, string.IsNullOrWhiteSpace(exeName) ? null : exeName);
    }

    /// <summary>
    /// 本地 DLSS/XeSS 组件版本(对齐 Haiyu GetLocalDLSSAsync / GetLocalXeSSGenerateAsync)。
    /// <para>
    /// <b>不再对整个游戏目录做递归搜索</b>:Haiyu 原实现对三个 DLL 各做一次
    /// <c>Directory.GetFiles(root, name, AllDirectories)</c>,在 80~100 GB 的游戏目录上冷缓存可达数秒,
    /// 而启动页每次 RefreshState 都会调(H10)。现在的做法:
    /// </para>
    /// <list type="number">
    /// <item>先探测 UE 插件的已知相对位置(<see cref="GraphicsComponentKnownDirs"/>,实测鸣潮
    ///       <c>Engine/Plugins/Runtime/Nvidia/StreamlineCore/Binaries/ThirdParty/Win64/nvngx_dlssg.dll</c>);</item>
    /// <item>没命中的再从游戏根目录做<b>一次</b>剪枝广度优先遍历(三个文件名一起找,
    ///       跳过 Content/Saved/DiffData 等装着绝大多数文件的大目录,访问目录数有上限);</item>
    /// <item>结果按「游戏目录 + 已装版本 + 命中文件的修改时间」缓存,版本/目录/DLL 变化后自动失效;
    ///       安装/修复写入已装版本时也会主动清掉缓存(见 <see cref="WriteInstalledVersion"/>)。</item>
    /// </list>
    /// <para>仍是同步方法(兼容旧调用方);UI 线程请改用 <see cref="GetLocalGraphicsComponentVersionsAsync"/>。</para>
    /// </summary>
    public IReadOnlyList<LocalFileVersion> GetLocalGraphicsComponentVersions()
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return [];
        }

        string? installedVersion;
        try
        {
            installedVersion = ReadInstalledVersion(root);
        }
        catch (Exception ex)
        {
            // 版本库读不到不影响组件探测,只是缓存键少了版本这一维
            _logger.LogDebug(ex, "读取已装版本失败(图形组件缓存键)");
            installedVersion = null;
        }
        var cacheKey = NormalizeRoot(root) + "|" + (installedVersion ?? "");
        lock (_graphicsCacheLock)
        {
            if (_graphicsCache is { } cached
                && string.Equals(cached.Key, cacheKey, StringComparison.Ordinal)
                && cached.Stamps.All(s => s.Path is null
                    || (File.Exists(s.Path) && File.GetLastWriteTimeUtc(s.Path) == s.WriteTimeUtc)))
            {
                return cached.Versions;
            }
        }

        var located = LocateGraphicsComponents(root);
        var result = new List<LocalFileVersion>();
        var stamps = new List<(string? Path, DateTime WriteTimeUtc)>();
        foreach (var (fileName, displayName) in GraphicsComponents)
        {
            located.TryGetValue(fileName, out var file);
            try
            {
                if (file is null)
                {
                    result.Add(new LocalFileVersion { DisplayName = displayName, Version = "未找到文件" });
                    stamps.Add((null, default));
                    continue;
                }
                var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
                result.Add(new LocalFileVersion
                {
                    DisplayName = displayName,
                    Version = $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}",
                });
                stamps.Add((file, File.GetLastWriteTimeUtc(file)));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "读取图形组件版本失败: {Name}", displayName);
                result.Add(new LocalFileVersion { DisplayName = displayName, Version = "读取失败" });
                stamps.Add((null, default));
            }
        }

        lock (_graphicsCacheLock)
        {
            _graphicsCache = (cacheKey, (IReadOnlyList<LocalFileVersion>)result, stamps);
        }
        return result;
    }

    /// <summary>
    /// <see cref="GetLocalGraphicsComponentVersions"/> 的后台线程版本(UI 线程调用请用这个):
    /// 首次/缓存失效时仍要读盘探测,不应阻塞界面。
    /// </summary>
    public Task<IReadOnlyList<LocalFileVersion>> GetLocalGraphicsComponentVersionsAsync(CancellationToken ct = default) =>
        Task.Run(() => GetLocalGraphicsComponentVersions(), ct);

    private readonly object _graphicsCacheLock = new();

    /// <summary>上次探测结果:键 = 规范化游戏目录 + 已装版本;Stamps 记录命中文件的修改时间(未命中为 null)。</summary>
    private (string Key, IReadOnlyList<LocalFileVersion> Versions, List<(string? Path, DateTime WriteTimeUtc)> Stamps)? _graphicsCache;

    private static readonly (string FileName, string DisplayName)[] GraphicsComponents =
    [
        ("nvngx_dlss.dll", "DLSS"),
        ("nvngx_dlssg.dll", "DLSS 帧生成"),
        ("libxess.dll", "XeSS"),
    ];

    /// <summary>
    /// UE 插件放置这些 DLL 的常见相对目录(按命中概率排序)。只是"快速路径":
    /// 布局变化时由 <see cref="LocateGraphicsComponents"/> 的剪枝遍历兜底。
    /// </summary>
    private static readonly string[] GraphicsComponentKnownDirs =
    [
        "Engine/Plugins/Runtime/Nvidia/StreamlineCore/Binaries/ThirdParty/Win64",
        "Engine/Plugins/Runtime/Nvidia/DLSS/Binaries/ThirdParty/Win64",
        "Engine/Plugins/Runtime/Nvidia/StreamlineDLSSG/Binaries/ThirdParty/Win64",
        "Engine/Plugins/Runtime/Nvidia/Streamline/Binaries/ThirdParty/Win64",
        "Engine/Binaries/ThirdParty/Nvidia/NGX/Win64",
        "Engine/Plugins/Runtime/Intel/XeSS/Binaries/ThirdParty/Win64",
        "Engine/Plugins/Runtime/Intel/XeSS/Binaries/Win64",
        "Engine/Plugins/XeSS/Binaries/ThirdParty/Win64",
        "Engine/Binaries/ThirdParty/Intel/XeSS/Win64",
        "Client/Binaries/Win64",
        "Engine/Binaries/Win64",
    ];

    /// <summary>
    /// 兜底遍历跳过的目录名:资源/存档/日志/启动器工作区,游戏目录里绝大多数文件都在这些目录下,
    /// 且不会放图形组件 DLL。其余目录(Engine、Client/Binaries、Client/Plugins…)都会被遍历。
    /// </summary>
    private static readonly HashSet<string> GraphicsComponentSkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Content", "Saved", "Paks", "Intermediate", "Logs", "Shaders", "Config",
        GamePathResolver.DiffDataDirName, GamePathResolver.PatchTempDirName, UpdateInstaller.BackupDirName,
        OfficialLauncherRecordService.PackVersionDirName,
    };

    /// <summary>
    /// 兜底遍历最多访问的目录数。剪掉资源目录后,引擎/插件/可执行目录通常只有几百到几千个;
    /// 上限只防异常布局(如用户把别的东西塞进游戏目录)把遍历拖成全盘扫描。
    /// </summary>
    private const int GraphicsComponentMaxDirs = 20000;

    /// <summary>定位三个图形组件 DLL:先探已知目录,再一次剪枝遍历找剩下的。返回 文件名 → 完整路径。</summary>
    private static Dictionary<string, string> LocateGraphicsComponents(string root)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var names = GraphicsComponents.Select(c => c.FileName).ToArray();

        foreach (var relative in GraphicsComponentKnownDirs)
        {
            var dir = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            foreach (var name in names)
            {
                if (found.ContainsKey(name))
                {
                    continue;
                }
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate))
                {
                    found[name] = candidate;
                }
            }
            if (found.Count == names.Length)
            {
                return found;
            }
        }

        // 兜底:从游戏根目录广度优先、剪枝、限量;三个文件名在同一趟里一起找。
        var queue = new Queue<string>();
        queue.Enqueue(root);
        var visited = 0;
        while (queue.Count > 0 && visited < GraphicsComponentMaxDirs && found.Count < names.Length)
        {
            var dir = queue.Dequeue();
            visited++;
            foreach (var name in names)
            {
                if (!found.ContainsKey(name))
                {
                    var candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate))
                    {
                        found[name] = candidate;
                    }
                }
            }
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    if (!GraphicsComponentSkipDirs.Contains(Path.GetFileName(sub)))
                    {
                        queue.Enqueue(sub);
                    }
                }
            }
            catch (Exception)
            {
                // 无权限/被占用的目录直接跳过
            }
        }
        return found;
    }

    private static bool HasFreeSpace(string path, long requiredBytes)
    {
        if (requiredBytes <= 0)
        {
            return true;
        }
        try
        {
            var fullPath = Path.GetFullPath(path);
            var root = Path.GetPathRoot(fullPath);
            return !string.IsNullOrEmpty(root) && new DriveInfo(root).AvailableFreeSpace >= requiredBytes;
        }
        catch
        {
            return true;
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }
        var units = new[] { "KB", "MB", "GB", "TB" };
        double value = bytes;
        var index = -1;
        do
        {
            value /= 1024;
            index++;
        } while (value >= 1024 && index < units.Length - 1);
        return $"{value:0.##} {units[index]}";
    }

    /// <summary>
    /// 取「正式更新」的两档体积(供界面在下载前让用户选全量/精简)。
    /// <para>
    /// 与预下载的区别:预下载读 <c>predownload</c> 节点(预载窗口才有),这里读
    /// <c>resourcePacks[].patchConfig</c>(正式版始终有)。所以预载窗口关闭后,
    /// 正式更新仍能给出两档对比。
    /// </para>
    /// </summary>
    /// <returns>差分计划(含 FullBytes/MinimalBytes);无法差分为 null。</returns>
    public async Task<UpdatePatchPlan?> GetUpdateSpecOptionsAsync(
        GameServerType serverType,
        CancellationToken ct = default)
    {
        var root = _paths.GameRootDir;
        var packIndexUrl = _packIndexUrlProvider?.Invoke(serverType);
        if (string.IsNullOrEmpty(root) || string.IsNullOrWhiteSpace(packIndexUrl))
        {
            return null;
        }

        try
        {
            var installedVersion = ReadInstalledVersion(root);
            var bundle = ResourceLevelPlanner.LevelToBundleName(_settings?.Current.ResourceLevel);
            return await _loader.LoadUpdatePatchPlanAsync(packIndexUrl, bundle, installedVersion, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取更新规格选项失败");
            return null;
        }
    }

    /// <summary>
    /// 检测当前安装是否为「精简」状态:是否存在被跳过的可选资源分组。
    /// <para>
    /// 判断依据不是"当初选了什么规格"(那个记录会丢、也会被旧版本覆盖),而是
    /// <b>当前服务端差分清单里那些可选分组的目标文件在磁盘上是否存在</b>:
    /// 缺 → 就是精简状态,能补;都在 → 已经是完整状态,不该再显示「补全」入口。
    /// </para>
    /// </summary>
    /// <returns>补全计划(含体积);已是完整状态 / 无法判断时为 null。</returns>
    public Task<ResourceTopUpPlan?> DetectOptionalResourcesMissingAsync(
        GameServerType serverType,
        CancellationToken ct = default) => DetectOptionalResourcesMissingAsync(new LauncherRefresh(serverType), ct);

    public async Task<ResourceTopUpPlan?> DetectOptionalResourcesMissingAsync(
        LauncherRefresh refresh, CancellationToken ct = default)
    {
        var serverType = refresh.ServerType;
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        var packIndexUrl = _packIndexUrlProvider?.Invoke(serverType);
        if (string.IsNullOrWhiteSpace(packIndexUrl))
        {
            return null;
        }

        var installedVersion = ReadInstalledVersion(root);
        if (string.IsNullOrWhiteSpace(installedVersion))
        {
            return null;
        }

        var bundle = ResourceLevelPlanner.LevelToBundleName(_settings?.Current.ResourceLevel);

        // 判据一:<b>当前正式版完整清单里的可选资源(Option_Pack_*)在磁盘上缺不缺</b>。
        // 用完整清单而不是差分清单,因为:
        //   ① 完整清单给的是"应存在的目标路径",差分清单给的是"要下载的 .krpdiff 包"
        //      (后者本来就不在游戏目录里,拿它判断永远得出"缺失"——这是初版的 bug);
        //   ② 完整清单不依赖"从哪个版本升上来",装好当前版本后依然可判。
        var manifest = await refresh.ManifestAsync(_loader, packIndexUrl, bundle, ct)
            .ConfigureAwait(false);
        if (manifest is not { Success: true, Manifest: not null })
        {
            return null;
        }

        var optionalFiles = manifest.Manifest.Files
            .Where(f => f.Path.Contains("Option_Pack", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (optionalFiles.Count == 0)
        {
            // 服务端这一版本没有可选资源包(或不是分级版本):不该有补全入口。
            return null;
        }

        var missingFiles = optionalFiles.Count(f =>
            !File.Exists(GameFilePath.CombineUnderRoot(root, f.Path)));
        _logger.LogInformation("可选资源检测:{Total} 个可选文件,缺失 {Missing} 个", optionalFiles.Count, missingFiles);
        if (missingFiles == 0)
        {
            return null;   // 已完整
        }

        // 判据二:怎么补。走差分清单(按本地版本匹配),只挑被精简丢弃的分组。
        var plan = await _loader.LoadResourceTopUpPlanAsync(packIndexUrl, bundle, installedVersion, refresh, ct)
            .ConfigureAwait(false);
        return plan;
    }

    /// <summary>
    /// 补齐精简版缺失的可选资源(下载被跳过分组的差分包并应用)。
    /// <para>
    /// <b>只用于「已经装好了当前版本、但当初选了精简」的情形</b>:它不改变已装版本号,
    /// 也不影响主清单 —— 补的是 <c>Option_Pack_*</c> 这类进游戏后才会按进度下载的内容。
    /// </para>
    /// </summary>
    public async Task<(bool Success, string? Message)> TopUpOptionalResourcesAsync(
        GameServerType serverType,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return (false, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }

        var plan = await DetectOptionalResourcesMissingAsync(serverType, ct).ConfigureAwait(false);
        if (plan is null)
        {
            return (true, CoreStrings.T("Launcher.TopUpNothing", "可选资源已齐全"));
        }

        // 下载到固定临时目录(可续传),再按补丁计划应用。
        var topUpKey = string.Join(",", plan.Packs.Select(p => p.PackName)) + "|topup";
        var tempDir = _paths.PatchInstallTempDir(GamePathResolver.ComputePatchKey(
            topUpKey,
            string.Join(",", plan.Packs.Select(p => p.IndexFileMd5)),
            ReadInstalledVersion(root)));
        if (string.IsNullOrEmpty(tempDir))
        {
            return (false, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }

        var merged = new List<GameFileEntry>();
        var mergedPlan = new GamePatchPlan();
        foreach (var pack in plan.Packs)
        {
            var load = await _loader.LoadPatchAsync(
                pack.PatchIndexUrl, pack.BaseUrl, pack.IndexFileMd5, ct, PredownloadSpec.Minimal)
                .ConfigureAwait(false);
            if (!load.Success || load.Manifest?.PatchPlan is null)
            {
                return (false, load.Message);
            }
            merged.AddRange(load.Manifest.Files);
            mergedPlan.DiffPackages.AddRange(load.Manifest.PatchPlan.DiffPackages);
            mergedPlan.DiffGroups.AddRange(load.Manifest.PatchPlan.DiffGroups);
            mergedPlan.DeleteFiles.AddRange(load.Manifest.PatchPlan.DeleteFiles);
        }

        if (merged.Count == 0)
        {
            return (true, CoreStrings.T("Launcher.TopUpNothing", "可选资源已齐全"));
        }

        var downloadBytes = merged.Sum(f => f.Size);
        if (!HasFreeSpace(tempDir, downloadBytes) || !HasFreeSpace(root, plan.DownloadBytes))
        {
            return (false, CoreStrings.F("Core.Updater.DownloadDiskFull",
                $"空间不足: {FormatBytes(downloadBytes)}", FormatBytes(downloadBytes)));
        }

        CleanStaleInstallTemp(tempDir);
        Directory.CreateDirectory(tempDir);
        var (_, failures) = await _downloader.DownloadManyAsync(merged, "", tempDir, progress, ct)
            .ConfigureAwait(false);
        if (failures.Count > 0)
        {
            return (false, CoreStrings.F("Core.Updater.DownloadFailedFirst",
                $"下载失败: {failures[0]}", failures[0]));
        }

        // 注意:补全只应用差分包,不动已装版本号与主清单。
        var result = await _patchInstaller.InstallAsync(
            mergedPlan, tempDir, root, merged, progress, ct).ConfigureAwait(false);
        TryDeleteDirectory(tempDir);
        return result.Success
            ? (true, CoreStrings.F("Launcher.TopUpDone",
                $"已补齐可选资源({FormatBytes(plan.DownloadBytes)})", FormatBytes(plan.DownloadBytes)))
            : (false, result.Message);
    }

    /// <summary>
    /// 下载新协议差分更新的各包补丁文件到一个固定临时目录(支持断点续传)。
    /// <para>
    /// 目录按「来源版本 + 目标版本 + 包集合」固定命名:中断后再次点安装能复用已下文件与 .part,
    /// 而不是从头重下十几个 GB(与旧协议补丁临时目录同一策略)。
    /// </para>
    /// </summary>
    /// <returns>成功标志、暂存目录、失败原因。</returns>
    private async Task<(bool Success, string? TempDir, string? Message)> DownloadUpdatePatchAsync(
        UpdatePatchPlan plan,
        string? installedVersion,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root))
        {
            return (false, null, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }

        // 合并各包的补丁清单,得到要下载的差分包列表。
        var merged = new List<GameFileEntry>();
        var mergedPlan = new GamePatchPlan();
        foreach (var pack in plan.Packs)
        {
            var load = await _loader.LoadPatchAsync(
                pack.PatchIndexUrl,
                pack.BaseUrl,
                pack.IndexFileMd5,
                ct,
                plan.Spec).ConfigureAwait(false);
            if (!load.Success || load.Manifest?.PatchPlan is null)
            {
                return (false, null, load.Message);
            }
            merged.AddRange(load.Manifest.Files);
            mergedPlan.DiffPackages.AddRange(load.Manifest.PatchPlan.DiffPackages);
            mergedPlan.DiffGroups.AddRange(load.Manifest.PatchPlan.DiffGroups);
            mergedPlan.ZipPackages.AddRange(load.Manifest.PatchPlan.ZipPackages);
            mergedPlan.DeleteFiles.AddRange(load.Manifest.PatchPlan.DeleteFiles);
        }

        if (merged.Count == 0)
        {
            return (false, null, CoreStrings.T("Core.Updater.PredownloadManifestUnavailable", "预载补丁清单不可用"));
        }

        var downloadBytes = merged.Sum(f => f.Size);
        // 所需空间:下载 + 最大单文件(差分合成时新旧文件同时在场),与预下载同一口径。
        var requiredBytes = downloadBytes + merged.Max(f => f.Size);
        var key = GamePathResolver.ComputePatchKey(
            string.Join(",", plan.Packs.Select(p => p.PackName)) + "|" + plan.TargetVersion + "|" + installedVersion,
            string.Join(",", plan.Packs.Select(p => p.IndexFileMd5)),
            installedVersion);
        var tempDir = _paths.PatchInstallTempDir(key);
        if (string.IsNullOrEmpty(tempDir))
        {
            return (false, null, CoreStrings.T("Launcher.NoGameDir", "未设置游戏目录"));
        }

        CleanStaleInstallTemp(tempDir);
        if (!HasFreeSpace(tempDir, downloadBytes))
        {
            return (false, null, CoreStrings.F("Core.Updater.DownloadDiskFull",
                $"更新下载盘空间不足: {FormatBytes(downloadBytes)}", FormatBytes(downloadBytes)));
        }
        if (!HasFreeSpace(root, requiredBytes))
        {
            return (false, null, CoreStrings.F("Core.Updater.GameDiskFull",
                $"游戏盘空间不足: {FormatBytes(requiredBytes)}", FormatBytes(requiredBytes)));
        }

        Directory.CreateDirectory(tempDir);
        var (_, failures) = await _downloader.DownloadManyAsync(
            merged,
            "",
            tempDir,
            progress,
            ct).ConfigureAwait(false);
        if (failures.Count > 0)
        {
            // 不删临时目录:已下完的部分与 .part 由哈希保护,下次续传。
            return (false, tempDir, CoreStrings.F("Core.Updater.DownloadFailedFirst",
                $"下载失败: {failures[0]}", failures[0]));
        }

        return (true, tempDir, null);
    }

    /// <summary>
    /// 重建分级预载(多包)的安装计划:各包补丁清单合并成一份 <see cref="GamePatchPlan"/>。
    /// <para>
    /// 必须按 <c>predownload.json</c> 里记录的<b>同一规格</b>重新加载清单:精简预载只有精简清单里的
    /// 差异包,按全量清单去装会去找根本不存在的文件而失败。
    /// </para>
    /// </summary>
    private async Task<ManifestLoadResult?> LoadMergedPreDownloadPatchAsync(PreDownloadMeta meta, CancellationToken ct)
    {
        var mergedFiles = new List<GameFileEntry>();
        var mergedPlan = new GamePatchPlan();
        foreach (var pack in meta.Packs!)
        {
            if (string.IsNullOrWhiteSpace(pack.PatchIndexUrl))
            {
                return null;
            }
            var load = await _loader.LoadPatchAsync(
                pack.PatchIndexUrl,
                pack.BaseUrl,
                pack.IndexFileMd5,
                ct,
                meta.Spec).ConfigureAwait(false);
            if (!load.Success || load.Manifest?.PatchPlan is null)
            {
                return load;
            }

            mergedFiles.AddRange(load.Manifest.Files);
            var plan = load.Manifest.PatchPlan;
            mergedPlan.DiffPackages.AddRange(plan.DiffPackages);
            mergedPlan.DiffGroups.AddRange(plan.DiffGroups);
            mergedPlan.ZipPackages.AddRange(plan.ZipPackages);
            mergedPlan.DeleteFiles.AddRange(plan.DeleteFiles);
        }

        if (mergedFiles.Count == 0)
        {
            return null;
        }
        return new ManifestLoadResult
        {
            Success = true,
            Manifest = new GameManifest { PatchPlan = mergedPlan, Files = mergedFiles },
        };
    }

    /// <summary>重建老格式(单补丁)预载的安装计划。</summary>
    private async Task<ManifestLoadResult?> LoadLegacyPreDownloadPatchAsync(PreDownloadMeta meta, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(meta.PatchIndexUrl) || string.IsNullOrWhiteSpace(meta.DownloadBaseUrl))
        {
            return null;
        }
        return await _loader.LoadPatchAsync(
            meta.PatchIndexUrl,
            meta.DownloadBaseUrl,
            meta.IndexFileMd5,
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 查找可安装的预载暂存目录。
    /// <para>
    /// <b>先全量后精简</b>:全量包是精简的超集,两份都下好时优先用全量(装完内容更完整);
    /// 只有精简时用精简 —— 缺少的可后补内容在首次进游戏时由客户端自己补,不会卡住更新。
    /// </para>
    /// </summary>
    private string? FindStaging(string version, GameServerType? serverType = null, string? sourceVersion = null)
    {
        // 版本号来自服务端清单:不是纯数字版本号就不拼路径(命中的目录之后会被递归删除,见 H3)。
        if (!GamePathResolver.IsSafeVersionSegment(version))
        {
            return null;
        }
        // 现行位置:游戏目录下 DiffData/<版本>(全量)与 DiffData/<版本>_min(精简)。
        foreach (var spec in new[] { PredownloadSpec.Full, PredownloadSpec.Minimal })
        {
            var hit = InspectStaging(_paths.PredownloadStagingDir(version, spec), version, serverType, sourceVersion, spec);
            if (hit is not null)
            {
                return hit;
            }
        }
        // [过渡代码 · 下个版本删除] 回退到旧位置(数据目录 predownload/<版本>):
        // 迁移尚未跑过(如用户升级后直接点「安装更新」)时,旧位置的完整预载包仍应被消费。
        foreach (var spec in new[] { PredownloadSpec.Full, PredownloadSpec.Minimal })
        {
            var hit = InspectStaging(LegacyStagingDir(version, spec), version, serverType, sourceVersion, spec);
            if (hit is not null)
            {
                return hit;
            }
        }
        return null;
    }

    /// <summary>校验暂存目录:目录与标记存在、标记完整且版本/来源版本/渠道/规格匹配时返回该目录,否则 null。</summary>
    private string? InspectStaging(
        string? staging,
        string version,
        GameServerType? serverType,
        string? sourceVersion,
        PredownloadSpec spec = PredownloadSpec.Full)
    {
        if (string.IsNullOrEmpty(staging))
        {
            return null;
        }
        var marker = Path.Combine(staging, MarkerFileName);
        if (!Directory.Exists(staging) || !File.Exists(marker))
        {
            return null;
        }
        try
        {
            var meta = JsonSerializer.Deserialize(File.ReadAllText(marker), GameMetaJsonContext.Default.PreDownloadMeta);
            // 「这份预载包怎么装」的两条合法形态:
            //   ① 3.8 起的分级预载 —— 有 Packs(每包一份补丁清单);
            //   ② 更早的单补丁预载 —— 有 PatchIndexUrl + DownloadBaseUrl。
            // 两者都不满足的标记视为损坏:它连"要下什么"都描述不了,不能拿去安装。
            var hasPackList = meta?.Packs is { Count: > 0 };
            var hasLegacyPatch = meta is not null
                && !string.IsNullOrWhiteSpace(meta.PatchIndexUrl)
                && !string.IsNullOrWhiteSpace(meta.DownloadBaseUrl);
            if (meta is null
                || !meta.Completed
                || (!hasPackList && !hasLegacyPatch)
                // 规格必须与目录一致:全量目录里放着精简标记(或反之)说明手工作业过,不能盲信。
                || meta.Spec != spec
                || !string.Equals(meta.Version, version, StringComparison.OrdinalIgnoreCase)
                || (serverType is not null && meta.ServerType != serverType.Value)
                || (sourceVersion is not null
                    && !string.Equals(meta.SourceVersion, sourceVersion, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }
            return staging;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取预载标记失败: {Path}", marker);
            return null;
        }
    }

    private static async Task<PreDownloadMeta?> ReadPreDownloadMetaAsync(string staging, CancellationToken ct)
    {
        var marker = Path.Combine(staging, "predownload.json");
        if (!File.Exists(marker))
        {
            return null;
        }
        try
        {
            await using var stream = File.OpenRead(marker);
            return await JsonSerializer.DeserializeAsync(
                stream,
                GameMetaJsonContext.Default.PreDownloadMeta,
                ct).ConfigureAwait(false);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public string? GetInstalledVersion()
    {
        var root = _paths.GameRootDir;
        return string.IsNullOrEmpty(root) ? null : ReadInstalledVersion(root);
    }

    /// <inheritdoc/>
    public bool HasIncompleteInstall()
    {
        var root = _paths.GameRootDir;
        return !string.IsNullOrEmpty(root) && ReadIncompleteInstall(root);
    }

    /// <summary>
    /// 读取「安装未完成」标记。
    /// <para>
    /// 有 DB 时读 install_incomplete 表;无 DB 时回退到数据目录下的标记文件
    /// (与已装版本标记同样的双通道,保证注入缺失时本判定不静默退化)。
    /// </para>
    /// <para>
    /// <b>兜底推断</b>(标记机制上线前就已经被打断的老安装没有标记,只看标记会把它们
    /// 永远当成"装好了"):根 exe 在、但客户端 exe 缺失 → 判定未装完。
    /// 依据是本目录结构的必然性:游戏能正常运行必须有
    /// <see cref="GamePathResolver.ExeClientRelative"/>;而根 exe 是**启动器**,
    /// 下载队列走到它比客户端 exe 早得多,于是"根 exe 在、客户端 exe 不在"几乎只可能是
    /// 半成品。正常装完的游戏两者都在,不会命中。
    /// </para>
    /// </summary>
    private bool ReadIncompleteInstall(string gameRoot)
    {
        gameRoot = NormalizeRoot(gameRoot);
        if (_database is not null)
        {
            if (_database.HasIncompleteInstall(gameRoot))
            {
                return true;
            }
        }
        else if (File.Exists(Path.Combine(_appDataDir, "install_incomplete_" + HashKey(gameRoot) + ".flag")))
        {
            return true;
        }
        return LooksLikePartialInstall(gameRoot);
    }

    /// <summary>
    /// 目录形态推断:根 exe 已存在但客户端 exe 缺失 ⇒ 半成品。
    /// <para>
    /// 仅在"根 exe 存在"时才做这个判断(从没装过的空目录由调用方的
    /// <see cref="GamePathResolver.IsGameInstalled"/> 直接判 false,不需要也不应该命中这里)。
    /// </para>
    /// </summary>
    private static bool LooksLikePartialInstall(string gameRoot)
    {
        if (string.IsNullOrEmpty(gameRoot))
        {
            return false;
        }
        try
        {
            if (!File.Exists(Path.Combine(gameRoot, GamePathResolver.ExeRootName)))
            {
                return false; // 根 exe 都没有 = 从没装过,不是"装到一半"
            }
            return !File.Exists(Path.Combine(gameRoot, GamePathResolver.ExeClientRelative));
        }
        catch (Exception)
        {
            // 路径异常(权限/非法字符)时保守返回 false:不要因此把正常安装误判成未装完
            return false;
        }
    }

    /// <summary>写入「安装未完成」标记(幂等;下载/安装真正开始前调用)。</summary>
    private void MarkIncompleteInstall(string gameRoot)
    {
        gameRoot = NormalizeRoot(gameRoot);
        if (_database is not null)
        {
            _database.SetIncompleteInstall(gameRoot);
            return;
        }
        try
        {
            Directory.CreateDirectory(_appDataDir);
            File.WriteAllText(Path.Combine(_appDataDir, "install_incomplete_" + HashKey(gameRoot) + ".flag"),
                DateTime.Now.ToString("O"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "写入安装未完成标记失败: {Root}", gameRoot);
        }
    }

    /// <summary>清除「安装未完成」标记(安装真正成功后调用)。</summary>
    private void ClearIncompleteInstallFlag(string gameRoot)
    {
        gameRoot = NormalizeRoot(gameRoot);
        if (_database is not null)
        {
            _database.ClearIncompleteInstall(gameRoot);
            return;
        }
        try
        {
            var path = Path.Combine(_appDataDir, "install_incomplete_" + HashKey(gameRoot) + ".flag");
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "清除安装未完成标记失败: {Root}", gameRoot);
        }
    }

    /// <summary>目录路径 → 稳定的短文件名键(无 DB 回退通道用;不泄漏完整路径到文件名)。</summary>
    private static string HashKey(string value)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }

    private string? ReadInstalledVersion(string gameRoot)    {
        gameRoot = NormalizeRoot(gameRoot);
        if (_database is not null)
        {
            MigrateLegacyMarkerIfNeeded();
            return _database.GetInstalledVersion(gameRoot);
        }

        // 回退:旧 JSON 标记文件(无 SQLite 注入时)
        var marker = Path.Combine(_appDataDir, "installed_versions.json");
        if (!File.Exists(marker))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(marker);
            var dict = JsonSerializer.Deserialize(json, GameMetaJsonContext.Default.DictionaryStringString);
            return dict is not null && dict.TryGetValue(gameRoot, out var v) ? v : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "读取已安装版本失败,视为未安装: {Path}", marker);
            return null;
        }
    }

    /// <inheritdoc/>
    public bool TrySetInstalledVersion(string version)
    {
        var trimmed = version?.Trim() ?? "";
        // 与检查更新同一套版本语法(纯数字 1~4 段),防止把乱填的值写进缓存后永远判不出更新
        if (trimmed.Length == 0 || !TryParseVersion(trimmed, out _))
        {
            return false;
        }
        var root = _paths.GameRootDir;
        if (string.IsNullOrEmpty(root))
        {
            return false;
        }
        WriteInstalledVersion(root, trimmed);
        _logger.LogInformation("用户手动指定本地游戏版本: {Version}(跳过文件校验)", trimmed);
        return true;
    }

    /// <summary>
    /// 从新版协议(<c>resourcePacks</c>)取版本候选:当前组合各包的 <c>version</c>,
    /// 外加各包 <c>patchConfig[]</c> 里列出的源版本(即可从哪些版本差升上来)。
    /// <para>
    /// <b>为什么源版本也要收:</b>官方启动器把游戏更新到新版本后,玩家想「指定本地实际版本」时
    /// 真正需要的是<b>新版</b>(见类注释);但反过来的场景同样存在 —— 用户停留在旧版本、
    /// 下拉里要有那个旧值才选得中。旧的 <see cref="ExtractHistoricalVersions"/> 只读旧协议
    /// <c>default.config.patchConfig</c>,3.8 起官方把补丁表搬进各包,那条路已经全空。
    /// </para>
    /// <para>
    /// 任何异常都由调用方统一兜住(只记日志,不中止候选装配)。
    /// </para>
    /// </summary>
    private async Task<IReadOnlyList<string>> GetResourcePackVersionsAsync(
        string packIndexUrl,
        string bundleName,
        CancellationToken ct)
    {
        var index = await _loader.LoadResourcePackIndexAsync(packIndexUrl, ct).ConfigureAwait(false);
        if (index?.ResourcePacks is not { Count: > 0 } || index.Bundles is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var versions = new List<string>();
        void Add(string? v)
        {
            var t = v?.Trim() ?? "";
            if (t.Length > 0 && TryParseVersion(t, out _) && seen.Add(t))
            {
                versions.Add(t);
            }
        }

        foreach (var packName in ResourceLevelPlanner.ResolvePackNames(index, bundleName))
        {
            if (!index.ResourcePacks.TryGetValue(packName, out var pack))
            {
                continue;
            }

            // 包当前版本 = 正式版本(实测 3.8.0 四个包全等)
            Add(pack.Version);
            // 补丁项的 version 是「源版本」:本地可能就停在这些版本上
            foreach (var patch in pack.PatchConfig ?? [])
            {
                Add(patch.Version);
            }
        }

        versions.Sort(static (x, y) => CompareVersionStrings(y, x));
        return versions;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> GetKnownVersionsAsync(GameServerType serverType, CancellationToken ct = default)
    {
        var list = new List<string>();
        void Add(string? v)
        {
            var t = v?.Trim() ?? "";
            // 只收 TryParseVersion 认可的形态(纯数字 1~4 段):下拉是<b>不可编辑</b>的,
            // 一旦混入服务端给出的异常版本串(如带后缀的 hotfix 标记),用户选中它只会得到
            // 「版本号格式无效」而无法完成操作 —— 宁可不出现在列表里。
            // 与 TrySetInstalledVersion 的校验保持一致,保证"能选中的一定能写入"。
            if (t.Length > 0 && TryParseVersion(t, out _) && !list.Any(x => x.Equals(t, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(t);
            }
        }

        // 服务端当前版本 + 补丁清单里的历史版本 + 本地记录(网络失败静默降级,只给本地候选)。
        //
        // 有意<b>不</b>收预载(predownload)版本:它是"未来版本",还没装进游戏目录;
        // 而这个下拉的语义是「指定本地<b>已装</b>版本」(写进 installed 记录)。
        // 若把它当已装版本写下去,CheckUpdate 的 IsVersionOlder(installed, manifest.Version)
        // 会得到 false → 界面报「已是最新」并隐藏更新入口,而磁盘上其实还是旧版本
        // (且服务端正式发布该版本后依然判 false,要等用户重新选一次版本才能恢复)。
        //
        // <b>必须同时读新版协议</b>(与 <see cref="LoadCurrentManifestAsync"/> 同一优先级):
        // 官方自 3.8 起把正式版本发布到新版协议端点,旧协议端点的 default 节点滞后。
        // 只读旧协议时下拉最新只到旧端点版本 —— 用户被官方启动器更新到 3.8 后,
        // 想在这里手动指定 3.8 却发现列表里根本没有(2026-11-12 用户反馈的正是这一条)。
        try
        {
            var added = false;
            var packIndexUrl = _packIndexUrlProvider?.Invoke(serverType);
            if (!string.IsNullOrWhiteSpace(packIndexUrl))
            {
                var bundle = ResourceLevelPlanner.LevelToBundleName(_settings?.Current.ResourceLevel);
                // <b>单独兜异常</b>:新版端点 404/超时不能连累旧协议的候选 ——
                // 两个端点各自独立降级,否则一次网络抖动就把下拉清空。
                try
                {
                    foreach (var v in await GetResourcePackVersionsAsync(packIndexUrl, bundle, ct).ConfigureAwait(false))
                    {
                        Add(v);
                        added = true;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "新版协议版本候选不可用,回退旧协议");
                }
            }

            try
            {
                var load = await _loader.LoadKuroAsync(_indexUrlProvider(serverType), preDownload: false, ct).ConfigureAwait(false);
                if (load.Success && load.Manifest is not null)
                {
                    // 旧协议已落后时它的版本号仍可能是有效候选(过渡期/纯老版本渠道),照收;
                    // 新版协议那边已经加过同值时 Add 会去重。
                    Add(load.Manifest.Version);
                    added = true;
                    // 历史版本:下拉要能直接选到「游戏实际装的是哪个老版本」(对齐 Haiyu 版本列表)
                    foreach (var historical in ExtractHistoricalVersions(load.DefaultData))
                    {
                        Add(historical);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "旧协议版本候选不可用");
            }

            if (!added)
            {
                _logger.LogDebug("新旧协议都没给出可用的版本候选,仅返回本地记录");
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "获取版本候选失败,仅返回本地记录");
        }

        var root = _paths.GameRootDir;
        if (!string.IsNullOrEmpty(root))
        {
            Add(ReadInstalledVersion(root));
        }

        // 统一按新→旧排序:<see cref="Views.VersionCandidateList"/> 的契约是"候选原样保留",
        // 而本地记录是最后一个追加进来的(可能比服务端历史版本更旧,也可能更新),
        // 不排序就会出现"本地记录夹在中间"的乱序观感。
        list.Sort(static (x, y) => CompareVersionStrings(y, x));
        return list;
    }

    private void WriteInstalledVersion(string gameRoot, string version)
    {
        gameRoot = NormalizeRoot(gameRoot);
        // 安装/补丁/修复都可能换掉图形组件 DLL:下次读取时重新探测(H10 缓存)
        lock (_graphicsCacheLock)
        {
            _graphicsCache = null;
        }
        // 写"已安装版本"= 安装真正成功的唯一收口点(全量安装 / 补丁安装 / 修复三条路径都汇到这里),
        // 因此「未完成」标记在这里统一清除,不必在每个调用点各写一遍(漏一处就会永久误判未装完)。
        ClearIncompleteInstallFlag(gameRoot);
        if (_database is not null)
        {
            _database.SetInstalledVersion(gameRoot, version);
            return;
        }

        var marker = Path.Combine(_appDataDir, "installed_versions.json");
        Dictionary<string, string> dict;
        if (File.Exists(marker))
        {
            try
            {
                var json = File.ReadAllText(marker);
                dict = JsonSerializer.Deserialize(json, GameMetaJsonContext.Default.DictionaryStringString) ?? [];
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "已安装版本文件损坏,重置: {Path}", marker);
                dict = [];
            }
        }
        else
        {
            dict = [];
        }

        dict[gameRoot] = version;
        Directory.CreateDirectory(_appDataDir);
        File.WriteAllText(marker, JsonSerializer.Serialize(dict, GameMetaJsonContext.Default.DictionaryStringString));
    }

    /// <summary>规范化目录 key:绝对路径 + 去尾部斜杠 + 统一大小写(消除路径漂移导致版本记录失效)。</summary>
    internal static string NormalizeRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return root;
        }
        try
        {
            var full = Path.GetFullPath(root).TrimEnd('\\', '/');
            return OperatingSystem.IsWindows() ? full.ToLowerInvariant() : full;
        }
        catch (Exception)
        {
            return root.TrimEnd('\\', '/');
        }
    }

    /// <summary>
    /// 一次性迁移:若存在旧版 installed_versions.json 且 SQLite 表为空,导入旧数据并移除 JSON。
    /// 幂等,多实例并发下由 SQLite 的 UPSERT 保证最终一致。
    /// </summary>
    private bool _legacyMigrated;

    private void MigrateLegacyMarkerIfNeeded()
    {
        if (_legacyMigrated || _database is null)
        {
            return;
        }
        _legacyMigrated = true;

        var marker = Path.Combine(_appDataDir, "installed_versions.json");
        if (!File.Exists(marker))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(marker);
            var dict = JsonSerializer.Deserialize(json, GameMetaJsonContext.Default.DictionaryStringString);
            if (dict is null || dict.Count == 0)
            {
                File.Delete(marker);
                return;
            }

            foreach (var (root, version) in dict)
            {
                var key = NormalizeRoot(root);
                if (_database.GetInstalledVersion(key) is null)
                {
                    _database.SetInstalledVersion(key, version);
                }
            }

            File.Delete(marker);
            _logger.LogInformation("已将旧 installed_versions.json 迁移到 SQLite,共 {Count} 条", dict.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "迁移旧已安装版本标记失败,保留 JSON: {Path}", marker);
        }
    }
}

/// <summary>预下载元信息。</summary>
public sealed class PreDownloadMeta
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("sourceVersion")] public string? SourceVersion { get; set; }
    [JsonPropertyName("serverType")] public GameServerType ServerType { get; set; }
    [JsonPropertyName("time")] public DateTime Time { get; set; } = DateTime.Now;
    [JsonPropertyName("completed")] public bool Completed { get; set; }
    [JsonPropertyName("patchIndexUrl")] public string? PatchIndexUrl { get; set; }
    [JsonPropertyName("indexFileMd5")] public string? IndexFileMd5 { get; set; }
    [JsonPropertyName("baseUrl")] public string? BaseUrl { get; set; }
    [JsonPropertyName("downloadBaseUrl")] public string? DownloadBaseUrl { get; set; }

    /// <summary>
    /// 预下载规格(全量/精简)。3.8 起官方才有该区分;老记录反序列化为默认值 <see cref="PredownloadSpec.Full"/>。
    /// <para>
    /// <b>必须随暂存目录一起记录</b>:同一目标版本、同一来源版本下,全量与精简的暂存内容不同
    /// (精简少了可后补的分组)。不区分就会出现"选了精简却复用上次全量的目录"或反之,
    /// 两条路径都会得到一份与规格不符的预载包。
    /// </para>
    /// </summary>
    [JsonPropertyName("spec")] public PredownloadSpec Spec { get; set; } = PredownloadSpec.Full;

    /// <summary>
    /// 3.8 起的分级预下载:一次预载由多个资源包组成(common + 等级包),各包有各自的补丁清单。
    /// <para>
    /// 为空表示老格式(单补丁),此时仍按 <see cref="PatchIndexUrl"/>/<see cref="DownloadBaseUrl"/> 消费 ——
    /// 老版本下载的预载包不能被新代码判成"无效",否则用户已经下好的几十 GB 会白费。
    /// </para>
    /// </summary>
    [JsonPropertyName("packs")] public List<PreDownloadPackMeta>? Packs { get; set; }
}

/// <summary>分级预载中单个资源包的补丁清单定位(写进 predownload.json)。</summary>
public sealed class PreDownloadPackMeta
{
    /// <summary>包名(common/hd/sd/uhd)。</summary>
    [JsonPropertyName("packName")] public string PackName { get; set; } = "";

    /// <summary>该包补丁清单的完整地址。</summary>
    [JsonPropertyName("patchIndexUrl")] public string PatchIndexUrl { get; set; } = "";

    /// <summary>该包补丁资源的下载前缀。</summary>
    [JsonPropertyName("baseUrl")] public string BaseUrl { get; set; } = "";

    /// <summary>补丁清单 MD5。</summary>
    [JsonPropertyName("indexFileMd5")] public string? IndexFileMd5 { get; set; }
}

[JsonSerializable(typeof(PreDownloadMeta))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class GameMetaJsonContext : JsonSerializerContext;

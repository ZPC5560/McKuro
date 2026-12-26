using System.Diagnostics;
using McKuro.Core.Models.Game;
using Microsoft.Extensions.Logging;

namespace McKuro.Core.Services.Game;

/// <summary>一次进度上报所属的阶段(供 UI 决定显示什么、是否显示暂停)。</summary>
public enum DownloadPhase
{
    /// <summary>非下载阶段(差分合成/解压/资源安装/迁移),只切文案不动进度条。</summary>
    Stage,

    /// <summary>本地文件校验阶段(BytesTotal==0),按文件数显示「正在校验本地文件 x/y…」。</summary>
    Verify,

    /// <summary>真正的下载阶段,显示百分比/速度/剩余时间。</summary>
    Download,
}

/// <summary>下载进度(整体)。</summary>
public sealed class DownloadProgress
{
    public required string CurrentFile { get; init; }
    public required int FileIndex { get; init; }
    public required int FileTotal { get; init; }
    public required long BytesDownloaded { get; init; }
    public required long BytesTotal { get; init; }
    public required double SpeedBps { get; init; }

    /// <summary>
    /// 非下载阶段文本(差分合成/解压/安装等,对齐上游 1.6 修复:安装阶段不再卡「下载中」文案)。
    /// 非空时 UI 应显示该文本且不改动进度条百分比(此时字节字段无意义)。
    /// </summary>
    public string? StageText { get; init; }

    /// <summary>
    /// 当前阶段是否可暂停(默认 false)。只有真正的下载阶段才为 true:
    /// 校验/差分合成(hpatchz 外部进程)/解压/资源安装等阶段不产生可暂停的字节读取,
    /// 此时 UI 必须隐藏暂停按钮,否则暂停是空操作(且遗留的暂停门会让后续下载阶段无声卡死)。
    /// 对齐上游 IProgressSetup.CanPause:InstallKrdiffGroupResource/InstallKrdiffResource/MoveFileResource
    /// 均为 false,仅 DownloadAndVerifyResource/InstallKrZipResource 为 true。
    /// </summary>
    public bool CanPause { get; init; }

    /// <summary>
    /// 阶段内完成度(0~100;null = 该阶段无法量化)。
    /// <para>
    /// 只对 <see cref="DownloadPhase.Stage"/> 有意义:<b>早先阶段不动进度条</b>,于是差分合成
    /// 39 个分组(整段在 80 GB 目录上跑 hpatchz,可持续数十分钟)期间进度条一直是 0%,
    /// 用户看到的就是「点了安装更新,进度条不动」。有了它,阶段内也能显示真实推进。
    /// </para>
    /// </summary>
    public double? StagePercent { get; init; }

    /// <summary>
    /// 进度条应该显示的百分比(0~100),三个阶段统一从这里取。
    /// <para>
    /// 优先级:阶段百分比 &gt; 字节进度。<b>为什么不让 UI 自己判断:</b>
    /// 早先 UI 在 Stage 分支里直接"不动进度条",于是任何新增的可量化阶段都得改 UI;
    /// 收敛到模型里,新增阶段只要填 StagePercent 就自动生效。
    /// </para>
    /// </summary>
    public double DisplayPercent => StagePercent is { } stage
        ? Math.Clamp(stage, 0, 100)
        : Percent * 100;

    /// <summary>
    /// 阶段分类(纯函数,UI 与测试共用同一套判定):
    /// 有阶段文案 → <see cref="DownloadPhase.Stage"/>;
    /// 无字节总量但有文件总数 → <see cref="DownloadPhase.Verify"/>(校验);
    /// 其余 → <see cref="DownloadPhase.Download"/>。
    /// </summary>
    public DownloadPhase Phase => StageText is not null
        ? DownloadPhase.Stage
        : BytesTotal <= 0 && FileTotal > 0
            ? DownloadPhase.Verify
            : DownloadPhase.Download;

    public double Percent => BytesTotal > 0 ? Math.Clamp((double)BytesDownloaded / BytesTotal, 0, 1) : 0;
}

/// <summary>
/// 并发下载引擎:将文件队列以 N 路并发下载,汇总进度与速度,支持取消。
/// </summary>
public sealed class DownloadEngine
{
    private readonly HttpClient _http;
    private readonly ILogger<DownloadEngine> _logger;
    private volatile int _maxConcurrency;
    private readonly DownloadRateLimiter _rateLimiter = new();
    private readonly PauseTokenSource _pauseToken = new();

    public DownloadEngine(HttpClient http, int maxConcurrency = 8, ILogger<DownloadEngine>? logger = null)
    {
        _http = http;
        _maxConcurrency = Math.Max(1, maxConcurrency);
        _logger = logger ?? NullLogger<DownloadEngine>.Instance;
    }

    /// <summary>更新并发数(下次下载批次生效)。</summary>
    public void SetConcurrency(int maxConcurrency) => _maxConcurrency = Math.Max(1, maxConcurrency);

    /// <summary>设置下载限速(字节/秒,0 = 不限;对齐 Haiyu DownloadState.SetSpeedLimitAsync)。</summary>
    public void SetSpeedLimit(long bytesPerSecond) => _rateLimiter.SetSpeed(bytesPerSecond);

    /// <summary>当前限速(字节/秒)。</summary>
    public long SpeedLimitBytesPerSecond => _rateLimiter.BytesPerSecond;

    /// <summary>是否处于暂停状态。</summary>
    public bool IsPaused => _pauseToken.IsPaused;

    /// <summary>暂停下载(挂起所有进行中的文件读取,不断开连接)。</summary>
    public void Pause() => _pauseToken.Pause();

    /// <summary>恢复下载。</summary>
    public void Resume() => _pauseToken.Resume();

    /// <summary>
    /// 下载文件列表。
    /// </summary>
    /// <param name="files">待下载文件。</param>
    /// <param name="baseUrl">URL 前缀。</param>
    /// <param name="destDir">保存根目录。</param>
    /// <param name="progress">进度回调。</param>
    /// <param name="ct">取消令牌。</param>
    /// <param name="streamingGameRoot">非空时启用「边下载边更新」流式安装:
    /// 把 <paramref name="destDir"/> 视为游戏根目录,文件下载完成即直接落位到
    /// <c>{gameRoot}/{entry.Path}</c>(校验完 .part 再覆盖旧文件),
    /// 不再经过临时暂存目录。返回的失败列表语义与暂存版一致。</param>
    /// <param name="skipExistingCheck">
    /// 调用方已确认这些文件缺失或过期(如 <c>ComputeDiff</c> 的结果)时传 true,
    /// 跳过对目标位置旧文件的「已存在即跳过」整文件 MD5(那次校验必然失败,纯属重复读盘)。
    /// 不影响 .part 续传判定。
    /// </param>
    /// <param name="serial">余量紧张时严格按空间计划顺序落位,首个失败即停。</param>
    /// <returns>(成功数, 失败列表)</returns>
    public async Task<(int Success, List<string> Failures)> DownloadManyAsync(
        IReadOnlyList<GameFileEntry> files,
        string baseUrl,
        string destDir,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken ct = default,
        string? streamingGameRoot = null,
        bool skipExistingCheck = false,
        bool serial = false)
    {
        var failures = new List<string>();
        int success = 0;
        var sw = Stopwatch.StartNew();
        var speedMeter = new SlidingSpeedMeter();

        using var semaphore = new SemaphoreSlim(_maxConcurrency);
        var tasks = new List<Task>();
        long totalBytes = files.Sum(f => f.Size);
        long downloadedBytes = 0;
        long transferredBytes = 0;
        var completedFiles = 0;
        var byteLock = new object();
        long lastReport = 0;

        // 只要批次仍在进行就有可暂停的字节读取。即使此时正被暂停(还没读到第一个字节)，
        // 也要如实上报 CanPause=true，否则 UI 会隐藏「继续下载」按钮，用户被自动暂停后无法手动恢复。
        void ReportProgress(string currentFile, bool force = false, bool canPause = true)
        {
            if (progress is null)
            {
                return;
            }

            DownloadProgress? update = null;
            lock (byteLock)
            {
                var now = sw.ElapsedMilliseconds;
                if (!force && now - lastReport < 200)
                {
                    return;
                }
                lastReport = now;
                update = new DownloadProgress
                {
                    CurrentFile = currentFile,
                    FileIndex = completedFiles,
                    FileTotal = files.Count,
                    // 负向修正(下载器丢弃已写字节)可能让计数短暂为负:下界必须夹 0,
                    // 否则 Percent 会算出负百分比(UI 进度条倒退到负值)。
                    BytesDownloaded = Math.Clamp(downloadedBytes, 0, totalBytes),
                    BytesTotal = totalBytes,
                    SpeedBps = speedMeter.BytesPerSecond,
                    // 下载批次:字节读取受暂停门控制,是唯一可暂停的阶段。
                    // 批次收尾时 Resume 后还要再报一次 force(此时已无字节可暂停)。
                    CanPause = canPause && files.Count > 0,
                };
            }
            progress.Report(update);
        }

        // 传入 logger:下载中断重试/续传会记 Warning(便于用户反馈时定位 CDN 侧问题)。
        var downloader = new FileDownloader(_http, _logger);
        // 进入字节下载阶段先上报一次可暂停态：若任务一启动就因游戏运行而暂停(还没读到第一块),
        // UI 仍要能看到「继续下载」，而不是停在准备态的不可暂停文案/隐藏按钮。
        if (files.Count > 0)
        {
            ReportProgress(files[0].Path, force: true);
        }
        try
        {
            foreach (var entry in files)
            {
                ct.ThrowIfCancellationRequested();
                if (serial && streamingGameRoot is not null && InstallSpace.Check(streamingGameRoot,
                    InstallSpace.Remaining(streamingGameRoot, entry)) is { } error)
                {
                    failures.Add(error);
                    break;
                }
                // 逐文件排队时也过暂停门：暂停期间不再为后续文件打开 .part、发 HTTP 请求或分配槽位。
                await _pauseToken.WaitAsync(ct).ConfigureAwait(false);
                tasks.Add(Task.Run(async () =>
                {
                    await semaphore.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        // 等待并发槽位期间可能已被暂停：拿到槽位后再确认一次，不带着没有字节的已完成状态报告。
                        await _pauseToken.WaitAsync(ct).ConfigureAwait(false);
                        var destPath = GameFilePath.CombineUnderRoot(destDir, entry.StagedPath);
                        long fileDownloadedBytes = 0;
                        IProgress<int>? byteProgress = progress is null
                            ? null
                            : new InlineProgress<int>(bytes =>
                            {
                                lock (byteLock)
                                {
                                    // 负值 = 下载器丢弃了已写入的字节(CDN 忽略 Range、被迫从头重写):
                                    // 只回退「已完成进度」,不回退「网络流量/速度」—— 那些字节确实走过网线。
                                    fileDownloadedBytes += bytes;
                                    downloadedBytes += bytes;
                                    if (bytes > 0)
                                    {
                                        transferredBytes += bytes;
                                        speedMeter.Add(transferredBytes);
                                    }
                                }
                                ReportProgress(entry.Path);
                            });

                        var result = await downloader.DownloadAsync(
                            entry,
                            baseUrl,
                            destPath,
                            progress: byteProgress,
                            ct,
                            rateLimiter: _rateLimiter,
                            pauseToken: _pauseToken,
                            skipExistingCheck: skipExistingCheck).ConfigureAwait(false);

                        lock (byteLock)
                        {
                            if (result.Success)
                            {
                                // 对已存在、已校验或由 .part 续传跳过的字节补齐进度。
                                var remaining = entry.Size > fileDownloadedBytes
                                    ? entry.Size - fileDownloadedBytes
                                    : 0;
                                downloadedBytes += remaining;
                                completedFiles++;
                                success++;
                            }
                            else
                            {
                                failures.Add($"{entry.Path}: {result.Error}");
                            }
                        }
                        ReportProgress(entry.Path);
                    }
                    finally
                    {
                        semaphore.Release();
                    }
                }, ct));
                if (serial)
                {
                    await tasks[^1].ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (failures.Count != 0) break;
                }
            }
        }
        finally
        {
            // 排队时就可能被取消。释放并发门或暂存目录锁前，必须等已派发的写入退出。
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            finally
            {
                // 批次结束即清除暂停门，避免新批次在暂停按钮不可见时静默阻塞。
                _pauseToken.Resume();
            }
        }
        // 最后补一次最终进度报告。此时批次已结束、暂停门已清除：
        // 这必须是不可暂停的终态，否则 UI 在任务即将结束时还会闪出「暂停下载」。
        ReportProgress(files.Count > 0 ? files[^1].Path : "", force: true, canPause: false);
        return (success, failures);
    }

    private sealed class InlineProgress<T>(Action<T> callback) : IProgress<T>
    {
        public void Report(T value) => callback(value);
    }
}

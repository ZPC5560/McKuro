using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>macOS 上「鸣潮」App Store 原生版的安装信息（从已选中的 .app bundle 读出）。</summary>
public sealed record MacGameInstallation
{
    /// <summary>选中的路径（.app 本身或其父目录）。</summary>
    public required string SelectedPath { get; init; }
    /// <summary>实际 .app 路径（WutheringWaves.app）。</summary>
    public required string AppBundlePath { get; init; }
    public required string BundleIdentifier { get; init; }
    public required string ShortVersion { get; init; }
    public required string BuildVersion { get; init; }
    public required string ExecutableName { get; init; }
    public required string TeamIdentifier { get; init; }
    /// <summary>是否为 App Store 发行版（包内有 _MASReceipt 收据目录）。</summary>
    public required bool IsAppStoreBuild { get; init; }
}

/// <summary>App Store 查询到的商店侧最新版本。</summary>
public sealed record MacStoreRelease
{
    public required string Version { get; init; }
    public required string TrackId { get; init; }
    public required string TrackName { get; init; }
    public required string TrackViewUrl { get; init; }
    public string? ReleaseDate { get; init; }
    public string? ReleaseNotes { get; init; }
}

/// <summary>macOS 原生版更新对比结果。</summary>
public sealed record MacUpdateCheckResult
{
    public required bool Succeeded { get; init; }
    public MacGameInstallation? Installation { get; init; }
    public MacStoreRelease? StoreRelease { get; init; }
    public bool HasUpdate { get; init; }
    public string? Message { get; init; }
    public static MacUpdateCheckResult Failed(string message, MacGameInstallation? installation = null)
        => new() { Succeeded = false, Message = message, Installation = installation };
}

public enum MacGameLaunchOutcome
{
    Launched,
    NotFound,
    Failed,
}

public sealed record MacGameLaunchResult(MacGameLaunchOutcome Outcome, string? Message = null, int? ProcessId = null);

/// <summary>
/// macOS 原生版（Mac App Store）鸣潮的检测、启动与更新查询。
///
/// <para><b>为什么不能复用 Windows 的更新器</b>:App Store 版是苹果签名并带沙盒收据的 .app
/// （<c>com.kurogame.wutheringwaves.global</c>，可执行文件 Client-Mac-Shipping），
/// 直接改写其 .pak 会破坏代码签名导致无法启动，也不能用 Windows 启动器清单差分。
/// 因此 macOS 的「更新」= 查询 iTunes Lookup API 的商店最新版本并与本地 Info.plist 的
/// CFBundleShortVersionString 对比，再拉起 App Store 更新页由系统完成升级。</para>
/// </summary>
public sealed class MacAppStoreGameManager
{
    public const string WavesBundleIdentifier = "com.kurogame.wutheringwaves.global";
    public const string DefaultAppName = "WutheringWaves.app";
    public const string DefaultProcessName = "Client-Mac-Shipping";
    public const string AppStoreLookupUrl =
        "https://itunes.apple.com/lookup?bundleId=" + WavesBundleIdentifier + "&country=us";
    public const string AppStoreFallbackUrl = "https://apps.apple.com/app/id6475033368?mt=12";

    private static readonly string[] CandidateDirectories =
    [
        "/Applications",
        "/Users/Shared/Applications",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications"),
    ];

    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly Func<string?> _rootGetter;
    private readonly HttpClient? _http;
    private readonly Func<string, IReadOnlyList<string>, bool, Process?>? _launchOverride;
    private readonly Func<string, IEnumerable<string>>? _probeProcesses;

    public MacAppStoreGameManager(Func<string?> rootGetter, HttpClient? http = null,
        Func<string, IReadOnlyList<string>, bool, Process?>? launchOverride = null,
        Func<string, IEnumerable<string>>? probeProcesses = null)
    {
        _rootGetter = rootGetter;
        _http = http;
        _launchOverride = launchOverride;
        _probeProcesses = probeProcesses;
    }

    /// <summary>进程监控候选名（macOS 上用 ProcessName 精确匹配；实测 Client-Mac-Shipping 可被 GetProcessesByName 命中）。</summary>
    public static IReadOnlyList<string> ProcessNames => [DefaultProcessName, "WutheringWaves"];

    public const string AppStoreDeepLink = "macappstore://apps.apple.com/app/id6475033368?mt=12";

    // ---------- 安装目录 / .app 定位 ----------

    /// <summary>把用户选中的路径归一为 .app 包路径；接受 .app 本身或其所在父目录。</summary>
    public static string? ResolveAppBundlePath(string? chosenPath)
    {
        if (string.IsNullOrWhiteSpace(chosenPath)) return null;
        try
        {
            var full = Path.GetFullPath(chosenPath.Trim());
            if (full.EndsWith(".app", StringComparison.Ordinal) && Directory.Exists(full))
            {
                return full;
            }
            // 选了父目录（如 /Applications）：优先常用名并核对 Bundle ID,其次枚举 .app 看 Info.plist
            var named = Path.Combine(full, DefaultAppName);
            if (Directory.Exists(named))
            {
                var info0 = ReadInstallation(named);
                if (info0 is not null && IsExpectedWavesBundle(info0.BundleIdentifier)) return named;
            }
            if (!Directory.Exists(full)) return null;
            foreach (var dir in Directory.EnumerateDirectories(full, "*.app"))
            {
                var info = ReadInstallation(dir);
                if (info is not null && info.BundleIdentifier.Equals(WavesBundleIdentifier, StringComparison.OrdinalIgnoreCase))
                    return dir;
            }
        }
        catch (Exception)
        {
            return null;
        }
        return null;
    }

    /// <summary>给定路径是否指向有效的鸣潮 .app（校验 Contents/MacOS 与 Bundle ID）。</summary>
    public static bool IsExpectedBundleAt(string? appPath)
    {
        if (string.IsNullOrWhiteSpace(appPath)) return false;
        var info = ReadInstallation(appPath);
        return info is not null && IsExpectedWavesBundle(info.BundleIdentifier)
            && File.Exists(Path.Combine(info.AppBundlePath, "Contents", "MacOS", info.ExecutableName));
    }

    /// <summary>是否允许自动扫描 /Applications 等默认位置。无头测试模式下关闭,避免测试夹具被本机真实安装干扰。</summary>
    public static bool AutoDiscoveryEnabled { get; set; } = true;

    /// <summary>从候选默认位置发现已安装的鸣潮 App。</summary>
    public static string? DiscoverDefaultApp()
    {
        if (!AutoDiscoveryEnabled) return null;
        foreach (var dir in CandidateDirectories)
        {
            var path = Path.Combine(dir, DefaultAppName);
            if (Directory.Exists(path)) return path;
        }
        return null;
    }

    /// <summary>当前已选路径（可能是父目录）或自动发现得到的鸣潮安装信息；未找到返回 null。</summary>
    public MacGameInstallation? ResolveInstallation()
    {
        var chosen = _rootGetter();
        // 未手动配置路径 → 自动扫描 /Applications 等默认位置;配置了路径则只认该路径
        var app = string.IsNullOrWhiteSpace(chosen) ? DiscoverDefaultApp() : ResolveAppBundlePath(chosen);
        var info = app is null ? null : ReadInstallation(app);
        return info is not null && IsExpectedWavesBundle(info.BundleIdentifier) ? info : null;
    }

    /// <summary>是否为已知的鸣潮 macOS Bundle ID（大小写不敏感）。</summary>
    public static bool IsExpectedWavesBundle(string? bundleId)
        => string.Equals(bundleId, WavesBundleIdentifier, StringComparison.OrdinalIgnoreCase);

    /// <summary>读取 Info.plist 得到安装事实；不是有效鸣潮 App 时返回 null。</summary>
    public static MacGameInstallation? ReadInstallation(string appBundlePath)
    {
        try
        {
            var full = Path.GetFullPath(appBundlePath.TrimEnd('/'));
            var plist = Path.Combine(full, "Contents", "Info.plist");
            var exeDir = Path.Combine(full, "Contents", "MacOS");
            if (!Directory.Exists(exeDir) || !File.Exists(plist))
            {
                // 选中的可能是某个 .app 的内部路径？只接受 .app 本身。
                if (!full.EndsWith(".app", StringComparison.Ordinal)) return null;
                return null;
            }

            var doc = XDocument.Load(plist);
            string? Key(string key)
                => doc.Descendants("key").FirstOrDefault(k => k.Value == key)?.ElementsAfterSelf().FirstOrDefault()?.Value;

            var bundleId = Key("CFBundleIdentifier") ?? "";
            var shortVersion = Key("CFBundleShortVersionString") ?? "";
            var buildVersion = Key("CFBundleVersion") ?? "";
            var exeName = Key("CFBundleExecutable") ?? "";
            if (string.IsNullOrEmpty(shortVersion) && string.IsNullOrEmpty(bundleId)) return null;

            return new MacGameInstallation
            {
                SelectedPath = full,
                AppBundlePath = full,
                BundleIdentifier = bundleId,
                ShortVersion = shortVersion,
                BuildVersion = buildVersion,
                ExecutableName = exeName,
                TeamIdentifier = "",
                IsAppStoreBuild = Directory.Exists(Path.Combine(full, "Contents", "_MASReceipt")),
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ---------- 启动 ----------

    /// <summary>
    /// 启动已安装的 macOS 鸣潮：用 <c>/usr/bin/open -na &lt;app&gt; [--args ...]</c>。
    /// <para>为什么走 open 而不直接 Process.Start 可执行文件:App Store 版在沙盒里、带签名，
    /// 通过 LaunchServices 启动能让系统正确处理容器授权;直接执行 Contents/MacOS 内二进制
    /// 可能触发沙盒/签名环境异常。</para>
    /// </summary>
    public MacGameLaunchResult Launch(IReadOnlyList<string>? extraArguments = null)
    {
        var installation = ResolveInstallation();
        if (installation is null) return new(MacGameLaunchOutcome.NotFound, "未找到 WutheringWaves.app");
        if (!File.Exists(Path.Combine(installation.AppBundlePath, "Contents", "MacOS", installation.ExecutableName)))
            return new(MacGameLaunchOutcome.NotFound, "应用包缺少可执行文件: " + installation.ExecutableName);
        return LaunchApp(installation.AppBundlePath, extraArguments ?? []);
    }

    private MacGameLaunchResult LaunchApp(string appBundlePath, IReadOnlyList<string> extraArguments)
    {
        try
        {
            // 清洗参数:null/空忽略;含换行等控制字符拒绝(避免命令行注入)
            var args = new List<string>();
            foreach (var raw in extraArguments)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var trimmed = raw.Trim();
                if (trimmed.IndexOfAny(['\r', '\n', '\0']) >= 0)
                    return new(MacGameLaunchOutcome.Failed, "参数含非法字符");
                args.Add(trimmed);
            }

            if (_launchOverride is not null)
            {
                var overridden = _launchOverride(appBundlePath, args, false);
                return overridden is null
                    ? new(MacGameLaunchOutcome.Failed, "启动失败")
                    : new(MacGameLaunchOutcome.Launched, ProcessId: overridden.Id);
            }

            // 同 App 已在运行:直接复用,不重复拉起。（重入保护）
            if (IsRunning()) return new(MacGameLaunchOutcome.Launched);

            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/open",
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-na");
            psi.ArgumentList.Add(appBundlePath);
            if (args.Count > 0)
            {
                psi.ArgumentList.Add("--args");
                foreach (var a in args) psi.ArgumentList.Add(a);
            }
            using var proc = Process.Start(psi);
            if (proc is null) return new(MacGameLaunchOutcome.Failed, "open 未能启动");
            if (!proc.WaitForExit(15000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* 忽略 */ }
                return new(MacGameLaunchOutcome.Failed, "open 调用超时");
            }
            if (proc.ExitCode != 0)
            {
                var err = proc.StandardError.ReadToEnd().Trim();
                return new(MacGameLaunchOutcome.Failed, string.IsNullOrEmpty(err) ? $"open 退出码 {proc.ExitCode}" : err);
            }
            return new(MacGameLaunchOutcome.Launched);
        }
        catch (Exception ex)
        {
            return new(MacGameLaunchOutcome.Failed, ex.Message);
        }
    }

    /// <summary>游戏进程当前是否在运行（iOS/Mac 异步启动后可能稍晚出现,调用方按会话监控状态为准）。</summary>
    public bool IsRunning()
    {
        if (_probeProcesses is not null)
        {
            return _probeProcesses("").Any();
        }
        foreach (var name in ProcessNames)
        {
            try
            {
                var procs = Process.GetProcessesByName(name);
                var any = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                if (any) return true;
            }
            catch (Exception)
            {
                // 单个名字查询失败不影响其余
            }
        }
        return false;
    }

    // ---------- App Store 更新查询 ----------

    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cleaned = text.Trim().TrimStart('v', 'V');
        var parts = cleaned.Split('.', '-', '+', ' ');
        var numbers = new List<int>();
        foreach (var part in parts)
        {
            if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) numbers.Add(n);
            else break;
        }
        if (numbers.Count == 0) return null;
        while (numbers.Count < 2) numbers.Add(0);
        return new Version(numbers[0], numbers[1], numbers.Count > 2 ? numbers[2] : 0, numbers.Count > 3 ? numbers[3] : 0);
    }

    /// <summary>商店版本比已装版本新（只比较数值版本号段;构建号不参与）。</summary>
    public static bool IsNewerVersion(string? installed, string? store)
    {
        var a = ParseVersion(installed);
        var b = ParseVersion(store);
        return a is not null && b is not null && b > a;
    }

    /// <summary>查询 App Store 最新版本并与已装 .app 的版本对比。</summary>
    public async Task<MacUpdateCheckResult> CheckForUpdateAsync(CancellationToken ct = default)
    {
        var installation = ResolveInstallation();
        if (installation is null) return MacUpdateCheckResult.Failed("未找到 WutheringWaves.app");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AppStoreLookupUrl);
            using var response = await (_http ?? SharedHttp).SendAsync(request, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var release = ParseLookupResponse(json);
            if (release is null)
                return MacUpdateCheckResult.Failed("App Store 未返回该应用的信息", installation);
            return new MacUpdateCheckResult
            {
                Succeeded = true,
                Installation = installation,
                StoreRelease = release,
                HasUpdate = IsNewerVersion(installation.ShortVersion, release.Version),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return MacUpdateCheckResult.Failed(ex.Message, installation);
        }
    }

    /// <summary>解析 iTunes Lookup API 的 JSON（手写小解析,只取所需字段）。</summary>
    public static MacStoreRelease? ParseLookupResponse(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("resultCount", out var count) || count.GetInt32() <= 0) return null;
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != System.Text.Json.JsonValueKind.Array
                || results.GetArrayLength() == 0) return null;
            var item = results[0];
            string Str(string name) => item.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
            var version = Str("version");
            if (string.IsNullOrEmpty(version)) return null;
            return new MacStoreRelease
            {
                Version = version,
                TrackId = item.TryGetProperty("trackId", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.Number ? id.GetInt64().ToString(CultureInfo.InvariantCulture) : "",
                TrackName = Str("trackName"),
                TrackViewUrl = Str("trackViewUrl"),
                ReleaseDate = Str("currentVersionReleaseDate"),
                ReleaseNotes = Str("releaseNotes"),
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>拉起 App Store 的鸣潮页面（打开后由用户点「更新」完成安装;也可用 macappstore:// 深链）。</summary>
    public static bool OpenAppStoreUpdatePage(string? trackViewUrl, out string? error)
    {
        // 优先 macappstore:// 深链直接拉起 App Store 应用（页面带「更新」按钮）,失败退回 https 网页
        var deep = AppStoreDeepLink;
        if (!string.IsNullOrWhiteSpace(trackViewUrl) && trackViewUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var id = ExtractTrackId(trackViewUrl!);
            if (id is not null) deep = $"macappstore://apps.apple.com/app/id{id}?mt=12";
        }
        if (OpenUrl(deep, out error)) return true;
        var fallback = !string.IsNullOrWhiteSpace(trackViewUrl) && trackViewUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? trackViewUrl!.Trim() : AppStoreFallbackUrl;
        return OpenUrl(fallback, out error);
    }

    public static bool OpenAppStorePage(out string? error)
        => OpenAppStoreUpdatePage(null, out error);

    private static string? ExtractTrackId(string url)
    {
        var idx = url.IndexOf("/id", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = idx + 3;
        var end = start;
        while (end < url.Length && char.IsAsciiDigit(url[end])) end++;
        return end > start ? url[start..end] : null;
    }

    private static bool OpenUrl(string url, out string? error)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "/usr/bin/open",
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(url);
            using var proc = Process.Start(psi);
            if (proc is null) { error = "open 未能启动"; return false; }
            if (!proc.WaitForExit(10000))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                error = "open 调用超时";
                return false;
            }
            if (proc.ExitCode != 0)
            {
                error = proc.StandardError.ReadToEnd().Trim();
                if (string.IsNullOrEmpty(error)) error = $"open 退出码 {proc.ExitCode}";
                return false;
            }
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>把可选参数文本拆成参数数组（支持双引号包裹;空串返回空）。</summary>
    public static IReadOnlyList<string> SplitArguments(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        foreach (var ch in text.Trim())
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0) { result.Add(current.ToString()); current.Clear(); }
            }
            else
            {
                current.Append(ch);
            }
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }
}

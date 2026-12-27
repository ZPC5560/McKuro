using System.Text.Json;
using McKuro.Core.Models.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Core.Services.Game;

/// <summary>官方启动器中被识别到的一款游戏安装（只读证据，不代表 McKuro 可直接写入）。</summary>
public sealed record OfficialInstalledGame(
    KuroGame Game,
    GameServerType Server,
    string GameId,
    string ResId,
    string BundleName,
    string ContainerDirectory,
    string GameDirectory,
    string InstalledVersion,
    string VersionSource);

public interface IOfficialLauncherRegistrySource
{
    IReadOnlyList<string> ReadRegisteredLauncherDirectories();
}

public interface IOfficialProcessSource
{
    IReadOnlyList<string> GetRunningLauncherPaths();
}

public sealed class WindowsOfficialLauncherRegistrySource : IOfficialLauncherRegistrySource
{
    public IReadOnlyList<string> ReadRegisteredLauncherDirectories()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var result = new List<string>();
        try
        {
            using var baseKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\kurogame\KRLauncher", false);
            foreach (var name in baseKey?.GetSubKeyNames() ?? [])
            {
                using var sub = baseKey!.OpenSubKey(name, false);
                if (sub?.GetValue("SingleLauncherInstallPath") is string path && path.Length is > 2 and < 512
                    && Path.IsPathFullyQualified(path)) result.Add(path);
            }

            // 统一启动器可能只登记在系统卸载项，InstallLocation 为空，DisplayIcon 指向 launcher.exe。
            const string uninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\KRInstall KuroGames Launcher";
            foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry32, Microsoft.Win32.RegistryView.Registry64 })
            {
                using var machine = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
                using var entry = machine.OpenSubKey(uninstallKey);
                if (entry?.GetValue("DisplayIcon") is string icon && Path.IsPathFullyQualified(icon)
                    && string.Equals(Path.GetFileName(icon), "launcher.exe", StringComparison.OrdinalIgnoreCase)
                    && Path.GetDirectoryName(icon) is { } directory) result.Add(directory);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // 注册表读取受限时退回其它只读来源，不报错阻断。
        }
        return result;
    }
}

public sealed class DefaultOfficialProcessSource : IOfficialProcessSource
{
    public IReadOnlyList<string> GetRunningLauncherPaths()
    {
        var result = new List<string>();
        foreach (var name in new[] { "launcher", "launcher_main" })
        {
            try
            {
                foreach (var process in System.Diagnostics.Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        try
                        {
                            var path = process.MainModule?.FileName;
                            if (!string.IsNullOrWhiteSpace(path)) result.Add(path);
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException
                            or System.ComponentModel.Win32Exception) { }
                    }
                }
            }
            catch (Exception) { }
        }
        return result;
    }
}

/// <summary>
/// 官方统一启动器定位与已安装游戏只读发现。
/// 只检查：用户显式目录、正在运行的 launcher.exe 所在目录/容器、注册表登记的启动器目录、
/// 已设游戏目录向上最多 4 层的祖先。绝不枚举整个磁盘或遍历其他盘符。
/// 目录证据链：候选容器 → Assets\KRApp.conf → 游戏主程序 → 游戏目录 launcherDownloadConfig.json
/// 的 appId 必须等于渠道 resId 且状态非 moving/repairing。全程只读。
/// </summary>
public sealed class OfficialLauncherLocator(
    OfficialLauncherConfigReader configReader,
    IOfficialLauncherRegistrySource? registry = null,
    IOfficialProcessSource? processes = null,
    ILogger<OfficialLauncherLocator>? logger = null)
{
    private readonly IOfficialLauncherRegistrySource _registry = registry ?? new WindowsOfficialLauncherRegistrySource();
    private readonly IOfficialProcessSource _processes = processes ?? new DefaultOfficialProcessSource();
    private readonly ILogger<OfficialLauncherLocator> _logger = logger ?? NullLogger<OfficialLauncherLocator>.Instance;

    public async Task<OfficialLauncherBootstrap?> LocateAsync(
        string? configuredDirectory, IEnumerable<string?> knownGameDirectories, CancellationToken ct = default)
    {
        foreach (var candidate in BuildLauncherCandidates(configuredDirectory, knownGameDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var bootstrap = await configReader.ReadAsync(candidate, ct).ConfigureAwait(false);
            if (bootstrap is not null) return bootstrap;
        }
        return null;
    }

    public IReadOnlyList<string> BuildLauncherCandidates(
        string? configuredDirectory, IEnumerable<string?> knownGameDirectories)
    {
        var candidates = new List<string>();
        void Add(string? dir)
        {
            if (dir is not null && TryCanonicalDirectory(dir, out var canonical)) candidates.Add(canonical);
        }

        if (IsUsableDirectory(configuredDirectory)) Add(configuredDirectory);

        foreach (var exe in SafeList(() => _processes.GetRunningLauncherPaths()))
        {
            if (string.IsNullOrWhiteSpace(exe) || Path.GetFileName(exe) is not ("launcher.exe" or "launcher_main.exe")) continue;
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(exe));
                if (dir is null || !IsUsableDirectory(dir)) continue;
                Add(dir);
                if (TryGetParentContainer(dir, out var parent)) Add(parent);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }

        foreach (var regDir in SafeList(() => _registry.ReadRegisteredLauncherDirectories()))
            if (IsUsableDirectory(regDir)) Add(regDir);

        foreach (var gameDir in knownGameDirectories)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !IsUsableDirectory(gameDir)) continue;
            try
            {
                var current = new DirectoryInfo(Path.GetFullPath(gameDir));
                for (var depth = 0; depth < 4 && current is not null; depth++)
                {
                    Add(current.FullName);
                    current = current.Parent;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return candidates.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public IReadOnlyList<OfficialInstalledGame> FindInstalledGames(
        OfficialLauncherBootstrap bootstrap, GameProfile profile, GameChannelProfile channel)
    {
        var matches = FilterEntries(bootstrap, profile, channel);
        if (matches.Count != 1) return [];
        var entry = matches[0];
        var containers = new List<string>();
        if (TryCanonicalDirectory(bootstrap.SourceDirectory, out var source))
        {
            containers.Add(source);
            if (TryGetParentContainer(source, out var parent)) containers.Add(parent);
        }

        foreach (var reg in SafeList(() => _registry.ReadRegisteredLauncherDirectories()))
        {
            if (TryCanonicalDirectory(reg, out var canonical)
                && ContainersBelongToBootstrap(canonical, bootstrap)) containers.Add(canonical);
        }

        var found = new List<OfficialInstalledGame>();
        foreach (var container in containers.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var candidate in EnumerateBoundedGameDirs(container, profile, entry))
            {
                if (TryVerifyInstallation(candidate, profile, channel, out var version))
                {
                    found.Add(new OfficialInstalledGame(profile.Game, channel.ServerType, channel.GameId, channel.ResId,
                        profile.DefaultBundleName, container, candidate, version, "official-record"));
                }
            }
        }
        return found.GroupBy(f => f.GameDirectory, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();
    }

    /// <summary>
    /// 有界探测本机已安装且带官方安装记录的游戏目录（供未手动关联目录时自动关联到对应游戏/渠道）。
    /// 只检查官方启动器候选容器的直接子目录与同级 PGR/Waves 命名目录（与 FindInstalledGames 同边界，绝不全盘枚举）。
    /// 返回通过官方 appId + 非瞬态状态 + bundle 版本完整核验的唯一目录；零个或多个候选返回 null（不静默任选）。
    /// </summary>
    public async Task<OfficialInstalledGame?> AutoDiscoverVerifiedGameAsync(
        KuroGame game, GameServerType server, string? knownWavesRoot, string? configuredOfficialDir = null, CancellationToken ct = default)
    {
        var profile = GameCatalog.Default.Get(game);
        if (profile.FindChannel(server) is not { } channel) return null;
        // 只按官方启动器候选容器 + 已知鸣潮目录祖先查找 KRApp.conf，绝不全盘扫描
        // 优先读传入的用户显式 OfficialLauncherDir（与设置页同源），再回退注册表/运行进程/已知目录候选。
        var bootstrap = await LocateAsync(configuredOfficialDir, new[] { knownWavesRoot }, ct).ConfigureAwait(false);
        if (bootstrap is null) return null;
        var found = FindInstalledGames(bootstrap, profile, channel);
        return found.Count == 1 ? found[0] : null;
    }

    public static bool IsMatchingGameDirectory(string? path, GameProfile profile, GameChannelProfile channel)
    {
        if (string.IsNullOrWhiteSpace(path) || !TryCanonicalDirectory(path, out var canonical)) return false;
        var exe = Path.Combine(canonical, profile.ExeName);
        if (!File.Exists(exe) || IsReparse(exe)) return false;
        var cfg = Path.Combine(canonical, OfficialLauncherRecordService.InstalledConfigFileName);
        if (!File.Exists(cfg) || IsReparse(cfg)) return false;
        try
        {
            using var doc = ReadBoundedJson(cfg);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("appId", out var appId) || appId.ValueKind != JsonValueKind.String
                || appId.GetString() != channel.ResId) return false;
            var state = root.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : "";
            return string.IsNullOrEmpty(state);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static bool TryVerifyInstallation(
        string dir, GameProfile profile, GameChannelProfile channel, out string version)
    {
        version = "";
        if (!IsMatchingGameDirectory(dir, profile, channel)) return false;
        var cfg = Path.Combine(dir, OfficialLauncherRecordService.InstalledConfigFileName);
        using var doc = ReadBoundedJson(cfg);
        var root = doc.RootElement;
        var bundleName = profile.DefaultBundleName;
        if (root.TryGetProperty("bundles", out var bundles) && bundles.ValueKind == JsonValueKind.Object
            && bundles.TryGetProperty(bundleName, out var bundle) && bundle.ValueKind == JsonValueKind.Object)
        {
            var bstate = bundle.TryGetProperty("state", out var bs) && bs.ValueKind == JsonValueKind.String ? bs.GetString() ?? "" : "";
            if (bstate.Length != 0) return false;
            if (bundle.TryGetProperty("version", out var bv) && bv.ValueKind == JsonValueKind.String
                && bv.GetString() is { Length: > 0 and < 64 } v) version = v;
        }
        if (version.Length == 0 && root.TryGetProperty("version", out var tv) && tv.ValueKind == JsonValueKind.String
            && tv.GetString() is { Length: > 0 and < 64 } top) version = top;
        return version.Length > 0;
    }

    private static IEnumerable<string> EnumerateBoundedGameDirs(
        string container, GameProfile profile, OfficialGameEntry entry)
    {
        var roots = new List<string> { container };
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(container))
            {
                if (!IsReparse(sub)) roots.Add(sub);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var parent = Directory.GetParent(container);
        if (parent is not null && !IsReparse(parent.FullName))
        {
            try
            {
                foreach (var sibling in Directory.EnumerateDirectories(parent.FullName))
                {
                    if (!IsReparse(sibling) && LooksLikeGameDirName(sibling, profile, entry)) roots.Add(sibling);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return roots.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static bool LooksLikeGameDirName(string path, GameProfile profile, OfficialGameEntry entry)
    {
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
        if (entry.GameDirName is { Length: > 0 } dirName
            && string.Equals(name, dirName, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(name, Path.GetFileNameWithoutExtension(profile.ExeName), StringComparison.OrdinalIgnoreCase)) return true;
        return profile.Game switch
        {
            KuroGame.Waves => name.StartsWith("Wuthering Waves", StringComparison.OrdinalIgnoreCase),
            KuroGame.Punish => name.Contains("Punishing", StringComparison.OrdinalIgnoreCase)
                || name.Contains("Gray Raven", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("PGR", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static List<OfficialGameEntry> FilterEntries(
        OfficialLauncherBootstrap bootstrap, GameProfile profile, GameChannelProfile channel) =>
        bootstrap.Games.Where(g => g.GameId == channel.GameId && g.ResId == channel.ResId
            && (string.IsNullOrEmpty(g.ServerCode) || g.ServerCode == channel.ServerCode)).ToList();

    private static bool ContainersBelongToBootstrap(string candidate, OfficialLauncherBootstrap bootstrap)
    {
        if (!TryCanonicalDirectory(bootstrap.SourceDirectory, out var source)) return false;
        if (string.Equals(candidate, source, StringComparison.OrdinalIgnoreCase)) return true;
        var parentSource = Directory.GetParent(source)?.FullName;
        if (parentSource is not null && string.Equals(candidate, parentSource, StringComparison.OrdinalIgnoreCase)) return true;
        return string.Equals(Directory.GetParent(candidate)?.FullName, parentSource, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetParentContainer(string sourceDir, out string container)
    {
        container = "";
        if (!File.Exists(Path.Combine(sourceDir, "launcher.exe"))
            && !File.Exists(Path.Combine(sourceDir, "launcher_main.exe"))) return false;
        var parent = Directory.GetParent(sourceDir);
        if (parent is null || IsReparse(parent.FullName)) return false;
        if (File.Exists(Path.Combine(parent.FullName, "launcher.exe")))
        {
            container = parent.FullName;
            return true;
        }
        return false;
    }

    private static bool IsUsableDirectory(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.Length < 512 && Path.IsPathFullyQualified(path) && TryCanonicalDirectory(path, out _);

    internal static bool TryCanonicalDirectory(string path, out string canonical)
    {
        canonical = "";
        try
        {
            if (!Path.IsPathFullyQualified(path)) return false;
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var info = new DirectoryInfo(full);
            if (!info.Exists || IsReparse(full)) return false;
            canonical = full;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    internal static bool IsReparse(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return true; }
    }

    private static JsonDocument ReadBoundedJson(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > 4 * 1024 * 1024) throw new InvalidDataException("记录文件过大");
        var bytes = File.ReadAllBytes(path);
        return JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 32 });
    }

    private static IReadOnlyList<string> SafeList(Func<IReadOnlyList<string>> action)
    {
        try { return action().Where(x => !string.IsNullOrWhiteSpace(x)).ToArray(); } catch { return []; }
    }
}

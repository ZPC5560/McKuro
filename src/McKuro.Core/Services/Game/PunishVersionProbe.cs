using System.Text.Json;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

public enum PunishVersionStatus
{
    NoDirectory,
    NotInstalled,
    Unknown,
    Current,
    UpdateAvailable,
    Newer,
    Failed,
    MissingPackRecord,
    OfficialInstallPending,
}

/// <summary>版本读取依据，不代表官方已识别此目录，也不证明资源完整。</summary>
public enum PunishRecordSource
{
    None,
    OfficialBundle,
    OfficialBundleAndPack,
    McKuroReceipt,
    Manual,
}

public sealed record PunishVersionChoice(string Version, string? DetectedVersion, PunishRecordSource Source);

internal sealed record PunishInstallation(string Version, PunishRecordSource Source);

public sealed record PunishVersionResult(
    PunishVersionStatus Status, string? ServerVersion = null, string? InstalledVersion = null)
{
    public PunishRecordSource RecordSource { get; init; }
    public string? PredownloadVersion { get; init; }
}

/// <summary>战双正式版索引。仅显式预检或安装才访问资源 CDN。</summary>
public sealed partial class PunishVersionProbe(IGameCatalog catalog, GameManifestLoader loader)
{
    public GameProfile Profile { get; } = catalog.Get(KuroGame.Punish);

    // 不接受重复的渠道、状态或版本（包括 bundles 字典的重复键）。不影响鸣潮的读取策略。
    private const int MaxRecordBytes = 1024 * 1024;
    private static readonly OfficialLauncherJsonContext LocalRecords = new(new JsonSerializerOptions
    {
        AllowDuplicateProperties = false,
        AllowTrailingCommas = true,
    });

    private sealed record ReleaseIndex(GameChannelProfile Channel, KuroResourcePackIndex Index,
        KuroResourcePack Pack, string Version, Version Remote);

    private async Task<ReleaseIndex?> LoadReleaseIndexAsync(GameServerType server, CancellationToken ct, bool forInstall = false)
    {
        ct.ThrowIfCancellationRequested();
        if (catalog.ResolveChannelOrNull(KuroGame.Punish, server) is not { } channel || Profile.DefaultBundleName is not { Length: > 0 } name)
        {
            return null;
        }

        var index = await TryLoadIndexAsync(channel.IndexUrl, ct, forInstall).ConfigureAwait(false);
        if (index is null && !string.IsNullOrWhiteSpace(channel.BackupIndexUrl) && channel.BackupIndexUrl != channel.IndexUrl)
        {
            ct.ThrowIfCancellationRequested();
            index = await TryLoadIndexAsync(channel.BackupIndexUrl, ct, forInstall).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        // 战双的 default 组合只含同名包；不从预下载、旧协议或其他包猜测正式版。
        if (index?.Bundles is null || !index.Bundles.TryGetValue(name, out var bundle)
            || bundle?.ResourcePacks is not [var packName] || packName != name
            || index.ResourcePacks is null || !index.ResourcePacks.TryGetValue(name, out var pack)
            || pack?.Version is not { } serverVersion || ParseVersion(serverVersion) is not { } remote)
        {
            return null;
        }
        return new(channel, index, pack, serverVersion, remote);
    }

    internal async Task<PunishRelease> LoadFullReleaseAsync(GameServerType server, CancellationToken ct = default,
        bool includeZip = false)
    {
        var release = await LoadReleaseIndexAsync(server, ct, includeZip).ConfigureAwait(false)
            ?? throw new InvalidDataException("战双正式版索引不可用");
        var full = await PunishFullManifest.LoadAsync(loader, release.Channel, release.Index, release.Pack, ct)
            .ConfigureAwait(false);
        var config = release.Pack.ZipConfig;
        if (!includeZip || config.ValueKind == JsonValueKind.Undefined) return full;

        var zip = await PunishFullManifest.LoadZipAsync(loader, full, release.Index, release.Pack, config, ct)
            .ConfigureAwait(false);
        return full with { InstallZip = zip };
    }

    /// <summary>
    /// 只读自动发现本机官方已核实安装目录（委托 OfficialLauncherLocator 的官方记录核验，零写盘副作用）。
    /// 找不到或存在多个不同安装目录时返回 null。
    /// </summary>
    /// <summary>可注入测试隔离的官方目录自动定位器；默认走 OfficialLauncherLocator 真实只读核验。</summary>
    public Func<GameServerType, string?, string?, CancellationToken, Task<OfficialInstalledGame?>>? AutoLocateOverride { get; init; }

    public async Task<OfficialInstalledGame?> AutoLocateAsync(GameServerType server, string? knownWavesRoot, string? configuredOfficialDir = null, CancellationToken ct = default)
    {
        if (AutoLocateOverride is { } custom) return await custom(server, knownWavesRoot, configuredOfficialDir, ct).ConfigureAwait(false);
        var locator = new OfficialLauncherLocator(new OfficialLauncherConfigReader());
        return await locator.AutoDiscoverVerifiedGameAsync(KuroGame.Punish, server, knownWavesRoot, configuredOfficialDir, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetKnownVersionsAsync(GameServerType server, CancellationToken ct = default)
    {
        var release = await LoadReleaseIndexAsync(server, ct).ConfigureAwait(false);
        if (release is null) return [];
        var versions = new List<string> { release.Version };
        foreach (var patch in release.Pack.PatchConfig ?? [])
        {
            if (patch?.Version is { } version && ParseVersion(version) is { } parsed
                && parsed < release.Remote && !versions.Contains(version))
                versions.Add(version);
        }
        return versions;
    }

    internal async Task CheckMaintenanceIndexAsync(PunishMaintenancePlan plan, CancellationToken ct)
    {
        var (_, pack) = await MaintenanceIndexAsync(plan.Server, plan.Root, plan.Version, plan.Preload, ct).ConfigureAwait(false);
        if (!string.Equals(pack.IndexFileMd5, plan.Release.IndexMd5, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("清单已变更，请重新检查");
    }

    internal async Task<PunishRelease> LoadMaintenanceReleaseAsync(GameServerType server, string root,
        string version, bool preload, CancellationToken ct)
    {
        var (release, pack) = await MaintenanceIndexAsync(server, root, version, preload, ct).ConfigureAwait(false);
        return await PunishFullManifest.LoadAsync(loader, release.Channel, release.Index, pack, ct).ConfigureAwait(false);
    }

    private async Task<(ReleaseIndex Release, KuroResourcePack Pack)> MaintenanceIndexAsync(GameServerType server, string root,
        string version, bool preload, CancellationToken ct)
    {
        var release = await LoadReleaseIndexAsync(server, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("战双渠道索引不可用");
        var installed = await CheckLocalAsync(root, release, ct).ConfigureAwait(false);
        if (installed.Status != PunishVersionStatus.Current)
            throw new InvalidDataException("请先确认已安装当前渠道的正式版");
        var pack = preload ? release.Index.Predownload?.ResourcePacks?.GetValueOrDefault(Profile.DefaultBundleName)
            : release.Pack;
        if (pack is null || pack.Version != version || (preload && installed.PredownloadVersion != version))
            throw new InvalidDataException("目标版本已变化，请重新检查更新");
        return (release, pack);
    }

    public async Task<int> VerifyCurrentAsync(GameServerType server, string root, string version,
        IProgress<DiffProgress> progress, CancellationToken ct)
    {
        PunishUpdatePlanner.CheckRoot(root, Profile.ExeName);
        var release = await LoadFullReleaseAsync(server, ct).ConfigureAwait(false);
        if (version != release.Version) throw new InvalidDataException("战双正式版已变化，请刷新版本列表");
        var diff = await Task.Run(() => new UpdateInstaller().ComputeDiffCore(release.Manifest, root, null,
            progress, ct, null, false, null, requireWholeFileMd5: true), ct).ConfigureAwait(false);
        return diff.ToDownload.Count;
    }

    /// <summary>只请求所选渠道的正式版索引，不探测 CDN 或加载文件清单。</summary>
    public async Task<PunishVersionResult> CheckAsync(
        GameServerType server, string? root, CancellationToken ct = default, PunishVersionChoice? choice = null)
    {
        var release = await LoadReleaseIndexAsync(server, ct).ConfigureAwait(false);
        if (release is null)
        {
            return new(PunishVersionStatus.Failed);
        }

        var serverVersion = release.Version;
        if (string.IsNullOrWhiteSpace(root))
        {
            return new(PunishVersionStatus.NoDirectory, serverVersion);
        }
        if (!File.Exists(Path.Combine(root, Profile.ExeName)))
        {
            return new(PunishVersionStatus.NotInstalled, serverVersion);
        }
        return await CheckLocalAsync(root, release, ct, choice).ConfigureAwait(false);
    }

    // 版本检查、差分预检和执行时复核共用同一个本地判定；复核不会再次请求远端索引。
    private async Task<PunishVersionResult> CheckLocalAsync(string root, ReleaseIndex release, CancellationToken ct,
        PunishVersionChoice? choice = null)
    {
        ct.ThrowIfCancellationRequested();
        var serverVersion = release.Version;
        PunishVersionResult result;
        try
        {
            PunishUpdatePlanner.CheckRoot(root, Profile.ExeName);
            var name = Profile.DefaultBundleName;
            result = await HasPendingInstallAsync(root, release.Channel.ResId, name, ct).ConfigureAwait(false)
                ? new(PunishVersionStatus.OfficialInstallPending, serverVersion)
                : await ReadInstalledVersionAsync(root, release, name, ct).ConfigureAwait(false);

            // 只有启动页传入手动记录。差分预检与安装始终使用自动检测的版本。
            if (choice is not null && result.Status != PunishVersionStatus.OfficialInstallPending
                && choice.DetectedVersion == result.InstalledVersion && choice.Source == result.RecordSource
                && ParseVersion(choice.Version) is { } selected && selected <= release.Remote)
                result = CompareInstalled(release, choice.Version, PunishRecordSource.Manual);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
        {
            result = new(PunishVersionStatus.Unknown, serverVersion);
        }

        ct.ThrowIfCancellationRequested();
        return result;
    }

    private PunishVersionResult CompareInstalled(ReleaseIndex release, string? version, PunishRecordSource source)
    {
        if (ParseVersion(version) is not { } local) return new(PunishVersionStatus.Unknown, release.Version);
        var status = local.CompareTo(release.Remote) switch
        {
            < 0 => PunishVersionStatus.UpdateAvailable,
            > 0 => PunishVersionStatus.Newer,
            _ => PunishVersionStatus.Current,
        };
        var next = release.Index.Predownload?.ResourcePacks?.GetValueOrDefault(Profile.DefaultBundleName)?.Version;
        return new(status, release.Version, version)
        {
            RecordSource = source,
            PredownloadVersion = status == PunishVersionStatus.Current && ParseVersion(next) > release.Remote ? next : null,
        };
    }

    private async Task<KuroResourcePackIndex?> TryLoadIndexAsync(string url, CancellationToken ct, bool forInstall)
    {
        try
        {
            if (!forInstall) return await loader.LoadResourcePackIndexAsync(url, ct).ConfigureAwait(false);
            // 不能让重复的 zipConfig、版本或路径通过「最后一项生效」切换新装路线。
            var payload = await loader.LoadResourcePackPayloadAsync(url, ct).ConfigureAwait(false);
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { AllowDuplicateProperties = false });
            return document.RootElement.Deserialize(GameJsonContext.Default.KuroResourcePackIndex);
        }
        catch (JsonException ex) when (forInstall)
        {
            ct.ThrowIfCancellationRequested();
            throw new InvalidDataException("战双安装索引格式无效或含有重复字段", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            // HttpClient 自身超时可以尝试同渠道备用地址；用户取消则立即退出。
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    private async Task<PunishVersionResult> ReadInstalledVersionAsync(
        string root, ReleaseIndex release, string name, CancellationToken ct)
    {
        var path = Path.Combine(root, OfficialLauncherRecordService.InstalledConfigFileName);
        // 仅在没有官方记录时使用 McKuro 的完整安装回执。不能以旧回执覆盖混服或安装中状态。
        if (!Path.Exists(path) && !Path.Exists(Path.Combine(root, OfficialLauncherRecordService.PackVersionDirName)))
        {
            var receipt = await PunishReceipt.ReadAsync(root, release.Channel, release.Version, release.Pack.IndexFileMd5, ct)
                .ConfigureAwait(false);
            return CompareInstalled(release, receipt, PunishRecordSource.McKuroReceipt);
        }

        var unknown = new PunishVersionResult(PunishVersionStatus.Unknown, release.Version);
        await using var stream = File.OpenRead(path);
        if (stream.Length > MaxRecordBytes) return unknown;
        var config = await JsonSerializer.DeserializeAsync(stream, LocalRecords.OfficialInstalledConfig, ct).ConfigureAwait(false);
        // 共用启动器不代表同一渠道。分包文件也不含渠道身份，不能独立作为依据。
        if (config is null || config.AppId != release.Channel.ResId || config.Bundles is null
            || !config.Bundles.TryGetValue(name, out var bundle) || bundle is null) return unknown;
        if (config.State is "moving" or "repairing" || bundle.State is "moving" or "repairing")
            return new(PunishVersionStatus.OfficialInstallPending, release.Version);
        if (config.State != "" || bundle.State != "" || bundle.ResourcePacks is not [var pack]
            || !string.Equals(pack, name, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(config.Version) && config.Version != bundle.Version)
            || ResourceLevelService.MarkerPath(root, name) is not { } marker)
            return unknown;

        // 官方更新按分包版本选旧源。只有组合而没有分包记录时需要修复，不能退回组合版本或回执。
        try
        {
            await using var markerStream = File.OpenRead(marker);
            if (markerStream.Length > MaxRecordBytes) return unknown;
            var version = await JsonSerializer.DeserializeAsync(markerStream, LocalRecords.OfficialPackVersionConfig, ct)
                .ConfigureAwait(false);
            if (version is null || !string.Equals(version.PackName, name, StringComparison.OrdinalIgnoreCase)
                || version.Version != bundle.Version) return unknown;
            return CompareInstalled(release, version.Version, PunishRecordSource.OfficialBundleAndPack);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            if (ParseVersion(bundle.Version) is null) return unknown;
            return new(PunishVersionStatus.MissingPackRecord, release.Version) { RecordSource = PunishRecordSource.OfficialBundle };
        }
    }

    private static Version? ParseVersion(string? text)
    {
        if (!GamePathResolver.IsSafeVersionSegment(text) || !Version.TryParse(text, out var version))
        {
            return null;
        }
        // 缺失的尾段视作 0，避免把 7.0.0.0 误判为高于 7.0.0。
        return new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
    }
}

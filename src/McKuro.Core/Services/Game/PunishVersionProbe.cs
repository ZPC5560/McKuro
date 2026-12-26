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
}

public sealed record PunishVersionResult(
    PunishVersionStatus Status, string? ServerVersion = null, string? InstalledVersion = null);

/// <summary>战双正式版索引。仅显式预检或安装才访问资源 CDN。</summary>
public sealed partial class PunishVersionProbe(IGameCatalog catalog, GameManifestLoader loader)
{
    public GameProfile Profile { get; } = catalog.Get(KuroGame.Punish);

    private sealed record ReleaseIndex(GameChannelProfile Channel, KuroResourcePackIndex Index,
        KuroResourcePack Pack, string Version, Version Remote);

    private async Task<ReleaseIndex?> LoadReleaseIndexAsync(GameServerType server, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Profile.FindChannel(server) is not { } channel || Profile.DefaultBundleName is not { Length: > 0 } name)
        {
            return null;
        }

        var index = await TryLoadIndexAsync(channel.IndexUrl, ct).ConfigureAwait(false);
        if (index is null && !string.IsNullOrWhiteSpace(channel.BackupIndexUrl) && channel.BackupIndexUrl != channel.IndexUrl)
        {
            ct.ThrowIfCancellationRequested();
            index = await TryLoadIndexAsync(channel.BackupIndexUrl, ct).ConfigureAwait(false);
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

    internal async Task<PunishRelease> LoadFullReleaseAsync(GameServerType server, CancellationToken ct = default)
    {
        var release = await LoadReleaseIndexAsync(server, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("战双正式版索引不可用");
        return await PunishFullManifest.LoadAsync(loader, release.Channel, release.Index, release.Pack, ct)
            .ConfigureAwait(false);
    }

    /// <summary>只请求所选渠道的正式版索引，不探测 CDN 或加载文件清单。</summary>
    public async Task<PunishVersionResult> CheckAsync(
        GameServerType server, string? root, CancellationToken ct = default)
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

        var installed = await ReadInstalledVersionAsync(root, release, Profile.DefaultBundleName, ct)
            .ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (ParseVersion(installed) is not { } local)
        {
            return new(PunishVersionStatus.Unknown, serverVersion);
        }
        var status = local.CompareTo(release.Remote) switch
        {
            < 0 => PunishVersionStatus.UpdateAvailable,
            > 0 => PunishVersionStatus.Newer,
            _ => PunishVersionStatus.Current,
        };
        return new(status, serverVersion, installed);
    }

    private async Task<KuroResourcePackIndex?> TryLoadIndexAsync(string url, CancellationToken ct)
    {
        try
        {
            return await loader.LoadResourcePackIndexAsync(url, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            // HttpClient 自身超时可以尝试同渠道备用地址；用户取消则立即退出。
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static async Task<string?> ReadInstalledVersionAsync(
        string root, ReleaseIndex release, string name, CancellationToken ct)
    {
        try
        {
            var path = Path.Combine(root, OfficialLauncherRecordService.InstalledConfigFileName);
            // 仅在没有官方记录时使用 McKuro 的完整安装回执。不能以旧回执覆盖混服或安装中状态。
            if (!Path.Exists(path) && !Path.Exists(Path.Combine(root, OfficialLauncherRecordService.PackVersionDirName)))
                return await PunishReceipt.ReadAsync(root, release.Channel, release.Version, release.Pack.IndexFileMd5, ct)
                    .ConfigureAwait(false);
            await using var stream = File.OpenRead(path);
            var config = await JsonSerializer.DeserializeAsync(stream,
                OfficialLauncherJsonContext.Default.OfficialInstalledConfig, ct).ConfigureAwait(false);
            // 共用启动器不代表同一渠道。分包文件也不含渠道身份，不能独立作为依据。
            if (config is null || config.AppId != release.Channel.ResId || !string.IsNullOrEmpty(config.State)
                || config.Bundles is null || !config.Bundles.TryGetValue(name, out var bundle)
                || bundle is null || !string.IsNullOrEmpty(bundle.State)
                || bundle.ResourcePacks is not [var pack] || pack != name
                || (!string.IsNullOrEmpty(config.Version) && config.Version != bundle.Version))
            {
                return null;
            }

            // 顶层记录完整时可单独使用；若还有分包记录，两者必须一致。
            if (ResourceLevelService.MarkerPath(root, name) is not { } marker)
            {
                return null;
            }
            try
            {
                await using var markerStream = File.OpenRead(marker);
                var version = await JsonSerializer.DeserializeAsync(markerStream,
                    OfficialLauncherJsonContext.Default.OfficialPackVersionConfig, ct).ConfigureAwait(false);
                return version is not null && version.PackName == name && version.Version == bundle.Version
                    ? bundle.Version : null;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // 只接受确实缺失的标记，拒绝访问或被目录占据不等同于缺失。
                return bundle.Version;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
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

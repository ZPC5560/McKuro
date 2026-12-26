using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

public sealed partial class PunishVersionProbe
{
    /// <summary>只读检查已装版本到当前正式版的精确差分。既不预下载，也不向已有安装写入任何内容。</summary>
    public async Task<PunishUpdatePreview> PreviewUpdateAsync(GameServerType server, string root,
        IProgress<DiffProgress>? progress = null, CancellationToken ct = default) =>
        (await ScanUpdateAsync(server, root, progress, ct).ConfigureAwait(false)).Preview;

    internal async Task<PunishUpdateScan> ScanUpdateAsync(GameServerType server, string root,
        IProgress<DiffProgress>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            throw new InvalidDataException("请选择已安装战双的独立目录");
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var release = await LoadReleaseIndexAsync(server, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("战双正式版索引不可用");
        var installed = await ReadSourceVersionAsync(root, release, ct).ConfigureAwait(false);
        var patch = SelectPatch(release.Pack, installed.Version);

        // 正式与差分清单必须来自同一份索引快照，不能重新请求顶层索引后跨发布拼接。
        var full = await PunishFullManifest.LoadAsync(loader, release.Channel, release.Index, release.Pack, ct)
            .ConfigureAwait(false);
        var (payload, cdn) = await PunishFullManifest.LoadVerifiedAsync(loader, release.Channel, release.Index,
            patch.IndexFile!, patch.IndexFileMd5!, ct).ConfigureAwait(false);
        var scan = await Task.Run(() =>
        {
            var plan = PunishPatchManifest.Parse(payload, full, patch, cdn + "/" + patch.BaseUrl + "/", ct, release.Pack.BaseUrl);
            return PunishUpdatePlanner.ScanAsync(root, installed, full, plan, EnsureUnchangedAsync, progress, ct);
        }, ct).ConfigureAwait(false);

        // 一轮全盘校验可能很长。期间官方启动器可能已经改变版本、渠道或安装状态。
        ct.ThrowIfCancellationRequested();
        await EnsureUnchangedAsync(ct).ConfigureAwait(false);
        return scan;

        async Task EnsureUnchangedAsync(CancellationToken token)
        {
            if (await ReadSourceVersionAsync(root, release, token).ConfigureAwait(false) != installed)
                throw new InvalidDataException("检查期间安装版本或记录来源已改变，请重新检查");
        }
    }

    private async Task<PunishInstallation> ReadSourceVersionAsync(string root, ReleaseIndex release, CancellationToken ct)
    {
        PunishUpdatePlanner.CheckRoot(root);
        var installed = await ReadInstalledVersionAsync(root, release, Profile.DefaultBundleName, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (installed is null || ParseVersion(installed.Version) is not { } local || local >= release.Remote)
            throw new InvalidDataException("无法确认该渠道需要更新的旧版本");
        return installed;
    }

    private static KuroPatchConfig SelectPatch(KuroResourcePack pack, string installed)
    {
        // 不取最后一项，不把近似版本、预下载或其他渠道当作本地旧源。
        if (pack.PatchType != "patch" || pack.PatchConfig is null
            || pack.PatchConfig.Where(p => p?.Version == installed).Take(2).ToArray() is not [var patch]
            || pack.IndexFile is not { } origin || !origin.EndsWith("/default/indexFile.json", StringComparison.Ordinal))
            throw new InvalidDataException("没有该旧版本唯一匹配的正式差分清单");

        // 7.0.0 四服历史清单和补丁前缀都从正式 indexFile 所在目录分支，而非整包 baseUrl 的 zip 目录。
        var prefix = origin[..^"indexFile.json".Length] + installed + "/";
        if (patch.IndexFile != prefix + "indexFile.json" || patch.BaseUrl != prefix + "resources"
            || patch.Size is not > 0 || patch.UnCompressSize is not > 0 || !PunishFullManifest.IsMd5(patch.IndexFileMd5))
            throw new InvalidDataException("战双差分路径、体积或清单校验值与所选版本不符");
        return patch;
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>
/// KRLauncher 3.2: launcherDownload/{pack}/{version}/{dest} 是预载和正式差分共用的缓存。
/// 这里的 launcherDownloadConfig.json 记录下载状态,与游戏根目录的同名安装记录不同。
/// 只从已校验的线上清单构造路径,绝不把本地 JSON 中的 cacheDirName 当成路径。
/// </summary>
internal sealed class OfficialPatchCache
{
    internal const string DirectoryName = GamePathResolver.LauncherDownloadDirName;
    private const string Completed = "download_completed";
    private readonly string _appId;
    private readonly string _bundle;
    private readonly IReadOnlyList<PredownloadPackPlan> _packs;
    private readonly string _configPath;
    private readonly string _installedPath;
    internal string Root { get; }

    internal OfficialPatchCache(string gameRoot, GameServerType server, string bundle, IReadOnlyList<PredownloadPackPlan> packs)
    {
        _appId = OfficialLauncherRecordService.ResolveAppId(server) ?? throw new InvalidDataException("未知资源渠道");
        if (packs.Count == 0 || packs.Any(p => !ResourceLevelService.IsSafePackName(p.PackName)
            || !GamePathResolver.IsSafeVersionSegment(p.Version) || p.IndexBytes is null)
            || packs.Select(p => p.PackName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != packs.Count)
        {
            throw new InvalidDataException("分包清单不完整或包名、版本无效");
        }
        Root = Path.Combine(gameRoot, DirectoryName);
        _configPath = Path.Combine(Root, OfficialLauncherRecordService.InstalledConfigFileName);
        _installedPath = Path.Combine(gameRoot, OfficialLauncherRecordService.InstalledConfigFileName);
        _bundle = bundle;
        _packs = packs;
    }

    internal GameManifest BuildManifest(GameManifestLoader loader, PredownloadSpec spec)
    {
        var plan = new GamePatchPlan();
        var merged = new GameManifest { PatchPlan = plan };
        foreach (var pack in _packs)
        {
            var load = loader.BuildPatch(pack.IndexBytes!, pack.BaseUrl, pack.IndexFileMd5, spec);
            if (load.Manifest?.PatchPlan is not { } patch)
            {
                throw new InvalidDataException(load.Message ?? "差分清单不可用");
            }
            foreach (var file in load.Manifest.Files)
            {
                if (!file.HasIntegrityData || file.Path.Equals("gameResources.json", StringComparison.OrdinalIgnoreCase)
                    || file.Path.Equals("OriginResource.json", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"无效的缓存条目: {file.Path}");
                }
                file.CachePath = Path.Combine(pack.PackName, pack.Version, file.Path);
                merged.Files.Add(file);
            }
            plan.DiffPackages.AddRange(patch.DiffPackages);
            plan.DiffGroups.AddRange(patch.DiffGroups);
            plan.ZipPackages.AddRange(patch.ZipPackages);
            plan.DeleteFiles.AddRange(patch.DeleteFiles);
        }
        if (merged.Files.Count == 0)
        {
            throw new InvalidDataException("差分清单为空");
        }
        return merged;
    }

    internal HashSet<string> GetOptionalPaths(GameManifest target)
    {
        // 记录实际跳过的目标文件,供精简校验与装完后的补全共用。
        var prefixes = _packs.SelectMany(p => PredownloadPlanner.ExcludePrefixes(
            JsonSerializer.Deserialize(p.IndexBytes!, GameJsonContext.Default.KuroPatchIndex))).Distinct(StringComparer.Ordinal).ToArray();
        return target.Files.Where(f => PredownloadPlanner.IsExcluded(f.Path, prefixes))
            .Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
    }

    private static JsonObject Read(string path) => File.Exists(path)
        ? JsonNode.Parse(File.ReadAllText(path), new JsonNodeOptions { PropertyNameCaseInsensitive = true })?.AsObject()
            ?? throw new InvalidDataException("启动器记录为空")
        : new JsonObject();

    private JsonObject ReadState()
    {
        var state = Read(_configPath);
        var installed = Read(_installedPath);
        foreach (var config in new[] { state, installed })
        {
            if (config["appId"]?.GetValue<string>() is { Length: > 0 } id && id != _appId)
            {
                throw new InvalidDataException("官方启动器的游戏渠道与当前渠道不符");
            }
        }
        if (installed["state"]?.GetValue<string>() is "moving" or "repairing"
            || installed["bundles"]?[_bundle]?["state"]?.GetValue<string>() is "moving" or "repairing"
            || state["state"]?.GetValue<string>() is "moving" or "repairing"
            || state["bundleStates"]?[_bundle]?["state"]?.GetValue<string>() is "moving" or "repairing"
            || _packs.Any(p => state["packStates"]?[p.PackName]?["isMoving"]?.GetValue<bool>() == true))
        {
            throw new InvalidDataException("官方启动器正在安装或修复,请先完成该操作");
        }
        foreach (var pack in _packs)
        {
            var current = state["packStates"]?[pack.PackName]?["version"]?.GetValue<string>();
            if (GamePathResolver.IsSafeVersionSegment(current) && GameUpdater.IsVersionOlder(pack.Version, current!))
            {
                throw new InvalidDataException("官方启动器已有更新版本的缓存,请重新检查版本");
            }
        }
        return state;
    }

    private bool Matches(JsonObject state) => state["appId"]?.GetValue<string>() == _appId && _packs.All(p =>
    {
        var item = state["packStates"]?[p.PackName];
        return item?["version"]?.GetValue<string>() == p.Version
            && (item["cacheDirName"]?.GetValue<string>() is not { Length: > 0 } dir || dir == p.Version);
    });

    // 启动时不重读几十 GB。完成标记还必须有对应的实体文件;正式安装时在消费前校验内容。
    internal PredownloadSpec? CompletedSpec(GameManifestLoader loader, bool forInstall = false)
    {
        var state = ReadState();
        var bundle = state["bundleStates"]?[_bundle];
        if (!Matches(state))
        {
            return null;
        }
        var markedComplete = bundle?["isPreDownloadComplete"]?.GetValue<bool>() == true;
        if (!markedComplete && !forInstall)
        {
            return null;
        }
        // 正式更新可直接使用目标版本已到齐的全量文件，即使预载标记已没了。
        // 精简必须有完成标记，不能把还缺可选文件的未完成全量下载当成精简。
        if (BuildManifest(loader, PredownloadSpec.Full).Files.All(HasExpectedLength))
        {
            return PredownloadSpec.Full;
        }
        return markedComplete && BuildManifest(loader, PredownloadSpec.Minimal).Files.All(HasExpectedLength)
            ? PredownloadSpec.Minimal : null;
    }

    internal bool HasExpectedLength(GameFileEntry file)
    {
        var info = new FileInfo(GameFilePath.CombineUnderRoot(Root, file.StagedPath));
        return info.Exists && info.Length == file.Size;
    }

    // 仅迁移匹配本次版本和清单的文件。同盘改名,不复制整包;中断后从两边合并继续。
    internal bool ImportFlat(string flat, GameManifest manifest, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ReadState();
        // 启动器可能以管理员身份建过缓存。先检查完成记录、各包清单及所有目标目录,
        // 避免 common 搬完才发现 hd 或根目录不能写。仅在确实要导入旧版时探测。
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Root };
        foreach (var pack in _packs)
        {
            directories.Add(Path.Combine(Root, pack.PackName, pack.Version));
        }
        foreach (var file in manifest.Files)
        {
            directories.Add(Path.GetDirectoryName(GameFilePath.CombineUnderRoot(Root, file.StagedPath))!);
        }
        foreach (var directory in directories)
        {
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(directory);
            using var probe = new FileStream(Path.Combine(directory, $".mckuro-{Guid.NewGuid():N}.tmp"),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        }

        var complete = true;
        foreach (var file in manifest.Files)
        {
            ct.ThrowIfCancellationRequested();
            var dest = GameFilePath.CombineUnderRoot(Root, file.StagedPath);
            var source = GameFilePath.CombineUnderRoot(flat, file.Path);
            if (FileDownloader.LocalFileMatches(dest, file, ct))
            {
                continue;
            }
            if (FileDownloader.LocalFileMatches(source, file, ct))
            {
                if (File.Exists(dest))
                {
                    // 已有同名坏件时仍优先复用本地好件。保留旧内容,不碰官方在用的临时文件。
                    File.Replace(source, dest, source + ".replaced-" + Guid.NewGuid().ToString("N"));
                }
                else
                {
                    File.Move(source, dest);
                }
            }
            else
            {
                complete = false;
            }
        }
        return complete;
    }

    private static JsonObject Child(JsonObject parent, string key)
    {
        parent[key] ??= new JsonObject();
        return parent[key]!.AsObject();
    }

    private static void SetVersion(JsonObject item, string version, string dir)
    {
        if (item["version"]?.GetValue<string>() != version)
        {
            item["reUseVersion"] = item["version"]?.GetValue<string>() ?? "";
            item["reUseCacheDirName"] = item["cacheDirName"]?.GetValue<string>() ?? "";
        }
        item["version"] = version;
        item["cacheDirName"] = dir;
    }

    internal void Publish(bool predownload, bool complete)
    {
        var state = ReadState();
        var packs = Child(state, "packStates");
        var bundle = Child(Child(state, "bundleStates"), _bundle);
        if (complete && !predownload)
        {
            throw new InvalidOperationException("正式更新不能登记为预载完成");
        }
        foreach (var pack in _packs)
        {
            var item = Child(packs, pack.PackName);
            SetVersion(item, pack.Version, pack.Version);
            item["isMoving"] = false;
            item["movingCacheDirName"] = "";
            var index = Path.Combine(Root, pack.PackName, pack.Version, "gameResources.json");
            if (!File.Exists(index) || !File.ReadAllBytes(index).AsSpan().SequenceEqual(pack.IndexBytes))
            {
                WriteAtomic(index, pack.IndexBytes!);
            }
        }
        // 多包组合的顶层目录名是官方定义的短标识,实际文件仍在各包的版本目录。
        var names = string.Join(';', _packs.OrderBy(p => p.PackName, StringComparer.Ordinal).Select(p => $"{p.PackName}={p.Version}"));
        var cacheName = _packs.Count == 1 ? _packs[0].Version : Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(names)))[..8];
        SetVersion(state, _packs[0].Version, cacheName);
        state["appId"] = _appId;
        state["state"] = complete ? Completed : "";
        state["isPreDownload"] = predownload;
        bundle["state"] = complete ? Completed : "";
        bundle["isPreDownload"] = predownload;
        bundle["isPreDownloadComplete"] = complete;
        WriteAtomic(_configPath, Encoding.UTF8.GetBytes(state.ToJsonString()));
    }

    internal void Retire(GameManifest manifest)
    {
        var state = ReadState();
        if (!Matches(state) || state["bundleStates"] is not JsonObject bundles
            || bundles[_bundle]?["isPreDownload"]?.GetValue<bool>() != false || !bundles.Remove(_bundle))
        {
            return;
        }
        var packs = state["packStates"]!.AsObject();
        // 其他组合可能仍在用 common。只清理本次确实消费且不再共享的条目,绝不递归删除缓存根。
        foreach (var pack in _packs)
        {
            if (bundles.Count == 0 || pack.PackName.Equals(_bundle, StringComparison.OrdinalIgnoreCase))
            {
                packs.Remove(pack.PackName);
            }
        }
        if (bundles.Count == 0 && packs.Count == 0)
        {
            File.Delete(_configPath);
        }
        else
        {
            WriteAtomic(_configPath, Encoding.UTF8.GetBytes(state.ToJsonString()));
        }
        foreach (var file in manifest.Files)
        {
            var packName = file.StagedPath.Split(Path.DirectorySeparatorChar)[0];
            if (!packs.ContainsKey(packName))
            {
                var path = GameFilePath.CombineUnderRoot(Root, file.StagedPath);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}

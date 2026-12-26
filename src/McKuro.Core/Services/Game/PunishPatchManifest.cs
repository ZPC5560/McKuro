using System.Text.Json;
using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>历史补丁和新装 ZIP 共用文件关系校验，正式包决定所有目标的身份。</summary>
internal static class PunishPatchManifest
{
    internal static GamePatchPlan Parse(byte[] payload, PunishRelease full, KuroPatchConfig patch,
        string baseUrl, CancellationToken ct = default, string? originFolder = null, bool fullInstall = false)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            using var document = JsonDocument.Parse(payload);
            return ReadPlan(document.RootElement, full.Manifest, patch, baseUrl, originFolder, fullInstall, ct);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            throw new InvalidDataException("无法解析战双补丁清单", ex);
        }
    }

    private static GamePatchPlan ReadPlan(JsonElement root, GameManifest full, KuroPatchConfig patch,
        string baseUrl, string? originFolder, bool fullInstall, CancellationToken ct)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("战双补丁清单无效");
        var zipped = root.TryGetProperty("zipInfos", out _);
        if (fullInstall && (!zipped || Items(root, "deleteFiles").Any()))
            throw new InvalidDataException("战双压缩安装只接受无删除项的 ZIP 清单");
        if (zipped ? root.EnumerateObject().Count() != 3 || string.IsNullOrEmpty(originFolder)
            : root.EnumerateObject().Count() != 4 || !Items(root, "applyTypes").Select(t => t.GetString()).SequenceEqual(["group"]))
            throw new InvalidDataException("不支持的战双补丁清单结构");
        if (patch.Size is not long download || download <= 0 || patch.UnCompressSize is not long output || output <= 0)
            throw new InvalidDataException("战双补丁缺少有效的下载或输出大小");

        var official = full.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void CheckTarget(GameFileEntry file)
        {
            if (!targets.Add(file.Path) || !official.TryGetValue(file.Path, out var expected) || !Matches(expected, file))
                throw new InvalidDataException($"战双补丁目标重复或与正式包不符：{file.Path}");
        }

        // 按剩余额度逐项扣减，避免累加溢出。包路径按 Windows 去重，关联时还须与 CDN 原名完全一致。
        var packages = new Dictionary<string, GameFileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Items(root, "resource"))
        {
            ct.ThrowIfCancellationRequested();
            var loose = zipped && row.ValueKind == JsonValueKind.Object && row.TryGetProperty("fromFolder", out _);
            var file = loose ? PunishFullManifest.ReadFile(row, "", fromFolder: originFolder)
                : PunishFullManifest.ReadFile(row, baseUrl, zipped ? ".krzip" : ".krpdiff");
            if (file.Size > download) throw new InvalidDataException("战双补丁资源超出声明大小");
            download -= file.Size;
            if (loose) CheckTarget(file); // 计量时与其余独立文件统一从正式包逐文件核算，不跟随清单中的任意 URL。
            else if (file.Size == 0 || !packages.TryAdd(file.Path, file))
                throw new InvalidDataException($"战双补丁包重复或无效：{file.Path}");
        }
        if (download != 0) throw new InvalidDataException("战双补丁下载大小不符");

        var plan = new GamePatchPlan { BaseUrl = baseUrl, IndexFileMd5 = patch.IndexFileMd5 };
        var sources = new Dictionary<string, GameFileEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Items(root, zipped ? "zipInfos" : "groupInfos"))
        {
            ct.ThrowIfCancellationRequested();
            if (row.ValueKind != JsonValueKind.Object || row.EnumerateObject().Count() != (zipped ? 2 : 3)
                || !row.TryGetProperty("dest", out var dest) || dest.ValueKind != JsonValueKind.String
                || dest.GetString() is not { } name || !packages.Remove(name, out var package) || package.Path != name)
                throw new InvalidDataException("战双分组缺少唯一匹配的补丁包");

            var entries = new List<GamePatchEntry>();
            foreach (var dst in Items(row, zipped ? "entries" : "dstFiles"))
            {
                ct.ThrowIfCancellationRequested();
                var file = PunishFullManifest.ReadFile(dst, "");
                CheckTarget(file);
                if (file.Size > output) throw new InvalidDataException("战双补丁超出声明输出大小");
                output -= file.Size;
                entries.Add(ToEntry(file));
            }
            if (entries.Count == 0) throw new InvalidDataException("战双补丁包缺少输出文件");
            if (zipped)
            {
                var zip = new GamePatchPackage { Package = package };
                zip.Entries.AddRange(entries);
                plan.ZipPackages.Add(zip);
                continue;
            }

            var group = new GamePatchGroup { Package = package };
            group.DestinationFiles.AddRange(entries);
            var groupSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in Items(row, "srcFiles"))
            {
                ct.ThrowIfCancellationRequested();
                var file = PunishFullManifest.ReadFile(src, "");
                // 共享的旧源必须相同，但另一组可将同名文件更新为不同内容。
                if (!groupSources.Add(file.Path)
                    || (sources.TryGetValue(file.Path, out var prior) && !Matches(prior, file))
                    || (official.TryGetValue(file.Path, out var current) && current.Path != file.Path))
                    throw new InvalidDataException($"战双分组旧源重复或不一致：{file.Path}");
                sources[file.Path] = file;
                group.SourceFiles.Add(ToEntry(file));
            }
            plan.DiffGroups.Add(group);
        }
        if (packages.Count != 0 || output != 0) throw new InvalidDataException("战双补丁包未匹配或输出大小不符");

        // CheckTarget 已保证路径唯一、大小和 MD5 一致。新装不能像差分一样省略旧版已有的文件。
        if (fullInstall)
        {
            ct.ThrowIfCancellationRequested();
            if (plan.ZipPackages.Count == 0 || targets.Count != official.Count)
                throw new InvalidDataException("战双压缩包和散文件未完整覆盖正式清单");
            return plan;
        }

        // 删除项仅供展示，不允许与正式包（包括未变化的文件）、旧源或其他删除项重叠。
        var paths = new HashSet<string>(official.Keys, StringComparer.OrdinalIgnoreCase);
        paths.UnionWith(sources.Keys);
        foreach (var item in Items(root, "deleteFiles"))
        {
            ct.ThrowIfCancellationRequested();
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } path
                || !PunishFullManifest.IsResourcePath(path) || !paths.Add(path))
                throw new InvalidDataException("战双补丁删除路径无效或冲突");
            plan.DeleteFiles.Add(path);
        }
        CheckDirectories(paths, ct);
        ct.ThrowIfCancellationRequested();
        return plan;
    }

    private static JsonElement.ArrayEnumerator Items(JsonElement row, string name) =>
        row.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray() : throw new InvalidDataException($"战双补丁缺少有效的 {name} 数组");

    private static bool Matches(GameFileEntry a, GameFileEntry b) => a.Path == b.Path && a.Size == b.Size
        && a.Md5.Equals(b.Md5, StringComparison.OrdinalIgnoreCase);

    private static GamePatchEntry ToEntry(GameFileEntry file)
    {
        var entry = new GamePatchEntry { Path = file.Path, Size = file.Size, Md5 = file.Md5 };
        entry.ChunkInfos.AddRange(file.ChunkInfos);
        return entry;
    }

    private static void CheckDirectories(HashSet<string> paths, CancellationToken ct)
    {
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in paths)
        {
            ct.ThrowIfCancellationRequested();
            var path = file;
            for (var slash = path.LastIndexOf('/'); slash >= 0; slash = path.LastIndexOf('/'))
            {
                path = path[..slash];
                if (!directories.Add(path)) break;
                if (paths.Contains(path)) throw new InvalidDataException($"战双补丁存在文件与目录冲突：{path}");
            }
        }
    }
}

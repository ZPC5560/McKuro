using System.Text.Json;

namespace McKuro.Core.Services.Game;

public sealed partial class PunishVersionProbe
{
    // KRLauncher 3.2 在移动文件前先写下载目录下的同名配置，完成后才刷新安装记录。
    // 下载版本、预下载完成标记和缓存路径都不是已装版本；只检查渠道和可能改动旧源的状态。
    private static async Task<bool> HasPendingInstallAsync(string root, string resId, string name, CancellationToken ct)
    {
        var directory = new DirectoryInfo(Path.Combine(root, GamePathResolver.LauncherDownloadDirName));
        PunishUpdatePlanner.CheckEntry(directory);
        if (!directory.Exists) return false;
        var file = new FileInfo(Path.Combine(directory.FullName, OfficialLauncherRecordService.InstalledConfigFileName));
        PunishUpdatePlanner.CheckEntry(file);
        if (!file.Exists) return false;

        await using var stream = File.OpenRead(file.FullName);
        if (stream.Length > MaxRecordBytes) throw new InvalidDataException("库洛下载记录过大");
        try
        {
            using var doc = await JsonDocument.ParseAsync(stream, new JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                AllowTrailingCommas = true,
            }, ct).ConfigureAwait(false);
            return HasPendingInstall(doc.RootElement, resId, name);
        }
        catch (InvalidOperationException ex)
        {
            // JsonDocument 可能在访问属性名或值时才发现不完整的 UTF-16 转义。
            throw new InvalidDataException("库洛下载记录编码无效", ex);
        }
    }

    private static bool HasPendingInstall(JsonElement download, string resId, string name)
    {
        if (download.ValueKind != JsonValueKind.Object || !download.TryGetProperty("appId", out var id)
            || id.ValueKind != JsonValueKind.String || id.GetString() != resId)
            throw new InvalidDataException("无法确认库洛下载记录的渠道");

        var bundle = FindState(download, "bundleStates", name);
        var pack = FindState(download, "packStates", name);
        if (Pending(download) || Pending(bundle)) return true;
        if (pack is not { } entry || !entry.TryGetProperty("isMoving", out var moving)) return false;
        return moving.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new InvalidDataException("库洛分包移动状态无效"),
        };
    }

    private static bool Pending(JsonElement? item)
    {
        if (item is not { } node || !node.TryGetProperty("state", out var state)) return false;
        if (state.ValueKind != JsonValueKind.String) throw new InvalidDataException("库洛下载状态无效");
        return state.GetString() switch
        {
            "moving" or "repairing" => true,
            "" or "download_completed" => false,
            _ => throw new InvalidDataException("无法确认库洛下载状态"),
        };
    }

    private static JsonElement? FindState(JsonElement download, string field, string name)
    {
        if (!download.TryGetProperty(field, out var entries) || entries.ValueKind == JsonValueKind.Null) return null;
        if (entries.ValueKind != JsonValueKind.Object) throw new InvalidDataException("库洛下载状态列表无效");
        JsonElement? found = null;
        foreach (var entry in entries.EnumerateObject())
        {
            // 官方下载状态字典忽略大小写；不能由最后一条覆盖先前的移动状态。
            if (!string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (found is not null || entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("库洛下载状态重复或无效");
            found = entry.Value;
        }
        return found;
    }
}

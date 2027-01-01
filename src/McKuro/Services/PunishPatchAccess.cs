namespace McKuro.Services;

internal static class PunishPatchAccess
{
    // 游戏先在 StreamingAssets 下写临时下载文件，再合并到资源目录。只检查我们新建的独占文件。
    internal static void EnsureWritable(string gameRoot)
    {
        var assets = Path.Combine(gameRoot, "PGR_Data", "StreamingAssets");
        if (!Directory.Exists(assets)) return;
        foreach (var name in new[] { "document", "download" })
        {
            var directory = Path.Combine(assets, name);
            if (!Directory.Exists(directory)) directory = assets;
            var probe = Path.Combine(directory, $".mckuro-{Guid.NewGuid():N}.download");
            using var file = File.OpenHandle(probe, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, FileOptions.DeleteOnClose);
        }
    }
}

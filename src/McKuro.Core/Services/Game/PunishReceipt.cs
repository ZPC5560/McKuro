namespace McKuro.Core.Services.Game;

/// <summary>仅 McKuro 自己的已校验整包回执。绝不覆盖或代替一份有冲突的官方记录。</summary>
internal static class PunishReceipt
{
    internal const string FileName = ".McKuro-PGR.install";

    internal static string Content(PunishRelease release) =>
        string.Join('\n', release.Channel.GameId, release.Channel.ResId, release.Version, release.IndexMd5);

    internal static async Task<string?> ReadAsync(string root, GameChannelProfile channel, string version,
        string? indexMd5, CancellationToken ct)
    {
        // 准备移动时暂存目录也有回执。只接受已提交的目录，不能把半成品当成正式安装。
        if (Path.GetFileName(Path.TrimEndingDirectorySeparator(root)) != "PGR-" + channel.ResId) return null;
        var info = new FileInfo(Path.Combine(root, FileName));
        if (!info.Exists || info.LinkTarget != null || info.Length > 256) return null;
        var text = await File.ReadAllTextAsync(info.FullName, ct).ConfigureAwait(false);
        if (text.Split('\n') is not [var game, var resource, var installed, var hash]
            || game != channel.GameId || resource != channel.ResId || hash.Length != 32 || !hash.All(char.IsAsciiHexDigit)
            || (installed == version && !string.Equals(hash, indexMd5, StringComparison.OrdinalIgnoreCase))) return null;
        return installed;
    }
}

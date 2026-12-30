namespace McKuro.Core.Services.Game;

/// <summary>
/// 路径链接判定辅助。
///
/// <para><b>为什么需要单独处理 macOS 系统根链接</b>:macOS 的 <c>/var</c>、<c>/tmp</c>、<c>/etc</c>
/// 是指向 <c>/private/...</c> 的符号链接，由系统创建，普通用户无法替换。而测试/临时目录
/// 默认位于 <c>/var/folders/...</c> 下（TMPDIR 即如此），逐级向上校验链接时会在 <c>/var</c>
/// 命中 <see cref="FileAttributes.ReparsePoint"/>，把合法的系统路径误判为用户可控的链接逃逸
/// （战双安装、补丁输出与更新预检的 macOS 本地测试曾因此大面积失败）。</para>
///
/// <para>只放行「根目录下、解析后落在 <c>/private/</c> 内」的系统链接；用户自己创建在任意目录
/// （含临时目录内部）的符号链接仍会被拒绝。</para>
/// </summary>
internal static class PathLinkGuard
{
    /// <summary>是否为应拒绝的链接/重解析点（放行 macOS 系统根链接）。</summary>
    internal static bool IsBlockedLink(FileSystemInfo item)
    {
        if ((item.Attributes & FileAttributes.ReparsePoint) == 0)
        {
            return false;
        }

        return !IsMacOsSystemRootLink(item);
    }

    /// <summary>
    /// 是否为 macOS 系统自带的根级符号链接（<c>/var</c>、<c>/tmp</c>、<c>/etc</c> → <c>/private/...</c>）。
    /// </summary>
    internal static bool IsMacOsSystemRootLink(FileSystemInfo item)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }
        // FileSystemInfo 没有 Parent 属性：从 FullName 取父目录与名字。
        // 只认根目录下系统自带的三个名字，/private/... 本身及其他任意链接都不放行。
        var full = Path.TrimEndingDirectorySeparator(item.FullName);
        if (!string.Equals(Path.GetDirectoryName(full), "/", StringComparison.Ordinal))
        {
            return false;   // 只考虑根目录下的直接子项，例如 /var
        }
        var name = Path.GetFileName(full);
        if (!name.Equals("var", StringComparison.Ordinal)
            && !name.Equals("tmp", StringComparison.Ordinal)
            && !name.Equals("etc", StringComparison.Ordinal))
        {
            return false;
        }
        try
        {
            var target = item.ResolveLinkTarget(returnFinalTarget: true);
            return target is not null
                && target.FullName.StartsWith("/private/", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

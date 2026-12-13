using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace McKuro.Core.Services.Update;

/// <summary>
/// 从 GitHub 的 <c>releases.atom</c> 摘要流里取某一版的发布说明。
/// <para>
/// <b>为什么需要这条通道</b>:检查更新有两个通道,只有 API 通道响应里带 Release 正文
/// (<c>body</c>)。走 HTML 回退通道时(匿名 API 配额耗尽、共享 IP 被限流、
/// <c>api.github.com</c> 不可达)拿到的只有 302 的 tag 与资产行,<b>没有正文</b> ——
/// 直接照旧实现,用户在限流时看到的更新弹窗就没有任何更新日志,而这恰好是最常见的场景。
/// </para>
/// <para>
/// <c>/releases.atom</c> 是公开的 Atom 摘要,<b>不计入 API 配额</b>,其 <c>content</c> 就是
/// 与 Release 正文同一份 Markdown 渲染结果(双语版同样带 <c>---</c> + <c>## English</c>)。
/// 本类把它取回来、反转成 Markdown 子集,再交给 <see cref="ReleaseNotesParser"/> 统一解析 ——
/// 解析规则因此只有一处,不随通道分叉。
/// </para>
/// </summary>
public static partial class ReleaseNotesFeed
{
    /// <summary>Atom 里的一个条目。</summary>
    /// <param name="Tag">条目标题或链接里解析出的版本号(已去掉前导 v)。</param>
    /// <param name="Html">条目正文(HTML,<b>未</b>反转义前的原始 HTML)。</param>
    private readonly record struct FeedEntry(string Tag, string Html);

    /// <summary>
    /// 从 <c>releases.atom</c> 文本里取出指定版本的正文 HTML;找不到返回 null。
    /// <para>先按链接里的 <c>/releases/tag/&lt;tag&gt;</c> 精确匹配,匹配不到再按标题里的版本号兜底。</para>
    /// </summary>
    internal static string? ExtractEntryHtml(string? atomXml, string? tag)
    {
        if (string.IsNullOrWhiteSpace(atomXml) || string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }
        var want = NormalizeTag(tag);

        foreach (Match entry in AtomEntry().Matches(atomXml))
        {
            var block = entry.Value;
            var linkMatch = EntryLink().Match(block);
            var fromLink = linkMatch.Success
                ? NormalizeTag(linkMatch.Groups["href"].Value)
                : "";
            var titleMatch = EntryTitle().Match(block);
            var fromTitle = titleMatch.Success
                ? NormalizeTag(WebUtility.HtmlDecode(titleMatch.Groups["title"].Value))
                : "";
            var contentMatch = EntryContent().Match(block);
            if (!contentMatch.Success)
            {
                continue;
            }
            if (string.Equals(fromLink, want, StringComparison.OrdinalIgnoreCase)
                || string.Equals(fromTitle, want, StringComparison.OrdinalIgnoreCase)
                || ContainsTag(fromTitle, want))
            {
                // Atom 的 content 是转义后的 HTML/文本,先还原成真正的 HTML
                return WebUtility.HtmlDecode(contentMatch.Groups["content"].Value);
            }
        }
        return null;
    }

    /// <summary>
    /// 把 GitHub 渲染出的发布说明 HTML 反转成 Markdown 子集(<c>### 标题</c> / <c>- 条目</c> /
    /// <c>**加粗**</c> / <c>`代码`</c> / <c>[文本](链接)</c>),以便复用同一套解析规则。
    /// <para>
    /// 顺序很关键:先剥标签再解码实体。反过来的话,正文里写成 <c>&amp;lt;code&amp;gt;</c> 的
    /// 示例文本会先变成真标签,再被当成标记剥掉,用户就看不到那段示例了。
    /// </para>
    /// </summary>
    internal static string ToMarkdown(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return "";
        }

        var text = html;
        // 分隔线与换行先处理,避免被后面的"未知标签一律丢弃"规则吃掉换行语义
        text = Regex.Replace(text, @"<hr\s*/?>", "\n\n---\n\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);

        // 标题:h1-h3 保留为分组标题(h4 及更深的子标题在更新说明里没有语义,直接丢)
        text = Regex.Replace(text, @"<h([1-3])[^>]*>", m => "\n\n### ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<h[4-6][^>]*>", "\n\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</h[1-6]>", "\n", RegexOptions.IgnoreCase);

        // 列表项 → "- ";列表容器只提供换行边界
        text = Regex.Replace(text, @"<li[^>]*>", "\n- ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</li>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</?(?:ul|ol)[^>]*>", "\n", RegexOptions.IgnoreCase);

        // 段落/块级容器
        text = Regex.Replace(text, @"<p[^>]*>", "\n\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</p>", "\n", RegexOptions.IgnoreCase);

        // 行内标记
        text = Regex.Replace(text, @"</?(?:strong|b)>", "**", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</?(?:em|i)>", "*", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</?code>", "`", RegexOptions.IgnoreCase);

        // 链接:[文本](地址);没有 href 的 <a> 只保留文本
        text = Regex.Replace(
            text,
            @"<a\b[^>]*href=""(?<href>[^""]*)""[^>]*>(?<label>[\s\S]*?)</a>",
            m => $"[{m.Groups["label"].Value}]({WebUtility.HtmlDecode(m.Groups["href"].Value)})",
            RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</?a\b[^>]*>", "", RegexOptions.IgnoreCase);

        // 其余标签(div/span/img/table 等)在更新说明里没有可渲染语义,整块丢弃
        text = Regex.Replace(text, @"<[^>]+>", "");

        // 标签剥完再解码实体:此时不会再有"解码出标签"的风险
        text = WebUtility.HtmlDecode(text);
        return CompactBlankLines(text);
    }

    /// <summary>把连续空行压成一个,顺带清掉行尾空格(Atom 的缩进会带出大量空白行)。</summary>
    private static string CompactBlankLines(string text)
    {
        var builder = new StringBuilder(text.Length);
        var blank = 0;
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                blank++;
                if (blank > 1)
                {
                    continue;
                }
                builder.Append('\n');
                continue;
            }
            blank = 0;
            builder.Append(line).Append('\n');
        }
        return builder.ToString();
    }

    /// <summary>版本号归一:去掉前后空白与可选的前导 <c>v</c>。</summary>
    private static string NormalizeTag(string value)
    {
        var trimmed = value.Trim();
        return trimmed.StartsWith('v') || trimmed.StartsWith('V') ? trimmed[1..] : trimmed;
    }

    /// <summary>标题形如 <c>McKuro v1.3.8.8</c>:按「版本号出现在标题里」判定。</summary>
    private static bool ContainsTag(string title, string want)
    {
        if (want.Length == 0 || title.Length == 0)
        {
            return false;
        }
        var index = title.IndexOf(want, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return false;
        }
        // 防止 1.3.8.1 命中 1.3.8.10:版本号后面不能紧跟数字
        var end = index + want.Length;
        return end >= title.Length || !char.IsAsciiDigit(title[end]);
    }

    [GeneratedRegex(@"<entry\b[\s\S]*?</entry>", RegexOptions.IgnoreCase)]
    private static partial Regex AtomEntry();

    [GeneratedRegex(@"<link\b[^>]*href=""(?<href>[^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex EntryLink();

    [GeneratedRegex(@"<title\b[^>]*>(?<title>[\s\S]*?)</title>", RegexOptions.IgnoreCase)]
    private static partial Regex EntryTitle();

    [GeneratedRegex(@"<content\b[^>]*>(?<content>[\s\S]*?)</content>", RegexOptions.IgnoreCase)]
    private static partial Regex EntryContent();
}

using System.Text;
using System.Text.RegularExpressions;

namespace McKuro.Core.Services.Update;

/// <summary>发布说明里一条条目的行内片段(只保留发布流程真正会产出的几种行内标记)。</summary>
/// <param name="Text">纯文本内容(已去掉标记符号)。</param>
/// <param name="Bold">是否为 <c>**加粗**</c> 片段(条目开头常是加粗的一句话摘要)。</param>
/// <param name="Code">是否为 <c>`行内代码`</c> 片段(类名、文件名、开关名)。</param>
/// <param name="LinkUrl">片段是一个 <c>[文本](链接)</c> 时的链接地址,否则为 null。</param>
public sealed record ReleaseNoteSegment(string Text, bool Bold, bool Code, string? LinkUrl = null)
{
    public bool IsPlain => !Bold && !Code && LinkUrl is null;
}

/// <summary>一条发布说明条目(对应 Release 正文里的一行 <c>- …</c>)。</summary>
public sealed class ReleaseNoteItem
{
    public ReleaseNoteItem(string text, IReadOnlyList<ReleaseNoteSegment> segments, int indent)
    {
        Text = text;
        Segments = segments;
        Indent = indent;
    }

    /// <summary>整条条目的纯文本(去掉全部 Markdown 标记),供测试断言、复制与日志使用。</summary>
    public string Text { get; }

    /// <summary>可渲染的行内片段(加粗/代码/链接/纯文本)。</summary>
    public IReadOnlyList<ReleaseNoteSegment> Segments { get; }

    /// <summary>
    /// 子条目缩进层级:0 = 顶层条目,1 = 紧随其后的下一级说明。
    /// 发布流程会把「带几条保护规则」拆成缩进子条目,平铺渲染会丢掉从属关系。
    /// </summary>
    public int Indent { get; }
}

/// <summary>一个分组(<c>### Added</c> 之类)及其条目。</summary>
public sealed class ReleaseNotesGroup
{
    public ReleaseNotesGroup(string title, IReadOnlyList<ReleaseNoteItem> items)
    {
        Title = title;
        Items = items;
    }

    /// <summary>分组的原始标题(已按语言归一:<c>Added</c> → <c>新增</c>)。空串表示无标题的引言分组。</summary>
    public string Title { get; }

    public IReadOnlyList<ReleaseNoteItem> Items { get; }
}

/// <summary>某个语言的发布说明正文。</summary>
public sealed class ReleaseNotesBody
{
    public ReleaseNotesBody(IReadOnlyList<ReleaseNotesGroup> groups, string language = "zh")
    {
        Groups = groups;
        Language = language;
    }

    public IReadOnlyList<ReleaseNotesGroup> Groups { get; }
    public string Language { get; }

    public bool IsEmpty => Groups.Count == 0;

    /// <summary>该正文里的条目总数(含子条目),用于「一句话摘要」与测试断言。</summary>
    public int ItemCount => Groups.Sum(g => g.Items.Count);
}

/// <summary>
/// 一版更新的发布说明(来自 GitHub Release 正文),中英文各一份。
/// <para>
/// 解析放在 Core 层而不是界面层:检查更新(可能走 HTML 回退通道)拿到的原文需要被
/// 一次性拆成「按语言分好的结构化条目」,界面只负责把 <see cref="ReleaseNoteItem.Segments"/>
/// 摆成 TextBlock 的 Inlines —— 这样渲染逻辑不需要任何 Markdown 知识,也就能被单元测试覆盖。
/// </para>
/// </summary>
public sealed class ReleaseNotes
{
    public ReleaseNotes(ReleaseNotesBody? primary, ReleaseNotesBody? secondary, bool isFallbackToPrimary)
    {
        Primary = primary;
        Secondary = secondary;
        IsFallbackToPrimary = isFallbackToPrimary;
    }

    /// <summary>未解析出任何条目时的空实例(界面据此不显示更新说明区块)。</summary>
    public static ReleaseNotes Empty { get; } = new(null, null, false);

    /// <summary>当前语言对应的正文(可能是中文,也可能是英文)。</summary>
    public ReleaseNotesBody? Primary { get; }

    /// <summary>另一种语言的正文(另一种语言缺失时为 null,界面据此不显示语言切换)。</summary>
    public ReleaseNotesBody? Secondary { get; }

    /// <summary>
    /// 当前语言的正文其实来自<b>另一种</b>语言(该版只有一份正文,或另一份是空块)。
    /// 界面据此在标题上标注「暂无本语言版本」,而不是假装翻译过。
    /// </summary>
    public bool IsFallbackToPrimary { get; }

    public bool IsEmpty => Primary is null || Primary.IsEmpty;

    /// <summary>是否有两种语言可切换。</summary>
    public bool HasBothLanguages => Secondary is { IsEmpty: false };

    /// <summary>切换语言:把另一份正文提为当前正文(没有另一份时原样返回,不产生空区块)。</summary>
    public ReleaseNotes WithPrimaryLanguage(ReleaseNotesLanguage language)
    {
        if (!HasBothLanguages)
        {
            return this;
        }
        return language == ReleaseNotesLanguage.Secondary
            ? new ReleaseNotes(Secondary, Primary, false)
            : new ReleaseNotes(Primary, Secondary, false);
    }

    /// <summary>选择正文语言，并根据是否找到该语言更新回退标记。</summary>
    public ReleaseNotes ForLanguage(string? language)
    {
        if (Primary is null)
        {
            return this;
        }
        var english = ReleaseNotesParser.IsEnglish(language);
        if (ReleaseNotesParser.IsEnglish(Primary.Language) == english)
        {
            return IsFallbackToPrimary ? new ReleaseNotes(Primary, Secondary, false) : this;
        }
        if (Secondary is { IsEmpty: false } other && ReleaseNotesParser.IsEnglish(other.Language) == english)
        {
            return new ReleaseNotes(other, Primary, false);
        }
        return IsFallbackToPrimary ? this : new ReleaseNotes(Primary, Secondary, true);
    }
}

/// <summary>发布说明的双语位置:主语言 / 另一种语言。</summary>
public enum ReleaseNotesLanguage
{
    Primary = 0,
    Secondary = 1,
}

/// <summary>
/// GitHub Release 正文(Markdown 子集)解析器。
/// <para>
/// <b>为什么需要一个真正的解析器</b>:Release 正文由 <c>tools/changelog.py</c> 从 CHANGELOG.md
/// 原样抽取(双语版还会在中英之间插一条 <c>---</c> 与 <c>## English</c> 标题),
/// 直接塞进 TextBlock 会让用户看到 <c>### Added</c>、<c>**加粗**</c>、反引号与另一门语言。
/// 这里把它拆成「中文正文 / 英文正文」两份结构化条目:
/// </para>
/// <list type="bullet">
/// <item>中英分隔:先认 changelog 的双语标记(<c>&lt;!--en--&gt;</c> / <c>&lt;!--/en--&gt;</c>,
/// CID 不会贡献正文,但手工粘贴的版本里可能带),再认发布流程插入的
/// <c>---</c> + <c>## English</c> 组合。只认标题<b>后面真的跟着内容</b>的形态 ——
/// 中文正文自身也会出现 <c>---</c>,误判会把中文正文腰斩。</item>
/// <item>分组标题按语言归一:<c>### Added</c> 在中文侧渲染成「新增」,英文侧保持原文。</item>
/// <item>行内标记只保留发布流程会产出的四种:<c>**加粗**</c>、<c>`代码`</c>、<c>[文本](链接)</c>,
/// 其余字符原样保留(含中文全角标点与 <c>&lt;版本&gt;</c> 这类尖括号占位)。</item>
/// </list>
/// </summary>
public static partial class ReleaseNotesParser
{
    /// <summary>changelog 约定的小节标题前缀(中英分隔标题就长这样)。</summary>
    private const string EnglishHeadingPattern = @"^##\s*\[?en";

    /// <summary>
    /// 解析 Release 正文。
    /// </summary>
    /// <param name="body">Release 正文(可能为空、可能是纯中文、可能是中英双语)。</param>
    /// <param name="language">
    /// 当前界面语言("zh-Hans" / "en-US",其余一律按中文处理)。决定哪一份是
    /// <see cref="ReleaseNotes.Primary"/>;该语言缺失时自动回退另一份并置位
    /// <see cref="ReleaseNotes.IsFallbackToPrimary"/>。
    /// </param>
    public static ReleaseNotes Parse(string? body, string? language)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return ReleaseNotes.Empty;
        }

        var (zhText, enText) = SplitLanguages(body);
        var zh = ParseBody(zhText, "zh");
        var en = ParseBody(enText, "en");
        if (IsEnglish(language))
        {
            return en is not null ? new ReleaseNotes(en, zh, false)
                : zh is not null ? new ReleaseNotes(zh, null, true) : ReleaseNotes.Empty;
        }
        return zh is not null ? new ReleaseNotes(zh, en, false)
            : en is not null ? new ReleaseNotes(en, null, true) : ReleaseNotes.Empty;
    }

    /// <summary>界面语言代码是否为英文。</summary>
    public static bool IsEnglish(string? language) =>
        language is not null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 把正文拆成 (中文部分, 英文部分)。没有英文部分时第二项为 null。
    /// <para>两种分隔形态任一命中即生效,且都要求分隔标题之后确实有内容。</para>
    /// </summary>
    internal static (string? Zh, string? En) SplitLanguages(string body)
    {
        var lines = NormalizeLines(body);

        // 形态 A:changelog 的双语标记(CI 抽取时会去掉,但手工粘贴/旧版本可能带)
        int enOpen = -1, enClose = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (enOpen < 0 && IsEnglishMarker(lines[i], closing: false))
            {
                enOpen = i;
            }
            else if (enOpen >= 0 && IsEnglishMarker(lines[i], closing: true))
            {
                enClose = i;
                break;
            }
        }
        if (enOpen >= 0)
        {
            var zhPart = JoinLines(lines, 0, enOpen);
            var enPart = JoinLines(lines, enOpen + 1, enClose < 0 ? lines.Count : enClose);
            return (EmptyToNull(zhPart), EmptyToNull(enPart));
        }

        // 形态 B:发布流程在中文与英文之间插入的 `---` + `## English`
        for (var i = 0; i < lines.Count; i++)
        {
            if (!IsRule(lines[i]))
            {
                continue;
            }
            // 允许分隔线与标题之间留空行,最多跨 3 行
            for (var j = i + 1; j < lines.Count && j <= i + 3; j++)
            {
                if (string.IsNullOrWhiteSpace(lines[j]))
                {
                    continue;
                }
                if (!IsEnglishSectionHeading(lines[j]))
                {
                    break;
                }
                var enRest = FirstNonEmpty(lines, j + 1);
                if (enRest < 0)
                {
                    break; // 只有标题没有正文:当作中文正文里的普通分隔线
                }
                return (EmptyToNull(JoinLines(lines, 0, i)), EmptyToNull(JoinLines(lines, j + 1, lines.Count)));
            }
        }

        return (EmptyToNull(string.Join('\n', lines)), null);
    }

    /// <summary>解析一份(单一语言的)正文;没有任何分组/条目时返回 null。</summary>
    internal static ReleaseNotesBody? ParseBody(string? text, string language)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var groups = new List<ReleaseNotesGroup>();
        var currentTitle = "";
        var currentItems = new List<ReleaseNoteItem>();
        var fenced = false;

        void Flush()
        {
            if (currentItems.Count == 0 && currentTitle.Length == 0)
            {
                return;
            }
            groups.Add(new ReleaseNotesGroup(currentTitle, currentItems.ToArray()));
            currentItems.Clear();
        }

        foreach (var raw in NormalizeLines(text))
        {
            var line = raw.TrimEnd();
            if (IsFence(line))
            {
                // 围栏代码块在更新说明里没有语义(发布流程不产出),整块跳过,
                // 免得把 ``` 本身渲染成一条条目。
                fenced = !fenced;
                continue;
            }
            if (fenced || string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            // 注释、分隔线、语言标题一律不进正文
            if (IsComment(line) || IsRule(line) || IsEnglishSectionHeading(line) || IsSubHeading(line))
            {
                continue;
            }
            if (TryHeading(line, out var heading))
            {
                Flush();
                currentTitle = NormalizeGroupTitle(heading, language);
                continue;
            }
            if (TryBullet(line, out var bulletText, out var indent))
            {
                currentItems.Add(BuildItem(bulletText, indent));
                continue;
            }
            // 组前说明行/续行:并入当前分组作为一条无标记条目(缩进 0),
            // 这样即使发布方写了整段文字也不会被静默丢弃。
            currentItems.Add(BuildItem(line.Trim(), 0));
        }
        Flush();

        // 丢掉空分组(只有标题没有条目),它们只会渲染出一个孤零零的标题
        groups.RemoveAll(g => g.Items.Count == 0);
        return groups.Count == 0 ? null : new ReleaseNotesBody(groups, language);
    }

    /// <summary>把一个分组标题按语言归一(<c>Added</c> → 中文侧「新增」)。</summary>
    internal static string NormalizeGroupTitle(string title, string language)
    {
        var trimmed = title.Trim();
        if (trimmed.Length == 0)
        {
            return "";
        }
        if (IsEnglish(language))
        {
            return trimmed;
        }
        return trimmed.ToLowerInvariant() switch
        {
            "added" => "新增",
            "changed" => "变更",
            "deprecated" => "渐弃",
            "removed" => "移除",
            "fixed" => "修复",
            "security" => "安全",
            _ => trimmed,
        };
    }

    /// <summary>
    /// 把一条条目的行内文本拆成片段。识别顺序很关键:先剥链接(否则链接地址里的
    /// 下划线/星号会被当成标记),再处理粗体与行内代码;都不匹配的字符原样累积。
    /// </summary>
    internal static IReadOnlyList<ReleaseNoteSegment> BuildSegments(string text)
    {
        var segments = new List<ReleaseNoteSegment>();
        var pending = new StringBuilder();

        void FlushPlain()
        {
            if (pending.Length == 0)
            {
                return;
            }
            segments.Add(new ReleaseNoteSegment(pending.ToString(), false, false));
            pending.Clear();
        }

        var i = 0;
        while (i < text.Length)
        {
            // 行内代码:`…`(反引号内不再解析其它标记)
            if (text[i] == '`')
            {
                var close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    FlushPlain();
                    segments.Add(new ReleaseNoteSegment(text[(i + 1)..close], false, true));
                    i = close + 1;
                    continue;
                }
            }

            // 加粗:**…**
            if (text[i] == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var close = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    FlushPlain();
                    // 粗体内部仍可能有行内代码(如 **`AtomicFile` 已统一落盘**),
                    // 递归拆一次,渲染出来才不会带反引号
                    foreach (var inner in BuildSegments(text[(i + 2)..close]))
                    {
                        segments.Add(new ReleaseNoteSegment(inner.Text, true, inner.Code, inner.LinkUrl));
                    }
                    i = close + 2;
                    continue;
                }
            }

            // 链接:[文本](http…) 或裸自动链接 <http…>
            if (text[i] == '[')
            {
                var closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    var closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket)
                    {
                        var label = text[(i + 1)..closeBracket];
                        var url = text[(closeBracket + 2)..closeParen].Trim();
                        if (url.Contains("://", StringComparison.Ordinal))
                        {
                            FlushPlain();
                            segments.Add(new ReleaseNoteSegment(label, false, false, url));
                            i = closeParen + 1;
                            continue;
                        }
                    }
                }
            }
            if (text[i] == '<')
            {
                var close = text.IndexOf('>', i + 1);
                if (close > i)
                {
                    var inner = text[(i + 1)..close];
                    if (inner.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        || inner.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    {
                        FlushPlain();
                        segments.Add(new ReleaseNoteSegment(inner, false, false, inner));
                        i = close + 1;
                        continue;
                    }
                }
            }

            pending.Append(text[i]);
            i++;
        }
        FlushPlain();

        // 全是空白时给一条空片段,避免调用方渲染出零高度的空行
        return segments.Count == 0 ? [new ReleaseNoteSegment("", false, false)] : segments;
    }

    /// <summary>由条目原文构造结构化条目(纯文本 + 片段 + 缩进)。</summary>
    private static ReleaseNoteItem BuildItem(string text, int indent)
    {
        var segments = BuildSegments(text);
        var plain = new StringBuilder(text.Length);
        foreach (var segment in segments)
        {
            plain.Append(segment.Text);
        }
        return new ReleaseNoteItem(plain.ToString(), segments, indent);
    }

    // ---------- 行级判定 ----------

    private static bool TryHeading(string line, out string title)
    {
        var match = HeadingPattern().Match(line);
        if (match.Success)
        {
            title = match.Groups["title"].Value.Trim();
            return true;
        }
        title = "";
        return false;
    }

    /// <summary>是否为一个条目行;返回去掉标记后的条目文本与缩进层级(0/1)。</summary>
    private static bool TryBullet(string line, out string text, out int indent)
    {
        var match = BulletPattern().Match(line);
        if (match.Success)
        {
            indent = match.Groups["pad"].Value.Length > 0 ? 1 : 0;
            text = match.Groups["text"].Value.Trim();
            return text.Length > 0;
        }
        text = "";
        indent = 0;
        return false;
    }

    /// <summary>英文侧的小节标题(<c>## [English]</c> / <c>## English</c> / <c>### English</c>)。</summary>
    internal static bool IsEnglishSectionHeading(string line)
    {
        var match = HeadingPattern().Match(line);
        if (!match.Success)
        {
            return false;
        }
        var title = match.Groups["title"].Value.Trim().Trim('[', ']').Trim();
        return title.Equals("English", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSubHeading(string line) =>
        line.StartsWith("#### ", StringComparison.Ordinal);

    private static bool IsRule(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < 3)
        {
            return false;
        }
        foreach (var c in trimmed)
        {
            if (c != '-' && c != '*' && c != '_')
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsComment(string line) =>
        line.TrimStart().StartsWith("<!--", StringComparison.Ordinal);

    private static bool IsFence(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("```", StringComparison.Ordinal)
               || trimmed.StartsWith("~~~", StringComparison.Ordinal);
    }

    private static bool IsEnglishMarker(string line, bool closing)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith("<!--", StringComparison.Ordinal)
            || !trimmed.EndsWith("-->", StringComparison.Ordinal))
        {
            return false;
        }
        var inner = trimmed[4..^3].Trim();
        return closing
            ? inner.Equals("/en", StringComparison.OrdinalIgnoreCase)
            : inner.Equals("en", StringComparison.OrdinalIgnoreCase);
    }

    // ---------- 文本工具 ----------

    private static List<string> NormalizeLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
        return [.. lines];
    }

    private static string JoinLines(List<string> lines, int from, int toExclusive)
    {
        if (from >= toExclusive || from >= lines.Count)
        {
            return "";
        }
        var end = Math.Min(toExclusive, lines.Count);
        return string.Join('\n', lines.GetRange(from, end - from));
    }

    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static int FirstNonEmpty(List<string> lines, int from)
    {
        for (var i = Math.Max(0, from); i < lines.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]))
            {
                return i;
            }
        }
        return -1;
    }

    // 分组标题:`### Added`(最多 3 个 #,`####` 视为子标题丢弃)
    [GeneratedRegex(@"^(?<hashes>#{1,3})\s+(?<title>.+?)\s*$")]
    private static partial Regex HeadingPattern();

    // 条目行:可带 1 层缩进的 `- 文本` / `* 文本` / `1. 文本`
    [GeneratedRegex(@"^(?<pad>\s*)(?:[-*+]|\d{1,3}\.)\s+(?<text>.*)$")]
    private static partial Regex BulletPattern();
}

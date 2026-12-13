using McKuro.Core.Services.Update;

namespace McKuro.Tests;

/// <summary>
/// 更新说明(Release 正文)解析与语言选择的回归测试。
/// <para>
/// 背景:检查更新只把「有新版本」告诉用户,正文里本版改了什么完全没露面 —— 而 GitHub Release
/// 正文其实<b>就是</b>本版 CHANGELOG(见 <c>.github/actions/sync-release-notes</c>),
/// 双语版还会在中英之间插入 <c>---</c> + <c>## English</c>。这组测试钉住三件事:
/// ① Markdown 不会以原样漏到界面上(<c>### Added</c> / 反引号 / 星号);
/// ② 中文界面拿中文、英文界面拿英文,缺失时回退但<b>如实标记</b>;
/// ③ HTML 回退通道(拿不到 Release 正文)也能从 <c>releases.atom</c> 补齐同样的内容。
/// </para>
/// </summary>
public class ReleaseNotesTests
{
    /// <summary>与真实 Release 正文同构的样本:中文四组 + <c>---</c> + <c>## English</c> + 英文一组。</summary>
    private const string BilingualBody = """
        ### Added

        - **新增独立的崩溃报告链路**：`WriteCrash` 为每次未处理异常单独落一份报告
        - **新增 Windows 原生崩溃捕获**：以 `SetUnhandledExceptionFilter` 接管原生异常

        ### Fixed

        - **修复图表画刷的跨线程访问崩溃**：改用 `Immutable*` 变体

        ---

        ## English

        ### Added

        - **New dedicated crash-report pipeline**: `WriteCrash` writes one report per exception
        - **Windows native crash capture**: installs a `SetUnhandledExceptionFilter` hook

        ### Fixed

        - **Fixed a cross-thread crash from the chart's cached brushes**: now uses `Immutable*` variants
        """;

    // ---------- 基本结构 ----------

    [Fact]
    public void Parse_ReturnsNull_ForEmptyBody()
    {
        Assert.True(ReleaseNotesParser.Parse(null, "zh-Hans").IsEmpty);
        Assert.True(ReleaseNotesParser.Parse("", "zh-Hans").IsEmpty);
        Assert.True(ReleaseNotesParser.Parse("   \n\n ", "zh-Hans").IsEmpty);
        Assert.Same(ReleaseNotes.Empty, ReleaseNotesParser.Parse(null, "zh-Hans"));
    }

    [Fact]
    public void Parse_GroupsItemsUnderHeadings_AndKeepsOrder()
    {
        var notes = ReleaseNotesParser.Parse(BilingualBody, "zh-Hans");
        Assert.False(notes.IsEmpty);
        var body = notes.Primary!;

        Assert.Equal(2, body.Groups.Count);
        Assert.Equal("新增", body.Groups[0].Title);
        Assert.Equal("修复", body.Groups[1].Title);
        Assert.Equal(2, body.Groups[0].Items.Count);
        Assert.Single(body.Groups[1].Items);
        Assert.Equal(3, body.ItemCount);
    }

    /// <summary>分组标题按语言归一:中文侧不出现 <c>### Added</c> 这类英文标记。</summary>
    [Fact]
    public void Parse_Localizes_GroupHeadings_ForChinese()
    {
        const string body = """
            ### Added
            - 甲
            ### Changed
            - 乙
            ### Removed
            - 丙
            ### Fixed
            - 丁
            ### Security
            - 戊
            ### Something else
            - 己
            """;
        var groups = ReleaseNotesParser.Parse(body, "zh-Hans").Primary!.Groups;
        Assert.Equal(["新增", "变更", "移除", "修复", "安全", "Something else"],
            groups.Select(g => g.Title));
    }

    /// <summary>英文侧保留原文分组名(不再二次翻译)。</summary>
    [Fact]
    public void Parse_Keeps_GroupHeadings_ForEnglish()
    {
        var notes = ReleaseNotesParser.Parse(BilingualBody, "en-US");
        Assert.Equal(["Added", "Fixed"], notes.Primary!.Groups.Select(g => g.Title));
    }

    // ---------- 行内标记 ----------

    /// <summary>
    /// 条目的纯文本里不得残留 Markdown 标记 —— 这些字符会被用户原样看到
    /// (历史上把整段正文直接塞进界面的做法就会如此)。
    /// </summary>
    [Fact]
    public void Item_Plain_Text_Has_No_Markdown_Markers()
    {
        var notes = ReleaseNotesParser.Parse(BilingualBody, "zh-Hans");
        foreach (var item in notes.Primary!.Groups.SelectMany(g => g.Items))
        {
            Assert.DoesNotContain("**", item.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("`", item.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("###", item.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Segments_Mark_Bold_And_Code()
    {
        var item = ReleaseNotesParser.Parse(
                "### Added\n- **加粗摘要**：`AtomicFile` 已统一落盘", "zh-Hans")
            .Primary!.Groups[0].Items[0];

        Assert.Equal("加粗摘要：AtomicFile 已统一落盘", item.Text);
        Assert.True(item.Segments[0].Bold);
        Assert.Equal("加粗摘要", item.Segments[0].Text);
        var code = Assert.Single(item.Segments, s => s.Code);
        Assert.Equal("AtomicFile", code.Text);
        Assert.Contains(item.Segments, s => s.IsPlain && s.Text.Contains('：'));
    }

    /// <summary>加粗里嵌行内代码时要拆开:否则反引号会被当成正文渲染出来。</summary>
    [Fact]
    public void Bold_Containing_Code_SplitsIntoSegments()
    {
        var item = ReleaseNotesParser.Parse(
                "### Changed\n- **`AtomicFile` 统一了落盘路径**", "zh-Hans")
            .Primary!.Groups[0].Items[0];

        var code = Assert.Single(item.Segments, s => s.Code);
        Assert.Equal("AtomicFile", code.Text);
        Assert.True(code.Bold, "代码片段在加粗范围内,应同时标记为加粗");
        Assert.Equal("AtomicFile 统一了落盘路径", item.Text);
    }

    [Fact]
    public void Segments_Mark_Links_And_Keep_Label()
    {
        var item = ReleaseNotesParser.Parse(
                "### Fixed\n- 详见 [发布页](https://github.com/o/r/releases/tag/v1.0.0) 与 <https://example.com/x>",
                "zh-Hans")
            .Primary!.Groups[0].Items[0];

        var links = item.Segments.Where(s => s.LinkUrl is not null).ToList();
        Assert.Equal(2, links.Count);
        Assert.Equal("发布页", links[0].Text);
        Assert.Equal("https://github.com/o/r/releases/tag/v1.0.0", links[0].LinkUrl);
        Assert.Equal("https://example.com/x", links[1].Text);
        Assert.Equal("https://example.com/x", links[1].LinkUrl);
        // 链接地址不得残留在纯文本里(否则界面上会出现一长串 URL)
        Assert.DoesNotContain("https://github.com", item.Text, StringComparison.Ordinal);
    }

    /// <summary>尖括号占位符(<c>&lt;版本&gt;</c>)不能被当成 HTML 吃掉或当成链接。</summary>
    [Fact]
    public void AngleBracket_Placeholders_Survive()
    {
        var item = ReleaseNotesParser.Parse(
                "### Added\n- 小节写在 `## [X.Y.Z] - YYYY-MM-DD` 的位置,占位用 <版本>", "zh-Hans")
            .Primary!.Groups[0].Items[0];
        Assert.Contains("<版本>", item.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(item.Segments, s => s.LinkUrl is not null);
    }

    /// <summary>缩进子条目必须保留从属层级(平铺会丢掉"这几条属于上一条"的关系)。</summary>
    [Fact]
    public void Indented_SubItems_Keep_Their_Level()
    {
        const string body = """
            ### Changed
            - 可删除多余的画质包以回收磁盘,带安全保护:
              - 共享包不可删除
              - 当前唯一可用等级不可删除
              - **游戏运行中不可删除**
            """;
        var items = ReleaseNotesParser.Parse(body, "zh-Hans").Primary!.Groups[0].Items;
        Assert.Equal(4, items.Count);
        Assert.Equal(0, items[0].Indent);
        Assert.All(items.Skip(1), i => Assert.Equal(1, i.Indent));
        Assert.Equal("游戏运行中不可删除", items[3].Text);
    }

    /// <summary>围栏代码块与注释不进正文(它们只会渲染成垃圾行)。</summary>
    [Fact]
    public void FencedCode_And_Comments_AreSkipped()
    {
        const string body = """
            ### Added
            - 真条目
            ```
            ## [1.2.3] - 示例
            - 围栏里的假条目
            ```
            <!-- 发布方备注 -->
            """;
        var items = ReleaseNotesParser.Parse(body, "zh-Hans").Primary!.Groups[0].Items;
        var item = Assert.Single(items);
        Assert.Equal("真条目", item.Text);
    }

    // ---------- 中英拆分 ----------

    [Fact]
    public void ChineseInterface_GetsChineseBody_AndEnglishAsSecondary()
    {
        var notes = ReleaseNotesParser.Parse(BilingualBody, "zh-Hans");
        Assert.Contains("崩溃报告链路", notes.Primary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
        Assert.NotNull(notes.Secondary);
        Assert.Contains("crash-report", notes.Secondary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
        Assert.True(notes.HasBothLanguages);
        Assert.False(notes.IsFallbackToPrimary);
    }

    [Fact]
    public void EnglishInterface_GetsEnglishBody_AndChineseAsSecondary()
    {
        var notes = ReleaseNotesParser.Parse(BilingualBody, "en-US");
        Assert.Contains("crash-report", notes.Primary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
        Assert.NotNull(notes.Secondary);
        Assert.Contains("崩溃报告链路", notes.Secondary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
        Assert.False(notes.IsFallbackToPrimary);
    }

    /// <summary>
    /// 只有中文正文的版本(1.3.8.1 之前的历史版本):英文界面回退中文,
    /// 但必须置位 <see cref="ReleaseNotes.IsFallbackToPrimary"/> ——
    /// 界面据此标注「未提供本语言版本」,而不是假装翻译过。
    /// </summary>
    [Fact]
    public void EnglishInterface_FallsBack_To_Chinese_AndFlagsIt()
    {
        const string chineseOnly = """
            ### Added
            - 只有中文的条目
            """;
        var notes = ReleaseNotesParser.Parse(chineseOnly, "en-US");
        Assert.False(notes.IsEmpty);
        Assert.Equal("只有中文的条目", notes.Primary!.Groups[0].Items[0].Text);
        Assert.True(notes.IsFallbackToPrimary);
        Assert.False(notes.HasBothLanguages);
    }

    /// <summary>
    /// 中文正文自身也会出现 <c>---</c>:只有「分隔线之后紧跟 English 标题且标题后面还有内容」
    /// 才算中英分隔,否则中文正文会被腰斩。
    /// </summary>
    [Fact]
    public void Lone_Rule_In_ChineseBody_DoesNot_Split()
    {
        const string body = """
            ### Fixed
            - 上半部分条目
            ---
            - 下半部分条目
            """;
        var notes = ReleaseNotesParser.Parse(body, "zh-Hans");
        var items = notes.Primary!.Groups[0].Items;
        Assert.Equal(2, items.Count);
        Assert.Null(notes.Secondary);
    }

    /// <summary>英文标题后面没有内容(空块)时不得把中文正文变成英文。</summary>
    [Fact]
    public void Empty_English_Section_DoesNot_Split()
    {
        const string body = """
            ### Fixed
            - 中文条目

            ---

            ## English
            """;
        var notes = ReleaseNotesParser.Parse(body, "zh-Hans");
        Assert.Equal("中文条目", notes.Primary!.Groups[0].Items[0].Text);
        Assert.Null(notes.Secondary);
    }

    /// <summary>changelog 的双语标记(手工粘贴的正文可能带)同样能拆分。</summary>
    [Fact]
    public void Changelog_EnglishMarkers_Also_Split()
    {
        const string body = """
            ### Added
            - 中文条目

            <!--en-->
            ### Added
            - English item
            <!--/en-->
            """;
        var notes = ReleaseNotesParser.Parse(body, "zh-Hans");
        Assert.Equal("中文条目", notes.Primary!.Groups[0].Items[0].Text);
        Assert.Equal("English item", notes.Secondary!.Groups[0].Items[0].Text);
    }

    // ---------- 语言切换 ----------

    /// <summary>切换语言:另一份正文被提为当前正文,两份内容互换且仍可切回。</summary>
    [Fact]
    public void WithPrimaryLanguage_Swaps_Both_Ways()
    {
        var zh = ReleaseNotesParser.Parse(BilingualBody, "zh-Hans");
        Assert.Contains("崩溃报告链路", zh.Primary!.Groups[0].Items[0].Text, StringComparison.Ordinal);

        var en = zh.WithPrimaryLanguage(ReleaseNotesLanguage.Secondary);
        Assert.Contains("crash-report", en.Primary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
        Assert.Contains("崩溃报告链路", en.Secondary!.Groups[0].Items[0].Text, StringComparison.Ordinal);

        // 「切回去」对应的是用户再次点中当前语言所在的按钮:另一份再提上来
        var back = en.WithPrimaryLanguage(ReleaseNotesLanguage.Secondary);
        Assert.Contains("崩溃报告链路", back.Primary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
        Assert.Contains("crash-report", back.Secondary!.Groups[0].Items[0].Text, StringComparison.Ordinal);
    }

    /// <summary>只有一份正文时切换语言是空操作:不能切出一个空区块。</summary>
    [Fact]
    public void WithPrimaryLanguage_IsNoOp_WhenOnlyOneBody()
    {
        var notes = ReleaseNotesParser.Parse("### Added\n- 只有中文", "zh-Hans");
        var switched = notes.WithPrimaryLanguage(ReleaseNotesLanguage.Secondary);
        Assert.Same(notes, switched);
        Assert.False(notes.HasBothLanguages);
    }

    /// <summary>语言代码判定:zh-Hant/其它一律按中文处理(与 LanguageService 的两种语言一致)。</summary>
    [Theory]
    [InlineData("en-US", true)]
    [InlineData("en", true)]
    [InlineData("zh-Hans", false)]
    [InlineData("zh-Hant", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsEnglish_Recognizes_EnglishCodes(string? language, bool expected)
    {
        Assert.Equal(expected, ReleaseNotesParser.IsEnglish(language));
    }

    // ---------- HTML 回退通道(releases.atom) ----------

    /// <summary>与 GitHub 真实 releases.atom 同构的片段(两份条目,第二份是我们要的版本)。</summary>
    private const string AtomFeed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <feed xmlns="http://www.w3.org/2005/Atom">
          <entry>
            <link rel="alternate" type="text/html" href="https://github.com/o/r/releases/tag/v1.0.0"/>
            <title>McKuro v1.0.0</title>
            <content type="html">&lt;h3&gt;Added&lt;/h3&gt;
        &lt;ul&gt;
        &lt;li&gt;&lt;strong&gt;旧版条目&lt;/strong&gt;：旧内容&lt;/li&gt;
        &lt;/ul&gt;</content>
          </entry>
          <entry>
            <link rel="alternate" type="text/html" href="https://github.com/o/r/releases/tag/v2.0.0"/>
            <title>McKuro v2.0.0</title>
            <content type="html">&lt;h3&gt;Added&lt;/h3&gt;
        &lt;ul&gt;
        &lt;li&gt;&lt;strong&gt;新版条目&lt;/strong&gt;：含 &lt;code&gt;AtomicFile&lt;/code&gt; 与 &lt;a href=&quot;https://example.com/x&quot;&gt;链接&lt;/a&gt;&lt;/li&gt;
        &lt;/ul&gt;</content>
          </entry>
        </feed>
        """;

    [Fact]
    public void AtomFeed_Extracts_RequestedRelease()
    {
        var html = ReleaseNotesFeed.ExtractEntryHtml(AtomFeed, "v2.0.0");
        Assert.NotNull(html);
        Assert.Contains("新版条目", html!, StringComparison.Ordinal);
        Assert.DoesNotContain("旧版条目", html, StringComparison.Ordinal);

        // 版本号带不带前导 v 都能命中;找不到返回 null
        Assert.NotNull(ReleaseNotesFeed.ExtractEntryHtml(AtomFeed, "2.0.0"));
        Assert.Null(ReleaseNotesFeed.ExtractEntryHtml(AtomFeed, "v9.9.9"));
        Assert.Null(ReleaseNotesFeed.ExtractEntryHtml("", "v2.0.0"));
    }

    /// <summary>
    /// HTML 反转 Markdown 后再走同一套解析:最终条目里不能残留标签、实体或行内标记。
    /// </summary>
    [Fact]
    public void AtomFeed_HtmlConverted_Then_Parsed_ToCleanItems()
    {
        var html = ReleaseNotesFeed.ExtractEntryHtml(AtomFeed, "v2.0.0");
        var markdown = ReleaseNotesFeed.ToMarkdown(html);
        var item = ReleaseNotesParser.Parse(markdown, "zh-Hans").Primary!.Groups[0].Items[0];

        Assert.Equal("新版条目：含 AtomicFile 与 链接", item.Text);
        Assert.True(item.Segments[0].Bold);
        Assert.Contains(item.Segments, s => s.Code && s.Text == "AtomicFile");
        Assert.Contains(item.Segments, s => s.LinkUrl == "https://example.com/x" && s.Text == "链接");
        Assert.DoesNotContain("&lt;", item.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<strong>", item.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// 英文段落经 HTML 通道同样可选:<c>&lt;hr&gt;</c> + <c>&lt;h2&gt;English&lt;/h2&gt;</c>
    /// 必须被识别成中英分隔(这是 Release 正文里真实的形态)。
    /// </summary>
    [Fact]
    public void AtomFeed_Html_Keeps_Bilingual_Split()
    {
        const string html = """
            <h3>Added</h3>
            <ul><li><strong>中文条目</strong>：说明</li></ul>
            <hr>
            <h2>English</h2>
            <h3>Added</h3>
            <ul><li><strong>English item</strong>: details</li></ul>
            """;
        var markdown = ReleaseNotesFeed.ToMarkdown(html);
        var zh = ReleaseNotesParser.Parse(markdown, "zh-Hans");
        var en = ReleaseNotesParser.Parse(markdown, "en-US");

        Assert.Equal("中文条目：说明", zh.Primary!.Groups[0].Items[0].Text);
        Assert.Equal("English item: details", en.Primary!.Groups[0].Items[0].Text);
    }

    /// <summary>
    /// HTML 里的示例代码必须保留成文字。
    /// <para>
    /// 输入是<b>单层</b>转义后的 HTML(这正是 <see cref="ReleaseNotesFeed.ExtractEntryHtml"/>
    /// 交给 <see cref="ReleaseNotesFeed.ToMarkdown"/> 的形态):正文里写成反引号的
    /// <c>`&lt;code&gt;`</c> 在 HTML 里是 <c>&amp;lt;code&amp;gt;</c>,反转后必须还原成
    /// 用户能看见的 <c>&lt;code&gt;</c>,而不是被当成标签剥掉。
    /// </para>
    /// </summary>
    [Fact]
    public void ToMarkdown_Keeps_EscapedExamples_AsText()
    {
        const string html = "<ul><li>示例: &lt;code&gt; 作为文本出现</li></ul>";
        var markdown = ReleaseNotesFeed.ToMarkdown(html);
        Assert.Contains("<code>", markdown, StringComparison.Ordinal);
        var item = ReleaseNotesParser.Parse(markdown, "zh-Hans").Primary!.Groups[0].Items[0];
        Assert.Equal("示例: <code> 作为文本出现", item.Text);
    }

    [Fact]
    public void ToMarkdown_Handles_EmptyOrNull()
    {
        Assert.Equal("", ReleaseNotesFeed.ToMarkdown(null));
        Assert.Equal("", ReleaseNotesFeed.ToMarkdown("   "));
    }
}

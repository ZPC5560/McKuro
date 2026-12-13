using McKuro.Core.Services.Update;
using McKuro.ViewModels;

namespace McKuro.Tests;

/// <summary>
/// 设置页「更新说明」区块的行为测试:语言选择、回退提示与清空时机。
/// <para>
/// 界面逻辑只是把 VM 的几个属性摆出来,真正会出错的是这四处判断:
/// ① 有可用更新且有正文时才显示;② 双语时能互切且<b>正文真的换了</b>;
/// ③ 当前语言缺正文时如实提示;④ 检查/跳过之后不得把上一版的说明留在界面上。
/// </para>
/// </summary>
public class SettingsUpdateNotesTests : IDisposable
{
    private readonly SettingsViewModel _vm;
    private readonly string _originalLanguage;

    public SettingsUpdateNotesTests()
    {
        InitializeServices();
        _originalLanguage = McKuro.Services.LanguageService.Current;
        _vm = new SettingsViewModel();
    }

    public void Dispose()
    {
        // 语言是进程级静态:不还原会让同进程内其它测试读到本次切过的语言
        McKuro.Services.LanguageService.Load(_originalLanguage);
        McKuro.Core.Services.CoreStrings.CurrentLanguage = McKuro.Services.LanguageService.Current;
    }

    private static void InitializeServices()
    {
        var dataDir = Path.Combine(Path.GetTempPath(), $"mckuro-notes-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dataDir);
        try
        {
            McKuro.Services.AppServices.Initialize(dataDir, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        }
        catch (InvalidOperationException)
        {
            // 已被同进程内其它测试初始化:复用即可
        }
        if (McKuro.Services.LanguageService.Get("Update.Notes.Title") == "Update.Notes.Title")
        {
            McKuro.Services.LanguageService.Load("zh-Hans");
        }
        McKuro.Core.Services.CoreStrings.CurrentLanguage = McKuro.Services.LanguageService.Current;
    }

    private const string Bilingual = """
        ### Added
        - **中文条目**：中文说明

        ---

        ## English

        ### Added
        - **English item**: english detail
        """;

    private const string ChineseOnly = """
        ### Added
        - **只有中文的条目**：说明
        """;

    /// <summary>模拟一次「检查到新版本」:正文与可用状态按检查链路的写法填进去。</summary>
    private void ShowNotes(string body, string version = "1.3.8.9", string language = "zh-Hans")
    {
        var notes = ReleaseNotesParser.Parse(body, language);
        _vm.AppUpdateAvailable = true;
        _vm.ApplyReleaseNotes(notes, version);
    }

    private static string FirstItemText(ReleaseNotes? notes) =>
        notes?.Primary!.Groups[0].Items[0].Text ?? "";

    /// <summary>没有可用更新或没有正文时,区块必须整块隐藏(不能留一条空标题)。</summary>
    [Fact]
    public void NotesBlock_Hidden_WhenNoBodyOrNoUpdate()
    {
        Assert.False(_vm.AppUpdateNotesVisible);

        _vm.ApplyReleaseNotes(ReleaseNotesParser.Parse(Bilingual, "zh-Hans"), "1.3.8.9");
        Assert.False(_vm.AppUpdateNotesVisible); // 还没有可用更新

        _vm.AppUpdateAvailable = true;
        Assert.True(_vm.AppUpdateNotesVisible);

        _vm.AppUpdateAvailable = false;
        Assert.False(_vm.AppUpdateNotesVisible);
    }

    /// <summary>发布方没写正文时,区块隐藏且不留空标题。</summary>
    [Fact]
    public void EmptyNotes_Leave_BlockHidden_WithNoTitle()
    {
        _vm.AppUpdateAvailable = true;
        _vm.ApplyReleaseNotes(ReleaseNotes.Empty, "1.3.8.9");

        Assert.Null(_vm.AppUpdateNotes);
        Assert.False(_vm.AppUpdateNotesVisible);
        Assert.Equal("", _vm.AppUpdateNotesTitle);
    }

    /// <summary>双语版本可以看到语言切换;单语版本看不到。</summary>
    [Fact]
    public void LanguageSwitch_OnlyOffered_WhenBothLanguagesExist()
    {
        ShowNotes(Bilingual);
        Assert.True(_vm.AppUpdateNotesCanSwitchLanguage);
        Assert.True(_vm.AppUpdateNotesChineseSelected);
        Assert.False(_vm.AppUpdateNotesEnglishSelected);

        ShowNotes(ChineseOnly);
        Assert.False(_vm.AppUpdateNotesCanSwitchLanguage);
    }

    /// <summary>
    /// 手动切到另一份正文:<b>正文本身</b>必须真的换成英文,而不仅是按钮选中态变化。
    /// </summary>
    [Fact]
    public void Switching_Language_Actually_Swaps_Body()
    {
        ShowNotes(Bilingual);
        Assert.Contains("中文条目", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);

        _vm.ShowUpdateNotesInSecondLanguageCommand.Execute(null);
        Assert.Contains("English item", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);
        Assert.True(_vm.AppUpdateNotesEnglishSelected);
        Assert.False(_vm.AppUpdateNotesChineseSelected);

        _vm.ShowUpdateNotesInFirstLanguageCommand.Execute(null);
        Assert.Contains("中文条目", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);
        Assert.True(_vm.AppUpdateNotesChineseSelected);
    }

    [Fact]
    public void EnglishFirst_UsesActualLanguageForButtonsAndResetsOnNewVersion()
    {
        ShowNotes(Bilingual, language: "en-US");
        Assert.True(_vm.AppUpdateNotesEnglishSelected);
        Assert.False(_vm.AppUpdateNotesChineseSelected);
        Assert.Contains("English item", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);

        _vm.ShowUpdateNotesInFirstLanguageCommand.Execute(null);
        Assert.True(_vm.AppUpdateNotesChineseSelected);
        Assert.False(_vm.AppUpdateNotesEnglishSelected);
        Assert.Contains("中文条目", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);

        var changed = new List<string?>();
        _vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        ShowNotes(Bilingual, "1.3.9.0", "en-US");
        Assert.True(_vm.AppUpdateNotesEnglishSelected);
        Assert.Contains(nameof(SettingsViewModel.AppUpdateNotesEnglishSelected), changed);
        Assert.Contains(nameof(SettingsViewModel.AppUpdateNotesChineseSelected), changed);
        Assert.Contains("English item", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en-US", false)]
    [InlineData("zh-Hans", true)]
    public void EnglishOnly_FallbackReflectsRequestedLanguage(string language, bool fallback)
    {
        ShowNotes("<!--en-->\n### Added\n- English item\n<!--/en-->", language: language);
        Assert.True(_vm.AppUpdateNotesEnglishSelected);
        Assert.False(_vm.AppUpdateNotesCanSwitchLanguage);
        Assert.Equal(fallback, _vm.AppUpdateNotesFallbackVisible);
        Assert.Contains("English item", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);
    }

    /// <summary>只有一份正文时点另一个语言按钮是空操作(不能切出空白正文)。</summary>
    [Fact]
    public void Switching_To_Missing_Language_IsNoOp()
    {
        ShowNotes(ChineseOnly);
        _vm.ShowUpdateNotesInSecondLanguageCommand.Execute(null);
        Assert.True(_vm.AppUpdateNotesChineseSelected);
        Assert.Contains("只有中文的条目", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);
    }

    /// <summary>
    /// 界面语言为英文但该版只有中文时:显示中文正文 + 如实提示「未提供本语言版本」,
    /// 而不是把中文当成英文展示。
    /// </summary>
    [Fact]
    public void FallbackNotice_Shown_WhenLanguageMissing()
    {
        ShowNotes(ChineseOnly, language: "en-US");

        Assert.True(_vm.AppUpdateNotes?.IsFallbackToPrimary);
        Assert.True(_vm.AppUpdateNotesFallbackVisible);
        Assert.False(string.IsNullOrWhiteSpace(_vm.AppUpdateNotesFallbackText));
    }

    /// <summary>双语版本不显示回退提示(避免误导成"没有本语言版本")。</summary>
    [Fact]
    public void FallbackNotice_Hidden_WhenBothLanguagesExist()
    {
        ShowNotes(Bilingual);
        Assert.False(_vm.AppUpdateNotesFallbackVisible);
        Assert.Equal("", _vm.AppUpdateNotesFallbackText);
    }

    /// <summary>切到另一版更新说明时,语言选择要复位(不能把上一版的选择带到新版)。</summary>
    [Fact]
    public void LanguageSelection_Resets_OnNewNotes()
    {
        ShowNotes(Bilingual);
        _vm.ShowUpdateNotesInSecondLanguageCommand.Execute(null);
        Assert.True(_vm.AppUpdateNotesEnglishSelected);

        ShowNotes(Bilingual, "1.3.9.0");
        Assert.True(_vm.AppUpdateNotesChineseSelected);
        Assert.Contains("中文条目", FirstItemText(_vm.AppUpdateNotes), StringComparison.Ordinal);
    }

    /// <summary>标题带版本号,并且没有发布页地址时不显示「在浏览器中查看」。</summary>
    [Fact]
    public void Title_Carries_Version_And_ReleasePageHiddenWithoutUrl()
    {
        ShowNotes(Bilingual, "1.3.8.9");

        Assert.Contains("1.3.8.9", _vm.AppUpdateNotesTitle, StringComparison.Ordinal);
        Assert.False(_vm.AppUpdateNotesHasReleaseUrl);
        Assert.False(string.IsNullOrWhiteSpace(_vm.UpdateNotesOpenPageText));
    }
}

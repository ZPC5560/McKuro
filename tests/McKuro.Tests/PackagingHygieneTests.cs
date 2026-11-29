using System.Xml.Linq;

namespace McKuro.Tests;

/// <summary>
/// 打包瘦身与跨平台载荷清理的静态回归守卫。
/// <para>
/// 约束对象:
/// 1) CI 发布流水线(<c>.github/workflows/build-and-test.yml</c>)不得把调试符号(<c>*.pdb</c>/<c>*.lib</c>/<c>*.dbg</c>/<c>*.dSYM</c>)、
///    运行期日志(<c>logs\</c>)或 Windows 专属差分工具(<c>HpatchzResource</c>)打进分发包;
/// 2) Linux/macOS 打包脚本持续清理调试符号与 Windows 专属载荷并保持 LF 换行;
/// 3) <c>McKuro.csproj</c> 对跨平台原生/托管载荷按目标平台/RID 条件拷贝,同时保留 Live2D 许可声明(<c>NOTICE.txt</c>)。
/// </para>
/// </summary>
public sealed class PackagingHygieneTests
{
    private static string RepositoryRoot()
    {
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 8 && dir is not null; i++)
        {
            if (Directory.Exists(Path.Combine(dir, "src", "McKuro")))
            {
                return dir;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new DirectoryNotFoundException("未能定位仓库根(src/McKuro 所在目录)");
    }

    private static string Source(string relative)
        => File.ReadAllText(Path.Combine(RepositoryRoot(), relative.Replace('/', Path.DirectorySeparatorChar)));

    private static string ExtractJobSection(string yaml, string jobKey)
    {
        var marker = $"\n  {jobKey}:";
        var start = yaml.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"工作流中未找到 job `{jobKey}`");

        // 下一个同级(2 空格缩进)job 键起始处即为本 job 末尾
        var searchFrom = start + marker.Length;
        var lines = yaml[searchFrom..].Split('\n');
        var endOffset = yaml.Length;
        var consumed = searchFrom;
        for (var i = 1; i < lines.Length; i++)
        {
            consumed += lines[i - 1].Length + 1;
            var line = lines[i];
            if (line.Length > 2 && line[0] == ' ' && line[1] == ' ' && char.IsLetter(line[2]) && line.TrimEnd().EndsWith(':'))
            {
                endOffset = consumed;
                break;
            }
        }
        return yaml[start..endOffset];
    }

    private static string EffectiveCondition(XElement element)
    {
        var parts = new List<string>();
        for (var cur = element; cur is not null; cur = cur.Parent)
        {
            var cond = (string?)cur.Attribute("Condition");
            if (!string.IsNullOrWhiteSpace(cond))
            {
                parts.Add(cond);
            }
        }
        return string.Join(" && ", parts);
    }

    private static IReadOnlyList<XElement> NoneItems(XDocument csproj)
        => csproj.Descendants("None").ToList();

    [Fact]
    public void PublishWin_在上传Artifact与打Zip前清理调试符号静态库与日志()
    {
        var workflow = Source(".github/workflows/build-and-test.yml");
        var job = ExtractJobSection(workflow, "publish-win");

        var publishIdx = job.IndexOf("name: Publish (AOT, self-contained)", StringComparison.Ordinal);
        var uploadIdx = job.IndexOf("name: Upload artifact", StringComparison.Ordinal);
        var zipIdx = job.IndexOf("name: Attach zip to release", StringComparison.Ordinal);

        Assert.True(publishIdx >= 0 && uploadIdx > publishIdx && zipIdx > uploadIdx,
            "publish-win 步骤顺序异常");

        var betweenPublishAndUpload = job[publishIdx..uploadIdx];
        Assert.Contains("*.pdb", betweenPublishAndUpload);
        Assert.Contains("*.lib", betweenPublishAndUpload);
        Assert.Contains("\"logs\"", betweenPublishAndUpload);
    }

    [Fact]
    public void PublishMacOS_打包裸Zip时排除调试符号与Windows差分工具()
    {
        var workflow = Source(".github/workflows/build-and-test.yml");
        var job = ExtractJobSection(workflow, "publish-macos");

        var zipStepStart = job.IndexOf("name: Zip & attach to release", StringComparison.Ordinal);
        var appStepStart = job.IndexOf("name: Build .app bundle & attach to release", StringComparison.Ordinal);
        Assert.True(zipStepStart >= 0 && appStepStart > zipStepStart, "publish-macos 打包步骤结构异常");

        var zipStep = job[zipStepStart..appStepStart];
        Assert.Contains(" -x ", zipStep);
        Assert.Contains("*.pdb", zipStep);
        Assert.Contains("*.dSYM", zipStep);
        Assert.Contains("HpatchzResource", zipStep);
    }

    [Fact]
    public void PublishLinux_打包TarGz时排除调试符号与Windows差分工具()
    {
        var workflow = Source(".github/workflows/build-and-test.yml");
        var job = ExtractJobSection(workflow, "publish-linux");

        var tarStepStart = job.IndexOf("name: Tar & attach to release", StringComparison.Ordinal);
        var rpmStepStart = job.IndexOf("name: Install rpm tooling", StringComparison.Ordinal);
        Assert.True(tarStepStart >= 0 && rpmStepStart > tarStepStart, "publish-linux 打包步骤结构异常");

        var tarStep = job[tarStepStart..rpmStepStart];
        Assert.Contains("--exclude='*.pdb'", tarStep);
        Assert.Contains("--exclude='*.dbg'", tarStep);
        Assert.Contains("--exclude='*.dSYM'", tarStep);
        Assert.Contains("--exclude='HpatchzResource'", tarStep);
    }

    [Fact]
    public void Linux打包脚本清理PdbDbgDsym与HpatchzResource且保持LF()
    {
        var script = Source("packaging/make-linux-packages.sh");

        Assert.DoesNotContain("\r", script);
        Assert.Contains("-name '*.pdb' -delete", script);
        Assert.Contains("-name '*.dbg' -delete", script);
        Assert.Contains("McKuro.dSYM", script);
        Assert.Contains("Assets/HpatchzResource", script);
    }

    [Fact]
    public void MacOS打包脚本清理PdbDsym与HpatchzResource且保持LF()
    {
        var script = Source("packaging/make-mac-app.sh");

        Assert.DoesNotContain("\r", script);
        Assert.Contains("-name '*.pdb' -delete", script);
        Assert.Contains("McKuro.dSYM", script);
        Assert.Contains("Assets/HpatchzResource", script);
    }

    [Fact]
    public void Csproj_WebView2托管包装器仅在无RID的WindowsJIT构建时拷贝()
    {
        var doc = XDocument.Parse(Source("src/McKuro/McKuro.csproj"));
        var webViewCore = NoneItems(doc).SingleOrDefault(e =>
            ((string?)e.Attribute("Include"))?.EndsWith("Microsoft.Web.WebView2.Core.dll", StringComparison.OrdinalIgnoreCase) == true);

        Assert.NotNull(webViewCore);
        var cond = EffectiveCondition(webViewCore!);
        Assert.Contains("'$(RuntimeIdentifier)' == ''", cond);
        Assert.Contains("'$(OS)' == 'Windows_NT'", cond);
        Assert.DoesNotContain("win-x64", cond);
        Assert.DoesNotContain("win-arm64", cond);
    }

    [Fact]
    public void Csproj_HpatchzResource仅在Windows构建时拷贝()
    {
        var doc = XDocument.Parse(Source("src/McKuro/McKuro.csproj"));
        var hpatchItems = NoneItems(doc).Where(e =>
            ((string?)e.Attribute("Include"))?.StartsWith(@"Assets\HpatchzResource\", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();

        Assert.True(hpatchItems.Count >= 3, "应包含 hpatchz.exe、NOTICE.txt、LICENSE.txt");
        foreach (var item in hpatchItems)
        {
            var cond = EffectiveCondition(item);
            Assert.Contains("win-x64", cond);
            Assert.Contains("win-arm64", cond);
            Assert.Contains("Windows_NT", cond);
            Assert.DoesNotContain("linux", cond, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("osx", cond, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Csproj_Live2D原生核心库按平台条件拷贝且许可声明始终保留()
    {
        var doc = XDocument.Parse(Source("src/McKuro/McKuro.csproj"));
        var items = NoneItems(doc);

        var winCore = items.SingleOrDefault(e =>
            string.Equals((string?)e.Attribute("Include"), @"Assets\live2d\Live2DCubismCore.dll", StringComparison.OrdinalIgnoreCase));
        var linuxCore = items.SingleOrDefault(e =>
            string.Equals((string?)e.Attribute("Include"), @"Assets\live2d\libLive2DCubismCore.so", StringComparison.OrdinalIgnoreCase));
        var macCore = items.SingleOrDefault(e =>
            string.Equals((string?)e.Attribute("Include"), @"Assets\live2d\libLive2DCubismCore.dylib", StringComparison.OrdinalIgnoreCase));
        var notice = items.SingleOrDefault(e =>
            string.Equals((string?)e.Attribute("Include"), @"Assets\live2d\NOTICE.txt", StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(winCore);
        Assert.NotNull(linuxCore);
        Assert.NotNull(macCore);
        Assert.NotNull(notice);

        var winCond = EffectiveCondition(winCore!);
        Assert.Contains("win-x64", winCond);
        Assert.Contains("Windows_NT", winCond);
        Assert.DoesNotContain("linux", winCond, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("osx", winCond, StringComparison.OrdinalIgnoreCase);

        var linuxCond = EffectiveCondition(linuxCore!);
        Assert.Contains("linux-x64", linuxCond);
        Assert.Contains("Linux", linuxCond);
        Assert.DoesNotContain("win-", linuxCond, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("osx", linuxCond, StringComparison.OrdinalIgnoreCase);

        var macCond = EffectiveCondition(macCore!);
        Assert.Contains("osx-arm64", macCond);
        Assert.Contains("osx-x64", macCond);
        Assert.Contains("OSX", macCond);
        Assert.DoesNotContain("win-", macCond, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("linux", macCond, StringComparison.OrdinalIgnoreCase);

        // Cubism Core 授权协议要求许可声明必须无条件随包分发
        Assert.Equal("PreserveNewest", (string?)notice!.Attribute("CopyToOutputDirectory"));
        Assert.True(string.IsNullOrEmpty(EffectiveCondition(notice)),
            "Assets\\live2d\\NOTICE.txt 不得附加平台 Condition,必须始终随包分发");
    }
}

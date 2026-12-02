using System.Xml.Linq;

namespace McKuro.Tests;

/// <summary>
/// 打包瘦身、跨平台载荷清理、CI 门禁与依赖基线的静态回归守卫。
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

    private static string StripYamlComments(string yaml)
        => string.Join('\n', yaml.Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

    [Fact]
    public void BuildTest_具备并发控制与双平台构建矩阵()
    {
        var workflow = Source(".github/workflows/build-and-test.yml");
        Assert.Contains("concurrency:", workflow);
        Assert.Contains("group: ci-${{ github.ref }}", workflow);
        Assert.Contains("cancel-in-progress: true", workflow);

        var job = ExtractJobSection(workflow, "build-test");
        Assert.Contains("os: [ubuntu-latest, windows-latest]", job);
        Assert.Contains("fail-fast: false", job);
        Assert.Contains("dotnet test McKuro.slnx", job);
    }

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
    public void PublishMacOS_已移除Zip压缩包仅上传Dmg()
    {
        var workflow = Source(".github/workflows/build-and-test.yml");
        var job = StripYamlComments(ExtractJobSection(workflow, "publish-macos"));

        Assert.DoesNotContain("Zip & attach to release", job);
        Assert.DoesNotContain(".app.zip", job);
        Assert.DoesNotContain("McKuro-${{ matrix.rid }}-$ver.zip", job);
        Assert.Contains("Build .app bundle & attach to release", job);
        Assert.Contains(".dmg", job);
    }

    [Fact]
    public void PublishLinux_已移除TarGz压缩包仅上传DebRpm并带Glibc检查()
    {
        var workflow = Source(".github/workflows/build-and-test.yml");
        var job = StripYamlComments(ExtractJobSection(workflow, "publish-linux"));

        Assert.DoesNotContain("Tar & attach to release", job);
        Assert.DoesNotContain(".tar.gz", job);
        Assert.Contains("tools/check-linux-glibc.sh", job);
        Assert.Contains("Build deb/rpm & attach to release", job);
        Assert.Contains(".deb", job);
        Assert.Contains(".rpm", job);
    }

    [Fact]
    public void Setup_包含InnoSetup静默安装与卸载冒烟测试()
    {
        var workflow = Source(".github/workflows/build-and-test.yml");
        var job = ExtractJobSection(workflow, "setup");

        Assert.Contains("Smoke test installer", job);
        Assert.Contains("Start-Process", job);
        Assert.Contains("/VERYSILENT", job);
        Assert.Contains("McKuro.exe", job);
        Assert.Contains("unins000.exe", job);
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
    public void MacOS打包脚本仅产出Dmg且清理调试符号并保持LF()
    {
        var script = Source("packaging/make-mac-app.sh");

        Assert.DoesNotContain("\r", script);
        Assert.DoesNotContain("zip -qry", script);
        Assert.Contains("-name '*.pdb' -delete", script);
        Assert.Contains("McKuro.dSYM", script);
        Assert.Contains("Assets/HpatchzResource", script);
        Assert.Contains("hdiutil create", script);
    }

    [Fact]
    public void Glibc检查与签名脚本均保持LF换行()
    {
        Assert.DoesNotContain("\r", Source("tools/check-linux-glibc.sh"));
        Assert.DoesNotContain("\r", Source("tools/make-update-key.sh"));
        Assert.DoesNotContain("\r", Source("tools/make-update-manifest.py"));
    }

    [Fact]
    public void Cpm_Sqlite锁定10_0_10避免LinuxGlibc234破坏()
    {
        var doc = XDocument.Parse(Source("Directory.Packages.props"));
        var sqlite = doc.Descendants("PackageVersion").SingleOrDefault(e =>
            string.Equals((string?)e.Attribute("Include"), "Microsoft.Data.Sqlite", StringComparison.Ordinal));

        Assert.NotNull(sqlite);
        Assert.Equal("10.0.10", (string?)sqlite!.Attribute("Version"));
    }

    [Fact]
    public void Csproj_Aot体积裁剪与GcConserveMemory已配置()
    {
        var doc = XDocument.Parse(Source("src/McKuro/McKuro.csproj"));
        Assert.Contains(doc.Descendants("OptimizationPreference"), e => e.Value == "Size");
        Assert.Contains(doc.Descendants("IlcFoldIdenticalMethodBodies"), e => e.Value == "true");
        Assert.Contains(doc.Descendants("EventSourceSupport"), e => e.Value == "false");
        Assert.Contains(doc.Descendants("RuntimeHostConfigurationOption"),
            e => (string?)e.Attribute("Include") == "System.GC.ConserveMemory" && (string?)e.Attribute("Value") == "5");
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

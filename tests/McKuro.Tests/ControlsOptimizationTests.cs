using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia.Media;
using Avalonia.Styling;
using McKuro.Controls;

namespace McKuro.Tests;

/// <summary>
/// UI 控件优化与生命周期/主题/编译绑定回归守卫:
/// 1. <see cref="SpeedTrendChart"/> 视觉树成对订阅退订与渲染去重;
/// 2. <see cref="TimeLineChart"/> 深浅主题预缓存配色、零浅色回归与切换清缓存;
/// 3. <c>LauncherView</c> 使用 <c>_hookedVm</c> 精确解绑并清空全部确认委托字段;
/// 4. <c>SettingsView.axaml</c> 全量 <c>&lt;DataTemplate&gt;</c> 声明 <c>x:DataType</c> 且无非强类型父级绑定。
/// </summary>
public class ControlsOptimizationTests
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

    private static string ReadRepoFile(params string[] relativeSegments)
    {
        var parts = new string[relativeSegments.Length + 1];
        parts[0] = RepositoryRoot();
        Array.Copy(relativeSegments, 0, parts, 1, relativeSegments.Length);
        return File.ReadAllText(Path.Combine(parts));
    }

    private static string StripComments(string source)
    {
        var withoutBlock = Regex.Replace(source, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        return Regex.Replace(withoutBlock, @"(?m)//.*$", " ");
    }

    private static string ExtractMethodBody(string code, string signaturePattern)
    {
        var m = Regex.Match(code, signaturePattern);
        Assert.True(m.Success, $"未找到匹配的方法签名: {signaturePattern}");

        var open = code.IndexOf('{', m.Index);
        Assert.True(open >= 0, $"方法缺少大括号体: {signaturePattern}");

        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            if (code[i] == '{')
            {
                depth++;
            }
            else if (code[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return code[open..(i + 1)];
                }
            }
        }
        throw new InvalidOperationException($"方法大括号未闭合: {signaturePattern}");
    }

    // ==================== 1. SpeedTrendChart ====================

    [Fact]
    public void SpeedTrendChart_ManagesCollectionSubscription_WithVisualTreeLifecycle()
    {
        var code = StripComments(ReadRepoFile("src", "McKuro", "Controls", "SpeedTrendChart.cs"));

        Assert.Matches(@"\bprivate\s+bool\s+_attached\s*;", code);

        var onValuesBody = ExtractMethodBody(code, @"private\s+void\s+OnValuesChanged\s*\(\s*\)");
        Assert.Contains("if (_attached)", onValuesBody, StringComparison.Ordinal);

        var attachBody = ExtractMethodBody(code, @"protected\s+override\s+void\s+OnAttachedToVisualTree\s*\([^)]*\)");
        Assert.Contains("_attached = true;", attachBody, StringComparison.Ordinal);
        Assert.Matches(@"Resubscribe\s*\(", attachBody);

        var detachBody = ExtractMethodBody(code, @"protected\s+override\s+void\s+OnDetachedFromVisualTree\s*\([^)]*\)");
        Assert.Contains("_attached = false;", detachBody, StringComparison.Ordinal);
        Assert.Matches(@"Resubscribe\s*\(\s*null\s*\)", detachBody);

        Assert.Contains(".CollectionChanged += OnCollectionChanged;", code, StringComparison.Ordinal);
        Assert.Contains(".CollectionChanged -= OnCollectionChanged;", code, StringComparison.Ordinal);
    }

    [Fact]
    public void SpeedTrendChart_Render_ComputesSlopesOnce_AndHasNoDeadStepX()
    {
        var code = StripComments(ReadRepoFile("src", "McKuro", "Controls", "SpeedTrendChart.cs"));

        // Slopes 全文件只应在 Render 里算一次,由面积与折线共用
        var slopeCalls = Regex.Matches(code, @"SpeedChartMath\.Slopes\s*\(");
        Assert.Single<Match>(slopeCalls);

        // BuildCurve 应接收预计算好的 slopes,而非内部重算
        var buildCurveBody = ExtractMethodBody(code, @"private\s+static\s+StreamGeometry\s+BuildCurve\s*\([^)]*\)");
        Assert.DoesNotContain("SpeedChartMath.Slopes", buildCurveBody, StringComparison.Ordinal);

        // Render 内只对 stepX 赋值一次(使用 usableWidth,不能留有被覆盖的 width/(take-1) 死代码)
        var renderBody = ExtractMethodBody(code, @"public\s+override\s+void\s+Render\s*\([^)]*\)");
        var stepXAssignments = Regex.Matches(renderBody, @"\bstepX\s*=");
        Assert.Single<Match>(stepXAssignments);
        Assert.DoesNotContain("width / (take - 1)", renderBody, StringComparison.Ordinal);
    }

    // ==================== 2. TimeLineChart ====================

    [Fact]
    public void TimeLineChart_LightPalette_PreservesExactColors()
    {
        var light = TimeLineChart.ResolvePalette(ThemeVariant.Light);
        var defaultPalette = TimeLineChart.ResolvePalette(ThemeVariant.Default);
        var nullPalette = TimeLineChart.ResolvePalette(null);

        Assert.Same(light, defaultPalette);
        Assert.Same(light, nullPalette);

        // 一律读 ChartPalette 上的纯值快照,不读 IBrush/IPen 的属性:
        // palette 是静态实例,可变画刷的 Color/GradientStops 带线程亲和性,并行测试线程读会抛异常。
        Assert.Equal(Color.Parse("#1677FF"), light.CurveColor);
        Assert.Equal(Color.Parse("#E5E6EB"), light.GridColor);
        Assert.Equal(Color.Parse("#86909C"), light.AxisTextColor);
        Assert.Equal(Color.Parse("#C9CDD4"), light.AxisDateColor);
        Assert.Equal(Color.Parse("#C9CDD4"), light.EmptyColor);
        Assert.Equal(Colors.White, ColorOf(light.HoverDotFillBrush));

        Assert.Equal(2, light.FillStopColors.Count);
        Assert.Equal(Color.Parse("#661677FF"), light.FillStopColors[0]);
        Assert.Equal(Color.Parse("#051677FF"), light.FillStopColors[1]);

        Assert.Same(light.GridBrush, light.GridPenBrush);
        Assert.Same(light.AxisTextBrush, light.AxisPenBrush);
        Assert.Same(light.CurveBrush, light.CurvePenBrush);
        Assert.Same(light.CurveBrush, light.HoverDotPenBrush);
    }

    [Fact]
    public void TimeLineChart_DarkPalette_IsDistinctCachedAndDarkHarmonious()
    {
        var light = TimeLineChart.ResolvePalette(ThemeVariant.Light);
        var dark1 = TimeLineChart.ResolvePalette(ThemeVariant.Dark);
        var dark2 = TimeLineChart.ResolvePalette(ThemeVariant.Dark);

        // 静态预缓存:重复解析返回同一实例,无每帧分配
        Assert.Same(dark1, dark2);
        Assert.NotSame(light, dark1);

        // 网格线、轴字色、日期字色、空态字色、曲线与填充均与浅色区分开
        Assert.Equal(Color.Parse("#5A8DEE"), dark1.CurveColor);
        Assert.True(dark1.GridColor.A < 0x80, "深色主题网格线应为低透明柔和线条,避免刺眼亮灰");
        Assert.Equal(255, dark1.AxisTextColor.R);
        Assert.Equal(255, dark1.AxisDateColor.R);
        Assert.Equal(255, dark1.EmptyColor.R);

        Assert.NotSame(light.GridPen, dark1.GridPen);
        Assert.NotSame(light.AxisPen, dark1.AxisPen);
        Assert.NotSame(light.CurvePen, dark1.CurvePen);
        Assert.NotSame(light.HoverDotPen, dark1.HoverDotPen);
        Assert.NotSame(light.FillBrush, dark1.FillBrush);

        Assert.IsAssignableFrom<IGradientBrush>(dark1.FillBrush);
        Assert.Equal(2, dark1.FillStopColors.Count);
        Assert.Equal(Color.Parse("#665A8DEE"), dark1.FillStopColors[0]);
        Assert.Equal(Color.Parse("#055A8DEE"), dark1.FillStopColors[1]);
    }

    /// <summary>
    /// 读取配色里画刷的颜色。<b>必须按 <see cref="ISolidColorBrush"/> 接口读</b>,
    /// 不能 <c>Assert.IsType&lt;SolidColorBrush&gt;</c>:palette 是静态实例,一旦退化成
    /// 可变画刷(<see cref="AvaloniaObject"/>),读取 <c>Color</c> 就要过 Dispatcher 线程校验,
    /// 并行跑测试时谁先初始化就绑定谁的线程,别的类再读即抛
    /// "The calling thread cannot access this object"(这是曾经真实出现过的 flaky)。
    /// </summary>
    private static Color ColorOf(IBrush brush)
        => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    [Fact]
    public void TimeLineChart_ThemeChange_ClearsTextCaches_AndRenderAvoidsBrushPenAllocations()
    {
        var code = StripComments(ReadRepoFile("src", "McKuro", "Controls", "TimeLineChart.cs"));

        Assert.Contains("ActualThemeVariantChanged += OnActualThemeVariantChanged;", code, StringComparison.Ordinal);

        var handlerBody = ExtractMethodBody(code, @"private\s+void\s+OnActualThemeVariantChanged\s*\([^)]*\)");
        Assert.Contains("ClearTextCaches();", handlerBody, StringComparison.Ordinal);
        Assert.Contains("InvalidateVisual();", handlerBody, StringComparison.Ordinal);

        var clearBody = ExtractMethodBody(code, @"private\s+void\s+ClearTextCaches\s*\(\s*\)");
        Assert.Contains("_tickTexts.Clear();", clearBody, StringComparison.Ordinal);
        Assert.Contains("_dateTexts.Clear();", clearBody, StringComparison.Ordinal);
        Assert.Contains("_emptyText = null;", clearBody, StringComparison.Ordinal);

        var renderBody = ExtractMethodBody(code, @"public\s+override\s+void\s+Render\s*\([^)]*\)");
        Assert.Contains("ResolvePalette(", renderBody, StringComparison.Ordinal);
        Assert.DoesNotContain("new SolidColorBrush", renderBody, StringComparison.Ordinal);
        Assert.DoesNotContain("new LinearGradientBrush", renderBody, StringComparison.Ordinal);
        Assert.DoesNotContain("new Pen(", renderBody, StringComparison.Ordinal);
    }

    // ==================== 3. LauncherView ====================

    [Fact]
    public void LauncherView_DetachConfirmation_UnbindsHookedVmAndClearsAllInjectedFields()
    {
        var code = StripComments(ReadRepoFile("src", "McKuro", "Views", "LauncherView.axaml.cs"));

        // 必须保存当前挂钩的 VM 引用
        Assert.Matches(@"\bprivate\s+LauncherViewModel\?\s+_hookedVm\s*;", code);

        var attachBody = ExtractMethodBody(code, @"private\s+void\s+AttachConfirmation\s*\(\s*\)");
        Assert.Contains("DetachConfirmation();", attachBody, StringComparison.Ordinal);
        Assert.Contains("_hookedVm = vm;", attachBody, StringComparison.Ordinal);

        var detachBody = ExtractMethodBody(code, @"private\s+void\s+DetachConfirmation\s*\(\s*\)");
        // 解绑对象必须是 _hookedVm,不能依赖可能已变更或已置空的 DataContext
        Assert.Contains("_hookedVm", detachBody, StringComparison.Ordinal);
        Assert.DoesNotContain("DataContext", detachBody, StringComparison.Ordinal);
        Assert.Contains("_hookedVm = null;", detachBody, StringComparison.Ordinal);

        // 找出 LauncherView 声明的所有 _injected* 委托字段,逐一断言都在 DetachConfirmation 里解绑并置空
        var injectedFields = Regex.Matches(code, @"\bprivate\s+[^;\r\n]+\s+(?<name>_injected\w+)\s*;")
            .Select(m => m.Groups["name"].Value)
            .Distinct()
            .ToList();
        Assert.Equal(3, injectedFields.Count);
        Assert.Contains("_injectedLevelSwitch", injectedFields);
        Assert.Contains("_injectedPackDelete", injectedFields);
        Assert.Contains("_injectedPredownloadSpec", injectedFields);

        foreach (var field in injectedFields)
        {
            Assert.Contains($"ReferenceEquals(", detachBody, StringComparison.Ordinal);
            Assert.Contains($", {field})", detachBody, StringComparison.Ordinal);
            Assert.Contains($"{field} = null;", detachBody, StringComparison.Ordinal);
        }
    }

    // ==================== 4. SettingsView.axaml ====================

    [Fact]
    public void SettingsView_AllDataTemplates_AreTyped_AndSkipVerifyRemoveUsesCompiledBinding()
    {
        var xaml = ReadRepoFile("src", "McKuro", "Views", "SettingsView.axaml");
        var doc = XDocument.Parse(xaml);

        XNamespace avalonia = "https://github.com/avaloniaui";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

        var templates = doc.Descendants(avalonia + "DataTemplate").ToList();
        Assert.NotEmpty(templates);

        var untyped = templates
            .Where(t => string.IsNullOrWhiteSpace(t.Attribute(x + "DataType")?.Value))
            .ToList();
        Assert.True(
            untyped.Count == 0,
            $"SettingsView.axaml 存在 {untyped.Count} 个未声明 x:DataType 的 <DataTemplate>,会退化为反射绑定并破坏 AOT 编译期校验。");

        // SkipVerifyFiles 列表项模板必须是 x:String 且删除按钮使用强类型父级强转
        var skipItemsControl = doc.Descendants(avalonia + "ItemsControl")
            .Single(ic => string.Equals(ic.Attribute("ItemsSource")?.Value, "{Binding SkipVerifyFiles}", StringComparison.Ordinal));
        var skipTemplate = skipItemsControl.Descendants(avalonia + "DataTemplate").Single();
        Assert.Equal("x:String", skipTemplate.Attribute(x + "DataType")?.Value);

        var removeBtn = skipTemplate.Descendants(avalonia + "Button").Single();
        Assert.Equal(
            "{Binding $parent[ItemsControl].((vm:SettingsViewModel)DataContext).RemoveSkipVerifyFileCommand}",
            removeBtn.Attribute("Command")?.Value);

        // 全文件不得残留非强类型的 $parent[...].DataContext. 反射绑定
        Assert.DoesNotMatch(@"\$parent\[[^\]]+\]\.DataContext\.", xaml);
    }
}

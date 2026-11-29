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

        Assert.Equal(Color.Parse("#1677FF"), Assert.IsType<SolidColorBrush>(light.CurveBrush).Color);
        Assert.Equal(Color.Parse("#E5E6EB"), Assert.IsType<SolidColorBrush>(light.GridBrush).Color);
        Assert.Equal(Color.Parse("#86909C"), Assert.IsType<SolidColorBrush>(light.AxisTextBrush).Color);
        Assert.Equal(Color.Parse("#C9CDD4"), Assert.IsType<SolidColorBrush>(light.AxisDateBrush).Color);
        Assert.Equal(Color.Parse("#C9CDD4"), Assert.IsType<SolidColorBrush>(light.EmptyBrush).Color);
        Assert.Same(Brushes.White, light.HoverDotFillBrush);

        var fill = Assert.IsType<LinearGradientBrush>(light.FillBrush);
        Assert.Equal(2, fill.GradientStops.Count);
        Assert.Equal(Color.Parse("#661677FF"), fill.GradientStops[0].Color);
        Assert.Equal(Color.Parse("#051677FF"), fill.GradientStops[1].Color);

        Assert.Same(light.GridBrush, light.GridPen.Brush);
        Assert.Same(light.AxisTextBrush, light.AxisPen.Brush);
        Assert.Same(light.CurveBrush, light.CurvePen.Brush);
        Assert.Same(light.CurveBrush, light.HoverDotPen.Brush);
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
        var darkCurve = Assert.IsType<SolidColorBrush>(dark1.CurveBrush).Color;
        var darkGrid = Assert.IsType<SolidColorBrush>(dark1.GridBrush).Color;
        var darkAxisText = Assert.IsType<SolidColorBrush>(dark1.AxisTextBrush).Color;
        var darkAxisDate = Assert.IsType<SolidColorBrush>(dark1.AxisDateBrush).Color;
        var darkEmpty = Assert.IsType<SolidColorBrush>(dark1.EmptyBrush).Color;

        Assert.Equal(Color.Parse("#5A8DEE"), darkCurve);
        Assert.True(darkGrid.A < 0x80, "深色主题网格线应为低透明柔和线条,避免刺眼亮灰");
        Assert.Equal(255, darkAxisText.R);
        Assert.Equal(255, darkAxisDate.R);
        Assert.Equal(255, darkEmpty.R);

        Assert.NotSame(light.GridPen, dark1.GridPen);
        Assert.NotSame(light.AxisPen, dark1.AxisPen);
        Assert.NotSame(light.CurvePen, dark1.CurvePen);
        Assert.NotSame(light.HoverDotPen, dark1.HoverDotPen);
        Assert.NotSame(light.FillBrush, dark1.FillBrush);

        var darkFill = Assert.IsType<LinearGradientBrush>(dark1.FillBrush);
        Assert.Equal(2, darkFill.GradientStops.Count);
        Assert.Equal(darkCurve.R, darkFill.GradientStops[0].Color.R);
        Assert.Equal(darkCurve.G, darkFill.GradientStops[0].Color.G);
        Assert.Equal(darkCurve.B, darkFill.GradientStops[0].Color.B);
    }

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

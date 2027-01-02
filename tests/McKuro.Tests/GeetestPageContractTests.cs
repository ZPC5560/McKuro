using System.Text.RegularExpressions;

namespace McKuro.Tests;

/// <summary>
/// 桌面端极验验证页(Assets/geetest.html)的行为契约守卫。
/// 背景:原页面用 product:"popup" 并在 onReady 后调用 showCaptcha(),但该模式下
/// showCaptcha() 调用成功却不弹出浮层,只剩一个需要手动点击的内嵌按钮。
/// 桌面 Chrome 实测 popup 无浮层、bind 自动弹出,故固定为 bind 自动弹出流程,
/// 防止重构把模式改回去或删掉自动弹出/回调逻辑。
/// </summary>
public sealed class GeetestPageContractTests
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

    private static string Page()
        => File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "McKuro", "Assets", "geetest.html"));

    /// <summary>剥离 JS 行注释与块注释,避免注释里对旧模式的说明干扰断言。</summary>
    private static string Code(string html)
        => Regex.Replace(Regex.Replace(html, @"/\*.*?\*/", "", RegexOptions.Singleline), @"//[^\r\n]*", "");

    [Fact]
    public void 极验页使用bind模式并自动弹出滑块浮层()
    {
        var code = Code(Page());
        Assert.Matches(new Regex(@"product:\s*""bind"""), code);
        Assert.DoesNotMatch(new Regex(@"product:\s*""(popup|float)"""), code);

        // onReady 回调里必须真正调用自动弹出(不能只提示用户点击)
        var onReady = code.IndexOf("captcha.onReady(function", StringComparison.Ordinal);
        Assert.True(onReady > 0, "缺少 onReady 回调");
        var afterReady = code[onReady..];
        var tryShow = afterReady.IndexOf("tryShowCaptcha(captcha)", StringComparison.Ordinal);
        Assert.True(tryShow > 0, "onReady 后未调用 tryShowCaptcha");
        Assert.Contains("\"showCaptcha\"", code);
    }

    [Fact]
    public void 极验页保留回调注入与验证结果回传()
    {
        var code = Code(Page());
        // 启动器注入的占位符与成功后的回传字段缺一不可(服务端二次校验依赖 captcha_id)
        Assert.Contains("__MCKURO_CB__", code);
        Assert.Contains("getValidate()", code);
        Assert.Contains("captcha_id", code);
        Assert.Contains("location.href = CALLBACK", code);
    }

    [Fact]
    public void 极验页处理用户关闭浮层并提供重新验证入口()
    {
        var code = Code(Page());
        // 链式注册:onReady(...).onSuccess(...).onClose(...).onError(...)
        Assert.Contains(".onSuccess(function", code);
        Assert.Contains(".onClose(function", code);
        Assert.Contains(".onError(function", code);
        Assert.Contains("id=\"retry\"", code);
    }
}

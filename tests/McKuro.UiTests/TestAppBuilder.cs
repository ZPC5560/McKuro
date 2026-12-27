using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(McKuro.UiTests.TestAppBuilder))]

namespace McKuro.UiTests;

public sealed class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        McKuro.App.HeadlessTestMode = true;
        return AppBuilder.Configure<McKuro.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                // 甘特条取色需要读取真实像素；仍由无窗口平台承载，绘制交给 Skia。
                UseHeadlessDrawing = false,
            })
            .WithInterFont();
    }
}

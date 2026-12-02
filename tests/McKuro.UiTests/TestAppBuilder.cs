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
                UseHeadlessDrawing = true,
            })
            .WithInterFont();
    }
}

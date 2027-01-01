using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using McKuro.Services;
using McKuro.ViewModels;
using McKuro.Views;
using McKuro.Companion;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace McKuro.UiTests;

public sealed class CompanionSettingsViewTests
{
    [AvaloniaFact(Timeout = 20000)]
    public async Task DisposeWaitsForStartupWithoutWaitingForItsUiContinuation()
    {
        var directory = Directory.CreateTempSubdirectory("mckuro-companion-startup-");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var access = new CompanionAccess(directory.FullName);
        access.Configure(false, true);
        var server = new CompanionServer(access, (_, _) => "{}", () => "{}", port);
        using var controller = new CompanionController(server);
        try
        {
            var starting = controller.StartSavedAsync();
            Assert.True(SpinWait.SpinUntil(() => server.IsRunning, TimeSpan.FromSeconds(5)));
            controller.Dispose();
            await starting;
            Assert.False(server.IsRunning);
            await controller.StartSavedAsync();
            Assert.False(server.IsRunning);
        }
        finally { directory.Delete(true); }
    }

    [AvaloniaFact(Timeout = 20000)]
    public async Task McpCanRestartAndDisposeSynchronouslyOnTheUiThreadAfterRequests()
    {
        var directory = Directory.CreateTempSubdirectory("mckuro-companion-lifecycle-");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var access = new CompanionAccess(directory.FullName);
        access.Configure(false, true);
        var token = access.CreateAgentToken();
        var server = new CompanionServer(access, (_, _) => "{\"games\":[]}", () => "{}", port);
        using var controller = new CompanionController(server);
        try
        {
            await controller.StartSavedAsync();
            for (var restart = 0; restart <= 2; restart++)
            {
                Assert.True(server.IsRunning);
                using var client = new HttpClient();
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
                client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");
                using var response = await client.PostAsync($"http://127.0.0.1:{port}/mcp", new StringContent(
                    """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"ui-lifecycle-test","version":"1"}}}""",
                    Encoding.UTF8, "application/json"));
                response.EnsureSuccessStatusCode();
                _ = await response.Content.ReadAsStringAsync();
                if (restart < 2)
                {
                    await controller.ToggleMcpCommand.ExecuteAsync(null);
                    Assert.False(server.IsRunning);
                    Assert.False(controller.McpEnabled);
                    await controller.ToggleMcpCommand.ExecuteAsync(null);
                }
            }
            Assert.True(Dispatcher.UIThread.CheckAccess());
            controller.Dispose();
            Assert.False(server.IsRunning);
        }
        finally { directory.Delete(true); }
    }

    [AvaloniaFact]
    public async Task CompanionPanelRendersSeparateDisabledSwitchesAndPairingControls()
    {
        var directory = Directory.CreateTempSubdirectory("mckuro-companion-ui-");
        var services = AppServices.BuildForTesting(directory.FullName);
        var previousLanguage = LanguageService.Current;
        LanguageService.Load("zh-Hans");
        try
        {
            await AppServices.RunHeadlessAsync(directory.FullName, services, () =>
            {
                var vm = new SettingsViewModel();
                vm.SelectCategoryCommand.Execute(vm.Categories.Single(c => c.Key == SettingsCategoryKeys.Companion));
                var view = new SettingsView { DataContext = vm };
                var window = new Window { Width = 1050, Height = 1000, Content = view };
                try
                {
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    view.UpdateLayout();
                    Assert.True(vm.IsCompanionActive);
                    Assert.False(vm.Companion.LanEnabled);
                    Assert.False(vm.Companion.McpEnabled);
                    var panel = Assert.Single(view.GetVisualDescendants().OfType<CompanionSettingsView>());
                    var switches = panel.GetVisualDescendants().OfType<ToggleButton>()
                        .Where(toggle => toggle.Command == vm.Companion.ToggleLanCommand || toggle.Command == vm.Companion.ToggleMcpCommand).ToArray();
                    Assert.Equal(2, switches.Length);
                    Assert.All(switches, toggle => Assert.False(toggle.IsChecked));
                    var buttons = panel.GetVisualDescendants().OfType<Button>().ToArray();
                    Assert.Contains(buttons, b => b.Command == vm.Companion.GeneratePairingCodeCommand && !b.IsEffectivelyEnabled);
                    Assert.Contains(buttons, b => b.Command == vm.Companion.GenerateAgentTokenCommand && !b.IsEffectivelyEnabled);
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    if (Environment.GetEnvironmentVariable("MCKURO_COMPANION_UI_CAPTURE") is { Length: > 0 } capture)
                        frame.Save(capture, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                }
                finally { window.Close(); }
                return Task.CompletedTask;
            });
        }
        finally
        {
            (services as IDisposable)?.Dispose();
            LanguageService.Load(previousLanguage);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }
}

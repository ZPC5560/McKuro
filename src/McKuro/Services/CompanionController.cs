using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Companion;
using McKuro.Core.Services.Companion;
using McKuro.Core.Services.Gacha;

namespace McKuro.Services;

public sealed partial class CompanionController : ObservableObject, IDisposable
{
    private readonly CompanionServer _server;
    private readonly Lock _lifecycle = new();
    private int _disposed;
    [ObservableProperty] private string _status = "服务已关闭";
    [ObservableProperty] private string _pairingCode = "尚未生成";
    [ObservableProperty] private string _pairingExpiry = "配对码 5 分钟内有效，只能使用一次";
    [ObservableProperty] private string _agentToken = "";
    [ObservableProperty] private bool _busy;

    public CompanionController(string dataDirectory, CompanionSnapshotService snapshots)
        : this(dataDirectory, snapshots, AppServices.UpPools)
    {
    }

    public CompanionController(string dataDirectory, CompanionSnapshotService snapshots, IUpPoolProvider? upPools)
        : this(new CompanionServer(new CompanionAccess(dataDirectory), snapshots.SerializeAgentSnapshot,
            CompanionSnapshotService.SerializeCapabilities, phoneSnapshot: () => snapshots.SerializeSnapshot(),
            phoneSnapshotAsync: () => snapshots.SerializePhoneSnapshotAsync(upPools)))
    {
    }

    internal CompanionController(CompanionServer server) => _server = server;

    public bool LanEnabled => _server.Access.LanEnabled;
    public bool McpEnabled => _server.Access.McpEnabled;
    public string Addresses => _server.IsRunning ? string.Join(Environment.NewLine, _server.Addresses) : "服务未监听";
    public string McpAddress => _server.IsRunning && McpEnabled ? "http://127.0.0.1:24680/mcp" : "MCP 未开启";
    public string PairedDevices => $"已授权 {_server.Access.PairedDeviceCount} 个设备或 Agent";

    public Task StartSavedAsync() => ApplyAsync(LanEnabled, McpEnabled);

    [RelayCommand]
    private Task ToggleLanAsync() => ApplyAsync(!LanEnabled, McpEnabled);

    [RelayCommand]
    private Task ToggleMcpAsync() => ApplyAsync(LanEnabled, !McpEnabled);

    private async Task ApplyAsync(bool lan, bool mcp)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        Busy = true;
        try
        {
            await Task.Run(() =>
            {
                lock (_lifecycle)
                {
                    if (Volatile.Read(ref _disposed) != 0) return;
                    _server.StopAsync().GetAwaiter().GetResult();
                    _server.Access.Configure(lan, mcp);
                    _server.StartAsync().GetAwaiter().GetResult();
                }
            });
            if (Volatile.Read(ref _disposed) != 0) return;
            Status = _server.IsRunning ? "服务运行中，只提供已授权的只读数据" : "服务已关闭";
            if (!lan) PairingCode = "尚未生成";
            if (!mcp) AgentToken = "";
        }
        catch (Exception ex)
        {
            if (Volatile.Read(ref _disposed) == 0) Status = $"服务配置失败：{ex.Message}";
        }
        finally
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                Busy = false;
                NotifyState();
            }
        }
    }

    [RelayCommand]
    private void GeneratePairingCode()
    {
        if (!LanEnabled || !_server.IsRunning) { Status = "请先成功启动局域网同步"; return; }
        var (code, expiry) = _server.Access.CreatePairingCode();
        PairingCode = code;
        PairingExpiry = $"有效期至 {expiry.ToLocalTime():HH:mm:ss}，一次配对后失效";
    }

    [RelayCommand]
    private void GenerateAgentToken()
    {
        if (!McpEnabled || !_server.IsRunning) { Status = "请先成功启动 MCP 服务"; return; }
        AgentToken = _server.Access.CreateAgentToken();
        Status = "已生成 Agent 密钥，旧 Agent 密钥已失效；手机配对不受影响";
        NotifyState();
    }

    [RelayCommand]
    private async Task CopyAgentConfigurationAsync()
    {
        if (AgentToken.Length == 0) { Status = "请先生成 Agent 密钥"; return; }
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow.Clipboard: { } clipboard })
        {
            await clipboard.SetTextAsync($$$$$"""
                {"mcpServers":{"mckuro":{"url":"http://127.0.0.1:24680/mcp","headers":{"Authorization":"Bearer {{{{{AgentToken}}}}}"}}}}
                """);
            Status = "连接配置已复制；请粘贴到支持 Streamable HTTP 的 Agent";
        }
    }

    [RelayCommand]
    private void RevokeDevices()
    {
        _server.Access.RevokeAll();
        AgentToken = "";
        PairingCode = "尚未生成";
        Status = "所有设备和 Agent 的授权已撤销";
        NotifyState();
    }

    [RelayCommand]
    private void RefreshStatus() => NotifyState();

    private void NotifyState()
    {
        OnPropertyChanged(nameof(LanEnabled));
        OnPropertyChanged(nameof(McpEnabled));
        OnPropertyChanged(nameof(Addresses));
        OnPropertyChanged(nameof(McpAddress));
        OnPropertyChanged(nameof(PairedDevices));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        // 等待在途启动后再关闭。锁和宿主停止均在后台，不等待已被阻塞的 UI 续体。
        Task.Run(() =>
        {
            // 线程池上的 UI 测试允许 Task 内联，同步等待前仍需显式隔离上下文。
            var context = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                lock (_lifecycle) _server.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            finally { SynchronizationContext.SetSynchronizationContext(context); }
        }).GetAwaiter().GetResult();
    }
}

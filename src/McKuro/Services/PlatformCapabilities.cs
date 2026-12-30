using System.Runtime.InteropServices;

namespace McKuro.Services;

/// <summary>
/// 描述当前桌面平台可安全提供的能力。
/// 业务页可以据此隐藏或解释平台专属操作，避免在 macOS/Linux 上显示必然失败的 Windows 动作。
/// </summary>
public sealed class PlatformCapabilities
{
    public bool IsWindows { get; } = OperatingSystem.IsWindows();
    public bool IsMacOS { get; } = OperatingSystem.IsMacOS();
    public bool IsLinux { get; } = OperatingSystem.IsLinux();

    public string PlatformName { get; }
    public string RuntimeDescription { get; } = RuntimeInformation.OSDescription;

    /// <summary>是否支持 Windows PC 包的安装、差分更新与修复（仅 Windows）。</summary>
    public bool SupportsNativeGameManagement => IsWindows;

    /// <summary>是否支持启动游戏（Windows 走 exe；macOS 走原生 WutheringWaves.app）。</summary>
    public bool SupportsGameLaunch => IsWindows || IsMacOS;

    /// <summary>当前版本是否可以读取 Windows 游戏本地缓存。</summary>
    public bool SupportsLocalGameCache => IsWindows;

    /// <summary>应用更新器是否可以直接执行现有安装器。</summary>
    public bool SupportsExecutableInstaller => IsWindows;

    public string GameSupportText => LanguageService.GetPlatform("Platform.GameSupportText");

    public PlatformCapabilities()
    {
        PlatformName = IsWindows
            ? "Windows"
            : IsMacOS
                ? "macOS"
                : IsLinux
                    ? "Linux"
                    : RuntimeInformation.OSDescription;
    }
}

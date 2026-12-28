using System.Diagnostics;
using McKuro.Core.Services.Settings;

namespace McKuro.Core.Models.Game;

/// <summary>
/// Linux 下通过 Proton(或兼容层包装脚本)启动已安装 Windows 游戏客户端的配置与启动参数构造。
/// <para>
/// <b>仅 Linux 生效:</b>该选项只在 <see cref="OperatingSystem.IsLinux"/> 时参与启动决策;
/// Windows/macOS 读取到本配置也必须走原有原生启动路径,行为保持不变。
/// </para>
/// <para>
/// <b>与自定义启动程序(<see cref="CustomLauncherOptions"/> 的区别):</b>自定义启动程序是任意外部
/// mod 加载器;这里是 Wine/Proton 兼容层 —— 它负责把 Windows 游戏 exe 交给 Proton 运行,
/// 并把游戏启动参数原样透传。目标 exe 缺失时必须报错,<b>绝不回退到原生启动</b>,
/// 否则用户会以为兼容层生效、实际打开的是未经 Proton 的进程。
/// </para>
/// </summary>
public sealed class ProtonLaunchOptions
{
    /// <summary>是否启用(关闭时保留已选路径与前缀,下次开启不用重选)。</summary>
    public bool Enabled { get; init; }

    /// <summary>Proton 可执行文件绝对路径(proton 本体或 dwproton 等包装脚本)。</summary>
    public string Executable { get; init; } = "";

    /// <summary>Proton/Wine 前缀(pfx 兼容目录)绝对路径。</summary>
    public string Prefix { get; init; } = "";

    /// <summary>额外环境变量原始文本(每行一个 KEY=VALUE)。</summary>
    public string EnvironmentVariables { get; init; } = "";

    /// <summary>从设置里读(未设置也返回实例,<see cref="Enabled"/> 为 false)。</summary>
    public static ProtonLaunchOptions FromSettings(AppSettings? settings) => new()
    {
        Enabled = settings?.ProtonEnabled ?? false,
        Executable = settings?.ProtonExecutable ?? "",
        Prefix = settings?.ProtonPrefix ?? "",
        EnvironmentVariables = settings?.ProtonEnvironmentVariables ?? "",
    };

    /// <summary>
    /// 校验能否使用。<b>必须在每次启动时调用</b>(不能只在保存时校验):
    /// 用户可能在保存之后把 Proton 程序或前缀目录删了/挪了。
    /// </summary>
    /// <returns>错误文案;null = 可用。</returns>
    public string? Validate()
    {
        if (!Enabled)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(Executable))
        {
            return "未选择 Proton 可执行文件";
        }
        if (!Path.IsPathFullyQualified(Executable))
        {
            return "Proton 可执行文件必须是完整路径(如 /usr/share/Steam/steamapps/common/Proton - Experimental/proton)";
        }
        if (!File.Exists(Executable))
        {
            return $"Proton 可执行文件不存在: {Executable}";
        }
        if (string.IsNullOrWhiteSpace(Prefix))
        {
            return "未设置 Proton 前缀(Wine prefix / pfx 兼容目录)";
        }

        return null;
    }

    /// <summary>解析额外环境变量(每行一个 KEY=VALUE;空行与无等号行忽略)。</summary>
    public IReadOnlyDictionary<string, string> ParseExtraEnvironmentVariables()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(EnvironmentVariables))
        {
            return result;
        }

        foreach (var raw in EnvironmentVariables.Split('\n', '\r'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (key.Length > 0)
            {
                result[key] = value;
            }
        }

        return result;
    }

    /// <summary>
    /// 构造启动参数:Proton <c>run</c> 子命令 → 游戏 exe → 游戏启动参数;
    /// 前缀注入 <c>WINEPREFIX</c> 与 <c>PROTON_PFX</c>,再合并用户额外环境变量。
    /// </summary>
    /// <param name="gameExePath">要交给 Proton 运行的游戏 exe 完整路径。</param>
    /// <param name="gameArguments">游戏启动参数(由启动参数构建器产出的单个命令行字符串)。</param>
    /// <param name="workingDirectory">游戏安装根目录(进程工作目录)。</param>
    public ProcessStartInfo CreateStartInfo(string gameExePath, string gameArguments, string workingDirectory)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Executable,
            WorkingDirectory = workingDirectory,
            // Proton 通过命令行/环境变量驱动,不走系统 Shell 关联;必须关闭 ShellExecute,
            // 否则环境变量注入与参数列表在 Linux 上不可靠。
            UseShellExecute = false,
        };

        psi.ArgumentList.Add("run");
        psi.ArgumentList.Add(gameExePath);
        foreach (var token in (gameArguments ?? string.Empty)
                     .Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            psi.ArgumentList.Add(token);
        }

        psi.EnvironmentVariables["WINEPREFIX"] = Prefix;
        psi.EnvironmentVariables["PROTON_PFX"] = Prefix;
        foreach (var (key, value) in ParseExtraEnvironmentVariables())
        {
            psi.EnvironmentVariables[key] = value;
        }

        return psi;
    }
}

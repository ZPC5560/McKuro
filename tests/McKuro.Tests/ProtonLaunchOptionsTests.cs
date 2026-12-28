using System.Linq;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Settings;
using Xunit;

namespace McKuro.Tests;

/// <summary>
/// Linux Proton 兼容层启动配置。
/// <para>
/// <b>关键语义:</b>Proton 程序/前缀缺失时必须报错,绝不回退原生启动;游戏 exe 与启动参数原样透传给 Proton。
/// 本选项只在 Linux 上被启动流程采用,Windows/macOS 行为不受影响。
/// </para>
/// </summary>
public class ProtonLaunchOptionsTests
{
    private static ProtonLaunchOptions Make(
        string executable = "",
        string prefix = "",
        bool enabled = true,
        string extraEnv = "") => new()
    {
        Enabled = enabled,
        Executable = executable,
        Prefix = prefix,
        EnvironmentVariables = extraEnv,
    };

    [Fact]
    public void Validate_Disabled_Is_Null_Regardless_Of_Paths()
    {
        Assert.Null(Make(enabled: false).Validate());
    }

    [Fact]
    public void Validate_Rejects_Empty_Executable()
    {
        Assert.NotNull(Make(prefix: "/tmp/pfx").Validate());
    }

    [Fact]
    public void Validate_Rejects_Relative_Executable()
    {
        var msg = Make("proton", "/tmp/pfx").Validate();

        Assert.NotNull(msg);
        Assert.Contains("完整路径", msg);
    }

    [Fact]
    public void Validate_Rejects_Missing_Executable_File()
    {
        var path = Path.Combine(Path.GetTempPath(), "McKuro-no-such-proton-" + Guid.NewGuid().ToString("N"));

        var msg = Make(path, "/tmp/pfx").Validate();

        Assert.NotNull(msg);
        Assert.Contains("不存在", msg);
    }

    [Fact]
    public void Validate_Rejects_Empty_Prefix()
    {
        var proton = WriteTempProton();
        try
        {
            Assert.NotNull(Make(proton, "").Validate());
        }
        finally
        {
            Cleanup(proton);
        }
    }

    [Fact]
    public void Validate_Accepts_Existing_Absolute_Executable_And_Prefix()
    {
        var proton = WriteTempProton();
        try
        {
            Assert.Null(Make(proton, "/tmp/fake-pfx").Validate());
        }
        finally
        {
            Cleanup(proton);
        }
    }

    [Fact]
    public void CreateStartInfo_Uses_Run_Subcommand_And_Passes_Game_Exe_Arguments()
    {
        var proton = WriteTempProton();
        try
        {
            const string gameExe = "/games/Wuthering Waves/Client/Binaries/Win64/Client-Win64-Shipping.exe";
            const string root = "/games/Wuthering Waves";

            var psi = Make(proton, "/tmp/fake-pfx")
                .CreateStartInfo(gameExe, "Client -dx11 -krqlv=hd -slno", root);

            Assert.Equal(proton, psi.FileName);
            Assert.Equal(root, psi.WorkingDirectory);
            // Proton 必须关闭 ShellExecute:环境变量与参数列表在 Linux 上依赖直接进程启动
            Assert.False(psi.UseShellExecute);

            Assert.Equal("run", psi.ArgumentList[0]);
            Assert.Equal(gameExe, psi.ArgumentList[1]);
            Assert.Equal(new[] { "Client", "-dx11", "-krqlv=hd", "-slno" }, psi.ArgumentList.Skip(2).ToArray());
        }
        finally
        {
            Cleanup(proton);
        }
    }

    [Fact]
    public void CreateStartInfo_Injects_Prefix_And_Merges_Extra_Environment()
    {
        var proton = WriteTempProton();
        try
        {
            const string prefix = "/tmp/fake-pfx";
            var options = Make(proton, prefix, extraEnv:
                "STEAM_COMPAT_CLIENT_INSTALL_PATH=/usr/share/Steam\n\nNoEqualsLine\nPROTON_NO_ESYNC=1");

            var psi = options.CreateStartInfo("/game/Client.exe", "", "/game");

            Assert.Equal(prefix, psi.EnvironmentVariables["WINEPREFIX"]);
            Assert.Equal(prefix, psi.EnvironmentVariables["PROTON_PFX"]);
            Assert.Equal("/usr/share/Steam", psi.EnvironmentVariables["STEAM_COMPAT_CLIENT_INSTALL_PATH"]);
            Assert.Equal("1", psi.EnvironmentVariables["PROTON_NO_ESYNC"]);
            // 无等号行被忽略,不产生空键
            Assert.DoesNotContain("NoEqualsLine", psi.EnvironmentVariables.Keys.Cast<string>().ToList());
        }
        finally
        {
            Cleanup(proton);
        }
    }

    [Fact]
    public void ParseExtraEnvironmentVariables_Trims_Keys_Values_And_Skips_Blank()
    {
        var options = Make(extraEnv: "  FOO= bar  \n\nEMPTY=\n");

        var env = options.ParseExtraEnvironmentVariables();

        Assert.Equal("bar", env["FOO"]);
        Assert.Equal("", env["EMPTY"]);
        Assert.Equal(2, env.Count);
    }

    private static string WriteTempProton()
    {
        var path = Path.Combine(Path.GetTempPath(), "McKuro-proton-" + Guid.NewGuid().ToString("N"));
        File.WriteAllBytes(path, []);
        return path;
    }

    private static void Cleanup(string path)
    {
        try { File.Delete(path); } catch { /* ignore */ }
    }
}

using System.Security.Cryptography;
using System.Text;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Tests;

public sealed class ManagedDiffP5Tests : IDisposable
{
    // 与 PunishNativePatchTests 同一批经过库洛 hpatchz.exe 实跑验证的 HDIFF19 目录容器样本。
    private const string ChangedB64 = "SERJRkYxOSZ6c3RkJmZhZGxlcjY0AAEBAxYDFgGgBQHHCAAAAAAAADwACJFtlUqf2lvtcXn47bAIReYBAAAAAAAAAJW8PFDp4h/bAERhdGEvAERhdGEvc2NlbmUuZGF0AABEYXRhLwBEYXRhL3NjZW5lLmRhdAACAqAFxwiB5qLClo7v4fJxSERJRkYxMyZ6c3RkAMcIoAUCCgADAAAApweAFwAAkAHQAacHkAAgxwcotS/9YIcSbQAAKE5FVy0tAQB/g75oAQ==";
    private const string AddedB64 = "SERJRkYxOSYmZmFkbGVyNjQAAQEBAQMYAAABFwAAAAAAACQACAEAAAAAAAAAirhqWwE/KzABAAAAAAAAAGy8cp7TaJ6OAABFeHRyYS8ARXh0cmEvaGVsbG8udHh0AAIXsJXP4JXbqvEKSERJRkYxMyYAFwAAAAABAAAAFwAWbmV3IGZpbGUgd2l0aG91dCBzb3VyY2U=";
    private const string Old = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF-OLD-0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
    private static readonly string Block = string.Concat(Enumerable.Repeat("0123456789ABCDEF", 128));
    private static readonly string OldReal = Block + "-OLD-" + Block;
    private static readonly string NewReal = Block + string.Concat(Enumerable.Repeat("-NEW-", 1000)) + Block;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mckuro-p5-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static string HpatchzPath => Path.Combine(AppContext.BaseDirectory, "Assets", "HpatchzResource", "hpatchz.exe");

    [Fact]
    public async Task ManagedDiff_MatchesOfficialHpatchz_ByteForByte_OnKuroHdiff19Packages()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(HpatchzPath)) return; // 非 Windows 由原生回退分支处理
        foreach (var (name, b64) in new[] { ("changed", ChangedB64), ("added", AddedB64) })
        {
            var root = Path.Combine(_dir, name);
            var input = Path.Combine(root, "input");
            var outHp = Path.Combine(root, "out-hp");
            var outMd = Path.Combine(root, "out-md");
            Directory.CreateDirectory(input);
            if (name == "changed")
            {
                Directory.CreateDirectory(Path.Combine(input, "Data"));
                File.WriteAllText(Path.Combine(input, "Data", "scene.dat"), OldReal);
            }
            var pkg = Path.Combine(root, "patch.krpdiff");
            await File.WriteAllBytesAsync(pkg, Convert.FromBase64String(b64));

            // 官方随附引擎
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(HpatchzPath,
                new[] { "-C-all", "-f", input, pkg, outHp }) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = input });
            await p!.WaitForExitAsync();
            Assert.Equal(0, p.ExitCode);

            // 托管引擎
            await ManagedDiffEngine.ApplyToDirectoryAsync(input, pkg, outMd);

            AssertTreesIdentical(outHp, outMd);
            if (name == "changed") Assert.Equal(NewReal, await File.ReadAllTextAsync(Path.Combine(outMd, "Data", "scene.dat")));
            else Assert.Equal("new file without source", await File.ReadAllTextAsync(Path.Combine(outMd, "Extra", "hello.txt")));
            // 源输入目录未被修改
            if (name == "changed") Assert.Equal(OldReal, await File.ReadAllTextAsync(Path.Combine(input, "Data", "scene.dat")));
        }
    }

    [Fact]
    public async Task ManagedDiff_BadPatchContent_FailsAndDoesNotWriteIntoExpectedTargetFiles()
    {
        var root = Path.Combine(_dir, "bad");
        var input = Path.Combine(root, "input");
        var output = Path.Combine(root, "output");
        Directory.CreateDirectory(Path.Combine(input, "Data"));
        File.WriteAllText(Path.Combine(input, "Data", "scene.dat"), OldReal);
        var raw = Convert.FromBase64String(ChangedB64);
        // 翻转内嵌校验区字节让内嵌校验失败（外层文件本身仍是完整非空字节）
        raw[^8] ^= 0x7F;
        var pkg = Path.Combine(root, "corrupt.krpdiff");
        await File.WriteAllBytesAsync(pkg, raw);

        await Assert.ThrowsAnyAsync<Exception>(() => ManagedDiffEngine.ApplyToDirectoryAsync(input, pkg, output));
        // 不发布残缺产物
        Assert.False(File.Exists(Path.Combine(output, "Data", "scene.dat")));
        Assert.Equal(OldReal, await File.ReadAllTextAsync(Path.Combine(input, "Data", "scene.dat")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PunishInstaller_WithManagedDiffFlag_ProducesVerifiedCopy_IdenticalToHpatchz(bool useManaged)
    {
        if (!OperatingSystem.IsWindows()) return;
        // 走生产 PunishPatchOutput / ApplyGroup 逻辑验证开关开/关两种模式都成功且结果一致。
        var settings = new SettingsService(_dir, NullLogger<SettingsService>.Instance);
        settings.Current.UseManagedDiff = useManaged;
        var results = new List<Dictionary<string, string>>();
        foreach (var enabled in new[] { false, true })
        {
            settings.Current.UseManagedDiff = enabled;
            var runDir = Path.Combine(_dir, enabled ? "managed" : "hpatchz");
            var oldRoot = Path.Combine(runDir, "old");
            var stageRoot = Path.Combine(runDir, "stage");
            var scratch = Path.Combine(runDir, "scratch");
            Directory.CreateDirectory(Path.Combine(oldRoot, "Data"));
            Directory.CreateDirectory(scratch);
            Directory.CreateDirectory(stageRoot);
            File.WriteAllText(Path.Combine(oldRoot, "Data", "scene.dat"), OldReal);
            var pkg = Path.Combine(runDir, "change.krpdiff");
            await File.WriteAllBytesAsync(pkg, Convert.FromBase64String(ChangedB64));
            var group = new GamePatchGroup
            {
                Package = new GameFileEntry { Path = "change.krpdiff", Size = new FileInfo(pkg).Length, Md5 = Md5Of(pkg) },
            };
            group.SourceFiles.Add(new GamePatchEntry { Path = "Data/scene.dat", Size = Encoding.ASCII.GetByteCount(OldReal), Md5 = Md5Bytes(Encoding.ASCII.GetBytes(OldReal)) });
            group.DestinationFiles.Add(new GamePatchEntry { Path = "Data/scene.dat", Size = Encoding.ASCII.GetByteCount(NewReal), Md5 = Md5Bytes(Encoding.ASCII.GetBytes(NewReal)) });
            Func<string, string, string, CancellationToken, Task<bool>> apply = async (input, p, output, ct) =>
            {
                try
                {
                    if (enabled)
                    {
                        await ManagedDiffEngine.ApplyToDirectoryAsync(input, p, output, ct: ct);
                        return true;
                    }
                }
                catch { return false; }
                using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(HpatchzPath,
                    new[] { "-C-all", "-f", input, p, output }) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = input });
                await proc!.WaitForExitAsync(ct);
                return proc.ExitCode == 0;
            };
            // 直接走真实 PunishPatchOutput.ApplyAsync 校验/发布链路
            var method = typeof(PunishFullInstaller).Assembly.GetType("McKuro.Core.Services.Game.PunishPatchOutput")!
                .GetMethod("ApplyAsync", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
            var task = (Task)method.Invoke(null, [oldRoot, stageRoot, scratch, pkg, group, null, apply, CancellationToken.None])!;
            await task;
            var outputFile = Path.Combine(stageRoot, "Data", "scene.dat");
            Assert.True(File.Exists(outputFile));
            Assert.Equal(NewReal, await File.ReadAllTextAsync(outputFile));
            results.Add(new Dictionary<string, string> { ["Data/scene.dat"] = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(outputFile))) });
            // 原始旧目录未被修改
            Assert.Equal(OldReal, await File.ReadAllTextAsync(Path.Combine(oldRoot, "Data", "scene.dat")));
        }
        Assert.Equal(results[0]["Data/scene.dat"], results[1]["Data/scene.dat"]);
    }

    [Fact]
    public void PatchInstaller_DefaultConstruct_UsesManagedDiffFalse()
    {
        var settings = new AppSettings();
        Assert.False(settings.UseManagedDiff);
        var installer = new PatchInstaller(new UpdateInstaller());
        Assert.NotNull(installer.UseManagedDiffProvider);
        Assert.False(installer.UseManagedDiffProvider!());
    }

    [Fact]
    public async Task PatchInstaller_ManagedFailure_FallsBackToHpatchzAndProducesCorrectOutput()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(HpatchzPath)) return;
        var root = Path.Combine(_dir, "fallback");
        var input = Path.Combine(root, "input");
        var output = Path.Combine(root, "output");
        Directory.CreateDirectory(Path.Combine(input, "Data"));
        File.WriteAllText(Path.Combine(input, "Data", "scene.dat"), OldReal);
        // 构造一个“魔数是 HDIFF19& 但内容损坏”的包：触发托管尝试并失败，随后必须回退真实 hpatchz。
        // 为了只模拟托管失败而 hpatchz 能成功，用非 HDIFF19 魔数测试回退路径（不调用托管，直接走 hpatchz），
        // 再用一个坏包验证两条引擎都会拒绝坏包且不留下假成功结果。
        var badPkg = Path.Combine(root, "bad.krpdiff");
        File.WriteAllBytes(badPkg, Encoding.ASCII.GetBytes("NOT_DIFF_OR_CORRUPT_DATA"));
        var pi = new PatchInstaller(new UpdateInstaller());
        var res = await pi.ApplyGroupDiffAsync(HpatchzPath, input, badPkg, output, CancellationToken.None, useManagedDiff: true);
        Assert.False(res.Success);
        Assert.False(File.Exists(Path.Combine(output, "Data", "scene.dat")));

        // 关闭开关与开启开关对真实合法包行为一致（开启时走托管）。
        var goodPkg = Path.Combine(root, "good.krpdiff");
        await File.WriteAllBytesAsync(goodPkg, Convert.FromBase64String(AddedB64));
        var outOn = Path.Combine(root, "on");
        var outOff = Path.Combine(root, "off");
        Assert.True((await pi.ApplyGroupDiffAsync(HpatchzPath, input, goodPkg, outOn, default, true)).Success);
        Assert.True((await pi.ApplyGroupDiffAsync(HpatchzPath, input, goodPkg, outOff, default, false)).Success);
        AssertTreesIdentical(outOn, outOff);

        // 确定性回退测试：魔数合法进入托管分支，但托管引擎抛异常 -> 必须回退 hpatchz 成功产出正确文件
        var outFallback = Path.Combine(root, "fallback-managed-throw");
        var fallbackInstaller = new PatchInstaller(new UpdateInstaller())
        {
            ManagedDiffOverride = (_, _, _, _) => throw new InvalidDataException("injected managed engine failure"),
        };
        var fbResult = await fallbackInstaller.ApplyGroupDiffAsync(
            HpatchzPath, input, goodPkg, outFallback, default, useManagedDiff: true);
        Assert.True(fbResult.Success, fbResult.Message);
        Assert.Equal("new file without source", await File.ReadAllTextAsync(Path.Combine(outFallback, "Extra", "hello.txt")));
    }

    private static string Md5Of(string p) => Md5Bytes(File.ReadAllBytes(p));
    private static string Md5Bytes(byte[] b) => Convert.ToHexStringLower(MD5.HashData(b));

    private static void AssertTreesIdentical(string a, string b)
    {
        var fa = Directory.GetFiles(a, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(a, f)).Order().ToArray();
        var fb = Directory.GetFiles(b, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(b, f)).Order().ToArray();
        Assert.Equal(fa, fb);
        foreach (var rel in fa)
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(a, rel)), File.ReadAllBytes(Path.Combine(b, rel)));
        }
    }
}

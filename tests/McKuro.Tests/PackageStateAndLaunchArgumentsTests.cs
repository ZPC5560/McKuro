using System.Text.Json.Nodes;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public class PackageStateStoreTests : IDisposable
{
    private const string DefaultRelativePath = "Client/Saved/LauncherBridge/PackageState.json";
    private readonly string _root;
    private readonly PackageStateStore _store = new();

    public PackageStateStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "McKuro-pkgstate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* ignore */ }
    }

    private string StateFilePath(string relativePath = DefaultRelativePath)
    {
        Assert.True(PackageStateStore.TryResolvePath(_root, relativePath, out string fullPath));
        return fullPath;
    }

    private void WriteRaw(string content, string relativePath = DefaultRelativePath)
    {
        string path = StateFilePath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void Value_And_Parse_Mappings_Are_Case_And_Whitespace_Tolerant()
    {
        Assert.Equal("max", PackageStateStore.ToValue(GamePackageType.Full));
        Assert.Equal("min", PackageStateStore.ToValue(GamePackageType.Minimal));
        Assert.Null(PackageStateStore.ToValue(null));

        Assert.Equal(GamePackageType.Minimal, PackageStateStore.Parse("MIN"));
        Assert.Equal(GamePackageType.Minimal, PackageStateStore.Parse(" min "));
        Assert.Equal(GamePackageType.Full, PackageStateStore.Parse(" max "));
        Assert.Equal(GamePackageType.Full, PackageStateStore.Parse("MAX"));
        Assert.Null(PackageStateStore.Parse(null));
        Assert.Null(PackageStateStore.Parse(""));
        Assert.Null(PackageStateStore.Parse("   "));
        Assert.Null(PackageStateStore.Parse("hd"));
    }

    [Fact]
    public async Task Catalog_Default_Path_Resolves_And_RoundTrips_Real_Machine_Shape()
    {
        string rel = GameCatalog.Default.Get(KuroGame.Waves).PackageStatePath!;
        Assert.Equal(DefaultRelativePath, rel);

        WriteRaw("""{"schemaVersion":1,"tiers":{"HD":{"packageType":"min","updatedAtUtc":"2026-11-16T11:21:26.4839829Z"}}}""");

        Assert.Equal(GamePackageType.Minimal, await _store.ReadAsync(_root, rel, "HD"));
        Assert.True(await _store.WriteAsync(_root, rel, "HD", GamePackageType.Full));
        Assert.Equal(GamePackageType.Full, await _store.ReadAsync(_root, rel, "HD"));
        Assert.True(await _store.WriteAsync(_root, rel, "HD", GamePackageType.Minimal));
        Assert.Equal(GamePackageType.Minimal, await _store.ReadAsync(_root, rel, "HD"));

        JsonObject written = JsonNode.Parse(File.ReadAllText(StateFilePath()))!.AsObject();
        Assert.Equal(1, written["schemaVersion"]!.GetValue<int>());
        JsonObject hd = written["tiers"]!["HD"]!.AsObject();
        Assert.Equal("min", hd["packageType"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(hd["updatedAtUtc"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Read_Missing_Or_Invalid_Returns_Null_And_Corrupted_File_Is_Not_Overwritten()
    {
        Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, "HD"));
        Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, null));
        Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, ""));

        WriteRaw("""{"schemaVersion":1,"tiers":{"HD":{"packageType":"super","updatedAtUtc":"2026-01-01T00:00:00Z"}}}""");
        Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, "HD"));
        Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, "SD"));

        const string corrupted = """{"schemaVersion":1,"tiers":{"HD":""";
        WriteRaw(corrupted);
        byte[] before = await File.ReadAllBytesAsync(StateFilePath());

        Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, "HD"));
        Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, "HD", GamePackageType.Full));
        Assert.Equal(before, await File.ReadAllBytesAsync(StateFilePath()));

        // 超过 1 MiB 的已存在文件同样拒绝读取和覆盖
        byte[] oversized = new byte[PackageStateStore.MaxFileBytes + 1];
        Array.Fill(oversized, (byte)' ');
        await File.WriteAllBytesAsync(StateFilePath(), oversized);
        Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, "HD"));
        Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, "HD", GamePackageType.Full));
        Assert.Equal(oversized.Length, new FileInfo(StateFilePath()).Length);
    }

    [Fact]
    public async Task Multi_Bundle_Preserves_Other_Bundles_Unknown_Fields_And_SchemaVersion()
    {
        WriteRaw("""
            {"schemaVersion":7,"customRoot":{"keep":true,"list":[1,2,"a"]},"tiers":{"SD":{"packageType":"max","sdExtra":"untouched"}}}
            """);

        Assert.True(await _store.WriteAsync(_root, DefaultRelativePath, "UHD", GamePackageType.Full));
        string uhdUpdatedAt = JsonNode.Parse(File.ReadAllText(StateFilePath()))!["tiers"]!["UHD"]!["updatedAtUtc"]!.GetValue<string>();

        Assert.True(await _store.WriteAsync(_root, DefaultRelativePath, "HD", GamePackageType.Minimal));
        Assert.True(await _store.WriteAsync(_root, DefaultRelativePath, "HD", GamePackageType.Full));

        JsonObject root = JsonNode.Parse(File.ReadAllText(StateFilePath()))!.AsObject();
        Assert.Equal(7, root["schemaVersion"]!.GetValue<int>());
        Assert.True(root["customRoot"]!["keep"]!.GetValue<bool>());

        JsonObject tiers = root["tiers"]!.AsObject();
        Assert.Equal("max", tiers["SD"]!["packageType"]!.GetValue<string>());
        Assert.Equal("untouched", tiers["SD"]!["sdExtra"]!.GetValue<string>());

        Assert.Equal("max", tiers["UHD"]!["packageType"]!.GetValue<string>());
        Assert.Equal(uhdUpdatedAt, tiers["UHD"]!["updatedAtUtc"]!.GetValue<string>());

        Assert.Equal("max", tiers["HD"]!["packageType"]!.GetValue<string>());
        Assert.Equal(GamePackageType.Full, await _store.ReadAsync(_root, DefaultRelativePath, "HD"));
        Assert.Equal(GamePackageType.Full, await _store.ReadAsync(_root, DefaultRelativePath, "SD"));
        Assert.Equal(GamePackageType.Full, await _store.ReadAsync(_root, DefaultRelativePath, "UHD"));
    }

    [Fact]
    public async Task Write_Rejects_Invalid_BundleNames_And_Schema_Version_Is_Added_When_Missing()
    {
        Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, "", GamePackageType.Full));
        Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, new string('A', 33), GamePackageType.Full));
        Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, "HD/SD", GamePackageType.Full));
        Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, "HD\\SD", GamePackageType.Full));
        Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, "H\tD", GamePackageType.Full));
        Assert.True(await _store.WriteAsync(_root, DefaultRelativePath, new string('B', 32), GamePackageType.Full));

        WriteRaw("{}");
        Assert.True(await _store.WriteAsync(_root, DefaultRelativePath, "HD", GamePackageType.Full));
        var writtenSchema = JsonNode.Parse(File.ReadAllText(StateFilePath()))!["schemaVersion"]!;
        Assert.Equal(System.Text.Json.JsonValueKind.Number, writtenSchema.GetValueKind());
        Assert.Equal(1, writtenSchema.GetValue<int>());
    }

    [Fact]
    public void TryResolvePath_Rejects_Traversal_Rooted_And_Drive_Paths()
    {
        Assert.False(PackageStateStore.TryResolvePath(_root, "../PackageState.json", out _));
        Assert.False(PackageStateStore.TryResolvePath(_root, "Client/../../PackageState.json", out _));
        Assert.False(PackageStateStore.TryResolvePath(_root, "C:\\x.json", out _));
        Assert.False(PackageStateStore.TryResolvePath(_root, "/abs.json", out _));
        Assert.False(PackageStateStore.TryResolvePath(_root, "\\abs.json", out _));
        Assert.False(PackageStateStore.TryResolvePath(_root, "", out _));
        Assert.False(PackageStateStore.TryResolvePath(null, DefaultRelativePath, out _));
        Assert.False(PackageStateStore.TryResolvePath("", DefaultRelativePath, out _));

        Assert.True(PackageStateStore.TryResolvePath(_root, DefaultRelativePath, out string full));
        Assert.StartsWith(_root, full, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Traversal_Paths_Are_Rejected_By_Read_And_Write()
    {
        Assert.Null(await _store.ReadAsync(_root, "../outside.json", "HD"));
        Assert.False(await _store.WriteAsync(_root, "../outside.json", "HD", GamePackageType.Full));
        Assert.False(await _store.WriteAsync(_root, "C:\\x.json", "HD", GamePackageType.Full));
        Assert.False(await _store.WriteAsync(_root, "/abs.json", "HD", GamePackageType.Full));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_root)!, "outside.json")));
    }

    [Fact]
    public async Task ReparsePoint_Directory_And_Target_File_Are_Rejected()
    {
        string outsideDir = Path.Combine(Path.GetTempPath(), "McKuro-pkgstate-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outsideDir);
        try
        {
            string bridgeParent = Path.Combine(_root, "Client", "Saved");
            Directory.CreateDirectory(bridgeParent);
            string linkDir = Path.Combine(bridgeParent, "LauncherBridge");
            try
            {
                Directory.CreateSymbolicLink(linkDir, outsideDir);
            }
            catch (UnauthorizedAccessException)
            {
                return; // 无符号链接创建权限时跳过磁盘链接部分（路径穿越已由纯逻辑测试覆盖）
            }
            catch (IOException)
            {
                return;
            }

            Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, "HD"));
            Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, "HD", GamePackageType.Full));
            Assert.Empty(Directory.GetFiles(outsideDir));
        }
        finally
        {
            try { Directory.Delete(outsideDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ReparsePoint_Target_File_Is_Rejected()
    {
        string linkPath = StateFilePath();
        Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
        string realTarget = Path.Combine(_root, "real-target.json");
        await File.WriteAllTextAsync(realTarget, """{"schemaVersion":1,"tiers":{"HD":{"packageType":"max"}}}""");

        try
        {
            File.CreateSymbolicLink(linkPath, realTarget);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return;
        }

        Assert.Null(await _store.ReadAsync(_root, DefaultRelativePath, "HD"));
        Assert.False(await _store.WriteAsync(_root, DefaultRelativePath, "HD", GamePackageType.Minimal));
        Assert.Equal("max", JsonNode.Parse(await File.ReadAllTextAsync(realTarget))!["tiers"]!["HD"]!["packageType"]!.GetValue<string>());
    }

    [Fact]
    public async Task Concurrent_16_Writers_Do_Not_Lose_Bundles()
    {
        Task<bool>[] tasks = Enumerable.Range(0, 16)
            .Select(i => _store.WriteAsync(
                _root,
                DefaultRelativePath,
                i % 3 == 0 ? "HD" : i % 3 == 1 ? "SD" : "UHD",
                i % 2 == 0 ? GamePackageType.Full : GamePackageType.Minimal))
            .ToArray();

        bool[] results = await Task.WhenAll(tasks);
        Assert.All(results, Assert.True);

        Assert.NotNull(await _store.ReadAsync(_root, DefaultRelativePath, "HD"));
        Assert.NotNull(await _store.ReadAsync(_root, DefaultRelativePath, "SD"));
        Assert.NotNull(await _store.ReadAsync(_root, DefaultRelativePath, "UHD"));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(StateFilePath())!, "*.tmp-*"));
    }

    [Fact]
    public async Task PreCancelled_Token_Throws_OperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _store.ReadAsync(_root, DefaultRelativePath, "HD", cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _store.WriteAsync(_root, DefaultRelativePath, "HD", GamePackageType.Full, cts.Token));
    }
}

public class LaunchArgumentsKrpkgTests
{
    [Theory]
    [InlineData(GamePackageType.Full, "Client -krqlv=hd -krpkg=max")]
    [InlineData(GamePackageType.Minimal, "Client -krqlv=hd -krpkg=min")]
    public void BuildWithPackageType_Appends_PackageType(GamePackageType type, string expected)
    {
        Assert.Equal(expected, LaunchArguments.BuildWithPackageType(false, "hd", type, null));
    }

    [Fact]
    public void BuildWithPackageType_Null_Does_Not_Emit_Krpkg_And_Build_Stays_Compatible()
    {
        Assert.Equal("Client -krqlv=hd", LaunchArguments.BuildWithPackageType(false, "hd", null, null));
        Assert.Equal("Client -krqlv=hd", LaunchArguments.Build(false, "hd", null));
        Assert.Equal("Client -dx11 -slno -krqlv=hd -krpkg=min", LaunchArguments.BuildWithPackageType(true, "hd", GamePackageType.Minimal, null));
        Assert.Equal("Client -krqlv=hd", LaunchArguments.BuildForGame(false, false, "hd", GamePackageType.Full, null));
    }

    [Fact]
    public void BuildWithPackageType_Strips_Managed_Switches_But_Keeps_Quoted_And_Similar_Prefixes()
    {
        Assert.Equal(
            "Client -krqlv=hd -krpkg=max --keep=1",
            LaunchArguments.BuildWithPackageType(false, "hd", GamePackageType.Full, "-krpkg=min -krqlv=uhd --keep=1"));

        Assert.Equal(
            "Client -krqlv=hd -krpkg=max --note=\"literal -krpkg=max -krqlv=sd\"",
            LaunchArguments.BuildWithPackageType(false, "hd", GamePackageType.Full, "--note=\"literal -krpkg=max -krqlv=sd\""));

        Assert.Equal(
            "Client -krqlv=hd -krpkg=min --a=\"x y\"",
            LaunchArguments.BuildWithPackageType(false, "hd", GamePackageType.Minimal, "--a=\"x y\" -krpkg \"min\" -krqlv=\"uhd\""));

        Assert.Equal(
            "Client -krqlv=hd --a=\"x y\"",
            LaunchArguments.BuildWithPackageType(false, "hd", null, "--a=\"x y\" -krpkg=min -krqlv=\"uhd\""));

        Assert.Equal(
            "-krpkgx=1 -krqlvx -krqlvhd -krpkgfoo=1",
            LaunchArguments.StripManagedSwitches("-krpkgx=1 -krqlvx -krqlvhd -krpkgfoo=1"));

        Assert.Equal(
            "\"-krqlv=hd\" \"-krpkg=min\"",
            LaunchArguments.StripManagedSwitches("\"-krqlv=hd\" \"-krpkg=min\""));

        Assert.Equal(
            "Client -krqlv=hd -krpkg=max",
            LaunchArguments.BuildWithPackageType(false, null, GamePackageType.Full, "-KrPkg min -KRPKG=min"));
    }

    [Fact]
    public void StripResourceLevel_Legacy_Behaviours_Remain_Compatible()
    {
        Assert.Equal("-notexturestreaming", LaunchArguments.StripResourceLevel("-krqlv=uhd -notexturestreaming", out string? level));
        Assert.Equal("uhd", level);

        Assert.Equal("-krqlvx", LaunchArguments.StripResourceLevel("-krqlvx", out level));
        Assert.Null(level);

        Assert.Equal("-krqlvhd", LaunchArguments.StripResourceLevel("-krqlvhd", out _));
        Assert.Equal("sd", LaunchArguments.StripResourceLevel("-krqlv=\"sd\"", out string? quotedLevel) is var _ ? quotedLevel : null);
        Assert.Equal("", LaunchArguments.StripResourceLevel("-krqlv=\"sd\""));
    }
}

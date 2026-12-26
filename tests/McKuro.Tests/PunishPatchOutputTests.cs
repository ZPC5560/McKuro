using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class PunishPatchOutputTests : IDisposable
{
    private const string Name = "Data/a.bin";
    private readonly string _root = Directory.CreateTempSubdirectory("McKuro PGR output ").FullName;
    private readonly string _old, _stage, _scratch, _package;
    private readonly GamePatchGroup _group = new() { Package = new() { Path = "group.krpdiff" } };
    private readonly GamePatchPackage _zip = new() { Package = new() { Path = "files.krzip" } };

    public PunishPatchOutputTests()
    {
        _old = Directory.CreateDirectory(Path.Combine(_root, "old")).FullName;
        _stage = Directory.CreateDirectory(Path.Combine(_root, "stage")).FullName;
        _scratch = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        _package = Put(_root, _group.Package.Path, "patch");
        _group.DestinationFiles.Add(Entry(Name, "new"));
        _zip.Entries.Add(Entry(Name, "new"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static GamePatchEntry Entry(string path, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        return new() { Path = path, Size = bytes.Length, Md5 = Convert.ToHexString(MD5.HashData(bytes)) };
    }

    private static string Put(string root, string name, string body)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, body);
        return path;
    }

    private Task ApplyGroup(Func<string, string, string, CancellationToken, Task<bool>>? apply, CancellationToken ct = default) =>
        PunishPatchOutput.ApplyAsync(_old, _stage, _scratch, _package, _group, null, apply, ct);

    private Task ApplyZip(params (string Name, string Body, int Attributes)[] entries)
    {
        var path = Path.Combine(_root, _zip.Package.Path);
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (name, body, attributes) in entries)
            {
                var entry = archive.CreateEntry(name);
                entry.ExternalAttributes = attributes;
                using var stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(body));
            }
        }
        return PunishPatchOutput.ApplyAsync(_old, _stage, _scratch, path, null, _zip, null, default);
    }

    [Fact]
    public async Task Group_UsesOnlyIndependentSourceCopiesAndMovesVerifiedOutput()
    {
        using var cancel = new CancellationTokenSource();
        var original = Put(_old, Name, "old");
        var second = Put(_old, "b", "shared");
        var extra = Put(_old, "unrelated", "keep");
        _group.SourceFiles.AddRange([Entry(Name, "old"), Entry("b", "shared")]);
        var staged = Put(_stage, Name, "stale");
        var part = Put(_stage, Name + ".part", "partial");
        var otherPart = Put(_stage, "other.part", "keep");
        string? generated = null;

        await ApplyGroup((input, patch, output, ct) =>
        {
            Assert.Equal(_scratch, Path.GetDirectoryName(input));
            Assert.Equal(_scratch, Path.GetDirectoryName(output));
            Assert.NotEqual(input, output);
            Assert.Equal(_package, patch);
            Assert.Equal(cancel.Token, ct);
            Assert.Empty(Directory.EnumerateFileSystemEntries(output));
            Assert.Equal(new[] { Name, "b" }, Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
                .Select(p => Path.GetRelativePath(input, p).Replace('\\', '/')).Order(StringComparer.Ordinal));
            Assert.Equal("old", File.ReadAllText(Path.Combine(input, Name)));
            Assert.Equal("shared", File.ReadAllText(Path.Combine(input, "b")));
            Put(input, Name, "changed");
            File.Delete(Path.Combine(input, "b"));
            generated = Put(output, Name, "new");
            return Task.FromResult(true);
        }, cancel.Token);

        Assert.Equal("old", File.ReadAllText(original));
        Assert.Equal("shared", File.ReadAllText(second));
        Assert.Equal("keep", File.ReadAllText(extra));
        Assert.Equal("new", File.ReadAllText(staged));
        Assert.False(File.Exists(generated));
        Assert.False(File.Exists(part));
        Assert.Equal("keep", File.ReadAllText(otherPart));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("bad")]
    [InlineData("old!")]
    public async Task Group_RejectsMissingChangedOrOversizeSourceBeforeEngine(string? actual)
    {
        Put(_old, "first", "ok");
        if (actual is not null) Put(_old, Name, actual);
        _group.SourceFiles.AddRange([Entry("first", "ok"), Entry(Name, "old")]);
        await Assert.ThrowsAsync<InvalidDataException>(() => ApplyGroup((_, _, _, _) =>
            throw new InvalidOperationException("不应启动引擎")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_stage));
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("failed")]
    [InlineData("missing")]
    [InlineData("wrong-hash")]
    [InlineData("extra")]
    [InlineData("foreign-directory")]
    public async Task Group_RejectsFailureOrInvalidSetBeforeFirstMove(string reason)
    {
        _group.DestinationFiles.Add(Entry("b", "two"));
        var prior = Put(_stage, Name, "prior");
        var part = Put(_stage, Name + ".part", "partial");
        await Assert.ThrowsAsync<InvalidDataException>(() => ApplyGroup(reason == "unavailable" ? null : (input, _, output, _) =>
        {
            Assert.Empty(Directory.EnumerateFileSystemEntries(input));
            Put(output, Name, "new");
            if (reason != "missing") Put(output, "b", reason == "wrong-hash" ? "bad" : "two");
            if (reason == "extra") Put(output, "Data/extra", "foreign");
            if (reason == "foreign-directory") Directory.CreateDirectory(Path.Combine(output, "extra"));
            return Task.FromResult(reason != "failed");
        }));
        Assert.Equal("prior", File.ReadAllText(prior));
        Assert.Equal("partial", File.ReadAllText(part));
        Assert.False(File.Exists(Path.Combine(_stage, "b")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Group_CancellationWinsOverEngineResult(bool result)
    {
        using var cancel = new CancellationTokenSource();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ApplyGroup((_, _, output, _) =>
        {
            Put(output, Name, "new");
            cancel.Cancel();
            return Task.FromResult(result);
        }, cancel.Token));
        Assert.Equal(cancel.Token, error.CancellationToken);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_stage));
    }

    [Fact]
    public async Task Group_PropagatesEngineIoFailure()
    {
        var failure = new IOException("disk full");
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => ApplyGroup((_, _, _, _) => throw failure)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_stage));
    }

    [Fact]
    public async Task Zip_PublishesOnlyListedFilesIncludingEmptyAndMultiBufferEntries()
    {
        var body = new string('x', 150000);
        _zip.Entries.AddRange([Entry("empty", ""), Entry("Data/nested/b", body)]);
        await ApplyZip(("Data/", "", 0x41ED0010), (Name, "new", 0), ("empty", "", 0), ("Data/nested/b", body, 0));
        Assert.Equal("new", File.ReadAllText(Path.Combine(_stage, Name)));
        Assert.Empty(File.ReadAllBytes(Path.Combine(_stage, "empty")));
        Assert.Equal(body, File.ReadAllText(Path.Combine(_stage, "Data/nested/b")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_old));
    }

    [Theory]
    [InlineData("../escaped", "bad")]
    [InlineData("Data/../a", "bad")]
    [InlineData("Data\\a.bin", "new")]
    [InlineData("Data/a.bin:alt", "bad")]
    [InlineData("Data/extra", "bad")]
    [InlineData("Data/a.bin", "new")]
    [InlineData("data/A.bin", "new")]
    [InlineData("Other/", "")]
    [InlineData("Data/", "payload")]
    public async Task Zip_RejectsUnsafeExtraOrDuplicateEntry(string name, string body)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => ApplyZip((Name, "new", 0), (name, body, 0)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_stage));
        Assert.False(File.Exists(Path.Combine(_scratch, "escaped")));
    }

    [Theory]
    [InlineData(unchecked((int)0xA1FF0000))]
    [InlineData((int)FileAttributes.ReparsePoint)]
    [InlineData((int)FileAttributes.Directory)]
    public async Task Zip_RejectsLinkOrDirectoryEvenWithCorrectBytes(int attributes)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => ApplyZip((Name, "new", attributes)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_stage));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("bad")]
    [InlineData("tw")]
    [InlineData("two!")]
    public async Task Zip_RejectsMissingCorruptOrWrongSizeSecondFileBeforeFirstMove(string? second)
    {
        _zip.Entries.Add(Entry("b", "two"));
        await Assert.ThrowsAsync<InvalidDataException>(() => second is null
            ? ApplyZip((Name, "new", 0)) : ApplyZip((Name, "new", 0), ("b", second, 0)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_stage));
    }

    [Fact]
    public async Task Zip_PreCancelledDoesNotOpenPackageOrWriteScratch()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PunishPatchOutput.ApplyAsync(
            _old, _stage, _scratch, Path.Combine(_root, "absent"), null, _zip, null, cancel.Token));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_scratch));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_stage));
    }

    [Theory]
    [InlineData("Data/a.bin")]
    [InlineData("Data/a.bin.part")]
    public async Task Publish_UnsafeStagingIsFatalAndDoesNotOverwrite(string collision)
    {
        var other = Put(_stage, collision + "/child", "keep");
        await Assert.ThrowsAsync<IOException>(() => ApplyZip((Name, "new", 0)));
        Assert.Equal("keep", File.ReadAllText(other));
        Assert.False(File.Exists(Path.Combine(_stage, Name)));
    }

    [Theory]
    [InlineData("source")]
    [InlineData("output")]
    [InlineData("staging")]
    public async Task Group_RejectsLinkedPathsWithoutReadingOrReplacingExternalFiles(string location)
    {
        var external = Directory.CreateDirectory(Path.Combine(_root, "external")).FullName;
        var outside = Put(external, "a.bin", location == "staging" ? "keep" : "new");
        var link = await PunishTestLink.CreateAsync(_root);
        if (location == "source")
        {
            Directory.Move(link, Path.Combine(_old, "Data"));
            _group.SourceFiles.Add(Entry(Name, "new"));
        }
        if (location == "staging") Directory.Move(link, Path.Combine(_stage, "Data"));
        Task Run() => ApplyGroup((_, _, output, _) =>
        {
            Assert.NotEqual("source", location);
            if (location == "output") Directory.Move(link, Path.Combine(output, "Data"));
            else Put(output, Name, "new");
            return Task.FromResult(true);
        });

        if (location == "staging") await Assert.ThrowsAsync<IOException>(Run);
        else await Assert.ThrowsAsync<InvalidDataException>(Run);
        Assert.Equal(location == "staging" ? "keep" : "new", File.ReadAllText(outside));
        if (location != "staging") Assert.Empty(Directory.EnumerateFileSystemEntries(_stage));
    }
}

internal static class PunishTestLink
{
    internal static async Task<string> CreateAsync(string root)
    {
        var link = Path.Combine(root, "link");
        try { Directory.CreateSymbolicLink(link, Path.Combine(root, "external")); }
        catch (IOException ex) when (OperatingSystem.IsWindows() && ex.HResult == unchecked((int)0x80070522))
        {
            // 无创建符号链接权限时在本测试独占的同卷临时目录中使用目录联接，不能空跑。
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                Arguments = "/d /c mklink /J link external",
            };
            Assert.Equal(0, (await Process.RunAsync(start)).ExitCode);
        }
        Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
        return link;
    }
}

using System.Text;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class PunishInstallTargetTests : IDisposable
{
    private const string Index = "1234567890abcdef1234567890abcdef";
    private const string Receipt = "G148\n10012\n7.0.0\n" + Index;
    private readonly string _root = Directory.CreateTempSubdirectory("McKuro PGR test ").FullName;
    private readonly PunishRelease _release = new(
        GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official), "7.0.0", Index,
        new GameManifest { Files = [new() { Path = "PGR.exe" }, new() { Path = "Game Data/a.bin" }] });

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private PunishInstallTarget Inspect() => PunishInstallTarget.Inspect(_root, _release);

    private static void CompleteFiles(PunishInstallTarget target)
    {
        File.WriteAllText(Path.Combine(target.StagingRoot, "PGR.exe"), "entry");
        var data = Directory.CreateDirectory(Path.Combine(target.StagingRoot, "Game Data"));
        File.WriteAllText(Path.Combine(data.FullName, "a.bin"), "payload");
    }

    [Fact]
    public void Inspect_IsReadOnly_CommitPublishesOnlyManifestAndReceipt_AndKeepsLock()
    {
        var target = PunishInstallTarget.Inspect(_root + Path.DirectorySeparatorChar, _release);
        Assert.Equal(Path.Combine(_root, ".McKuro-PGR", "files"), target.StagingRoot);
        Assert.Equal(Path.Combine(_root, "PGR-10012"), target.FinalRoot);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));

        var lockPath = Path.Combine(_root, ".McKuro-PGR", "install.lock");
        void ProbeLock() { using var handle = File.Open(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
        using (target.Begin())
        {
            CompleteFiles(target);
            Assert.False(Directory.Exists(target.FinalRoot));
            target.Commit();
            Assert.Throws<IOException>(ProbeLock);
        }
        ProbeLock();
        Assert.False(Directory.Exists(target.StagingRoot));
        Assert.Equal("entry", File.ReadAllText(Path.Combine(target.FinalRoot, "PGR.exe")));
        Assert.Equal("payload", File.ReadAllText(Path.Combine(target.FinalRoot, "Game Data", "a.bin")));
        Assert.Equal(Encoding.UTF8.GetBytes(Receipt), File.ReadAllBytes(Path.Combine(target.FinalRoot, ".McKuro-PGR.install")));
        Assert.Equal(new[] { ".McKuro-PGR.install", "Game Data/a.bin", "PGR.exe" },
            Directory.EnumerateFiles(target.FinalRoot, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(target.FinalRoot, path).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Throws<InvalidDataException>(() => Inspect());
    }

    [Fact]
    public void Begin_ExcludesConcurrentWriter_ResumePreservesPartialFileAndRejectsStaleCommit()
    {
        var first = Inspect();
        var other = Inspect();
        var part = Path.Combine(first.StagingRoot, "Game Data", "a.bin.part");
        using (first.Begin())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(part)!);
            File.WriteAllText(part, "half");
            Assert.Throws<IOException>(() => other.Begin());
        }

        var resumed = Inspect();
        using var lease = resumed.Begin();
        Assert.Equal("half", File.ReadAllText(part));
        CompleteFiles(resumed);
        Assert.Throws<IOException>(first.Commit);
        Assert.Throws<InvalidDataException>(resumed.Commit);
        Assert.False(Directory.Exists(resumed.FinalRoot));
        Assert.False(File.Exists(Path.Combine(resumed.StagingRoot, PunishReceipt.FileName)));
        Assert.Equal("half", File.ReadAllText(part));
    }

    [Fact]
    public void Resume_RequiresSameGameResourceVersionAndIndex()
    {
        var target = Inspect();
        using (target.Begin()) CompleteFiles(target);
        Assert.Equal(Encoding.UTF8.GetBytes("McKuro-PGR/1\n" + Receipt),
            File.ReadAllBytes(Path.Combine(_root, ".McKuro-PGR", "session")));
        var channel = _release.Channel;
        foreach (var changed in new[]
        {
            _release with { Channel = channel with { GameId = "G143" } },
            _release with { Channel = channel with { ResId = "10011" } },
            _release with { Version = "7.0.1" },
            _release with { IndexMd5 = new string('a', 32) },
        })
            Assert.Throws<InvalidDataException>(() => PunishInstallTarget.Inspect(_root, changed));

        using var lease = Inspect().Begin();
        Assert.Equal("entry", File.ReadAllText(Path.Combine(target.StagingRoot, "PGR.exe")));
    }

    [Fact]
    public void Inspect_RequiresExistingAbsoluteNonRootDirectory()
    {
        foreach (var path in new[] { "", "relative", Path.GetPathRoot(_root)!, Path.Combine(_root, "missing") })
            Assert.Throws<InvalidDataException>(() => PunishInstallTarget.Inspect(path, _release));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Theory]
    [InlineData("unrelated")]
    [InlineData("PGR-10012")]
    [InlineData(".McKuro-PGR")]
    public void InspectAndBegin_RefuseExistingDirectoryWithoutSession(string name)
    {
        var early = Inspect();
        var existing = Directory.CreateDirectory(Path.Combine(_root, name));
        Assert.Throws<InvalidDataException>(() => Inspect());
        Assert.Throws<InvalidDataException>(() => early.Begin());
        Assert.Empty(existing.EnumerateFileSystemInfos());
        Assert.Single(Directory.EnumerateFileSystemEntries(_root));
    }

    [Theory]
    [InlineData("desktop.ini")]
    [InlineData(".McKuro-PGR/foreign")]
    [InlineData(".McKuro-PGR/files/Game Data/other.part")]
    [InlineData(".McKuro-PGR/files/.McKuro-PGR.install")]
    public void InspectAndCommit_RejectUnknownFilesOrWrongReceiptWithoutDeleting(string relative)
    {
        var target = Inspect();
        var file = Path.Combine(_root, relative);
        using (target.Begin())
        {
            CompleteFiles(target);
            File.WriteAllText(file, "foreign");
            Assert.Throws<InvalidDataException>(target.Commit);
        }
        Assert.Throws<InvalidDataException>(() => Inspect());
        Assert.Equal("foreign", File.ReadAllText(file));
        Assert.False(Directory.Exists(target.FinalRoot));
    }

    [Fact]
    public void Commit_DoesNotOverwriteDirectoryCreatedAfterBegin()
    {
        var target = Inspect();
        using var lease = target.Begin();
        CompleteFiles(target);
        Directory.CreateDirectory(target.FinalRoot);
        var original = Path.Combine(target.FinalRoot, "PGR.exe");
        File.WriteAllText(original, "keep");
        Assert.Throws<InvalidDataException>(target.Commit);
        Assert.Equal("keep", File.ReadAllText(original));
        Assert.Equal("entry", File.ReadAllText(Path.Combine(target.StagingRoot, "PGR.exe")));
        Assert.False(File.Exists(Path.Combine(target.StagingRoot, PunishReceipt.FileName)));
    }

    [Fact]
    public void Resume_AcceptsMatchingReceiptButStillRequiresCompleteManifest()
    {
        var first = Inspect();
        using (first.Begin())
            File.WriteAllText(Path.Combine(first.StagingRoot, PunishReceipt.FileName), Receipt);

        var resumed = Inspect();
        using var lease = resumed.Begin();
        Assert.Throws<InvalidDataException>(resumed.Commit);
        Assert.False(Directory.Exists(resumed.FinalRoot));
        CompleteFiles(resumed);
        resumed.Commit();
        Assert.Equal(Receipt, File.ReadAllText(Path.Combine(resumed.FinalRoot, PunishReceipt.FileName)));
    }

    [Fact]
    public void Inspect_RejectsLinkedAncestorCacheAndManifestDirectory()
    {
        var real = Directory.CreateDirectory(Path.Combine(_root, "real")).FullName;
        var parent = Directory.CreateDirectory(Path.Combine(real, "empty")).FullName;
        var alias = Path.Combine(_root, "alias");
        try { Directory.CreateSymbolicLink(alias, real); }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            // Windows 未启用开发者模式且无创建符号链接权限时无法构造该夹具。
            return;
        }
        Assert.Throws<InvalidDataException>(() => PunishInstallTarget.Inspect(Path.Combine(alias, "empty"), _release));
        var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        var donor = PunishInstallTarget.Inspect(other, _release);
        using (donor.Begin()) CompleteFiles(donor);
        var cache = Path.Combine(parent, ".McKuro-PGR");
        Directory.CreateSymbolicLink(cache, Path.Combine(other, ".McKuro-PGR"));
        Assert.Throws<InvalidDataException>(() => PunishInstallTarget.Inspect(parent, _release));
        Directory.Delete(cache);

        var target = PunishInstallTarget.Inspect(parent, _release);
        var donorData = Path.Combine(donor.StagingRoot, "Game Data");
        using (target.Begin()) Directory.CreateSymbolicLink(Path.Combine(target.StagingRoot, "Game Data"), donorData);
        Assert.Throws<InvalidDataException>(() => PunishInstallTarget.Inspect(parent, _release));
        Assert.Equal("payload", File.ReadAllText(Path.Combine(donorData, "a.bin")));
    }
}

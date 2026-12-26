using System.Text;
using System.Text.Json.Nodes;
using McKuro.Core.Models.Game;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class PunishGroupManifestTests
{
    private const string BaseUrl = "https://cdn.invalid/patch/";
    private const string First = "1.0.0_2.0.0_group_0_100.krpdiff";
    private const string Second = "1.0.0_2.0.0_group_1_101.krpdiff";
    private const string Third = "1.0.0_2.0.0_group_2_102.krpdiff";
    private const string Old = "81dc9bdb52d04dc20036dbd8313ed055";
    private const string New = "e2fc714c4727ee9395f324cd2e7f331f";
    private const string Empty = "d41d8cd98f00b204e9800998ecf8427e";

    // 资源顺序与组顺序不同。首组无旧源，后两组共享首组输出的旧版，主程序未变化。
    private const string Body = $$"""
        {"applyTypes":["group"],"deleteFiles":["Data/retired.bin"],"resource":[
          {"dest":"{{Second}}","size":2,"md5":"187ef4436122d1cc2f40dc2b92f0eba0",
           "chunkInfos":[{"start":0,"end":1,"md5":"187ef4436122d1cc2f40dc2b92f0eba0"}]},
          {"dest":"{{First}}","size":3,"md5":"900150983cd24fb0d6963f7d28e17f72"},
          {"dest":"{{Third}}","size":5,"md5":"ab56b4d92b40713acc5af89985d4b786"}],
         "groupInfos":[
          {"dest":"{{First}}","srcFiles":[],"dstFiles":[{"dest":"Data/a","size":4,"md5":"{{New}}"}]},
          {"dest":"{{Second}}","srcFiles":[{"dest":"Data/a","size":4,"md5":"{{Old}}",
             "chunkInfos":[{"start":0,"end":3,"md5":"{{Old}}"}]}],
           "dstFiles":[{"dest":"Data/b","size":4,"md5":"1f7690ebdd9b4caf8fab49ca1757bf27",
             "chunkInfos":[{"start":0,"end":3,"md5":"1f7690ebdd9b4caf8fab49ca1757bf27"}]},
             {"dest":"Data/empty","size":0,"md5":"{{Empty}}"}]},
          {"dest":"{{Third}}","srcFiles":[{"dest":"Data/a","size":4,"md5":"{{Old}}"},
             {"dest":"Data/input","size":4,"md5":"{{Old}}"}],
           "dstFiles":[{"dest":"Data/c","size":6,"md5":"e80b5017098950fc58aad83c8c14978e"}]}]}
        """;

    private static PunishRelease Full() => new(GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Official),
        "2.0.0", new string('f', 32), new GameManifest
        {
            Version = "2.0.0",
            Files = [
                new() { Path = "Data/a", Size = 4, Md5 = New.ToUpperInvariant() },
                new() { Path = "Data/b", Size = 4, Md5 = "1f7690ebdd9b4caf8fab49ca1757bf27" },
                new() { Path = "Data/c", Size = 6, Md5 = "e80b5017098950fc58aad83c8c14978e" },
                new() { Path = "Data/empty", Size = 0, Md5 = Empty },
                new() { Path = "PGR.exe", Size = 3, Md5 = "900150983cd24fb0d6963f7d28e17f72" },
            ],
        });

    private static KuroPatchConfig Patch() => new() { Size = 10, UnCompressSize = 14, IndexFileMd5 = new string('a', 32) };

    private static GamePatchPlan Parse(string body, KuroPatchConfig? patch = null, PunishRelease? full = null,
        CancellationToken ct = default) => PunishPatchManifest.Parse(Encoding.UTF8.GetBytes(body), full ?? Full(), patch ?? Patch(), BaseUrl, ct);

    [Fact]
    public void Parse_MatchesByNameAndPreservesEmptySourcesSharedOldFilesAndNewOutputs()
    {
        var full = Full();
        var plan = Parse(Body, full: full);

        Assert.Equal(BaseUrl, plan.BaseUrl);
        Assert.Equal(new string('a', 32), plan.IndexFileMd5);
        Assert.Empty(plan.DiffPackages);
        Assert.Empty(plan.ZipPackages);
        Assert.Equal("Data/retired.bin", Assert.Single(plan.DeleteFiles));
        Assert.Equal(new[] { First, Second, Third }, plan.DiffGroups.Select(g => g.Package.Path));
        var first = plan.DiffGroups[0];
        Assert.Empty(first.SourceFiles);
        var output = Assert.Single(first.DestinationFiles);
        Assert.Equal(("Data/a", 4L, New), (output.Path, output.Size, output.Md5));
        var second = plan.DiffGroups[1];
        Assert.Equal(BaseUrl + Second, second.Package.Url);
        Assert.Equal((2L, "187ef4436122d1cc2f40dc2b92f0eba0"), (second.Package.Size, second.Package.Md5));
        Assert.Equal(1L, Assert.Single(second.Package.ChunkInfos).End);
        var old = Assert.Single(second.SourceFiles);
        Assert.Equal(("Data/a", 4L, Old), (old.Path, old.Size, old.Md5));
        Assert.Equal(Old, Assert.Single(old.ChunkInfos).Md5);
        Assert.Equal("1f7690ebdd9b4caf8fab49ca1757bf27", Assert.Single(second.DestinationFiles[0].ChunkInfos).Md5);
        Assert.Equal(new[] { "Data/b", "Data/empty" }, second.DestinationFiles.Select(f => f.Path));
        Assert.Equal(new[] { "Data/a", "Data/input" }, plan.DiffGroups[2].SourceFiles.Select(f => f.Path));
        Assert.Equal(Old, plan.DiffGroups[2].SourceFiles[0].Md5);
        Assert.Null(full.Manifest.PatchPlan);
        Assert.Equal(New.ToUpperInvariant(), full.Manifest.Files[0].Md5);
    }

    [Theory]
    [InlineData("InvalidJson")]
    [InlineData("DuplicateRootField")]
    [InlineData("DuplicateGroupField")]
    [InlineData("DuplicateFileField")]
    [InlineData("UnknownRootField")]
    [InlineData("MissingDeletes")]
    [InlineData("WrongType")]
    [InlineData("MixedTypes")]
    [InlineData("UnknownGroupField")]
    [InlineData("MissingSourceList")]
    [InlineData("NullSourceList")]
    [InlineData("FromFolder")]
    [InlineData("BadChunk")]
    [InlineData("AmbiguousChunk")]
    [InlineData("DuplicateChunkField")]
    public void Parse_RejectsMalformedOrMixedSchemas(string sample)
    {
        var json = JsonNode.Parse(Body)!;
        var group = json["groupInfos"]![0]!;
        switch (sample)
        {
            case "UnknownRootField": json["zipInfos"] = null; break;
            case "MissingDeletes": json.AsObject().Remove("deleteFiles"); break;
            case "WrongType": json["applyTypes"]![0] = "patch"; break;
            case "MixedTypes": json["applyTypes"]!.AsArray().Add("zip"); break;
            case "UnknownGroupField": group["entries"] = null; break;
            case "MissingSourceList": group.AsObject().Remove("srcFiles"); break;
            case "NullSourceList": group["srcFiles"] = null; break;
            case "FromFolder": json["resource"]![0]!["fromFolder"] = "other/"; break;
            case "BadChunk": json["resource"]![0]!["chunkInfos"]![0]!["end"] = 0; break;
            case "AmbiguousChunk": json["resource"]![0]!["chunkInfos"]![0]!["offset"] = 1; break;
        }
        var body = sample switch
        {
            "InvalidJson" => "{",
            "DuplicateRootField" => Body.Replace("\"resource\":", "\"resource\":[],\"resource\":", StringComparison.Ordinal),
            "DuplicateGroupField" => Body.Replace("\"srcFiles\":", "\"srcFiles\":[],\"srcFiles\":", StringComparison.Ordinal),
            "DuplicateFileField" => Body.Replace("\"size\":", "\"size\":1,\"size\":", StringComparison.Ordinal),
            "DuplicateChunkField" => Body.Replace("\"start\":", "\"start\":9,\"start\":", StringComparison.Ordinal),
            _ => json.ToJsonString(),
        };
        Assert.Throws<InvalidDataException>(() => Parse(body));
    }

    [Theory]
    [InlineData("OtherExtension")]
    [InlineData("NoStem")]
    [InlineData("Subdirectory")]
    [InlineData("Traversal")]
    [InlineData("DuplicatePackage")]
    [InlineData("PackageAlias")]
    [InlineData("EmptyPackage")]
    [InlineData("UnknownPackage")]
    [InlineData("CaseMismatch")]
    [InlineData("DuplicateGroup")]
    [InlineData("OrphanPackage")]
    [InlineData("EmptyOutputs")]
    public void Parse_RequiresOneSafeNonemptyPackagePerGroupWithOutputs(string sample)
    {
        var json = JsonNode.Parse(Body)!;
        var patch = Patch();
        var package = json["resource"]![2]!;
        var group = json["groupInfos"]![2]!;
        void Rename(string name)
        {
            package["dest"] = name;
            group["dest"] = name;
        }

        switch (sample)
        {
            case "OtherExtension": Rename("x.krdiff"); break;
            case "NoStem": Rename(".krpdiff"); break;
            case "Subdirectory": Rename("folder/x.krpdiff"); break;
            case "Traversal": Rename("../x.krpdiff"); break;
            case "DuplicatePackage": Rename(First); break;
            case "PackageAlias": Rename(First.Replace("group", "GROUP", StringComparison.Ordinal)); break;
            case "EmptyPackage": package["size"] = 0; package["md5"] = Empty; patch.Size = 5; break;
            case "UnknownPackage": group["dest"] = "other.krpdiff"; break;
            case "CaseMismatch": group["dest"] = Third.ToUpperInvariant(); break;
            case "DuplicateGroup": group["dest"] = First; break;
            case "OrphanPackage": json["groupInfos"]!.AsArray().RemoveAt(2); patch.UnCompressSize = 8; break;
            case "EmptyOutputs": group["dstFiles"] = JsonNode.Parse("[]"); patch.UnCompressSize = 8; break;
        }
        Assert.Throws<InvalidDataException>(() => Parse(json.ToJsonString(), patch));
    }

    [Theory]
    [InlineData("UnknownTarget")]
    [InlineData("TargetCaseAlias")]
    [InlineData("TargetHash")]
    [InlineData("TargetSize")]
    [InlineData("DuplicateTarget")]
    [InlineData("SharedHash")]
    [InlineData("SharedSize")]
    [InlineData("RepeatedSource")]
    [InlineData("UnsafeSource")]
    [InlineData("SourceAsDirectory")]
    [InlineData("DeleteUnchanged")]
    [InlineData("DeleteSource")]
    [InlineData("DeleteDirectory")]
    [InlineData("UnsafeDelete")]
    [InlineData("DuplicateDelete")]
    [InlineData("ObjectDelete")]
    public void Parse_RejectsUnverifiedTargetsAmbiguousSourcesOrUnsafeDeletes(string sample)
    {
        var json = JsonNode.Parse(Body)!;
        var patch = Patch();
        var groups = json["groupInfos"]!;
        var target = groups[0]!["dstFiles"]![0]!;
        var sources = groups[2]!["srcFiles"]!;
        var deletes = json["deleteFiles"]!;
        switch (sample)
        {
            case "UnknownTarget": target["dest"] = "Data/other"; break;
            case "TargetCaseAlias": target["dest"] = "DATA/a"; break;
            case "TargetHash": target["md5"] = Old; break;
            case "TargetSize": target["size"] = 5; patch.UnCompressSize = 15; break;
            case "DuplicateTarget": groups[0]!["dstFiles"]![0] = JsonNode.Parse(groups[1]!["dstFiles"]![0]!.ToJsonString()); break;
            case "SharedHash": sources[0]!["md5"] = New; break;
            case "SharedSize": sources[0]!["size"] = 5; break;
            case "RepeatedSource": sources[1]!["dest"] = "Data/a"; break;
            case "UnsafeSource": sources[1]!["dest"] = "../input"; break;
            case "SourceAsDirectory": sources[1]!["dest"] = "Data/a/child"; break;
            case "DeleteUnchanged": deletes[0] = "pgr.EXE"; break;
            case "DeleteSource": deletes[0] = "data/input"; break;
            case "DeleteDirectory": deletes[0] = "Data"; break;
            case "UnsafeDelete": deletes[0] = "../outside"; break;
            case "DuplicateDelete": deletes.AsArray().Add("data/Retired.bin"); break;
            case "ObjectDelete": deletes[0] = JsonNode.Parse("{}"); break;
        }
        Assert.Throws<InvalidDataException>(() => Parse(json.ToJsonString(), patch));
    }

    [Theory]
    [InlineData(null, 14L)]
    [InlineData(9L, 14L)]
    [InlineData(11L, 14L)]
    [InlineData(10L, null)]
    [InlineData(10L, 13L)]
    [InlineData(10L, 15L)]
    public void Parse_RequiresExactDownloadAndOutputTotals(long? download, long? output)
    {
        var patch = Patch();
        patch.Size = download;
        patch.UnCompressSize = output;
        Assert.Throws<InvalidDataException>(() => Parse(Body, patch));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Parse_RejectsTotalsThatWouldWrapBackToDeclaredSize(bool download)
    {
        var json = JsonNode.Parse(Body)!;
        var full = Full();
        var patch = Patch();
        if (download)
        {
            json["resource"]![0]!.AsObject().Remove("chunkInfos");
            json["resource"]![0]!["size"] = long.MaxValue;
            json["resource"]![1]!["size"] = long.MaxValue;
            patch.Size = 3; // MaxValue + MaxValue + 5
        }
        else
        {
            foreach (var i in new[] { 0, 2 })
            {
                json["groupInfos"]![i]!["dstFiles"]![0]!["size"] = long.MaxValue;
                full.Manifest.Files[i].Size = long.MaxValue;
            }
            patch.UnCompressSize = 2; // MaxValue + 4 + MaxValue
        }
        Assert.Throws<InvalidDataException>(() => Parse(json.ToJsonString(), patch, full));
    }

    [Fact]
    public void Parse_PreCanceled_DoesNotReadMalformedPayload()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => Parse("{", ct: cts.Token));
    }
}

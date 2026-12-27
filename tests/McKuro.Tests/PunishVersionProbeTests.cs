using System.Net;
using System.Text.Json;
using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class PunishVersionProbeTests : IDisposable
{
    // 异常分支使用合成索引，特意放入不同版本的预下载节点，防止误取。
    private const string Index = """
        {
          "cdnList": [{"url":"https://cdn.example.invalid/"}],
          "bundles": {"default":{"resourcePacks":["default"]}},
          "resourcePacks": {"default":{"version":"7.0.0","indexFile":"sample/indexFile.json"}},
          "predownload": {"resourcePacks":{"default":{"version":"8.0.0"}}}
        }
        """;

    // 本地记录均按 KRLauncher 模型合成，并非取自用户的实际安装目录。
    private static string Record(string appId = "10012", string version = "7.0.0", string state = "",
        string bundleState = "", string pack = "default", string topVersion = "") => $$"""
        {
          "appId":"{{appId}}", "state":"{{state}}", "version":"{{topVersion}}",
          "bundles": {
            "default":{"version":"{{version}}", "state":"{{bundleState}}", "resourcePacks":["{{pack}}"]}
          }
        }
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("mckuro-pgr-").FullName;
    private const string DefaultPack = """{"packName":"default","version":"7.0.0"}""";
    private readonly IndexHandler _handler = new();
    private readonly HttpClient _client;
    private readonly PunishVersionProbe _probe;

    public PunishVersionProbeTests()
    {
        _client = new HttpClient(_handler);
        _probe = new PunishVersionProbe(GameCatalog.Default, new GameManifestLoader(_client));
    }

    public void Dispose()
    {
        _client.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class IndexHandler : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url)> Requests { get; } = [];
        public Func<CancellationToken, HttpResponseMessage> Respond { get; set; } = _ => Ok(Index);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.AbsoluteUri));
            return Task.FromResult(Respond(cancellationToken));
        }
    }

    private void Install(string? config, string? marker = null)
    {
        File.WriteAllText(Path.Combine(_root, "PGR.exe"), "synthetic");
        if (config is not null)
        {
            File.WriteAllText(Path.Combine(_root, "launcherDownloadConfig.json"), config);
        }
        if (marker is not null)
        {
            var dir = Directory.CreateDirectory(Path.Combine(_root, "launcherDownloadConfig"));
            File.WriteAllText(Path.Combine(dir.FullName, "default.json"), marker);
        }
    }

    private (string Path, string? Content, DateTime Modified)[] Snapshot() =>
        Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => (path, File.Exists(path) ? File.ReadAllText(path) : null, File.GetLastWriteTimeUtc(path)))
            .ToArray();

    [Theory]
    [InlineData(KuroGame.Waves, GameServerType.Official)]
    [InlineData(KuroGame.Waves, GameServerType.Bilibili)]
    [InlineData(KuroGame.Waves, GameServerType.Global)]
    [InlineData(KuroGame.Punish, GameServerType.Official)]
    [InlineData(KuroGame.Punish, GameServerType.Bilibili)]
    [InlineData(KuroGame.Punish, GameServerType.Global)]
    [InlineData(KuroGame.Punish, GameServerType.Tw)]
    public async Task ReleaseSnapshot_ResolvesExpectedBundleAndVersion(KuroGame game, GameServerType server)
    {
        // 仅保留七个公开索引的正式组合、包名和版本，内容相同的渠道共享一份摘要。
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Official", "indexes.json")));
        var sample = json.RootElement.GetProperty(game.ToString());
        var channel = GameCatalog.Default.ResolveChannel(game, server);
        Assert.Contains($"{channel.GameId}/{channel.ServerCode}", sample.GetProperty("channels").EnumerateArray().Select(c => c.GetString()));
        _handler.Respond = _ => Ok(sample.GetProperty("index").GetRawText());
        if (game == KuroGame.Punish)
        {
            Assert.Equal(new PunishVersionResult(PunishVersionStatus.NoDirectory, "7.0.0"), await _probe.CheckAsync(server, null));
        }
        else
        {
            var index = await new GameManifestLoader(_client).LoadResourcePackIndexAsync(channel.IndexUrl);
            Assert.NotNull(index?.Bundles);
            Assert.NotNull(index.ResourcePacks);
            foreach (var name in new[] { "HD", "SD", "UHD" })
            {
                var pack = name.ToLowerInvariant();
                Assert.Equal(new[] { "common", pack }, index.Bundles[name].ResourcePacks);
                Assert.Equal("4.0.0", index.ResourcePacks[pack].Version);
            }
            Assert.Equal("4.0.0", index.ResourcePacks["common"].Version);
        }
        Assert.Equal((HttpMethod.Get, channel.IndexUrl), Assert.Single(_handler.Requests));
    }

    private sealed class FixtureCatalog(GameProfile profile) : IGameCatalog
    {
        public IReadOnlyList<GameProfile> Games { get; } = [profile];
        public GameProfile Get(KuroGame game) => Games.Single(p => p.Game == game);
        public GameChannelProfile ResolveChannel(KuroGame game, GameServerType server) => Get(game).Channels[server];
    }

    [Fact]
    public async Task InjectedProfile_UsesConfiguredExecutableAcrossRootChanges()
    {
        var profile = _probe.Profile with { ExeName = "Fixture.exe" };
        var probe = new PunishVersionProbe(new FixtureCatalog(profile), new GameManifestLoader(_client));
        var root = _root;
        var paths = new GamePathResolver(profile, () => root);
        Install(Record(), DefaultPack);
        Assert.Equal(PunishVersionStatus.NotInstalled, (await probe.CheckAsync(GameServerType.Official, paths.GameRootDir)).Status);
        root = Directory.CreateDirectory(Path.Combine(_root, "second")).FullName;
        File.WriteAllText(Path.Combine(root, "Fixture.exe"), "fixture");
        File.WriteAllText(Path.Combine(root, "launcherDownloadConfig.json"), Record());
        Directory.CreateDirectory(Path.Combine(root, "launcherDownloadConfig"));
        File.WriteAllText(Path.Combine(root, "launcherDownloadConfig/default.json"), DefaultPack);
        Assert.True(paths.IsGameInstalled);
        Assert.Equal(PunishVersionStatus.Current, (await probe.CheckAsync(GameServerType.Official, paths.GameRootDir)).Status);
    }

    [Theory]
    [InlineData(GameServerType.Official, "G148", "official")]
    [InlineData(GameServerType.Bilibili, "G148", "bilibili")]
    [InlineData(GameServerType.Global, "G143", "en")]
    [InlineData(GameServerType.Tw, "G279", "tw")]
    public async Task NoDirectory_RequestsOnlySelectedReleaseIndex(GameServerType server, string game, string code)
    {
        var result = await _probe.CheckAsync(server, null);

        Assert.Equal(new PunishVersionResult(PunishVersionStatus.NoDirectory, "7.0.0"), result);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal((HttpMethod.Get, GameCatalog.Default.ResolveChannel(KuroGame.Punish, server).IndexUrl), request);
        Assert.EndsWith($"/{game}/{code}/index.json", request.Url, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(GameServerType.Unknown)]
    [InlineData(GameServerType.WeGame)]
    public async Task UnsupportedServer_DoesNotDefaultToOfficial(GameServerType server)
    {
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Failed), await _probe.CheckAsync(server, null));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task HttpFailure_UsesOnlySameChannelBackup()
    {
        _handler.Respond = _ => _handler.Requests.Count == 1 ? new(HttpStatusCode.ServiceUnavailable) : Ok(Index);
        var channel = GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Tw);

        var result = await _probe.CheckAsync(GameServerType.Tw, " ");

        Assert.Equal(new PunishVersionResult(PunishVersionStatus.NoDirectory, "7.0.0"), result);
        Assert.Collection(_handler.Requests,
            r => Assert.Equal((HttpMethod.Get, channel.IndexUrl), r),
            r => Assert.Equal((HttpMethod.Get, channel.BackupIndexUrl), r));
    }

    [Theory]
    [InlineData("Network")]
    [InlineData("Http")]
    [InlineData("Timeout")]
    [InlineData("MalformedJson")]
    public async Task UnavailableIndexes_ReturnFailed(string failure)
    {
        _handler.Respond = _ => failure switch
        {
            "Network" => throw new HttpRequestException(),
            "Http" => new HttpResponseMessage(HttpStatusCode.BadGateway),
            "Timeout" => throw new TaskCanceledException(),
            _ => Ok("{"),
        };
        var channel = GameCatalog.Default.ResolveChannel(KuroGame.Punish, GameServerType.Global);

        var result = await _probe.CheckAsync(GameServerType.Global, _root);

        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Failed), result);
        Assert.Collection(_handler.Requests,
            r => Assert.Equal((HttpMethod.Get, channel.IndexUrl), r),
            r => Assert.Equal((HttpMethod.Get, channel.BackupIndexUrl), r));
    }

    [Theory]
    [InlineData("LegacyOnly")]
    [InlineData("NullBundle")]
    [InlineData("WrongLink")]
    [InlineData("ExtraLink")]
    [InlineData("MissingPack")]
    [InlineData("NullPack")]
    [InlineData("InvalidVersion")]
    public async Task InvalidReleaseIndex_NeverGuessesVersion(string sample)
    {
        var body = sample switch
        {
            "LegacyOnly" => """{"default":{"version":"7.0.0"}}""",
            "NullBundle" => """{"bundles":{"default":null},"resourcePacks":{"default":{"version":"7.0.0"}}}""",
            "WrongLink" => Index.Replace("[\"default\"]", "[\"common\"]", StringComparison.Ordinal),
            "ExtraLink" => Index.Replace("[\"default\"]", "[\"default\",\"hd\"]", StringComparison.Ordinal),
            "MissingPack" => """{"bundles":{"default":{"resourcePacks":["default"]}},"resourcePacks":{}}""",
            "NullPack" => """{"bundles":{"default":{"resourcePacks":["default"]}},"resourcePacks":{"default":null}}""",
            _ => Index.Replace("7.0.0", "7.0.0-beta", StringComparison.Ordinal),
        };
        _handler.Respond = _ => Ok(body);

        var result = await _probe.CheckAsync(GameServerType.Official, null);

        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Failed), result);
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task PreCancelled_SendsNothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _probe.CheckAsync(GameServerType.Official, null, cts.Token));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task CancelDuringRequest_ReachesHttpAndSkipsBackup()
    {
        using var cts = new CancellationTokenSource();
        _handler.Respond = token =>
        {
            cts.Cancel();
            Assert.True(token.IsCancellationRequested);
            token.ThrowIfCancellationRequested();
            return Ok(Index);
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _probe.CheckAsync(GameServerType.Global, null, cts.Token));
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task NoPunishExecutable_IgnoresOtherGameAndDoesNotCreateMissingDirectory()
    {
        File.WriteAllText(Path.Combine(_root, "Wuthering Waves.exe"), "synthetic");
        File.WriteAllText(Path.Combine(_root, "launcherDownloadConfig.json"), Record());
        var before = Snapshot();
        var expected = new PunishVersionResult(PunishVersionStatus.NotInstalled, "7.0.0");

        Assert.Equal(expected, await _probe.CheckAsync(GameServerType.Official, _root));
        Assert.Equal(expected, await _probe.CheckAsync(GameServerType.Official, Path.Combine(_root, "missing")));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(GameServerType.Official, "10012", "7.0.0", PunishVersionStatus.Current)]
    [InlineData(GameServerType.Bilibili, "10011", "6.99.0", PunishVersionStatus.UpdateAvailable)]
    [InlineData(GameServerType.Global, "50015", "7.0.1", PunishVersionStatus.Newer)]
    [InlineData(GameServerType.Tw, "50016", "7.0.0.0", PunishVersionStatus.Current)]
    public async Task StableRecord_ComparesWithoutWrites(GameServerType server, string appId, string version, PunishVersionStatus status)
    {
        Install(Record(appId, version), $$"""{"packName":"default","version":"{{version}}"}""");
        var before = Snapshot();

        var result = await _probe.CheckAsync(server, _root);

        Assert.Equal(new PunishVersionResult(status, "7.0.0", version)
        {
            RecordSource = PunishRecordSource.OfficialBundleAndPack,
            PredownloadVersion = status == PunishVersionStatus.Current ? "8.0.0" : null,
        }, result);
        Assert.Equal(before, Snapshot());
        Assert.Single(_handler.Requests);
    }

    [Fact]
    public async Task CompleteBundleWithMarker_UsesNumericComparison()
    {
        Install(Record(version: "7.9.0"), """{"packName":"default","version":"7.9.0"}""");
        _handler.Respond = _ => Ok(Index.Replace("7.0.0", "7.10.0", StringComparison.Ordinal));

        var result = await _probe.CheckAsync(GameServerType.Official, _root);

        Assert.Equal(new PunishVersionResult(PunishVersionStatus.UpdateAvailable, "7.10.0", "7.9.0")
            { RecordSource = PunishRecordSource.OfficialBundleAndPack }, result);
    }

    [Theory]
    [InlineData(GameServerType.Official, "10012", "7.0.0")]
    [InlineData(GameServerType.Bilibili, "10011", "4.9.0")]
    [InlineData(GameServerType.Global, "50015", "8.0.0")]
    [InlineData(GameServerType.Tw, "50016", "4.9.1")]
    public async Task DeclaredPackWithoutMarker_IsNotAnInstalledVersion(GameServerType server, string id, string version)
    {
        Install(Record(id, version, topVersion: version));
        var before = Snapshot();
        var result = await _probe.CheckAsync(server, _root);
        Assert.Null(result.InstalledVersion);
        Assert.Equal(PunishVersionStatus.MissingPackRecord, result.Status);
        Assert.Equal("7.0.0", result.ServerVersion);
        Assert.Equal(PunishRecordSource.OfficialBundle, result.RecordSource);
        Assert.Equal(before, Snapshot());
        Assert.Single(_handler.Requests);
    }

    [Theory]
    [InlineData("case")]
    [InlineData("commas")]
    public async Task OfficialPackSpellingAndTrailingCommas_AreReadWithoutRewriting(string format)
    {
        if (format == "case") Install(Record(pack: "Default"), """{"packName":"DEFAULT","version":"7.0.0"}""");
        else Install(Record().TrimEnd()[..^1] + ",}", """{"packName":"default","version":"7.0.0",}""");
        var before = Snapshot();
        var result = await _probe.CheckAsync(GameServerType.Official, _root);
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Current, "7.0.0", "7.0.0")
            { RecordSource = PunishRecordSource.OfficialBundleAndPack, PredownloadVersion = "8.0.0" }, result);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task SwitchingChannels_DoesNotReusePreviousVersions()
    {
        Install(Record(appId: "50015"), """{"packName":"default","version":"7.0.0"}""");
        var global = await _probe.CheckAsync(GameServerType.Global, _root);
        _handler.Respond = _ => Ok(Index.Replace("7.0.0", "7.1.0", StringComparison.Ordinal));
        var tw = await _probe.CheckAsync(GameServerType.Tw, _root);

        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Current, "7.0.0", "7.0.0")
            { RecordSource = PunishRecordSource.OfficialBundleAndPack, PredownloadVersion = "8.0.0" }, global);
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.1.0"), tw);
        Assert.Collection(_handler.Requests,
            r => Assert.EndsWith("/G143/en/index.json", r.Url, StringComparison.Ordinal),
            r => Assert.EndsWith("/G279/tw/index.json", r.Url, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("appId")]
    [InlineData("escaped")]
    [InlineData("state")]
    [InlineData("bundle")]
    [InlineData("pack")]
    [InlineData("marker")]
    public async Task DuplicateChannelOrVersion_IsNotEvidenceEvenWhenLastValueMatches(string sample)
    {
        var config = sample switch
        {
            "appId" => Record().Replace("\"appId\":", "\"appId\":\"50015\",\"appId\":", StringComparison.Ordinal),
            "escaped" => Record().Insert(1, "\"app\\u0049d\":\"10011\","),
            "state" => Record().Insert(1, "\"state\":\"moving\","),
            "bundle" => Record().Replace("\"default\":", "\"default\":null,\"default\":", StringComparison.Ordinal),
            "pack" => Record().Replace("\"resourcePacks\":", "\"resourcePacks\":[\"other\"],\"resourcePacks\":", StringComparison.Ordinal),
            _ => Record(),
        };
        Install(config, sample == "marker" ? """{"packName":"default","version":"6.9.0","version":"7.0.0"}""" : DefaultPack);
        var before = Snapshot();
        var result = await _probe.CheckAsync(GameServerType.Official, _root);
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.0.0"), result);
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargeRecords_AreBoundedWithoutRejectingOrdinaryExtensions(bool marker)
    {
        var json = Record().Insert(1, "\"extra\":{\"future\":true},");
        const string pack = """{"packName":"default","version":"7.0.0","extra":"future"}""";
        Install(json, pack);
        var ordinary = await _probe.CheckAsync(GameServerType.Official, _root);
        Assert.Equal(PunishRecordSource.OfficialBundleAndPack, ordinary.RecordSource);
        var large = new string(' ', 1024 * 1024);
        Install(marker ? json : json + large, marker ? pack + large : pack);
        var result = await _probe.CheckAsync(GameServerType.Official, _root);
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.0.0"), result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LinkedInstallOrMarkerDirectory_DoesNotSupplyVersionEvidence(bool marker)
    {
        var external = Directory.CreateDirectory(Path.Combine(_root, "external")).FullName;
        File.WriteAllText(Path.Combine(external, "PGR.exe"), "inert");
        File.WriteAllText(Path.Combine(external, "launcherDownloadConfig.json"), Record());
        Directory.CreateDirectory(Path.Combine(external, "launcherDownloadConfig"));
        File.WriteAllText(Path.Combine(external, "launcherDownloadConfig/default.json"), DefaultPack);
        Assert.Equal(PunishVersionStatus.Current, (await _probe.CheckAsync(GameServerType.Official, external)).Status);
        var link = await PunishTestLink.CreateAsync(_root);
        if (marker)
        {
            Install(Record(), DefaultPack);
            Assert.Equal(PunishVersionStatus.Current, (await _probe.CheckAsync(GameServerType.Official, _root)).Status);
            Directory.Move(Path.Combine(_root, "launcherDownloadConfig"), Path.Combine(_root, "saved"));
            File.WriteAllText(Path.Combine(external, "default.json"), DefaultPack);
            Directory.Move(link, Path.Combine(_root, "launcherDownloadConfig"));
        }
        var result = await _probe.CheckAsync(GameServerType.Official, marker ? _root : link);
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.0.0"), result);
    }

    [Theory]
    [InlineData("cache-only")]
    [InlineData("invalid-unicode")]
    [InlineData("invalid-key")]
    [InlineData("bad-id")]
    [InlineData("invalid-state")]
    public async Task DownloadState_AloneOrUnreadable_IsNotEvidence(string fault)
    {
        if (fault == "cache-only") Install(null);
        else Install(Record(), DefaultPack);
        var cache = Directory.CreateDirectory(Path.Combine(_root, "launcherDownload"));
        File.WriteAllText(Path.Combine(cache.FullName, "launcherDownloadConfig.json"), fault switch
        {
            "cache-only" => """{"appId":"10012","version":"7.0.0","state":"download_completed"}""",
            "invalid-unicode" => """{"appId":"10012","state":"\uD809"}""",
            "invalid-key" => """{"appId":"10012","packStates":{"\uD809":{}}}""",
            "bad-id" => """{"appId":10012,"state":""}""",
            _ => """{"appId":"10012","state":null}""",
        });
        var before = Snapshot();
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.0.0"),
            await _probe.CheckAsync(GameServerType.Official, _root));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData("link")]
    [InlineData("file")]
    [InlineData("directory")]
    public async Task DownloadState_RejectsRedirectsAndWrongEntryTypes(string fault)
    {
        Install(Record(), DefaultPack);
        var cache = Path.Combine(_root, "launcherDownload");
        Assert.Equal(PunishVersionStatus.Current, (await _probe.CheckAsync(GameServerType.Official, _root)).Status);
        if (fault == "link")
        {
            var external = Directory.CreateDirectory(Path.Combine(_root, "external"));
            File.WriteAllText(Path.Combine(external.FullName, "launcherDownloadConfig.json"), """{"appId":"10012","state":""}""");
            Directory.Move(await PunishTestLink.CreateAsync(_root), cache);
        }
        else if (fault == "file") File.WriteAllText(cache, "not a folder");
        else Directory.CreateDirectory(Path.Combine(cache, "launcherDownloadConfig.json"));
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.0.0"),
            await _probe.CheckAsync(GameServerType.Official, _root));
    }

    [Theory]
    [InlineData(GameServerType.Official, "10012")]
    [InlineData(GameServerType.Bilibili, "10011")]
    [InlineData(GameServerType.Global, "50015")]
    [InlineData(GameServerType.Tw, "50016")]
    public async Task DownloadState_UsesResourceIdAndNeverPromotesCachedVersion(GameServerType server, string id)
    {
        Install(Record(id), DefaultPack);
        var cache = Directory.CreateDirectory(Path.Combine(_root, "launcherDownload"));
        var state = Path.Combine(cache.FullName, "launcherDownloadConfig.json");
        File.WriteAllText(state, $$"""{"appId":"{{id}}","version":"7.1.0","state":"","bundleStates":null,"packStates":null}""");
        var before = Snapshot();
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Current, "7.0.0", "7.0.0")
            { RecordSource = PunishRecordSource.OfficialBundleAndPack, PredownloadVersion = "8.0.0" }, await _probe.CheckAsync(server, _root));
        Assert.Equal(before, Snapshot());
        File.WriteAllText(state, $$"""{"appId":"{{id}}","version":"7.1.0","state":"moving"}""");
        before = Snapshot();
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.OfficialInstallPending, "7.0.0"),
            await _probe.CheckAsync(server, _root));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("mixed")]
    [InlineData("staging")]
    [InlineData("pack-file")]
    public async Task VersionCheck_RejectsUnusableRootsJustLikeUpdatePreview(string sample)
    {
        Install(Record());
        var root = _root;
        if (sample == "empty") File.WriteAllText(Path.Combine(root, "PGR.exe"), "");
        if (sample == "mixed") File.WriteAllText(Path.Combine(root, "Wuthering Waves.exe"), "other");
        if (sample == "pack-file") File.WriteAllText(Path.Combine(root, "launcherDownloadConfig"), "not a folder");
        if (sample == "staging")
        {
            root = Directory.CreateDirectory(Path.Combine(root, ".McKuro-PGR", "files")).FullName;
            File.WriteAllText(Path.Combine(root, "PGR.exe"), "inert");
            File.WriteAllText(Path.Combine(root, "launcherDownloadConfig.json"), Record());
        }
        var before = Snapshot();
        var result = await _probe.CheckAsync(GameServerType.Official, root);
        Assert.Equal(PunishVersionStatus.Unknown, result.Status);
        Assert.Null(result.InstalledVersion);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task DirectoryInsteadOfMarker_IsNotATrustedInstall()
    {
        Install(Record());
        Directory.CreateDirectory(Path.Combine(_root, "launcherDownloadConfig", "default.json"));
        var before = Snapshot();

        var result = await _probe.CheckAsync(GameServerType.Official, _root);

        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.0.0"), result);
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(GameServerType.Bilibili, "10012")]
    [InlineData(GameServerType.Official, "10003")]
    [InlineData(GameServerType.Global, "50016")]
    [InlineData(GameServerType.Tw, "50004")]
    [InlineData(GameServerType.Tw, "50015")]
    public async Task OtherChannelOrSharedLauncherId_IsUnknown(GameServerType server, string otherId)
    {
        Install(Record(otherId), """{"packName":"default","version":"7.0.0"}""");
        var result = await _probe.CheckAsync(server, _root);
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.0.0"), result);
    }

    [Theory]
    [InlineData("moving", "")]
    [InlineData("", "repairing")]
    public async Task UnfinishedInstalledRecord_TakesPriorityOverMatchingVersion(string state, string bundleState)
    {
        Install(Record(state: state, bundleState: bundleState), DefaultPack);
        var before = Snapshot();
        Assert.Equal(new PunishVersionResult(PunishVersionStatus.OfficialInstallPending, "7.0.0"),
            await _probe.CheckAsync(GameServerType.Official, _root));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData("ExeOnly")]
    [InlineData("MarkerOnly")]
    [InlineData("BrokenConfig")]
    [InlineData("MissingIdentity")]
    [InlineData("LegacyOnly")]
    [InlineData("UnknownState")]
    [InlineData("NullState")]
    [InlineData("WrongLink")]
    [InlineData("BadVersion")]
    [InlineData("TopConflict")]
    [InlineData("MarkerConflict")]
    [InlineData("WrongMarker")]
    [InlineData("BrokenMarker")]
    public async Task InsufficientOrConflictingEvidence_RemainsUnknownAndUntouched(string sample)
    {
        var config = sample switch
        {
            "ExeOnly" or "MarkerOnly" => null,
            "BrokenConfig" => "{",
            "MissingIdentity" => Record(appId: ""),
            "LegacyOnly" => """{"appId":"10012","version":"7.0.0"}""",
            "UnknownState" => Record(state: "unrecognized"),
            "NullState" => Record().Replace("\"state\":\"\"", "\"state\":null", StringComparison.Ordinal),
            "WrongLink" => Record(pack: "common"),
            "BadVersion" => Record(version: "7..0"),
            "TopConflict" => Record(topVersion: "7.1.0"),
            _ => Record(),
        };
        var marker = sample switch
        {
            "ExeOnly" => null,
            "MarkerConflict" => """{"packName":"default","version":"6.9.0"}""",
            "WrongMarker" => """{"packName":"hd","version":"7.0.0"}""",
            "BrokenMarker" => "{",
            _ => DefaultPack,
        };
        Install(config, marker);
        var before = Snapshot();

        var result = await _probe.CheckAsync(GameServerType.Official, _root);

        Assert.Equal(new PunishVersionResult(PunishVersionStatus.Unknown, "7.0.0"), result);
        Assert.Equal(before, Snapshot());
    }
}

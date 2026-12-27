using McKuro.Core.Models.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace McKuro.Core.Services.Game;

public enum OfficialAssociationStatus
{
    Associated,
    NotConfirmed,
    WrongChannelOrGame,
    NoDirectory,
}

public sealed record OfficialAssociationResult(OfficialAssociationStatus Status, string? GameDirectory = null, string? Version = null);

/// <summary>
/// P3 官方统一启动器互操作编排：
/// 默认只读发现与展示；只有用户在设置页明确开启“使用官方分包端点”时才更新 OfficialLauncherGameCatalog。
/// 目录关联只写 McKuro 自己的对应游戏/渠道 GameSettings，不写官方目录、不写注册表。
/// </summary>
public sealed class OfficialLauncherService
{
    private readonly OfficialLauncherLocator _locator;
    private readonly OfficialLauncherConfigReader _reader;
    private readonly OfficialLauncherGameCatalog _catalog;
    private readonly ISettingsService _settings;
    private readonly ILogger<OfficialLauncherService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private OfficialLauncherBootstrap? _lastBootstrap;

    public OfficialLauncherService(
        OfficialLauncherLocator locator,
        OfficialLauncherConfigReader reader,
        OfficialLauncherGameCatalog catalog,
        ISettingsService settings,
        ILogger<OfficialLauncherService>? logger = null)
    {
        _locator = locator;
        _reader = reader;
        _catalog = catalog;
        _settings = settings;
        _logger = logger ?? NullLogger<OfficialLauncherService>.Instance;
    }

    public string? ActiveLauncherDirectory => _lastBootstrap?.SourceDirectory;
    public bool IsOfficialEndpointsEnabled => _catalog.IsEnabled;
    public string CurrentDirectory => _settings.Current.OfficialLauncherDir;
    public bool EndpointsPreference => _settings.Current.UseOfficialLauncherEndpoints;

    public async Task<OfficialLauncherBootstrap?> RefreshAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var s = _settings.Current;
            var known = new List<string?>
            {
                s.ForGame(KuroGame.Waves).GameRootDir,
            };
            foreach (var server in Enum.GetValues<GameServerType>())
            {
                var p = s.ForGame(KuroGame.Punish);
                var saved = p.ServerType == server ? p.GameRootDir : null;
                if (saved is not null) known.Add(saved);
            }

            var found = await _locator.LocateAsync(s.OfficialLauncherDir, known, ct).ConfigureAwait(false);
            _lastBootstrap = found;
            ApplyEndpointOverrideLocked(found);
            return found;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void ApplyEndpointOverride()
    {
        ApplyEndpointOverrideLocked(_lastBootstrap);
    }

    public void SetDirectoryPreference(string directory)
    {
        _settings.Current.OfficialLauncherDir = (directory ?? "").Trim();
        _settings.Save();
    }

    public void SetEndpointPreference(bool enabled)
    {
        _settings.Current.UseOfficialLauncherEndpoints = enabled;
        _settings.Save();
        ApplyEndpointOverride();
    }

    private void ApplyEndpointOverrideLocked(OfficialLauncherBootstrap? bootstrap)
    {
        var enabled = _settings.Current.UseOfficialLauncherEndpoints && bootstrap is not null;
        _catalog.SetOfficialConfiguration(bootstrap, bootstrap?.SourceDirectory, enabled);
    }

    /// <summary>
    /// 返回指定游戏所有预设渠道中，在官方配置与本地安装记录双向核实后找到的目录。
    /// 一个渠道若有多个不同安装目录证据，全部列出，不静默任选。
    /// </summary>
    public IReadOnlyList<OfficialInstalledGame> FindInstalledGames(OfficialLauncherBootstrap bootstrap, KuroGame game)
    {
        var profile = _catalog.Get(game);
        var results = new List<OfficialInstalledGame>();
        foreach (var channel in profile.Channels.Values.OrderBy(c => c.ServerType))
        {
            results.AddRange(_locator.FindInstalledGames(bootstrap, profile, channel));
        }
        return results;
    }

    public async Task<OfficialInstalledGame?> FindInstallationAsync(KuroGame game, CancellationToken ct = default)
    {
        var settings = _settings.Current;
        var profile = settings.ForGame(game);
        var waves = game == KuroGame.Waves;
        if (!(waves ? settings.WavesGameEnabled : settings.PunishGameEnabled)
            || !string.IsNullOrWhiteSpace(profile.GameRootDir)) return null;
        var server = profile.ServerType;
        var bootstrap = await _locator.LocateAsync(settings.OfficialLauncherDir,
            [settings.ForGame(waves ? KuroGame.Punish : KuroGame.Waves).GameRootDir], ct).ConfigureAwait(false);
        if (bootstrap is null) return null;

        var matches = FindInstalledGames(bootstrap, game)
            .Where(item => (waves && server == GameServerType.Unknown) || item.Server == server).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    /// <summary>
    /// 把已从官方启动器核实出的游戏目录关联到 McKuro 对应游戏与渠道设置。
    /// 关联前再次现场核验：目录内主程序 + launcherDownloadConfig.json 的 appId 匹配该渠道 resId 且无瞬态状态。
    /// 拒绝把别的游戏、B服记录、跨目录重定向或未确认目录写进设置。
    /// </summary>
    public OfficialAssociationResult AssociateDirectory(KuroGame game, GameServerType server, string? gameDirectory)
    {
        if (!OfficialLauncherLocator.TryCanonicalDirectory(gameDirectory ?? "", out var canonical))
        {
            return new OfficialAssociationResult(OfficialAssociationStatus.NoDirectory);
        }

        var profile = _catalog.Get(game);
        var channel = profile.FindChannel(server);
        if (channel is null || !OfficialLauncherLocator.IsMatchingGameDirectory(canonical, profile, channel))
        {
            // 区分「目录里其实是另一个游戏/渠道的记录」和「没有记录」供 UI 明确提示。
            var status = HasDifferentGameEvidence(canonical, game)
                ? OfficialAssociationStatus.WrongChannelOrGame
                : OfficialAssociationStatus.NotConfirmed;
            return new OfficialAssociationResult(status, canonical);
        }

        var target = _settings.Current.ForGame(game);
        target.ServerType = channel.ServerType;
        target.GameRootDir = canonical;
        _settings.Save();
        return new OfficialAssociationResult(OfficialAssociationStatus.Associated, canonical);
    }

    private static bool HasDifferentGameEvidence(string dir, KuroGame targetGame)
    {
        try
        {
            foreach (var profile in GameCatalog.Default.Games)
            {
                var exe = Path.Combine(dir, profile.ExeName);
                if (!File.Exists(exe)) continue;
                var cfg = Path.Combine(dir, OfficialLauncherRecordService.InstalledConfigFileName);
                if (!File.Exists(cfg)) continue;
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(cfg),
                    new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false });
                if (doc.RootElement.TryGetProperty("appId", out var id) && id.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    var appId = id.GetString();
                    if (targetGame == KuroGame.Waves && appId != "10003" && appId is { Length: > 0 }) return true;
                    if (targetGame == KuroGame.Punish && appId is "10003" or "10004") return true;
                }
            }
        }
        catch { }
        return false;
    }
}

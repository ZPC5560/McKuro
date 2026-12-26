using McKuro.Core.Models.Game;
using McKuro.Core.Services.Settings;
using Microsoft.Extensions.Logging;

namespace McKuro.Core.Services.Game;

public sealed partial class GameUpdater
{
    private static readonly PackageStateStore SharedPackageStateStore = new();

    private async Task ClearCompletedMinimalRecordIfLandedAsync(string root, GameServerType serverType)
    {
        var record = ReadMinimalInstallRecord(root);
        if (record is not { OmittedPaths.Count: > 0 } || record.ServerType != serverType) return;
        var bundle = ResourceLevelPlanner.LevelToBundleName(ResolveResourceLevel(_settings?.Current));
        if (!string.Equals(record.Bundle, bundle, StringComparison.Ordinal)
            || !string.Equals(record.Version, ReadInstalledVersion(root), StringComparison.Ordinal)) return;
        if (!record.OmittedPaths.All(rel => File.Exists(GameFilePath.CombineUnderRoot(root, rel)))) return;
        SetMinimalInstallRecord(root, null);
        await SyncPackageStateAfterInstallAsync(root, bundle, null).ConfigureAwait(false);
    }

    /// <summary>
    /// 按设置与本地落地规格组装启动命令行（P4 灰度开关开启且为鸣潮时才可能附加 -krpkg）。
    /// </summary>
    internal string BuildLaunchCommandLineWithPackageType()
    {
        var s = _settings?.Current;
        var baseCommand = LaunchArguments.Build(s?.UseDx11 == true, ResolveResourceLevel(s), s?.StartGameArguments);
        if (s?.SyncPackageTypeToGame != true || !_paths.Profile.SupportsPackageType || _paths.Profile.Game != KuroGame.Waves)
            return baseCommand;

        var root = _paths.GameRootDir;
        var bundle = ResourceLevelPlanner.LevelToBundleName(ResolveResourceLevel(s));
        var packageStatePath = _paths.Profile.PackageStatePath ?? "Client/Saved/LauncherBridge/PackageState.json";
        var recorded = string.IsNullOrWhiteSpace(root)
            ? null
            : SharedPackageStateStore.ReadAsync(root, packageStatePath, bundle).GetAwaiter().GetResult();
        var landed = GetLandedPackageTypeSync();
        var resolved = PackageTypeSyncPolicy.ResolveLaunchPackageType(
            true, _paths.Profile.SupportsPackageType, _paths.Profile.Game, landed, recorded);
        if (resolved is null) return baseCommand;
        return LaunchArguments.BuildWithPackageType(
            s?.UseDx11 == true, ResolveResourceLevel(s), resolved, s?.StartGameArguments);
    }

    /// <summary>读取本地可验证的当前落地规格（不查远端，只读本地精简记录与已装版本）。</summary>
    public GamePackageType? GetLandedPackageTypeSync()
    {
        var root = _paths.GameRootDir;
        if (string.IsNullOrWhiteSpace(root) || !_paths.IsGameInstalled || ReadIncompleteInstall(root)) return null;
        var bundle = ResourceLevelPlanner.LevelToBundleName(ResolveResourceLevel(_settings?.Current));
        var record = ReadMinimalInstallRecord(root);
        return PackageTypeSyncPolicy.ResolveLandedType(
            bundle, ReadInstalledVersion(root), record?.Bundle, record?.Version, record?.OmittedPaths?.Count ?? 0,
            ReadIncompleteInstall(root));
    }

    /// <summary>
    /// 用户明确选择规格后尝试同步到游戏 PackageState.json。
    /// 安全规则：仅当本地文件已按该规格落地才写入；未补齐/未安装时不写文件，返回 false 提示需先完成安装或补全。
    /// </summary>
    public async Task<bool> ApplyPackageTypePreferenceAsync(PredownloadSpec spec, CancellationToken ct = default)
    {
        var s = _settings?.Current;
        if (s is null) return false;
        s.PackageTypePreference = PackageStateStore.ToValue(PackageTypeSyncPolicy.FromPredownloadSpec(spec)) ?? "max";
        if (!s.SyncPackageTypeToGame || !_paths.Profile.SupportsPackageType || _paths.Profile.Game != KuroGame.Waves) return false;
        _settings!.Save();

        var root = _paths.GameRootDir;
        var target = PackageTypeSyncPolicy.FromPredownloadSpec(spec)!.Value;
        var landed = GetLandedPackageTypeSync();
        if (!PackageTypeSyncPolicy.CanApplyPreferenceNow(target, landed) || string.IsNullOrWhiteSpace(root)) return false;

        var bundle = ResourceLevelPlanner.LevelToBundleName(ResolveResourceLevel(s));
        var rel = _paths.Profile.PackageStatePath ?? "Client/Saved/LauncherBridge/PackageState.json";
        return await SharedPackageStateStore.WriteAsync(root, rel, bundle, target, ct).ConfigureAwait(false);
    }

    /// <summary>正式安装成功（已按完整或精简集合落盘校验）后同步 PackageState.json。失败只记日志不推翻已校验安装。</summary>
    private async Task SyncPackageStateAfterInstallAsync(string root, string bundleName, HashSet<string>? omittedPaths)
    {
        var s = _settings?.Current;
        if (s?.SyncPackageTypeToGame != true || !_paths.Profile.SupportsPackageType || _paths.Profile.Game != KuroGame.Waves) return;
        var type = omittedPaths is { Count: > 0 } ? GamePackageType.Minimal : GamePackageType.Full;
        var rel = _paths.Profile.PackageStatePath ?? "Client/Saved/LauncherBridge/PackageState.json";
        try
        {
            var ok = await SharedPackageStateStore.WriteAsync(root, rel, bundleName, type).ConfigureAwait(false);
            if (ok)
            {
                s.PackageTypePreference = PackageStateStore.ToValue(type)!;
                _settings!.Save();
            }
            else _logger.LogWarning("PackageState.json 写入被安全校验拒绝，保留原文件");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "PackageState.json 同步失败（不影响已校验安装）");
        }
    }
}

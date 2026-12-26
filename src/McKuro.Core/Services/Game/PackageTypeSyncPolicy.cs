using McKuro.Core.Models.Game;

namespace McKuro.Core.Services.Game;

/// <summary>
/// 鸣潮全量/精简状态同步策略（纯函数）。
/// 区分「预下载规格偏好」与「本地文件实际落地规格」：只有已落盘的规格才能写进游戏 PackageState.json
/// 并作为 -krpkg 启动参数，避免游戏在文件尚未补齐/尚未应用预下载包时按错误规格启动。
/// </summary>
public static class PackageTypeSyncPolicy
{
    public static GamePackageType? FromPredownloadSpec(PredownloadSpec? spec) => spec switch
    {
        PredownloadSpec.Full => GamePackageType.Full,
        PredownloadSpec.Minimal => GamePackageType.Minimal,
        _ => null,
    };

    /// <summary>
    /// 由本地可验证事实推断当前实际落地的规格：有匹配的精简省略记录为 Minimal；有完整安装版本且未处于未完成状态为 Full；否则未知。
    /// </summary>
    public static GamePackageType? ResolveLandedType(
        string? bundleName, string? installedVersion, string? minimalRecordBundle,
        string? minimalRecordVersion, int minimalOmittedCount, bool incompleteInstall)
    {
        if (incompleteInstall || string.IsNullOrWhiteSpace(bundleName) || string.IsNullOrWhiteSpace(installedVersion)) return null;
        if (minimalOmittedCount > 0
            && string.Equals(minimalRecordBundle, bundleName, StringComparison.Ordinal)
            && string.Equals(minimalRecordVersion, installedVersion, StringComparison.Ordinal))
        {
            return GamePackageType.Minimal;
        }
        return GamePackageType.Full;
    }

    /// <summary>
    /// 计算启动应下发的 -krpkg 取值：
    /// - 灰度开关未开启、不支持 PackageType、非鸣潮 → null（不带 -krpkg）。
    /// - 已验证落地规格存在时优先使用落地规格（防止偏好或外部文件与实际文件不一致导致崩溃）。
    /// - 仅在 PackageState.json 中已记录同 bundle 规格且本地落地未知时，才采用 PackageState 值（仍需显式开启开关）。
    /// </summary>
    public static GamePackageType? ResolveLaunchPackageType(
        bool syncEnabled, bool supportsPackageType, KuroGame game,
        GamePackageType? landedType, GamePackageType? recordedStateType)
    {
        if (!syncEnabled || !supportsPackageType || game != KuroGame.Waves) return null;
        return landedType ?? recordedStateType;
    }

    /// <summary>
    /// 判断用户在设置中手动选择的目标规格是否可以立即写入 PackageState.json：
    /// 仅当本地已落地规格与目标一致（或有独立证据表明已补齐/已安装）时才允许写，否则返回 false（需先完成下载/补全）。
    /// </summary>
    public static bool CanApplyPreferenceNow(GamePackageType preference, GamePackageType? landedType) =>
        landedType == preference;
}

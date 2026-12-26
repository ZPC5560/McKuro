using McKuro.Core.Services.Game;

namespace McKuro.Tests;

public sealed class PackageTypeSyncPolicyTests
{
    [Fact]
    public void ResolveLandedType_UsesMinimalOnlyWhenBundleVersionAndOmissionsMatch()
    {
        Assert.Equal(GamePackageType.Minimal,
            PackageTypeSyncPolicy.ResolveLandedType("HD", "4.0.0", "HD", "4.0.0", 3, incompleteInstall: false));
        // 文件已全部补齐（omitted 计数为 0）=> Full
        Assert.Equal(GamePackageType.Full,
            PackageTypeSyncPolicy.ResolveLandedType("HD", "4.0.0", "HD", "4.0.0", 0, incompleteInstall: false));
        // 版本不同或 bundle 不同 => 不按旧精简记录判 min
        Assert.Equal(GamePackageType.Full,
            PackageTypeSyncPolicy.ResolveLandedType("HD", "4.1.0", "HD", "4.0.0", 3, incompleteInstall: false));
        Assert.Equal(GamePackageType.Full,
            PackageTypeSyncPolicy.ResolveLandedType("UHD", "4.0.0", "HD", "4.0.0", 3, incompleteInstall: false));
        Assert.Null(PackageTypeSyncPolicy.ResolveLandedType("HD", "4.0.0", "HD", "4.0.0", 3, incompleteInstall: true));
        Assert.Null(PackageTypeSyncPolicy.ResolveLandedType("HD", null, null, null, 0, incompleteInstall: false));
    }

    [Fact]
    public void ResolveLaunchPackageType_PrefersLandedOverExternalOrStaleState_AndHonorsGate()
    {
        // 开关关闭或战双永不下发 -krpkg
        Assert.Null(PackageTypeSyncPolicy.ResolveLaunchPackageType(false, true, KuroGame.Waves, GamePackageType.Minimal, GamePackageType.Minimal));
        Assert.Null(PackageTypeSyncPolicy.ResolveLaunchPackageType(true, false, KuroGame.Punish, GamePackageType.Full, null));
        // 本地已落地 min，但外部 PackageState 被改成 max -> 按本地实际文件下发 min 防崩溃
        Assert.Equal(GamePackageType.Minimal,
            PackageTypeSyncPolicy.ResolveLaunchPackageType(true, true, KuroGame.Waves, GamePackageType.Minimal, GamePackageType.Full));
        // 本地落地未知（未安装）才参考外部状态；都未知则 null
        Assert.Equal(GamePackageType.Minimal,
            PackageTypeSyncPolicy.ResolveLaunchPackageType(true, true, KuroGame.Waves, null, GamePackageType.Minimal));
        Assert.Null(PackageTypeSyncPolicy.ResolveLaunchPackageType(true, true, KuroGame.Waves, null, null));
    }

    [Fact]
    public void CanApplyPreferenceNow_OnlyWhenEqual()
    {
        Assert.True(PackageTypeSyncPolicy.CanApplyPreferenceNow(GamePackageType.Full, GamePackageType.Full));
        Assert.False(PackageTypeSyncPolicy.CanApplyPreferenceNow(GamePackageType.Full, GamePackageType.Minimal));
        Assert.False(PackageTypeSyncPolicy.CanApplyPreferenceNow(GamePackageType.Minimal, null));
    }
}

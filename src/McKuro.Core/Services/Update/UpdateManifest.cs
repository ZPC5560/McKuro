using System.Text.Json.Serialization;

namespace McKuro.Core.Services.Update;

public static class UpdateManifestEndpoints
{
    // 受信任 ECDSA P-256 公钥数组,用于验签。
    // 使用 tools/make-update-key.sh 生成并写入。
    public static readonly string[] TrustedPublicKeys = Array.Empty<string>();
}

public sealed class UpdateManifest
{
    public required string Version { get; init; }
    public string? PublishedAt { get; init; }
    public string? Channel { get; init; }
    public required Dictionary<string, UpdateManifestAsset> Assets { get; init; }
}

public sealed class UpdateManifestAsset
{
    public required string FileName { get; init; }
    public required long Size { get; init; }
    public required string Sha256 { get; init; }
    public string? Url { get; init; }
}

[JsonSerializable(typeof(UpdateManifest))]
public sealed partial class UpdateManifestJsonContext : JsonSerializerContext;

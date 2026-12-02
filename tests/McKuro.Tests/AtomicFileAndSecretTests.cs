using System.Security.Cryptography;
using System.Text;
using McKuro.Core.Infrastructure;
using McKuro.Core.Services.Settings;

namespace McKuro.Tests;

public sealed class AtomicFileAndSecretTests
{
    [Fact]
    public void AtomicFile_WriteAllTextAndAsync_WritesUtf8WithoutBomAndLeavesNoTempFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "McKuroAtomic-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "sample.txt");
            AtomicFile.WriteAllText(path, "hello 鸣潮", privateMode: true);

            var raw = File.ReadAllBytes(path);
            // 无 UTF-8 BOM (EF BB BF)
            Assert.False(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF);
            Assert.Equal("hello 鸣潮", Encoding.UTF8.GetString(raw));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));

            // 覆盖写
            AtomicFile.WriteAllText(path, "updated", privateMode: true);
            Assert.Equal("updated", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task AtomicFile_WriteAllTextAsync_RoundTripsContent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "McKuroAtomicAsync-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "async.txt");
            await AtomicFile.WriteAllTextAsync(path, "async-payload", CancellationToken.None, privateMode: true);
            Assert.Equal("async-payload", await File.ReadAllTextAsync(path));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void AtomicFile_WriteJson_StreamsSourceGeneratedJson()
    {
        var dir = Path.Combine(Path.GetTempPath(), "McKuroAtomicJson-" + Guid.NewGuid().ToString("N"));
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var settings = new AppSettings { Language = "en-US", Theme = "Dark" };
            AtomicFile.WriteJson(path, settings, SettingsJsonContext.Default.AppSettings, privateMode: true);

            var json = File.ReadAllText(path);
            Assert.Contains("en-US", json);
            Assert.Contains("Dark", json);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void AtomicFile_Quarantine_MovesCorruptFileWithUniqueSuffix()
    {
        var dir = Path.Combine(Path.GetTempPath(), "McKuroQuarantine-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "broken.json");
            File.WriteAllText(path, "{bad");

            var first = AtomicFile.Quarantine(path);
            Assert.NotNull(first);
            Assert.False(File.Exists(path));
            Assert.True(File.Exists(first!));
            Assert.Contains(".corrupt-", Path.GetFileName(first!));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void SecretProtector_AesGcm_RoundTripAndTamperRejection()
    {
        var testKey = RandomNumberGenerator.GetBytes(32);
        var prev = SecretProtector.MasterKeyProviderOverride;
        SecretProtector.MasterKeyProviderOverride = () => testKey;
        try
        {
            SecretProtector.TakeProtectFailures();
            SecretProtector.TakeUnprotectFailures();

            var plain = "secret-token-value-123";
            var cipher1 = SecretProtector.ProtectWithAesGcm(plain);
            var cipher2 = SecretProtector.ProtectWithAesGcm(plain);

            Assert.StartsWith(SecretProtector.AesGcmPrefix, cipher1);
            Assert.NotEqual(cipher1, cipher2); // 随机 Nonce
            Assert.Equal(cipher1, SecretProtector.ProtectWithAesGcm(cipher1)); // 幂等不重复加密
            Assert.Equal(plain, SecretProtector.Unprotect(cipher1));
            Assert.Equal(0, SecretProtector.TakeUnprotectFailures());

            // 篡改密文末字节应解密失败并返回空串，绝不抛异常
            var raw = Convert.FromBase64String(cipher1[SecretProtector.AesGcmPrefix.Length..]);
            raw[^1] ^= 0xFF;
            var tampered = SecretProtector.AesGcmPrefix + Convert.ToBase64String(raw);
            Assert.Equal("", SecretProtector.Unprotect(tampered));
            Assert.Equal(1, SecretProtector.TakeUnprotectFailures());

            // 旧版明文透传
            Assert.Equal("legacy-plain", SecretProtector.Unprotect("legacy-plain"));
        }
        finally
        {
            SecretProtector.MasterKeyProviderOverride = prev;
        }
    }
}
